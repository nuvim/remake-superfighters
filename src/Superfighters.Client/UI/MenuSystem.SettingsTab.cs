using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

public sealed partial class MenuSystem
{
    private static readonly (string Key, string Label)[] KeyboardRemapRows =
    {
        ("Left", "Mover Esquerda"),
        ("Right", "Mover Direita"),
        ("Up", "Cima / Mira / Escada"),
        ("Down", "Baixo / Mira / Descer"),
        ("Jump", "Pular / Walljump"),
        ("Kneel", "Agachar / Rolar / Merg."),
        ("Sprint", "Correr (Sprint)"),
        ("Melee", "Melee / Chute / Defletir"),
        ("Fire", "Mirar / Atirar"),
        ("Throw", "Granada / Molotov"),
        ("Pickup", "Pegar / Trocar Arma"),
        ("Drop", "Largar Arma"),
        ("Powerup", "Powerup / Slowmo")
    };

    private static readonly (int W, int H, string Label)[] ResolutionPresets =
    {
        (960, 540, "960×540"),
        (1280, 720, "1280×720"),
        (1600, 900, "1600×900"),
        (1920, 1080, "1920×1080")
    };

    private static readonly (int Fps, string Label)[] FpsPresets =
    {
        (60, "60"),
        (120, "120"),
        (144, "144"),
        (0, "LIVRE")
    };

