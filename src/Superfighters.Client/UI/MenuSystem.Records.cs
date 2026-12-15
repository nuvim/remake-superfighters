using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// v1.0 Records &amp; Local Achievements panel (RECORDES):
/// Displays Stage Mode progress (12 stages + Boss Funnyman), Tutorial completion,
/// Survival 1P Solo &amp; 2P Co-op personal bests + medals, global stats, and all 8 local achievements.
/// </summary>
public sealed partial class MenuSystem
{
    public void DrawRecordsScreen(
        MenuState st,
        SaveGameData save,
        int sw,
        int sh,
        Action onBack,
        MenuNavInput nav = default,
        int connectedGamepads = 0,
        GamepadBrand activeBrand = GamepadBrand.Xbox,
        bool hasLiveBackdrop = false,
        bool muted = false,
        Action? onToggleMute = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int slide = GetSlideOffsetPx(18);
        int availH = sh - HeaderHeight - FooterHeight;
        int pw = Math.Min(sw - 28, 1080);
        int ph = Math.Min(availH - 14, 578);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(6, (availH - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 236);

        int pad = 18;
        int lx = px + pad;
        int innerW = pw - pad * 2;
        int y = py + 14;

        // Top summary KPI strip
        int kpiGap = 10;
        int kpiW = (innerW - kpiGap * 3) / 4;
        int kpiH = 54;
        DrawRecordKpi(lx, y, kpiW, kpiH, "STAGE MODE",
            $"{save.ClearedStages.Count}/{StageCampaignCatalog.TotalStages} FASES",
            save.HasAchievement(AchievementCatalog.BossFunnyman) ? "Boss Funnyman derrotado" : "Derrote o Boss na Fase 12",
            save.ClearedStages.Count >= StageCampaignCatalog.TotalStages ? AccentGreen : AccentGold);

        DrawRecordKpi(lx + (kpiW + kpiGap), y, kpiW, kpiH, "TUTORIAL",
            save.TutorialCompleted ? "CONCLUÍDO" : "PENDENTE",
            save.TutorialCompleted ? "15/15 lições dominadas" : "Complete as 15 lições",
            save.TutorialCompleted ? AccentGreen : AccentCyan);

        DrawRecordKpi(lx + (kpiW + kpiGap) * 2, y, kpiW, kpiH, "ESTATÍSTICAS",
            $"{save.TotalKills} ABATES",
            $"{save.TotalMatchesPlayed} partidas  •  {save.TotalSurvivalRuns} survival",
            AccentCyan);

        int unlockedCount = 0;
        for (int i = 0; i < AchievementCatalog.All.Count; i++)
            if (save.HasAchievement(AchievementCatalog.All[i].Id)) unlockedCount++;

        DrawRecordKpi(lx + (kpiW + kpiGap) * 3, y, kpiW, kpiH, "CONQUISTAS",
            $"{unlockedCount}/{AchievementCatalog.All.Count}",
            unlockedCount == AchievementCatalog.All.Count ? "100% Completo!" : "Progresso local salvo",
            unlockedCount == AchievementCatalog.All.Count ? AccentGold : SteelBright);

        y += kpiH + 14;

        // Middle: Survival 1P Solo & 2P Co-op Personal Bests side by side
        int survGap = 14;
        int survW = (innerW - survGap) / 2;
        int survH = 128;
        DrawSurvivalRecordCard(lx, y, survW, survH, "SURVIVAL — 1P SOLO", save.BestSurvivalSolo, AccentGold);
        DrawSurvivalRecordCard(lx + survW + survGap, y, survW, survH, "SURVIVAL — 2P CO-OP", save.BestSurvivalCoop, AccentCyan);
        y += survH + 14;

        // Bottom: 2x4 Local Achievements Grid
        UiText.DrawTitle("CONQUISTAS LOCAIS", lx, y, 13, AccentGold, shadow: false);
        y += 22;

        int botBarY = py + ph - 50;
        int gridH = Math.Max(140, botBarY - y - 10);
        int colGap = 12;
        int rowGap = 8;
        int cols = 2;
        int rows = (AchievementCatalog.All.Count + 1) / 2;
        int cardW = (innerW - colGap) / cols;
        int cardH = Math.Clamp((gridH - rowGap * (rows - 1)) / rows, 42, 62);

        for (int i = 0; i < AchievementCatalog.All.Count; i++)
        {
            var ach = AchievementCatalog.All[i];
            bool unlocked = save.HasAchievement(ach.Id);
            int col = i % cols;
            int row = i / cols;
            int cx = lx + col * (cardW + colGap);
            int cy = y + row * (cardH + rowGap);

            Color bg = unlocked ? new Color(22, 30, 22, 240) : new Color(14, 17, 23, 220);
            Color border = unlocked ? AccentGold : new Color(56, 62, 74, 210);
            Raylib.DrawRectangle(cx, cy, cardW, cardH, bg);
            Raylib.DrawRectangleLines(cx, cy, cardW, cardH, border);
            Raylib.DrawRectangle(cx, cy, 4, cardH, unlocked ? AccentGreen : new Color(64, 70, 82, 200));

            string badge = unlocked ? "[OK]" : "[--]";
            Color badgeCol = unlocked ? AccentGreen : MutedSteel;
            UiText.Draw(badge, cx + 12, cy + 8, 12, badgeCol);
            UiText.Draw(ach.Title, cx + 48, cy + 8, 13, unlocked ? AccentGold : MutedSteel);
            UiText.Draw(ach.Description, cx + 12, cy + 27, 11, unlocked ? ChalkWhite : new Color(112, 120, 134, 220));
        }

        // Bottom back bar
        Raylib.DrawLine(lx, botBarY - 6, px + pw - pad, botBarY - 6, new Color(64, 72, 86, 175));
        if (DrawButton(new Rectangle(px + pw - pad - 220, botBarY, 220, 36), "VOLTAR AO MENU (ESC)", fontSize: 13) ||
            Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
        {
            PlayClick(true);
            onBack();
        }

        DrawNoirHeader(st, sw, "RECORDES & CONQUISTAS", connectedGamepads, activeBrand, muted, onToggleMute);
        DrawNoirFooter(sw, sh, "Progresso salvo automaticamente em savegame.json  •  ESC Voltar", connectedGamepads, activeBrand);
        DrawStatusBanner(st, sw, sh);
    }

    private static void DrawRecordKpi(int x, int y, int w, int h, string label, string value, string sub, Color accent)
    {
        Raylib.DrawRectangle(x, y, w, h, new Color(14, 17, 24, 242));
        Raylib.DrawRectangleLines(x, y, w, h, PanelBorder);
        Raylib.DrawRectangle(x, y, w, 3, accent);
        UiText.Draw(label, x + 10, y + 7, 10, MutedSteel);
        UiText.Draw(value, x + 10, y + 20, 15, accent);
        UiText.Draw(sub, x + 10, y + 38, 10, ChalkWhite);
    }

    private static void DrawSurvivalRecordCard(int x, int y, int w, int h, string title, SurvivalRecord rec, Color accent)
    {
        Raylib.DrawRectangle(x, y, w, h, new Color(14, 17, 24, 242));
        Raylib.DrawRectangleLines(x, y, w, h, PanelBorder);
        Raylib.DrawRectangle(x, y, w, 3, accent);

        UiText.DrawTitle(title, x + 12, y + 10, 13, accent, shadow: false);
        string scoreTag = rec.BestScore > 0 ? $"{rec.BestScore:N0} PTS" : "SEM RECORDE";
        int stw = UiText.Measure(scoreTag, 13);
        UiText.Draw(scoreTag, x + w - stw - 12, y + 10, 13, rec.BestScore > 0 ? AccentGold : MutedSteel);

        int rowY = y + 36;
        UiText.Draw($"MELHOR TEMPO:  {rec.BestTimeFormatted}", x + 12, rowY, 12, ChalkWhite);
        UiText.Draw($"MAIOR ONDA:    ONDA {rec.BestWave:00}", x + 12, rowY + 20, 12, ChalkWhite);
        UiText.Draw($"ABATES:        {rec.BestKills}   •   DANO BÔNUS: +{rec.BestDamageBonus}", x + 12, rowY + 40, 12, MutedSteel);

        // Bronze / Silver / Gold badges
        int my = y + h - 28;
        DrawMedalBadge(x + 12, my, "BRONZE (W4)", rec.BestWave >= 4, new Color(205, 135, 72, 255));
        DrawMedalBadge(x + 122, my, "PRATA (W6)", rec.BestWave >= 6, new Color(200, 212, 224, 255));
        DrawMedalBadge(x + 224, my, "OURO (W8)", rec.BestWave >= 8, AccentGold);
    }

    private static void DrawMedalBadge(int x, int y, string label, bool earned, Color col)
    {
        int w = UiText.Measure(label, 10) + 14;
        Raylib.DrawRectangle(x, y, w, 20, earned ? new Color(28, 32, 40, 245) : new Color(12, 14, 20, 180));
        Raylib.DrawRectangleLines(x, y, w, 20, earned ? col : new Color(54, 60, 72, 180));
        UiText.Draw(label, x + 7, y + 5, 10, earned ? col : new Color(96, 102, 114, 180));
    }
}
