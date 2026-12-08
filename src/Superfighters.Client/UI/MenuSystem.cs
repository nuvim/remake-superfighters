using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Net;

namespace Superfighters.Client.UI;

public enum AppScreen
{
    MainMenu,
    LocalSetup,
    JoinBrowser,
    HostLobby,
    ClientLobby,
    ControlsAndMods,
    LocalMatch,
    SandboxMatch,
    HostMatch,
    ClientMatch
}

public sealed class MenuState
{
    public AppScreen Screen { get; set; } = AppScreen.MainMenu;
    public int SelectedMenuIndex { get; set; }
    public string PlayerName { get; set; } = Environment.UserName is { Length: > 0 } u ? u[..Math.Min(14, u.Length)] : "Fighter";
    public int Player1Char { get; set; } = 1;
    public int Player2Char { get; set; } = 2;
    public int Player3Char { get; set; } = 3;
    public int Player4Char { get; set; } = 4;
    /// <summary>1..4 human players on the same PC (1 = Solo vs Bot, 2 = 1v1, 3-4 = Couch Multiplayer with gamepads).</summary>
    public int LocalHumanCount { get; set; } = 2;
    public bool LocalVsBot
    {
        get => LocalHumanCount <= 1;
        set => LocalHumanCount = value ? 1 : Math.Max(2, LocalHumanCount);
    }
    public int LocalExtraBots { get; set; }
    public BotDifficultyPreset BotDifficulty { get; set; } = BotDifficultyPreset.Normal;
    public string SelectedMapId { get; set; } = "storage";
    public int LocalTeam { get; set; }
    public int RoundsToWin { get; set; } = 5;
    public bool GiveDefaultStartLoadout { get; set; } = true;
    public int ControlsTab { get; set; } // 0 = Teclado & Geral, 1 = Controles / Gamepad
    public string? RemappingGamepadAction { get; set; }
    public int PauseNavIndex { get; set; }
    public int LocalNavIndex { get; set; }
    public string RoomName { get; set; } = "Sala Superfighters";
    public string DirectIpInput { get; set; } = "127.0.0.1";
    public string DirectPortInput { get; set; } = NetConfig.DefaultGamePort.ToString();
    public bool EditingIp { get; set; }
    public bool EditingName { get; set; }
    public bool EditingRoomName { get; set; }
    public int RoomBrowserPage { get; set; }
    public int JoinNavIndex { get; set; }
    public bool IsPaused { get; set; }
    public string StatusBanner { get; set; } = string.Empty;
    public bool StatusBannerIsInfo { get; set; }
    public double StatusBannerTimer { get; set; }
    public int SandboxWeaponIndex { get; set; }
}

/// <summary>
/// Clean, responsive Raylib-cs Menu, Multiplayer Lobby, and In-Match Pause UI supporting:
/// Local 1v1 / vs AI Bots, Practice/Sandbox, Host Room (LAN/Radmin VPN/Online + AI Bots + Copy IP),
/// Auto-Discovered Room Browser with paging, Direct IP/Hostname:Port connect, 4 Teams,
/// Character/Map/Rounds selection, Audio/Controls/Mods options, and Pause overlay.
/// </summary>
public sealed partial class MenuSystem
{
    public const string DisplayVersion = "v0.6.0";

    private static readonly Color BgDark = new(15, 18, 24, 255);
    private static readonly Color PanelBg = new(24, 29, 38, 245);
    private static readonly Color PanelBorder = new(68, 82, 102, 255);
    private static readonly Color AccentGold = new(255, 205, 65, 255);
    private static readonly Color AccentCyan = new(85, 210, 255, 255);
    private static readonly Color AccentGreen = new(70, 215, 110, 255);
    private static readonly Color AccentRed = new(235, 80, 75, 255);

    private readonly GameContentRegistry _content;
    private readonly Action<string>? _playUiSound;
    private readonly string[] _mapIds;
    private volatile List<NetConfig.NetworkEndpointHint> _cachedLocalIps = new();
    private long _lastIpRefreshTickMs = -60_000;
    private int _ipRefreshInFlight;
    private bool _ipLookupCompletedOnce;

    public MenuSystem(GameContentRegistry content, Action<string>? playUiSound = null)
    {
        _content = content;
        _playUiSound = playUiSound;
        _mapIds = content.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        if (_mapIds.Length == 0) _mapIds = new[] { "storage" };
    }

    public string GetCharName(int idx)
    {
        return _content.Characters.TryGetValue(idx, out var c) ? c.Name : $"Fighter {idx}";
    }

