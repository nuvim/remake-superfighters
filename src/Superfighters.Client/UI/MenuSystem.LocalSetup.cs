using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Classic 2011 Match Organizer (Local Setup):
/// - Mode switcher: MODO VS (classic 8-slot 2x4 grid with clickable [+] bot boxes, individual team &amp; individual bot difficulty)
///   and STAGE MODE (official 12-stage campaign with 1-4P local co-op, live enemy squad &amp; Stage 12 Boss Funnyman).
/// </summary>
public sealed partial class MenuSystem
{
    public void DrawLocalSetup(
        MenuState st,
        int sw,
        int sh,
        bool classicFlashControls,
        Action onStartLocal,
        Action onBack,
        MenuNavInput nav = default,
        Func<string, Texture2D?>? getMapPreview = null,
        InputManager? inputMgr = null,
        bool hasLiveBackdrop = false,
        bool muted = false,
        Action? onToggleMute = null,
        Action<int>? onStartStage = null,
        Action? onStartSurvival = null,
        Action? onStartSandbox = null,
        SaveGameData? saveGame = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int padCount = inputMgr?.ConnectedGamepads.Count ?? 0;
        var brand = inputMgr?.LastActiveBrand ?? GamepadBrand.Xbox;

        st.SyncLocalSlotsWithHumanCount();
        st.SelectedStageNumber = Math.Clamp(st.SelectedStageNumber, 1, StageCampaignCatalog.TotalStages);

        // Quick LB/RB or Tab cycle across VS -> Stage -> Survival
        if (nav.PrevTab || nav.NextTab || Raylib.IsKeyPressed(KeyboardKey.Tab))
        {
            PlayClick();
            int dir = nav.PrevTab ? -1 : 1;
            st.LocalMode = (LocalSetupMode)(((int)st.LocalMode + dir + 3) % 3);
        }

        int slide = GetSlideOffsetPx(18);
        int availH = sh - HeaderHeight - FooterHeight;
        int pw = Math.Min(sw - 28, 1140);
        int ph = Math.Min(availH - 14, 578);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(6, (availH - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 234);

        // =====================================================================
        //  TOP MODE + LOCAL HUMAN PLAYERS BAR
        // =====================================================================
        int barY = py + 12;
        int pad = 18;
        bool isVs = st.LocalMode == LocalSetupMode.Versus;
        bool isStage = st.LocalMode == LocalSetupMode.Stage;
        bool isSurvival = st.LocalMode == LocalSetupMode.Survival;

        if (DrawButton(new Rectangle(px + pad, barY, 108, 32), "MODO VS", primary: isVs, fontSize: 12))
        {
            if (!isVs) { PlayClick(); st.LocalMode = LocalSetupMode.Versus; }
        }

        string stageTabLbl = $"STAGE ({st.ClearedStages.Count}/12)";
        if (DrawButton(new Rectangle(px + pad + 114, barY, 134, 32), stageTabLbl, primary: isStage, fontSize: 12))
        {
            if (!isStage) { PlayClick(); st.LocalMode = LocalSetupMode.Stage; }
        }

        if (DrawButton(new Rectangle(px + pad + 254, barY, 114, 32), "SURVIVAL", primary: isSurvival, fontSize: 12))
        {
            if (!isSurvival) { PlayClick(); st.LocalMode = LocalSetupMode.Survival; }
        }

        if (onStartSandbox != null)
        {
            if (DrawButton(new Rectangle(px + pad + 374, barY, 96, 32), "SANDBOX", fontSize: 11))
            {
                PlayClick();
                onStartSandbox();
                return;
            }
        }

        // Local Humans 1P..4P selector pills (1P..2P for Survival)
        int maxHumans = isSurvival ? 2 : 4;
        if (isSurvival && st.LocalHumanCount > 2)
        {
            st.LocalHumanCount = 2;
            st.SyncLocalSlotsWithHumanCount();
        }
        int hx = px + pad + (onStartSandbox != null ? 484 : 384);
        UiText.Draw("HUMANOS:", hx, barY + 9, 11, MutedSteel);
        hx += 66;
        for (int p = 1; p <= maxHumans; p++)
        {
            bool sel = st.LocalHumanCount == p;
            var pRect = new Rectangle(hx + (p - 1) * 40, barY + 1, 35, 30);
            if (DrawPillButton(pRect, $"{p}P", sel ? AccentGold : SteelBright, fontSize: 12, clickable: true, active: sel))
            {
                PlayClick();
                st.LocalHumanCount = p;
                st.SyncLocalSlotsWithHumanCount();
            }
        }

        // Optional Pad #1 assignment toggle when gamepads are attached
        int afterHumansX = hx + maxHumans * 40 + 8;
        if (inputMgr != null && st.LocalHumanCount >= 2 && padCount > 0 && afterHumansX + 165 < px + pw - 165)
        {
            string padAssign = inputMgr.SharePad0WithP1 ? "Pad #1 → P1" : "Pad #1 → P2";
            if (DrawButton(new Rectangle(afterHumansX, barY + 2, 120, 28), padAssign, primary: !inputMgr.SharePad0WithP1, fontSize: 11))
            {
                PlayClick();
                inputMgr.SharePad0WithP1 = !inputMgr.SharePad0WithP1;
            }
        }

        // Far-right live summary badge
        int activeTotal = st.CountActiveLocalSlots();
        var curStage = StageCampaignCatalog.GetStage(st.SelectedStageNumber);
        string rightChip = isSurvival
            ? (st.LocalHumanCount >= 2 ? "2P CO-OP • ONDAS INFINITAS" : "1P SOLO • ONDAS INFINITAS")
            : isStage
                ? $"CO-OP {st.LocalHumanCount}P vs {curStage.EnemyDifficulties.Length} INIMIGOS"
                : $"LUTADORES: {activeTotal}/8";
        int rcw = UiText.Measure(rightChip, 11) + 18;
        int rcx = px + pw - pad - rcw;
        Raylib.DrawRectangle(rcx, barY + 4, rcw, 24, new Color(24, 30, 40, 245));
        Raylib.DrawRectangleLines(rcx, barY + 4, rcw, 24, isSurvival ? AccentCyan : (isStage ? AccentRed : AccentGold));
        UiText.Draw(rightChip, rcx + 9, barY + 10, 11, AccentGold);

        Raylib.DrawLine(px + pad, py + 52, px + pw - pad, py + 52, new Color(72, 80, 96, 185));

        int contentY = py + 62;
        int botBarY = py + ph - 52;
        int contentH = botBarY - contentY - 10;

        bool canStart;
        string startButtonLabel;
        if (isVs)
        {
            DrawVersusOrganizer(st, px, contentY, pw, contentH, pad, classicFlashControls, inputMgr, nav);
            canStart = st.CountActiveLocalSlots() >= 2;
            startButtonLabel = canStart ? $"INICIAR PARTIDA ({st.CountActiveLocalSlots()} LUTADORES)" : "ADICIONE AO MENOS 2 LUTADORES";
        }
        else if (isStage)
        {
            DrawStageModeOrganizer(st, px, contentY, pw, contentH, pad, classicFlashControls, inputMgr, nav);
            canStart = true;
            startButtonLabel = curStage.IsBossStage
                ? "INICIAR FASE 12 — BOSS FUNNYMAN"
                : $"INICIAR FASE {curStage.Number:00} — {curStage.Title.ToUpperInvariant()}";
        }
        else
        {
            DrawSurvivalOrganizer(st, saveGame, px, contentY, pw, contentH, pad, getMapPreview);
            canStart = true;
            startButtonLabel = st.LocalHumanCount >= 2 ? "INICIAR SURVIVAL (2P CO-OP)" : "INICIAR SURVIVAL (1P SOLO)";
        }

        // =====================================================================
        //  BOTTOM ACTION BAR
        // =====================================================================
        Raylib.DrawLine(px + 16, botBarY - 8, px + pw - 16, botBarY - 8, new Color(64, 72, 86, 175));
        int actW = Math.Min(420, (pw - 56) / 2);
        bool startTrigger = canStart && (Raylib.IsKeyPressed(KeyboardKey.Enter) || nav.Pause);
        if ((DrawButton(new Rectangle(px + pad, botBarY, actW, 38), startButtonLabel, primary: canStart, danger: !canStart, fontSize: 15) && canStart) || startTrigger)
        {
            PlayClick();
            if (isSurvival && onStartSurvival != null)
                onStartSurvival();
            else if (isStage && onStartStage != null)
                onStartStage(st.SelectedStageNumber);
            else
                onStartLocal();
        }

        if (DrawButton(new Rectangle(px + pw - actW - pad, botBarY, actW, 38), "VOLTAR (ESC)", fontSize: 14) ||
            Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
        {
            PlayClick(true);
            onBack();
        }

        string headerTitle = isSurvival
            ? "SURVIVAL — ONDAS INFINITAS 1:1 FLASH"
            : isStage
                ? "STAGE MODE — CAMPANHA CLÁSSICA 12 FASES"
                : "ORGANIZADOR DE PARTIDA — MODO VS (1-4P / BOTS)";
        string footerHint = isSurvival
            ? "TAB Alternar Modo  •  Escolha 1P Solo ou 2P Co-op e seu lutador  •  ENTER Iniciar Survival"
            : isStage
                ? "TAB Alternar Modo  •  Clique em uma Fase (01–12)  •  ENTER Iniciar Fase  •  ESC Voltar"
                : "TAB Alternar Modo  •  Clique em [+] para adicionar Bot  •  Clique no Time/IA para personalizar";

        DrawNoirHeader(st, sw, headerTitle, padCount, brand, muted, onToggleMute);
        DrawNoirFooter(sw, sh, footerHint, padCount, brand);
        DrawStatusBanner(st, sw, sh);
    }

    private void DrawVersusOrganizer(
        MenuState st, int px, int contentY, int pw, int contentH, int pad,
        bool classicFlashControls, InputManager? inputMgr, MenuNavInput nav)
    {
        int rightW = Math.Clamp((int)(pw * 0.34f), 320, 390);
        int leftW = pw - pad * 3 - rightW;
        int lx = px + pad;
        int rx = lx + leftW + pad;

        // ---- LEFT: CLASSIC 2011 8-SLOT FIGHTER GRID (2 cols x 4 rows) ----
        int colGap = 12;
        int rowGap = 10;
        int cardW = (leftW - colGap) / 2;
        int cardH = Math.Clamp((contentH - rowGap * 3) / 4, 88, 108);

        for (int i = 0; i < 8; i++)
        {
            int col = i % 2;
            int row = i / 2;
            int cx = lx + col * (cardW + colGap);
            int cy = contentY + row * (cardH + rowGap);
            var slot = st.LocalSlots[i];

            if (slot.IsActive)
            {
                DrawActiveVsSlotCard(st, slot, i, cx, cy, cardW, cardH, classicFlashControls, inputMgr);
            }
            else
            {
                DrawAddBotSlotCard(st, slot, i, cx, cy, cardW, cardH);
            }
        }

        // ---- RIGHT: MAP CAROUSEL + QUICK PRESETS + RULES ----
        int mapH = Math.Clamp((int)(contentH * 0.38f), 138, 168);
        var mapRect = new Rectangle(rx, contentY, rightW, mapH);
        DrawMapPreviewCard(st.SelectedMapId, mapRect);

        // Dark overlay ribbon with map name & < > carousel controls
        int ribH = 32;
        int ribY = (int)(mapRect.Y + mapRect.Height - ribH);
        Raylib.DrawRectangle((int)mapRect.X + 2, ribY, (int)mapRect.Width - 4, ribH - 2, new Color(5, 6, 9, 224));
        Raylib.DrawLine((int)mapRect.X + 2, ribY, (int)(mapRect.X + mapRect.Width - 2), ribY, new Color(255, 255, 255, 35));

        string mapLabel = GetMapDisplayName(st.SelectedMapId);
        int mlw = UiText.MeasureTitle(mapLabel, 14);
        UiText.DrawTitle(mapLabel, (int)(mapRect.X + (mapRect.Width - mlw) * 0.5f), ribY + 8, 14,
            st.SelectedMapId.Equals("random", StringComparison.OrdinalIgnoreCase) ? AccentGold : ChalkWhite);

        if (_mapIds.Length > 1)
        {
            if (DrawButton(new Rectangle(mapRect.X + 6, ribY + 4, 32, 22), "<", fontSize: 13))
            {
                PlayClick();
                st.SelectedMapId = CycleMapWithRandom(st.SelectedMapId, -1);
            }
            if (DrawButton(new Rectangle(mapRect.X + mapRect.Width - 38, ribY + 4, 32, 22), ">", fontSize: 13))
            {
                PlayClick();
                st.SelectedMapId = CycleMapWithRandom(st.SelectedMapId, 1);
            }
        }

        int curMapIdx = st.SelectedMapId.Equals("random", StringComparison.OrdinalIgnoreCase)
            ? _mapIds.Length + 1
            : Math.Max(1, Array.FindIndex(_mapIds, m => m.Equals(st.SelectedMapId, StringComparison.OrdinalIgnoreCase)) + 1);
        string chipTxt = $"{curMapIdx}/{_mapIds.Length + (_mapIds.Length > 1 ? 1 : 0)}";
        Raylib.DrawRectangle((int)mapRect.X + 6, (int)mapRect.Y + 6, 36, 17, new Color(5, 6, 9, 212));
        UiText.Draw(chipTxt, (int)mapRect.X + 12, (int)mapRect.Y + 9, 10, AccentGold);

        // Quick preset buttons strip: FFA | 2v2 | + BOT | LIMPAR
        int py0 = (int)(mapRect.Y + mapRect.Height) + 10;
        int btnGap = 6;
        int qW = (rightW - btnGap * 3) / 4;
        if (DrawButton(new Rectangle(rx, py0, qW, 28), "FFA", fontSize: 11))
        {
            PlayClick();
            for (int i = 0; i < 8; i++)
                if (st.LocalSlots[i].IsActive) st.LocalSlots[i].Team = 0;
        }
        if (DrawButton(new Rectangle(rx + (qW + btnGap), py0, qW, 28), "2v2", fontSize: 11))
        {
            PlayClick();
            Apply2v2Preset(st);
        }
        if (DrawButton(new Rectangle(rx + (qW + btnGap) * 2, py0, qW, 28), "+ BOT", primary: st.CountActiveLocalSlots() < 8, fontSize: 11))
        {
            if (ActivateNextBotSlot(st)) PlayClick();
        }
        if (DrawButton(new Rectangle(rx + (qW + btnGap) * 3, py0, qW, 28), "LIMPAR", danger: true, fontSize: 11))
        {
            PlayClick(true);
            ClearExtraBotSlots(st);
        }

        // Match rule controls
        int ry = py0 + 38;
        int step = contentH >= 430 ? 38 : 33;

        // Rounds (FT)
        UiText.Draw($"Rounds (FT):  {st.RoundsToWin}", rx, ry + 7, 14, ChalkWhite);
        if (DrawButton(new Rectangle(rx + rightW - 86, ry, 38, 28), "-", fontSize: 15)) { PlayClick(); st.RoundsToWin = Math.Max(1, st.RoundsToWin - 1); }
        if (DrawButton(new Rectangle(rx + rightW - 42, ry, 38, 28), "+", fontSize: 15)) { PlayClick(); st.RoundsToWin = Math.Min(15, st.RoundsToWin + 1); }
        ry += step;

        // Starter loadout
        UiText.Draw("Equip. inicial:", rx, ry + 7, 14, ChalkWhite);
        string loadoutTxt = st.GiveDefaultStartLoadout ? "PISTOLA + 3 GRAN." : "SEM ARMAS";
        if (DrawButton(new Rectangle(rx + rightW - 156, ry, 156, 28), loadoutTxt, primary: st.GiveDefaultStartLoadout, fontSize: 11))
        {
            PlayClick();
            st.GiveDefaultStartLoadout = !st.GiveDefaultStartLoadout;
        }
        ry += step;

        // Default Bot Difficulty (for new bots) + Apply All button
        UiText.Draw("IA Padrão:", rx, ry + 7, 14, ChalkWhite);
        Color defDiffCol = GetBotDifficultyColor(st.BotDifficulty);
        if (DrawPillButton(new Rectangle(rx + rightW - 210, ry + 1, 102, 26), GetBotDifficultyShortLabel(st.BotDifficulty), defDiffCol, fontSize: 11))
        {
            PlayClick();
            st.BotDifficulty = (BotDifficultyPreset)(((int)st.BotDifficulty + 1) % 4);
        }
        if (DrawButton(new Rectangle(rx + rightW - 102, ry, 102, 28), "APLICAR TODOS", fontSize: 10))
        {
            PlayClick();
            for (int i = 0; i < 8; i++)
                if (st.LocalSlots[i].IsBot) st.LocalSlots[i].Difficulty = st.BotDifficulty;
        }
        ry += step + 4;

        // Live Matchup Summary Card at bottom of right column
        int sumH = Math.Max(54, contentY + contentH - ry);
        Raylib.DrawRectangle(rx, ry, rightW, sumH, new Color(12, 15, 22, 232));
        Raylib.DrawRectangleLines(rx, ry, rightW, sumH, PanelBorder);
        Raylib.DrawRectangle(rx, ry, 3, sumH, AccentGold);

        int humans = 0, bots = 0;
        var teamCounts = new int[5];
        for (int i = 0; i < 8; i++)
        {
            var s = st.LocalSlots[i];
            if (!s.IsActive) continue;
            if (s.IsBot) bots++; else humans++;
            teamCounts[Math.Clamp(s.Team, 0, 4)]++;
        }

        string line1 = $"{humans} Humano(s)  •  {bots} Bot(s)  •  FT {st.RoundsToWin}";
        UiText.DrawTitle(line1, rx + 12, ry + 9, 13, ChalkWhite, shadow: false);

        string line2 = BuildTeamBreakdownLine(teamCounts, humans + bots);
        UiText.Draw(line2, rx + 12, ry + 30, 11, humans + bots >= 2 ? AccentCyan : AccentGold);
        if (sumH >= 64)
            UiText.Draw("Dica: use < > p/ escolher ? Aleatório ou lutadores criados.", rx + 12, ry + 48, 10, MutedSteel);
    }

    private void DrawActiveVsSlotCard(
        MenuState st, LocalFighterSlot slot, int slotIndex,
        int x, int y, int w, int h, bool classicFlashControls, InputManager? inputMgr)
    {
        Raylib.DrawRectangle(x, y, w, h, slot.IsBot ? new Color(14, 18, 24, 240) : new Color(18, 22, 31, 246));
        Raylib.DrawRectangleLines(x, y, w, h, slot.IsBot ? PanelBorder : SteelBright);
        Raylib.DrawRectangle(x, y, 3, h, slot.IsBot ? GetBotDifficultyColor(slot.Difficulty) : GetTeamTileColor(slot.Team));

        int pSize = Math.Clamp(h - 24, 56, 76);
        int px = x + 10;
        int py = y + (h - pSize) / 2;
        DrawFighterPortraitTile(px, py, pSize, slot.CharacterIndex, slot.Team, poseSlot: slotIndex);

        int tx = px + pSize + 10;
        int tw = w - (tx - x) - 8;

        // Row 1: Slot label + controls hint (or [×] remove for bot)
        string title = slot.IsBot ? $"BOT {slotIndex + 1}" : $"PLAYER {slotIndex + 1}";
        UiText.Draw(title, tx, y + 8, 11, slot.IsBot ? AccentCyan : AccentGold);
        if (!slot.IsBot)
        {
            string ctrl = GetHumanControlHint(slotIndex, classicFlashControls, inputMgr);
            int titleW = UiText.Measure(title, 11);
            UiText.Draw($"• {ctrl}", tx + titleW + 6, y + 8, 10, MutedSteel);
        }
        else
        {
            // Keep at least 1 bot in 1P solo if needed, or let user freely toggle any bot slot
            bool canRemove = st.LocalHumanCount >= 2 || st.CountActiveLocalSlots() > 2;
            if (canRemove && DrawButton(new Rectangle(x + w - 28, y + 6, 22, 19), "×", danger: true, fontSize: 12))
            {
                PlayClick(true);
                slot.IsActive = false;
                return;
            }
        }

        // Row 2: < CHARACTER NAME >
        int nameY = y + Math.Clamp((int)(h * 0.28f), 24, 30);
        if (DrawButton(new Rectangle(tx, nameY, 24, 24), "<", fontSize: 12))
        {
            PlayClick();
            slot.CharacterIndex = CycleCharacterWithRandom(slot.CharacterIndex, -1);
            TriggerPortraitPose(slotIndex);
            st.SyncLegacyPlayerChars();
        }
        if (DrawButton(new Rectangle(tx + tw - 24, nameY, 24, 24), ">", fontSize: 12))
        {
            PlayClick();
            slot.CharacterIndex = CycleCharacterWithRandom(slot.CharacterIndex, +1);
            TriggerPortraitPose(slotIndex);
            st.SyncLegacyPlayerChars();
        }

        string charLabel = slot.CharacterIndex <= 0 ? "? ALEATÓRIO" : GetCharName(slot.CharacterIndex).ToUpperInvariant();
        if (charLabel.Length > 15) charLabel = charLabel[..15];
        int cnw = UiText.MeasureTitle(charLabel, 14);
        UiText.DrawTitle(charLabel, tx + 26 + (tw - 52 - cnw) / 2, nameY + 4, 14,
            slot.CharacterIndex <= 0 ? AccentGold : ChalkWhite, shadow: false);

        // Row 3: Team pill + (Bot individual difficulty pill OR Human badge)
        int botY = y + h - 30;
        string teamStr = slot.Team == 0 ? "SOLO" : $"TIME {slot.Team}";
        int teamW = 74;
        if (DrawPillButton(new Rectangle(tx, botY, teamW, 23), teamStr, GetTeamTileColor(slot.Team), fontSize: 10))
        {
            PlayClick();
            slot.Team = (slot.Team + 1) % 5;
        }

        if (slot.IsBot)
        {
            int diffX = tx + teamW + 6;
            int diffW = Math.Max(82, tw - teamW - 6);
            string diffLbl = $"IA: {GetBotDifficultyShortLabel(slot.Difficulty)}";
            if (DrawPillButton(new Rectangle(diffX, botY, diffW, 23), diffLbl, GetBotDifficultyColor(slot.Difficulty), fontSize: 10))
            {
                PlayClick();
                slot.Difficulty = (BotDifficultyPreset)(((int)slot.Difficulty + 1) % 4);
            }
        }
        else
        {
            string tag = slot.CharacterIndex <= 0 ? "Sortear" : $"#{slot.CharacterIndex}";
            UiText.Draw($"HUMANO  •  {tag}", tx + teamW + 10, botY + 6, 10, MutedSteel);
        }
    }

    private void DrawAddBotSlotCard(MenuState st, LocalFighterSlot slot, int slotIndex, int x, int y, int w, int h)
    {
        var rect = new Rectangle(x, y, w, h);
        bool hovered = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), rect);

        Raylib.DrawRectangleRec(rect, hovered ? new Color(22, 28, 36, 226) : new Color(9, 11, 16, 168));
        Raylib.DrawRectangleLinesEx(rect, hovered ? 1.5f : 1f, hovered ? AccentGold : new Color(52, 60, 74, 165));

        int boxSize = Math.Clamp(h - 36, 40, 56);
        int bx = x + 16;
        int by = y + (h - boxSize) / 2;
        Raylib.DrawRectangle(bx, by, boxSize, boxSize, hovered ? new Color(36, 52, 44, 240) : new Color(16, 20, 28, 220));
        Raylib.DrawRectangleLines(bx, by, boxSize, boxSize, hovered ? AccentGold : PanelBorder);

        int pw = UiText.MeasureTitle("+", 24);
        UiText.DrawTitle("+", bx + (boxSize - pw) / 2, by + (boxSize - 24) / 2 - 1, 24, hovered ? AccentGold : SteelBright, shadow: false);

        int tx = bx + boxSize + 14;
        UiText.DrawTitle($"SLOT {slotIndex + 1}  —  ADICIONAR BOT", tx, y + h / 2 - 16, 13, hovered ? ChalkWhite : new Color(164, 172, 188, 220), shadow: false);
        UiText.Draw($"Clique para ativar Bot ({GetBotDifficultyShortLabel(st.BotDifficulty)})", tx, y + h / 2 + 4, 11, hovered ? AccentCyan : MutedSteel);

        if (hovered && Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            PlayClick();
            slot.IsActive = true;
            slot.IsBot = true;
            slot.Difficulty = st.BotDifficulty;
            if (slot.CharacterIndex <= 0)
                slot.CharacterIndex = PickUnusedCharacter(st, slotIndex);
            TriggerPortraitPose(slotIndex);
        }
    }

