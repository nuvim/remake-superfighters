using System.Numerics;
using Raylib_cs;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Client.Rendering;

/// <summary>
/// F1 Debug & Telemetry Overlay:
/// - World space: static walls, CLOUD platforms, ladders, portals, weapon spawns, Box2D bodies, player hitboxes
/// - Screen space: FPS, frame ms, tick, slowmo, ping/RTT, and live AnomalyWatchdog status.
/// </summary>
public sealed class DebugOverlay
{
    public bool Enabled { get; set; }
    public bool ShowPathGrid { get; set; }

    public void DrawPathGridOverlay(RenderWorldState world)
    {
        var pg = world.Map?.PathGrid;
        if (pg == null || pg.Nodes.Count == 0) return;

        // Draw directed binds color-coded by Flash PathBind movement type
        for (int i = 0; i < pg.Binds.Count; i++)
        {
            var b = pg.Binds[i];
            if (b.FromId < 0 || b.FromId >= pg.Nodes.Count || b.ToId < 0 || b.ToId >= pg.Nodes.Count) continue;
            var n1 = pg.Nodes[b.FromId];
            var n2 = pg.Nodes[b.ToId];
            Color col = b.Kind.ToUpperInvariant() switch
            {
                "LADDER" => new Color(255, 225, 40, 175),
                "JUMP" => new Color(75, 220, 255, 165),
                "SPRINTJUMP" => new Color(40, 160, 255, 175),
                "CLOUDDOWN" => new Color(80, 245, 130, 165),
                "DIVE" => new Color(255, 145, 50, 180),
                "PORTAL" => new Color(235, 70, 255, 190),
                _ => new Color(220, 225, 235, 95)
            };
            Raylib.DrawLineEx(
                new Vector2((float)n1.X, (float)n1.Y),
                new Vector2((float)n2.X, (float)n2.Y),
                b.IsDynamic ? 1.1f : 0.7f,
                col);
        }

        // Draw PathNodes
        for (int i = 0; i < pg.Nodes.Count; i++)
        {
            var n = pg.Nodes[i];
            bool isElev = !string.IsNullOrWhiteSpace(n.ParentVarName);
            Color c = isElev ? new Color(255, 210, 50, 235) : new Color(255, 255, 255, 190);
            Raylib.DrawCircleV(new Vector2((float)n.X, (float)n.Y), isElev ? 2.6f : 1.9f, c);
        }
    }

    public void DrawWorldOverlay(RenderWorldState world)
    {
        if (world.Map != null)
        {
            // Static GroundBoxes
            foreach (var gb in world.Map.GroundBoxes)
            {
                bool isCloud = gb.Tags.Contains("CLOUD");
                bool isLadder = gb.Tags.Contains("LADDER");
                Color col = isLadder ? new Color(255, 225, 40, 120)
                    : isCloud ? new Color(40, 230, 255, 140)
                    : new Color(60, 140, 255, 80);

                float cx = (float)(gb.X * B2Settings.PixelsPerMeter);
                float cy = (float)(gb.Y * B2Settings.PixelsPerMeter);
                float w = (float)(gb.WidthExpanded * B2Settings.PixelsPerMeter);
                float h = (float)(gb.HeightExpanded * B2Settings.PixelsPerMeter);
                Raylib.DrawRectangleLinesEx(new Rectangle(cx - w * 0.5f, cy - h * 0.5f, w, h), 0.7f, col);
            }

            // Static GroundCircles (e.g. PoliceStation steel post cap)
            foreach (var gc in world.Map.GroundCircles)
            {
                float cx = (float)(gc.X * B2Settings.PixelsPerMeter);
                float cy = (float)(gc.Y * B2Settings.PixelsPerMeter);
                float r = (float)((gc.RadiusExpanded > 0 ? gc.RadiusExpanded : gc.RawRadius) * B2Settings.PixelsPerMeter);
                Raylib.DrawCircleLinesV(new Vector2(cx, cy), r, new Color(60, 180, 255, 170));
            }

            // Portals
            foreach (var pt in world.Map.Portals)
            {
                Raylib.DrawRectangleLinesEx(
                    new Rectangle((float)pt.Rect1.X, (float)pt.Rect1.Y, (float)pt.Rect1.Width, (float)pt.Rect1.Height),
                    0.9f, new Color(230, 60, 255, 200));
            }

            // Weapon Spawns
            foreach (var ws in world.Map.WeaponSpawns)
            {
                Raylib.DrawCircleLinesV(new Vector2((float)ws.X, (float)ws.Y), 4.0f, new Color(60, 255, 110, 180));
            }
        }

        // Dynamic Bodies (rotated oriented boxes matching exact Box2D transforms)
        for (int i = 0; i < world.Bodies.Count; i++)
        {
            var b = world.Bodies[i];
            Color col = b.IsWeaponDrop ? new Color(90, 255, 130, 180)
                : b.IsExplosive ? new Color(255, 70, 50, 210)
                : new Color(255, 190, 60, 160);
            if (b.IsCircle && b.RadiusPx > 0)
                Raylib.DrawCircleLinesV(new Vector2((float)b.PosX, (float)b.PosY), (float)b.RadiusPx, col);
            else
                DrawRotatedBoxLines((float)b.PosX, (float)b.PosY, (float)b.WidthPx, (float)b.HeightPx, (float)b.AngleRad, 0.7f, col);
        }

        // Player Hitboxes & Feet probes
        for (int i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            if (p.IgnoreMe || p.Gone) continue;
            float hw = (float)p.PlayerEdgeDistance;
            float h = (float)p.PlayerHeight;
            Raylib.DrawRectangleLinesEx(
                new Rectangle((float)p.PosX - hw, (float)p.PosY - h, hw * 2f, h),
                0.8f, new Color(50, 255, 90, 235));
            Raylib.DrawCircleV(new Vector2((float)p.PosX, (float)p.PosY), 1.3f, Color.Red);
        }
    }

