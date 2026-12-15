using System.Numerics;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client.Rendering;

/// <summary>
/// Renders Superfighters world using the original Flash PNG assets and exact affine matrices
/// from content/base/characters/sprite_database.json (characters, weapons, dynamic props,
/// projectiles, sniper lasers, fires, explosions, and particles).
/// </summary>
public sealed partial class FlashSpriteRenderer : IDisposable
{
    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Texture2D?> _atlasTextures = new();
    private readonly Dictionary<(string Folder, int Frame), Texture2D?> _folderFrameCache = new();
    private readonly Dictionary<string, Texture2D?> _cleanWeaponCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, SubSpriteDef> _subSpritesById = new();
    private readonly Dictionary<string, CharacterDef> _charactersBySpriteKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly LooseSpriteAtlas _looseAtlas = new();
    private readonly CustomCharacterAtlasCache _customAtlasCache;
    private Texture2D? _activeAtlasOverride;
    private readonly HashSet<int> _highlightedWeapons = new();
    private readonly HashSet<string> _reportedMissing = new(StringComparer.OrdinalIgnoreCase);
    private bool _looseAtlasBuilt;

    public int LoadedTextureCount => _textures.Values.Count(t => t.HasValue && t.Value.Id > 0);
    public int LoadedAtlasCount => _atlasTextures.Values.Count(t => t.HasValue && t.Value.Id > 0) + _looseAtlas.DynamicAtlasPageCount + _customAtlasCache.BakedAtlasCount;
    public int LooseOverrideFrameCount => _looseAtlas.PackedCharacterFrames;
    public int MissingSpriteCount => _reportedMissing.Count;
    public CustomCharacterAtlasCache CustomAtlasCache => _customAtlasCache;

    public FlashSpriteRenderer(GameContentRegistry content, TelemetryLogger? telemetry = null)
    {
        _content = content;
        _telemetry = telemetry;
        _customAtlasCache = new CustomCharacterAtlasCache(content);
        RebuildSubSpriteIndex();
        RebuildCharacterSpriteKeyIndex();
    }

    /// <summary>
    /// Refreshes loose (.png/.svg) and custom character baked atlases after saving/editing a fighter mod.
    /// </summary>
    public void ReloadCustomCharacters()
    {
        _customAtlasCache.InvalidateAllCustomTextures();
        _looseAtlas.Build(_content);
        _looseAtlasBuilt = true;
        RebuildCharacterSpriteKeyIndex();
    }

    private void RebuildCharacterSpriteKeyIndex()
    {
        _charactersBySpriteKey.Clear();
        foreach (var ch in _content.Characters.Values)
        {
            if (!string.IsNullOrWhiteSpace(ch.SpriteKey))
                _charactersBySpriteKey[ch.SpriteKey] = ch;
        }
    }

    private void RebuildSubSpriteIndex()
    {
        _subSpritesById.Clear();
        foreach (var kv in _content.SpriteDatabase.SubSprites)
        {
            if (int.TryParse(kv.Key, out int id))
                _subSpritesById[id] = kv.Value;
        }
    }

    private bool TryGetSubSprite(int childId, out SubSpriteDef sub)
    {
        if (_subSpritesById.TryGetValue(childId, out sub!))
            return true;
        if (_content.SpriteDatabase.SubSprites.TryGetValue(childId.ToString(), out sub!))
        {
            _subSpritesById[childId] = sub;
            return true;
        }
        return false;
    }

    private Texture2D? GetOrLoadAtlasTexture(int bitmapId)
    {
        if (_atlasTextures.TryGetValue(bitmapId, out var cached))
            return cached;
        var tex = GetOrLoadTexture($"images/{bitmapId}.png", reportMissing: true);
        _atlasTextures[bitmapId] = tex;
        return tex;
    }