    // =========================================================================
    //  STAGE MODE (Official 12-Stage Co-op Campaign Selector!)
    // =========================================================================
    private void DrawStageModeOrganizer(
        MenuState st, int px, int contentY, int pw, int contentH, int pad,
        bool classicFlashControls, InputManager? inputMgr, MenuNavInput nav)
    {
        int leftW = (pw - pad * 3) / 2;
        int rightW = pw - pad * 3 - leftW;
        int lx = px + pad;
        int rx = lx + leftW + pad;

        if (nav.Left) { PlayClick(); st.SelectedStageNumber = st.SelectedStageNumber > 1 ? st.SelectedStageNumber - 1 : StageCampaignCatalog.TotalStages; }
        if (nav.Right) { PlayClick(); st.SelectedStageNumber = st.SelectedStageNumber < StageCampaignCatalog.TotalStages ? st.SelectedStageNumber + 1 : 1; }

        var stage = StageCampaignCatalog.GetStage(st.SelectedStageNumber);
        string resolvedMap = StageCampaignCatalog.ResolveMapId(stage, _content, out bool isFallbackMap);

        // ---- LEFT TOP: YOUR CO-OP TEAM (TEAM 1, 1P..4P) ----
        UiText.DrawTitle($"SEU TIME (TIME 1 — CO-OP {st.LocalHumanCount}P)", lx, contentY, 14, AccentCyan, shadow: false);
        Raylib.DrawLine(lx, contentY + 20, lx + leftW, contentY + 20, new Color(72, 80, 96, 165));

        int teamTop = contentY + 26;
        int hGap = 10;
        int hCardW = (leftW - hGap) / 2;
        int hCardH = st.LocalHumanCount <= 2 ? 96 : 78;

        for (int i = 0; i < st.LocalHumanCount; i++)
        {
            int col = i % 2;
            int row = i / 2;
            int cx = lx + col * (hCardW + hGap);
            int cy = teamTop + row * (hCardH + 8);
            var slot = st.LocalSlots[i];

            Raylib.DrawRectangle(cx, cy, hCardW, hCardH, new Color(16, 22, 32, 240));
            Raylib.DrawRectangleLines(cx, cy, hCardW, hCardH, SteelBright);
            Raylib.DrawRectangle(cx, cy, 3, hCardH, GetTeamTileColor(1));

            int pSize = Math.Clamp(hCardH - 20, 48, 68);
            DrawFighterPortraitTile(cx + 9, cy + (hCardH - pSize) / 2, pSize, slot.CharacterIndex, team: 1, poseSlot: i);

            int tx = cx + pSize + 18;
            int tw = hCardW - (tx - cx) - 8;
            UiText.Draw($"PLAYER {i + 1}  •  TIME 1", tx, cy + 8, 10, AccentGold);
            string ctrl = GetHumanControlHint(i, classicFlashControls, inputMgr);
            UiText.Draw(ctrl, tx, cy + 22, 10, MutedSteel);

            int ny = cy + hCardH - 30;
            if (DrawButton(new Rectangle(tx, ny, 22, 22), "<", fontSize: 11))
            {
                PlayClick();
                slot.CharacterIndex = CycleCharacterWithRandom(slot.CharacterIndex, -1);
                TriggerPortraitPose(i);
                st.SyncLegacyPlayerChars();
            }
            if (DrawButton(new Rectangle(tx + tw - 22, ny, 22, 22), ">", fontSize: 11))
            {
                PlayClick();
                slot.CharacterIndex = CycleCharacterWithRandom(slot.CharacterIndex, +1);
                TriggerPortraitPose(i);
                st.SyncLegacyPlayerChars();
            }
            string cName = slot.CharacterIndex <= 0 ? "? ALEAT." : GetCharName(slot.CharacterIndex).ToUpperInvariant();
            if (cName.Length > 11) cName = cName[..11];
            int cnw = UiText.MeasureTitle(cName, 13);
            UiText.DrawTitle(cName, tx + 24 + (tw - 48 - cnw) / 2, ny + 4, 13, slot.CharacterIndex <= 0 ? AccentGold : ChalkWhite, shadow: false);
        }

        if (st.LocalHumanCount == 1)
        {
            int hintX = lx + hCardW + hGap;
            Raylib.DrawRectangle(hintX, teamTop, hCardW, hCardH, new Color(10, 13, 20, 175));
            Raylib.DrawRectangleLines(hintX, teamTop, hCardW, hCardH, new Color(54, 62, 76, 170));
            UiText.DrawTitle("CO-OP DISPONÍVEL!", hintX + 14, teamTop + 18, 13, AccentGold, shadow: false);
            UiText.Draw("Clique em 2P, 3P ou 4P acima", hintX + 14, teamTop + 42, 11, ChalkWhite);
            UiText.Draw("para encarar as 12 fases juntos!", hintX + 14, teamTop + 58, 11, MutedSteel);
        }

        // ---- LEFT BOTTOM: ENEMY SQUAD PREVIEW FOR SELECTED STAGE ----
        int enemySectionY = teamTop + (st.LocalHumanCount <= 2 ? hCardH + 18 : hCardH * 2 + 22);
        string enemyHeader = stage.IsBossStage
            ? $"FASE {stage.Number:00} — BOSS FINAL: FUNNYMAN + ESCOLTA (TIME 2)"
            : $"ESQUADRÃO INIMIGO — FASE {stage.Number:00}: {stage.Title.ToUpperInvariant()}";
        UiText.DrawTitle(enemyHeader, lx, enemySectionY, 13, stage.IsBossStage ? AccentRed : AccentGold, shadow: false);
        Raylib.DrawLine(lx, enemySectionY + 19, lx + leftW, enemySectionY + 19, new Color(72, 80, 96, 165));

        int eGridY = enemySectionY + 26;
        int eAvailH = Math.Max(120, contentY + contentH - eGridY);
        int eCardW = (leftW - 10) / 2;
        int eCardH = Math.Clamp((eAvailH - 10) / 2, 62, 86);
        int[] roster = _content.GetSortedCharacterIds();

        for (int i = 0; i < stage.EnemyDifficulties.Length; i++)
        {
            int col = i % 2;
            int row = i / 2;
            int ex = lx + col * (eCardW + 10);
            int ey = eGridY + row * (eCardH + 8);
            bool isBoss = i == 0 && stage.IsBossStage;
            var diff = stage.EnemyDifficulties[i];
            int previewChar = isBoss
                ? _content.ClampCharacterId(stage.BossCharacterIndex!.Value)
                : roster[(stage.Number * 3 + i * 2) % roster.Length];
            if (!isBoss && stage.IsBossStage && previewChar == StageCampaignCatalog.FunnymanCharacterIndex && roster.Length > 1)
                previewChar = roster[(stage.Number + i + 1) % roster.Length];

            Raylib.DrawRectangle(ex, ey, eCardW, eCardH, isBoss ? new Color(36, 14, 16, 240) : new Color(16, 16, 22, 232));
            Raylib.DrawRectangleLines(ex, ey, eCardW, eCardH, isBoss ? AccentRed : PanelBorder);
            Raylib.DrawRectangle(ex, ey, 3, eCardH, isBoss ? AccentGold : GetTeamTileColor(2));

            int epSize = Math.Clamp(eCardH - 16, 44, 62);
            DrawFighterPortraitTile(ex + 8, ey + (eCardH - epSize) / 2, epSize, previewChar, team: 2, highlighted: isBoss);

            int etx = ex + epSize + 16;
            string eTitle = isBoss ? "FUNNYMAN  [BOSS]" : $"INIMIGO {i + 1}";
            UiText.DrawTitle(eTitle, etx, ey + 10, 13, isBoss ? AccentGold : ChalkWhite, shadow: false);
            string eSub = isBoss ? "Chefe Final • Time 2" : "Lutador Aleatório • Time 2";
            UiText.Draw(eSub, etx, ey + 28, 10, MutedSteel);
            DrawPillButton(new Rectangle(etx, ey + eCardH - 28, 102, 20), $"IA: {GetBotDifficultyShortLabel(diff)}", GetBotDifficultyColor(diff), fontSize: 10, clickable: false);
        }

        // ---- RIGHT TOP: RESOLVED STAGE ARENA PREVIEW ----
        int mapH = Math.Clamp((int)(contentH * 0.34f), 126, 152);
        var mapRect = new Rectangle(rx, contentY, rightW, mapH);
        DrawMapPreviewCard(resolvedMap, mapRect);

        // Top-left stage badge + cleared badge
        bool cleared = st.ClearedStages.Contains(stage.Number);
        string badgeText = cleared ? $"FASE {stage.Number:00}/12  •  CONCLUÍDA" : $"FASE {stage.Number:00}/12";
        int bw = UiText.Measure(badgeText, 11) + 16;
        Raylib.DrawRectangle((int)mapRect.X + 8, (int)mapRect.Y + 8, bw, 20, new Color(6, 8, 12, 225));
        Raylib.DrawRectangleLines((int)mapRect.X + 8, (int)mapRect.Y + 8, bw, 20, cleared ? AccentGreen : AccentGold);
        UiText.Draw(badgeText, (int)mapRect.X + 16, (int)mapRect.Y + 12, 11, cleared ? AccentGreen : AccentGold);

        // Bottom ribbon on map card
        int ribH = 30;
        int ribY = (int)(mapRect.Y + mapRect.Height - ribH);
        Raylib.DrawRectangle((int)mapRect.X + 2, ribY, (int)mapRect.Width - 4, ribH - 2, new Color(5, 6, 9, 225));
        string arenaTitle = isFallbackMap
            ? $"{GetMapDisplayName(resolvedMap)}  (ARENA TEMP. P/ HAZARDOUS)"
            : GetMapDisplayName(resolvedMap);
        int atw = UiText.MeasureTitle(arenaTitle, 13);
        UiText.DrawTitle(arenaTitle, (int)(mapRect.X + (mapRect.Width - atw) * 0.5f), ribY + 8, 13, isFallbackMap ? AccentGold : ChalkWhite, shadow: false);

        // ---- RIGHT BOTTOM: 12-STAGE SELECTOR GRID (3 rows x 4 cols) ----
        int gridHeaderY = contentY + mapH + 10;
        UiText.DrawTitle($"SELECIONE A FASE  ({st.ClearedStages.Count}/12 CONCLUÍDAS)", rx, gridHeaderY, 13, ChalkWhite, shadow: false);
        int gridY = gridHeaderY + 20;
        int gridH = contentY + contentH - gridY;
        int gGap = 8;
        int tileW = (rightW - gGap * 3) / 4;
        int tileH = Math.Clamp((gridH - gGap * 2) / 3, 66, 84);

        for (int idx = 0; idx < StageCampaignCatalog.Stages.Count; idx++)
        {
            var sDef = StageCampaignCatalog.Stages[idx];
            int col = idx % 4;
            int row = idx / 4;
            int tx = rx + col * (tileW + gGap);
            int ty = gridY + row * (tileH + gGap);
            var tRect = new Rectangle(tx, ty, tileW, tileH);

            bool isSelected = st.SelectedStageNumber == sDef.Number;
            bool isCleared = st.ClearedStages.Contains(sDef.Number);
            bool hovered = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), tRect);