    public void DrawScreenPanel(
        RenderWorldState world,
        int screenWidth,
        double frameMs,
        double rttMs,
        AnomalyWatchdog? watchdog,
        TelemetryLogger? telemetry)
    {
        int w = 310;
        int h = 158;
        int x = screenWidth - w - 12;
        int y = 78;

        Raylib.DrawRectangle(x, y, w, h, new Color(12, 16, 22, 215));
        Raylib.DrawRectangleLines(x, y, w, h, new Color(70, 190, 255, 220));

        int fps = Raylib.GetFPS();
        int row = y + 8;
        Raylib.DrawText("DEBUG & TELEMETRY (F1 | F2 Cam | F3 AI | F9 Bug)", x + 8, row, 11, new Color(110, 220, 255, 255));
        row += 18;
        Raylib.DrawText($"FPS: {fps} ({frameMs:F1} ms)  |  Tick: {world.Tick}  |  Slowmo: {world.Slowmo:F2}x", x + 8, row, 12, Color.White);
        row += 16;
        Raylib.DrawText($"Bodies: {world.Bodies.Count}  |  Proj: {world.Projectiles.Count}  |  Fires: {world.Fires.Count}", x + 8, row, 12, Color.LightGray);
        row += 16;
        Raylib.DrawText($"Net RTT: {(rttMs > 0 ? $"{rttMs:F0} ms" : "Local")}  |  Events: {telemetry?.TotalEvents ?? 0}", x + 8, row, 12, Color.LightGray);
        row += 16;

        int errs = watchdog?.ErrorCount ?? 0;
        int warns = watchdog?.WarnCount ?? 0;
        Color wCol = errs > 0 ? Color.Red : warns > 0 ? Color.Yellow : new Color(90, 240, 120, 255);
        Raylib.DrawText($"Watchdog: {errs} ERR / {warns} WARN  |  F9: {telemetry?.UserBugMarkers ?? 0}", x + 8, row, 12, wCol);
        row += 18;

        if (watchdog != null && watchdog.Records.Count > 0)
        {
            int start = Math.Max(0, watchdog.Records.Count - 3);
            for (int i = start; i < watchdog.Records.Count; i++)
            {
                var r = watchdog.Records[i];
                string msg = $"[t{r.Tick}] {r.Code}";
                Raylib.DrawText(msg, x + 8, row, 11, r.Severity == TelemetrySeverity.Error ? Color.Red : Color.Yellow);
                row += 14;
            }
        }
        else
        {
            Raylib.DrawText("Anomalies: 0 detected (clean)", x + 8, row, 11, new Color(120, 220, 140, 255));
        }
    }

    private static void DrawRotatedBoxLines(float cx, float cy, float w, float h, float angleRad, float thick, Color col)
    {
        float hw = w * 0.5f;
        float hh = h * 0.5f;
        float cos = MathF.Cos(angleRad);
        float sin = MathF.Sin(angleRad);

        Vector2 Rot(float lx, float ly) => new(cx + lx * cos - ly * sin, cy + lx * sin + ly * cos);
        var p0 = Rot(-hw, -hh);
        var p1 = Rot(hw, -hh);
        var p2 = Rot(hw, hh);
        var p3 = Rot(-hw, hh);

        Raylib.DrawLineEx(p0, p1, thick, col);
        Raylib.DrawLineEx(p1, p2, thick, col);
        Raylib.DrawLineEx(p2, p3, thick, col);
        Raylib.DrawLineEx(p3, p0, thick, col);
    }
}
