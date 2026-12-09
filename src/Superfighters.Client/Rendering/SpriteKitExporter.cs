using System.Text.Json;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;

namespace Superfighters.Client.Rendering;

/// <summary>
/// Headless CPU-only exporter (no OpenGL window required) invoked via:
///   Superfighters.exe --export-sprites [--out sprite_kit]
/// Slices the 9 original 600x400 character atlases via sprite_database.json (zero FFDec clipping!)
/// plus clean reticle-free weapon sprites and premade objects into human-readable folders so
/// artists and modders can edit individual frames or author brand-new v2.0 animations (LEDGE_GRAB, etc.).
/// </summary>
public static class SpriteKitExporter
{
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true
    };

    public static int Export(GameContentRegistry content, string outputDir)
    {
        string outRoot = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(outRoot);
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        Console.WriteLine($"[EXPORT-SPRITES] Exporting readable sprite kit to: {outRoot}");

        var atlasImages = new Dictionary<int, Image>();
        var subSprites = new Dictionary<int, SubSpriteDef>();
        foreach (var kv in content.SpriteDatabase.SubSprites)
            if (int.TryParse(kv.Key, out int id))
                subSprites[id] = kv.Value;

        int charFramesExported = 0;
        int weaponsExported = 0;
        int objectsExported = 0;

        try
        {
            Image? GetAtlas(int bitmapId)
            {
                if (atlasImages.TryGetValue(bitmapId, out var cached))
                    return cached.Width > 0 ? cached : null;
                string? path = content.ResolveAssetPath($"images/{bitmapId}.png");
                if (path == null || !File.Exists(path))
                {
                    atlasImages[bitmapId] = default;
                    return null;
                }
                var img = Raylib.LoadImage(path);
                if (img.Width > 0 && img.Height > 0)
                    Raylib.ImageFormat(ref img, PixelFormat.UncompressedR8G8B8A8);
                atlasImages[bitmapId] = img;
                return img.Width > 0 ? img : null;
            }

            // 1. Export all playable characters as characters/<name>/<ANIM>/<frame>.png + anim.json
            foreach (var ch in content.Characters.Values.OrderBy(c => c.Id))
            {
                if (!content.SpriteDatabase.Characters.TryGetValue(ch.SpriteKey, out var charSprite))
                    continue;

                string folderName = SanitizeFolder(string.IsNullOrWhiteSpace(ch.Name) ? ch.Key : ch.Name);
                string charOutDir = Path.Combine(outRoot, "characters", folderName);
                Directory.CreateDirectory(charOutDir);

                var charManifest = new ExportedCharacterManifest
                {
                    CharacterId = ch.Id,
                    Key = ch.Key,
                    Name = ch.Name,
                    SpriteKey = ch.SpriteKey
                };

                foreach (var lblKv in charSprite.Labels.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    string label = lblKv.Key.ToUpperInvariant();
                    var lblDef = lblKv.Value;

                    var layers = new List<(SubSpriteDef Sub, SpriteMatrixDef? Matrix)>();
                    if (lblDef.Layers.Count > 0)
                    {
                        foreach (var l in lblDef.Layers.OrderBy(x => x.Depth))
                            if (subSprites.TryGetValue(l.ChildId, out var ls))
                                layers.Add((ls, l.Matrix));
                    }
                    else if (lblDef.ChildId.HasValue && subSprites.TryGetValue(lblDef.ChildId.Value, out var single))
                    {
                        layers.Add((single, lblDef.Matrix));
                    }

                    if (layers.Count == 0) continue;
                    int totalFrames = layers.Max(x => Math.Max(1, x.Sub.Frames.Count));

                    // Compute unified bounding box around feet origin (0,0) across all frames of this animation
                    double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
                    double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
                    WeaponSocketsDef? foundSockets = null;

                    for (int f = 1; f <= totalFrames; f++)
                    {
                        foreach (var (sub, mat) in layers)
                        {
                            foundSockets ??= sub.Sockets;
                            var slices = GetSlices(sub, f);
                            if (slices == null) continue;
                            double mx = mat?.X ?? 0;
                            double my = mat?.Y ?? 0;
                            double sx = Math.Abs(mat?.ScaleX ?? 1.0);
                            double sy = Math.Abs(mat?.ScaleY ?? 1.0);
                            foreach (var sl in slices)
                            {
                                double x0 = mx + sl.DstX * sx;
                                double y0 = my + sl.DstY * sy;
                                double x1 = x0 + sl.DstW * sx;
                                double y1 = y0 + sl.DstH * sy;
                                if (x0 < minX) minX = x0;
                                if (y0 < minY) minY = y0;
                                if (x1 > maxX) maxX = x1;
                                if (y1 > maxY) maxY = y1;
                            }
                        }
                    }

                    if (!double.IsFinite(minX) || maxX <= minX || maxY <= minY)
                        continue;

                    int pad = 2;
                    int boxMinX = (int)Math.Floor(minX) - pad;
                    int boxMinY = (int)Math.Floor(minY) - pad;
                    int canvasW = Math.Clamp((int)Math.Ceiling(maxX) + pad - boxMinX, 4, 256);
                    int canvasH = Math.Clamp((int)Math.Ceiling(maxY) + pad - boxMinY, 4, 256);

                    string animDir = Path.Combine(charOutDir, SanitizeFolder(label).ToUpperInvariant());
                    Directory.CreateDirectory(animDir);

                    int exportedForLabel = 0;
                    for (int f = 1; f <= totalFrames; f++)
                    {
                        Image canvas = Raylib.GenImageColor(canvasW, canvasH, Color.Blank);
                        Raylib.ImageFormat(ref canvas, PixelFormat.UncompressedR8G8B8A8);
                        try
                        {
                            bool drew = false;
                            foreach (var (sub, mat) in layers)
                            {
                                var slices = GetSlices(sub, f);
                                if (slices == null) continue;
                                double mx = mat?.X ?? 0;
                                double my = mat?.Y ?? 0;
                                double sx = Math.Abs(mat?.ScaleX ?? 1.0);
                                double sy = Math.Abs(mat?.ScaleY ?? 1.0);
                                foreach (var sl in slices)
                                {
                                    var atlas = GetAtlas(sl.BitmapId);
                                    if (!atlas.HasValue) continue;
                                    Image patch = Raylib.ImageFromImage(atlas.Value, new Rectangle(sl.SrcX, sl.SrcY, sl.SrcW, sl.SrcH));
                                    try
                                    {
                                        if (sl.FlipX) Raylib.ImageFlipHorizontal(ref patch);
                                        if (sl.FlipY) Raylib.ImageFlipVertical(ref patch);
                                        float dx = (float)(mx + sl.DstX * sx - boxMinX);
                                        float dy = (float)(my + sl.DstY * sy - boxMinY);
                                        float dw = (float)(sl.DstW * sx);
                                        float dh = (float)(sl.DstH * sy);
                                        Raylib.ImageDraw(ref canvas, patch, new Rectangle(0, 0, patch.Width, patch.Height), new Rectangle(dx, dy, dw, dh), Color.White);
                                        drew = true;
                                    }
                                    finally
                                    {
                                        Raylib.UnloadImage(patch);
                                    }
                                }
                            }

                            if (drew)
                            {
                                Raylib.ExportImage(canvas, Path.Combine(animDir, $"{f}.png"));
                                exportedForLabel++;
                                charFramesExported++;
                            }
                        }
                        finally
                        {
                            Raylib.UnloadImage(canvas);
                        }
                    }

                    if (exportedForLabel > 0)
                    {
                        charManifest.Animations[label] = exportedForLabel;
                        var animMeta = new LooseAnimManifest
                        {
                            AnchorX = -boxMinX,
                            AnchorY = -boxMinY,
                            NormalizedAnchor = false,
                            Scale = 1.0,
                            Fps = 24.0,
                            Loop = label is "IDLE" or "WALK" or "RUN" or "SPRINT" or "CLIMB" or "FALL",
                            Sockets = foundSockets
                        };
                        File.WriteAllText(Path.Combine(animDir, "anim.json"), JsonSerializer.Serialize(animMeta, PrettyJson));
                    }
                }

                File.WriteAllText(Path.Combine(charOutDir, "character_manifest.json"), JsonSerializer.Serialize(charManifest, PrettyJson));
            }

            // 2. Export clean ground weapons as weapons/<id>/1.png
            foreach (var w in content.Weapons.Values.OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(w.SpriteFolder)) continue;
                string folder = w.SpriteFolder.TrimStart('/', '\\').TrimEnd('/', '\\').Replace('\\', '/');
                if (folder.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                    folder = folder["assets/".Length..];

                string? full1 = content.ResolveAssetPath($"{folder}/1.png");
                if (full1 == null || !File.Exists(full1)) continue;
                string? full2 = content.ResolveAssetPath($"{folder}/2.png");

                Image img1 = Raylib.LoadImage(full1);
                if (img1.Width <= 0 || img1.Height <= 0) continue;
                try
                {
                    Raylib.ImageFormat(ref img1, PixelFormat.UncompressedR8G8B8A8);
                    if (full2 != null && File.Exists(full2))
                    {
                        Image img2 = Raylib.LoadImage(full2);
                        try
                        {
                            if (img2.Width == img1.Width && img2.Height == img1.Height)
                            {
                                Raylib.ImageFormat(ref img2, PixelFormat.UncompressedR8G8B8A8);
                                for (int y = 0; y < img1.Height; y++)
                                    for (int x = 0; x < img1.Width; x++)
                                        if (Raylib.GetImageColor(img2, x, y).A > 0)
                                            Raylib.ImageDrawPixel(ref img1, x, y, Color.Blank);
                            }
                        }
                        finally { Raylib.UnloadImage(img2); }
                    }

                    int minX = img1.Width, minY = img1.Height, maxX = -1, maxY = -1;
                    for (int y = 0; y < img1.Height; y++)
                        for (int x = 0; x < img1.Width; x++)
                            if (Raylib.GetImageColor(img1, x, y).A > 0)
                            {
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;
                            }

                    if (maxX >= minX && maxY >= minY)
                        Raylib.ImageCrop(ref img1, new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1));

                    string wDir = Path.Combine(outRoot, "weapons", SanitizeFolder(w.Id));
                    Directory.CreateDirectory(wDir);
                    Raylib.ExportImage(img1, Path.Combine(wDir, "1.png"));
                    weaponsExported++;
                }
                finally { Raylib.UnloadImage(img1); }
            }

            // 3. Export premade map objects as objects/<type>/<frame>.png
            foreach (var obj in content.PremadeObjects.Values.OrderBy(x => x.Type, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(obj.SpriteFolder)) continue;
                string folder = obj.SpriteFolder.TrimStart('/', '\\').TrimEnd('/', '\\').Replace('\\', '/');
                if (folder.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                    folder = folder["assets/".Length..];

                string? p1 = content.ResolveAssetPath($"{folder}/1.png");
                if (p1 == null || !File.Exists(p1)) continue;

                string oDir = Path.Combine(outRoot, "objects", SanitizeFolder(obj.Type));
                Directory.CreateDirectory(oDir);
                for (int f = 1; f <= 8; f++)
                {
                    string? pf = content.ResolveAssetPath($"{folder}/{f}.png");
                    if (pf == null || !File.Exists(pf)) break;
                    File.Copy(pf, Path.Combine(oDir, $"{f}.png"), overwrite: true);
                }
                objectsExported++;
            }

            File.WriteAllText(Path.Combine(outRoot, "README.txt"),
                "Superfighters Remake — Readable Local Sprite Kit\r\n" +
                "================================================\r\n" +
                "DO NOT commit extracted original Flash sprites to GitHub (/sprite_kit/ is gitignored).\r\n\r\n" +
                "How to override ANY animation frame or add a brand-new v2.0 animation (e.g. LEDGE_GRAB):\r\n" +
                "  1. Copy one animation folder (e.g. characters/boris/IDLE) into:\r\n" +
                "       mods/my-mod/sprites/characters/boris/IDLE/\r\n" +
                "  2. Edit 1.png (and optional anim.json anchorX/anchorY) in Aseprite/Photoshop/Piskel.\r\n" +
                "  3. Create mods/my-mod/mod.json with { \"Id\": \"my-mod\", \"Name\": \"My Skin\", \"Version\": \"1.0.0\" }.\r\n" +
                "  4. Launch Superfighters! Loose PNGs are packed automatically into a fast GPU atlas at preload.\r\n\r\n" +
                "Weapons & objects also work the same way:\r\n" +
                "  mods/my-mod/sprites/weapons/pistol/1.png   (auto-receives the 1px rim outline!)\r\n" +
                "  mods/my-mod/sprites/objects/crate/1.png\r\n");

            Console.WriteLine($"[EXPORT-SPRITES][OK] Exported {charFramesExported} character frames, {weaponsExported} clean weapons, {objectsExported} premade objects.");
            return 0;
        }
        finally
        {
            foreach (var img in atlasImages.Values)
                if (img.Width > 0) Raylib.UnloadImage(img);
        }
    }

    /// <summary>
    /// Exports the 73 canonical unique poses per built-in fighter (1..8) as compact, human-readable
    /// Pixel-Vector .svg files grouped by semantic body-part slot (&lt;g data-slot="skin|torso|sleeves|hair|..."&gt;).
    /// Zero PNGs generated! Invoked via: Superfighters.exe --export-sprites --format svg [--out sprite_kit_svg]
    /// </summary>
    public static int ExportSvgPoses(GameContentRegistry content, string outputDir)
    {
        string outRoot = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(outRoot);
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        Console.WriteLine($"[EXPORT-SPRITES] Exporting semantic Pixel-Vector SVG pose kit (77 unique poses/fighter) to: {outRoot}");

        using var cache = new CustomCharacterAtlasCache(content);
        if (!cache.EnsureBaseDataLoaded())
        {
            Console.Error.WriteLine("[EXPORT-SPRITES][ERROR] Could not locate base 600x400 character atlases under assets/images/.");
            return 1;
        }

        var catalog = cache.Catalog;
        int totalSvgs = 0;
        for (int id = 1; id <= 8; id++)
        {
            string name = content.Characters.TryGetValue(id, out var ch) ? ch.Name : $"char_{id}";
            string folder = SanitizeFolder(name);
            string posesDir = Path.Combine(outRoot, "characters", folder, "poses");
            Directory.CreateDirectory(posesDir);

            foreach (var pose in catalog.Poses)
            {
                if (!cache.TryExtractBuiltInPose(id, pose, out byte[] rgba, out var slots))
                    continue;
                string svg = SvgSpriteRasterizer.ExportRgbaToPixelSvg(
                    pose.SrcW, pose.SrcH, rgba, slots,
                    isOverlay: false,
                    baseCharacter: CharacterPoseCatalog.BuiltInSpriteKeys[id - 1]);
                File.WriteAllText(Path.Combine(posesDir, $"{pose.Id}.svg"), svg);
                totalSvgs++;
            }
        }

        string indexJson = JsonSerializer.Serialize(catalog.Poses.Select(p => new
        {
            p.Index,
            p.Id,
            p.SrcX,
            p.SrcY,
            p.SrcW,
            p.SrcH,
            p.PrimaryLabel,
            p.PrimaryFrame,
            p.Category,
            p.IsWeaponLayer,
            p.UsedByLabels
        }), PrettyJson);
        File.WriteAllText(Path.Combine(outRoot, "poses_index.json"), indexJson);

        Console.WriteLine($"[EXPORT-SPRITES][OK] Exported {totalSvgs} semantic .svg pose files ({catalog.Poses.Count} unique poses x 8 fighters) + poses_index.json.");
        return 0;
    }

    private static List<AtlasSliceDef>? GetSlices(SubSpriteDef sub, int frameNumber)
    {
        if (sub.Frames.Count == 0) return null;
        int idx = Math.Clamp(frameNumber - 1, 0, sub.Frames.Count - 1);
        var slices = sub.Frames[idx].Slices;
        return slices is { Count: > 0 } ? slices : null;
    }

    private static string SanitizeFolder(string name)
    {
        string clean = name.Trim().ToLowerInvariant().Replace(' ', '_');
        foreach (char c in Path.GetInvalidFileNameChars())
            clean = clean.Replace(c, '_');
        return string.IsNullOrEmpty(clean) ? "unnamed" : clean;
    }
}
