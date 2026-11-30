using Raylib_cs;
using Superfighters.Client.Rendering;
using Superfighters.Client.Telemetry;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Authentic Superfighters HUD: floating per-player HP bars, top match bar with weapons/ammo/wins,
/// round countdown, round-over/match victory banners, and F9 Bug Marker toast.
/// </summary>
public sealed class HudRenderer
{
    private static readonly Color[] PlayerPalette =
    {
        new(80, 195, 255, 255),
        new(255, 95, 85, 255),
        new(95, 235, 120, 255),
        new(255, 210, 65, 255),
        new(210, 120, 255, 255),
        new(255, 145, 55, 255),
        new(90, 240, 225, 255),
        new(240, 240, 245, 255)
    };

    public void DrawWorldBars(RenderWorldState world)
    {
        for (int i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            if (p.IgnoreMe || p.Gone || p.Hp <= 0) continue;

            float barW = 20f;
            float barH = 2.6f;
            float bx = (float)p.PosX - barW * 0.5f;
            float by = (float)(p.PosY - p.PlayerHeight - 7.5);

            // Background
            Raylib.DrawRectangleRec(new Rectangle(bx - 0.5f, by - 0.5f, barW + 1f, barH + 1f), new Color(15, 15, 18, 210));
            // Trailing red damage bar
            float trailFrac = (float)Math.Clamp(p.BarHp / 100.0, 0.0, 1.0);
            Raylib.DrawRectangleRec(new Rectangle(bx, by, barW * trailFrac, barH), new Color(220, 45, 35, 230));
            // Live HP fill
            float hpFrac = (float)Math.Clamp(p.Hp / 100.0, 0.0, 1.0);
            Color hpCol = hpFrac > 0.5f ? new Color(65, 225, 85, 255)
                : hpFrac > 0.25f ? new Color(245, 195, 45, 255)
                : new Color(235, 55, 45, 255);
            Raylib.DrawRectangleRec(new Rectangle(bx, by, barW * hpFrac, barH), hpCol);
        }
    }