            Color bg = isSelected
                ? new Color(36, 40, 52, 248)
                : (sDef.IsBossStage
                    ? new Color(34, 14, 16, 232)
                    : (isCleared ? new Color(14, 28, 22, 232) : new Color(14, 17, 24, 232)));
            Color border = isSelected
                ? AccentGold
                : (hovered ? SteelBright : (sDef.IsBossStage ? AccentRed : (isCleared ? AccentGreen : PanelBorder)));

            Raylib.DrawRectangleRec(tRect, bg);
            Raylib.DrawRectangleLinesEx(tRect, isSelected ? 2.0f : 1.0f, border);
            if (isSelected)
                Raylib.DrawRectangle(tx, ty, tileW, 3, sDef.IsBossStage ? AccentRed : AccentGold);

            UiText.DrawTitle($"FASE {sDef.Number:00}", tx + 8, ty + 8, 13, isSelected ? AccentGold : ChalkWhite, shadow: false);

            if (isCleared)
            {
                Raylib.DrawRectangle(tx + tileW - 28, ty + 7, 22, 14, new Color(20, 74, 42, 240));
                Raylib.DrawRectangleLines(tx + tileW - 28, ty + 7, 22, 14, AccentGreen);
                UiText.Draw("OK", tx + tileW - 24, ty + 9, 9, AccentGreen);
            }
            else if (sDef.IsBossStage)
            {
                Raylib.DrawRectangle(tx + tileW - 38, ty + 7, 32, 14, new Color(96, 18, 14, 240));
                Raylib.DrawRectangleLines(tx + tileW - 38, ty + 7, 32, 14, AccentRed);
                UiText.Draw("BOSS", tx + tileW - 35, ty + 9, 9, AccentGold);
            }

