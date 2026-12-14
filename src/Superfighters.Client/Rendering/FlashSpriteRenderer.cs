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
public sealed class FlashSpriteRenderer : IDisposable
{
    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Texture2D?> _atlasTextures = new();
    private readonly Dictionary<(string Folder, int Frame), Texture2D?> _folderFrameCache = new();
    private readonly Dictionary<string, Texture2D?> _cleanWeaponCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, SubSpriteDef> _subSpritesById = new();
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
    }

    /// <summary>
    /// Refreshes loose (.png/.svg) and custom character baked atlases after saving/editing a fighter mod.
    /// </summary>
    public void ReloadCustomCharacters()
    {
        _customAtlasCache.InvalidateAllCustomTextures();
        _looseAtlas.Build(_content);
        _looseAtlasBuilt = true;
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
    public void DrawCharacterPortrait(
        int characterIndex,
        Rectangle box,
        double timeSeconds,
        string animation = "IDLE",
        int animFrame = 1,
        int facing = 1,
        float zoom = 2.6f)
    {
        if (!_looseAtlasBuilt)
        {
            _looseAtlas.Build(_content);
            _looseAtlasBuilt = true;
        }

        string spriteKey = _content.Characters.TryGetValue(characterIndex, out var cd)
            ? cd.SpriteKey
            : "player_1";

        _portraitScratch.PlayerId = -1;
        _portraitScratch.CharacterIndex = characterIndex;
        _portraitScratch.CharacterKey = spriteKey;
        _portraitScratch.PosX = 0;
        _portraitScratch.PosY = 0;
        _portraitScratch.Facing = facing >= 0 ? 1 : -1;
        _portraitScratch.Animation = string.IsNullOrWhiteSpace(animation) ? "IDLE" : animation;
        _portraitScratch.AnimFrame = Math.Max(1, animFrame);
        _portraitScratch.Alpha = 1.0;
        _portraitScratch.Burned = false;
        _portraitScratch.BurnState = 0;
        _portraitScratch.BloodVisible = false;
        _portraitScratch.IgnoreMe = false;
        _portraitScratch.Gone = false;
        _portraitScratch.HelpRotation = 0;

        int sx = Math.Max(0, (int)MathF.Floor(box.X));
        int sy = Math.Max(0, (int)MathF.Floor(box.Y));
        int sw = Math.Max(1, (int)MathF.Ceiling(box.Width));
        int sh = Math.Max(1, (int)MathF.Ceiling(box.Height));

        var cam = new Camera2D
        {
            Offset = new Vector2(box.X + box.Width * 0.5f, box.Y + box.Height * 0.86f),
            Target = Vector2.Zero,
            Rotation = 0f,
            Zoom = zoom
        };

        Raylib.BeginScissorMode(sx, sy, sw, sh);
        Raylib.BeginMode2D(cam);
        DrawPlayer(_portraitScratch, timeSeconds);
        Raylib.EndMode2D();
        Raylib.EndScissorMode();
    }

    /// <summary>
    /// Live preview renderer for an unsaved CharacterDef inside the in-game SFD quick customizer.
    /// Reuses a single GPU texture with zero disk writes.
    /// </summary>
    public void DrawCharacterPreviewPortrait(
        CharacterDef draftDef,
        Rectangle box,
        double timeSeconds,
        string animation = "IDLE",
        int animFrame = 1,
        int facing = 1,
        float zoom = 2.6f,
        string? explicitSignature = null)
    {
        if (box.Width < 4 || box.Height < 4) return;
        if (!_content.SpriteDatabase.Characters.TryGetValue("player_johnny", out var templateSprite))
            return;

        var previewAtlas = _customAtlasCache.GetOrUpdatePreviewAtlas(draftDef, explicitSignature);
        _portraitScratch.CharacterIndex = draftDef.Id;
        _portraitScratch.CharacterKey = draftDef.SpriteKey;
        _portraitScratch.PosX = 0;
        _portraitScratch.PosY = 0;
        _portraitScratch.Facing = facing >= 0 ? 1 : -1;
        _portraitScratch.Animation = string.IsNullOrWhiteSpace(animation) ? "IDLE" : animation;
        _portraitScratch.AnimFrame = Math.Max(1, animFrame);
        _portraitScratch.WeaponFrameNr = 1;
        _portraitScratch.CurrentAimPitch = 0;
        _portraitScratch.Alpha = 1.0;
        _portraitScratch.Burned = false;
        _portraitScratch.BurnState = 0;
        _portraitScratch.BloodVisible = false;
        _portraitScratch.IgnoreMe = false;
        _portraitScratch.Gone = false;
        _portraitScratch.HelpRotation = 0;

        int sx = Math.Max(0, (int)MathF.Floor(box.X));
        int sy = Math.Max(0, (int)MathF.Floor(box.Y));
        int sw = Math.Max(1, (int)MathF.Ceiling(box.Width));
        int sh = Math.Max(1, (int)MathF.Ceiling(box.Height));
        var cam = new Camera2D
        {
            Offset = new Vector2(box.X + box.Width * 0.5f, box.Y + box.Height * 0.86f),
            Target = Vector2.Zero,
            Rotation = 0f,
            Zoom = zoom
        };

        Raylib.BeginScissorMode(sx, sy, sw, sh);
        Raylib.BeginMode2D(cam);
        var prevOv = _activeAtlasOverride;
        _activeAtlasOverride = previewAtlas;
        try
        {
            DrawCharacterSprite(_portraitScratch, templateSprite, Color.White);
        }
        finally
        {
            _activeAtlasOverride = prevOv;
        }
        Raylib.EndMode2D();
        Raylib.EndScissorMode();
    }

    /// <summary>
    /// Preloads all textures needed for a match (map background, all characters/frames, all clean weapons,
    /// map objects + debris/wrecks, and all VFX frames in effects.json) so mid-match GPU uploads never stall.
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

    private void DrawAmbientProps(MapDef map, double timeSeconds, bool behindBackdrop)
    {
        var props = map.AmbientProps;
        for (int i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            if (prop.ImagePaths.Count == 0) continue;

            bool isClouds = string.Equals(prop.Kind, "CLOUDS", StringComparison.OrdinalIgnoreCase);
            if (isClouds != behindBackdrop) continue;

            if (isClouds)
            {
                var tex = GetOrLoadTexture(prop.ImagePaths[0], reportMissing: false);
                if (!tex.HasValue || tex.Value.Width <= 0) continue;
                var t = tex.Value;
                float scroll = (float)((timeSeconds * prop.Speed) % t.Width);
                if (scroll < 0f) scroll += t.Width;
                float startX = (float)(map.MapArea.X - 320.0) - t.Width + scroll;
                float endX = (float)(map.MapArea.X + map.MapArea.Width + 320.0);
                float y = (float)prop.Y;
                for (float x = startX; x < endX; x += t.Width)
                    Raylib.DrawTexture(t, (int)MathF.Floor(x), (int)MathF.Floor(y), Color.White);
            }
            else if (string.Equals(prop.Kind, "FAN", StringComparison.OrdinalIgnoreCase))
            {
                var tex = GetOrLoadTexture(prop.ImagePaths[0], reportMissing: false);
                if (!tex.HasValue) continue;
                var t = tex.Value;
                float deg = (float)((timeSeconds * prop.Speed * 30.0) % 360.0);
                var src = new Rectangle(0, 0, t.Width, t.Height);
                var dst = new Rectangle((float)(prop.X + 1.0 + map.BackgroundOffsetX), (float)(prop.Y + 1.0 + map.BackgroundOffsetY), t.Width, t.Height);
                var origin = new Vector2(t.Width * 0.5f, t.Height * 0.5f);
                Raylib.DrawTexturePro(t, src, dst, origin, deg, Color.White);
            }
            else if (string.Equals(prop.Kind, "POURING", StringComparison.OrdinalIgnoreCase))
            {
                int frameCount = prop.ImagePaths.Count;
                int idx = Math.Abs((int)Math.Floor(timeSeconds * Math.Max(1.0, prop.Speed))) % frameCount;
                var tex = GetOrLoadTexture(prop.ImagePaths[idx], reportMissing: false);
                if (!tex.HasValue || tex.Value.Height <= 0) continue;
                var t = tex.Value;
                float x = (float)prop.X;
                float topY = (float)prop.Y;
                float botY = (float)(prop.Y + Math.Max(t.Height, prop.Height));
                for (float y = topY; y < botY; y += t.Height)
                {
                    float sliceH = MathF.Min(t.Height, botY - y);
                    var src = new Rectangle(0, 0, t.Width, sliceH);
                    var dst = new Rectangle(x, y, t.Width, sliceH);
                    Raylib.DrawTexturePro(t, src, dst, Vector2.Zero, 0f, Color.White);
                }
            }
        }
    }

    private void DrawMapButtons(RenderWorldState world)
    {
        var buttons = world.Map!.Buttons;
        for (int i = 0; i < buttons.Count; i++)
        {
            var btn = buttons[i];
            if (string.IsNullOrWhiteSpace(btn.SpriteFolder)) continue;
            bool activated = world.ActivatedButtons.Contains(btn.Id);
            int frame = activated ? 2 : 1;
            var tex = GetOrLoadFolderFrame(btn.SpriteFolder, frame, reportMissing: false)
                      ?? GetOrLoadFolderFrame(btn.SpriteFolder, 1, reportMissing: false);
            if (!tex.HasValue) continue;
            var t = tex.Value;
            float cx = (float)(btn.VisualX ?? (btn.X * 30.0));
            float cy = (float)(btn.VisualY ?? (btn.Y * 30.0));
            var src = new Rectangle(0, 0, btn.FlipX ? -t.Width : t.Width, btn.FlipY ? -t.Height : t.Height);
            var dst = new Rectangle(cx, cy, t.Width, t.Height);
            var origin = new Vector2(t.Width * 0.5f, t.Height * 0.5f);
            Raylib.DrawTexturePro(t, src, dst, origin, 0f, Color.White);
        }
    }

    private static void DrawForegroundRects(MapDef map, Texture2D? bgTex, float bgDrawX, float bgDrawY)
    {
        var rects = map.ForegroundRects;
        for (int i = 0; i < rects.Count; i++)
        {
            var fr = rects[i];
            if (!string.IsNullOrWhiteSpace(fr.ColorHex) && TryParseHexColor(fr.ColorHex, out var solidCol))
            {
                Raylib.DrawRectangleRec(
                    new Rectangle((float)fr.X, (float)fr.Y, (float)fr.Width, (float)fr.Height),
                    solidCol);
            }
            else if (bgTex.HasValue)
            {
                var bg = bgTex.Value;
                float srcX = Math.Clamp((float)(fr.X - bgDrawX), 0f, bg.Width);
                float srcY = Math.Clamp((float)(fr.Y - bgDrawY), 0f, bg.Height);
                float srcW = Math.Clamp((float)(fr.X + fr.Width - bgDrawX) - srcX, 0f, bg.Width - srcX);
                float srcH = Math.Clamp((float)(fr.Y + fr.Height - bgDrawY) - srcY, 0f, bg.Height - srcY);
                if (srcW <= 0f || srcH <= 0f) continue;

                var src = new Rectangle(srcX, srcY, srcW, srcH);
                var dst = new Rectangle(bgDrawX + srcX, bgDrawY + srcY, srcW, srcH);
                Raylib.DrawTexturePro(bg, src, dst, Vector2.Zero, 0f, Color.White);
            }
        }
    }

    private void DrawDynamicBody(RenderBodyState b, double timeSeconds, bool highlightedWeapon = false)
    {
        float deg = (float)(b.AngleRad * (180.0 / Math.PI));
        Texture2D? tex = null;
        if (b.IsWeaponDrop)
        {
            string? overridePath = _looseAtlas.TryGetWeaponOverridePath(b.PremadeType);
            if (overridePath != null)
                tex = GetOrLoadOutlinedWeaponFromFile($"loose_wpn:{overridePath}", overridePath, null);
        }
        else
        {
            string? objOverride = _looseAtlas.TryGetObjectOverridePath(b.PremadeType, b.VisualFrame);
            if (objOverride != null)
                tex = GetOrLoadDirectFileTexture(objOverride);
        }

        if (!tex.HasValue && !string.IsNullOrWhiteSpace(b.SpriteFolder))
        {
            if (b.IsWeaponDrop)
            {
                tex = GetOrLoadCleanWeaponTexture(b.SpriteFolder);
            }
            else
            {
                int frame = Math.Max(1, b.VisualFrame);
                tex = GetOrLoadFolderFrame(b.SpriteFolder, frame, reportMissing: false)
                      ?? GetOrLoadFolderFrame(b.SpriteFolder, 1, reportMissing: false);
            }
        }

        if (tex.HasValue)
        {
            var t = tex.Value;
            float w = t.Width;
            float h = t.Height;
            var src = new Rectangle(0, 0, w, h);
            var dst = new Rectangle((float)b.PosX, (float)b.PosY, w, h);
            var origin = new Vector2(w * 0.5f, h * 0.5f);
            byte bodyAlpha = (byte)Math.Clamp((int)Math.Round(b.VisualAlpha * 255.0), 0, 255);

            Color tint = b.OnFire
                ? new Color((byte)255, (byte)175, (byte)120, bodyAlpha)
                : new Color((byte)255, (byte)255, (byte)255, bodyAlpha);

            Raylib.DrawTexturePro(t, src, dst, origin, deg, tint);

            // Flash weapon swap indicator ([ ]): ONLY shown when player is in range with slot already occupied
            if (highlightedWeapon)
            {
                DrawWeaponSwapReticle((float)b.PosX, (float)b.PosY, MathF.Max(w + 4f, 12f), MathF.Max(h + 4f, 9f), timeSeconds);
            }

            // Flash animated grenade_marker crosshair on live thrown grenades/molotovs (MapPremadeItems.as:2389-2472)
            if (b.IsThrowable || b.PremadeType is "GRENADE_THROWN" or "MOLOTOV_THROWN")
            {
                int mFrame = 1 + ((int)(timeSeconds * 12.0 + Math.Abs(b.Id)) % 5);
                var mTex = GetOrLoadFolderFrame("sprites/DefineSprite_417_grenade_marker", mFrame, reportMissing: false);
                if (mTex.HasValue)
                {
                    var mt = mTex.Value;
                    Raylib.DrawTexturePro(
                        mt,
                        new Rectangle(0, 0, mt.Width, mt.Height),
                        new Rectangle((float)b.PosX, (float)b.PosY, mt.Width, mt.Height),
                        new Vector2(mt.Width * 0.5f, mt.Height * 0.5f),
                        0f,
                        Color.White);
                }
            }
        }
        else
        {
            float w = (float)Math.Max(3.0, b.WidthPx);
            float h = (float)Math.Max(3.0, b.HeightPx);
            byte bodyAlpha = (byte)Math.Clamp((int)Math.Round(b.VisualAlpha * 255.0), 0, 255);

            // Flash 1:1 SOLID_GLASS_01 tiled window_seg rendering (MapPremadeItems.as:648-684)
            if (b.IsGlass && !b.IsDebris)
            {
                var segTex = GetOrLoadFolderFrame("sprites/DefineSprite_970_window_seg", 1, reportMissing: false);
                if (segTex.HasValue)
                {
                    var st = segTex.Value;
                    float cosA = MathF.Cos((float)b.AngleRad);
                    float sinA = MathF.Sin((float)b.AngleRad);
                    float thickness = MathF.Max(h + 1f, 4f);
                    const float step = 6f;
                    float cursor = -w * 0.5f;
                    float end = w * 0.5f;
                    var tint = new Color((byte)255, (byte)255, (byte)255, (byte)(bodyAlpha * 225 / 255));
                    while (cursor < end - 0.01f)
                    {
                        float segLen = MathF.Min(step, end - cursor);
                        float midLocal = cursor + segLen * 0.5f;
                        float sx = (float)b.PosX + midLocal * cosA;
                        float sy = (float)b.PosY + midLocal * sinA;
                        float srcH = st.Height * (segLen / step);
                        Raylib.DrawTexturePro(
                            st,
                            new Rectangle(0, 0, st.Width, srcH),
                            new Rectangle(sx, sy, thickness, segLen),
                            new Vector2(thickness * 0.5f, segLen * 0.5f),
                            deg + 90f,
                            tint);
                        cursor += segLen;
                    }
                    return;
                }
            }

            // Clean stylized fallback for debris / custom glass / elevator without explicit sprite folder
            Color fill = b.IsGlass ? new Color((byte)145, (byte)230, (byte)255, (byte)(bodyAlpha * 165 / 255))
                : b.IsExplosive ? new Color((byte)205, (byte)45, (byte)35, bodyAlpha)
                : b.IsElevator ? new Color((byte)105, (byte)115, (byte)125, bodyAlpha)
                : b.IsDebris ? new Color((byte)135, (byte)95, (byte)58, (byte)(bodyAlpha * 220 / 255))
                : new Color((byte)145, (byte)108, (byte)66, bodyAlpha);

            Color border = b.IsGlass
                ? new Color((byte)220, (byte)248, (byte)255, (byte)(bodyAlpha * 210 / 255))
                : new Color((byte)35, (byte)30, (byte)25, (byte)(bodyAlpha * 200 / 255));

            var rect = new Rectangle((float)b.PosX, (float)b.PosY, w, h);
            Raylib.DrawRectanglePro(rect, new Vector2(w * 0.5f, h * 0.5f), deg, fill);
            DrawRotatedRectLines((float)b.PosX, (float)b.PosY, w, h, (float)b.AngleRad, 0.7f, border);
        }
    }

    private static void DrawRotatedRectLines(float cx, float cy, float w, float h, float angleRad, float thick, Color color)
    {
        float hw = w * 0.5f;
        float hh = h * 0.5f;
        float c = MathF.Cos(angleRad);
        float s = MathF.Sin(angleRad);
        var p0 = new Vector2(cx + (-hw * c - -hh * s), cy + (-hw * s + -hh * c));
        var p1 = new Vector2(cx + ( hw * c - -hh * s), cy + ( hw * s + -hh * c));
        var p2 = new Vector2(cx + ( hw * c -  hh * s), cy + ( hw * s +  hh * c));
        var p3 = new Vector2(cx + (-hw * c -  hh * s), cy + (-hw * s +  hh * c));
        Raylib.DrawLineEx(p0, p1, thick, color);
        Raylib.DrawLineEx(p1, p2, thick, color);
        Raylib.DrawLineEx(p2, p3, thick, color);
        Raylib.DrawLineEx(p3, p0, thick, color);
    }

    private static void DrawWeaponSwapReticle(float cx, float cy, float bw, float bh, double timeSeconds)
    {
        float x0 = MathF.Floor(cx - bw * 0.5f);
        float y0 = MathF.Floor(cy - bh * 0.5f);
        float x1 = MathF.Ceiling(cx + bw * 0.5f);
        float y1 = MathF.Ceiling(cy + bh * 0.5f);
        float arm = 3f;
        bool cyanPulse = ((int)(timeSeconds * 8.0) % 2) == 0;
        Color col = cyanPulse ? new Color(245, 252, 255, 240) : new Color(125, 225, 255, 240);

        // Top-left
        Raylib.DrawLineEx(new Vector2(x0, y0), new Vector2(x0 + arm, y0), 1f, col);
        Raylib.DrawLineEx(new Vector2(x0, y0), new Vector2(x0, y0 + arm), 1f, col);
        // Top-right
        Raylib.DrawLineEx(new Vector2(x1 - arm, y0), new Vector2(x1, y0), 1f, col);
        Raylib.DrawLineEx(new Vector2(x1, y0), new Vector2(x1, y0 + arm), 1f, col);
        // Bottom-left
        Raylib.DrawLineEx(new Vector2(x0, y1), new Vector2(x0 + arm, y1), 1f, col);
        Raylib.DrawLineEx(new Vector2(x0, y1 - arm), new Vector2(x0, y1), 1f, col);
        // Bottom-right
        Raylib.DrawLineEx(new Vector2(x1 - arm, y1), new Vector2(x1, y1), 1f, col);
        Raylib.DrawLineEx(new Vector2(x1, y1 - arm), new Vector2(x1, y1), 1f, col);
    }

    private void DrawPlayer(RenderPlayerState p, double timeSeconds)
    {
        if (p.IgnoreMe || p.Gone || p.Animation == "EMPTY") return;

        // AS3 Player.as:5632 — player_burnt applies SWF blackening ColorTransform to silhouette across all 55 labels
        bool useBurntSprite = p.Burned && _content.SpriteDatabase.Characters.ContainsKey("player_burnt");
        string activeKey = useBurntSprite ? "player_burnt" : p.CharacterKey;

        byte alphaByte = (byte)Math.Clamp((int)(p.Alpha * 255), 0, 255);
        Color tint = p.Burned
            ? new Color((byte)22, (byte)20, (byte)20, alphaByte)
            : p.BurnState >= 15
                ? new Color((byte)255, (byte)175, (byte)125, alphaByte)
                : new Color((byte)255, (byte)255, (byte)255, alphaByte);

        // Tier 1 & 2: Check packed loose folder override (mods/<mod>/sprites/characters/<char>/<ANIM>/<frame>.png or assets/custom/...)
        if (!useBurntSprite && _looseAtlas.TryGetCharacterFrame(p.CharacterKey, p.Animation, p.AnimFrame, out var looseFrame))
        {
            bool flipX = p.Facing < 0;
            float drawW = looseFrame.SourceRect.Width * looseFrame.Scale;
            float drawH = looseFrame.SourceRect.Height * looseFrame.Scale;
            float origX = flipX ? (drawW - looseFrame.AnchorX * looseFrame.Scale) : (looseFrame.AnchorX * looseFrame.Scale);
            float origY = looseFrame.AnchorY * looseFrame.Scale;
            var src = new Rectangle(
                looseFrame.SourceRect.X,
                looseFrame.SourceRect.Y,
                flipX ? -looseFrame.SourceRect.Width : looseFrame.SourceRect.Width,
                looseFrame.SourceRect.Height);
            var dst = new Rectangle((float)p.PosX, (float)p.PosY, drawW, drawH);
            float rotDeg = (float)(p.HelpRotation != 0 ? (flipX ? -p.HelpRotation : p.HelpRotation) : 0.0);
            Raylib.DrawTexturePro(looseFrame.Texture, src, dst, new Vector2(origX, origY), rotDeg, tint);
            return;
        }

        CharacterDef? charDef = null;
        if (!useBurntSprite)
        {
            _content.Characters.TryGetValue(p.CharacterIndex, out charDef);
            if (charDef == null && !string.IsNullOrWhiteSpace(p.CharacterKey))
                charDef = _content.Characters.Values.FirstOrDefault(c => c.SpriteKey.Equals(p.CharacterKey, StringComparison.OrdinalIgnoreCase));
        }

        Texture2D? customAtlas = null;
        if (charDef != null && _customAtlasCache.NeedsCustomAtlas(charDef))
            customAtlas = _customAtlasCache.TryGetAtlasForDraw(charDef, p.Animation, p.AnimFrame);

        string templateKey = activeKey;
        if (customAtlas.HasValue && _content.SpriteDatabase.Characters.ContainsKey("player_johnny"))
            templateKey = "player_johnny"; // Superset slice geometry (covers AIM_FLAMETHROWER#1 25x13 for all 8 bases!)
        else if (!_content.SpriteDatabase.Characters.ContainsKey(templateKey) && charDef != null)
            templateKey = charDef.ResolveBaseSpriteKey(_content.SpriteDatabase);

        if (!_content.SpriteDatabase.Characters.TryGetValue(templateKey, out var charSprite))
            return;

        var prevOverride = _activeAtlasOverride;
        _activeAtlasOverride = customAtlas;
        try
        {
            DrawCharacterSprite(p, charSprite, tint);
        }
        finally
        {
            _activeAtlasOverride = prevOverride;
        }

        // Original Flash player_blood overlay when Hp <= 25 && !Burned (PlayerAnimation.as:86)
        if (p.BloodVisible && !p.Burned &&
            _content.SpriteDatabase.Characters.TryGetValue("player_blood", out var bloodSprite))
        {
            DrawCharacterSprite(p, bloodSprite, new Color((byte)255, (byte)255, (byte)255, alphaByte));
        }

        // Heal white flash effect (PlayerState.ShowFlashEffect / FlashEffectTimer)
        if (p.FlashEffect)
        {
            Raylib.BeginBlendMode(BlendMode.Additive);
            _activeAtlasOverride = customAtlas;
            try
            {
                DrawCharacterSprite(p, charSprite, new Color((byte)255, (byte)255, (byte)255, (byte)175));
            }
            finally
            {
                _activeAtlasOverride = prevOverride;
            }
            Raylib.EndBlendMode();
        }
    }

    private void DrawCharacterSprite(RenderPlayerState p, CharacterSpriteDef charSprite, Color tint)
    {
        if (!charSprite.Labels.TryGetValue(p.Animation, out var labelEntry))
        {
            string fallback = SpriteAtlasShelfPacker.ResolveFallbackLabel(p.Animation);
            if (!charSprite.Labels.TryGetValue(fallback, out labelEntry) &&
                !charSprite.Labels.TryGetValue("IDLE", out labelEntry))
                return;
        }

        // Multi-layer SWF timeline composition (sorted by depth ascending):
        // AIM_* frames draw depth=1 ANIM (armless/headless torso) + depth=3 ANIM_WPN (rotating head+arms+gun).
        if (labelEntry.Layers.Count > 0)
        {
            for (int i = 0; i < labelEntry.Layers.Count; i++)
            {
                var layer = labelEntry.Layers[i];
                if (!TryGetSubSprite(layer.ChildId, out var sub))
                    continue;

                if (string.Equals(layer.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase))
                {
                    DrawAimWeaponLayer(p, layer.Matrix, sub, tint);
                }
                else
                {
                    DrawCharacterSubSprite(p, layer.Matrix, sub, p.AnimFrame, tint, applyHelpRotation: true);
                }
            }
            return;
        }

        // Legacy fallback if a modded sprite_database.json lacks Layers[]
        if (labelEntry.ChildId.HasValue &&
            TryGetSubSprite(labelEntry.ChildId.Value, out var fallbackSub))
        {
            if (string.Equals(labelEntry.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase))
            {
                DrawAimWeaponLayer(p, labelEntry.Matrix, fallbackSub, tint);
            }
            else
            {
                DrawCharacterSubSprite(p, labelEntry.Matrix, fallbackSub, p.AnimFrame, tint, applyHelpRotation: true);
            }
        }
    }

    private void DrawAimWeaponLayer(
        RenderPlayerState p,
        SpriteMatrixDef? matrix,
        SubSpriteDef sub,
        Color tint)
    {
        int wpnFrame = Math.Clamp(p.WeaponFrameNr, 1, Math.Max(1, sub.FrameCount));
        double mx = matrix?.X ?? -3.0;
        double my = matrix?.Y ?? -12.0;
        double absSx = Math.Abs(matrix?.ScaleX ?? 1.0);
        double absSy = Math.Abs(matrix?.ScaleY ?? 1.0);

        // Exact Flash shoulder registration pivot: (p.PosX + facing * mx, p.PosY + my)
        float shoulderX = (float)(p.PosX + p.Facing * mx);
        float shoulderY = (float)(p.PosY + my);
        float pitch = (float)(p.Facing >= 0 ? p.CurrentAimPitch : -p.CurrentAimPitch);

        var slices = GetFrameAtlasSlices(sub, wpnFrame);
        if (slices != null && DrawAtlasSlicesRotated(slices, shoulderX, shoulderY, absSx, absSy, p.Facing < 0, pitch, tint))
            return;

        Texture2D? wTex = GetOrLoadFolderFrame(sub.BasePath, wpnFrame, reportMissing: false)
                          ?? GetOrLoadFolderFrame(sub.BasePath, 1, reportMissing: true);
        if (!wTex.HasValue) return;

        var wt = wTex.Value;
        float drawW = (float)(wt.Width * absSx);
        float drawH = (float)(wt.Height * absSy);

        float origX = p.Facing >= 0
            ? (float)(-sub.OffsetX * absSx)
            : (float)(drawW + sub.OffsetX * absSx);
        float origY = (float)(-sub.OffsetY * absSy);

        Rectangle wSrc = p.Facing >= 0
            ? new Rectangle(0, 0, wt.Width, wt.Height)
            : new Rectangle(0, 0, -wt.Width, wt.Height);
        var wDst = new Rectangle(shoulderX, shoulderY, drawW, drawH);
        Raylib.DrawTexturePro(wt, wSrc, wDst, new Vector2(origX, origY), pitch, tint);
    }

    private void DrawCharacterSubSprite(
        RenderPlayerState p,
        SpriteMatrixDef? matrix,
        SubSpriteDef sub,
        int frameNumber,
        Color tint,
        bool applyHelpRotation)
    {
        double mx = matrix?.X ?? 0;
        double my = matrix?.Y ?? 0;
        double sx = matrix?.ScaleX ?? 1.0;
        double sy = matrix?.ScaleY ?? 1.0;
        bool flipX = (p.Facing < 0) ^ (sx < 0);
        double absSx = Math.Abs(sx);
        double absSy = Math.Abs(sy);

        // If this animation wraps an inner HELPMC (DIVE, FALL_F, FALL_B), render the unrotated HELPMC
        // around its exact Flash pivot using PlayerAnimation.HelpRotation so rotation never double-applies!
        if (applyHelpRotation && sub.HelpMcChildId.HasValue &&
            TryGetSubSprite(sub.HelpMcChildId.Value, out var helpSub))
        {
            int hFrame = Math.Clamp(frameNumber, 1, Math.Max(1, helpSub.FrameCount));
            float pivotX = (float)(p.PosX + p.Facing * (mx + sub.HelpMcX));
            float pivotY = (float)(p.PosY + my + sub.HelpMcY);
            float rot = (float)(p.Facing >= 0 ? p.HelpRotation : -p.HelpRotation);

            var hSlices = GetFrameAtlasSlices(helpSub, hFrame);
            if (hSlices != null && DrawAtlasSlicesRotated(hSlices, pivotX, pivotY, absSx, absSy, flipX, rot, tint))
                return;

            Texture2D? hTex = GetOrLoadFolderFrame(helpSub.BasePath, hFrame, reportMissing: false)
                              ?? GetOrLoadFolderFrame(helpSub.BasePath, 1, reportMissing: true);
            if (!hTex.HasValue) return;

            var ht = hTex.Value;
            float hDrawW = (float)(ht.Width * absSx);
            float hDrawH = (float)(ht.Height * absSy);

            float hOrigX = !flipX
                ? (float)(-helpSub.OffsetX * absSx)
                : (float)(hDrawW + helpSub.OffsetX * absSx);
            float hOrigY = (float)(-helpSub.OffsetY * absSy);

            Rectangle hSrc = !flipX
                ? new Rectangle(0, 0, ht.Width, ht.Height)
                : new Rectangle(0, 0, -ht.Width, ht.Height);
            var hDst = new Rectangle(pivotX, pivotY, hDrawW, hDrawH);
            Raylib.DrawTexturePro(ht, hSrc, hDst, new Vector2(hOrigX, hOrigY), rot, tint);
            return;
        }

        // If this animation wraps an inner DOLL (GRABBED during Dive-Grab), render the DOLL child
        // rotated by PlayerAnimation.GrabRotation (-diver.HelpRotation) around its Flash origin!
        if (sub.DollChildId.HasValue &&
            TryGetSubSprite(sub.DollChildId.Value, out var dollSub))
        {
            int dFrame = Math.Clamp(frameNumber, 1, Math.Max(1, dollSub.FrameCount));
            float pivotX = (float)(p.PosX + p.Facing * (mx + sub.DollX));
            float pivotY = (float)(p.PosY + my + sub.DollY);
            float dollRot = (float)(p.Facing >= 0 ? p.GrabRotation : -p.GrabRotation);

            var dSlices = GetFrameAtlasSlices(dollSub, dFrame);
            if (dSlices != null && DrawAtlasSlicesRotated(dSlices, pivotX, pivotY, absSx, absSy, flipX, dollRot, tint))
                return;

            Texture2D? dTex = GetOrLoadFolderFrame(dollSub.BasePath, dFrame, reportMissing: false)
                              ?? GetOrLoadFolderFrame(dollSub.BasePath, 1, reportMissing: true);
            if (!dTex.HasValue) return;

            var dtTex = dTex.Value;
            float dDrawW = (float)(dtTex.Width * absSx);
            float dDrawH = (float)(dtTex.Height * absSy);

            float dOrigX = !flipX
                ? (float)(-dollSub.OffsetX * absSx)
                : (float)(dDrawW + dollSub.OffsetX * absSx);
            float dOrigY = (float)(-dollSub.OffsetY * absSy);

            Rectangle dSrc = !flipX
                ? new Rectangle(0, 0, dtTex.Width, dtTex.Height)
                : new Rectangle(0, 0, -dtTex.Width, dtTex.Height);
            var dDst = new Rectangle(pivotX, pivotY, dDrawW, dDrawH);
            Raylib.DrawTexturePro(dtTex, dSrc, dDst, new Vector2(dOrigX, dOrigY), dollRot, tint);
            return;
        }

        int clampedFrame = Math.Clamp(frameNumber, 1, Math.Max(1, sub.FrameCount));
        var slices = GetFrameAtlasSlices(sub, clampedFrame);
        if (slices != null)
        {
            if (applyHelpRotation && Math.Abs(p.HelpRotation) > 0.01)
            {
                float rot = (float)(p.Facing >= 0 ? p.HelpRotation : -p.HelpRotation);
                double lpx = sub.OffsetX + sub.BoundsWidth * 0.5;
                double lpy = sub.OffsetY + sub.BoundsHeight * 0.5;
                if (DrawAtlasSlicesRotated(slices, (float)p.PosX, (float)(p.PosY - 9.0), absSx, absSy, flipX, rot, tint, lpx, lpy))
                    return;
            }
            else if (DrawAtlasSlicesWorld(slices, p.PosX, p.PosY, mx, my, absSx, absSy, flipX, tint))
            {
                return;
            }
        }

        Texture2D? tex = GetOrLoadFolderFrame(sub.BasePath, clampedFrame, reportMissing: false)
                         ?? GetOrLoadFolderFrame(sub.BasePath, 1, reportMissing: true);

        if (!tex.HasValue) return;
        var t = tex.Value;

        // Exact recursive SWF bounding-box top-left (minX, minY) exported by build-sprite-db.mjs
        double minFx = sub.OffsetX;
        double minFy = sub.OffsetY;

        float drawW = (float)(t.Width * absSx);
        float drawH = (float)(t.Height * absSy);

        Rectangle src = !flipX
            ? new Rectangle(0, 0, t.Width, t.Height)
            : new Rectangle(0, 0, -t.Width, t.Height);

        if (applyHelpRotation && Math.Abs(p.HelpRotation) > 0.01)
        {
            float rot = (float)(p.Facing >= 0 ? p.HelpRotation : -p.HelpRotation);
            var dst = new Rectangle((float)p.PosX, (float)(p.PosY - 9.0), drawW, drawH);
            var origin = new Vector2(drawW * 0.5f, drawH * 0.5f);
            Raylib.DrawTexturePro(t, src, dst, origin, rot, tint);
        }
        else
        {
            double worldTop = p.PosY + my + minFy * absSy;
            double worldLeft = !flipX
                ? p.PosX + mx + minFx * absSx
                : p.PosX - (mx + (minFx + t.Width) * absSx);

            var dst = new Rectangle((float)worldLeft, (float)worldTop, drawW, drawH);
            Raylib.DrawTexturePro(t, src, dst, Vector2.Zero, 0f, tint);
        }
    }

    private void DrawFireNode(RenderFireState f, double timeSeconds)
    {
        // AS3 Fires.as:261-265 — Rank 2 burning players render the larger FIRE_BIG (DefineSprite_113_fire_big)
        string effectKey = f.PlayerBurnRank >= 2
            ? "FIRE_BIG"
            : f.IsFlamethrower
                ? (f.InAir ? "FIRE_FLAMETHROWER_AIR" : "FIRE_FLAMETHROWER")
                : (f.InAir ? "FIRE_AIR" : "FIRE");

        if (_content.Effects.TryGetValue(effectKey, out var def) && def.VariantFolders.Count > 0)
        {
            int vIdx = Math.Abs(f.Id) % def.VariantFolders.Count;
            string folder = def.VariantFolders[vIdx];
            int fc = Math.Max(1, def.FrameCount);
            int frame = 1 + ((int)(timeSeconds * def.Fps + Math.Abs(f.Id) * 3) % fc);
            var tex = GetOrLoadFolderFrame(folder, frame, reportMissing: false)
                      ?? GetOrLoadFolderFrame(folder, 1, reportMissing: false);
            if (tex.HasValue)
            {
                var t = tex.Value;
                bool flipX = (f.Id & 1) == 1;
                var src = flipX ? new Rectangle(0, 0, -t.Width, t.Height) : new Rectangle(0, 0, t.Width, t.Height);
                var dst = new Rectangle((float)f.PosX, (float)f.PosY - (f.InAir ? 0f : 2f), t.Width, t.Height);
                var origin = new Vector2(t.Width * 0.5f, t.Height * 0.65f);
                byte alpha = (byte)Math.Clamp((int)(def.Alpha * 255), 0, 255);
                Raylib.DrawTexturePro(t, src, dst, origin, 0f, new Color((byte)255, (byte)255, (byte)255, alpha));
                return;
            }
        }

        // Minimal fallback if effects.json is stripped by a custom mod
        float pulse = (float)(0.8 + 0.3 * Math.Sin(timeSeconds * 22.0 + f.Id));
        Raylib.DrawCircleV(new Vector2((float)f.PosX, (float)f.PosY - 1.5f), (float)(f.Radius * 0.72 * pulse), new Color(255, 115, 20, 195));
    }

    private void DrawParticle(VisualParticle pt)
    {
        float lifeRatio = (float)Math.Clamp(pt.Life / Math.Max(0.001, pt.MaxLife), 0.0, 1.0);

        if (_content.Effects.TryGetValue(pt.Kind, out var def) && def.VariantFolders.Count > 0)
        {
            int vIdx = Math.Abs(pt.VariantIndex) % def.VariantFolders.Count;
            string folder = def.VariantFolders[vIdx];
            int frame;
            if (def.FixedFrame.HasValue)
            {
                frame = def.FixedFrame.Value;
            }
            else
            {
                int start = Math.Max(1, pt.StartFrame > 1 ? pt.StartFrame : def.StartFrame);
                int adv = (int)Math.Floor(pt.Age * def.Fps);
                frame = def.Loop
                    ? 1 + ((start - 1 + adv) % Math.Max(1, def.FrameCount))
                    : Math.Clamp(start + adv, 1, Math.Max(1, def.FrameCount));
            }

            var tex = GetOrLoadFolderFrame(folder, frame, reportMissing: false)
                      ?? GetOrLoadFolderFrame(folder, 1, reportMissing: false);
            if (tex.HasValue)
            {
                var t = tex.Value;
                double scaleX = def.Scale * pt.ScaleX;
                double scaleY = def.Scale * pt.ScaleY;
                float drawW = (float)(t.Width * Math.Abs(scaleX));
                float drawH = (float)(t.Height * Math.Abs(scaleY));
                var src = scaleX >= 0
                    ? new Rectangle(0, 0, t.Width, t.Height)
                    : new Rectangle(0, 0, -t.Width, t.Height);
                var dst = new Rectangle((float)pt.X, (float)pt.Y, drawW, drawH);
                var origin = new Vector2(drawW * 0.5f, drawH * 0.5f);

                double alphaMul = def.FadeOut ? def.Alpha * lifeRatio : def.Alpha;
                byte aByte = (byte)Math.Clamp((int)(alphaMul * 255.0), 0, 255);
                Raylib.DrawTexturePro(t, src, dst, origin, (float)pt.AngleDeg, new Color((byte)255, (byte)255, (byte)255, aByte));
                return;
            }
        }

        // Minimal fallback for custom/modded unknown particle kinds
        byte a = (byte)(lifeRatio * 255);
        Raylib.DrawCircleV(new Vector2((float)pt.X, (float)pt.Y), (float)Math.Max(1.5, pt.Size * lifeRatio), new Color((byte)255, (byte)195, (byte)85, a));
    }

    private static bool TryParseHexColor(string hex, out Color color)
    {
        color = Color.Black;
        string s = hex.Trim().TrimStart('#');
        if (s.Length != 6 && s.Length != 8) return false;
        if (!byte.TryParse(s.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out byte r)) return false;
        if (!byte.TryParse(s.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out byte g)) return false;
        if (!byte.TryParse(s.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out byte b)) return false;
        byte a = 255;
        if (s.Length == 8 && !byte.TryParse(s.AsSpan(6, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out a)) return false;
        color = new Color(r, g, b, a);
        return true;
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
