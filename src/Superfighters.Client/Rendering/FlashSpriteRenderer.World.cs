using System.Numerics;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client.Rendering;

/// <summary>World ambient props, interactive buttons, foreground occlusion masks, and dynamic bodies.</summary>
public sealed partial class FlashSpriteRenderer
{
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
                float drawW = prop.Width > 0 ? (float)prop.Width : t.Width;
                float drawH = prop.Height > 0 ? (float)prop.Height : t.Height;
                var src = new Rectangle(0, 0, t.Width, t.Height);
                var dst = new Rectangle((float)(prop.X + 1.0 + map.BackgroundOffsetX), (float)(prop.Y + 1.0 + map.BackgroundOffsetY), drawW, drawH);
                var origin = new Vector2(drawW * 0.5f, drawH * 0.5f);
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
            bool flipR = !string.IsNullOrEmpty(b.PremadeType) && b.PremadeType.EndsWith("_R", StringComparison.OrdinalIgnoreCase);
            var src = new Rectangle(0, 0, flipR ? -w : w, h);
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

}