            string shortMap = sDef.PreferredMapId switch
            {
                "rooftops" => "ROOFTOPS",
                "storage" => "STORAGE",
                "policestation" => "PRECINCT",
                "hazardous" => _content.Maps.ContainsKey("hazardous") ? "HAZARDOUS" : "HAZARDOUS*",
                _ => sDef.PreferredMapId.ToUpperInvariant()
            };
            UiText.Draw(shortMap, tx + 8, ty + 27, 10, MutedSteel);

            // Color-coded mini dots for each enemy bot difficulty in this stage!
            int dotX = tx + 8;
            int dotY = ty + tileH - 18;
            for (int e = 0; e < sDef.EnemyDifficulties.Length; e++)
            {
                Color dc = GetBotDifficultyColor(sDef.EnemyDifficulties[e]);
                Raylib.DrawRectangle(dotX, dotY, 10, 10, dc);
                Raylib.DrawRectangleLines(dotX, dotY, 10, 10, new Color(5, 6, 9, 200));
                dotX += 13;
            }
            string cntLbl = sDef.EnemyDifficulties.Length == 1 ? "1 BOT" : $"{sDef.EnemyDifficulties.Length} BOTS";
            int clw = UiText.Measure(cntLbl, 10);
            UiText.Draw(cntLbl, tx + tileW - clw - 7, dotY - 1, 10, ChalkWhite);

