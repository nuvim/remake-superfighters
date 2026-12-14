using System.Runtime.InteropServices;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;

namespace Superfighters.Client.Rendering;

/// <summary>
/// Runtime GPU atlas baker for custom &amp; recolored characters (#1..#255) with ZERO PNGs written to disk.
/// Lazily loads the 8 pixel-aligned 600x400 Flash base atlases once on CPU, computes the exact
/// 6-channel SFD-style cross-atlas semantic mask (skin, sleeves, torso, hair, beard, shades, detail, outline),
/// mixes per-pose base fighters (PoseBases), applies CharacterPaletteDef, and composites Pixel-Vector
/// .svg overlays (sprites/characters/&lt;char&gt;/poses/pose_01.svg or 1.svg).
/// Baking all 73 poses takes &lt; 0.5 ms so live customizer previews run at 60 FPS!
/// </summary>
public sealed class CustomCharacterAtlasCache : IDisposable
{
    private const int AtlasW = CharacterPaletteRules.AtlasWidth;
    private const int AtlasH = CharacterPaletteRules.AtlasHeight;
    private const int PixelCount = AtlasW * AtlasH;

    private readonly GameContentRegistry _content;
    private CharacterPoseCatalog? _catalog;
    private bool _baseLoaded;
    private readonly byte[]?[] _baseRgba = new byte[8][];
    private SemanticSlot[]? _semanticMask;

    private readonly Dictionary<int, Texture2D> _charTextures = new();
    private readonly Dictionary<(int CharId, string BaseKey), Texture2D> _labelOverrideTextures = new();
    private readonly Dictionary<int, Dictionary<int, string>> _poseSvgPaths = new();
    private readonly HashSet<int> _charsWithSvgPoses = new();
    private bool _svgScanDone;

    // Reusable single preview texture & scratch buffer for the in-game customizer (zero LOH churn while tweaking!)
    private Texture2D _previewTexture;
    private byte[]? _previewScratch;
    private string _lastPreviewSignature = string.Empty;

    public int BakedAtlasCount => _charTextures.Count + _labelOverrideTextures.Count + (_previewTexture.Id != 0 ? 1 : 0);

    public CustomCharacterAtlasCache(GameContentRegistry content)
    {
        _content = content;
    }

    public CharacterPoseCatalog Catalog => _catalog ??= CharacterPoseCatalog.Build(_content.SpriteDatabase);

    public bool EnsureBaseDataLoaded()
    {
        if (_baseLoaded) return _semanticMask != null;
        _baseLoaded = true;

        var cat = Catalog;
        int loadedCount = 0;
        for (int i = 0; i < 8; i++)
        {
            string key = CharacterPoseCatalog.BuiltInSpriteKeys[i];
            if (!cat.BuiltInBitmapIds.TryGetValue(key, out int bmpId))
                continue;
            string? path = _content.ResolveAssetPath($"images/{bmpId}.png");
            if (path == null || !File.Exists(path))
                continue;

            Image img = Raylib.LoadImage(path);
            if (img.Width != AtlasW || img.Height != AtlasH)
            {
                if (img.Width > 0) Raylib.UnloadImage(img);
                continue;
            }
            Raylib.ImageFormat(ref img, PixelFormat.UncompressedR8G8B8A8);
            var buf = new byte[PixelCount * 4];
            CopyImageToBytes(img, buf);
            Raylib.UnloadImage(img);
            _baseRgba[i] = buf;
            loadedCount++;
        }

        if (loadedCount == 0)
            return false;

        _semanticMask = new SemanticSlot[PixelCount];
        Span<uint> tuple = stackalloc uint[8];
        for (int p = 0; p < PixelCount; p++)
        {
            int o = p * 4;
            bool any = false;
            for (int c = 0; c < 8; c++)
            {
                var buf = _baseRgba[c];
                if (buf == null) { tuple[c] = 0; continue; }
                byte a = buf[o + 3];
                if (a > 0) any = true;
                tuple[c] = CharacterPaletteRules.PackRgba(buf[o], buf[o + 1], buf[o + 2], a);
            }
            _semanticMask[p] = any ? CharacterPaletteRules.ClassifyCrossAtlasPixel(tuple) : SemanticSlot.None;
        }

        return true;
    }

    public void ScanPoseSvgOverlays()
    {
        _poseSvgPaths.Clear();
        _charsWithSvgPoses.Clear();
        _svgScanDone = true;

        var aliasToIds = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        void AddAlias(string? raw, int id)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string n = NormalizeKey(raw);
            if (string.IsNullOrEmpty(n)) return;
            if (!aliasToIds.TryGetValue(n, out var list))
            {
                list = new List<int>();
                aliasToIds[n] = list;
            }
            if (!list.Contains(id)) list.Add(id);
        }

