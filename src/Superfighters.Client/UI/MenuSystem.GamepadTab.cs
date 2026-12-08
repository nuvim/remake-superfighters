using System.Numerics;
using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

public sealed partial class MenuSystem
{
    private static readonly (string Key, string Label)[] RemapRows =
    {
        ("Jump", "Pular"),
        ("Melee", "Melee / Chute"),
        ("Fire", "Mirar / Atirar"),
        ("Throw", "Granada / Molotov"),
        ("Pickup", "Pegar / Trocar"),
        ("Sprint", "Correr (Sprint)"),
        ("Powerup", "Usar Powerup"),
        ("Drop", "Largar Arma")
    };

    private void DrawGamepadTab(
        MenuState st,
        int px,
        int py,
        int pw,
        int ph,
        InputManager inputMgr,
        Action? onTestRumble)
    {
        int y = py + 54;
        var pads = inputMgr.ConnectedGamepads;
        var padCfg = inputMgr.Pad;
        var brand = pads.Count > 0 ? pads[0].Brand : inputMgr.LastActiveBrand;

        // Live button remap capture
        if (!string.IsNullOrEmpty(st.RemappingGamepadAction))
        {
            if (Raylib.IsKeyPressed(KeyboardKey.Escape))
            {
                st.RemappingGamepadAction = null;
            }
            else if (inputMgr.TryCaptureRemapButton(out var captured))
            {
                AssignRemap(padCfg, st.RemappingGamepadAction, captured);
                inputMgr.SaveCurrent();
                PlayClick();
                st.RemappingGamepadAction = null;
            }
        }

        // Connected controllers banner
        Raylib.DrawRectangle(px + 20, y, pw - 40, 42, new Color(12, 15, 21, 242));
        Raylib.DrawRectangleLines(px + 20, y, pw - 40, 42, pads.Count > 0 ? AccentGreen : PanelBorder);
        if (pads.Count == 0)
        {
            UiText.Draw("Nenhum controle detectado — conecte um controle Xbox, PlayStation, Switch ou USB (Hot-Plug ativo!)",
                px + 32, y + 12, 14, Color.LightGray);
        }
        else
        {
            string list = string.Join("  |  ", pads.Take(4).Select(p =>
                $"#{p.Index + 1} [{GamepadMath.GetBrandTag(p.Brand)}] {(p.Name.Length > 18 ? p.Name[..18] : p.Name)}"));
            UiText.Draw($"Conectados ({pads.Count}):  {list}", px + 32, y + 12, 13, AccentGreen);
        }
        y += 52;

        // Left column: settings & remapping
        int leftW = 490;
        int lx = px + 22;

        // Preset toggle
        UiText.Draw("Preset Gamepad:", lx, y + 6, 14, AccentCyan);
        bool isModernPad = padCfg.Preset == GamepadPreset.ModernAction;
        if (DrawButton(new Rectangle(lx + 150, y, 160, 28), isModernPad ? "[ON] AÇÃO MODERNO" : "AÇÃO MODERNO", primary: isModernPad, fontSize: 12))
        {
            PlayClick();
            inputMgr.ApplyGamepadPreset(GamepadPreset.ModernAction, save: true);
        }
        if (DrawButton(new Rectangle(lx + 318, y, 160, 28), !isModernPad ? "[ON] ARCADE" : "CLÁSSICO ARCADE", primary: !isModernPad, fontSize: 12))
        {
            PlayClick();
            inputMgr.ApplyGamepadPreset(GamepadPreset.ClassicArcade, save: true);
        }
        y += 36;

        // Deadzone slider buttons
        UiText.Draw($"Zona Morta Radial:  {(int)MathF.Round(padCfg.Deadzone * 100f)}%", lx, y + 5, 14, Color.White);
        if (DrawButton(new Rectangle(lx + 220, y, 42, 26), "-", fontSize: 15))
        {
            padCfg.Deadzone = Math.Clamp(MathF.Round((padCfg.Deadzone - 0.04f) * 100f) / 100f, 0.12f, 0.52f);
            inputMgr.SaveCurrent();
        }
        if (DrawButton(new Rectangle(lx + 268, y, 42, 26), "+", fontSize: 15))
        {
            padCfg.Deadzone = Math.Clamp(MathF.Round((padCfg.Deadzone + 0.04f) * 100f) / 100f, 0.12f, 0.52f);
            inputMgr.SaveCurrent();
        }
        if (DrawButton(new Rectangle(lx + 322, y, 156, 26),
            padCfg.LeftStickUpToJump ? "Stick Cima Pula: SIM" : "Stick Cima Pula: NÃO",
            primary: padCfg.LeftStickUpToJump, fontSize: 11))
        {
            PlayClick();
            padCfg.LeftStickUpToJump = !padCfg.LeftStickUpToJump;
            inputMgr.SaveCurrent();
        }
        y += 34;

        // Right-stick aim + Rumble toggles
        if (DrawButton(new Rectangle(lx, y, 224, 28),
            padCfg.EnableRightStickAim ? "Mira Stick Direito: SIM" : "Mira Stick Direito: NÃO",
            primary: padCfg.EnableRightStickAim, fontSize: 12))
        {
            PlayClick();
            padCfg.EnableRightStickAim = !padCfg.EnableRightStickAim;
            inputMgr.SaveCurrent();
        }
        if (DrawButton(new Rectangle(lx + 232, y, 146, 28),
            padCfg.EnableRumble ? "Vibração: SIM" : "Vibração: NÃO",
            primary: padCfg.EnableRumble, fontSize: 12))
        {
            PlayClick();
            padCfg.EnableRumble = !padCfg.EnableRumble;
            inputMgr.SaveCurrent();
        }
        if (DrawButton(new Rectangle(lx + 386, y, 92, 28), "TESTAR", fontSize: 12))
        {
            PlayClick();
            onTestRumble?.Invoke();
        }
        y += 34;

        // Share Pad 1 toggle (great for 1 keyboard + 1 controller 2P local!)
        string shareLbl = inputMgr.SharePad0WithP1
            ? "Controle #1 no Local: P1 (Tecl.1 + Pad 1)"
            : "Controle #1 no Local: P2 (P1=Tecl. / P2=Pad 1)";
        if (DrawButton(new Rectangle(lx, y, leftW - 12, 26), shareLbl, primary: !inputMgr.SharePad0WithP1, fontSize: 12))
        {
            PlayClick();
            inputMgr.SharePad0WithP1 = !inputMgr.SharePad0WithP1;
        }
        y += 36;

        // Remappable actions grid (2 columns x 4 rows)
        UiText.Draw("REMAPEAR BOTÕES (clique e aperte o botão no controle; ESC cancela):", lx, y, 12, AccentGold);
        y += 18;
        int colW = 234;
        for (int i = 0; i < RemapRows.Length; i++)
        {
            int col = i % 2;
            int row = i / 2;
            int rx = lx + col * (colW + 10);
            int ry = y + row * 34;
            var (key, lbl) = RemapRows[i];
            bool waiting = string.Equals(st.RemappingGamepadAction, key, StringComparison.Ordinal);
            var curBtn = ReadRemap(padCfg, key);
            string glyph = waiting ? "APERTE..." : inputMgr.FormatGamepadButton(curBtn, brand);

            Raylib.DrawRectangle(rx, ry, colW, 28, new Color(20, 24, 34, 255));
            Raylib.DrawRectangleLines(rx, ry, colW, 28, waiting ? AccentGold : PanelBorder);
            UiText.Draw(lbl, rx + 8, ry + 7, 12, Color.White);
            if (DrawButton(new Rectangle(rx + colW - 84, ry + 2, 80, 24), glyph, primary: waiting, fontSize: 11))
            {
                st.RemappingGamepadAction = waiting ? null : key;
            }
        }

        // Note on analog triggers
        int noteY = y + 4 * 34 + 6;
        UiText.Draw($"Gatilhos analógicos: {GamepadMath.GetGlyph(brand, "RT")}={(padCfg.RightTriggerAxisFires ? "Atirar" : "Correr")}  |  {GamepadMath.GetGlyph(brand, "LT")}=Powerup  |  Menus: D-Pad/Stick + {GamepadMath.GetGlyph(brand, "South")}/{GamepadMath.GetGlyph(brand, "East")}",
            lx, noteY, 11, Color.LightGray);

        // Right column: LIVE VISUAL GAMEPAD TESTER
        int tx = px + leftW + 34;
        int tw = pw - leftW - 54;
        int ty = py + 106;
        int th = ph - 172;
        Raylib.DrawRectangle(tx, ty, tw, th, new Color(16, 20, 28, 255));
        Raylib.DrawRectangleLines(tx, ty, tw, th, PanelBorder);
        UiText.Draw("TESTADOR AO VIVO (Controle #1)", tx + 16, ty + 12, 14, AccentCyan);

        int previewPad = pads.Count > 0 ? pads[0].Index : 0;
        bool hasPad = pads.Count > 0;

        // Analog triggers bars
        float lt = hasPad ? inputMgr.GetNormalizedTrigger(previewPad, false) : 0f;
        float rt = hasPad ? inputMgr.GetNormalizedTrigger(previewPad, true) : 0f;
        DrawTriggerBar(tx + 24, ty + 46, 115, 16, GamepadMath.GetGlyph(brand, "LT"), lt);
        DrawTriggerBar(tx + tw - 139, ty + 46, 115, 16, GamepadMath.GetGlyph(brand, "RT"), rt);

        // Bumpers LB / RB
        DrawPadPill(tx + 24, ty + 70, 115, 22, GamepadMath.GetGlyph(brand, "LB"), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.LeftTrigger1));
        DrawPadPill(tx + tw - 139, ty + 70, 115, 22, GamepadMath.GetGlyph(brand, "RB"), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.RightTrigger1));

        // Left & Right Stick circles with deadzone ring + dot
        float rawLx = hasPad ? Raylib.GetGamepadAxisMovement(previewPad, GamepadAxis.LeftX) : 0f;
        float rawLy = hasPad ? Raylib.GetGamepadAxisMovement(previewPad, GamepadAxis.LeftY) : 0f;
        float rawRx = hasPad ? Raylib.GetGamepadAxisMovement(previewPad, GamepadAxis.RightX) : 0f;
        float rawRy = hasPad ? Raylib.GetGamepadAxisMovement(previewPad, GamepadAxis.RightY) : 0f;
        DrawStickTester(tx + 82, ty + 154, 42, "L-STICK", rawLx, rawLy, padCfg.Deadzone);
        DrawStickTester(tx + tw - 82, ty + 154, 42, "R-STICK (MIRA)", rawRx, rawRy, padCfg.Deadzone);

        // D-Pad cross (bottom-left)
        int dcx = tx + 82, dcy = ty + 266;
        DrawPadPill(dcx - 14, dcy - 34, 28, 22, "^", hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.LeftFaceUp));
        DrawPadPill(dcx - 14, dcy + 12, 28, 22, "v", hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.LeftFaceDown));
        DrawPadPill(dcx - 42, dcy - 11, 28, 22, "<", hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.LeftFaceLeft));
        DrawPadPill(dcx + 14, dcy - 11, 28, 22, ">", hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.LeftFaceRight));

        // Face buttons diamond (bottom-right)
        int fcx = tx + tw - 82, fcy = ty + 266;
        DrawPadPill(fcx - 18, fcy - 34, 36, 22, GamepadMath.GetGlyph(brand, "North").Trim('[', ']'), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.RightFaceUp));
        DrawPadPill(fcx - 18, fcy + 12, 36, 22, GamepadMath.GetGlyph(brand, "South").Trim('[', ']'), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.RightFaceDown));
        DrawPadPill(fcx - 52, fcy - 11, 36, 22, GamepadMath.GetGlyph(brand, "West").Trim('[', ']'), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.RightFaceLeft));
        DrawPadPill(fcx + 16, fcy - 11, 36, 22, GamepadMath.GetGlyph(brand, "East").Trim('[', ']'), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.RightFaceRight));

        // Start / Select
        DrawPadPill(tx + tw / 2 - 54, ty + 324, 50, 22, GamepadMath.GetGlyph(brand, "Select").Trim('[', ']'), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.MiddleLeft));
        DrawPadPill(tx + tw / 2 + 4, ty + 324, 50, 22, GamepadMath.GetGlyph(brand, "Start").Trim('[', ']'), hasPad && Raylib.IsGamepadButtonDown(previewPad, GamepadButton.MiddleRight));

        UiText.Draw("Dica: 1 a 4 jogadores locais no mesmo PC!", tx + 24, ty + th - 26, 12, AccentGold);
    }

    private static void DrawTriggerBar(int x, int y, int w, int h, string label, float val)
    {
        Raylib.DrawRectangle(x, y, w, h, new Color(28, 34, 46, 255));
        int fill = (int)MathF.Round(w * Math.Clamp(val, 0f, 1f));
        if (fill > 0) Raylib.DrawRectangle(x, y, fill, h, val > 0.30f ? AccentGreen : AccentCyan);
        Raylib.DrawRectangleLines(x, y, w, h, PanelBorder);
        UiText.Draw($"{label} {(int)(val * 100)}%", x + 6, y + 2, 10, Color.White);
    }

    private static void DrawPadPill(int x, int y, int w, int h, string label, bool down)
    {
        Color fill = down ? new Color(55, 195, 105, 255) : new Color(30, 36, 48, 255);
        Raylib.DrawRectangle(x, y, w, h, fill);
        Raylib.DrawRectangleLines(x, y, w, h, down ? AccentGold : PanelBorder);
        int tw = UiText.Measure(label, 11);
        UiText.Draw(label, x + (w - tw) / 2, y + (h - 11) / 2, 11, down ? Color.Black : Color.White);
    }

    private static void DrawStickTester(int cx, int cy, float radius, string caption, float rawX, float rawY, float deadzone)
    {
        Raylib.DrawCircle(cx, cy, radius, new Color(24, 30, 40, 255));
        Raylib.DrawCircleLines(cx, cy, radius, PanelBorder);
        Raylib.DrawCircleLines(cx, cy, radius * Math.Clamp(deadzone, 0.05f, 0.75f), new Color(110, 120, 140, 160));
        var (_, _, mag) = GamepadMath.ApplyRadialDeadzone(rawX, rawY, deadzone);
        float dx = Math.Clamp(rawX, -1f, 1f) * (radius - 5f);
        float dy = Math.Clamp(rawY, -1f, 1f) * (radius - 5f);
        Raylib.DrawCircleV(new Vector2(cx + dx, cy + dy), 5.5f, mag > 0 ? AccentGold : AccentCyan);
        int cw = UiText.Measure(caption, 10);
        UiText.Draw(caption, cx - cw / 2, (int)(cy + radius + 6), 10, Color.LightGray);
    }

    private static GamepadButton ReadRemap(GamepadBindings cfg, string key) => key switch
    {
        "Jump" => cfg.Jump,
        "Melee" => cfg.Melee,
        "Fire" => cfg.Fire,
        "Throw" => cfg.Throw,
        "Pickup" => cfg.Pickup,
        "Sprint" => cfg.Sprint,
        "Powerup" => cfg.Powerup,
        "Drop" => cfg.Drop,
        _ => GamepadButton.Unknown
    };

    private static void AssignRemap(GamepadBindings cfg, string key, GamepadButton btn)
    {
        switch (key)
        {
            case "Jump": cfg.Jump = btn; break;
            case "Melee": cfg.Melee = btn; break;
            case "Fire": cfg.Fire = btn; break;
            case "Throw": cfg.Throw = btn; break;
            case "Pickup": cfg.Pickup = btn; break;
            case "Sprint": cfg.Sprint = btn; break;
            case "Powerup": cfg.Powerup = btn; break;
            case "Drop": cfg.Drop = btn; break;
        }
    }
}