            if (hovered && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                PlayClick();
                st.SelectedStageNumber = sDef.Number;
            }
        }
    }

    private string GetHumanControlHint(int slotIndex, bool classicFlashControls, InputManager? inputMgr)
    {
        if (slotIndex == 0)
        {
            if (inputMgr != null)
            {
                string ml = InputManager.FormatKeyboardKey(inputMgr.P1.Melee);
                string fr = InputManager.FormatKeyboardKey(inputMgr.P1.Fire);
                string mv = inputMgr.P1.Left == KeyboardKey.Left ? "Setas" : $"{InputManager.FormatKeyboardKey(inputMgr.P1.Left)}/{InputManager.FormatKeyboardKey(inputMgr.P1.Right)}";
                return $"{mv} + {ml}/{fr}";
            }
            return classicFlashControls ? "Setas + N/M" : "WASD + F/G";
        }
        if (slotIndex == 1)
        {
            if (inputMgr != null && !inputMgr.SharePad0WithP1 && inputMgr.ConnectedGamepads.Count > 0)
                return "Tecl. / Pad #1";
            if (inputMgr != null)
            {
                string ml = InputManager.FormatKeyboardKey(inputMgr.P2.Melee);
                string fr = InputManager.FormatKeyboardKey(inputMgr.P2.Fire);
                string mv = inputMgr.P2.Left == KeyboardKey.Left ? "Setas" : $"{InputManager.FormatKeyboardKey(inputMgr.P2.Left)}/{InputManager.FormatKeyboardKey(inputMgr.P2.Right)}";
                return $"{mv} + {ml}/{fr}";
            }
            return classicFlashControls ? "WASD + 1/2" : "Setas + Num";
        }
        int padIdx = inputMgr?.GetAssignedGamepadIndex(slotIndex) ?? slotIndex;
        return $"Gamepad #{padIdx + 1}";
    }

    private bool ActivateNextBotSlot(MenuState st)
    {
        for (int i = st.LocalHumanCount; i < 8; i++)
        {
            if (st.LocalSlots[i].IsActive) continue;
            st.LocalSlots[i].IsActive = true;
            st.LocalSlots[i].IsBot = true;
            st.LocalSlots[i].Difficulty = st.BotDifficulty;
            if (st.LocalSlots[i].CharacterIndex <= 0)
                st.LocalSlots[i].CharacterIndex = PickUnusedCharacter(st, i);
            TriggerPortraitPose(i);
            return true;
        }
        return false;
    }

    private void ClearExtraBotSlots(MenuState st)
    {
        for (int i = st.LocalHumanCount; i < 8; i++)
            st.LocalSlots[i].IsActive = false;
        st.SyncLocalSlotsWithHumanCount();
    }

    private void Apply2v2Preset(MenuState st)
    {
        for (int i = 0; i < 4; i++)
        {
            st.LocalSlots[i].IsActive = true;
            if (i >= st.LocalHumanCount)
            {
                st.LocalSlots[i].IsBot = true;
                st.LocalSlots[i].Difficulty = st.BotDifficulty;
                if (st.LocalSlots[i].CharacterIndex <= 0)
                    st.LocalSlots[i].CharacterIndex = PickUnusedCharacter(st, i);
            }
            st.LocalSlots[i].Team = i < 2 ? 1 : 2;
        }
        for (int i = 4; i < 8; i++)
            st.LocalSlots[i].IsActive = false;
    }

    private void DrawSurvivalOrganizer(
        MenuState st,
        SaveGameData? saveGame,
        int px,
        int contentY,
        int pw,
        int contentH,
        int pad,
        Func<string, Texture2D?>? getMapPreview)
    {
        int colGap = 16;
        int leftW = (pw - pad * 2 - colGap) / 2;
        int rightW = pw - pad * 2 - colGap - leftW;
        int lx = px + pad;
        int rx = lx + leftW + colGap;
        int humanCount = Math.Clamp(st.LocalHumanCount, 1, 2);

        // Left: 1P Solo / 2P Co-op fighter selection cards
        Raylib.DrawRectangle(lx, contentY, leftW, contentH, new Color(13, 16, 23, 240));
        Raylib.DrawRectangleLines(lx, contentY, leftW, contentH, PanelBorder);
        Raylib.DrawRectangle(lx, contentY, leftW, 3, AccentCyan);

        int y = contentY + 12;
        UiText.DrawTitle("ESQUADRÃO SURVIVAL (TIME 1)", lx + 14, y, 14, AccentCyan, shadow: false);
        y += 28;

        for (int i = 0; i < humanCount; i++)
        {
            var slot = st.LocalSlots[i];
            int cardH = 112;
            int cy = y + i * (cardH + 12);
            Raylib.DrawRectangle(lx + 14, cy, leftW - 28, cardH, new Color(18, 22, 30, 240));
            Raylib.DrawRectangleLines(lx + 14, cy, leftW - 28, cardH, i == 0 ? AccentGold : AccentCyan);

            string pname = i == 0 ? $"PLAYER 1 — {st.PlayerName}" : "PLAYER 2 — CO-OP LOCAL";
            UiText.Draw(pname, lx + 26, cy + 10, 13, i == 0 ? AccentGold : AccentCyan);
            UiText.Draw($"LUTADOR: {GetCharName(slot.CharacterIndex)}", lx + 26, cy + 36, 14, ChalkWhite);

            if (DrawButton(new Rectangle(lx + 26, cy + 68, 96, 30), "< ANTERIOR", fontSize: 11))
            {
                PlayClick();
                slot.CharacterIndex = CycleCharacterWithRandom(slot.CharacterIndex, -1);
                st.SyncLegacyPlayerChars();
            }
            if (DrawButton(new Rectangle(lx + 130, cy + 68, 96, 30), "PRÓXIMO >", fontSize: 11))
            {
                PlayClick();
                slot.CharacterIndex = CycleCharacterWithRandom(slot.CharacterIndex, 1);
                st.SyncLegacyPlayerChars();
            }
            if (DrawButton(new Rectangle(lx + 234, cy + 68, 108, 30), "? ALEATÓRIO", fontSize: 11))
            {
                PlayClick();
                slot.CharacterIndex = 0;
                st.SyncLegacyPlayerChars();
            }
        }

        // Rules summary at bottom of left panel
        int rulesY = contentY + contentH - 74;
        Raylib.DrawLine(lx + 14, rulesY - 8, lx + leftW - 14, rulesY - 8, new Color(64, 72, 86, 160));
        UiText.Draw("• Ondas infinitas (2 bots a cada 20s) escalando 30+ kits oficiais!", lx + 14, rulesY, 11, MutedSteel);
        UiText.Draw("• Alçapões com botões [Melee], portais laterais e armas no centro.", lx + 14, rulesY + 18, 11, MutedSteel);
        UiText.Draw("• Medalhas: Bronze (Onda 4)  •  Prata (Onda 6)  •  Ouro (Onda 8).", lx + 14, rulesY + 36, 11, AccentGold);

        // Right: Survival01 arena preview + Personal Best card
        Raylib.DrawRectangle(rx, contentY, rightW, contentH, new Color(13, 16, 23, 240));
        Raylib.DrawRectangleLines(rx, contentY, rightW, contentH, PanelBorder);
        Raylib.DrawRectangle(rx, contentY, rightW, 3, AccentGold);

        int ry = contentY + 12;
        UiText.DrawTitle("ARENA: SURVIVAL 01", rx + 14, ry, 14, AccentGold, shadow: false);
        ry += 26;

        int prevW = rightW - 28;
        int prevH = Math.Min(195, contentH - 180);
        var prevRect = new Rectangle(rx + 14, ry, prevW, prevH);
        Raylib.DrawRectangleRec(prevRect, new Color(8, 10, 14, 255));
        var tex = getMapPreview?.Invoke("survival01");
        if (tex.HasValue)
        {
            var t = tex.Value;
            float scale = MathF.Min(prevRect.Width / t.Width, prevRect.Height / t.Height);
            float dw = t.Width * scale;
            float dh = t.Height * scale;
            Raylib.DrawTexturePro(t, new Rectangle(0, 0, t.Width, t.Height),
                new Rectangle(prevRect.X + (prevRect.Width - dw) * 0.5f, prevRect.Y + (prevRect.Height - dh) * 0.5f, dw, dh),
                System.Numerics.Vector2.Zero, 0f, Color.White);
        }
        Raylib.DrawRectangleLinesEx(prevRect, 1.5f, PanelBorder);
        ry += prevH + 14;

        var rec = saveGame != null ? (humanCount >= 2 ? saveGame.BestSurvivalCoop : saveGame.BestSurvivalSolo) : null;
        string pbTitle = humanCount >= 2 ? "SEU RECORDE (2P CO-OP)" : "SEU RECORDE (1P SOLO)";
        UiText.DrawTitle(pbTitle, rx + 14, ry, 13, AccentCyan, shadow: false);
        ry += 24;
        if (rec != null && rec.BestScore > 0)
        {
            UiText.Draw($"PONTUAÇÃO: {rec.BestScore:N0} PTS   •   ONDA {rec.BestWave:00}", rx + 14, ry, 13, AccentGold);
            UiText.Draw($"TEMPO: {rec.BestTimeFormatted}   •   ABATES: {rec.BestKills}", rx + 14, ry + 22, 12, ChalkWhite);
        }
        else
        {
            UiText.Draw("Nenhum recorde registrado ainda — sobreviva o máximo possível!", rx + 14, ry, 12, MutedSteel);
        }
    }

    private int PickUnusedCharacter(MenuState st, int skipIndex)
    {
        int[] roster = _content.GetSortedCharacterIds();
        if (roster.Length == 0) return 1;
        var used = new HashSet<int>();
        for (int i = 0; i < 8; i++)
        {
            if (i != skipIndex && st.LocalSlots[i].IsActive && st.LocalSlots[i].CharacterIndex > 0)
                used.Add(st.LocalSlots[i].CharacterIndex);
        }
        foreach (int id in roster)
        {
            if (!used.Contains(id)) return id;
        }
        return roster[skipIndex % roster.Length];
    }

    private static string BuildTeamBreakdownLine(int[] teamCounts, int total)
    {
        if (total < 2)
            return "Adicione pelo menos 2 lutadores para iniciar!";
        var parts = new List<string>();
        if (teamCounts[0] > 0) parts.Add($"Solo ({teamCounts[0]})");
        for (int t = 1; t <= 4; t++)
        {
            if (teamCounts[t] > 0) parts.Add($"Time {t} ({teamCounts[t]})");
        }
        return parts.Count == 1 && teamCounts[0] == total
            ? "Todos contra Todos (FFA)"
            : string.Join("  vs  ", parts);
    }
}