    public void DrawScreenHud(
        RenderWorldState world,
        int screenWidth,
        int screenHeight,
        ClientBugMarker bugMarker,
        string? networkLabel = null,
        double pingMs = 0)
    {
        // Top translucent bar
        Raylib.DrawRectangle(0, 0, screenWidth, 64, new Color(14, 16, 22, 210));
        Raylib.DrawLine(0, 64, screenWidth, 64, new Color(75, 82, 96, 255));

        // Center Round & Map badge
        string centerTitle = $"ROUND {world.RoundNumber}  •  FIRST TO {world.RoundsToWin}";
        int titleW = Raylib.MeasureText(centerTitle, 16);
        Raylib.DrawText(centerTitle, (screenWidth - titleW) / 2, 10, 16, new Color(255, 215, 85, 255));

        string sub = $"{world.Map?.MapName ?? "STORAGE"}";
        if (!string.IsNullOrWhiteSpace(networkLabel))
            sub += $"  |  {networkLabel}" + (pingMs > 0 ? $" ({pingMs:F0} ms)" : "");
        if (world.Slowmo < 0.95)
            sub += "  |  SLOWMO!";
        int subW = Raylib.MeasureText(sub, 12);
        Raylib.DrawText(sub, (screenWidth - subW) / 2, 34, 12, world.Slowmo < 0.95 ? new Color(120, 225, 255, 255) : Color.LightGray);

        // Per-player cards (left/right sides)
        int maxCards = Math.Min(world.Players.Count, 4);
        for (int i = 0; i < maxCards; i++)
        {
            var p = world.Players[i];
            bool rightSide = (i % 2) == 1;
            int cardW = 215;
            int cx = rightSide ? screenWidth - cardW - 14 - (i / 2) * (cardW + 10) : 14 + (i / 2) * (cardW + 10);
            int cy = 6;
            Color accent = PlayerPalette[p.PlayerId % PlayerPalette.Length];

            Raylib.DrawRectangle(cx, cy, cardW, 52, new Color(24, 28, 36, 225));
            Raylib.DrawRectangleLines(cx, cy, cardW, 52, accent);

            Raylib.DrawText($"{p.Name} [{p.Wins}W]", cx + 8, cy + 5, 13, accent);
            string hpTxt = p.Hp > 0 ? $"{(int)Math.Ceiling(p.Hp)} HP" : "KO";
            Raylib.DrawText(hpTxt, cx + cardW - 52, cy + 5, 12, p.Hp > 0 ? Color.White : Color.Red);

            // HP Bar
            Raylib.DrawRectangle(cx + 8, cy + 21, cardW - 16, 6, new Color(45, 20, 20, 255));
            int fillW = (int)((cardW - 16) * Math.Clamp(p.Hp / 100.0, 0.0, 1.0));
            Raylib.DrawRectangle(cx + 8, cy + 21, fillW, 6, new Color(70, 215, 95, 255));

            // Stamina Bar
            int stamW = (int)((cardW - 16) * Math.Clamp(p.SprintEnergy / 100.0, 0.0, 1.0));
            Raylib.DrawRectangle(cx + 8, cy + 29, stamW, 3, new Color(75, 185, 255, 255));

            // Loadout summary
            string gun = p.RangeWeaponId != null ? $"{p.RangeWeaponId}({p.RangeAmmo})" : "-";
            string melee = p.MeleeWeaponId ?? "FISTS";
            string thr = p.ThrowableWeaponId != null ? $"{p.ThrowableWeaponId[..Math.Min(3, p.ThrowableWeaponId.Length)]}({p.ThrowableAmmo})" : "";
            string pwr = p.PowerupWeaponId != null ? $" [{p.PowerupWeaponId}]" : "";
            string loadout = $"{gun} | {melee}" + (thr.Length > 0 ? $" | {thr}" : "") + pwr;
            Raylib.DrawText(loadout, cx + 8, cy + 36, 11, Color.LightGray);
        }

        // Countdown banner
        if (world.Phase == RoundPhase.Countdown)
        {
            string label = world.CountdownTicks > 32 ? "3" : world.CountdownTicks > 16 ? "2" : world.CountdownTicks > 4 ? "1" : "FIGHT!";
            int lw = Raylib.MeasureText(label, 64);
            Raylib.DrawText(label, (screenWidth - lw) / 2 + 3, screenHeight / 2 - 42, 64, Color.Black);
            Raylib.DrawText(label, (screenWidth - lw) / 2, screenHeight / 2 - 45, 64, new Color(255, 215, 60, 255));
        }
        else if (world.Phase is RoundPhase.RoundOver or RoundPhase.MatchOver)
        {
            string winnerName = "DRAW";
            var winner = world.Players.FirstOrDefault(pl => pl.PlayerId == world.LastWinnerPlayerId);
            if (winner != null) winnerName = $"{winner.Name} WINS!";

            string header = world.Phase == RoundPhase.MatchOver ? $"MATCH OVER — {winnerName}" : $"ROUND {world.RoundNumber} — {winnerName}";
            int hw = Raylib.MeasureText(header, 32);
            Raylib.DrawRectangle(screenWidth / 2 - hw / 2 - 28, screenHeight / 2 - 40, hw + 56, 78, new Color(12, 14, 20, 225));
            Raylib.DrawRectangleLines(screenWidth / 2 - hw / 2 - 28, screenHeight / 2 - 40, hw + 56, 78, new Color(255, 205, 65, 255));
            Raylib.DrawText(header, (screenWidth - hw) / 2, screenHeight / 2 - 24, 32, new Color(255, 220, 80, 255));
            string hint = world.Phase == RoundPhase.MatchOver ? "Press ENTER for Rematch or ESC for Menu" : "Next round starting...";
            int hintW = Raylib.MeasureText(hint, 14);
            Raylib.DrawText(hint, (screenWidth - hintW) / 2, screenHeight / 2 + 14, 14, Color.LightGray);
        }

        // Bottom controls hint
        string footer = "P1: WASD + Space(Jump) + Shift(Sprint) + F(Melee) G(Shoot) H(Throw) E(Grab) R(Powerup)  |  F1: Hitboxes  F9: Bug Marker  ESC: Menu";
        Raylib.DrawRectangle(0, screenHeight - 22, screenWidth, 22, new Color(12, 14, 18, 195));
        Raylib.DrawText(footer, 10, screenHeight - 17, 11, new Color(185, 192, 204, 255));

        // F9 Bug Marker confirmation toast
        if (bugMarker.ToastTimerSeconds > 0 && !string.IsNullOrWhiteSpace(bugMarker.LastToastMessage))
        {
            int tw = Raylib.MeasureText(bugMarker.LastToastMessage, 16);
            int tx = (screenWidth - tw) / 2;
            int ty = 78;
            Raylib.DrawRectangle(tx - 14, ty - 6, tw + 28, 30, new Color(28, 120, 58, 235));
            Raylib.DrawRectangleLines(tx - 14, ty - 6, tw + 28, 30, new Color(120, 255, 160, 255));
            Raylib.DrawText(bugMarker.LastToastMessage, tx, ty, 16, Color.White);
        }
    }
}
