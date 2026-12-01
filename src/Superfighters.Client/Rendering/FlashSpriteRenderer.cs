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
    private readonly HashSet<string> _reportedMissing = new(StringComparer.OrdinalIgnoreCase);

    public int LoadedTextureCount => _textures.Values.Count(t => t.HasValue && t.Value.Id > 0);
    public int MissingSpriteCount => _reportedMissing.Count;

    public FlashSpriteRenderer(GameContentRegistry content, TelemetryLogger? telemetry = null)
    {
        _content = content;
        _telemetry = telemetry;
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
    /// Preloads and validates ALL 8 characters (all animation labels), ALL 18 weapons,
    /// Storage map background, and all Storage premade objects for --smoke-test verification.
    /// </summary>
    public (int VerifiedSprites, int MissingSprites) VerifyAllAssetsForSmokeTest(MapDef map)
    {
        int verified = 0;

        // 1. Map background
        if (!string.IsNullOrWhiteSpace(map.BackgroundImage))
        {
            if (GetOrLoadTexture(map.BackgroundImage).HasValue) verified++;
        }

        // 2. All 8 characters × every mapped animation label in sprite_database.json
        foreach (var ch in _content.Characters.Values)
        {
            if (!_content.SpriteDatabase.Characters.TryGetValue(ch.SpriteKey, out var charSprite))
            {
                _reportedMissing.Add($"character:{ch.SpriteKey}");
                _telemetry?.Log(0, "client", "missing_sprite", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["spritePath"] = ch.SpriteKey, ["reason"] = "missing_character_entry" });
                continue;
            }

            foreach (var kv in charSprite.Labels)
            {
                if (!kv.Value.ChildId.HasValue) continue;
                if (!_content.SpriteDatabase.SubSprites.TryGetValue(kv.Value.ChildId.Value.ToString(), out var sub)) continue;
                string rel = $"{sub.BasePath.TrimStart('/')}/1.png".Replace("//", "/");
                if (GetOrLoadTexture(rel).HasValue) verified++;
            }
        }

        // 3. All 18 weapons (17 with world/pickup sprites; FISTS has empty SpriteFolder)
        foreach (var w in _content.Weapons.Values)
        {
            if (string.IsNullOrWhiteSpace(w.SpriteFolder)) continue;
            string rel = $"{w.SpriteFolder.TrimEnd('/')}/1.png";
            if (GetOrLoadTexture(rel).HasValue) verified++;
        }

        // 4. Premade object sprites referenced by Storage map
        var mapObjTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                string rel = $"{def.SpriteFolder.TrimEnd('/')}/1.png";
                if (GetOrLoadTexture(rel).HasValue) verified++;
            }
        }

        return (verified, MissingSpriteCount);
    }

    public void DrawWorld(RenderWorldState world, double timeSeconds)
    {
        // 1. Background image aligned 1:1 with Storage static GroundBoxes (images/28.png sits at (1, 1))
        if (world.Map != null && !string.IsNullOrWhiteSpace(world.Map.BackgroundImage))
        {
            var bg = GetOrLoadTexture(world.Map.BackgroundImage);
            if (bg.HasValue)
            {
                float bx = (float)(1.0 + world.Map.BackgroundOffsetX);
                float by = (float)(1.0 + world.Map.BackgroundOffsetY);
                Raylib.DrawTexture(bg.Value, (int)bx, (int)by, Color.White);
            }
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

        // 3. Dynamic Box2D Objects (crates, barrels, tables, glass, elevator, debris, weapon pickups)
        for (int i = 0; i < world.Bodies.Count; i++)
        {
            DrawDynamicBody(world.Bodies[i], timeSeconds);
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

        // 5. Fighters (exact Flash affine matrices from sprite_database.json)
        for (int i = 0; i < world.Players.Count; i++)
        {
            DrawPlayer(world.Players[i], timeSeconds);
        }

        // 6. Projectiles & Rockets
        for (int i = 0; i < world.Projectiles.Count; i++)
        {
            var pr = world.Projectiles[i];
            if (pr.IsRocket)
            {
                float rad = (float)(pr.AngleDeg * Math.PI / 180.0);
                var tail = new Vector2((float)(pr.PosX - Math.Cos(rad) * 7), (float)(pr.PosY - Math.Sin(rad) * 7));
                var nose = new Vector2((float)(pr.PosX + Math.Cos(rad) * 4), (float)(pr.PosY + Math.Sin(rad) * 4));
                Raylib.DrawLineEx(tail, nose, 3.0f, new Color(95, 105, 95, 255));
                Raylib.DrawCircleV(nose, 2.0f, new Color(215, 50, 40, 255));
                Raylib.DrawCircleV(tail, 2.6f, new Color(255, 185, 55, 230));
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

        // 7. Fires
        for (int i = 0; i < world.Fires.Count; i++)
        {
            var f = world.Fires[i];
            float pulse = (float)(0.8 + 0.35 * Math.Sin(timeSeconds * 22.0 + i * 1.7));
            float rOuter = (float)(f.Radius * (f.IsFlamethrower ? 0.85 : 0.72) * pulse);
            float rInner = rOuter * 0.52f;
            Raylib.DrawCircleV(new Vector2((float)f.PosX, (float)f.PosY - 1.5f), rOuter, new Color(255, 105, 15, 195));
            Raylib.DrawCircleV(new Vector2((float)f.PosX, (float)f.PosY - 2.0f), rInner, new Color(255, 230, 80, 225));
        }

        // 8. Particles & Effects (explosions, muzzle flashes, blood, shells, dust, deflect sparks)
        for (int i = 0; i < world.Particles.Count; i++)
        {
            DrawParticle(world.Particles[i]);
        }
    }

    private void DrawDynamicBody(RenderBodyState b, double timeSeconds)
    {
        float deg = (float)(b.AngleRad * (180.0 / Math.PI));
        Texture2D? tex = null;
        if (!string.IsNullOrWhiteSpace(b.SpriteFolder))
        {
            int frame = Math.Max(1, b.VisualFrame);
            tex = GetOrLoadTexture($"{b.SpriteFolder.TrimEnd('/')}/{frame}.png", reportMissing: false)
                  ?? GetOrLoadTexture($"{b.SpriteFolder.TrimEnd('/')}/1.png", reportMissing: false);
        }

        if (tex.HasValue)
        {
            var t = tex.Value;
            float w = t.Width;
            float h = t.Height;
            var src = new Rectangle(0, 0, w, h);
            var dst = new Rectangle((float)b.PosX, (float)b.PosY, w, h);
            var origin = new Vector2(w * 0.5f, h * 0.5f);

            Color tint = Color.White;
            if (b.OnFire)
            {
                tint = new Color(255, 175, 120, 255);
            }
            else if (b.IsWeaponDrop)
            {
                // Subtle glint on ground weapons so players spot pickups clearly
                float glow = (float)(0.88 + 0.12 * Math.Sin(timeSeconds * 6.0 + b.Id));
                byte c = (byte)Math.Clamp((int)(255 * glow), 200, 255);
                tint = new Color(c, c, (byte)255, (byte)255);
            }

            Raylib.DrawTexturePro(t, src, dst, origin, deg, tint);
        }
        else
        {
            // Clean stylized fallback for debris / custom glass / elevator without explicit sprite folder
            float w = (float)Math.Max(3.0, b.WidthPx);
            float h = (float)Math.Max(3.0, b.HeightPx);
            Color fill = b.IsGlass ? new Color(175, 225, 255, 155)
                : b.IsExplosive ? new Color(205, 45, 35, 255)
                : b.IsElevator ? new Color(105, 115, 125, 255)
                : b.IsDebris ? new Color(135, 95, 58, 220)
                : new Color(145, 108, 66, 255);

            var rect = new Rectangle((float)b.PosX, (float)b.PosY, w, h);
            Raylib.DrawRectanglePro(rect, new Vector2(w * 0.5f, h * 0.5f), deg, fill);
            Raylib.DrawRectangleLinesEx(
                new Rectangle((float)(b.PosX - w * 0.5), (float)(b.PosY - h * 0.5), w, h),
                0.7f,
                new Color(35, 30, 25, 200));
        }
    }

    private void DrawPlayer(RenderPlayerState p, double timeSeconds)
    {
        if (p.IgnoreMe || p.Gone || p.Animation == "EMPTY") return;

        if (!_content.SpriteDatabase.Characters.TryGetValue(p.CharacterKey, out var charSprite))
            return;

        if (!charSprite.Labels.TryGetValue(p.Animation, out var labelEntry) &&
            !charSprite.Labels.TryGetValue("IDLE", out labelEntry))
            return;

        if (!labelEntry.ChildId.HasValue ||
            !_content.SpriteDatabase.SubSprites.TryGetValue(labelEntry.ChildId.Value.ToString(), out var sub))
            return;

        byte alphaByte = (byte)Math.Clamp((int)(p.Alpha * 255), 0, 255);
        Color tint = p.Burned
            ? new Color((byte)70, (byte)55, (byte)50, alphaByte)
            : p.BurnState >= 15
                ? new Color((byte)255, (byte)175, (byte)125, alphaByte)
                : new Color((byte)255, (byte)255, (byte)255, alphaByte);

        // In Flash, AIM_* weapon labels (ChildName == "ANIM_WPN") place ONLY the rotating arms+gun
        // on top of the standing character body. Draw the character body first, then pivot ANIM_WPN at the shoulder.
        if (string.Equals(labelEntry.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase))
        {
            if (charSprite.Labels.TryGetValue("IDLE", out var bodyLabel) &&
                bodyLabel.ChildId.HasValue &&
                _content.SpriteDatabase.SubSprites.TryGetValue(bodyLabel.ChildId.Value.ToString(), out var bodySub))
            {
                DrawCharacterSubSprite(p, bodyLabel, bodySub, frameNumber: 1, tint, applyHelpRotation: false);
            }

            int wpnFrame = Math.Clamp(p.WeaponFrameNr, 1, Math.Max(1, sub.FrameCount));
            string wpnBase = sub.BasePath.TrimStart('/');
            Texture2D? wTex = GetOrLoadTexture($"{wpnBase}/{wpnFrame}.png", reportMissing: false)
                              ?? GetOrLoadTexture($"{wpnBase}/1.png", reportMissing: true);
            if (wTex.HasValue)
            {
                var wt = wTex.Value;
                double mx = labelEntry.Matrix?.X ?? -3.0;
                double my = labelEntry.Matrix?.Y ?? -12.0;
                double sx = labelEntry.Matrix?.ScaleX ?? 1.0;
                double sy = labelEntry.Matrix?.ScaleY ?? 1.0;
                float drawW = (float)(wt.Width * sx);
                float drawH = (float)(wt.Height * sy);

                // Shoulder pivot in Flash local coordinates: (facing * mx, my)
                float shoulderX = (float)(p.PosX + p.Facing * mx);
                float shoulderY = (float)(p.PosY + my);
                float pitch = (float)(p.Facing >= 0 ? p.CurrentAimPitch : -p.CurrentAimPitch);

                // Arm/shoulder sits at left edge (right-facing) or right edge (left-facing) of ANIM_WPN texture
                Rectangle wSrc = p.Facing >= 0
                    ? new Rectangle(0, 0, wt.Width, wt.Height)
                    : new Rectangle(0, 0, -wt.Width, wt.Height);
                Vector2 wOrigin = p.Facing >= 0
                    ? new Vector2(3.0f, drawH * 0.5f)
                    : new Vector2(drawW - 3.0f, drawH * 0.5f);
                var wDst = new Rectangle(shoulderX, shoulderY, drawW, drawH);
                Raylib.DrawTexturePro(wt, wSrc, wDst, wOrigin, pitch, tint);
            }
            return;
        }

        DrawCharacterSubSprite(p, labelEntry, sub, p.AnimFrame, tint, applyHelpRotation: true);
    }

    private void DrawCharacterSubSprite(
        RenderPlayerState p,
        AnimationLabelDef labelEntry,
        SubSpriteDef sub,
        int frameNumber,
        Color tint,
        bool applyHelpRotation)
    {
        int clampedFrame = Math.Clamp(frameNumber, 1, Math.Max(1, sub.FrameCount));
        string baseRel = sub.BasePath.TrimStart('/');
        Texture2D? tex = GetOrLoadTexture($"{baseRel}/{clampedFrame}.png", reportMissing: false)
                         ?? GetOrLoadTexture($"{baseRel}/1.png", reportMissing: true);

        if (!tex.HasValue) return;
        var t = tex.Value;

        // FFDec exports every frame of a DefineSprite on the union bounding box of the whole sprite
        // (anchored to global minX/minY, NOT per-frame sub-shape translation).
        double minFx = sub.OffsetX;
        double minFy = sub.OffsetY;
        if (sub.Frames.Count > 0)
        {
            minFx = double.MaxValue;
            minFy = double.MaxValue;
            for (int i = 0; i < sub.Frames.Count; i++)
            {
                if (sub.Frames[i].X < minFx) minFx = sub.Frames[i].X;
                if (sub.Frames[i].Y < minFy) minFy = sub.Frames[i].Y;
            }
        }

        // Grounded animations like KNOCKDOWN have empty top padding in their 21x21 FFDec canvas
        // so the lying body sits at the bottom of the canvas (y = +1); align bottom to ground PosY.
        if (minFy + t.Height > 4.0 && !applyHelpRotation || (p.Animation == "KNOCKDOWN" && minFy + t.Height > 2.0))
        {
            minFy = 1.0 - t.Height;
        }

        double mx = labelEntry.Matrix?.X ?? 0;
        double my = labelEntry.Matrix?.Y ?? 0;
        double sx = labelEntry.Matrix?.ScaleX ?? 1.0;
        double sy = labelEntry.Matrix?.ScaleY ?? 1.0;

        float drawW = (float)(t.Width * sx);
        float drawH = (float)(t.Height * sy);

        Rectangle src = p.Facing >= 0
            ? new Rectangle(0, 0, t.Width, t.Height)
            : new Rectangle(0, 0, -t.Width, t.Height);

        if (applyHelpRotation && Math.Abs(p.HelpRotation) > 0.01)
        {
            // Rotate around torso pivot for DIVE, FALL_F, FALL_B, ROCKET_RIDE
            var dst = new Rectangle((float)p.PosX, (float)(p.PosY - 9.0), drawW, drawH);
            var origin = new Vector2(drawW * 0.5f, drawH * 0.5f);
            Raylib.DrawTexturePro(t, src, dst, origin, (float)p.HelpRotation, tint);
        }
        else
        {
            double worldTop = p.PosY + my + minFy * sy;
            double worldLeft = p.Facing >= 0
                ? p.PosX + mx + minFx * sx
                : p.PosX - (mx + (minFx + t.Width) * sx);

            var dst = new Rectangle((float)worldLeft, (float)worldTop, drawW, drawH);
            Raylib.DrawTexturePro(t, src, dst, Vector2.Zero, 0f, tint);
        }
    }

    private static void DrawParticle(VisualParticle pt)
    {
        float t = (float)Math.Clamp(pt.Life / Math.Max(0.001, pt.MaxLife), 0.0, 1.0);
        byte a = (byte)(t * 255);
        var pos = new Vector2((float)pt.X, (float)pt.Y);

        if (pt.Kind == "EXPLOSION_RING")
        {
            float r = (float)(pt.Size * (1.15 - t * 0.75));
            Raylib.DrawCircleV(pos, r * 0.65f, new Color((byte)255, (byte)155, (byte)30, (byte)(a * 0.75f)));
            Raylib.DrawCircleV(pos, r * 0.35f, new Color((byte)255, (byte)245, (byte)170, a));
            Raylib.DrawCircleLinesV(pos, r, new Color((byte)255, (byte)220, (byte)110, a));
        }
        else if (pt.Kind == "DEFLECT_SPARK")
        {
            Raylib.DrawCircleLinesV(pos, (float)(pt.Size * (1.2 - t * 0.5)), new Color((byte)180, (byte)240, (byte)255, a));
            Raylib.DrawCircleV(pos, 2.5f, new Color((byte)255, (byte)255, (byte)255, a));
        }
        else if (pt.Kind.Contains("MUZZLE", StringComparison.OrdinalIgnoreCase))
        {
            Raylib.DrawCircleV(pos, (float)pt.Size * t, new Color((byte)255, (byte)230, (byte)110, a));
        }
        else if (pt.Kind.Contains("BLOOD", StringComparison.OrdinalIgnoreCase))
        {
            Raylib.DrawCircleV(pos, (float)pt.Size, new Color((byte)195, (byte)20, (byte)20, a));
        }
        else if (pt.Kind.Contains("SHELL", StringComparison.OrdinalIgnoreCase))
        {
            Raylib.DrawRectangle((int)pt.X, (int)pt.Y, 2, 1, new Color((byte)230, (byte)195, (byte)70, a));
        }
        else if (pt.Kind.Contains("SMOKE", StringComparison.OrdinalIgnoreCase) || pt.Kind.Contains("DUST", StringComparison.OrdinalIgnoreCase))
        {
            Raylib.DrawCircleV(pos, (float)(pt.Size * (1.5 - t * 0.6)), new Color((byte)165, (byte)165, (byte)170, (byte)(a * 0.6f)));
        }
        else if (pt.Kind.Contains("TRACE_", StringComparison.OrdinalIgnoreCase))
        {
            Raylib.DrawCircleLinesV(pos, 7.0f, new Color((byte)240, (byte)245, (byte)255, a));
        }
        else
        {
            Raylib.DrawCircleV(pos, (float)pt.Size * t, new Color((byte)255, (byte)185, (byte)65, a));
        }
    }

    public void Dispose()
    {
        foreach (var tex in _textures.Values)
        {
            if (tex.HasValue && tex.Value.Id > 0)
                Raylib.UnloadTexture(tex.Value);
        }
        _textures.Clear();
    }
}
