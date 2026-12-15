using System.Numerics;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client.Rendering;

/// <summary>Fire nodes, visual particles, and color parsing helpers.</summary>
public sealed partial class FlashSpriteRenderer
{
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

}
