using Raylib_cs;
using Superfighters.Client.Rendering;
using Superfighters.Client.Telemetry;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Authentic Superfighters HUD: floating per-player HP bars, responsive 1-8 player top bar
/// with weapons/ammo/powerups/teams/wins, countdown, round/match victory banners, spectator pill,
/// server notice toast, and F9 Bug Marker toast.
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

    private static readonly Color[] TeamPalette =
    {
        new(180, 185, 198, 255), // 0 = Solo
        new(80, 195, 255, 255),  // Team 1
        new(255, 95, 85, 255),   // Team 2
        new(95, 235, 120, 255),  // Team 3
        new(255, 210, 65, 255)   // Team 4
    };

    public int GetTopBarHeight(int playerCount) => playerCount > 4 ? 94 : 64;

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
        bool classicFlashControls = true,
        bool canRematch = true,
        bool isSpectating = false,
        string? noticeBanner = null,
        string? gamepadFooterPrompt = null,
        string? customMatchOverHeader = null,
        string? customMatchOverHint = null)
    {
        // AS3 Slowmotion.as:61-86 — full-screen bright pulse tint while slowmo is active
        if (world.SlowmoBrightness > 0.005)
        {
            byte pulseAlpha = (byte)Math.Clamp((int)Math.Round(world.SlowmoBrightness * 140.0), 0, 72);
            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color((byte)230, (byte)245, (byte)255, pulseAlpha));
        }

        int playerCount = world.Players.Count;
        bool twoRows = playerCount > 4;
        int topBarH = GetTopBarHeight(playerCount);

        // Top translucent bar
        Raylib.DrawRectangle(0, 0, screenWidth, topBarH, new Color(14, 16, 22, 214));
        Raylib.DrawLine(0, topBarH, screenWidth, topBarH, new Color(75, 82, 96, 255));

        // Center Round & Map badge (ASCII-only for Raylib default bitmap font)
        string centerTitle = $"R{world.RoundNumber} | FT{world.RoundsToWin}";
        int centerBadgeW = Math.Max(155, Math.Min(230, screenWidth - 4 * 155));
        if (screenWidth >= 1080)
            centerTitle = $"ROUND {world.RoundNumber} | FIRST TO {world.RoundsToWin}";
        int titleW = Raylib.MeasureText(centerTitle, 15);
        int centerTitleY = twoRows ? 22 : 12;
        Raylib.DrawText(centerTitle, (screenWidth - titleW) / 2, centerTitleY, 15, new Color(255, 215, 85, 255));

        string sub = $"{world.Map?.MapName ?? "STORAGE"}";
        if (!string.IsNullOrWhiteSpace(networkLabel) && screenWidth >= 1040)
            sub += $" | {networkLabel}" + (pingMs > 0 ? $" ({pingMs:F0}ms)" : "");
        else if (pingMs > 0)
            sub += $" ({pingMs:F0}ms)";
        if (world.Slowmo < 0.95)
            sub += " | SLOWMO";
        int subW = Raylib.MeasureText(sub, 11);
        Raylib.DrawText(sub, (screenWidth - subW) / 2, centerTitleY + 24, 11,
            world.Slowmo < 0.95 ? new Color(120, 225, 255, 255) : Color.LightGray);

        // Responsive per-player cards (1 row for <=4 players, 2 compact rows for 5-8 players)
        int maxCards = Math.Min(playerCount, 8);
        int colsPerSide = twoRows ? 2 : Math.Max(1, (maxCards + 1) / 2);
        int availSideW = Math.Max(120, (screenWidth - centerBadgeW) / 2 - 18);
        int cardGap = 6;
        int cardW = Math.Clamp((availSideW - Math.Max(0, colsPerSide - 1) * cardGap) / colsPerSide, 114, 215);
        int cardH = twoRows ? 40 : 52;
        int rowGap = 4;

        for (int i = 0; i < maxCards; i++)
        {
            var p = world.Players[i];
            int row = twoRows ? (i / 4) : 0;
            int idxInRow = twoRows ? (i % 4) : i;
            bool rightSide = (idxInRow % 2) == 1;
            int slotOnSide = idxInRow / 2;
            int cx = rightSide
                ? screenWidth - 10 - (slotOnSide + 1) * cardW - slotOnSide * cardGap
                : 10 + slotOnSide * (cardW + cardGap);
            int cy = 5 + row * (cardH + rowGap);

            Color accent = p.Team > 0 && p.Team < TeamPalette.Length
                ? TeamPalette[p.Team]
                : PlayerPalette[(int)((uint)p.PlayerId % (uint)PlayerPalette.Length)];

            Raylib.DrawRectangle(cx, cy, cardW, cardH, new Color(24, 28, 36, 225));
            Raylib.DrawRectangleLines(cx, cy, cardW, cardH, accent);

            int maxNameChars = cardW < 145 ? 7 : 10;
            string shortName = p.Name.Length > maxNameChars ? p.Name[..maxNameChars] : p.Name;
            string teamTag = p.Team > 0 ? $"T{p.Team} " : string.Empty;
            int headerFont = twoRows ? 10 : 12;
            UiText.Draw($"{teamTag}{shortName}[{p.Wins}W]", cx + 5, cy + (twoRows ? 3 : 5), headerFont, accent);

            string hpTxt = p.Hp > 0 ? $"{(int)Math.Ceiling(p.Hp)}" : "KO";
            int hpW = Raylib.MeasureText(hpTxt, headerFont);
            Raylib.DrawText(hpTxt, cx + cardW - hpW - 5, cy + (twoRows ? 3 : 5), headerFont, p.Hp > 0 ? Color.White : Color.Red);

            // HP Bar
            int hpBarY = cy + (twoRows ? 15 : 21);
            int hpBarH = twoRows ? 5 : 6;
            Raylib.DrawRectangle(cx + 5, hpBarY, cardW - 10, hpBarH, new Color(45, 20, 20, 255));
            int fillW = (int)((cardW - 10) * Math.Clamp(p.Hp / 100.0, 0.0, 1.0));
            Raylib.DrawRectangle(cx + 5, hpBarY, fillW, hpBarH, new Color(70, 215, 95, 255));

            // Stamina Bar
            int stamY = hpBarY + hpBarH + 2;
            int stamW = (int)((cardW - 10) * Math.Clamp(p.SprintEnergy / 100.0, 0.0, 1.0));
            Raylib.DrawRectangle(cx + 5, stamY, stamW, twoRows ? 2 : 3, new Color(75, 185, 255, 255));

            // Loadout summary (Flash HUD ammo counts: Shotgun = shells/4, Flamethrower = bursts/10; Player.as:411-418)
            int displayAmmo = p.RangeWeaponId?.ToUpperInvariant() switch
            {
                "SHOTGUN" => (int)Math.Ceiling(p.RangeAmmo / 4.0),
                "FLAMETHROWER" => (int)Math.Ceiling(p.RangeAmmo / 10.0),
                _ => p.RangeAmmo
            };
            string gun = p.RangeWeaponId != null ? $"{ShortWeapon(p.RangeWeaponId, cardW < 155)}({displayAmmo})" : "-";
            string melee = p.MeleeWeaponId ?? "FISTS";
            string thr = p.ThrowableWeaponId != null ? $"|{p.ThrowableWeaponId[..Math.Min(3, p.ThrowableWeaponId.Length)]}({p.ThrowableAmmo})" : string.Empty;
            string pwr = FormatPowerupTag(p.PowerupWeaponId);

            int loadoutY = cy + (twoRows ? 27 : 36);
            int loadoutRightReserve = 0;
            if (pwr.Length > 0)
            {
                int pw = Raylib.MeasureText(pwr, 10);
                Raylib.DrawRectangle(cx + cardW - pw - 9, loadoutY - 1, pw + 4, 11, new Color(18, 65, 88, 235));
                Raylib.DrawText(pwr, cx + cardW - pw - 7, loadoutY, 10, new Color(120, 235, 255, 255));
                loadoutRightReserve = pw + 10;
            }

            string loadout = (cardW - loadoutRightReserve) < 150 ? $"{gun}{thr}" : $"{gun} | {melee}{thr}";
            int maxChars = Math.Max(4, (cardW - 12 - loadoutRightReserve) / 6);
            if (loadout.Length > maxChars)
                loadout = loadout[..maxChars];
            Raylib.DrawText(loadout, cx + 5, loadoutY, 10, Color.LightGray);
        }

        // Spectator late-join pill
        if (isSpectating)
        {
            const string specTxt = "ESPECTADOR - Voce entra automaticamente no proximo round!";
            int swTxt = Raylib.MeasureText(specTxt, 14);
            int sx = (screenWidth - swTxt) / 2;
            int sy = topBarH + 8;
            Raylib.DrawRectangle(sx - 14, sy - 4, swTxt + 28, 24, new Color(18, 52, 74, 230));
            Raylib.DrawRectangleLines(sx - 14, sy - 4, swTxt + 28, 24, new Color(85, 215, 255, 255));
            Raylib.DrawText(specTxt, sx, sy + 1, 14, Color.White);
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
            string winnerName = "EMPATE";
            if (world.LastWinnerTeam > 0)
            {
                winnerName = $"TIME {world.LastWinnerTeam} VENCEU!";
            }
            else if (world.LastWinnerPlayerId >= 0)
            {
                for (int i = 0; i < world.Players.Count; i++)
                {
                    if (world.Players[i].PlayerId == world.LastWinnerPlayerId)
                    {
                        winnerName = $"{world.Players[i].Name} VENCEU!";
                        break;
                    }
                }
            }

            string header = world.Phase == RoundPhase.MatchOver
                ? (!string.IsNullOrWhiteSpace(customMatchOverHeader) ? customMatchOverHeader : $"FIM DE JOGO - {winnerName}")
                : $"ROUND {world.RoundNumber} - {winnerName}";
            int hw = UiText.Measure(header, 28);
            string hint = world.Phase == RoundPhase.MatchOver
                ? (!string.IsNullOrWhiteSpace(customMatchOverHint)
                    ? customMatchOverHint
                    : (canRematch ? "ENTER: Revanche  |  ESC: Pausa / Menu" : "Aguardando Host iniciar revanche... (ESC: Menu)"))
                : "Próximo round iniciando...";
            int hintW = UiText.Measure(hint, 14);
            int boxW = Math.Max(Math.Max(hw, hintW) + 56, 380);
            Raylib.DrawRectangle(screenWidth / 2 - boxW / 2, screenHeight / 2 - 40, boxW, 78, new Color(12, 14, 20, 228));
            Raylib.DrawRectangleLines(screenWidth / 2 - boxW / 2, screenHeight / 2 - 40, boxW, 78, new Color(255, 205, 65, 255));
            UiText.Draw(header, (screenWidth - hw) / 2, screenHeight / 2 - 24, 28, new Color(255, 220, 80, 255));
            UiText.Draw(hint, (screenWidth - hintW) / 2, screenHeight / 2 + 14, 14, Color.LightGray);
        }

        // Transient server/sandbox notice banner above footer
        if (!string.IsNullOrWhiteSpace(noticeBanner))
        {
            int nw = UiText.Measure(noticeBanner, 13);
            int nx = (screenWidth - nw) / 2;
            int ny = screenHeight - 50;
            Raylib.DrawRectangle(nx - 12, ny - 4, nw + 24, 22, new Color(22, 42, 62, 232));
            Raylib.DrawRectangleLines(nx - 12, ny - 4, nw + 24, 22, new Color(95, 215, 255, 255));
            UiText.Draw(noticeBanner, nx, ny, 13, Color.White);
        }

        // Bottom controls hint (dynamically switches between Gamepad brand glyphs and Classic/WASD keyboard)
        string footer = !string.IsNullOrWhiteSpace(gamepadFooterPrompt)
            ? gamepadFooterPrompt
            : (classicFlashControls
                ? "P1 [FLASH]: Setas + N(Melee/Pegar:Baixo+N) M(Atirar) ,(Granada) .(Powerup)  |  F1: Debug  F9: Bug Marker  ESC: Pausa"
                : "P1 [WASD]: WASD + Space(Pular) + Shift(Sprint) + F(Melee/Pegar:S+F) G(Atirar) H(Granada) E(Pegar) R(Powerup)  |  F1: Debug  ESC: Pausa");
        Raylib.DrawRectangle(0, screenHeight - 22, screenWidth, 22, new Color(12, 14, 18, 195));
        UiText.Draw(footer, 10, screenHeight - 17, 11, !string.IsNullOrWhiteSpace(gamepadFooterPrompt)
            ? new Color(140, 225, 255, 255)
            : new Color(185, 192, 204, 255));

        // F9 Bug Marker confirmation toast (left-aligned below top bar so it never collides with F1 Debug panel on the right)
        if (bugMarker.ToastTimerSeconds > 0 && !string.IsNullOrWhiteSpace(bugMarker.LastToastMessage))
        {
            int tw = Raylib.MeasureText(bugMarker.LastToastMessage, 14);
            int tx = 20;
            int ty = topBarH + 14;
            Raylib.DrawRectangle(tx - 10, ty - 6, tw + 20, 26, new Color(28, 120, 58, 235));
            Raylib.DrawRectangleLines(tx - 10, ty - 6, tw + 20, 26, new Color(120, 255, 160, 255));
            Raylib.DrawText(bugMarker.LastToastMessage, tx, ty, 14, Color.White);
        }
    }

    private static string ShortWeapon(string id, bool compact)
    {
        if (!compact) return id;
        return id.ToUpperInvariant() switch
        {
            "FLAMETHROWER" => "FLAME",
            "MACHINEGUN" => "MG",
            "GRENADELAUNCHER" => "GL",
            "SHOTGUN" => "SHG",
            "BAZOOKA" => "BZK",
            "REVOLVER" => "REV",
            "MAGNUM" => "MAG",
            "SNIPER" => "SNP",
            _ => id.Length > 6 ? id[..6] : id
        };
    }

    private static string FormatPowerupTag(string? powerupId)
    {
        if (string.IsNullOrEmpty(powerupId)) return string.Empty;
        return powerupId.ToUpperInvariant() switch
        {
            "SLOMO05" => "SLM5",
            "SLOMO10" => "SLM10",
            _ => powerupId.Length > 5 ? powerupId[..5] : powerupId
        };
    }
}
