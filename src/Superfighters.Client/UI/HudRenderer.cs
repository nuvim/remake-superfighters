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
        double pingMs = 0,
        bool classicFlashControls = true)
    {
        // AS3 Slowmotion.as:61-86 — full-screen bright pulse tint while slowmo is active
        if (world.SlowmoBrightness > 0.005)
        {
            byte pulseAlpha = (byte)Math.Clamp((int)Math.Round(world.SlowmoBrightness * 140.0), 0, 72);
            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color((byte)230, (byte)245, (byte)255, pulseAlpha));
        }

        // Top translucent bar
        Raylib.DrawRectangle(0, 0, screenWidth, 64, new Color(14, 16, 22, 210));
        Raylib.DrawLine(0, 64, screenWidth, 64, new Color(75, 82, 96, 255));

        // Center Round & Map badge (ASCII-only for Raylib default bitmap font)
        string centerTitle = $"R{world.RoundNumber} | FT{world.RoundsToWin}";
        int centerBadgeW = Math.Max(155, Math.Min(230, screenWidth - 4 * 155));
        if (screenWidth >= 1080)
            centerTitle = $"ROUND {world.RoundNumber} | FIRST TO {world.RoundsToWin}";
        int titleW = Raylib.MeasureText(centerTitle, 15);
        Raylib.DrawText(centerTitle, (screenWidth - titleW) / 2, 12, 15, new Color(255, 215, 85, 255));

        string sub = $"{world.Map?.MapName ?? "STORAGE"}";
        if (!string.IsNullOrWhiteSpace(networkLabel) && screenWidth >= 1040)
            sub += $" | {networkLabel}" + (pingMs > 0 ? $" ({pingMs:F0}ms)" : "");
        else if (pingMs > 0)
            sub += $" ({pingMs:F0}ms)";
        if (world.Slowmo < 0.95)
            sub += " | SLOWMO";
        int subW = Raylib.MeasureText(sub, 11);
        Raylib.DrawText(sub, (screenWidth - subW) / 2, 36, 11, world.Slowmo < 0.95 ? new Color(120, 225, 255, 255) : Color.LightGray);

        // Responsive per-player cards (never overlap center badge even at 800x600 with 4 players)
        int maxCards = Math.Min(world.Players.Count, 4);
        int perSide = (maxCards + 1) / 2;
        int availSideW = Math.Max(120, (screenWidth - centerBadgeW) / 2 - 18);
        int cardGap = 6;
        int cardW = Math.Clamp((availSideW - Math.Max(0, perSide - 1) * cardGap) / Math.Max(1, perSide), 118, 215);

        for (int i = 0; i < maxCards; i++)
        {
            var p = world.Players[i];
            bool rightSide = (i % 2) == 1;
            int slotOnSide = i / 2;
            int cx = rightSide
                ? screenWidth - 10 - (slotOnSide + 1) * cardW - slotOnSide * cardGap
                : 10 + slotOnSide * (cardW + cardGap);
            int cy = 6;
            Color accent = PlayerPalette[p.PlayerId % PlayerPalette.Length];

            Raylib.DrawRectangle(cx, cy, cardW, 52, new Color(24, 28, 36, 225));
            Raylib.DrawRectangleLines(cx, cy, cardW, 52, accent);

            string shortName = p.Name.Length > 9 ? p.Name[..9] : p.Name;
            Raylib.DrawText($"{shortName}[{p.Wins}W]", cx + 6, cy + 5, 12, accent);
            string hpTxt = p.Hp > 0 ? $"{(int)Math.Ceiling(p.Hp)}" : "KO";
            int hpW = Raylib.MeasureText(hpTxt, 12);
            Raylib.DrawText(hpTxt, cx + cardW - hpW - 6, cy + 5, 12, p.Hp > 0 ? Color.White : Color.Red);

            // HP Bar
            Raylib.DrawRectangle(cx + 6, cy + 21, cardW - 12, 6, new Color(45, 20, 20, 255));
            int fillW = (int)((cardW - 12) * Math.Clamp(p.Hp / 100.0, 0.0, 1.0));
            Raylib.DrawRectangle(cx + 6, cy + 21, fillW, 6, new Color(70, 215, 95, 255));

            // Stamina Bar
            int stamW = (int)((cardW - 12) * Math.Clamp(p.SprintEnergy / 100.0, 0.0, 1.0));
            Raylib.DrawRectangle(cx + 6, cy + 29, stamW, 3, new Color(75, 185, 255, 255));

            // Loadout summary (Flash HUD ammo counts: Shotgun = shells/4, Flamethrower = bursts/10; Player.as:411-418)
            int displayAmmo = p.RangeWeaponId?.ToUpperInvariant() switch
            {
                "SHOTGUN" => (int)Math.Ceiling(p.RangeAmmo / 4.0),
                "FLAMETHROWER" => (int)Math.Ceiling(p.RangeAmmo / 10.0),
                _ => p.RangeAmmo
            };
            string gun = p.RangeWeaponId != null ? $"{p.RangeWeaponId}({displayAmmo})" : "-";
            string melee = p.MeleeWeaponId ?? "FISTS";
            string thr = p.ThrowableWeaponId != null ? $"|{p.ThrowableWeaponId[..Math.Min(3, p.ThrowableWeaponId.Length)]}({p.ThrowableAmmo})" : "";
            string loadout = cardW < 155 ? $"{gun}" : $"{gun} | {melee}{thr}";
            if (loadout.Length > (cardW - 12) / 6)
                loadout = loadout[..Math.Max(4, (cardW - 12) / 6)];
            Raylib.DrawText(loadout, cx + 6, cy + 36, 10, Color.LightGray);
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

            string header = world.Phase == RoundPhase.MatchOver ? $"MATCH OVER - {winnerName}" : $"ROUND {world.RoundNumber} - {winnerName}";
            int hw = Raylib.MeasureText(header, 32);
            Raylib.DrawRectangle(screenWidth / 2 - hw / 2 - 28, screenHeight / 2 - 40, hw + 56, 78, new Color(12, 14, 20, 225));
            Raylib.DrawRectangleLines(screenWidth / 2 - hw / 2 - 28, screenHeight / 2 - 40, hw + 56, 78, new Color(255, 205, 65, 255));
            Raylib.DrawText(header, (screenWidth - hw) / 2, screenHeight / 2 - 24, 32, new Color(255, 220, 80, 255));
            string hint = world.Phase == RoundPhase.MatchOver ? "Press ENTER for Rematch or ESC for Menu" : "Next round starting...";
            int hintW = Raylib.MeasureText(hint, 14);
            Raylib.DrawText(hint, (screenWidth - hintW) / 2, screenHeight / 2 + 14, 14, Color.LightGray);
        }

        // Bottom controls hint (dynamically reflects active Classic Flash vs Modern WASD preset)
        string footer = classicFlashControls
            ? "P1 [FLASH]: Setas (Cima:Pular, Baixo:Agachar/Rolar/Dive) + N(Melee) M(Mirar/Atirar) ,(Granada) .(Powerup)  |  F1: Hitboxes  F9: Bug Marker  ESC: Menu"
            : "P1 [WASD]: WASD + Space(Jump) + Shift(Sprint) + F(Melee) G(Shoot) H(Throw) E(Grab) R(Powerup)  |  F1: Hitboxes  F9: Bug Marker  ESC: Menu";
        Raylib.DrawRectangle(0, screenHeight - 22, screenWidth, 22, new Color(12, 14, 18, 195));
        Raylib.DrawText(footer, 10, screenHeight - 17, 11, new Color(185, 192, 204, 255));

        // F9 Bug Marker confirmation toast (left-aligned below top bar so it never collides with F1 Debug panel on the right)
        if (bugMarker.ToastTimerSeconds > 0 && !string.IsNullOrWhiteSpace(bugMarker.LastToastMessage))
        {
            int tw = Raylib.MeasureText(bugMarker.LastToastMessage, 14);
            int tx = 20;
            int ty = 80;
            Raylib.DrawRectangle(tx - 10, ty - 6, tw + 20, 26, new Color(28, 120, 58, 235));
            Raylib.DrawRectangleLines(tx - 10, ty - 6, tw + 20, 26, new Color(120, 255, 160, 255));
            Raylib.DrawText(bugMarker.LastToastMessage, tx, ty, 14, Color.White);
        }
    }
}