    private void DrawGeneralSettingsTab(
        MenuState st,
        int px,
        int py,
        int pw,
        int ph,
        ControlPreset activePreset,
        Action<ControlPreset> onSelectPreset,
        JumpKickMode jumpKickMode,
        Action<JumpKickMode> onSelectJumpKickMode,
        float masterVolume,
        bool muted,
        Action<float, bool>? onChangeAudio,
        InputManager? inputMgr,
        bool enableMenuDemo,
        Action<bool>? onToggleMenuDemo,
        Action<bool, int, int, int>? onApplyVideo,
        Action? onResetAllSettings)
    {
        int bodyY = py + 56;
        int pad = 18;
        int gap = 14;
        int colW = (pw - pad * 2 - gap) / 2;
        int cardH = Math.Clamp(ph - 224, 290, 344);
        int lx = px + pad;
        int rx = lx + colW + gap;

        // =====================================================================
        //  LEFT CARD: VIDEO & PERFORMANCE
        // =====================================================================
        Raylib.DrawRectangle(lx, bodyY, colW, cardH, new Color(13, 16, 23, 240));
        Raylib.DrawRectangleLines(lx, bodyY, colW, cardH, PanelBorder);
        Raylib.DrawRectangle(lx, bodyY, colW, 3, AccentCyan);

        int y = bodyY + 12;
        int ix = lx + 14;
        int iw = colW - 28;
        UiText.DrawTitle("VÍDEO & DESEMPENHO", ix, y, 14, AccentCyan, shadow: false);
        y += 26;

        bool isFs = inputMgr?.Fullscreen ?? false;
        int curW = inputMgr?.WindowWidth ?? 1280;
        int curH = inputMgr?.WindowHeight ?? 720;
        int curFps = inputMgr?.TargetFps ?? 60;
        bool showFps = inputMgr?.ShowFpsCounter ?? false;
        bool shakeOn = inputMgr?.EnableScreenShake ?? true;

        // 1. Display Mode (Windowed / Borderless Fullscreen)
        UiText.Draw("Modo de Tela (F11):", ix, y + 6, 13, ChalkWhite);
        int mBtnW = 112;
        int mRight = ix + iw;
        if (DrawButton(new Rectangle(mRight - mBtnW * 2 - 6, y, mBtnW, 27), "JANELA", primary: !isFs, fontSize: 11))
        {
            if (isFs)
            {
                PlayClick();
                onApplyVideo?.Invoke(false, curW, curH, curFps);
            }
        }
        if (DrawButton(new Rectangle(mRight - mBtnW, y, mBtnW, 27), "TELA CHEIA", primary: isFs, fontSize: 11))
        {
            if (!isFs)
            {
                PlayClick();
                onApplyVideo?.Invoke(true, curW, curH, curFps);
            }
        }
        y += 38;

        // 2. Window Resolution presets
        UiText.Draw(isFs ? "Resolução (modo janela):" : "Resolução da Janela:", ix, y, 12, MutedSteel);
        y += 18;
        int rGap = 6;
        int rBtnW = (iw - rGap * 3) / 4;
        for (int i = 0; i < ResolutionPresets.Length; i++)
        {
            var res = ResolutionPresets[i];
            bool sel = !isFs && curW == res.W && curH == res.H;
            if (DrawButton(new Rectangle(ix + i * (rBtnW + rGap), y, rBtnW, 27), res.Label, primary: sel, fontSize: 11))
            {
                PlayClick();
                onApplyVideo?.Invoke(false, res.W, res.H, curFps);
            }
        }
        y += 38;

        // 3. Target FPS Cap
        UiText.Draw("Limite de FPS:", ix, y + 5, 13, ChalkWhite);
        int fBtnW = 54;
        int fStart = mRight - (fBtnW * 4 + 18);
        for (int i = 0; i < FpsPresets.Length; i++)
        {
            var fp = FpsPresets[i];
            bool sel = curFps == fp.Fps;
            if (DrawButton(new Rectangle(fStart + i * (fBtnW + 6), y, fBtnW, 27), fp.Label, primary: sel, fontSize: 11))
            {
                PlayClick();
                onApplyVideo?.Invoke(isFs, curW, curH, fp.Fps);
            }
        }
        y += 38;

        // 4. FPS Counter in Corner
        UiText.Draw("Mostrar FPS no canto:", ix, y + 5, 13, ChalkWhite);
        if (DrawButton(new Rectangle(mRight - 134, y, 134, 27), showFps ? "FPS: VISÍVEL" : "FPS: OCULTO", primary: showFps, fontSize: 11))
        {
            PlayClick();
            inputMgr?.SetShowFpsCounter(!showFps, save: true);
        }
        y += 36;

        // 5. Screen Shake Toggle
        UiText.Draw("Tremor de Câmera (Shake):", ix, y + 5, 13, ChalkWhite);
        if (DrawButton(new Rectangle(mRight - 134, y, 134, 27), shakeOn ? "SHAKE: ATIVO" : "SHAKE: OFF", primary: shakeOn, fontSize: 11))
        {
            PlayClick();
            inputMgr?.SetEnableScreenShake(!shakeOn, save: true);
        }
        y += 36;

        // 6. Live Menu Demo Backdrop
        UiText.Draw("Demo de Bots no Menu:", ix, y + 5, 13, ChalkWhite);
        if (DrawButton(new Rectangle(mRight - 134, y, 134, 27), enableMenuDemo ? "DEMO: AO VIVO" : "DEMO: OFF", primary: enableMenuDemo, fontSize: 11))
        {
            PlayClick();
            onToggleMenuDemo?.Invoke(!enableMenuDemo);
        }

        // =====================================================================
        //  RIGHT CARD: AUDIO, GAMEPLAY & QUICK CONTROLS
        // =====================================================================
        Raylib.DrawRectangle(rx, bodyY, colW, cardH, new Color(13, 16, 23, 240));
        Raylib.DrawRectangleLines(rx, bodyY, colW, cardH, PanelBorder);
        Raylib.DrawRectangle(rx, bodyY, colW, 3, AccentGold);

        int ry = bodyY + 12;
        int rix = rx + 14;
        int riw = colW - 28;
        int rRight = rix + riw;
        UiText.DrawTitle("ÁUDIO & JOGABILIDADE", rix, ry, 14, AccentGold, shadow: false);
        ry += 26;

        // 1. Audio Volume + visual meter
        int volPct = (int)Math.Round(masterVolume * 100f);
        UiText.Draw($"Volume Geral:  {(muted ? "MUDO" : $"{volPct}%")}", rix, ry + 5, 13, ChalkWhite);
        if (onChangeAudio != null)
        {
            if (DrawButton(new Rectangle(rRight - 188, ry, 42, 27), "-10", fontSize: 12))
            {
                PlayClick();
                onChangeAudio(Math.Clamp(masterVolume - 0.1f, 0f, 1f), false);
            }
            if (DrawButton(new Rectangle(rRight - 140, ry, 42, 27), "+10", fontSize: 12))
            {
                PlayClick();
                onChangeAudio(Math.Clamp(masterVolume + 0.1f, 0f, 1f), false);
            }
            if (DrawButton(new Rectangle(rRight - 92, ry, 92, 27), muted ? "ATIVAR" : "MUTAR", danger: muted, fontSize: 11))
            {
                PlayClick();
                onChangeAudio(masterVolume, !muted);
            }
        }
        ry += 32;
        // Volume progress bar
        Raylib.DrawRectangle(rix, ry, riw, 8, new Color(24, 30, 42, 255));
        int vFill = muted ? 0 : (int)MathF.Round(riw * Math.Clamp(masterVolume, 0f, 1f));
        if (vFill > 0) Raylib.DrawRectangle(rix, ry, vFill, 8, AccentGreen);
        Raylib.DrawRectangleLines(rix, ry, riw, 8, PanelBorder);
        ry += 20;

        // 2. Keyboard Preset Quick Switch + jump to Remap tab
        bool isClassic = activePreset == ControlPreset.ClassicFlash;
        bool isCustomKb = inputMgr?.CustomKeyboardBindings == true;
        UiText.Draw(isCustomKb ? "Teclado (PERSONALIZADO):" : "Preset de Teclado:", rix, ry, 12, isCustomKb ? AccentGold : MutedSteel);
        ry += 18;
        int kbHalf = (riw - 8) / 2;
        if (DrawButton(new Rectangle(rix, ry, kbHalf, 28), isClassic && !isCustomKb ? "[ATIVO] CLÁSSICO" : "CLÁSSICO FLASH", primary: isClassic && !isCustomKb, fontSize: 11))
        {
            PlayClick();
            onSelectPreset(ControlPreset.ClassicFlash);
        }
        if (DrawButton(new Rectangle(rix + kbHalf + 8, ry, kbHalf, 28), !isClassic && !isCustomKb ? "[ATIVO] MODERNO" : "MODERNO WASD", primary: !isClassic && !isCustomKb, fontSize: 11))
        {
            PlayClick();
            onSelectPreset(ControlPreset.ModernWasd);
        }
        ry += 34;
        if (DrawButton(new Rectangle(rix, ry, riw, 27), "PERSONALIZAR TECLAS (P1 & P2)  →", primary: false, fontSize: 11))
        {
            PlayClick();
            st.ControlsTab = 1;
        }
        ry += 38;

        // 3. Jump-Kick Mode
        bool isRemakeKick = jumpKickMode == JumpKickMode.RemakeEnhanced;
        UiText.Draw("Mecânica da Voadora (Jump-Kick):", rix, ry, 12, MutedSteel);
        ry += 18;
        if (DrawButton(new Rectangle(rix, ry, kbHalf, 27), isRemakeKick ? "[ON] REMAKE" : "REMAKE (Recuo)", primary: isRemakeKick, fontSize: 11))
        {
            PlayClick();
            onSelectJumpKickMode(JumpKickMode.RemakeEnhanced);
        }
        if (DrawButton(new Rectangle(rix + kbHalf + 8, ry, kbHalf, 27), !isRemakeKick ? "[ON] FLASH" : "FLASH CLÁSSICO", primary: !isRemakeKick, fontSize: 11))
        {
            PlayClick();
            onSelectJumpKickMode(JumpKickMode.ClassicFlash);
        }
        ry += 38;

        // 4. Restore All Defaults button
        if (DrawButton(new Rectangle(rix, bodyY + cardH - 38, riw, 28), "RESTAURAR CONFIGURAÇÕES PADRÃO", danger: true, fontSize: 11))
        {
            PlayClick(true);
            onResetAllSettings?.Invoke();
        }

        // =====================================================================
        //  BOTTOM FULL-WIDTH CARD: DEBUG HOTKEYS & LOADED MODS / CONTENT
        // =====================================================================
        int botY = bodyY + cardH + 12;
        int botH = (py + ph - 58) - botY;
        if (botH >= 64)
        {
            Raylib.DrawRectangle(lx, botY, pw - pad * 2, botH, new Color(11, 14, 20, 236));
            Raylib.DrawRectangleLines(lx, botY, pw - pad * 2, botH, PanelBorder);
            Raylib.DrawRectangle(lx, botY, 3, botH, AccentGreen);

            int ty = botY + 10;
            UiText.Draw("ATALHOS GLOBAIS:  F1 Hitboxes  •  F2 Câmera Mapa  •  F3 Grafo IA (PathGrid)  •  F8 Gravação  •  F9 Bug Marker  •  F11 Tela Cheia",
                lx + 14, ty, 11, ChalkWhite);
            ty += 20;

            string mapList = string.Join(", ", _content.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
            UiText.Draw($"Conteúdo ({_content.LoadedMods.Count} mods):  {_content.Weapons.Count} armas  •  {_content.Characters.Count} lutadores  •  {_content.Maps.Count} mapas ({mapList})",
                lx + 14, ty, 11, AccentCyan);
            if (botH >= 74)
            {
                ty += 20;
                UiText.Draw("Todas as configurações, teclas P1/P2 e botões de gamepad são salvos automaticamente em keybindings.json.",
                    lx + 14, ty, 11, MutedSteel);
            }
        }
    }

    private void DrawKeyboardRemapTab(
        MenuState st,
        int px,
        int py,
        int pw,
        int ph,
        ControlPreset activePreset,
        Action<ControlPreset> onSelectPreset,
        InputManager inputMgr)
    {
        // Process live keyboard capture when waiting for a new key
        if (!string.IsNullOrEmpty(st.RemappingKeyboardAction) && st.RemappingKeyboardSlot is 0 or 1)
        {
            if (inputMgr.TryCaptureRemapKey(out var captured, out bool clearReq, out bool cancelled))
            {
                if (!cancelled)
                {
                    var keyToAssign = clearReq ? KeyboardKey.Null : captured;
                    inputMgr.SetKeyBinding(st.RemappingKeyboardSlot, st.RemappingKeyboardAction, keyToAssign, save: true);
                    PlayClick();
                }
                else
                {
                    PlayClick(true);
                }
                st.RemappingKeyboardAction = null;
                st.RemappingKeyboardSlot = -1;
            }
        }

        int pad = 18;
        int y = py + 54;
        int innerW = pw - pad * 2;
        int lx = px + pad;

        // Top preset + per-player reset bar
        bool isClassic = activePreset == ControlPreset.ClassicFlash && !inputMgr.CustomKeyboardBindings;
        bool isModern = activePreset == ControlPreset.ModernWasd && !inputMgr.CustomKeyboardBindings;
        UiText.Draw("Preset Rápido:", lx, y + 6, 12, AccentCyan);
        if (DrawButton(new Rectangle(lx + 104, y, 146, 26), isClassic ? "[ON] CLÁSSICO FLASH" : "CLÁSSICO FLASH", primary: isClassic, fontSize: 11))
        {
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
            PlayClick();
            onSelectPreset(ControlPreset.ClassicFlash);
        }
        if (DrawButton(new Rectangle(lx + 256, y, 146, 26), isModern ? "[ON] MODERNO WASD" : "MODERNO WASD", primary: isModern, fontSize: 11))
        {
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
            PlayClick();
            onSelectPreset(ControlPreset.ModernWasd);
        }

        int rResetX = lx + innerW - 228;
        if (DrawButton(new Rectangle(rResetX, y, 110, 26), "RESETAR P1", fontSize: 11))
        {
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
            PlayClick();
            inputMgr.ResetPlayerKeys(0, save: true);
        }
        if (DrawButton(new Rectangle(rResetX + 118, y, 110, 26), "RESETAR P2", fontSize: 11))
        {
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
            PlayClick();
            inputMgr.ResetPlayerKeys(1, save: true);
        }
        y += 32;

        // Instruction banner (highlights actively when waiting for a key press!)
        bool capturing = !string.IsNullOrEmpty(st.RemappingKeyboardAction);
        string tip = capturing
            ? $"AGUARDANDO TECLA PARA PLAYER {st.RemappingKeyboardSlot + 1} — Pressione qualquer tecla (DEL limpa • ESC cancela)!"
            : "Clique em qualquer tecla abaixo para mudar (DEL limpa tecla opcional • ESC cancela • Salvo automático em keybindings.json)";
        UiText.Draw(tip, lx, y, 11, capturing ? AccentGold : MutedSteel);
        y += 18;

        // Two balanced columns: Player 1 (Left) and Player 2 (Right)
        int colGap = 14;
        int colW = (innerW - colGap) / 2;
        int colH = (py + ph - 58) - y;
        int rowPitch = Math.Clamp((colH - 30) / KeyboardRemapRows.Length, 24, 29);
        int rowH = rowPitch - 3;

        for (int slot = 0; slot < 2; slot++)
        {
            int cx = lx + slot * (colW + colGap);
            Color accent = slot == 0 ? AccentGold : AccentCyan;

            Raylib.DrawRectangle(cx, y, colW, colH, new Color(13, 16, 23, 242));
            Raylib.DrawRectangleLines(cx, y, colW, colH, PanelBorder);
            Raylib.DrawRectangle(cx, y, colW, 3, accent);

            string hdr = slot == 0 ? "PLAYER 1 — PRINCIPAL / ONLINE" : "PLAYER 2 — LOCAL (MESMO PC)";
            UiText.DrawTitle(hdr, cx + 12, y + 8, 12, accent, shadow: false);

            int ry0 = y + 28;
            for (int r = 0; r < KeyboardRemapRows.Length; r++)
            {
                var (actionKey, label) = KeyboardRemapRows[r];
                int ry = ry0 + r * rowPitch;
                bool waiting = capturing && st.RemappingKeyboardSlot == slot &&
                               string.Equals(st.RemappingKeyboardAction, actionKey, StringComparison.Ordinal);
                var boundKey = inputMgr.GetKeyBinding(slot, actionKey);
                string keyText = waiting ? "APERTE..." : InputManager.FormatKeyboardKey(boundKey);

                Color rowBg = waiting ? new Color(46, 38, 18, 245) : (r % 2 == 0 ? new Color(18, 22, 31, 210) : new Color(14, 18, 26, 175));
                Raylib.DrawRectangle(cx + 8, ry, colW - 16, rowH, rowBg);
                if (waiting)
                    Raylib.DrawRectangleLines(cx + 8, ry, colW - 16, rowH, AccentGold);

                UiText.Draw(label, cx + 16, ry + Math.Max(3, (rowH - 12) / 2), 12, waiting ? AccentGold : ChalkWhite);

                int btnW = 108;
                var btnRect = new Rectangle(cx + colW - btnW - 12, ry + 2, btnW, Math.Max(18, rowH - 4));
                if (DrawButton(btnRect, keyText, primary: waiting, fontSize: 11))
                {
                    PlayClick();
                    if (waiting)
                    {
                        st.RemappingKeyboardAction = null;
                        st.RemappingKeyboardSlot = -1;
                    }
                    else
                    {
                        st.RemappingKeyboardSlot = slot;
                        st.RemappingKeyboardAction = actionKey;
                    }
                }
            }
        }
    }
}
