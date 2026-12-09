using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Superfighters.Client.Rendering;
using Superfighters.Content;
using Superfighters.Content.Models;

namespace Superfighters.Client.Studio;

/// <summary>
/// Lightweight embedded localhost HTTP server (127.0.0.1 only, zero Node.js/Electron required)
/// serving the Superfighters Character Studio web editor.
/// Reads base 600x400 fighter atlases strictly from the user's local assets/ at runtime
/// and saves pure zero-PNG mods (character.json + delta .svg poses) directly into mods/char_&lt;slug&gt;/.
/// </summary>
public sealed class CharacterStudioServer : IDisposable
{
    private const int MaxPostBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly RuntimePaths _paths;
    private readonly GameContentRegistry _content;
    private readonly Action<string>? _onModsChanged;
    private readonly CharacterPoseCatalog _catalog;
    private byte[]? _semanticMaskBytes;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private string? _cachedHtml;

    public int Port { get; private set; }
    public string Url => $"http://127.0.0.1:{Port}/";
    public bool IsRunning => _listener is { IsListening: true };

    public CharacterStudioServer(RuntimePaths paths, GameContentRegistry content, Action<string>? onModsChanged = null)
    {
        _paths = paths;
        _content = content;
        _onModsChanged = onModsChanged;
        _catalog = CharacterPoseCatalog.Build(content.SpriteDatabase);
    }