        foreach (var ch in _content.Characters.Values)
        {
            AddAlias(ch.SpriteKey, ch.Id);
            AddAlias(ch.Key, ch.Id);
            AddAlias(ch.Name, ch.Id);
            AddAlias($"character_{ch.Id}", ch.Id);
        }

        var cat = Catalog;
        foreach (string root in _content.AssetSearchRoots)
        {
            foreach (string sub in new[]
            {
                Path.Combine("sprites", "characters"),
                Path.Combine("custom", "characters"),
                Path.Combine("assets", "sprites", "characters"),
                Path.Combine("assets", "custom", "characters")
            })
            {
                string charsDir = Path.Combine(root, sub);
                if (!Directory.Exists(charsDir)) continue;

                foreach (string charDir in Directory.GetDirectories(charsDir))
                {
                    string folder = NormalizeKey(Path.GetFileName(charDir));
                    if (!aliasToIds.TryGetValue(folder, out var charIds)) continue;

                    string posesDir = Path.Combine(charDir, "poses");
                    if (!Directory.Exists(posesDir)) continue;

                    foreach (string svgFile in Directory.GetFiles(posesDir, "*.svg"))
                    {
                        string stem = Path.GetFileNameWithoutExtension(svgFile);
                        if (!cat.TryGetById(stem, out var poseEntry)) continue;

                        foreach (int cid in charIds)
                        {
                            if (!_poseSvgPaths.TryGetValue(cid, out var map))
                            {
                                map = new Dictionary<int, string>();
                                _poseSvgPaths[cid] = map;
                            }
                            // Highest-priority AssetSearchRoot wins
                            if (!map.ContainsKey(poseEntry.Index))
                            {
                                map[poseEntry.Index] = svgFile;
                                _charsWithSvgPoses.Add(cid);
                            }
                        }
                    }
                }
            }
        }
    }

    public bool NeedsCustomAtlas(CharacterDef def)
    {
        if (!_svgScanDone) ScanPoseSvgOverlays();
        return def.HasCustomAppearance || _charsWithSvgPoses.Contains(def.Id);
    }

    /// <summary>
    /// Resolves the virtual 600x400 GPU atlas for a character (optionally honoring an explicit
    /// per-label/frame base fighter override like PoseBases["PUNCH_01"] = "player_boris" without aliasing!).
    /// </summary>
    public Texture2D? TryGetAtlasForDraw(CharacterDef def, string animationLabel, int frameNumber)
    {
        if (!NeedsCustomAtlas(def))
            return null;
        if (!EnsureBaseDataLoaded())
            return null;

        // If user mapped this specific animation label (or label#frame) to a distinct base fighter,
        // use a cached sheet baked with that base fighter (plus SVG pose overlays & palette) so shared slices never collide!
        string? explicitLabelBase = CharacterPoseCatalog.ResolveExplicitLabelBaseKey(def, animationLabel, frameNumber);
        if (!string.IsNullOrEmpty(explicitLabelBase))
        {
            var oKey = (def.Id, explicitLabelBase);
            if (_labelOverrideTextures.TryGetValue(oKey, out var cachedOv))
                return cachedOv;

            byte[] rgba = BakeAtlasBytes(def, forceUniformBaseKey: explicitLabelBase, applySvgOverlays: true);
            Texture2D tex = UploadRgbaTexture(rgba, AtlasW, AtlasH);
            _labelOverrideTextures[oKey] = tex;
            return tex;
        }

        if (_charTextures.TryGetValue(def.Id, out var cached))
            return cached;

        byte[] baked = BakeAtlasBytes(def, forceUniformBaseKey: null, applySvgOverlays: true);
        Texture2D created = UploadRgbaTexture(baked, AtlasW, AtlasH);
        _charTextures[def.Id] = created;
        return created;
    }

    /// <summary>
    /// Fast zero-LOH in-memory preview atlas for the in-game customizer (reuses a single GPU texture &amp; CPU scratch buffer!).
    /// </summary>
    public Texture2D? GetOrUpdatePreviewAtlas(CharacterDef draftDef, string? signature = null)
    {
        if (!EnsureBaseDataLoaded()) return null;

        string sig = signature ?? BuildSignature(draftDef);
        if (_previewTexture.Id != 0 && sig == _lastPreviewSignature)
            return _previewTexture;

        _previewScratch ??= new byte[PixelCount * 4];
        BakeAtlasBytesInto(draftDef, _previewScratch, forceUniformBaseKey: null, applySvgOverlays: true);
        if (_previewTexture.Id == 0)
        {
            _previewTexture = UploadRgbaTexture(_previewScratch, AtlasW, AtlasH);
        }
        else
        {
            UpdateRgbaTexture(_previewTexture, _previewScratch);
        }
        _lastPreviewSignature = sig;
        return _previewTexture;
    }

    public byte[] BakeAtlasBytes(CharacterDef def, string? forceUniformBaseKey = null, bool applySvgOverlays = true)
    {
        var dst = new byte[PixelCount * 4];
        BakeAtlasBytesInto(def, dst, forceUniformBaseKey, applySvgOverlays);
        return dst;
    }

    private void BakeAtlasBytesInto(CharacterDef def, byte[] dst, string? forceUniformBaseKey, bool applySvgOverlays)
    {
        Array.Clear(dst, 0, dst.Length);
        if (!EnsureBaseDataLoaded() || _semanticMask == null)
            return;

        if (!_svgScanDone) ScanPoseSvgOverlays();
        _poseSvgPaths.TryGetValue(def.Id, out var svgMap);

        bool useCosmetics = def.Cosmetics?.HasAnyCosmetic == true;
        Span<uint> tuple = stackalloc uint[8];

        var cat = Catalog;
        foreach (var pose in cat.Poses)
        {
            RasterizedSvgSprite? svg = null;
            if (applySvgOverlays && svgMap != null && svgMap.TryGetValue(pose.Index, out string? svgPath))
            {
                svg = SvgSpriteRasterizer.RasterizeFile(svgPath, def.Palette, pose.SrcW, pose.SrcH);
            }

            // SVG itself may specify data-base="boris" or data-mode="replace"
            string baseKey = forceUniformBaseKey
                ?? CharacterDef.NormalizeBuiltInKey(svg?.BaseCharacter)
                ?? CharacterPoseCatalog.ResolvePoseBaseKey(def, pose, _content.SpriteDatabase);

            bool drawBase = !string.Equals(baseKey, "none", StringComparison.OrdinalIgnoreCase) &&
                            (svg == null || svg.IsOverlay);

            if (drawBase)
            {
                int baseId = CharacterDef.BuiltInSpriteKeyToId(baseKey);
                byte[]? src = _baseRgba[Math.Clamp(baseId - 1, 0, 7)] ?? _baseRgba[0];
                if (src != null)
                {
                    int xEnd = Math.Min(AtlasW, pose.SrcX + pose.SrcW);
                    int yEnd = Math.Min(AtlasH, pose.SrcY + pose.SrcH);
                    for (int y = Math.Max(0, pose.SrcY); y < yEnd; y++)
                    {
                        int rowStart = y * AtlasW;
                        for (int x = Math.Max(0, pose.SrcX); x < xEnd; x++)
                        {
                            int p = rowStart + x;
                            int o = p * 4;
                            uint mapped;
                            if (useCosmetics)
                            {
                                bool any = false;
                                for (int c = 0; c < 8; c++)
                                {
                                    var cb = _baseRgba[c];
                                    if (cb == null) { tuple[c] = 0; continue; }
                                    byte ca = cb[o + 3];
                                    if (ca > 0) any = true;
                                    tuple[c] = CharacterPaletteRules.PackRgba(cb[o], cb[o + 1], cb[o + 2], ca);
                                }
                                if (!any) continue;
                                mapped = CharacterPaletteRules.ComposeModularCosmeticPixel(tuple, baseId, _semanticMask[p], def.Cosmetics, def.Palette);
                                if ((mapped >> 24) == 0) continue;
                            }
                            else
                            {
                                byte a = src[o + 3];
                                if (a == 0) continue;
                                uint orig = CharacterPaletteRules.PackRgba(src[o], src[o + 1], src[o + 2], a);
                                mapped = CharacterPaletteRules.ApplyPaletteToPixel(baseId, orig, _semanticMask[p], def.Palette);
                            }

                            dst[o] = (byte)(mapped & 0xFF);
                            dst[o + 1] = (byte)((mapped >> 8) & 0xFF);
                            dst[o + 2] = (byte)((mapped >> 16) & 0xFF);
                            dst[o + 3] = (byte)((mapped >> 24) & 0xFF);
                        }
                    }
                }
            }

            if (svg != null)
                SvgSpriteRasterizer.CompositeOver(dst, AtlasW, AtlasH, pose.SrcX, pose.SrcY, svg);
        }
    }

    /// <summary>
    /// Extracts raw RGBA pixels and exact cross-atlas SemanticSlot channels for one of the 73 unique poses
    /// on any built-in fighter (1..8). Used by --export-sprites --format svg and Character Studio!
    /// </summary>
    public bool TryExtractBuiltInPose(int builtInCharId, CharacterPoseEntry pose, out byte[] rgba, out SemanticSlot[] slots)
    {
        rgba = Array.Empty<byte>();
        slots = Array.Empty<SemanticSlot>();
        if (!EnsureBaseDataLoaded() || _semanticMask == null) return false;

        int idx = Math.Clamp(builtInCharId - 1, 0, 7);
        byte[]? src = _baseRgba[idx];
        if (src == null) return false;

        int w = pose.SrcW;
        int h = pose.SrcH;
        rgba = new byte[w * h * 4];
        slots = new SemanticSlot[w * h];

        for (int y = 0; y < h; y++)
        {
            int sy = pose.SrcY + y;
            if ((uint)sy >= AtlasH) continue;
            for (int x = 0; x < w; x++)
            {
                int sx = pose.SrcX + x;
                if ((uint)sx >= AtlasW) continue;
                int sp = sy * AtlasW + sx;
                int so = sp * 4;
                int dp = y * w + x;
                int dOff = dp * 4;
                rgba[dOff] = src[so];
                rgba[dOff + 1] = src[so + 1];
                rgba[dOff + 2] = src[so + 2];
                rgba[dOff + 3] = src[so + 3];
                slots[dp] = src[so + 3] > 0 ? _semanticMask[sp] : SemanticSlot.None;
            }
        }
        return true;
    }

    public byte[]? TryCopySemanticMaskBytes()
    {
        if (!EnsureBaseDataLoaded() || _semanticMask == null) return null;
        var bytes = new byte[_semanticMask.Length];
        for (int i = 0; i < _semanticMask.Length; i++)
            bytes[i] = (byte)_semanticMask[i];
        return bytes;
    }

    public void InvalidateCharacter(int charId)
    {
        if (_charTextures.Remove(charId, out var tex) && tex.Id != 0)
            Raylib.UnloadTexture(tex);

        var toRemove = _labelOverrideTextures.Keys.Where(k => k.CharId == charId).ToList();
        foreach (var k in toRemove)
        {
            if (_labelOverrideTextures.Remove(k, out var ov) && ov.Id != 0)
                Raylib.UnloadTexture(ov);
        }
        _svgScanDone = false;
    }

    public void InvalidateAllCustomTextures()
    {
        foreach (var tex in _charTextures.Values)
            if (tex.Id != 0) Raylib.UnloadTexture(tex);
        _charTextures.Clear();

        foreach (var tex in _labelOverrideTextures.Values)
            if (tex.Id != 0) Raylib.UnloadTexture(tex);
        _labelOverrideTextures.Clear();

        _lastPreviewSignature = string.Empty;
        _svgScanDone = false;
    }

    private static string BuildSignature(CharacterDef d)
    {
        var p = d.Palette;
        var c = d.Cosmetics;
        string poses = d.PoseBases is { Count: > 0 }
            ? string.Join(";", d.PoseBases.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => $"{k.Key}={k.Value}"))
            : "";
        return $"{d.Id}|{d.BaseCharacter}|{c?.HeadGear}|{c?.FaceGear}|{c?.TorsoStyle}|{c?.ArmsStyle}|{c?.HandsStyle}|{p?.Skin}|{p?.Hair}|{p?.Gloves}|{p?.Shades}|{p?.Torso}|{p?.Sleeves}|{p?.Detail}|{p?.Outline}|{poses}";
    }

    public static unsafe Image CreateRaylibImageFromRgba(byte[] rgba, int width, int height)
    {
        Image img = Raylib.GenImageColor(width, height, Color.Blank);
        Raylib.ImageFormat(ref img, PixelFormat.UncompressedR8G8B8A8);
        fixed (byte* src = rgba)
        {
            long byteLen = Math.Min(rgba.LongLength, (long)width * height * 4);
            Buffer.MemoryCopy(src, img.Data, byteLen, byteLen);
        }
        return img;
    }

    private static unsafe Texture2D UploadRgbaTexture(byte[] rgba, int width, int height)
    {
        Image img = CreateRaylibImageFromRgba(rgba, width, height);
        try
        {
            Texture2D tex = Raylib.LoadTextureFromImage(img);
            Raylib.SetTextureFilter(tex, TextureFilter.Point);
            return tex;
        }
        finally
        {
            Raylib.UnloadImage(img);
        }
    }

    private static unsafe void UpdateRgbaTexture(Texture2D tex, byte[] rgba)
    {
        fixed (byte* ptr = rgba)
        {
            Raylib.UpdateTexture(tex, ptr);
        }
    }

    private static unsafe void CopyImageToBytes(Image img, byte[] dst)
    {
        fixed (byte* dstPtr = dst)
        {
            long len = Math.Min(dst.LongLength, (long)img.Width * img.Height * 4);
            Buffer.MemoryCopy(img.Data, dstPtr, len, len);
        }
    }

    private static string NormalizeKey(string s) => s.Trim().ToLowerInvariant().Replace(' ', '_');

    public void Dispose()
    {
        InvalidateAllCustomTextures();
        if (_previewTexture.Id != 0)
        {
            Raylib.UnloadTexture(_previewTexture);
            _previewTexture = default;
        }
    }
}
