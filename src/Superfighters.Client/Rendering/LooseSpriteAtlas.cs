using System.Text.Json;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;

namespace Superfighters.Client.Rendering;

public readonly record struct LoosePackedFrame(
    Texture2D Texture,
    Rectangle SourceRect,
    float AnchorX,
    float AnchorY,
    float Scale,
    int TotalFrames);

/// <summary>
/// Hybrid 3-tier sprite override system (mod folders -> assets/custom -> 600x400 Flash base atlas).
/// Discovers human-readable folder sprites:
///   sprites/characters/&lt;charKeyOrName&gt;/&lt;ANIM&gt;/&lt;frame&gt;.png (+ optional anim.json)
///   sprites/weapons/&lt;weaponId&gt;/1.png
///   sprites/objects/&lt;objectType&gt;/&lt;frame&gt;.png
/// Packs all discovered loose character frames into compact GPU atlas pages with 1px padding so
/// artists &amp; modders get separate folders without losing atlas render performance.
/// Zero GPU allocation when no loose folder overrides exist.
/// </summary>
public sealed class LooseSpriteAtlas : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private sealed class FrameSource
    {
        public string CharKey { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public int Frame { get; init; }
        public int TotalFrames { get; init; }
        public string FilePath { get; init; } = string.Empty;
        public LooseAnimManifest Manifest { get; init; } = new();
    }

    private readonly List<Texture2D> _atlasPages = new();
    private readonly Dictionary<(string CharKey, string Label, int Frame), LoosePackedFrame> _charFrames = new();
    private readonly Dictionary<(string CharKey, string Label), int> _charLabelFrameCounts = new();
    private readonly Dictionary<string, string> _weaponOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string ObjType, int Frame), string> _objectOverrides = new();
    private bool _built;

    public int PackedCharacterFrames => _charFrames.Count;
    public int DynamicAtlasPageCount => _atlasPages.Count;
    public int WeaponOverrideCount => _weaponOverrides.Count;
    public int ObjectOverrideCount => _objectOverrides.Count;

    public void Build(GameContentRegistry content)
    {
        Dispose();
        _built = true;

        // Build alias map so "boris", "BORIS", "player_boris", and "character_1" resolve uniformly
        var aliasToCanonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var paletteByCanonical = new Dictionary<string, CharacterPaletteDef?>(StringComparer.OrdinalIgnoreCase);
        foreach (var ch in content.Characters.Values)
        {
            string canon = NormalizeKey(ch.SpriteKey);
            if (string.IsNullOrEmpty(canon)) continue;
            aliasToCanonical[canon] = canon;
            paletteByCanonical[canon] = ch.Palette;
            if (!string.IsNullOrWhiteSpace(ch.Key)) aliasToCanonical[NormalizeKey(ch.Key)] = canon;
            if (!string.IsNullOrWhiteSpace(ch.Name)) aliasToCanonical[NormalizeKey(ch.Name)] = canon;
            aliasToCanonical[$"character_{ch.Id}"] = canon;
        }

        // Priority: AssetSearchRoots is already ordered highest priority first (mods -> content/base -> assets)
        var discoveredCharFrames = new Dictionary<(string CharKey, string Label, int Frame), FrameSource>();
        var animFrameMax = new Dictionary<(string CharKey, string Label), int>();

        foreach (string root in content.AssetSearchRoots)
        {
            foreach (string sub in new[] { Path.Combine("sprites", "characters"), Path.Combine("custom", "characters"), Path.Combine("assets", "sprites", "characters"), Path.Combine("assets", "custom", "characters") })
            {
                string charsDir = Path.Combine(root, sub);
                if (!Directory.Exists(charsDir)) continue;
                ScanCharacterRoot(charsDir, aliasToCanonical, discoveredCharFrames, animFrameMax);
            }

            foreach (string sub in new[] { Path.Combine("sprites", "weapons"), Path.Combine("custom", "weapons"), Path.Combine("assets", "sprites", "weapons"), Path.Combine("assets", "custom", "weapons") })
            {
                string wpnsDir = Path.Combine(root, sub);
                if (!Directory.Exists(wpnsDir)) continue;
                ScanWeaponRoot(wpnsDir);
            }

            foreach (string sub in new[] { Path.Combine("sprites", "objects"), Path.Combine("custom", "objects"), Path.Combine("assets", "sprites", "objects"), Path.Combine("assets", "custom", "objects") })
            {
                string objsDir = Path.Combine(root, sub);
                if (!Directory.Exists(objsDir)) continue;
                ScanObjectRoot(objsDir);
            }
        }

        if (discoveredCharFrames.Count == 0)
            return;

        PackCharacterFramesToGpu(discoveredCharFrames, animFrameMax, paletteByCanonical);
    }

    public bool TryGetCharacterFrame(string spriteKey, string animationLabel, int frameNumber, out LoosePackedFrame frame)
    {
        frame = default;
        if (!_built || _charFrames.Count == 0) return false;
        string ck = NormalizeKey(spriteKey);
        string lbl = animationLabel.ToUpperInvariant();
        if (!_charLabelFrameCounts.TryGetValue((ck, lbl), out int total) || total <= 0)
            return false;

        int clamped = Math.Clamp(frameNumber, 1, total);
        if (_charFrames.TryGetValue((ck, lbl, clamped), out frame))
            return true;
        return _charFrames.TryGetValue((ck, lbl, 1), out frame);
    }

    public bool HasCharacterAnimation(string spriteKey, string animationLabel, out int frameCount)
    {
        frameCount = 0;
        if (!_built || _charLabelFrameCounts.Count == 0) return false;
        return _charLabelFrameCounts.TryGetValue((NormalizeKey(spriteKey), animationLabel.ToUpperInvariant()), out frameCount);
    }

    public string? TryGetWeaponOverridePath(string weaponId)
    {
        if (!_built || _weaponOverrides.Count == 0 || string.IsNullOrWhiteSpace(weaponId)) return null;
        string key = weaponId.Trim();
        if (key.StartsWith("WEAPON_", StringComparison.OrdinalIgnoreCase))
            key = key["WEAPON_".Length..];
        return _weaponOverrides.TryGetValue(key, out string? path) ? path : null;
    }

    public string? TryGetObjectOverridePath(string premadeType, int frameNumber)
    {
        if (!_built || _objectOverrides.Count == 0 || string.IsNullOrWhiteSpace(premadeType)) return null;
        string key = premadeType.Trim().ToUpperInvariant();
        int f = Math.Max(1, frameNumber);
        if (_objectOverrides.TryGetValue((key, f), out string? path)) return path;
        return _objectOverrides.TryGetValue((key, 1), out path) ? path : null;
    }

    private static void ScanCharacterRoot(
        string charsDir,
        Dictionary<string, string> aliasToCanonical,
        Dictionary<(string, string, int), FrameSource> output,
        Dictionary<(string, string), int> frameMax)
    {
        foreach (string charDir in Directory.GetDirectories(charsDir))
        {
            string rawName = NormalizeKey(Path.GetFileName(charDir));
            if (string.IsNullOrEmpty(rawName)) continue;
            string canon = aliasToCanonical.TryGetValue(rawName, out string? mapped) ? mapped : rawName;

            foreach (string animDir in Directory.GetDirectories(charDir))
            {
                string label = Path.GetFileName(animDir).Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(label) || label == "POSES") continue; // poses/*.svg is baked directly into CustomCharacterAtlasCache

                var manifest = LoadAnimManifest(Path.Combine(animDir, "anim.json"));
                // Support both loose .png AND zero-PNG Pixel-Vector .svg animation frames (.svg rasterized in RAM!)
                var files = Directory.GetFiles(animDir, "*.png")
                    .Concat(Directory.GetFiles(animDir, "*.svg"));
                foreach (string file in files)
                {
                    string stem = Path.GetFileNameWithoutExtension(file);
                    if (!int.TryParse(stem, out int frameNum) || frameNum < 1)
                        continue;

                    var key = (canon, label, frameNum);
                    // Highest-priority root wins (do not overwrite)
                    if (output.ContainsKey(key)) continue;

                    output[key] = new FrameSource
                    {
                        CharKey = canon,
                        Label = label,
                        Frame = frameNum,
                        FilePath = file,
                        Manifest = manifest
                    };

                    var lk = (canon, label);
                    if (!frameMax.TryGetValue(lk, out int prev) || frameNum > prev)
                        frameMax[lk] = frameNum;
                }
            }
        }
    }

    private void ScanWeaponRoot(string wpnsDir)
    {
        foreach (string wpnDir in Directory.GetDirectories(wpnsDir))
        {
            string id = Path.GetFileName(wpnDir).Trim().ToUpperInvariant();
            string p1 = Path.Combine(wpnDir, "1.png");
            if (!string.IsNullOrEmpty(id) && File.Exists(p1) && !_weaponOverrides.ContainsKey(id))
                _weaponOverrides[id] = p1;
        }
        foreach (string png in Directory.GetFiles(wpnsDir, "*.png"))
        {
            string id = Path.GetFileNameWithoutExtension(png).Trim().ToUpperInvariant();
            if (!string.IsNullOrEmpty(id) && !_weaponOverrides.ContainsKey(id))
                _weaponOverrides[id] = png;
        }
    }

    private void ScanObjectRoot(string objsDir)
    {
        foreach (string objDir in Directory.GetDirectories(objsDir))
        {
            string type = Path.GetFileName(objDir).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(type)) continue;
            foreach (string png in Directory.GetFiles(objDir, "*.png"))
            {
                string stem = Path.GetFileNameWithoutExtension(png);
                if (int.TryParse(stem, out int f) && f >= 1)
                {
                    var key = (type, f);
                    if (!_objectOverrides.ContainsKey(key))
                        _objectOverrides[key] = png;
                }
            }
        }
    }

    private static LooseAnimManifest LoadAnimManifest(string path)
    {
        if (!File.Exists(path)) return new LooseAnimManifest();
        try
        {
            return JsonSerializer.Deserialize<LooseAnimManifest>(File.ReadAllText(path), JsonOpts) ?? new LooseAnimManifest();
        }
        catch
        {
            return new LooseAnimManifest();
        }
    }

    private void PackCharacterFramesToGpu(
        Dictionary<(string CharKey, string Label, int Frame), FrameSource> sources,
        Dictionary<(string CharKey, string Label), int> frameMax,
        Dictionary<string, CharacterPaletteDef?> paletteByCanonical)
    {
        var loaded = new List<(FrameSource Src, Image Img, float? SvgAx, float? SvgAy, float? SvgScale)>(sources.Count);
        try
        {
            foreach (var src in sources.Values)
            {
                if (src.FilePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    paletteByCanonical.TryGetValue(src.CharKey, out var pal);
                    var raster = SvgSpriteRasterizer.RasterizeFile(src.FilePath, pal);
                    if (raster == null || raster.Width <= 0 || raster.Height <= 0) continue;
                    Image svgImg = CustomCharacterAtlasCache.CreateRaylibImageFromRgba(raster.Rgba, raster.Width, raster.Height);
                    loaded.Add((src, svgImg, raster.AnchorX, raster.AnchorY, raster.Scale));
                    continue;
                }

                Image img = Raylib.LoadImage(src.FilePath);
                if (img.Width <= 0 || img.Height <= 0) continue;
                Raylib.ImageFormat(ref img, PixelFormat.UncompressedR8G8B8A8);
                loaded.Add((src, img, null, null, null));
            }

            if (loaded.Count == 0) return;

            // Sort tallest first for tight shelf packing
            loaded.Sort((a, b) => b.Img.Height.CompareTo(a.Img.Height));

            const int pageSize = 1024;
            var packer = new SpriteAtlasShelfPacker(pageSize, padding: 1);
            var placements = new List<(FrameSource Src, Image Img, PackedAtlasRect Rect, float? SvgAx, float? SvgAy, float? SvgScale)>(loaded.Count);
            foreach (var item in loaded)
            {
                if (packer.TryPack(item.Img.Width, item.Img.Height, out var rect))
                    placements.Add((item.Src, item.Img, rect, item.SvgAx, item.SvgAy, item.SvgScale));
            }

            var pageImages = new Image[packer.PageCount];
            for (int p = 0; p < packer.PageCount; p++)
            {
                pageImages[p] = Raylib.GenImageColor(pageSize, pageSize, Color.Blank);
                Raylib.ImageFormat(ref pageImages[p], PixelFormat.UncompressedR8G8B8A8);
            }

            try
            {
                foreach (var pl in placements)
                {
                    var srcRec = new Rectangle(0, 0, pl.Img.Width, pl.Img.Height);
                    var dstRec = new Rectangle(pl.Rect.X, pl.Rect.Y, pl.Img.Width, pl.Img.Height);
                    Raylib.ImageDraw(ref pageImages[pl.Rect.PageIndex], pl.Img, srcRec, dstRec, Color.White);
                }

                for (int p = 0; p < pageImages.Length; p++)
                {
                    Texture2D tex = Raylib.LoadTextureFromImage(pageImages[p]);
                    Raylib.SetTextureFilter(tex, TextureFilter.Point);
                    _atlasPages.Add(tex);
                }
            }
            finally
            {
                for (int p = 0; p < pageImages.Length; p++)
                    Raylib.UnloadImage(pageImages[p]);
            }

            foreach (var pl in placements)
            {
                var tex = _atlasPages[pl.Rect.PageIndex];
                var m = pl.Src.Manifest;
                double anchorXRaw = pl.SvgAx ?? m.AnchorX;
                double anchorYRaw = pl.SvgAy ?? m.AnchorY;
                float ax = m.NormalizedAnchor ? (float)(pl.Rect.Width * anchorXRaw) : (float)anchorXRaw;
                float ay = m.NormalizedAnchor ? (float)(pl.Rect.Height * anchorYRaw) : (float)anchorYRaw;
                double scaleRaw = pl.SvgScale ?? m.Scale;
                float scale = (float)Math.Clamp(scaleRaw <= 0 ? 1.0 : scaleRaw, 0.05, 8.0);
                int total = frameMax.GetValueOrDefault((pl.Src.CharKey, pl.Src.Label), pl.Src.Frame);
                _charLabelFrameCounts[(pl.Src.CharKey, pl.Src.Label)] = total;
                _charFrames[(pl.Src.CharKey, pl.Src.Label, pl.Src.Frame)] = new LoosePackedFrame(
                    tex,
                    new Rectangle(pl.Rect.X, pl.Rect.Y, pl.Rect.Width, pl.Rect.Height),
                    ax,
                    ay,
                    scale,
                    total);
            }
        }
        finally
        {
            foreach (var item in loaded)
                Raylib.UnloadImage(item.Img);
        }
    }

    private static string NormalizeKey(string s) => s.Trim().ToLowerInvariant().Replace(' ', '_');

    public void Dispose()
    {
        for (int i = 0; i < _atlasPages.Count; i++)
        {
            if (_atlasPages[i].Id != 0)
                Raylib.UnloadTexture(_atlasPages[i]);
        }
        _atlasPages.Clear();
        _charFrames.Clear();
        _charLabelFrameCounts.Clear();
        _weaponOverrides.Clear();
        _objectOverrides.Clear();
        _built = false;
    }
}