    public bool Start(int preferredPort = 5179)
    {
        if (IsRunning) return true;

        // Precompute cross-atlas semantic mask once using local assets/ (CPU only, no OpenGL needed!)
        using (var cache = new CustomCharacterAtlasCache(_content))
        {
            _semanticMaskBytes = cache.TryCopySemanticMaskBytes();
        }

        int[] candidates = Enumerable.Range(preferredPort, 16).ToArray();
        foreach (int p in candidates)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{p}/");
            try
            {
                listener.Start();
                _listener = listener;
                Port = p;
                _cts = new CancellationTokenSource();
                _loopTask = Task.Run(() => ServeLoopAsync(_cts.Token));
                return true;
            }
            catch
            {
                try { listener.Close(); } catch { }
            }
        }
        return false;
    }

    public void OpenInBrowser()
    {
        if (!IsRunning) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Headless / no browser handler
        }
    }

    public static int RunStandalone(RuntimePaths paths, GameContentRegistry content, int port = 5179, bool openBrowser = true)
    {
        using var server = new CharacterStudioServer(paths, content, msg => Console.WriteLine($"[STUDIO] {msg}"));
        if (!server.Start(port))
        {
            Console.Error.WriteLine($"[STUDIO][ERROR] Failed to bind loopback HTTP server starting at port {port}.");
            return 1;
        }

        Console.WriteLine("=====================================================================");
        Console.WriteLine("  SUPERFIGHTERS CHARACTER STUDIO (v0.6.2) — Zero-PNG SVG & SFD Editor");
        Console.WriteLine($"  URL:       {server.Url}");
        Console.WriteLine($"  Mods dir:  {paths.ModsDir}");
        Console.WriteLine($"  Poses:     {server._catalog.Poses.Count} canonical unique poses (all 55 animations)");
        Console.WriteLine("  Press Ctrl+C to close Character Studio.");
        Console.WriteLine("=====================================================================");

        if (openBrowser)
            server.OpenInBrowser();

        using var stopEvt = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopEvt.Set(); };
        stopEvt.Wait();
        return 0;
    }

    private async Task ServeLoopAsync(CancellationToken ct)
    {
        var listener = _listener;
        if (listener == null) return;

        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { continue; }

            _ = Task.Run(() => HandleRequest(ctx), ct);
        }
    }

    private void HandleRequest(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers["Cache-Control"] = "no-store";

        try
        {
            string path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/";
            string method = req.HttpMethod.ToUpperInvariant();

            if (method == "GET" && path == "/")
            {
                WriteBytes(res, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(LoadHtml()));
                return;
            }

            if (method == "GET" && path == "/api/bootstrap")
            {
                WriteJson(res, 200, BuildBootstrapPayload());
                return;
            }

            if (method == "GET" && path == "/api/semantic-mask.bin")
            {
                if (_semanticMaskBytes == null)
                {
                    WriteJson(res, 404, new { error = "Semantic mask unavailable (base assets not found)." });
                    return;
                }
                WriteBytes(res, 200, "application/octet-stream", _semanticMaskBytes);
                return;
            }

            if (method == "GET" && path == "/api/logo.png")
            {
                string? logo = _content.ResolveAssetPath("images/3.png");
                if (logo == null || !File.Exists(logo))
                {
                    res.StatusCode = 404;
                    res.Close();
                    return;
                }
                WriteBytes(res, 200, "image/png", File.ReadAllBytes(logo));
                return;
            }

            if (method == "GET" && path.StartsWith("/api/base-atlas/", StringComparison.Ordinal))
            {
                string idStr = path["/api/base-atlas/".Length..];
                if (!int.TryParse(idStr, out int cid) || cid is < 1 or > 8)
                {
                    WriteJson(res, 400, new { error = "Invalid built-in character id (expected 1..8)." });
                    return;
                }
                string key = CharacterPoseCatalog.BuiltInSpriteKeys[cid - 1];
                if (!_catalog.BuiltInBitmapIds.TryGetValue(key, out int bmpId))
                {
                    WriteJson(res, 404, new { error = "Bitmap id missing in sprite_database.json." });
                    return;
                }
                string? file = _content.ResolveAssetPath($"images/{bmpId}.png");
                if (file == null || !File.Exists(file))
                {
                    WriteJson(res, 404, new { error = $"Missing local asset images/{bmpId}.png." });
                    return;
                }
                WriteBytes(res, 200, "image/png", File.ReadAllBytes(file));
                return;
            }

            if (method == "POST" && path == "/api/characters/save")
            {
                string body = ReadBodyUtf8(req);
                var payload = JsonSerializer.Deserialize<SaveCharacterRequest>(body, JsonOpts);
                if (payload == null)
                {
                    WriteJson(res, 400, new { error = "Invalid JSON payload." });
                    return;
                }

                var existingMods = CharacterModWriter.ListCustomCharacters(_paths.ModsDir);
                int id = payload.Id;
                if (id is < 9 or > 255)
                {
                    var used = new HashSet<int>(_content.Characters.Keys);
                    foreach (var m in existingMods) used.Add(m.Character.Id);
                    id = 9;
                    while (used.Contains(id) && id < 255) id++;
                }

                var def = new CharacterDef
                {
                    Id = id,
                    Name = payload.Name ?? $"Lutador {id}",
                    Author = payload.Author ?? Environment.UserName,
                    BaseCharacter = payload.BaseCharacter ?? "player_johnny",
                    PoseBases = payload.PoseBases,
                    Palette = payload.Palette,
                    IsCustom = true
                };

                var saved = CharacterModWriter.SaveCustomCharacter(
                    _paths.ModsDir,
                    def,
                    payload.PoseSvgs,
                    payload.ExistingModFolder);

                _onModsChanged?.Invoke($"Personagem '{saved.Character.Name}' (#{saved.Character.Id}) salvo em mods/{saved.ModFolderName}/ ({saved.PoseSvgs.Count} .svg, 0 PNGs)!");
                WriteJson(res, 200, new
                {
                    ok = true,
                    modFolder = saved.ModFolderName,
                    id = saved.Character.Id,
                    spriteKey = saved.Character.SpriteKey,
                    svgCount = saved.PoseSvgs.Count,
                    relativePath = $"mods/{saved.ModFolderName}/"
                });
                return;
            }

            if (method == "POST" && path == "/api/characters/delete")
            {
                string body = ReadBodyUtf8(req);
                var payload = JsonSerializer.Deserialize<DeleteCharacterRequest>(body, JsonOpts);
                if (payload == null || string.IsNullOrWhiteSpace(payload.ModFolder))
                {
                    WriteJson(res, 400, new { error = "Missing modFolder." });
                    return;
                }
                bool deleted = CharacterModWriter.DeleteCustomCharacterMod(_paths.ModsDir, payload.ModFolder);
                if (!deleted)
                {
                    WriteJson(res, 404, new { error = "Custom mod folder not found or protected." });
                    return;
                }
                _onModsChanged?.Invoke($"Personagem removido: mods/{payload.ModFolder}/");
                WriteJson(res, 200, new { ok = true });
                return;
            }

            if (method == "POST" && path == "/api/import-svg")
            {
                string body = ReadBodyUtf8(req);
                var payload = JsonSerializer.Deserialize<ImportSvgRequest>(body, JsonOpts);
                if (payload == null || string.IsNullOrWhiteSpace(payload.Svg))
                {
                    WriteJson(res, 400, new { error = "Missing SVG content." });
                    return;
                }
                int? tw = payload.Width is > 0 and <= 128 ? payload.Width : null;
                int? th = payload.Height is > 0 and <= 128 ? payload.Height : null;
                var raster = SvgSpriteRasterizer.RasterizeXml(payload.Svg, palette: null, targetWidth: tw, targetHeight: th);
                if (raster == null)
                {
                    WriteJson(res, 400, new { error = "Could not parse SVG XML." });
                    return;
                }
                WriteJson(res, 200, new
                {
                    ok = true,
                    width = raster.Width,
                    height = raster.Height,
                    isOverlay = raster.IsOverlay,
                    baseCharacter = raster.BaseCharacter,
                    rgbaBase64 = Convert.ToBase64String(raster.Rgba),
                    eraseBase64 = Convert.ToBase64String(raster.EraseMask)
                });
                return;
            }

            WriteJson(res, 404, new { error = "Not found" });
        }
        catch (Exception ex)
        {
            try { WriteJson(res, 500, new { error = ex.Message }); } catch { }
        }
    }

    private object BuildBootstrapPayload()
    {
        var builtIns = new List<object>(8);
        string[] shortTags = { "J", "B", "A", "Bi", "S", "F", "M", "Je" };
        for (int i = 1; i <= 8; i++)
        {
            string sk = CharacterPoseCatalog.BuiltInSpriteKeys[i - 1];
            string nm = _content.Characters.TryGetValue(i, out var ch) ? ch.Name : sk.Replace("player_", "");
            builtIns.Add(new { id = i, name = nm, spriteKey = sk, tag = shortTags[i - 1] });
        }

        var customs = CharacterModWriter.ListCustomCharacters(_paths.ModsDir).Select(m => new
        {
            modFolder = m.ModFolderName,
            id = m.Character.Id,
            name = m.Character.Name,
            author = m.Character.Author ?? "Local Creator",
            spriteKey = m.Character.SpriteKey,
            baseCharacter = m.Character.ResolveBaseSpriteKey(_content.SpriteDatabase),
            poseBases = m.Character.PoseBases ?? new Dictionary<string, string>(),
            palette = m.Character.Palette ?? new CharacterPaletteDef(),
            poseSvgs = m.PoseSvgs
        }).ToList();

        var poses = _catalog.Poses.Select(p => new
        {
            p.Index,
            p.Id,
            p.SrcX,
            p.SrcY,
            p.SrcW,
            p.SrcH,
            p.DstX,
            p.DstY,
            p.IsWeaponLayer,
            p.PrimaryLabel,
            p.PrimaryFrame,
            p.Category,
            p.UsedByLabels
        }).ToList();

        // Export compact 55-animation timeline referencing canonical pose indices so the browser plays real 24 FPS Flash animations!
        var animations = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (_content.SpriteDatabase.Characters.TryGetValue("player_johnny", out var johnny))
        {
            foreach (var kv in johnny.Labels.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (kv.Key.Equals("EMPTY", StringComparison.OrdinalIgnoreCase)) continue;
                var layersOut = new List<object>();
                var rawLayers = kv.Value.Layers.Count > 0
                    ? kv.Value.Layers.OrderBy(l => l.Depth).ToList()
                    : (kv.Value.ChildId.HasValue
                        ? new List<AnimationLayerDef> { new() { Depth = 1, ChildId = kv.Value.ChildId.Value, ChildName = kv.Value.ChildName, Matrix = kv.Value.Matrix } }
                        : new List<AnimationLayerDef>());

                foreach (var lay in rawLayers)
                {
                    if (!_content.SpriteDatabase.SubSprites.TryGetValue(lay.ChildId.ToString(), out var sub))
                        continue;
                    bool isWpn = string.Equals(lay.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase);
                    double mx = lay.Matrix?.X ?? 0;
                    double my = lay.Matrix?.Y ?? 0;
                    double sx = lay.Matrix?.ScaleX ?? 1.0;
                    double sy = lay.Matrix?.ScaleY ?? 1.0;

                    SubSpriteDef activeSub = sub;
                    if (sub.HelpMcChildId.HasValue && _content.SpriteDatabase.SubSprites.TryGetValue(sub.HelpMcChildId.Value.ToString(), out var hs))
                    {
                        activeSub = hs;
                        mx += sub.HelpMcX;
                        my += sub.HelpMcY;
                    }
                    else if (sub.DollChildId.HasValue && _content.SpriteDatabase.SubSprites.TryGetValue(sub.DollChildId.Value.ToString(), out var ds))
                    {
                        activeSub = ds;
                        mx += sub.DollX;
                        my += sub.DollY;
                    }

                    var framesOut = new List<object>(activeSub.Frames.Count);
                    foreach (var fr in activeSub.Frames)
                    {
                        var slOut = new List<object>();
                        if (fr.Slices != null)
                        {
                            foreach (var sl in fr.Slices)
                            {
                                int poseIdx = _catalog.TryGetByOrigin(sl.SrcX, sl.SrcY, out var pe) ? pe.Index : 1;
                                slOut.Add(new { poseIdx, dstX = sl.DstX, dstY = sl.DstY, dstW = sl.DstW, dstH = sl.DstH, flipX = sl.FlipX, flipY = sl.FlipY });
                            }
                        }
                        framesOut.Add(slOut);
                    }

                    layersOut.Add(new { isWeapon = isWpn, mx, my, sx, sy, frames = framesOut });
                }

                if (layersOut.Count > 0)
                    animations[kv.Key] = layersOut;
            }
        }

        return new
        {
            version = "v0.6.2",
            hasAssets = _semanticMaskBytes != null,
            modsDir = _paths.ModsDir,
            nextAvailableId = ComputeNextFreeId(customs.Select(c => c.id)),
            builtInCharacters = builtIns,
            customCharacters = customs,
            poses,
            animations
        };
    }

    private int ComputeNextFreeId(IEnumerable<int> modIds)
    {
        var used = new HashSet<int>(_content.Characters.Keys);
        foreach (int id in modIds) used.Add(id);
        int next = 9;
        while (used.Contains(next) && next < 255) next++;
        return next;
    }

    private string LoadHtml()
    {
        if (_cachedHtml != null) return _cachedHtml;
        var asm = Assembly.GetExecutingAssembly();
        const string resName = "Superfighters.Client.Studio.character_studio.html";
        using var stream = asm.GetManifestResourceStream(resName);
        if (stream != null)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            _cachedHtml = reader.ReadToEnd();
            return _cachedHtml;
        }

        string diskFallback = Path.Combine(_paths.BaseRoot, "src", "Superfighters.Client", "Studio", "character_studio.html");
        if (File.Exists(diskFallback))
            return File.ReadAllText(diskFallback, Encoding.UTF8);

        return "<!doctype html><html><body style='background:#06070a;color:#fff;font-family:sans-serif;padding:32px'><h1>Superfighters Character Studio</h1><p>Embedded studio HTML resource not found.</p></body></html>";
    }

    private static string ReadBodyUtf8(HttpListenerRequest req)
    {
        if (req.ContentLength64 > MaxPostBytes)
            throw new InvalidOperationException("Request payload exceeds 4 MB safety limit.");
        using var ms = new MemoryStream();
        var buf = new byte[16384];
        int total = 0;
        int read;
        while ((read = req.InputStream.Read(buf, 0, buf.Length)) > 0)
        {
            total += read;
            if (total > MaxPostBytes)
                throw new InvalidOperationException("Request payload exceeds 4 MB safety limit.");
            ms.Write(buf, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteJson(HttpListenerResponse res, int status, object data)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, JsonOpts));
        WriteBytes(res, status, "application/json; charset=utf-8", bytes);
    }

    private static void WriteBytes(HttpListenerResponse res, int status, string contentType, byte[] data)
    {
        res.StatusCode = status;
        res.ContentType = contentType;
        res.ContentLength64 = data.Length;
        res.OutputStream.Write(data, 0, data.Length);
        res.OutputStream.Close();
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _listener = null;
        try { _loopTask?.Wait(500); } catch { }
        _cts?.Dispose();
    }

    private sealed class SaveCharacterRequest
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Author { get; set; }
        public string? BaseCharacter { get; set; }
        public string? ExistingModFolder { get; set; }
        public Dictionary<string, string>? PoseBases { get; set; }
        public CharacterPaletteDef? Palette { get; set; }
        public Dictionary<string, string>? PoseSvgs { get; set; }
    }

    private sealed class DeleteCharacterRequest
    {
        public string? ModFolder { get; set; }
    }

    private sealed class ImportSvgRequest
    {
        public string? Svg { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
    }
}