    private string CycleMap(string current, int delta)
    {
        if (_mapIds.Length <= 1) return _mapIds[0];
        int idx = Array.FindIndex(_mapIds, m => m.Equals(current, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        idx = (idx + delta + _mapIds.Length) % _mapIds.Length;
        return _mapIds[idx];
    }

    private List<NetConfig.NetworkEndpointHint> GetCachedLocalIps()
    {
        long nowMs = Environment.TickCount64;
        if ((!_ipLookupCompletedOnce || nowMs - _lastIpRefreshTickMs >= 15_000) &&
            Interlocked.CompareExchange(ref _ipRefreshInFlight, 1, 0) == 0)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    var fresh = NetConfig.GetLocalIpv4Addresses();
                    _cachedLocalIps = fresh;
                    _ipLookupCompletedOnce = true;
                    _lastIpRefreshTickMs = Environment.TickCount64;
                }
                catch
                {
                    _lastIpRefreshTickMs = Environment.TickCount64;
                }
                finally
                {
                    Volatile.Write(ref _ipRefreshInFlight, 0);
                }
            });
        }
        return _cachedLocalIps;
    }

    private void PlayClick(bool isCancel = false)
    {
        _playUiSound?.Invoke(isCancel ? "CANCEL" : "ACCEPT");
    }

    public static bool DrawButton(Rectangle rect, string label, bool primary = false, bool danger = false, int fontSize = 18, bool focused = false)
    {
        var mouse = Raylib.GetMousePosition();
        bool hovered = Raylib.CheckCollisionPointRec(mouse, rect);
        bool clicked = hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool lit = hovered || focused;

        Color fill = danger
            ? (lit ? new Color(175, 48, 45, 255) : new Color(130, 35, 35, 255))
            : primary
                ? (lit ? new Color(46, 150, 82, 255) : new Color(34, 115, 62, 255))
                : (lit ? new Color(48, 58, 76, 255) : new Color(32, 39, 52, 255));

        Color border = lit ? AccentGold : (primary ? AccentGreen : PanelBorder);

        Raylib.DrawRectangleRec(rect, fill);
        Raylib.DrawRectangleLinesEx(rect, focused ? 2.6f : (hovered ? 2f : 1f), border);

        string display = focused ? $"> {label} <" : label;
        int tw = UiText.Measure(display, fontSize);
        if (tw > rect.Width - 12 && fontSize > 11)
        {
            fontSize = Math.Max(11, fontSize - 3);
            tw = UiText.Measure(display, fontSize);
        }
        UiText.Draw(display, (int)(rect.X + (rect.Width - tw) * 0.5f), (int)(rect.Y + (rect.Height - fontSize) * 0.5f), fontSize, Color.White);
        return clicked;
    }

    public static void HandleTextInput(ref string value, int maxLen, bool hostCharsOnly = false)
    {
        int key = Raylib.GetCharPressed();
        while (key > 0)
        {
            char c = (char)key;
            bool allowed = hostCharsOnly
                ? char.IsLetterOrDigit(c) || c == '.' || c == ':' || c == '-' || c == '_'
                : (c >= 32 && c <= 126) || (c >= 160 && c <= 255);
            if (allowed && value.Length < maxLen)
                value += c;
            key = Raylib.GetCharPressed();
        }
        if (Raylib.IsKeyPressed(KeyboardKey.Backspace) && value.Length > 0)
        {
            value = value[..^1];
        }
    }

    public void DrawHeader(int sw, string subtitle)
    {
        Raylib.DrawRectangle(0, 0, sw, 92, new Color(12, 14, 20, 255));
        Raylib.DrawLine(0, 92, sw, 92, AccentGold);

        string title = "SUPERFIGHTERS REMAKE";
        int tw = Raylib.MeasureText(title, 36);
        Raylib.DrawText(title, (sw - tw) / 2 + 2, 18, 36, Color.Black);
        Raylib.DrawText(title, (sw - tw) / 2, 16, 36, AccentGold);

        string sub = $"{DisplayVersion} C# (.NET 8)  |  {subtitle}  |  Mods: {_content.LoadedMods.Count}  |  Hash: {_content.ContentHash[..Math.Min(10, _content.ContentHash.Length)]}";
        int swText = Raylib.MeasureText(sub, 14);
        Raylib.DrawText(sub, (sw - swText) / 2, 60, 14, Color.LightGray);
    }

    public void DrawMainMenu(MenuState st, int sw, int sh,
        Action onLocal, Action onSandbox, Action onHost, Action onJoin, Action onControls, Action onExit,
        MenuNavInput nav = default, int connectedGamepads = 0, GamepadBrand activeBrand = GamepadBrand.Xbox, bool showFocus = false)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "MENU PRINCIPAL");

        if (!st.EditingName)
        {
            if (nav.Up) st.SelectedMenuIndex = (st.SelectedMenuIndex + 5) % 6;
            if (nav.Down) st.SelectedMenuIndex = (st.SelectedMenuIndex + 1) % 6;
        }
        int sel = Math.Clamp(st.SelectedMenuIndex, 0, 5);
        bool confirm = !st.EditingName && (nav.Confirm || (showFocus && Raylib.IsKeyPressed(KeyboardKey.Enter)));

        int bw = 430;
        int bh = 46;
        int bx = (sw - bw) / 2;
        int by = 135;
        int gap = 14;

        // Player nickname quick box
        UiText.Draw("Seu Nome:", bx, by - 26, 15, Color.LightGray);
        var nameRect = new Rectangle(bx + 90, by - 31, bw - 90, 28);
        bool nameClick = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), nameRect) && Raylib.IsMouseButtonPressed(MouseButton.Left);
        if (nameClick) st.EditingName = true;
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingName = false;
        if (st.EditingName)
        {
            string n = st.PlayerName;
            HandleTextInput(ref n, 16);
            st.PlayerName = n;
            if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.Escape))
                st.EditingName = false;
        }
        Raylib.DrawRectangleRec(nameRect, new Color(20, 24, 32, 255));
        Raylib.DrawRectangleLinesEx(nameRect, 1.5f, st.EditingName ? AccentGold : PanelBorder);
        UiText.Draw(st.PlayerName + (st.EditingName ? "_" : ""), (int)nameRect.X + 8, (int)nameRect.Y + 6, 16, Color.White);

        by += 18;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "1. JOGAR LOCAL (1-4P / vs BOTS)", primary: true, focused: showFocus && sel == 0) || (confirm && sel == 0)) { PlayClick(); onLocal(); }
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "2. PRÁTICA / SANDBOX (Testar Armas)", focused: showFocus && sel == 1) || (confirm && sel == 1)) { PlayClick(); onSandbox(); }
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "3. CRIAR SALA (Host LAN / Radmin VPN)", focused: showFocus && sel == 2) || (confirm && sel == 2)) { PlayClick(); onHost(); }
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "4. ENTRAR NA SALA (LAN / Radmin / IP)", focused: showFocus && sel == 3) || (confirm && sel == 3)) { PlayClick(); onJoin(); }
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "5. CONTROLES, GAMEPAD, ÁUDIO & MODS", focused: showFocus && sel == 4) || (confirm && sel == 4)) { PlayClick(); onControls(); }
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "6. SAIR", danger: true, focused: showFocus && sel == 5) || (confirm && sel == 5)) { PlayClick(true); onExit(); }

        if (!st.EditingName)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.One)) { PlayClick(); onLocal(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Two)) { PlayClick(); onSandbox(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Three)) { PlayClick(); onHost(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Four)) { PlayClick(); onJoin(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Five)) { PlayClick(); onControls(); }
        }

        string padStatus = connectedGamepads > 0
            ? $"Controles conectados: {connectedGamepads} [{GamepadMath.GetBrandTag(activeBrand)}]  |  Navegue com D-Pad/Stick + {GamepadMath.GetGlyph(activeBrand, "South")} Confirmar"
            : "Dica: conecte controles Xbox / PlayStation / Switch / USB a qualquer momento (até 4 jogadores locais!)";
        int psw = UiText.Measure(padStatus, 13);
        UiText.Draw(padStatus, (sw - psw) / 2, sh - 26, 13, connectedGamepads > 0 ? AccentGreen : Color.Gray);

        DrawStatusBanner(st, sw, sh);
    }

    public void DrawLocalSetup(
        MenuState st,
        int sw,
        int sh,
        bool classicFlashControls,
        Action onStartLocal,
        Action onBack,
        MenuNavInput nav = default,
        Func<string, Texture2D?>? getMapPreview = null,
        InputManager? inputMgr = null)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "CONFIGURAR PARTIDA LOCAL (1-4P + BOTS)");

        st.LocalHumanCount = Math.Clamp(st.LocalHumanCount, 1, 4);
        int maxExtraBots = Math.Max(0, 8 - Math.Max(2, st.LocalHumanCount));
        st.LocalExtraBots = Math.Clamp(st.LocalExtraBots, 0, maxExtraBots);

        // Gamepad row navigation (0=Map, 1=Humans, 2=P1..P4 chars, 3=ExtraBots, 4=BotDiff, 5=Rounds, 6=Loadout, 7=Start)
        if (nav.Up) st.LocalNavIndex = (st.LocalNavIndex + 7) % 8;
        if (nav.Down) st.LocalNavIndex = (st.LocalNavIndex + 1) % 8;
        int rowSel = Math.Clamp(st.LocalNavIndex, 0, 7);
        bool showFocus = inputMgr?.LastInputWasGamepad == true;

        int pw = 760, ph = 528;
        int px = (sw - pw) / 2, py = 102;
        Raylib.DrawRectangle(px, py, pw, ph, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, ph, PanelBorder);

        int y = py + 18;
        int ctrlX = px + 24;
        int btnX = px + 390;

        // Map selector (+ preview thumbnail on the right when available)
        bool isRandomMap = string.Equals(st.SelectedMapId, "random", StringComparison.OrdinalIgnoreCase);
        string mapLabel = isRandomMap ? "ALEATÓRIO" : st.SelectedMapId.ToUpperInvariant();
        if (showFocus && rowSel == 0) Raylib.DrawRectangle(px + 10, y - 2, 500, 38, new Color(36, 46, 62, 160));
        UiText.Draw($"Mapa:  {mapLabel}", ctrlX, y + 7, 17, AccentCyan);
        if (_mapIds.Length > 1)
        {
            if (DrawButton(new Rectangle(btnX, y, 38, 32), "<", fontSize: 15) || (rowSel == 0 && nav.Left))
            {
                PlayClick();
                st.SelectedMapId = CycleMapWithRandom(st.SelectedMapId, -1);
            }
            if (DrawButton(new Rectangle(btnX + 46, y, 38, 32), ">", fontSize: 15) || (rowSel == 0 && nav.Right))
            {
                PlayClick();
                st.SelectedMapId = CycleMapWithRandom(st.SelectedMapId, 1);
            }
        }
        else
        {
            UiText.Draw("(1/8 mapas)", ctrlX + 190, y + 9, 13, Color.Gray);
        }

        // Map thumbnail box (right side)
        var thumbRect = new Rectangle(px + pw - 216, py + 18, 194, 114);
        Raylib.DrawRectangleRec(thumbRect, new Color(10, 12, 18, 255));
        Raylib.DrawRectangleLinesEx(thumbRect, 1.5f, AccentCyan);
        string previewId = isRandomMap ? _mapIds[0] : st.SelectedMapId;
        var prevTex = getMapPreview?.Invoke(previewId);
        if (prevTex.HasValue && !isRandomMap)
        {
            var pt = prevTex.Value;
            Raylib.DrawTexturePro(pt, new Rectangle(0, 0, pt.Width, pt.Height),
                new Rectangle(thumbRect.X + 2, thumbRect.Y + 2, thumbRect.Width - 4, thumbRect.Height - 4),
                System.Numerics.Vector2.Zero, 0f, Color.White);
        }
        else
        {
            string cap = isRandomMap ? "? ALEATÓRIO ?" : mapLabel;
            int cw = UiText.Measure(cap, 15);
            UiText.Draw(cap, (int)(thumbRect.X + (thumbRect.Width - cw) * 0.5f), (int)(thumbRect.Y + 48), 15, AccentGold);
        }
        y += 44;

        // Human players count (1 = Solo vs Bot, 2 = 1v1, 3 = 3P, 4 = 4P couch MP!)
        if (showFocus && rowSel == 1) Raylib.DrawRectangle(px + 10, y - 2, 500, 38, new Color(36, 46, 62, 160));
        string humanDesc = st.LocalHumanCount switch
        {
            1 => "1P (Solo vs Bot)",
            2 => "2P (Mesmo PC)",
            3 => "3P (Tecl. + Controles)",
            _ => "4P (Controles!)"
        };
        UiText.Draw($"Humanos:  {humanDesc}", ctrlX, y + 7, 16, Color.White);
        if (DrawButton(new Rectangle(btnX, y, 38, 32), "-", fontSize: 15) || (rowSel == 1 && nav.Left))
        {
            PlayClick();
            st.LocalHumanCount = Math.Max(1, st.LocalHumanCount - 1);
        }
        if (DrawButton(new Rectangle(btnX + 46, y, 38, 32), "+", fontSize: 15) || (rowSel == 1 && nav.Right))
        {
            PlayClick();
            st.LocalHumanCount = Math.Min(4, st.LocalHumanCount + 1);
        }
        y += 44;

        // Pad assignment convenience when playing 2-4P with 1+ gamepads
        if (inputMgr != null && st.LocalHumanCount >= 2 && inputMgr.ConnectedGamepads.Count > 0)
        {
            string padAssign = inputMgr.SharePad0WithP1 ? "Pad #1 -> P1" : "Pad #1 -> P2 (1 Tecl.+1 Pad)";
            if (DrawButton(new Rectangle(ctrlX, y, 270, 26), padAssign, primary: !inputMgr.SharePad0WithP1, fontSize: 11))
            {
                PlayClick();
                inputMgr.SharePad0WithP1 = !inputMgr.SharePad0WithP1;
            }
            UiText.Draw($"({inputMgr.ConnectedGamepads.Count} controle(s) ativo(s))", ctrlX + 282, y + 6, 12, AccentGreen);
            y += 32;
        }
        else
        {
            y += 6;
        }

        // Character selectors (2x2 clean cards for P1, P2/Bot1, and optional P3/P4!)
        if (showFocus && rowSel == 2)
        {
            if (nav.Left) { PlayClick(); st.Player1Char = st.Player1Char <= 1 ? 8 : st.Player1Char - 1; }
            if (nav.Right) { PlayClick(); st.Player1Char = st.Player1Char >= 8 ? 1 : st.Player1Char + 1; }
        }
        int p1c = st.Player1Char;
        string p1Hint = classicFlashControls ? "Setas+N/M" : "WASD+F/G";
        DrawCharPickerRow(ctrlX, y, 344, $"P1 ({p1Hint}):", ref p1c, showFocus && rowSel == 2);
        st.Player1Char = p1c;

        int p2c = st.Player2Char;
        string p2Title = st.LocalHumanCount == 1 ? "Bot 1:" : $"P2 ({(classicFlashControls ? "WASD+1/2" : "Setas")}):";
        DrawCharPickerRow(ctrlX + 364, y, 344, p2Title, ref p2c, false);
        st.Player2Char = p2c;
        y += 42;

        if (st.LocalHumanCount >= 3)
        {
            int p3c = st.Player3Char;
            int pad3 = inputMgr?.GetAssignedGamepadIndex(2) ?? 2;
            DrawCharPickerRow(ctrlX, y, 344, $"P3 (Pad #{pad3 + 1}):", ref p3c, false);
            st.Player3Char = p3c;

            if (st.LocalHumanCount >= 4)
            {
                int p4c = st.Player4Char;
                int pad4 = inputMgr?.GetAssignedGamepadIndex(3) ?? 3;
                DrawCharPickerRow(ctrlX + 364, y, 344, $"P4 (Pad #{pad4 + 1}):", ref p4c, false);
                st.Player4Char = p4c;
            }
            y += 42;
        }

        // Extra bots
        int baseFighters = Math.Max(2, st.LocalHumanCount);
        int totalFighters = baseFighters + st.LocalExtraBots;
        if (showFocus && rowSel == 3) Raylib.DrawRectangle(px + 10, y - 2, pw - 20, 38, new Color(36, 46, 62, 160));
        UiText.Draw($"Bots Extras (Total {totalFighters}/8):  {st.LocalExtraBots}", ctrlX, y + 7, 16, Color.White);
        if (DrawButton(new Rectangle(btnX, y, 42, 32), "-") || (rowSel == 3 && nav.Left)) { PlayClick(); st.LocalExtraBots = Math.Max(0, st.LocalExtraBots - 1); }
        if (DrawButton(new Rectangle(btnX + 50, y, 42, 32), "+") || (rowSel == 3 && nav.Right)) { PlayClick(); st.LocalExtraBots = Math.Min(maxExtraBots, st.LocalExtraBots + 1); }
        y += 44;

        // Bot difficulty selector (wired to PathGrid AI in Phase 4!)
        if (showFocus && rowSel == 4) Raylib.DrawRectangle(px + 10, y - 2, pw - 20, 38, new Color(36, 46, 62, 160));
        UiText.Draw("Dificuldade da IA:", ctrlX, y + 7, 16, Color.White);
        string diffTxt = st.BotDifficulty.ToDisplayLabel();
        if (DrawButton(new Rectangle(btnX, y, 210, 32), diffTxt, primary: st.BotDifficulty >= BotDifficultyPreset.Hard, fontSize: 14) || (rowSel == 4 && (nav.Right || nav.Confirm)))
        {
            PlayClick();
            st.BotDifficulty = (BotDifficultyPreset)(((int)st.BotDifficulty + 1) % 4);
        }
        else if (rowSel == 4 && nav.Left)
        {
            PlayClick();
            st.BotDifficulty = (BotDifficultyPreset)(((int)st.BotDifficulty + 3) % 4);
        }
        y += 44;

        // Rounds to win
        if (showFocus && rowSel == 5) Raylib.DrawRectangle(px + 10, y - 2, pw - 20, 38, new Color(36, 46, 62, 160));
        UiText.Draw($"Rounds para vencer:  {st.RoundsToWin}", ctrlX, y + 7, 16, Color.White);
        if (DrawButton(new Rectangle(btnX, y, 42, 32), "-") || (rowSel == 5 && nav.Left)) { PlayClick(); st.RoundsToWin = Math.Max(1, st.RoundsToWin - 1); }
        if (DrawButton(new Rectangle(btnX + 50, y, 42, 32), "+") || (rowSel == 5 && nav.Right)) { PlayClick(); st.RoundsToWin = Math.Min(15, st.RoundsToWin + 1); }
        y += 44;

        // Starter loadout toggle (Flash 1:1 default: PISTOL + 3 GRENADE)
        if (showFocus && rowSel == 6) Raylib.DrawRectangle(px + 10, y - 2, pw - 20, 38, new Color(36, 46, 62, 160));
        UiText.Draw("Equip. inicial:", ctrlX, y + 7, 16, Color.White);
        string loadoutTxt = st.GiveDefaultStartLoadout ? "PISTOLA + 3 GRAN." : "SEM ARMAS";
        if (DrawButton(new Rectangle(btnX, y, 210, 32), loadoutTxt, primary: st.GiveDefaultStartLoadout, fontSize: 14) || (rowSel == 6 && (nav.Left || nav.Right || nav.Confirm)))
        {
            PlayClick();
            st.GiveDefaultStartLoadout = !st.GiveDefaultStartLoadout;
        }

        int botBtnY = py + ph - 58;
        bool startTrigger = Raylib.IsKeyPressed(KeyboardKey.Enter) || (nav.Confirm && rowSel == 7) || nav.Pause;
        if (DrawButton(new Rectangle(px + 24, botBtnY, 344, 44), "INICIAR PARTIDA", primary: true, focused: showFocus && rowSel == 7) || startTrigger)
        {
            PlayClick();
            onStartLocal();
        }
        if (DrawButton(new Rectangle(px + pw - 368, botBtnY, 344, 44), "VOLTAR (ESC)") || Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
        {
            PlayClick(true);
            onBack();
        }

        DrawStatusBanner(st, sw, sh);
    }

    private string CycleMapWithRandom(string current, int delta)
    {
        if (_mapIds.Length <= 1) return _mapIds[0];
        var options = new List<string>(_mapIds) { "random" };
        int idx = options.FindIndex(m => m.Equals(current, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        return options[(idx + delta + options.Count) % options.Count];
    }

    private void DrawCharPickerRow(int x, int y, int w, string title, ref int charIdx, bool highlighted)
    {
        Raylib.DrawRectangle(x, y, w, 34, highlighted ? new Color(36, 46, 62, 240) : new Color(18, 22, 30, 235));
        Raylib.DrawRectangleLines(x, y, w, 34, highlighted ? AccentGold : PanelBorder);
        UiText.Draw($"{title} {GetCharName(charIdx)}", x + 8, y + 9, 13, Color.White);
        if (DrawButton(new Rectangle(x + w - 76, y + 3, 34, 28), "<", fontSize: 14)) { PlayClick(); charIdx = charIdx <= 1 ? 8 : charIdx - 1; }
        if (DrawButton(new Rectangle(x + w - 38, y + 3, 34, 28), ">", fontSize: 14)) { PlayClick(); charIdx = charIdx >= 8 ? 1 : charIdx + 1; }
    }

    public void DrawJoinBrowser(MenuState st, int sw, int sh, List<DiscoveredRoom> rooms, Action<string, int> onConnect, Action onBack, Action<string>? onError = null, MenuNavInput nav = default, bool showFocus = false)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "ENTRAR NA SALA - LAN / RADMIN VPN / IP DIRETO");

        int pw = 780;
        int px = (sw - pw) / 2;
        int py = 112;

        // Discovered LAN / Radmin rooms panel
        Raylib.DrawRectangle(px, py, pw, 270, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, 270, PanelBorder);
        Raylib.DrawText($"Salas Detectadas Automaticamente (LAN / Radmin VPN UDP {NetConfig.DefaultDiscoveryPort}):", px + 16, py + 12, 16, AccentCyan);

        const int pageSize = 5;
        int totalPages = Math.Max(1, (rooms.Count + pageSize - 1) / pageSize);
        st.RoomBrowserPage = Math.Clamp(st.RoomBrowserPage, 0, totalPages - 1);

        if (totalPages > 1)
        {
            if (nav.Left || nav.PrevTab) st.RoomBrowserPage = Math.Max(0, st.RoomBrowserPage - 1);
            if (nav.Right || nav.NextTab) st.RoomBrowserPage = Math.Min(totalPages - 1, st.RoomBrowserPage + 1);
        }

        int pageStart = st.RoomBrowserPage * pageSize;
        int pageCount = Math.Max(0, Math.Min(rooms.Count, pageStart + pageSize) - pageStart);
        int totalNavSlots = pageCount + 1; // visible rooms + direct CONNECT button
        if (nav.Up) st.JoinNavIndex = (st.JoinNavIndex - 1 + totalNavSlots) % totalNavSlots;
        if (nav.Down) st.JoinNavIndex = (st.JoinNavIndex + 1) % totalNavSlots;
        st.JoinNavIndex = Math.Clamp(st.JoinNavIndex, 0, totalNavSlots - 1);

        if (totalPages > 1)
        {
            Raylib.DrawText($"Pag {st.RoomBrowserPage + 1}/{totalPages}", px + pw - 168, py + 13, 14, Color.LightGray);
            if (DrawButton(new Rectangle(px + pw - 96, py + 8, 36, 26), "<", fontSize: 14))
                st.RoomBrowserPage = Math.Max(0, st.RoomBrowserPage - 1);
            if (DrawButton(new Rectangle(px + pw - 52, py + 8, 36, 26), ">", fontSize: 14))
                st.RoomBrowserPage = Math.Min(totalPages - 1, st.RoomBrowserPage + 1);
        }

        if (rooms.Count == 0)
        {
            Raylib.DrawText("Procurando salas abertas na LAN e no Radmin VPN...", px + 16, py + 58, 16, Color.Gray);
            Raylib.DrawText("Dica: Se o amigo estiver no Radmin VPN, a sala aparece aqui ou conecte pelo IP 26.x.x.x abaixo!", px + 16, py + 88, 13, Color.DarkGray);
            Raylib.DrawText("Para servidor dedicado, rode Superfighters.Server.exe --port 7777 --bots 2", px + 16, py + 114, 13, Color.DarkGray);
        }
        else
        {
            int ry = py + 44;
            int start = st.RoomBrowserPage * pageSize;
            int end = Math.Min(rooms.Count, start + pageSize);
            for (int i = start; i < end; i++)
            {
                var r = rooms[i];
                int rowIdx = i - start;
                bool isFocused = showFocus && st.JoinNavIndex == rowIdx;
                string statusTag = r.InMatch ? " [EM JOGO - ESPECTADOR]" : " [LOBBY]";
                string line = $"{r.RoomName}  |  {r.HostIp}:{r.GamePort}  |  {r.MapId.ToUpperInvariant()}  |  {r.PlayerCount}/{r.MaxPlayers}{statusTag}";
                if (DrawButton(new Rectangle(px + 16, ry, pw - 32, 38), line, primary: !r.InMatch, fontSize: 15, focused: isFocused) ||
                    (st.JoinNavIndex == rowIdx && nav.Confirm && !st.EditingIp))
                {
                    PlayClick();
                    onConnect(r.HostIp, r.GamePort);
                }
                ry += 43;
            }
        }

        // Direct IP / Hostname : Port section
        int dy = py + 286;
        Raylib.DrawRectangle(px, dy, pw, 132, PanelBg);
        Raylib.DrawRectangleLines(px, dy, pw, 132, PanelBorder);
        Raylib.DrawText("Conexao Direta por IP ou Hostname (Radmin VPN / LAN / DNS / Internet):", px + 16, dy + 12, 16, AccentGold);

        var ipRect = new Rectangle(px + 16, dy + 44, 370, 38);
        bool clickedIp = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), ipRect) && Raylib.IsMouseButtonPressed(MouseButton.Left);
        if (clickedIp) st.EditingIp = true;
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingIp = false;
        if (st.EditingIp)
        {
            string s = st.DirectIpInput;
            HandleTextInput(ref s, 64, hostCharsOnly: true);
            st.DirectIpInput = s;
        }
        Raylib.DrawRectangleRec(ipRect, new Color(16, 20, 28, 255));
        Raylib.DrawRectangleLinesEx(ipRect, 1.5f, st.EditingIp ? AccentGold : PanelBorder);
        string shownIp = st.DirectIpInput.Length > 32 ? st.DirectIpInput[^32..] : st.DirectIpInput;
        Raylib.DrawText(shownIp + (st.EditingIp ? "_" : ""), (int)ipRect.X + 10, (int)ipRect.Y + 10, 18, Color.White);

        bool connectFocused = showFocus && st.JoinNavIndex == pageCount;
        if (DrawButton(new Rectangle(px + 400, dy + 44, 186, 38), "CONECTAR", primary: true, focused: connectFocused) ||
            Raylib.IsKeyPressed(KeyboardKey.Enter) ||
            (st.JoinNavIndex == pageCount && nav.Confirm && !st.EditingIp))
        {
            string raw = st.DirectIpInput.Trim();
            string host = raw;
            int port = NetConfig.DefaultGamePort;
            bool valid = !string.IsNullOrWhiteSpace(raw);
            if (valid && raw.Contains(':'))
            {
                int sep = raw.LastIndexOf(':');
                host = raw[..sep].Trim();
                string portStr = raw[(sep + 1)..].Trim();
                if (!int.TryParse(portStr, out port) || port < 1 || port > 65535)
                {
                    valid = false;
                    onError?.Invoke("Porta invalida! Use um numero entre 1 e 65535 (padrao: 7777).");
                }
            }
            if (valid && !string.IsNullOrWhiteSpace(host))
            {
                PlayClick();
                onConnect(host, port);
            }
            else if (valid)
            {
                onError?.Invoke("Digite um endereco IP ou hostname valido (ex: 26.10.20.30:7777 ou localhost).");
            }
        }

        if (DrawButton(new Rectangle(px + 598, dy + 44, 166, 38), "VOLTAR (ESC)") || Raylib.IsKeyPressed(KeyboardKey.Escape) || (nav.Cancel && !st.EditingIp))
        {
            PlayClick(true);
            onBack();
        }

        Raylib.DrawText($"Porta padrao: {NetConfig.DefaultGamePort}  |  Aceita IP, IP:Porta ou Hostname (ex: 26.10.20.30:7777, localhost)", px + 16, dy + 96, 13, Color.LightGray);
        DrawStatusBanner(st, sw, sh);
    }

    public void DrawLobby(
        MenuState st,
        int sw,
        int sh,
        LobbyStateSnapshot lobby,
        bool isHost,
        int myPlayerId,
        int hostPort,
        Action<int, int, bool> onUpdateMySlot,
        Action<int>? onChangeRounds,
        Action? onStartMatch,
        Action onLeave,
        Action<string>? onChangeRoomName = null,
        Action<string>? onChangeMap = null,
        Action? onAddBot = null,
        Action? onRemoveBot = null,
        Action<string>? onCopyIp = null,
        Action<bool>? onToggleStartLoadout = null,
        Action<BotDifficultyPreset>? onChangeBotDifficulty = null,
        MenuNavInput nav = default,
        bool isConnecting = false,
        string? connectingEndpoint = null,
        double connectingElapsedSec = 0)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, isHost ? "LOBBY DO HOST (SERVIDOR AUTORITATIVO 24 Hz)" : "LOBBY MULTIPLAYER");

        if (!isHost && isConnecting)
        {
            int cw = 540, ch = 200;
            int cardX = (sw - cw) / 2, cardY = (sh - ch) / 2;
            Raylib.DrawRectangle(cardX, cardY, cw, ch, PanelBg);
            Raylib.DrawRectangleLines(cardX, cardY, cw, ch, AccentGold);
            string dots = new string('.', ((int)(connectingElapsedSec * 3) % 3) + 1);
            string msg = $"Conectando a {connectingEndpoint ?? "servidor"}{dots}";
            int mw = Raylib.MeasureText(msg, 22);
            Raylib.DrawText(msg, cardX + (cw - mw) / 2, cardY + 42, 22, AccentCyan);
            string sub = $"Tempo: {connectingElapsedSec:F1}s / 6.0s  |  Verificando handshake e ContentHash...";
            int subW = Raylib.MeasureText(sub, 14);
            Raylib.DrawText(sub, cardX + (cw - subW) / 2, cardY + 84, 14, Color.LightGray);
            if (DrawButton(new Rectangle(cardX + (cw - 210) / 2, cardY + 128, 210, 42), "CANCELAR (ESC)", danger: true) || Raylib.IsKeyPressed(KeyboardKey.Escape))
            {
                PlayClick(true);
                onLeave();
            }
            DrawStatusBanner(st, sw, sh);
            return;
        }

        int pw = 860;
        int px = (sw - pw) / 2;
        int py = 104;

        // Room & IP info bar
        Raylib.DrawRectangle(px, py, pw, 108, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, 108, PanelBorder);

        if (isHost)
        {
            // Editable Room Name
            Raylib.DrawText("Sala:", px + 14, py + 14, 15, Color.LightGray);
            var rnRect = new Rectangle(px + 56, py + 9, 250, 28);
            bool clickedRn = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), rnRect) && Raylib.IsMouseButtonPressed(MouseButton.Left);
            if (clickedRn) st.EditingRoomName = true;
            else if (Raylib.IsMouseButtonPressed(MouseButton.Left) && st.EditingRoomName)
            {
                st.EditingRoomName = false;
                if (!string.IsNullOrWhiteSpace(st.RoomName)) onChangeRoomName?.Invoke(st.RoomName.Trim());
            }
            if (st.EditingRoomName)
            {
                string rn = st.RoomName;
                HandleTextInput(ref rn, 26);
                st.RoomName = rn;
                if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.Escape))
                {
                    st.EditingRoomName = false;
                    if (!string.IsNullOrWhiteSpace(st.RoomName)) onChangeRoomName?.Invoke(st.RoomName.Trim());
                }
            }
            Raylib.DrawRectangleRec(rnRect, new Color(16, 20, 28, 255));
            Raylib.DrawRectangleLinesEx(rnRect, 1.5f, st.EditingRoomName ? AccentGold : PanelBorder);
            UiText.Draw(st.RoomName + (st.EditingRoomName ? "_" : ""), (int)rnRect.X + 6, (int)rnRect.Y + 6, 15, AccentGold);

            // Map selector (supports all loaded maps + RANDOM)
            string mapLabel = lobby.MapId.Equals("random", StringComparison.OrdinalIgnoreCase)
                ? "ALEATÓRIO"
                : lobby.MapId.ToUpperInvariant();
            UiText.Draw($"Mapa: {mapLabel}", px + 318, py + 15, 14, AccentCyan);
            if (_mapIds.Length > 1 && onChangeMap != null)
            {
                if (DrawButton(new Rectangle(px + 508, py + 9, 28, 28), "<", fontSize: 14)) { PlayClick(); onChangeMap(CycleMapWithRandom(lobby.MapId, -1)); }
                if (DrawButton(new Rectangle(px + 540, py + 9, 28, 28), ">", fontSize: 14)) { PlayClick(); onChangeMap(CycleMapWithRandom(lobby.MapId, 1)); }
            }

            // Rounds selector
            Raylib.DrawText($"FT {lobby.RoundsToWin}", px + pw - 160, py + 15, 16, AccentGold);
            if (onChangeRounds != null)
            {
                if (DrawButton(new Rectangle(px + pw - 102, py + 9, 38, 28), "-", fontSize: 16)) { PlayClick(); onChangeRounds(Math.Max(1, lobby.RoundsToWin - 1)); }
                if (DrawButton(new Rectangle(px + pw - 56, py + 9, 38, 28), "+", fontSize: 16)) { PlayClick(); onChangeRounds(Math.Min(15, lobby.RoundsToWin + 1)); }
            }

            // Cached LAN / Radmin VPN IPs (fetched asynchronously to avoid 5s NIC stalls on render thread)
            var ips = GetCachedLocalIps();
            string primaryCopyIp = ips.Count > 0
                ? $"{(ips.FirstOrDefault(a => a.IsRadminVpn) ?? ips[0]).IpAddress}:{hostPort}"
                : $"127.0.0.1:{hostPort}";
            string ipLine = ips.Count > 0
                ? string.Join("  |  ", ips.Take(2).Select(a => $"{(a.IsRadminVpn ? "[RADMIN]" : "[LAN]")} {a.IpAddress}:{hostPort}"))
                : (_ipLookupCompletedOnce ? $"127.0.0.1:{hostPort}" : "Detectando IPs locais / Radmin VPN...");
            UiText.Draw("IPs para compartilhar (LAN / Radmin VPN - descoberta automática ativa):", px + 14, py + 48, 13, Color.LightGray);
            UiText.Draw(ipLine, px + 14, py + 70, 14, AccentCyan);

            if (onToggleStartLoadout != null)
            {
                string startLbl = lobby.GiveDefaultStartLoadout ? "INÍCIO: PISTOLA+3GR" : "INÍCIO: SEM ARMAS";
                if (DrawButton(new Rectangle(px + pw - 344, py + 62, 188, 32), startLbl, primary: lobby.GiveDefaultStartLoadout, fontSize: 12))
                {
                    PlayClick();
                    onToggleStartLoadout(!lobby.GiveDefaultStartLoadout);
                }
            }

            if (DrawButton(new Rectangle(px + pw - 146, py + 62, 130, 32), "COPIAR IP", fontSize: 14))
            {
                PlayClick();
                Raylib.SetClipboardText(primaryCopyIp);
                onCopyIp?.Invoke(primaryCopyIp);
            }
        }
        else
        {
            string startInfo = lobby.GiveDefaultStartLoadout ? "Pistola + 3 Gran." : "Sem Armas";
            UiText.Draw($"Sala: {lobby.RoomName}  |  Mapa: {lobby.MapId.ToUpperInvariant()}  |  FT {lobby.RoundsToWin}  |  Início: {startInfo}  |  IA: {lobby.BotDifficulty.ToDisplayLabel()}", px + 16, py + 18, 15, AccentGold);
            UiText.Draw("Conectado ao Host! Escolha seu personagem, time (Solo ou Time 1-4) e clique em MARCAR PRONTO.", px + 16, py + 58, 14, AccentCyan);
        }

        // Players list (fits all 8 slots cleanly)
        int ly = py + 120;
        int listH = 274;
        Raylib.DrawRectangle(px, ly, pw, listH, PanelBg);
        Raylib.DrawRectangleLines(px, ly, pw, listH, PanelBorder);
        Raylib.DrawText($"Lutadores na Sala ({lobby.Players.Count}/{NetConfig.MaxPlayers}):", px + 16, ly + 10, 16, Color.White);

        if (isHost && onAddBot != null && onRemoveBot != null)
        {
            bool canAdd = lobby.Players.Count < NetConfig.MaxPlayers;
            bool hasBots = lobby.Players.Any(p => p.IsBot);
            if (onChangeBotDifficulty != null)
            {
                string iaLbl = $"IA: {lobby.BotDifficulty.ToDisplayLabel()}";
                if (DrawButton(new Rectangle(px + pw - 368, ly + 6, 150, 26), iaLbl, primary: lobby.BotDifficulty >= BotDifficultyPreset.Hard, fontSize: 12))
                {
                    PlayClick();
                    onChangeBotDifficulty((BotDifficultyPreset)(((int)lobby.BotDifficulty + 1) % 4));
                }
            }
            if (canAdd && DrawButton(new Rectangle(px + pw - 210, ly + 6, 94, 26), "+ BOT", primary: true, fontSize: 13))
            {
                PlayClick();
                onAddBot();
            }
            if (hasBots && DrawButton(new Rectangle(px + pw - 108, ly + 6, 94, 26), "- BOT", danger: true, fontSize: 13))
            {
                PlayClick(true);
                onRemoveBot();
            }
        }

        int rowY = ly + 38;
        for (int i = 0; i < lobby.Players.Count && i < NetConfig.MaxPlayers; i++)
        {
            var p = lobby.Players[i];
            bool isMe = p.PlayerId == myPlayerId;
            Color rowBg = isMe ? new Color(36, 48, 66, 255) : (p.IsBot ? new Color(24, 32, 34, 255) : new Color(20, 24, 32, 255));
            Raylib.DrawRectangle(px + 14, rowY, pw - 28, 25, rowBg);
            string role = p.IsHost ? "[HOST]" : p.IsBot ? "[BOT]" : $"#{p.PlayerId}";
            string teamStr = p.Team == 0 ? "SOLO" : $"TIME {p.Team}";
            Color nameCol = isMe ? AccentGold : (p.IsBot ? new Color(150, 235, 195, 255) : Color.White);
            UiText.Draw($"{role} {p.Name}", px + 24, rowY + 5, 14, nameCol);
            Raylib.DrawText($"Char: {GetCharName(p.CharacterIndex)}", px + 280, rowY + 5, 14, AccentCyan);
            Raylib.DrawText(teamStr, px + 475, rowY + 5, 14, Color.LightGray);
            Raylib.DrawText(p.IsBot ? "IA" : $"{p.PingMs} ms", px + 595, rowY + 5, 14, Color.LightGray);
            Raylib.DrawText(p.Ready ? "PRONTO" : "AGUARDANDO", px + 695, rowY + 5, 14, p.Ready ? AccentGreen : Color.Yellow);
            rowY += 28;
        }

        // Bottom controls (Character, Team 0..4, Ready / Start)
        int cy = ly + listH + 14;
        LobbyPlayerInfo? me = null;
        for (int i = 0; i < lobby.Players.Count; i++)
        {
            if (lobby.Players[i].PlayerId == myPlayerId) { me = lobby.Players[i]; break; }
        }
        int curChar = me?.CharacterIndex ?? st.Player1Char;
        int curTeam = me?.Team ?? st.LocalTeam;
        bool curReady = me?.Ready ?? false;

        if (DrawButton(new Rectangle(px, cy, 46, 42), "<") || (!st.EditingRoomName && (nav.PrevTab || nav.Left))) { PlayClick(); onUpdateMySlot(curChar <= 1 ? 8 : curChar - 1, curTeam, curReady); }
        Raylib.DrawRectangle(px + 52, cy, 176, 42, PanelBg);
        Raylib.DrawRectangleLines(px + 52, cy, 176, 42, PanelBorder);
        UiText.Draw(GetCharName(curChar), px + 64, cy + 12, 16, AccentCyan);
        if (DrawButton(new Rectangle(px + 234, cy, 46, 42), ">") || (!st.EditingRoomName && (nav.NextTab || nav.Right))) { PlayClick(); onUpdateMySlot(curChar >= 8 ? 1 : curChar + 1, curTeam, curReady); }

        string teamLabel = curTeam == 0 ? "Time: SOLO" : $"Time: {curTeam}";
        if (DrawButton(new Rectangle(px + 294, cy, 134, 42), teamLabel, fontSize: 16) || (!st.EditingRoomName && nav.ActionY))
        {
            PlayClick();
            onUpdateMySlot(curChar, (curTeam + 1) % 5, curReady);
        }

        if (isHost && onStartMatch != null)
        {
            if (!st.EditingRoomName && nav.ActionX && onAddBot != null) { PlayClick(); onAddBot(); }
            bool enterPressed = !st.EditingRoomName && (Raylib.IsKeyPressed(KeyboardKey.Enter) || nav.Confirm || nav.Pause);
            if (DrawButton(new Rectangle(px + 442, cy, 240, 42), "INICIAR PARTIDA", primary: lobby.Players.Count >= 2) || enterPressed)
            {
                PlayClick();
                onStartMatch();
            }
            if (lobby.Players.Count < 2)
                UiText.Draw("Dica: convide um amigo ou clique em [+ BOT] acima!", px + 442, cy + 48, 12, AccentGold);
        }
        else
        {
            if (DrawButton(new Rectangle(px + 442, cy, 240, 42), curReady ? "PRONTO (OK)" : "MARCAR PRONTO", primary: !curReady) || (!st.EditingRoomName && nav.Confirm))
            {
                PlayClick();
                onUpdateMySlot(curChar, curTeam, !curReady);
            }
        }

        if (DrawButton(new Rectangle(px + 696, cy, 164, 42), "SAIR", danger: true) || (!st.EditingRoomName && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
        {
            PlayClick(true);
            onLeave();
        }

        DrawStatusBanner(st, sw, sh);
    }

    public void DrawControlsAndMods(
        MenuState st,
        int sw,
        int sh,
        ControlPreset activePreset,
        Action<ControlPreset> onSelectPreset,
        JumpKickMode jumpKickMode,
        Action<JumpKickMode> onSelectJumpKickMode,
        Action onBack,
        float masterVolume = 0.7f,
        bool muted = false,
        Action<float, bool>? onChangeAudio = null,
        InputManager? inputMgr = null,
        Action? onTestRumble = null,
        MenuNavInput nav = default)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "CONTROLES, GAMEPAD, ÁUDIO, TELEMETRIA & MODS");

        if (string.IsNullOrEmpty(st.RemappingGamepadAction))
        {
            if (nav.PrevTab) { PlayClick(); st.ControlsTab = 0; }
            if (nav.NextTab) { PlayClick(); st.ControlsTab = 1; }
        }

        int pw = 880, ph = 564;
        int px = (sw - pw) / 2, py = 98;
        Raylib.DrawRectangle(px, py, pw, ph, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, ph, PanelBorder);

        // Clean 2-tab switcher (Keyboard/General vs Gamepad/Controllers)
        int padCount = inputMgr?.ConnectedGamepads.Count ?? 0;
        if (DrawButton(new Rectangle(px + 20, py + 10, 412, 32), "TECLADO, ÁUDIO & MODS", primary: st.ControlsTab == 0, fontSize: 14))
        {
            PlayClick();
            st.ControlsTab = 0;
            st.RemappingGamepadAction = null;
        }
        if (DrawButton(new Rectangle(px + 448, py + 10, 412, 32), $"CONTROLES / GAMEPAD ({padCount} ativo)", primary: st.ControlsTab == 1, fontSize: 14))
        {
            PlayClick();
            st.ControlsTab = 1;
        }

        if (st.ControlsTab == 1 && inputMgr != null)
        {
            DrawGamepadTab(st, px, py, pw, ph, inputMgr, onTestRumble);
            bool backAllowed = string.IsNullOrEmpty(st.RemappingGamepadAction);
            if (DrawButton(new Rectangle((sw - 220) / 2, py + ph - 50, 220, 40), "VOLTAR (ESC)") || (backAllowed && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
            {
                st.RemappingGamepadAction = null;
                PlayClick(true);
                onBack();
            }
            DrawStatusBanner(st, sw, sh);
            return;
        }

        int y = py + 52;
        Raylib.DrawText("PRESET DE CONTROLES (salvo em keybindings.json):", px + 22, y + 6, 15, AccentCyan);
        bool isClassic = activePreset == ControlPreset.ClassicFlash;
        if (DrawButton(new Rectangle(px + 420, y, 215, 30), isClassic ? "[ATIVO] CLASSICO FLASH" : "CLASSICO FLASH", primary: isClassic, fontSize: 14))
        {
            PlayClick();
            onSelectPreset(ControlPreset.ClassicFlash);
        }
        if (DrawButton(new Rectangle(px + 645, y, 210, 30), !isClassic ? "[ATIVO] MODERNO WASD" : "MODERNO WASD", primary: !isClassic, fontSize: 14))
        {
            PlayClick();
            onSelectPreset(ControlPreset.ModernWasd);
        }
        y += 38;

        Raylib.DrawText("MECANICA DA VOADORA (Jump-Kick):", px + 22, y + 6, 15, AccentCyan);
        bool isRemakeKick = jumpKickMode == JumpKickMode.RemakeEnhanced;
        if (DrawButton(new Rectangle(px + 420, y, 215, 30), isRemakeKick ? "[ATIVO] REMAKE (Recuo)" : "REMAKE (Recuo)", primary: isRemakeKick, fontSize: 14))
        {
            PlayClick();
            onSelectJumpKickMode(JumpKickMode.RemakeEnhanced);
        }
        if (DrawButton(new Rectangle(px + 645, y, 210, 30), !isRemakeKick ? "[ATIVO] FLASH CLASSICO" : "FLASH CLASSICO", primary: !isRemakeKick, fontSize: 14))
        {
            PlayClick();
            onSelectJumpKickMode(JumpKickMode.ClassicFlash);
        }
        y += 38;

        if (onChangeAudio != null)
        {
            int volPct = (int)Math.Round(masterVolume * 100f);
            Raylib.DrawText($"VOLUME GERAL:  {(muted ? "MUDO" : $"{volPct}%")}", px + 22, y + 6, 15, AccentCyan);
            if (DrawButton(new Rectangle(px + 420, y, 52, 30), "-10", fontSize: 14))
                onChangeAudio(Math.Clamp(masterVolume - 0.1f, 0f, 1f), false);
            if (DrawButton(new Rectangle(px + 480, y, 52, 30), "+10", fontSize: 14))
                onChangeAudio(Math.Clamp(masterVolume + 0.1f, 0f, 1f), false);
            if (DrawButton(new Rectangle(px + 542, y, 120, 30), muted ? "ATIVAR SOM" : "MUTAR", danger: muted, fontSize: 14))
                onChangeAudio(masterVolume, !muted);
            y += 42;
        }

        if (isClassic)
        {
            Raylib.DrawText("PLAYER 1 - CLASSICO FLASH (Original / Gamepad 1):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: Setas Esq/Dir   |   Pular/Escada: Seta Cima   |   Agachar/Rolar/Mergulhar: Seta Baixo", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Correr (Sprint): Duplo toque Esq/Dir (ou RShift)   |   Mergulho (Dive): Correndo + Baixo", px + 22, y, 14, AccentGreen); y += 20;
            Raylib.DrawText("Melee / Chute / Defletir: N   |   Mirar/Atirar: M   |   Granada/Molotov: ,   |   Powerup: .", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Pegar/Trocar Arma ou Slowmo: Automatico (slot vazio) ou Segure Baixo + N", px + 22, y, 14, Color.LightGray); y += 28;

            Raylib.DrawText("PLAYER 2 - CLASSICO FLASH (Local 1v1 / Gamepad 2):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: A / D   |   Pular: W   |   Agachar/Rolar/Mergulhar: S   |   Sprint: Duplo A/D (ou LShift)", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Melee: 1   |   Mirar/Atirar: 2   |   Arremessar: 3   |   Powerup: 4   |   Pegar/Trocar: S + 1", px + 22, y, 14, Color.White); y += 28;
        }
        else
        {
            Raylib.DrawText("PLAYER 1 - MODERNO WASD (Teclado / Gamepad 1):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: A / D   |   Mirar / Escada: W / S   |   Pular: Espaco   |   Correr: LShift (ou duplo A/D)", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Agachar/Rolar/Mergulhar: S   |   Melee: F   |   Mirar/Atirar: G   |   Arremessar: H", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Pegar/Trocar Arma: E (ou auto-pickup / S+F)   |   Largar: Q   |   Powerup: R", px + 22, y, 14, Color.LightGray); y += 28;

            Raylib.DrawText("PLAYER 2 - MODERNO (Local 1v1 / Gamepad 2):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: Setas   |   Pular: RShift/Enter   |   Correr: RCtrl   |   Melee: Num1/J   |   Atirar: Num2/K", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Arremessar: Num3/L   |   Pegar: Num5/U   |   Largar: Num4/O   |   Powerup: Num6/P", px + 22, y, 14, Color.White); y += 28;
        }

        Raylib.DrawText("OBSERVABILIDADE & TESTE DE BUGS:", px + 22, y, 16, AccentCyan); y += 22;
        Raylib.DrawText("F1: Hitboxes Box2D + Painel FPS/Ping/Watchdog   |   F2: Camera Mapa Inteiro   |   F9: Bug Marker", px + 22, y, 14, Color.White); y += 28;

        Raylib.DrawText($"MODS CARREGADOS ({_content.LoadedMods.Count}) - Pasta mods/ sobrescreve content/base/:", px + 22, y, 16, AccentGold); y += 22;
        foreach (var mod in _content.LoadedMods.Take(3))
        {
            Raylib.DrawText($"- {mod.Name} ({mod.Id} v{mod.Version}) by {mod.Author}", px + 30, y, 14, Color.LightGray);
            y += 18;
        }
        Raylib.DrawText($"Arsenal: {_content.Weapons.Count} armas  |  Mapas: {string.Join(", ", _content.Maps.Keys)}  |  Personagens: {_content.Characters.Count}", px + 22, y + 6, 14, AccentCyan);

        if (DrawButton(new Rectangle((sw - 220) / 2, py + ph - 50, 220, 40), "VOLTAR (ESC)") || Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
        {
            PlayClick(true);
            onBack();
        }

        DrawStatusBanner(st, sw, sh);
    }

    public void DrawPauseOverlay(
        int sw,
        int sh,
        AppScreen screen,
        float masterVolume,
        bool muted,
        ControlPreset activePreset,
        JumpKickMode jumpKickMode,
        Action onResume,
        Action<float, bool> onChangeAudio,
        Action onTogglePreset,
        Action onToggleJumpKick,
        Action? onRestartOrLobby,
        Action onExitToMenu,
        MenuState? navState = null,
        MenuNavInput nav = default,
        bool showFocus = false)
    {
        bool isOnline = screen is AppScreen.HostMatch or AppScreen.ClientMatch;
        int maxIdx = onRestartOrLobby != null ? 5 : 4;
        if (navState != null)
        {
            if (nav.Up) navState.PauseNavIndex = (navState.PauseNavIndex + maxIdx) % (maxIdx + 1);
            if (nav.Down) navState.PauseNavIndex = (navState.PauseNavIndex + 1) % (maxIdx + 1);
            navState.PauseNavIndex = Math.Clamp(navState.PauseNavIndex, 0, maxIdx);
        }
        int pSel = navState?.PauseNavIndex ?? 0;
        if (nav.Cancel) { PlayClick(true); onResume(); return; }

        Raylib.DrawRectangle(0, 0, sw, sh, new Color(8, 10, 14, 175));

        int pw = 430;
        int ph = onRestartOrLobby != null ? 368 : 316;
        int px = (sw - pw) / 2;
        int py = (sh - ph) / 2;

        Raylib.DrawRectangle(px, py, pw, ph, PanelBg);
        Raylib.DrawRectangleLinesEx(new Rectangle(px, py, pw, ph), 2f, AccentGold);

        string title = isOnline ? "MENU DA PARTIDA" : "PAUSADO";
        int tw = UiText.Measure(title, 26);
        UiText.Draw(title, px + (pw - tw) / 2, py + 18, 26, AccentGold);

        if (isOnline)
        {
            const string note = "Partida multiplayer continua rodando ao fundo";
            int nw = UiText.Measure(note, 12);
            UiText.Draw(note, px + (pw - nw) / 2, py + 48, 12, AccentCyan);
        }

        int bx = px + 28;
        int bw = pw - 56;
        int y = py + (isOnline ? 72 : 62);

        if (DrawButton(new Rectangle(bx, y, bw, 40), "CONTINUAR (ESC)", primary: true, fontSize: 16, focused: showFocus && pSel == 0) || (nav.Confirm && pSel == 0))
        {
            PlayClick();
            onResume();
        }
        y += 50;

        // Volume row
        int volPct = (int)Math.Round(masterVolume * 100f);
        if (showFocus && pSel == 1) Raylib.DrawRectangle(bx - 4, y - 2, bw + 8, 38, new Color(36, 46, 62, 160));
        UiText.Draw($"Áudio: {(muted ? "MUDO" : $"{volPct}%")}", bx, y + 9, 15, Color.White);
        if (DrawButton(new Rectangle(bx + 150, y, 52, 34), "-", fontSize: 18) || (pSel == 1 && nav.Left))
            onChangeAudio(Math.Clamp(masterVolume - 0.1f, 0f, 1f), false);
        if (DrawButton(new Rectangle(bx + 210, y, 52, 34), "+", fontSize: 18) || (pSel == 1 && nav.Right))
            onChangeAudio(Math.Clamp(masterVolume + 0.1f, 0f, 1f), false);
        if (DrawButton(new Rectangle(bx + 270, y, bw - 270, 34), muted ? "SOM" : "MUDO", danger: muted, fontSize: 14) || (pSel == 1 && nav.Confirm))
            onChangeAudio(masterVolume, !muted);
        y += 46;

        string presetLabel = activePreset == ControlPreset.ClassicFlash ? "Controles: CLÁSSICO FLASH" : "Controles: MODERNO WASD";
        if (DrawButton(new Rectangle(bx, y, bw, 36), presetLabel, fontSize: 15, focused: showFocus && pSel == 2) || (pSel == 2 && (nav.Confirm || nav.Left || nav.Right)))
        {
            PlayClick();
            onTogglePreset();
        }
        y += 44;

        string kickLabel = jumpKickMode == JumpKickMode.RemakeEnhanced ? "Voadora: REMAKE (Recuo)" : "Voadora: FLASH CLÁSSICO";
        if (DrawButton(new Rectangle(bx, y, bw, 36), kickLabel, fontSize: 15, focused: showFocus && pSel == 3) || (pSel == 3 && (nav.Confirm || nav.Left || nav.Right)))
        {
            PlayClick();
            onToggleJumpKick();
        }
        y += 48;

        int exitIdx = 4;
        if (onRestartOrLobby != null)
        {
            exitIdx = 5;
            string midLabel = screen == AppScreen.HostMatch ? "VOLTAR AO LOBBY (Todos)" : "REINICIAR PARTIDA";
            if (DrawButton(new Rectangle(bx, y, bw, 38), midLabel, fontSize: 15, focused: showFocus && pSel == 4) || (pSel == 4 && nav.Confirm))
            {
                PlayClick();
                onRestartOrLobby();
            }
            y += 48;
        }

        string exitLabel = screen == AppScreen.HostMatch
            ? "ENCERRAR SALA (MENU)"
            : screen == AppScreen.ClientMatch
                ? "DESCONECTAR (MENU)"
                : "SAIR PARA MENU PRINCIPAL";
        if (DrawButton(new Rectangle(bx, y, bw, 38), exitLabel, danger: true, fontSize: 15, focused: showFocus && pSel == exitIdx) || (pSel == exitIdx && nav.Confirm))
        {
            PlayClick(true);
            onExitToMenu();
        }
    }

    private static void DrawStatusBanner(MenuState st, int sw, int sh)
    {
        if (st.StatusBannerTimer <= 0 || string.IsNullOrWhiteSpace(st.StatusBanner)) return;
        int tw = UiText.Measure(st.StatusBanner, 15);
        int x = (sw - tw) / 2;
        int y = sh - 52;
        Color bg = st.StatusBannerIsInfo ? new Color(26, 98, 62, 240) : new Color(130, 42, 38, 240);
        Color border = st.StatusBannerIsInfo ? AccentGreen : AccentGold;
        Raylib.DrawRectangle(x - 16, y - 6, tw + 32, 30, bg);
        Raylib.DrawRectangleLines(x - 16, y - 6, tw + 32, 30, border);
        UiText.Draw(st.StatusBanner, x, y, 15, Color.White);
    }
}