    private Texture2D? GetOrLoadFolderFrame(string folder, int frame, bool reportMissing = false)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var key = (folder, frame);
        if (_folderFrameCache.TryGetValue(key, out var cached))
            return cached;
        string trimmed = folder.TrimStart('/', '\\').TrimEnd('/', '\\');
        var tex = GetOrLoadTexture($"{trimmed}/{frame}.png", reportMissing);
        _folderFrameCache[key] = tex;
        return tex;
    }

    private static List<AtlasSliceDef>? GetFrameAtlasSlices(SubSpriteDef sub, int frameNumber)
    {
        if (sub.Frames.Count == 0) return null;
        int idx = Math.Clamp(frameNumber - 1, 0, sub.Frames.Count - 1);
        var slices = sub.Frames[idx].Slices;
        return slices is { Count: > 0 } ? slices : null;
    }

    private bool DrawAtlasSlicesRotated(
        List<AtlasSliceDef> slices,
        float pivotX,
        float pivotY,
        double absSx,
        double absSy,
        bool flipX,
        float rotationDeg,
        Color tint,
        double localPivotX = 0.0,
        double localPivotY = 0.0)
    {
        bool drewAny = false;
        for (int i = 0; i < slices.Count; i++)
        {
            var s = slices[i];
            var atlasTex = _activeAtlasOverride ?? GetOrLoadAtlasTexture(s.BitmapId);
            if (!atlasTex.HasValue) return false;

            bool sliceFlipX = flipX ^ s.FlipX;
            float drawW = (float)(s.DstW * absSx);
            float drawH = (float)(s.DstH * absSy);
            float origX = !flipX
                ? (float)((localPivotX - s.DstX) * absSx)
                : (float)((s.DstX + s.DstW - localPivotX) * absSx);
            float origY = (float)((localPivotY - s.DstY) * absSy);

            var src = new Rectangle(
                s.SrcX,
                s.SrcY,
                sliceFlipX ? -s.SrcW : s.SrcW,
                s.FlipY ? -s.SrcH : s.SrcH);
            var dst = new Rectangle(pivotX, pivotY, drawW, drawH);
            Raylib.DrawTexturePro(atlasTex.Value, src, dst, new Vector2(origX, origY), rotationDeg, tint);
            drewAny = true;
        }
        return drewAny;
    }

    private bool DrawAtlasSlicesWorld(
        List<AtlasSliceDef> slices,
        double posX,
        double posY,
        double mx,
        double my,
        double absSx,
        double absSy,
        bool flipX,
        Color tint)
    {
        bool drewAny = false;
        for (int i = 0; i < slices.Count; i++)
        {
            var s = slices[i];
            var atlasTex = _activeAtlasOverride ?? GetOrLoadAtlasTexture(s.BitmapId);
            if (!atlasTex.HasValue) return false;

            bool sliceFlipX = flipX ^ s.FlipX;
            float drawW = (float)(s.DstW * absSx);
            float drawH = (float)(s.DstH * absSy);
            double worldTop = posY + my + s.DstY * absSy;
            double worldLeft = !flipX
                ? posX + mx + s.DstX * absSx
                : posX - (mx + (s.DstX + s.DstW) * absSx);

            var src = new Rectangle(
                s.SrcX,
                s.SrcY,
                sliceFlipX ? -s.SrcW : s.SrcW,
                s.FlipY ? -s.SrcH : s.SrcH);
            var dst = new Rectangle((float)worldLeft, (float)worldTop, drawW, drawH);
            Raylib.DrawTexturePro(atlasTex.Value, src, dst, Vector2.Zero, 0f, tint);
            drewAny = true;
        }
        return drewAny;
    }

    private Texture2D? GetOrLoadTexture(string relativePath, bool reportMissing = true)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        string key = relativePath.TrimStart('/', '\\').Replace('\\', '/');
        if (key.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
            key = key.Substring("assets/".Length);

        if (_textures.TryGetValue(key, out var cached))
            return cached;

        string? fullPath = _content.ResolveAssetPath(key);
        if (fullPath == null || !File.Exists(fullPath))
        {
            _textures[key] = null;
            if (reportMissing && _reportedMissing.Add(key))
            {
                _telemetry?.Log(0, "client", "missing_sprite", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["spritePath"] = key });
            }
            return null;
        }

        Texture2D tex = Raylib.LoadTexture(fullPath);
        if (tex.Id == 0)
        {
            _textures[key] = null;
            if (reportMissing && _reportedMissing.Add(key))
            {
                _telemetry?.Log(0, "client", "missing_sprite", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["spritePath"] = key, ["reason"] = "gpu_load_failed" });
            }
            return null;
        }

        Raylib.SetTextureFilter(tex, TextureFilter.Point);
        _textures[key] = tex;
        return tex;
    }

    /// <summary>
    /// Loads a ground weapon sprite with the baked Flash pickup reticle ([ ]) stripped out
    /// by subtracting frame 2's indicator alpha mask and cropping tightly to the weapon pixels.
    /// Keeps decompiled/ untouched while aligning weapon center flush to the Box2D body.
    /// </summary>
    private Texture2D? GetOrLoadCleanWeaponTexture(string spriteFolder)
    {
        if (string.IsNullOrWhiteSpace(spriteFolder)) return null;
        if (_cleanWeaponCache.TryGetValue(spriteFolder, out var fastCached))
            return fastCached;

        string folder = spriteFolder.TrimStart('/', '\\').TrimEnd('/', '\\').Replace('\\', '/');
        if (folder.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
            folder = folder.Substring("assets/".Length);

        string cacheKey = $"clean_wpn:{folder}";
        if (_textures.TryGetValue(cacheKey, out var cached))
        {
            _cleanWeaponCache[spriteFolder] = cached;
            return cached;
        }

        string rel1 = $"{folder}/1.png";
        string? full1 = _content.ResolveAssetPath(rel1);
        if (full1 == null || !File.Exists(full1))
        {
            _textures[cacheKey] = null;
            return GetOrLoadTexture(rel1, reportMissing: true);
        }

        string? full2 = _content.ResolveAssetPath($"{folder}/2.png");
        return GetOrLoadOutlinedWeaponFromFile(cacheKey, full1, full2, spriteFolder);
    }

    private Texture2D? GetOrLoadOutlinedWeaponFromFile(string cacheKey, string full1, string? full2, string? fastKey = null)
    {
        if (_textures.TryGetValue(cacheKey, out var already))
            return already;

        Image img1 = Raylib.LoadImage(full1);
        if (img1.Width <= 0 || img1.Height <= 0)
        {
            _textures[cacheKey] = null;
            return null;
        }
        Raylib.ImageFormat(ref img1, PixelFormat.UncompressedR8G8B8A8);

        Image? img2 = null;
        if (full2 != null && File.Exists(full2))
        {
            var loaded2 = Raylib.LoadImage(full2);
            if (loaded2.Width == img1.Width && loaded2.Height == img1.Height)
            {
                Raylib.ImageFormat(ref loaded2, PixelFormat.UncompressedR8G8B8A8);
                img2 = loaded2;
            }
            else if (loaded2.Width > 0)
            {
                Raylib.UnloadImage(loaded2);
            }
        }

        int minX = img1.Width, minY = img1.Height, maxX = -1, maxY = -1;
        for (int y = 0; y < img1.Height; y++)
        {
            for (int x = 0; x < img1.Width; x++)
            {
                Color c1 = Raylib.GetImageColor(img1, x, y);
                if (c1.A == 0) continue;

                if (img2.HasValue && Raylib.GetImageColor(img2.Value, x, y).A > 0)
                {
                    Raylib.ImageDrawPixel(ref img1, x, y, Color.Blank);
                    continue;
                }

                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }

        if (img2.HasValue)
            Raylib.UnloadImage(img2.Value);

        if (maxX >= minX && maxY >= minY)
        {
            int cw = maxX - minX + 1;
            int ch = maxY - minY + 1;
            Raylib.ImageCrop(ref img1, new Rectangle(minX, minY, cw, ch));

            // Add 1px padding + crisp subtle outer rim outline so dark guns pop over black map backgrounds (e.g. Storage)
            bool[,] opaque = new bool[cw, ch];
            Color[,] pixels = new Color[cw, ch];
            for (int y = 0; y < ch; y++)
            {
                for (int x = 0; x < cw; x++)
                {
                    Color pc = Raylib.GetImageColor(img1, x, y);
                    pixels[x, y] = pc;
                    opaque[x, y] = pc.A > 20;
                }
            }

            Image outlined = Raylib.GenImageColor(cw + 2, ch + 2, Color.Blank);
            Raylib.ImageFormat(ref outlined, PixelFormat.UncompressedR8G8B8A8);
            var rimCardinal = new Color((byte)215, (byte)230, (byte)245, (byte)165);
            var rimDiagonal = new Color((byte)215, (byte)230, (byte)245, (byte)70);

            for (int oy = 0; oy < ch + 2; oy++)
            {
                for (int ox = 0; ox < cw + 2; ox++)
                {
                    int sx = ox - 1;
                    int sy = oy - 1;
                    if (sx >= 0 && sx < cw && sy >= 0 && sy < ch && opaque[sx, sy])
                        continue;

                    bool card =
                        (sx - 1 >= 0 && sx - 1 < cw && sy >= 0 && sy < ch && opaque[sx - 1, sy]) ||
                        (sx + 1 >= 0 && sx + 1 < cw && sy >= 0 && sy < ch && opaque[sx + 1, sy]) ||
                        (sx >= 0 && sx < cw && sy - 1 >= 0 && sy - 1 < ch && opaque[sx, sy - 1]) ||
                        (sx >= 0 && sx < cw && sy + 1 >= 0 && sy + 1 < ch && opaque[sx, sy + 1]);
                    if (card)
                    {
                        Raylib.ImageDrawPixel(ref outlined, ox, oy, rimCardinal);
                        continue;
                    }

                    bool diag =
                        (sx - 1 >= 0 && sx - 1 < cw && sy - 1 >= 0 && sy - 1 < ch && opaque[sx - 1, sy - 1]) ||
                        (sx + 1 >= 0 && sx + 1 < cw && sy - 1 >= 0 && sy - 1 < ch && opaque[sx + 1, sy - 1]) ||
                        (sx - 1 >= 0 && sx - 1 < cw && sy + 1 >= 0 && sy + 1 < ch && opaque[sx - 1, sy + 1]) ||
                        (sx + 1 >= 0 && sx + 1 < cw && sy + 1 >= 0 && sy + 1 < ch && opaque[sx + 1, sy + 1]);
                    if (diag)
                    {
                        Raylib.ImageDrawPixel(ref outlined, ox, oy, rimDiagonal);
                    }
                }
            }

            for (int y = 0; y < ch; y++)
            {
                for (int x = 0; x < cw; x++)
                {
                    if (pixels[x, y].A > 0)
                        Raylib.ImageDrawPixel(ref outlined, x + 1, y + 1, pixels[x, y]);
                }
            }

            Raylib.UnloadImage(img1);
            img1 = outlined;
        }

        Texture2D tex = Raylib.LoadTextureFromImage(img1);
        Raylib.UnloadImage(img1);

        if (tex.Id == 0)
        {
            _textures[cacheKey] = null;
            return null;
        }

        Raylib.SetTextureFilter(tex, TextureFilter.Point);
        _textures[cacheKey] = tex;
        if (fastKey != null) _cleanWeaponCache[fastKey] = tex;
        return tex;
    }

    private Texture2D? GetOrLoadDirectFileTexture(string fullPath)
    {
        string key = $"abs:{fullPath}";
        if (_textures.TryGetValue(key, out var cached))
            return cached;
        if (!File.Exists(fullPath))
        {
            _textures[key] = null;
            return null;
        }
        Texture2D tex = Raylib.LoadTexture(fullPath);
        if (tex.Id == 0)
        {
            _textures[key] = null;
            return null;
        }
        Raylib.SetTextureFilter(tex, TextureFilter.Point);
        _textures[key] = tex;
        return tex;
    }

    private readonly RenderPlayerState _portraitScratch = new();

    public Texture2D? GetOrLoadUiTexture(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        return GetOrLoadTexture(relativePath, reportMissing: false);
    }

    public Texture2D? GetOrLoadMapPreview(MapDef map)
    {
        string? rel = !string.IsNullOrWhiteSpace(map.ThumbnailImage) ? map.ThumbnailImage : map.BackgroundImage;
        return string.IsNullOrWhiteSpace(rel) ? null : GetOrLoadTexture(rel, reportMissing: false);
    }

    /// <summary>
    /// Renders a crisp aspect-fitted map thumbnail preserving authentic Flash SkyColorHex (#000080)
    /// and far skyline BackdropImage (Rooftops / PoliceStation) behind transparent foreground art.
    /// </summary>
    public void DrawMapPreview(MapDef map, Rectangle dst)
    {
        int sx = Math.Max(0, (int)MathF.Floor(dst.X));
        int sy = Math.Max(0, (int)MathF.Floor(dst.Y));
        int sw = Math.Max(1, (int)MathF.Ceiling(dst.Width));
        int sh = Math.Max(1, (int)MathF.Ceiling(dst.Height));

        Raylib.BeginScissorMode(sx, sy, sw, sh);
        Color sky = (!string.IsNullOrWhiteSpace(map.SkyColorHex) && TryParseHexColor(map.SkyColorHex, out var parsed))
            ? parsed
            : new Color(6, 8, 12, 255);
        Raylib.DrawRectangle(sx, sy, sw, sh, sky);

        var bg = GetOrLoadMapPreview(map);
        if (bg.HasValue && bg.Value.Width > 0 && bg.Value.Height > 0)
        {
            float scale = MathF.Min(dst.Width / bg.Value.Width, dst.Height / bg.Value.Height);
            float drawW = bg.Value.Width * scale;
            float drawH = bg.Value.Height * scale;
            float ox = dst.X + (dst.Width - drawW) * 0.5f;
            float oy = dst.Y + (dst.Height - drawH) * 0.5f;

            if (!string.IsNullOrWhiteSpace(map.BackdropImage))
            {
                var bd = GetOrLoadTexture(map.BackdropImage, reportMissing: false);
                if (bd.HasValue)
                {
                    Raylib.DrawTexturePro(
                        bd.Value,
                        new Rectangle(0, 0, bd.Value.Width, bd.Value.Height),
                        new Rectangle(
                            ox + (float)map.BackdropOffsetX * scale,
                            oy + (float)map.BackdropOffsetY * scale,
                            bd.Value.Width * scale,
                            bd.Value.Height * scale),
                        Vector2.Zero, 0f, Color.White);
                }
            }

            Raylib.DrawTexturePro(
                bg.Value,
                new Rectangle(0, 0, bg.Value.Width, bg.Value.Height),
                new Rectangle(ox, oy, drawW, drawH),
                Vector2.Zero, 0f, Color.White);

            if (!string.IsNullOrWhiteSpace(map.BottomFillHex) && TryParseHexColor(map.BottomFillHex, out var botCol))
            {
                float fillTop = oy + (float)(map.BottomFillStartY - (1.0 + map.BackgroundOffsetY)) * scale;
                if (fillTop < dst.Y + dst.Height)
                    Raylib.DrawRectangleRec(new Rectangle(dst.X, fillTop, dst.Width, (dst.Y + dst.Height) - fillTop), botCol);
            }

            if (map.ForegroundRects.Count > 0)
            {
                float bgOffX = (float)(1.0 + map.BackgroundOffsetX);
                float bgOffY = (float)(1.0 + map.BackgroundOffsetY);
                for (int i = 0; i < map.ForegroundRects.Count; i++)
                {
                    var fr = map.ForegroundRects[i];
                    if (string.IsNullOrWhiteSpace(fr.ColorHex) || !TryParseHexColor(fr.ColorHex, out var fgCol))
                        continue;
                    Raylib.DrawRectangleRec(
                        new Rectangle(
                            ox + (float)(fr.X - bgOffX) * scale,
                            oy + (float)(fr.Y - bgOffY) * scale,
                            (float)fr.Width * scale,
                            (float)fr.Height * scale),
                        fgCol);
                }
            }
        }
        Raylib.EndScissorMode();
    }

    /// <summary>
    /// Renders an actual animated fighter sprite centered inside a UI portrait tile (mirroring Flash Sprite_2145).
    /// Supports both base 600x400 GPU atlases and Tier 1/2 loose folder mod overrides seamlessly!
    /// </summary>

    public int PreloadMatchAssets(MapDef map, bool allCharacterFrames = true)
    {
        int verified = 0;

        // 0. Build hybrid 3-tier loose folder sprite atlas once (mods/ -> assets/custom/ -> base 600x400 atlas)
        if (!_looseAtlasBuilt)
        {
            _looseAtlas.Build(_content);
            _looseAtlasBuilt = true;
        }

        // 1. Map background (+ optional foreground overlay)
        if (!string.IsNullOrWhiteSpace(map.BackdropImage))
        {
            if (GetOrLoadTexture(map.BackdropImage, reportMissing: false).HasValue) verified++;
        }
        if (!string.IsNullOrWhiteSpace(map.BackgroundImage))
        {
            if (GetOrLoadTexture(map.BackgroundImage).HasValue) verified++;
        }
        if (!string.IsNullOrWhiteSpace(map.ForegroundImage))
        {
            if (GetOrLoadTexture(map.ForegroundImage, reportMissing: false).HasValue) verified++;
        }
        foreach (var prop in map.AmbientProps)
        {
            foreach (string imgPath in prop.ImagePaths)
            {
                if (!string.IsNullOrWhiteSpace(imgPath) && GetOrLoadTexture(imgPath).HasValue)
                    verified++;
            }
        }
        foreach (var btn in map.Buttons)
        {
            if (string.IsNullOrWhiteSpace(btn.SpriteFolder)) continue;
            if (GetOrLoadFolderFrame(btn.SpriteFolder, 1, reportMissing: true).HasValue) verified++;
            if (GetOrLoadFolderFrame(btn.SpriteFolder, 2, reportMissing: true).HasValue) verified++;
        }

        // 2. All registered characters (resolving custom #9..#255 fighters through their built-in base atlas!) + burnt/blood overlays
        var spriteKeysToPreload = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ch in _content.Characters.Values)
        {
            if (_content.SpriteDatabase.Characters.ContainsKey(ch.SpriteKey))
                spriteKeysToPreload.Add(ch.SpriteKey);
            else
                spriteKeysToPreload.Add(ch.ResolveBaseSpriteKey(_content.SpriteDatabase));

            if (_customAtlasCache.NeedsCustomAtlas(ch))
                _customAtlasCache.TryGetAtlasForDraw(ch, "IDLE", 1);
        }
        if (_content.SpriteDatabase.Characters.ContainsKey("player_burnt")) spriteKeysToPreload.Add("player_burnt");
        if (_content.SpriteDatabase.Characters.ContainsKey("player_blood")) spriteKeysToPreload.Add("player_blood");

        foreach (string spriteKey in spriteKeysToPreload)
        {
            if (!_content.SpriteDatabase.Characters.TryGetValue(spriteKey, out var charSprite))
            {
                _reportedMissing.Add($"character:{spriteKey}");
                _telemetry?.Log(0, "client", "missing_sprite", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["spritePath"] = spriteKey, ["reason"] = "missing_character_entry" });
                continue;
            }

            foreach (var kv in charSprite.Labels)
            {
                if (kv.Value.Layers.Count > 0)
                {
                    foreach (var layer in kv.Value.Layers)
                    {
                        verified += PreloadSubSprite(layer.ChildId, allCharacterFrames);
                    }
                }
                else if (kv.Value.ChildId.HasValue)
                {
                    verified += PreloadSubSprite(kv.Value.ChildId.Value, allCharacterFrames);
                }
            }
        }

        // 3. All 18 weapons (17 clean cropped ground sprites)
        foreach (var w in _content.Weapons.Values)
        {
            if (string.IsNullOrWhiteSpace(w.SpriteFolder)) continue;
            if (GetOrLoadCleanWeaponTexture(w.SpriteFolder).HasValue) verified++;
        }

        // Preload tiled glass wall segment sprite (AS3 MapPremadeItems.as SOLID_GLASS_01 window_seg)
        if (GetOrLoadFolderFrame("sprites/DefineSprite_970_window_seg", 1, reportMissing: false).HasValue)
            verified++;

        // 4. Premade object sprites referenced by map + their wrecks, debris, throwables, gibs, surprise loot, and lamps
        var mapObjTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BARREL_WRECK", "BARREL_DEBRIS_01", "BARREL_DEBRIS_02", "BARREL_DEBRIS_03",
            "CRATE_DEBRIS_01", "CRATE_DEBRIS_02", "CRATE_DEBRIS_03",
            "TABLE_DEBRIS_01", "TABLE_DEBRIS_02", "TABLE_DEBRIS_03",
            "LAMP_1_B", "HANGING_LAMP", "HANGING_LAMP_B", "GLASS_SHARD_1",
            "GRENADE_THROWN", "MOLOTOV_THROWN",
            "CHAR_GIB_01", "CHAR_GIB_02", "CHAR_GIB_03", "CHAR_GIB_04", "CHAR_GIB_05",
            "BEACHBALL", "BEACHBALL_FLAT", "PAPER", "COMP", "COMP_SCREEN", "CHAIR"
        };
        foreach (var o in map.Objects)
        {
            if (!string.IsNullOrWhiteSpace(o.PrimaryType)) mapObjTypes.Add(o.PrimaryType);
            foreach (var opt in o.TypeOptions)
                if (!string.IsNullOrWhiteSpace(opt) && !opt.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                    mapObjTypes.Add(opt);
        }
        foreach (string t in mapObjTypes)
        {
            if (_content.PremadeObjects.TryGetValue(t, out var def) && !string.IsNullOrWhiteSpace(def.SpriteFolder))
            {
                string folder = def.SpriteFolder.TrimEnd('/');
                if (GetOrLoadTexture($"{folder}/1.png").HasValue) verified++;
                if (def.IsExplosiveBarrel || t.Equals("HANGING_LAMP_B", StringComparison.OrdinalIgnoreCase))
                    GetOrLoadTexture($"{folder}/2.png", reportMissing: false);
            }
        }

        // 5. All Flash VFX frames defined in content/base/effects/effects.json
        foreach (var eff in _content.Effects.Values)
        {
            int maxFrames = eff.FixedFrame.HasValue ? eff.FixedFrame.Value : Math.Max(1, eff.FrameCount);
            int start = eff.FixedFrame.HasValue ? eff.FixedFrame.Value : 1;
            foreach (string folder in eff.VariantFolders)
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                string f = folder.TrimEnd('/');
                for (int frame = start; frame <= maxFrames; frame++)
                {
                    if (GetOrLoadTexture($"{f}/{frame}.png").HasValue) verified++;
                }
            }
        }

        return verified;
    }

    private int PreloadSubSprite(int childId, bool allFrames)
    {
        int count = 0;
        if (!TryGetSubSprite(childId, out var sub))
            return 0;

        if (sub.HelpMcChildId.HasValue)
        {
            return PreloadSubSprite(sub.HelpMcChildId.Value, allFrames);
        }
        if (sub.DollChildId.HasValue)
        {
            return PreloadSubSprite(sub.DollChildId.Value, allFrames);
        }

        int limit = allFrames ? Math.Max(1, sub.FrameCount) : 1;
        for (int f = 1; f <= limit; f++)
        {
            var slices = GetFrameAtlasSlices(sub, f);
            if (slices != null)
            {
                bool allOk = true;
                for (int si = 0; si < slices.Count; si++)
                {
                    if (!GetOrLoadAtlasTexture(slices[si].BitmapId).HasValue)
                        allOk = false;
                }
                if (allOk)
                {
                    count++;
                    continue;
                }
            }

            if (GetOrLoadFolderFrame(sub.BasePath, f, reportMissing: f == 1).HasValue)
                count++;
        }
        return count;
    }

    /// <summary>
    /// Preloads and validates ALL 8 characters, ALL 18 weapons, Storage map + debris/wrecks,
    /// and ALL original Flash VFX sprites for --smoke-test verification.
    /// </summary>
    public (int VerifiedSprites, int MissingSprites) VerifyAllAssetsForSmokeTest(MapDef map)
    {
        int verified = PreloadMatchAssets(map, allCharacterFrames: true);
        return (verified, MissingSpriteCount);
    }

    public void DrawWorld(RenderWorldState world, double timeSeconds)
    {
        // 1. Optional Flash sky fill, bottom hazard fill, clouds, far skyline backdrop + primary BackgroundImage (1:1 aligned at +1, +1)
        Texture2D? mapBgTex = null;
        float mapBgX = 1f;
        float mapBgY = 1f;
        if (world.Map != null)
        {
            if (!string.IsNullOrWhiteSpace(world.Map.SkyColorHex) && TryParseHexColor(world.Map.SkyColorHex, out var skyCol))
            {
                var ma = world.Map.MapArea;
                Raylib.DrawRectangle(
                    (int)(ma.X - 420), (int)(ma.Y - 320),
                    (int)(ma.Width + 840), (int)(ma.Height + 640),
                    skyCol);
            }
            if (!string.IsNullOrWhiteSpace(world.Map.BottomFillHex) && TryParseHexColor(world.Map.BottomFillHex, out var botCol))
            {
                var ma = world.Map.MapArea;
                int fillY = (int)Math.Floor(world.Map.BottomFillStartY);
                Raylib.DrawRectangle(
                    (int)(ma.X - 420), fillY,
                    (int)(ma.Width + 840), 420,
                    botCol);
            }
            // Background clouds (e.g. Rooftops images/2217.png) scroll behind skyline backdrop & foreground buildings
            if (world.Map.AmbientProps.Count > 0)
                DrawAmbientProps(world.Map, timeSeconds, behindBackdrop: true);

            if (!string.IsNullOrWhiteSpace(world.Map.BackdropImage))
            {
                var bdTex = GetOrLoadTexture(world.Map.BackdropImage, reportMissing: false);
                if (bdTex.HasValue)
                {
                    Raylib.DrawTexture(
                        bdTex.Value,
                        (int)Math.Round(world.Map.BackdropOffsetX),
                        (int)Math.Round(world.Map.BackdropOffsetY),
                        Color.White);
                }
            }
            if (!string.IsNullOrWhiteSpace(world.Map.BackgroundImage))
            {
                mapBgTex = GetOrLoadTexture(world.Map.BackgroundImage);
                if (mapBgTex.HasValue)
                {
                    mapBgX = (float)Math.Floor(1.0 + world.Map.BackgroundOffsetX);
                    mapBgY = (float)Math.Floor(1.0 + world.Map.BackgroundOffsetY);
                    Raylib.DrawTexture(mapBgTex.Value, (int)mapBgX, (int)mapBgY, Color.White);
                }
            }

            // Mid-layer ambient props (spinning industrial fans, pouring acid streams) & interactive wall buttons
            if (world.Map.AmbientProps.Count > 0)
                DrawAmbientProps(world.Map, timeSeconds, behindBackdrop: false);
            if (world.Map.Buttons.Count > 0)
                DrawMapButtons(world);
        }

        // 2. Hanging Ropes (lamps & hanging crates)
        for (int i = 0; i < world.Ropes.Count; i++)
        {
            var r = world.Ropes[i];
            Raylib.DrawLineEx(
                new Vector2((float)r.X1, (float)r.Y1),
                new Vector2((float)r.X2, (float)r.Y2),
                1.2f,
                new Color(38, 38, 42, 255));
        }

        // Collect ground weapons currently highlighted for swap by any player (Player.as:3530-3544)
        _highlightedWeapons.Clear();
        for (int i = 0; i < world.Players.Count; i++)
        {
            int wid = world.Players[i].IndicationWeaponBodyId;
            if (wid > 0)
                _highlightedWeapons.Add(wid);
        }

        // 3. Dynamic Box2D Objects (crates, barrels, tables, glass, elevator, debris, weapon pickups)
        for (int i = 0; i < world.Bodies.Count; i++)
        {
            var body = world.Bodies[i];
            bool highlighted = body.IsWeaponDrop && _highlightedWeapons.Count > 0 && _highlightedWeapons.Contains(body.Id);
            DrawDynamicBody(body, timeSeconds, highlighted);
        }

        // 4. Sniper Lasers (behind fighters so muzzle looks connected)
        for (int i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            if (!p.LaserVisible || p.LaserPoints.Count < 2) continue;
            for (int k = 0; k < p.LaserPoints.Count - 1; k++)
            {
                Raylib.DrawLineEx(
                    new Vector2((float)p.LaserPoints[k].X, (float)p.LaserPoints[k].Y),
                    new Vector2((float)p.LaserPoints[k + 1].X, (float)p.LaserPoints[k + 1].Y),
                    0.9f,
                    new Color(255, 35, 35, 195));
            }
            var end = p.LaserPoints[^1];
            Raylib.DrawCircleV(new Vector2((float)end.X, (float)end.Y), 1.8f, new Color(255, 60, 60, 235));
        }

        // 5. Fighters in exact Flash Z-order (Player.as:5935-5938):
        // grabbed victims behind -> regular fighters -> divers carrying a grabbed victim on top
        for (int i = 0; i < world.Players.Count; i++)
        {
            if (world.Players[i].GrabbedByPlayer)
                DrawPlayer(world.Players[i], timeSeconds);
        }
        for (int i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            if (!p.GrabbedByPlayer && !p.GrabbedPlayer)
                DrawPlayer(p, timeSeconds);
        }
        for (int i = 0; i < world.Players.Count; i++)
        {
            if (world.Players[i].GrabbedPlayer)
                DrawPlayer(world.Players[i], timeSeconds);
        }

        // 5b. Iconic Flash white aim square (_aim_mc, Player.as:6516-6528)
        for (int i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            if (!p.AimSquareVisible || p.IgnoreMe || p.Gone) continue;
            float ax = (float)p.AimSquareX;
            float ay = (float)p.AimSquareY;
            Raylib.DrawRectangleRec(new Rectangle(ax - 1.75f, ay - 1.75f, 3.5f, 3.5f), new Color(10, 12, 16, 220));
            Raylib.DrawRectangleRec(new Rectangle(ax - 1.15f, ay - 1.15f, 2.3f, 2.3f), Color.White);
        }

        // 6. Projectiles & Rockets (original Flash bazooka_rocket 4-frame sprite)
        for (int i = 0; i < world.Projectiles.Count; i++)
        {
            var pr = world.Projectiles[i];
            if (pr.IsRocket)
            {
                int rFrame = 1 + ((int)(timeSeconds * 24.0 + pr.Id) % 4);
                var rTex = GetOrLoadFolderFrame("sprites/DefineSprite_445_bazooka_rocket", rFrame, reportMissing: false);
                if (rTex.HasValue)
                {
                    var rt = rTex.Value;
                    var src = new Rectangle(0, 0, rt.Width, rt.Height);
                    var dst = new Rectangle((float)pr.PosX, (float)pr.PosY, rt.Width, rt.Height);
                    Raylib.DrawTexturePro(rt, src, dst, new Vector2(rt.Width * 0.5f, rt.Height * 0.5f), (float)pr.AngleDeg, Color.White);
                }
                else
                {
                    float rad = (float)(pr.AngleDeg * Math.PI / 180.0);
                    var tail = new Vector2((float)(pr.PosX - Math.Cos(rad) * 7), (float)(pr.PosY - Math.Sin(rad) * 7));
                    var nose = new Vector2((float)(pr.PosX + Math.Cos(rad) * 4), (float)(pr.PosY + Math.Sin(rad) * 4));
                    Raylib.DrawLineEx(tail, nose, 3.0f, new Color(95, 105, 95, 255));
                }
            }
            else
            {
                Raylib.DrawLineEx(
                    new Vector2((float)pr.PrevX, (float)pr.PrevY),
                    new Vector2((float)pr.PosX, (float)pr.PosY),
                    1.2f,
                    new Color(255, 238, 150, 225));
                Raylib.DrawCircleV(new Vector2((float)pr.PosX, (float)pr.PosY), 1.1f, Color.White);
            }
        }

        // 7. Fires (original Flash fire_01..03 / fire_01_flamethrower / fire_effect_air PNG frames)
        for (int i = 0; i < world.Fires.Count; i++)
        {
            DrawFireNode(world.Fires[i], timeSeconds);
        }

        // 8. Particles & Effects (original Flash explosion_circle, muzzle flashes, blood, shells, traces, pickup signs)
        for (int i = 0; i < world.Particles.Count; i++)
        {
            DrawParticle(world.Particles[i]);
        }

        // 9. Optional map foreground layer (Flash levels_front drawn above fighters/objects/particles)
        if (world.Map != null)
        {
            if (!string.IsNullOrWhiteSpace(world.Map.ForegroundImage))
            {
                var fg = GetOrLoadTexture(world.Map.ForegroundImage, reportMissing: false);
                if (fg.HasValue)
                {
                    Raylib.DrawTexture(fg.Value, (int)mapBgX, (int)mapBgY, Color.White);
                }
            }
            if (world.Map.ForegroundRects.Count > 0)
            {
                DrawForegroundRects(world.Map, mapBgTex, mapBgX, mapBgY);
            }
        }
    }


    public void Dispose()
    {
        _customAtlasCache.Dispose();
        _looseAtlas.Dispose();
        foreach (var tex in _textures.Values)
        {
            if (tex.HasValue && tex.Value.Id > 0)
                Raylib.UnloadTexture(tex.Value);
        }
        _textures.Clear();
        _atlasTextures.Clear();
        _folderFrameCache.Clear();
        _cleanWeaponCache.Clear();
    }
}
