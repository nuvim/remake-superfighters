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
    CharacterCustomizer,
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
/// Modernized 2011 Noir Arcade Menu, Multiplayer Lobby, and In-Match Pause Drawer:
/// - Iconic left-docked noir vertical rail floating over the live AI demo skirmish (StartMenuGame)
/// - Authentic distressed pixel SUPERFIGHTERS logo (images/3.png) + hybrid bold arcade / clean Latin-1 typography
/// - Chamfered 2011 portrait tiles (mirroring images/2141.png) rendering live animated fighter sprites
/// - Full mouse, keyboard, and multi-gamepad navigation across every screen.
/// </summary>
public sealed partial class MenuSystem
{
    public const string DisplayVersion = "v0.6.2";

    // Authentic 2011 Noir Arcade color tokens
    private static readonly Color BgDark = new(6, 7, 10, 255);
    private static readonly Color PanelBg = new(10, 12, 17, 232);
    private static readonly Color PanelBorder = new(78, 86, 100, 255);
    private static readonly Color SteelBright = new(142, 150, 166, 255);
    private static readonly Color ChalkWhite = new(244, 244, 240, 255);
    private static readonly Color MutedSteel = new(152, 160, 174, 255);
    private static readonly Color AccentGold = new(245, 186, 48, 255);   // Muzzle-flash amber
    private static readonly Color AccentCyan = new(136, 206, 242, 255);  // Crisp steel-ice for IPs & section labels
    private static readonly Color AccentGreen = new(54, 201, 100, 255);  // Classic green EXIT portal sign
    private static readonly Color AccentRed = new(226, 38, 18, 255);     // Classic vermilion barrel / portrait tile

    private static readonly string[] MainMenuDescriptions =
    {
        "Até 4 jogadores no mesmo PC (teclado + controles) ou contra a nova IA PathGrid.",
        "Crie uma sala autoritativa 24 Hz via LAN, Radmin VPN ou IP direto com até 8 lutadores.",
        "Conecte em salas detectadas automaticamente na LAN / Radmin VPN ou por IP:Porta.",
        "Arena livre para testar todas as 18 armas, barris explosivos e caixas (TAB / B / C).",
        "Crie novos lutadores (cores SFD, mix de poses Johnny/Boris e editor .SVG — 0 PNGs!).",
        "Configure teclado, gamepad, vibração XInput, testador ao vivo, áudio, demo e mods.",
        "Encerrar o jogo e gerar automaticamente o relatório telemetria_ultima_sessao.txt."
    };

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

    public int ComputeMainRailWidth(int screenWidth) => Math.Clamp((int)(screenWidth * 0.30f), 288, 360);

    public string GetCharName(int idx) =>
        _content.Characters.TryGetValue(idx, out var c) ? c.Name : $"Fighter {idx}";

    public int CycleCharacter(int currentId, int delta)
    {
        int[] ids = _content.GetSortedCharacterIds();
        if (ids.Length == 0) return Math.Clamp(currentId, 1, 8);
        int pos = Array.IndexOf(ids, currentId);
        if (pos < 0) pos = 0;
        pos = (pos + delta % ids.Length + ids.Length) % ids.Length;
        return ids[pos];
    }

    private string GetCharacterPositionTag(int currentId)
    {
        int[] ids = _content.GetSortedCharacterIds();
        int pos = Array.IndexOf(ids, currentId);
        return pos >= 0 ? $"{pos + 1}/{ids.Length}" : $"{currentId}/{ids.Length}";
    }

    private string CycleMap(string current, int delta)
    {
        if (_mapIds.Length <= 1) return _mapIds[0];
        int idx = Array.FindIndex(_mapIds, m => m.Equals(current, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        idx = (idx + delta + _mapIds.Length) % _mapIds.Length;
        return _mapIds[idx];
    }

    private string CycleMapWithRandom(string current, int delta)
    {
        if (_mapIds.Length <= 1) return _mapIds[0];
        var options = new List<string>(_mapIds) { "random" };
        int idx = options.FindIndex(m => m.Equals(current, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = 0;
        return options[(idx + delta + options.Count) % options.Count];
    }

    private string GetMapDisplayName(string mapId)
    {
        if (string.Equals(mapId, "random", StringComparison.OrdinalIgnoreCase))
            return "ALEATÓRIO";
        if (_content.Maps.TryGetValue(mapId, out var md) && !string.IsNullOrWhiteSpace(md.MapName))
            return md.MapName.ToUpperInvariant();
        return mapId.ToUpperInvariant();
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

    /// <summary>
    /// Crisp pixel-chamfered Noir Arcade button with top 1px bevel highlight and muzzle-amber focus border.
    /// </summary>
    public static bool DrawButton(Rectangle rect, string label, bool primary = false, bool danger = false, int fontSize = 16, bool focused = false)
    {
        var mouse = Raylib.GetMousePosition();
        bool hovered = Raylib.CheckCollisionPointRec(mouse, rect);
        bool clicked = hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool lit = hovered || focused;

        Color fill = danger
            ? (lit ? new Color(186, 36, 22, 248) : new Color(122, 24, 18, 238))
            : primary
                ? (lit ? new Color(40, 152, 76, 248) : new Color(26, 108, 54, 238))
                : (lit ? new Color(40, 46, 58, 248) : new Color(20, 24, 32, 238));

        Color border = lit
            ? AccentGold
            : (danger ? AccentRed : (primary ? AccentGreen : PanelBorder));

        int x = (int)rect.X, y = (int)rect.Y, w = (int)rect.Width, h = (int)rect.Height;
        Raylib.DrawRectangle(x + 1, y, w - 2, h, fill);
        Raylib.DrawRectangle(x, y + 1, w, h - 2, fill);
        Raylib.DrawLine(x + 2, y + 1, x + w - 2, y + 1, new Color(255, 255, 255, lit ? 55 : 22));
        Raylib.DrawRectangleLinesEx(rect, focused ? 2.2f : (hovered ? 1.6f : 1.0f), border);

        if (lit)
        {
            Raylib.DrawRectangle(x + 1, y + 1, 2, 2, AccentGold);
            Raylib.DrawRectangle(x + w - 3, y + h - 3, 2, 2, AccentGold);
        }

        string display = focused ? $"> {label} <" : label;
        int tw = UiText.Measure(display, fontSize);
        while (tw > rect.Width - 10 && fontSize > 10)
        {
            fontSize -= 1;
            tw = UiText.Measure(display, fontSize);
        }
        int tx = (int)(rect.X + (rect.Width - tw) * 0.5f);
        int ty = (int)(rect.Y + (rect.Height - fontSize) * 0.5f);
        UiText.Draw(display, tx + 1, ty + 1, fontSize, new Color(0, 0, 0, 145));
        UiText.Draw(display, tx, ty, fontSize, ChalkWhite);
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
            value = value[..^1];
    }

    public void DrawHeader(int sw, string subtitle) =>
        DrawNoirHeader(null, sw, subtitle);

    // =========================================================================
    //  1. MAIN MENU — Iconic 2011 Left-Docked Noir Rail over Live Bot Battle
    // =========================================================================
    public void DrawMainMenu(
        MenuState st,
        int sw,
        int sh,
        Action onLocal,
        Action onSandbox,
        Action onHost,
        Action onJoin,
        Action onControls,
        Action onExit,
        MenuNavInput nav = default,
        int connectedGamepads = 0,
        GamepadBrand activeBrand = GamepadBrand.Xbox,
        bool showFocus = false,
        bool hasLiveBackdrop = false,
        string? demoMapLabel = null,
        string? demoModeLabel = null,
        Action? onNextDemoArena = null,
        bool muted = false,
        Action? onToggleMute = null,
        Action? onCustomizer = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int railW = ComputeMainRailWidth(sw);
        int slide = -GetSlideOffsetPx(26);
        int railTop = HeaderHeight;
        int railH = sh - HeaderHeight - FooterHeight;

        // Left-docked Noir Vertical Rail (echoing Flash Shape 1995, full height & modern alpha)
        Raylib.DrawRectangle(slide, railTop, railW, railH, new Color(6, 8, 11, 232));
        Raylib.DrawLine(slide + railW - 1, railTop, slide + railW - 1, railTop + railH, new Color(84, 92, 108, 220));
        Raylib.DrawLine(slide + railW - 4, railTop, slide + railW - 4, railTop + railH, new Color(255, 255, 255, 16));

        var itemList = new List<(string Title, string Tag, bool Primary, bool Danger, Action Handler, int DescIdx)>
        {
            ("JOGAR LOCAL", "1-4P / BOTS", true, false, onLocal, 0),
            ("CRIAR SALA", "HOST", false, false, onHost, 1),
            ("ENTRAR NA SALA", "LAN / IP", false, false, onJoin, 2),
            ("PRÁTICA / SANDBOX", "ARMAS", false, false, onSandbox, 3),
        };
        if (onCustomizer != null)
            itemList.Add(("CRIAR LUTADOR", "SFD / .SVG", false, false, onCustomizer, 4));
        itemList.Add(("CONTROLES & MODS", "PAD / SOM", false, false, onControls, 5));
        itemList.Add(("SAIR", "ESC", false, true, onExit, 6));
        int itemCount = itemList.Count;

        // Keyboard / Gamepad navigation
        if (!st.EditingName)
        {
            if (nav.Up || Raylib.IsKeyPressed(KeyboardKey.Up))
            {
                st.SelectedMenuIndex = (st.SelectedMenuIndex + itemCount - 1) % itemCount;
                PlayClick();
            }
            if (nav.Down || Raylib.IsKeyPressed(KeyboardKey.Down))
            {
                st.SelectedMenuIndex = (st.SelectedMenuIndex + 1) % itemCount;
                PlayClick();
            }
        }
        int sel = Math.Clamp(st.SelectedMenuIndex, 0, itemCount - 1);

        int itemH = itemCount >= 7 ? (railH >= 540 ? 45 : 40) : (railH >= 520 ? 50 : 44);
        int itemGap = itemCount >= 7 ? (railH >= 540 ? 6 : 4) : (railH >= 520 ? 8 : 5);
        int blockH = itemCount * itemH + (itemCount - 1) * itemGap;
        int startY = railTop + Math.Max(22, (railH - blockH - 84) / 2);

        // Mouse hover smoothly guides selection marker
        var mouse = Raylib.GetMousePosition();
        for (int i = 0; i < itemCount; i++)
        {
            var probe = new Rectangle(slide, startY + i * (itemH + itemGap), railW - 2, itemH);
            if (Raylib.CheckCollisionPointRec(mouse, probe))
                st.SelectedMenuIndex = sel = i;
        }

        // Smooth interpolated retro marker_0..6 (Flash Sprite_2011 throwback!)
        float targetMarkerY = startY + sel * (itemH + itemGap) + itemH * 0.5f;
        if (_railMarkerY < 0f) _railMarkerY = targetMarkerY;
        else _railMarkerY += (targetMarkerY - _railMarkerY) * MathF.Min(1f, 0.28f);

        // Active crimson edge bar & pulsing gold chevron
        float pulse = MathF.Sin((float)(_uiTime * 7.5)) * 2.2f;
        bool isExitSel = itemList[sel].Danger;
        Color markCol = isExitSel ? AccentRed : AccentGold;
        Raylib.DrawRectangle(slide, (int)(_railMarkerY - itemH * 0.42f), 4, (int)(itemH * 0.84f), AccentRed);
        Raylib.DrawRectangle(slide + railW - 3, (int)(_railMarkerY - 12), 3, 24, markCol);
        var chevA = new System.Numerics.Vector2(slide + 14 + pulse, _railMarkerY - 6);
        var chevB = new System.Numerics.Vector2(slide + 23 + pulse, _railMarkerY);
        var chevC = new System.Numerics.Vector2(slide + 14 + pulse, _railMarkerY + 6);
        Raylib.DrawTriangle(chevA, chevC, chevB, markCol);

        // Small section label above rail items
        UiText.Draw("MENU PRINCIPAL", slide + 24, startY - 22, 11, MutedSteel);
        Raylib.DrawLine(slide + 24, startY - 6, slide + railW - 22, startY - 6, new Color(72, 80, 96, 160));

        bool confirm = !st.EditingName && (nav.Confirm || Raylib.IsKeyPressed(KeyboardKey.Enter));
        for (int i = 0; i < itemCount; i++)
        {
            var r = new Rectangle(slide, startY + i * (itemH + itemGap), railW - 2, itemH);
            var it = itemList[i];
            if (DrawRailItem(r, it.Title, it.Tag, sel == i, danger: it.Danger, primary: it.Primary) || (confirm && sel == i))
            {
                PlayClick(it.Danger);
                it.Handler();
            }
        }

        // Crisp 2-line context description card anchored at bottom of left rail
        int descY = railTop + railH - 76;
        if (descY > startY + blockH + 10)
        {
            Raylib.DrawLine(slide + 20, descY - 8, slide + railW - 20, descY - 8, new Color(64, 72, 86, 180));
            DrawWrappedText(MainMenuDescriptions[itemList[sel].DescIdx], slide + 22, descY, railW - 42, 12, MutedSteel);
        }

        // Hotkeys 1..6 & R (switch live background arena)
        if (!st.EditingName)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.One)) { PlayClick(); onLocal(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Two)) { PlayClick(); onHost(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Three)) { PlayClick(); onJoin(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Four)) { PlayClick(); onSandbox(); }
            else if (onCustomizer != null && Raylib.IsKeyPressed(KeyboardKey.Five)) { PlayClick(); onCustomizer(); }
            else if (Raylib.IsKeyPressed(onCustomizer != null ? KeyboardKey.Six : KeyboardKey.Five)) { PlayClick(); onControls(); }
            else if (onNextDemoArena != null && Raylib.IsKeyPressed(KeyboardKey.R))
            {
                PlayClick();
                onNextDemoArena();
            }
        }

        // Floating live-demo corner badge over the bottom-right of the active battle stage
        if (hasLiveBackdrop && !string.IsNullOrWhiteSpace(demoMapLabel) && sw - railW >= 260)
        {
            string liveText = string.IsNullOrWhiteSpace(demoModeLabel)
                ? $"AO VIVO  •  {demoMapLabel}"
                : $"AO VIVO  •  {demoMapLabel}  •  {demoModeLabel}";
            int ltw = UiText.Measure(liveText, 11);
            int btnW = onNextDemoArena != null ? 86 : 0;
            int chipW = ltw + 32 + (btnW > 0 ? btnW + 8 : 0);
            int chipX = sw - chipW - 14;
            int chipY = sh - FooterHeight - 36;

            Raylib.DrawRectangle(chipX, chipY, chipW, 26, new Color(6, 8, 12, 210));
            Raylib.DrawRectangleLines(chipX, chipY, chipW, 26, new Color(84, 92, 108, 195));

            bool dotOn = ((int)(_uiTime * 2.2) % 2) == 0;
            Raylib.DrawCircle(chipX + 12, chipY + 13, 3.6f, dotOn ? AccentRed : new Color(130, 28, 18, 220));
            UiText.Draw(liveText, chipX + 22, chipY + 7, 11, ChalkWhite);

            if (onNextDemoArena != null)
            {
                var swRect = new Rectangle(chipX + ltw + 30, chipY + 3, btnW, 20);
                if (DrawButton(swRect, "[R] ARENA", fontSize: 10))
                {
                    PlayClick();
                    onNextDemoArena();
                }
            }
        }

        DrawNoirHeader(st, sw, "2011 CLASSIC REMAKE", connectedGamepads, activeBrand, muted, onToggleMute, allowEditName: true);
        DrawNoirFooter(sw, sh,
            connectedGamepads > 0
                ? $"Stick/D-Pad Navegar  •  {GamepadMath.GetGlyph(activeBrand, "South")} Confirmar  •  [R] Trocar Arena Demo"
                : "Setas/Mouse Navegar  •  ENTER Confirmar  •  1-5 Atalhos  •  R Trocar Arena",
            connectedGamepads, activeBrand);
        DrawStatusBanner(st, sw, sh);
    }

    // =========================================================================
    //  2. LOCAL SETUP (1–4P / vs BOTS) — Live 2011 Animated Fighter Portraits!
    // =========================================================================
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
        Action? onToggleMute = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int padCount = inputMgr?.ConnectedGamepads.Count ?? 0;
        var brand = inputMgr?.LastActiveBrand ?? GamepadBrand.Xbox;

        st.LocalHumanCount = Math.Clamp(st.LocalHumanCount, 1, 4);
        int maxExtraBots = Math.Max(0, 8 - Math.Max(2, st.LocalHumanCount));
        st.LocalExtraBots = Math.Clamp(st.LocalExtraBots, 0, maxExtraBots);

        // Gamepad row navigation (0=Map, 1=Humans, 2=P1 char, 3=ExtraBots, 4=BotDiff, 5=Rounds, 6=Loadout, 7=Start)
        if (nav.Up) st.LocalNavIndex = (st.LocalNavIndex + 7) % 8;
        if (nav.Down) st.LocalNavIndex = (st.LocalNavIndex + 1) % 8;
        int rowSel = Math.Clamp(st.LocalNavIndex, 0, 7);
        bool showFocus = inputMgr?.LastInputWasGamepad == true;

        int slide = GetSlideOffsetPx(18);
        int availH = sh - HeaderHeight - FooterHeight;
        int pw = Math.Min(sw - 32, 960);
        int ph = Math.Min(availH - 18, 520);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(8, (availH - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 232);

        int pad = 20;
        int rightW = Math.Clamp((int)(pw * 0.40f), 290, 368);
        int leftW = pw - pad * 3 - rightW;
        int lx = px + pad;
        int rx = lx + leftW + pad;
        int topY = py + 16;

        // ---- LEFT COLUMN: Humans + Animated Chamfered 2011 Portrait Cards ----
        UiText.DrawTitle("LUTADORES", lx, topY, 17, ChalkWhite);
        int totalFighters = Math.Max(2, st.LocalHumanCount) + st.LocalExtraBots;
        string countBadge = $"TOTAL {totalFighters}/8";
        int cbw = UiText.Measure(countBadge, 11) + 12;
        Raylib.DrawRectangle(lx + leftW - cbw, topY + 2, cbw, 18, new Color(28, 34, 44, 240));
        Raylib.DrawRectangleLines(lx + leftW - cbw, topY + 2, cbw, 18, PanelBorder);
        UiText.Draw(countBadge, lx + leftW - cbw + 6, topY + 5, 11, AccentGold);
        Raylib.DrawLine(lx, topY + 25, lx + leftW, topY + 25, new Color(72, 80, 96, 175));

        int ly = topY + 34;
        if (showFocus && rowSel == 1)
            Raylib.DrawRectangle(lx - 4, ly - 3, leftW + 8, 36, new Color(245, 186, 48, 28));
        string humanDesc = st.LocalHumanCount switch
        {
            1 => "1P  •  Solo vs Bot",
            2 => "2P  •  Mesmo PC",
            3 => "3P  •  Tecl. + Controles",
            _ => "4P  •  Couch Multiplayer"
        };
        UiText.Draw("Humanos:", lx, ly + 7, 14, MutedSteel);
        UiText.DrawTitle(humanDesc, lx + 78, ly + 6, 15, ChalkWhite, shadow: false);
        if (DrawButton(new Rectangle(lx + leftW - 86, ly, 38, 30), "-", fontSize: 16) || (rowSel == 1 && nav.Left))
        {
            PlayClick();
            st.LocalHumanCount = Math.Max(1, st.LocalHumanCount - 1);
        }
        if (DrawButton(new Rectangle(lx + leftW - 42, ly, 38, 30), "+", fontSize: 16) || (rowSel == 1 && nav.Right))
        {
            PlayClick();
            st.LocalHumanCount = Math.Min(4, st.LocalHumanCount + 1);
        }
        ly += 38;

        if (inputMgr != null && st.LocalHumanCount >= 2 && padCount > 0)
        {
            string padAssign = inputMgr.SharePad0WithP1 ? "Pad #1 → P1" : "Pad #1 → P2 (1 Tecl. + 1 Pad)";
            if (DrawButton(new Rectangle(lx, ly, 248, 24), padAssign, primary: !inputMgr.SharePad0WithP1, fontSize: 11))
            {
                PlayClick();
                inputMgr.SharePad0WithP1 = !inputMgr.SharePad0WithP1;
            }
            UiText.Draw($"{padCount} controle(s) conectado(s)", lx + 258, ly + 5, 11, AccentGreen);
            ly += 31;
        }
        else
        {
            ly += 6;
        }

        // 2x2 Animated Character Portrait Cards (mirroring Flash Sprite_2145 + images/2141.png!)
        bool isFfa = st.LocalHumanCount > 2 || st.LocalExtraBots > 0;
        int cardGap = 12;
        int cardW = (leftW - cardGap) / 2;
        int cardH = ph >= 490 ? 112 : 96;

        if (showFocus && rowSel == 2)
        {
            if (nav.Left) { PlayClick(); st.Player1Char = CycleCharacter(st.Player1Char, -1); TriggerPortraitPose(0); }
            if (nav.Right) { PlayClick(); st.Player1Char = CycleCharacter(st.Player1Char, +1); TriggerPortraitPose(0); }
        }

        int p1c = st.Player1Char;
        string p1Sub = classicFlashControls ? "Setas + N / M" : "WASD + F / G";
        if (DrawPortraitPickerCard(lx, ly, cardW, cardH, "PLAYER 1", p1Sub, ref p1c, isFfa ? 0 : 1, poseSlot: 0, focused: showFocus && rowSel == 2, isBot: false))
            TriggerPortraitPose(0);
        st.Player1Char = p1c;

        int p2c = st.Player2Char;
        bool p2IsBot = st.LocalHumanCount == 1;
        string p2Title = p2IsBot ? "BOT 1" : "PLAYER 2";
        string p2Sub = p2IsBot ? $"IA {st.BotDifficulty.ToDisplayLabel()}" : (classicFlashControls ? "WASD + 1 / 2" : "Setas + Num");
        if (DrawPortraitPickerCard(lx + cardW + cardGap, ly, cardW, cardH, p2Title, p2Sub, ref p2c, isFfa ? 0 : 2, poseSlot: 1, focused: false, isBot: p2IsBot))
            TriggerPortraitPose(1);
        st.Player2Char = p2c;

        int row2Y = ly + cardH + cardGap;
        if (st.LocalHumanCount >= 3)
        {
            int p3c = st.Player3Char;
            int pad3 = inputMgr?.GetAssignedGamepadIndex(2) ?? 2;
            if (DrawPortraitPickerCard(lx, row2Y, cardW, cardH, "PLAYER 3", $"Gamepad #{pad3 + 1}", ref p3c, 0, poseSlot: 2, focused: false, isBot: false))
                TriggerPortraitPose(2);
            st.Player3Char = p3c;
        }
        else
        {
            DrawEmptySlotCard(lx, row2Y, cardW, cardH, "SLOT 3", "Aumente Humanos p/ 3P\nou adicione Bots Extras");
        }

        if (st.LocalHumanCount >= 4)
        {
            int p4c = st.Player4Char;
            int pad4 = inputMgr?.GetAssignedGamepadIndex(3) ?? 3;
            if (DrawPortraitPickerCard(lx + cardW + cardGap, row2Y, cardW, cardH, "PLAYER 4", $"Gamepad #{pad4 + 1}", ref p4c, 0, poseSlot: 3, focused: false, isBot: false))
                TriggerPortraitPose(3);
            st.Player4Char = p4c;
        }
        else
        {
            DrawEmptySlotCard(lx + cardW + cardGap, row2Y, cardW, cardH, "SLOT 4", "Suporta até 4 humanos\nno mesmo computador");
        }

        // Mini preview bar of Extra Bots at bottom of left column
        int extraPreviewY = row2Y + cardH + 14;
        if (extraPreviewY + 34 < py + ph - 62)
        {
            if (st.LocalExtraBots > 0)
            {
                UiText.Draw($"Bots Extras ({st.LocalExtraBots}x {st.BotDifficulty.ToDisplayLabel()}):", lx, extraPreviewY + 9, 12, MutedSteel);
                int bx0 = lx + 178;
                for (int b = 0; b < st.LocalExtraBots && bx0 + 28 <= lx + leftW; b++)
                {
                    int[] roster = _content.GetSortedCharacterIds();
                int bChar = roster[(Math.Abs(st.Player2Char) + (st.LocalHumanCount == 1 ? b + 1 : b)) % roster.Length];
                    DrawFighterPortraitTile(bx0, extraPreviewY, 28, bChar, team: 0);
                    bx0 += 33;
                }
            }
            else
            {
                UiText.Draw(isFfa ? "Modo: Todos contra Todos (FFA)" : "Modo: Duelo 1 vs 1 (Time 1 vs Time 2)", lx, extraPreviewY + 8, 12, MutedSteel);
            }
        }

        // ---- RIGHT COLUMN: Map Carousel Preview + Match Rules ----
        UiText.DrawTitle("ARENA & REGRAS", rx, topY, 17, ChalkWhite);
        Raylib.DrawLine(rx, topY + 25, rx + rightW, topY + 25, new Color(72, 80, 96, 175));

        int mapH = ph >= 490 ? 156 : 126;
        var mapRect = new Rectangle(rx, topY + 34, rightW, mapH);
        if (showFocus && rowSel == 0)
            Raylib.DrawRectangleLinesEx(new Rectangle(mapRect.X - 3, mapRect.Y - 3, mapRect.Width + 6, mapRect.Height + 6), 2f, AccentGold);

        DrawMapPreviewCard(st.SelectedMapId, mapRect);

        // Dark overlay ribbon at bottom of map card with map name & < > carousel buttons
        int ribH = 34;
        int ribY = (int)(mapRect.Y + mapRect.Height - ribH);
        Raylib.DrawRectangle((int)mapRect.X + 2, ribY, (int)mapRect.Width - 4, ribH - 2, new Color(5, 6, 9, 222));
        Raylib.DrawLine((int)mapRect.X + 2, ribY, (int)(mapRect.X + mapRect.Width - 2), ribY, new Color(255, 255, 255, 35));

        string mapLabel = GetMapDisplayName(st.SelectedMapId);
        int mlw = UiText.MeasureTitle(mapLabel, 15);
        UiText.DrawTitle(mapLabel, (int)(mapRect.X + (mapRect.Width - mlw) * 0.5f), ribY + 8, 15,
            st.SelectedMapId.Equals("random", StringComparison.OrdinalIgnoreCase) ? AccentGold : ChalkWhite);

        if (_mapIds.Length > 1)
        {
            if (DrawButton(new Rectangle(mapRect.X + 6, ribY + 4, 34, 24), "<", fontSize: 14) || (rowSel == 0 && nav.Left))
            {
                PlayClick();
                st.SelectedMapId = CycleMapWithRandom(st.SelectedMapId, -1);
            }
            if (DrawButton(new Rectangle(mapRect.X + mapRect.Width - 40, ribY + 4, 34, 24), ">", fontSize: 14) || (rowSel == 0 && nav.Right))
            {
                PlayClick();
                st.SelectedMapId = CycleMapWithRandom(st.SelectedMapId, 1);
            }
        }

        // Top-left map counter chip
        int curMapIdx = st.SelectedMapId.Equals("random", StringComparison.OrdinalIgnoreCase)
            ? _mapIds.Length + 1
            : Math.Max(1, Array.FindIndex(_mapIds, m => m.Equals(st.SelectedMapId, StringComparison.OrdinalIgnoreCase)) + 1);
        string chipTxt = $"{curMapIdx}/{_mapIds.Length + (_mapIds.Length > 1 ? 1 : 0)}";
        Raylib.DrawRectangle((int)mapRect.X + 6, (int)mapRect.Y + 6, 36, 17, new Color(5, 6, 9, 210));
        UiText.Draw(chipTxt, (int)mapRect.X + 12, (int)mapRect.Y + 9, 10, AccentGold);

        // Match rule rows
        int ry = (int)(mapRect.Y + mapRect.Height) + 14;
        int rowStep = ph >= 490 ? 40 : 35;

        // Extra bots
        if (showFocus && rowSel == 3) Raylib.DrawRectangle(rx - 4, ry - 2, rightW + 8, 34, new Color(245, 186, 48, 28));
        UiText.Draw($"Bots Extras:  {st.LocalExtraBots}", rx, ry + 7, 14, ChalkWhite);
        if (DrawButton(new Rectangle(rx + rightW - 86, ry, 38, 29), "-", fontSize: 15) || (rowSel == 3 && nav.Left)) { PlayClick(); st.LocalExtraBots = Math.Max(0, st.LocalExtraBots - 1); }
        if (DrawButton(new Rectangle(rx + rightW - 42, ry, 38, 29), "+", fontSize: 15) || (rowSel == 3 && nav.Right)) { PlayClick(); st.LocalExtraBots = Math.Min(maxExtraBots, st.LocalExtraBots + 1); }
        ry += rowStep;

        // Bot difficulty
        if (showFocus && rowSel == 4) Raylib.DrawRectangle(rx - 4, ry - 2, rightW + 8, 34, new Color(245, 186, 48, 28));
        UiText.Draw("Dificuldade IA:", rx, ry + 7, 14, ChalkWhite);
        if (DrawButton(new Rectangle(rx + rightW - 154, ry, 150, 29), st.BotDifficulty.ToDisplayLabel(), primary: st.BotDifficulty >= BotDifficultyPreset.Hard, fontSize: 12) || (rowSel == 4 && (nav.Right || nav.Confirm)))
        {
            PlayClick();
            st.BotDifficulty = (BotDifficultyPreset)(((int)st.BotDifficulty + 1) % 4);
        }
        else if (rowSel == 4 && nav.Left)
        {
            PlayClick();
            st.BotDifficulty = (BotDifficultyPreset)(((int)st.BotDifficulty + 3) % 4);
        }
        ry += rowStep;

        // Rounds to win
        if (showFocus && rowSel == 5) Raylib.DrawRectangle(rx - 4, ry - 2, rightW + 8, 34, new Color(245, 186, 48, 28));
        UiText.Draw($"Rounds (FT):  {st.RoundsToWin}", rx, ry + 7, 14, ChalkWhite);
        if (DrawButton(new Rectangle(rx + rightW - 86, ry, 38, 29), "-", fontSize: 15) || (rowSel == 5 && nav.Left)) { PlayClick(); st.RoundsToWin = Math.Max(1, st.RoundsToWin - 1); }
        if (DrawButton(new Rectangle(rx + rightW - 42, ry, 38, 29), "+", fontSize: 15) || (rowSel == 5 && nav.Right)) { PlayClick(); st.RoundsToWin = Math.Min(15, st.RoundsToWin + 1); }
        ry += rowStep;

        // Starter loadout toggle
        if (showFocus && rowSel == 6) Raylib.DrawRectangle(rx - 4, ry - 2, rightW + 8, 34, new Color(245, 186, 48, 28));
        UiText.Draw("Equip. inicial:", rx, ry + 7, 14, ChalkWhite);
        string loadoutTxt = st.GiveDefaultStartLoadout ? "PISTOLA + 3 GRAN." : "SEM ARMAS";
        if (DrawButton(new Rectangle(rx + rightW - 154, ry, 150, 29), loadoutTxt, primary: st.GiveDefaultStartLoadout, fontSize: 11) || (rowSel == 6 && (nav.Left || nav.Right || nav.Confirm)))
        {
            PlayClick();
            st.GiveDefaultStartLoadout = !st.GiveDefaultStartLoadout;
        }

        // ---- BOTTOM ACTION BAR ----
        int botY = py + ph - 54;
        Raylib.DrawLine(px + 16, botY - 9, px + pw - 16, botY - 9, new Color(64, 72, 86, 175));
        int actW = Math.Min(360, (pw - 56) / 2);
        bool startTrigger = Raylib.IsKeyPressed(KeyboardKey.Enter) || (nav.Confirm && rowSel == 7) || nav.Pause;
        if (DrawButton(new Rectangle(px + 20, botY, actW, 40), "INICIAR PARTIDA", primary: true, fontSize: 16, focused: showFocus && rowSel == 7) || startTrigger)
        {
            PlayClick();
            onStartLocal();
        }
        if (DrawButton(new Rectangle(px + pw - actW - 20, botY, actW, 40), "VOLTAR (ESC)", fontSize: 15) || Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
        {
            PlayClick(true);
            onBack();
        }

        DrawNoirHeader(st, sw, "PARTIDA LOCAL (1-4P / BOTS)", padCount, brand, muted, onToggleMute);
        DrawNoirFooter(sw, sh, "Dica: clique em < > nos retratos para ver os lutadores em ação  •  ENTER Iniciar  •  ESC Voltar", padCount, brand);
        DrawStatusBanner(st, sw, sh);
    }

    private bool DrawPortraitPickerCard(
        int x, int y, int w, int h,
        string slotLabel, string subHint,
        ref int charIdx, int team, int poseSlot, bool focused, bool isBot)
    {
        bool changed = false;
        Color bg = focused ? new Color(24, 28, 38, 245) : new Color(14, 17, 23, 238);
        Raylib.DrawRectangle(x, y, w, h, bg);
        Raylib.DrawRectangleLinesEx(new Rectangle(x, y, w, h), focused ? 2f : 1f, focused ? AccentGold : PanelBorder);
        Raylib.DrawRectangle(x, y, 3, h, isBot ? AccentCyan : GetTeamTileColor(team));

        int pSize = Math.Clamp(h - 20, 52, 74);
        int px = x + 11;
        int py = y + (h - pSize) / 2;
        DrawFighterPortraitTile(px, py, pSize, charIdx, team, poseSlot, highlighted: focused);

        int tx = px + pSize + 11;
        int tw = w - (tx - x) - 10;
        UiText.Draw(slotLabel, tx, y + 10, 11, isBot ? AccentCyan : AccentGold);
        string name = GetCharName(charIdx).ToUpperInvariant();
        UiText.DrawTitle(name, tx, y + 25, h >= 105 ? 17 : 15, ChalkWhite, shadow: false);
        UiText.Draw(subHint, tx, y + (h >= 105 ? 47 : 43), 11, MutedSteel);

        int btnY = y + h - 32;
        int btnW = Math.Clamp((tw - 6) / 2, 28, 44);
        if (DrawButton(new Rectangle(tx, btnY, btnW, 24), "<", fontSize: 13))
        {
            PlayClick();
            charIdx = CycleCharacter(charIdx, -1);
            changed = true;
        }
        if (DrawButton(new Rectangle(tx + btnW + 6, btnY, btnW, 24), ">", fontSize: 13))
        {
            PlayClick();
            charIdx = CycleCharacter(charIdx, +1);
            changed = true;
        }
        UiText.Draw(GetCharacterPositionTag(charIdx), tx + btnW * 2 + 12, btnY + 6, 10, MutedSteel);
        return changed;
    }

    private static void DrawEmptySlotCard(int x, int y, int w, int h, string title, string note)
    {
        Raylib.DrawRectangle(x, y, w, h, new Color(10, 12, 16, 155));
        Raylib.DrawRectangleLines(x, y, w, h, new Color(48, 54, 66, 150));
        UiText.Draw(title, x + 14, y + 14, 11, new Color(96, 104, 118, 210));
        int ly = y + 36;
        foreach (string line in note.Split('\n'))
        {
            UiText.Draw(line, x + 14, ly, 11, new Color(110, 118, 132, 185));
            ly += 16;
        }
    }

    // =========================================================================
    //  3. JOIN BROWSER (LAN / Radmin VPN / Direct IP)
    // =========================================================================
    public void DrawJoinBrowser(
        MenuState st,
        int sw,
        int sh,
        List<DiscoveredRoom> rooms,
        Action<string, int> onConnect,
        Action onBack,
        Action<string>? onError = null,
        MenuNavInput nav = default,
        bool showFocus = false,
        bool hasLiveBackdrop = false,
        int connectedGamepads = 0,
        GamepadBrand activeBrand = GamepadBrand.Xbox,
        bool muted = false,
        Action? onToggleMute = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int slide = GetSlideOffsetPx(18);
        int pw = Math.Min(sw - 36, 820);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + 22;

        // Discovered LAN / Radmin rooms panel
        DrawNoirPanel(px, py, pw, 278, topRedAccent: true, bgAlpha: 232);
        UiText.DrawTitle("SALAS DETECTADAS AUTOMATICAMENTE", px + 18, py + 13, 15, ChalkWhite);
        UiText.Draw($"LAN / Radmin VPN  •  UDP {NetConfig.DefaultDiscoveryPort}", px + 305, py + 15, 12, AccentCyan);
        Raylib.DrawLine(px + 14, py + 37, px + pw - 14, py + 37, new Color(72, 80, 96, 175));

        const int pageSize = 5;
        int totalPages = Math.Max(1, (rooms.Count + pageSize - 1) / pageSize);
        st.RoomBrowserPage = Math.Clamp(st.RoomBrowserPage, 0, totalPages - 1);

        if (totalPages > 1)
        {
            if (nav.Left || nav.PrevTab) st.RoomBrowserPage = Math.Max(0, st.RoomBrowserPage - 1);
            if (nav.Right || nav.NextTab) st.RoomBrowserPage = Math.Min(totalPages - 1, st.RoomBrowserPage + 1);

            UiText.Draw($"Pág {st.RoomBrowserPage + 1}/{totalPages}", px + pw - 156, py + 14, 12, MutedSteel);
            if (DrawButton(new Rectangle(px + pw - 92, py + 8, 34, 24), "<", fontSize: 13))
                st.RoomBrowserPage = Math.Max(0, st.RoomBrowserPage - 1);
            if (DrawButton(new Rectangle(px + pw - 52, py + 8, 34, 24), ">", fontSize: 13))
                st.RoomBrowserPage = Math.Min(totalPages - 1, st.RoomBrowserPage + 1);
        }

        int pageStart = st.RoomBrowserPage * pageSize;
        int pageCount = Math.Max(0, Math.Min(rooms.Count, pageStart + pageSize) - pageStart);
        int totalNavSlots = pageCount + 1;
        if (nav.Up) st.JoinNavIndex = (st.JoinNavIndex - 1 + totalNavSlots) % totalNavSlots;
        if (nav.Down) st.JoinNavIndex = (st.JoinNavIndex + 1) % totalNavSlots;
        st.JoinNavIndex = Math.Clamp(st.JoinNavIndex, 0, totalNavSlots - 1);

        if (rooms.Count == 0)
        {
            string dots = new string('.', ((int)(_uiTime * 2.5) % 3) + 1);
            UiText.Draw($"Procurando salas abertas na LAN e no Radmin VPN{dots}", px + 22, py + 68, 16, ChalkWhite);
            UiText.Draw("Dica: Se o amigo estiver no Radmin VPN, a sala aparece aqui ou conecte pelo IP 26.x.x.x abaixo.", px + 22, py + 100, 13, MutedSteel);
            UiText.Draw("Servidor dedicado: Superfighters.Server.exe --port 7777 --map random --bots 2", px + 22, py + 126, 12, new Color(115, 125, 142, 230));
        }
        else
        {
            int ry = py + 46;
            int end = Math.Min(rooms.Count, pageStart + pageSize);
            for (int i = pageStart; i < end; i++)
            {
                var r = rooms[i];
                int rowIdx = i - pageStart;
                bool isFocused = showFocus && st.JoinNavIndex == rowIdx;
                string statusTag = r.InMatch ? "[EM JOGO - ESPECTADOR]" : "[LOBBY]";
                string line = $"{r.RoomName}   |   {r.HostIp}:{r.GamePort}   |   {r.MapId.ToUpperInvariant()}   |   {r.PlayerCount}/{r.MaxPlayers}   {statusTag}";
                if (DrawButton(new Rectangle(px + 16, ry, pw - 32, 38), line, primary: !r.InMatch, fontSize: 14, focused: isFocused) ||
                    (st.JoinNavIndex == rowIdx && nav.Confirm && !st.EditingIp))
                {
                    PlayClick();
                    onConnect(r.HostIp, r.GamePort);
                }
                ry += 44;
            }
        }

        // Direct IP / Hostname : Port section
        int dy = py + 294;
        DrawNoirPanel(px, dy, pw, 132, bgAlpha: 232);
        UiText.DrawTitle("CONEXÃO DIRETA POR IP OU HOSTNAME", px + 18, dy + 13, 15, AccentGold);
        UiText.Draw("Radmin VPN / LAN / DNS / Internet", px + 318, dy + 15, 12, MutedSteel);

        int ipW = pw - 404;
        var ipRect = new Rectangle(px + 18, dy + 44, ipW, 38);
        bool clickedIp = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), ipRect) && Raylib.IsMouseButtonPressed(MouseButton.Left);
        if (clickedIp) st.EditingIp = true;
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingIp = false;
        if (st.EditingIp)
        {
            string s = st.DirectIpInput;
            HandleTextInput(ref s, 64, hostCharsOnly: true);
            st.DirectIpInput = s;
        }
        Raylib.DrawRectangleRec(ipRect, new Color(14, 17, 24, 255));
        Raylib.DrawRectangleLinesEx(ipRect, st.EditingIp ? 2f : 1.2f, st.EditingIp ? AccentGold : PanelBorder);
        string shownIp = st.DirectIpInput.Length > 34 ? st.DirectIpInput[^34..] : st.DirectIpInput;
        UiText.Draw(shownIp + (st.EditingIp ? "_" : ""), (int)ipRect.X + 12, (int)ipRect.Y + 10, 16, ChalkWhite);

        bool connectFocused = showFocus && st.JoinNavIndex == pageCount;
        if (DrawButton(new Rectangle(px + 30 + ipW, dy + 44, 186, 38), "CONECTAR", primary: true, fontSize: 15, focused: connectFocused) ||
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
                    onError?.Invoke("Porta inválida! Use um número entre 1 e 65535 (padrão: 7777).");
                }
            }
            if (valid && !string.IsNullOrWhiteSpace(host))
            {
                PlayClick();
                onConnect(host, port);
            }
            else if (valid)
            {
                onError?.Invoke("Digite um endereço IP ou hostname válido (ex: 26.10.20.30:7777 ou localhost).");
            }
        }

        if (DrawButton(new Rectangle(px + pw - 178, dy + 44, 160, 38), "VOLTAR (ESC)", fontSize: 14) ||
            Raylib.IsKeyPressed(KeyboardKey.Escape) || (nav.Cancel && !st.EditingIp))
        {
            PlayClick(true);
            onBack();
        }

        UiText.Draw($"Porta padrão: {NetConfig.DefaultGamePort}  •  Aceita IP, IP:Porta ou Hostname (ex: 26.10.20.30:7777)  •  Compatível com v0.6.x (Protocolo v{SnapshotSerializer.ProtocolVersion})", px + 18, dy + 98, 12, MutedSteel);

        DrawNoirHeader(st, sw, "ENTRAR NA SALA • LAN / RADMIN VPN", connectedGamepads, activeBrand, muted, onToggleMute);
        DrawNoirFooter(sw, sh, "Clique em uma sala ou digite IP:Porta  •  ENTER Conectar  •  ESC Voltar", connectedGamepads, activeBrand);
        DrawStatusBanner(st, sw, sh);
    }

    // =========================================================================
    //  4. MULTIPLAYER LOBBY — Live Mini Fighter Portraits + Map Thumbnail!
    // =========================================================================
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
        double connectingElapsedSec = 0,
        bool hasLiveBackdrop = false,
        int connectedGamepads = 0,
        GamepadBrand activeBrand = GamepadBrand.Xbox,
        bool muted = false,
        Action? onToggleMute = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        string headerSub = isHost ? "LOBBY DO HOST • SERVIDOR AUTORITATIVO 24 Hz" : "LOBBY MULTIPLAYER";

        if (!isHost && isConnecting)
        {
            int cw = 540, ch = 196;
            int cardX = (sw - cw) / 2, cardY = (sh - ch) / 2;
            DrawNoirPanel(cardX, cardY, cw, ch, borderOverride: AccentGold, topRedAccent: true, bgAlpha: 242);
            string dots = new string('.', ((int)(connectingElapsedSec * 3) % 3) + 1);
            string msg = $"CONECTANDO A {connectingEndpoint ?? "SERVIDOR"}{dots}";
            int mw = UiText.MeasureTitle(msg, 18);
            UiText.DrawTitle(msg, cardX + (cw - mw) / 2, cardY + 42, 18, ChalkWhite);
            string sub = $"Tempo: {connectingElapsedSec:F1}s / 6.0s  •  Verificando Protocolo v{SnapshotSerializer.ProtocolVersion} e ContentHash...";
            int subW = UiText.Measure(sub, 12);
            UiText.Draw(sub, cardX + (cw - subW) / 2, cardY + 84, 12, MutedSteel);
            if (DrawButton(new Rectangle(cardX + (cw - 210) / 2, cardY + 126, 210, 40), "CANCELAR (ESC)", danger: true) ||
                Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
            {
                PlayClick(true);
                onLeave();
            }
            DrawNoirHeader(st, sw, headerSub, connectedGamepads, activeBrand, muted, onToggleMute);
            DrawNoirFooter(sw, sh, "Aguardando resposta do servidor...", connectedGamepads, activeBrand);
            DrawStatusBanner(st, sw, sh);
            return;
        }

        int slide = GetSlideOffsetPx(18);
        int availH = sh - HeaderHeight - FooterHeight;
        int pw = Math.Min(sw - 32, 920);
        int topH = 104;
        int listH = Math.Min(276, Math.Max(238, availH - topH - 96));
        int totalH = topH + 10 + listH + 12 + 52;
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(8, (availH - totalH) / 2);

        // ---- TOP ROOM CONFIG PANEL (w/ live mini map preview!) ----
        DrawNoirPanel(px, py, pw, topH, topRedAccent: true, bgAlpha: 234);

        // Compact map preview thumbnail on far left
        var thumbRect = new Rectangle(px + 12, py + 12, 118, topH - 22);
        DrawMapPreviewCard(lobby.MapId, thumbRect);
        int infoX = px + 144;

        if (isHost)
        {
            UiText.Draw("Sala:", infoX, py + 16, 13, MutedSteel);
            var rnRect = new Rectangle(infoX + 38, py + 10, 215, 28);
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
            Raylib.DrawRectangleRec(rnRect, new Color(14, 17, 24, 255));
            Raylib.DrawRectangleLinesEx(rnRect, st.EditingRoomName ? 1.8f : 1f, st.EditingRoomName ? AccentGold : PanelBorder);
            UiText.Draw(st.RoomName + (st.EditingRoomName ? "_" : ""), (int)rnRect.X + 7, (int)rnRect.Y + 6, 14, AccentGold);

            // Map selector
            int mapX = infoX + 266;
            string mapLabel = GetMapDisplayName(lobby.MapId);
            UiText.DrawTitle(mapLabel, mapX, py + 15, 14, lobby.MapId.Equals("random", StringComparison.OrdinalIgnoreCase) ? AccentGold : ChalkWhite, shadow: false);
            if (_mapIds.Length > 1 && onChangeMap != null)
            {
                if (DrawButton(new Rectangle(px + pw - 236, py + 10, 28, 28), "<", fontSize: 13)) { PlayClick(); onChangeMap(CycleMapWithRandom(lobby.MapId, -1)); }
                if (DrawButton(new Rectangle(px + pw - 204, py + 10, 28, 28), ">", fontSize: 13)) { PlayClick(); onChangeMap(CycleMapWithRandom(lobby.MapId, 1)); }
            }

            // Rounds selector
            UiText.DrawTitle($"FT {lobby.RoundsToWin}", px + pw - 160, py + 15, 15, AccentGold, shadow: false);
            if (onChangeRounds != null)
            {
                if (DrawButton(new Rectangle(px + pw - 96, py + 10, 36, 28), "-", fontSize: 15)) { PlayClick(); onChangeRounds(Math.Max(1, lobby.RoundsToWin - 1)); }
                if (DrawButton(new Rectangle(px + pw - 54, py + 10, 36, 28), "+", fontSize: 15)) { PlayClick(); onChangeRounds(Math.Min(15, lobby.RoundsToWin + 1)); }
            }

            Raylib.DrawLine(infoX, py + 45, px + pw - 14, py + 45, new Color(64, 72, 86, 160));

            // Cached LAN / Radmin VPN IPs
            var ips = GetCachedLocalIps();
            string primaryCopyIp = ips.Count > 0
                ? $"{(ips.FirstOrDefault(a => a.IsRadminVpn) ?? ips[0]).IpAddress}:{hostPort}"
                : $"127.0.0.1:{hostPort}";
            string ipLine = ips.Count > 0
                ? string.Join("  |  ", ips.Take(2).Select(a => $"{(a.IsRadminVpn ? "[RADMIN]" : "[LAN]")} {a.IpAddress}:{hostPort}"))
                : (_ipLookupCompletedOnce ? $"127.0.0.1:{hostPort}" : "Detectando IPs locais / Radmin VPN...");
            UiText.Draw("Compartilhar IP (descoberta LAN/Radmin ativa):", infoX, py + 52, 11, MutedSteel);
            UiText.Draw(ipLine, infoX, py + 70, 13, AccentCyan);

            if (onToggleStartLoadout != null)
            {
                string startLbl = lobby.GiveDefaultStartLoadout ? "INÍCIO: PISTOLA+3GR" : "INÍCIO: SEM ARMAS";
                if (DrawButton(new Rectangle(px + pw - 322, py + 58, 174, 32), startLbl, primary: lobby.GiveDefaultStartLoadout, fontSize: 11))
                {
                    PlayClick();
                    onToggleStartLoadout(!lobby.GiveDefaultStartLoadout);
                }
            }

            if (DrawButton(new Rectangle(px + pw - 140, py + 58, 122, 32), "COPIAR IP", fontSize: 13))
            {
                PlayClick();
                Raylib.SetClipboardText(primaryCopyIp);
                onCopyIp?.Invoke(primaryCopyIp);
            }
        }
        else
        {
            string startInfo = lobby.GiveDefaultStartLoadout ? "Pistola + 3 Gran." : "Sem Armas";
            UiText.DrawTitle(lobby.RoomName.ToUpperInvariant(), infoX, py + 16, 19, AccentGold);
            UiText.Draw($"Mapa: {GetMapDisplayName(lobby.MapId)}   •   FT {lobby.RoundsToWin}   •   Início: {startInfo}   •   IA: {lobby.BotDifficulty.ToDisplayLabel()}",
                infoX, py + 44, 13, ChalkWhite);
            UiText.Draw("Escolha seu lutador e time abaixo (Solo ou Time 1–4) e clique em MARCAR PRONTO.", infoX, py + 68, 12, AccentCyan);
        }

        // ---- 8-SLOT FIGHTER ROSTER WITH LIVE MINI ANIMATED PORTRAITS! ----
        int ly = py + topH + 10;
        DrawNoirPanel(px, ly, pw, listH, bgAlpha: 230);
        UiText.DrawTitle($"LUTADORES NA SALA  ({lobby.Players.Count}/{NetConfig.MaxPlayers})", px + 16, ly + 11, 14, ChalkWhite);

        if (isHost && onAddBot != null && onRemoveBot != null)
        {
            bool canAdd = lobby.Players.Count < NetConfig.MaxPlayers;
            bool hasBots = lobby.Players.Any(p => p.IsBot);
            if (onChangeBotDifficulty != null)
            {
                string iaLbl = $"IA: {lobby.BotDifficulty.ToDisplayLabel()}";
                if (DrawButton(new Rectangle(px + pw - 356, ly + 6, 146, 26), iaLbl, primary: lobby.BotDifficulty >= BotDifficultyPreset.Hard, fontSize: 11))
                {
                    PlayClick();
                    onChangeBotDifficulty((BotDifficultyPreset)(((int)lobby.BotDifficulty + 1) % 4));
                }
            }
            if (canAdd && DrawButton(new Rectangle(px + pw - 202, ly + 6, 92, 26), "+ BOT", primary: true, fontSize: 12))
            {
                PlayClick();
                onAddBot();
            }
            if (hasBots && DrawButton(new Rectangle(px + pw - 104, ly + 6, 88, 26), "- BOT", danger: true, fontSize: 12))
            {
                PlayClick(true);
                onRemoveBot();
            }
        }
        Raylib.DrawLine(px + 14, ly + 37, px + pw - 14, ly + 37, new Color(64, 72, 86, 175));

        int rowH = Math.Clamp((listH - 46) / NetConfig.MaxPlayers, 24, 29);
        int rowY = ly + 42;
        for (int i = 0; i < lobby.Players.Count && i < NetConfig.MaxPlayers; i++)
        {
            var p = lobby.Players[i];
            bool isMe = p.PlayerId == myPlayerId;
            Color rowBg = isMe
                ? new Color(34, 42, 56, 240)
                : (p.IsBot ? new Color(16, 24, 24, 220) : new Color(14, 17, 23, 220));
            Raylib.DrawRectangle(px + 14, rowY, pw - 28, rowH - 2, rowBg);
            if (isMe)
                Raylib.DrawRectangle(px + 14, rowY, 3, rowH - 2, AccentGold);

            // Live animated mini chamfered portrait tile (color-coded by team!)
            int miniSize = rowH - 4;
            DrawFighterPortraitTile(px + 22, rowY + 1, miniSize, p.CharacterIndex, p.Team, poseSlot: isMe ? 8 : -1, highlighted: isMe);

            string role = p.IsHost ? "[HOST]" : p.IsBot ? "[BOT]" : $"#{p.PlayerId}";
            Color nameCol = isMe ? AccentGold : (p.IsBot ? new Color(148, 232, 192, 255) : ChalkWhite);
            int textY = rowY + (rowH - 15) / 2;
            UiText.Draw($"{role} {p.Name}", px + 32 + miniSize, textY, 13, nameCol);
            UiText.Draw(GetCharName(p.CharacterIndex).ToUpperInvariant(), px + 320, textY, 12, AccentCyan);

            // Team pill
            string teamStr = p.Team == 0 ? "SOLO" : $"TIME {p.Team}";
            Color tCol = GetTeamTileColor(p.Team);
            Raylib.DrawRectangle(px + 485, rowY + 3, 66, rowH - 8, new Color((byte)(tCol.R / 2), (byte)(tCol.G / 2), (byte)(tCol.B / 2), (byte)210));
            Raylib.DrawRectangleLines(px + 485, rowY + 3, 66, rowH - 8, tCol);
            int tsw = UiText.Measure(teamStr, 10);
            UiText.Draw(teamStr, px + 485 + (66 - tsw) / 2, rowY + (rowH - 12) / 2, 10, ChalkWhite);

            UiText.Draw(p.IsBot ? "PathGrid IA" : $"{p.PingMs} ms", px + 590, textY, 12, MutedSteel);
            UiText.DrawTitle(p.Ready ? "PRONTO" : "AGUARDANDO", px + pw - 132, textY, 12, p.Ready ? AccentGreen : AccentGold, shadow: false);
            rowY += rowH;
        }

        // ---- BOTTOM PERSONAL FIGHTER BAR (w/ enlarged animated portrait!) ----
        int cy = ly + listH + 12;
        LobbyPlayerInfo? me = null;
        for (int i = 0; i < lobby.Players.Count; i++)
            if (lobby.Players[i].PlayerId == myPlayerId) { me = lobby.Players[i]; break; }

        int curChar = me?.CharacterIndex ?? st.Player1Char;
        int curTeam = me?.Team ?? st.LocalTeam;
        bool curReady = me?.Ready ?? false;

        DrawNoirPanel(px - 6, cy - 8, pw + 12, 62, topRedAccent: false, bgAlpha: 238);
        DrawFighterPortraitTile(px + 2, cy - 2, 50, curChar, curTeam, poseSlot: 8, highlighted: true);

        if (DrawButton(new Rectangle(px + 58, cy + 2, 38, 42), "<") || (!st.EditingRoomName && (nav.PrevTab || nav.Left)))
        {
            PlayClick();
            TriggerPortraitPose(8);
            onUpdateMySlot(CycleCharacter(curChar, -1), curTeam, curReady);
        }
        Raylib.DrawRectangle(px + 100, cy + 2, 146, 42, new Color(10, 12, 17, 250));
        Raylib.DrawRectangleLines(px + 100, cy + 2, 146, 42, PanelBorder);
        UiText.Draw("SEU LUTADOR", px + 110, cy + 8, 10, MutedSteel);
        UiText.DrawTitle(GetCharName(curChar).ToUpperInvariant(), px + 110, cy + 22, 15, ChalkWhite, shadow: false);
        if (DrawButton(new Rectangle(px + 250, cy + 2, 38, 42), ">") || (!st.EditingRoomName && (nav.NextTab || nav.Right)))
        {
            PlayClick();
            TriggerPortraitPose(8);
            onUpdateMySlot(CycleCharacter(curChar, +1), curTeam, curReady);
        }

        string teamLabel = curTeam == 0 ? "Time: SOLO" : $"Time: {curTeam}";
        if (DrawButton(new Rectangle(px + 300, cy + 2, 128, 42), teamLabel, fontSize: 14) || (!st.EditingRoomName && nav.ActionY))
        {
            PlayClick();
            onUpdateMySlot(curChar, (curTeam + 1) % 5, curReady);
        }

        int rightBtnStart = px + 442;
        int leaveW = 148;
        int mainBtnW = Math.Max(180, pw - (rightBtnStart - px) - leaveW - 12);

        if (isHost && onStartMatch != null)
        {
            if (!st.EditingRoomName && nav.ActionX && onAddBot != null) { PlayClick(); onAddBot(); }
            bool enterPressed = !st.EditingRoomName && (Raylib.IsKeyPressed(KeyboardKey.Enter) || nav.Confirm || nav.Pause);
            if (DrawButton(new Rectangle(rightBtnStart, cy + 2, mainBtnW, 42), "INICIAR PARTIDA", primary: lobby.Players.Count >= 2, fontSize: 16) || enterPressed)
            {
                PlayClick();
                onStartMatch();
            }
            if (lobby.Players.Count < 2)
                UiText.Draw("Adicione 1 amigo ou clique em [+ BOT] acima!", rightBtnStart, cy + 47, 11, AccentGold);
        }
        else
        {
            if (DrawButton(new Rectangle(rightBtnStart, cy + 2, mainBtnW, 42), curReady ? "PRONTO (OK)" : "MARCAR PRONTO", primary: !curReady, fontSize: 15) || (!st.EditingRoomName && nav.Confirm))
            {
                PlayClick();
                if (!curReady) TriggerPortraitPose(8);
                onUpdateMySlot(curChar, curTeam, !curReady);
            }
        }

        if (DrawButton(new Rectangle(px + pw - leaveW, cy + 2, leaveW, 42), "SAIR", danger: true, fontSize: 15) ||
            (!st.EditingRoomName && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
        {
            PlayClick(true);
            onLeave();
        }

        DrawNoirHeader(st, sw, headerSub, connectedGamepads, activeBrand, muted, onToggleMute);
        DrawNoirFooter(sw, sh,
            isHost
                ? "LB/RB Personagem  •  Y Time  •  X +Bot  •  ENTER/[A] Iniciar  •  ESC Sair"
                : "LB/RB Personagem  •  Y Time  •  [A] Pronto  •  ESC Sair",
            connectedGamepads, activeBrand);
        DrawStatusBanner(st, sw, sh);
    }

    // =========================================================================
    //  5. CONTROLS, GAMEPAD, AUDIO, DEMO & MODS
    // =========================================================================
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
        MenuNavInput nav = default,
        bool hasLiveBackdrop = false,
        bool enableMenuDemo = true,
        Action<bool>? onToggleMenuDemo = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int padCount = inputMgr?.ConnectedGamepads.Count ?? 0;
        var brand = inputMgr?.LastActiveBrand ?? GamepadBrand.Xbox;

        if (string.IsNullOrEmpty(st.RemappingGamepadAction))
        {
            if (nav.PrevTab) { PlayClick(); st.ControlsTab = 0; }
            if (nav.NextTab) { PlayClick(); st.ControlsTab = 1; }
        }

        int slide = GetSlideOffsetPx(18);
        int availH = sh - HeaderHeight - FooterHeight;
        int pw = Math.Min(sw - 32, 896);
        int ph = Math.Min(availH - 14, 566);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(6, (availH - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 238);

        int halfTab = (pw - 52) / 2;
        if (DrawButton(new Rectangle(px + 18, py + 12, halfTab, 32), "TECLADO, ÁUDIO, DEMO & MODS", primary: st.ControlsTab == 0, fontSize: 13))
        {
            PlayClick();
            st.ControlsTab = 0;
            st.RemappingGamepadAction = null;
        }
        if (DrawButton(new Rectangle(px + 34 + halfTab, py + 12, halfTab, 32), $"CONTROLES / GAMEPAD ({padCount} ativo)", primary: st.ControlsTab == 1, fontSize: 13))
        {
            PlayClick();
            st.ControlsTab = 1;
        }

        if (st.ControlsTab == 1 && inputMgr != null)
        {
            DrawGamepadTab(st, px, py, pw, ph, inputMgr, onTestRumble);
            bool backAllowed = string.IsNullOrEmpty(st.RemappingGamepadAction);
            if (DrawButton(new Rectangle((sw - 220) / 2, py + ph - 48, 220, 38), "VOLTAR (ESC)", fontSize: 14) ||
                (backAllowed && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
            {
                st.RemappingGamepadAction = null;
                PlayClick(true);
                onBack();
            }
            DrawNoirHeader(st, sw, "CONTROLES & GAMEPAD", padCount, brand, muted);
            DrawNoirFooter(sw, sh, "LB/RB Alternar Aba  •  Clique numa ação para remapear  •  ESC Voltar", padCount, brand);
            DrawStatusBanner(st, sw, sh);
            return;
        }

        int y = py + 54;
        int rightCol = px + 400;
        int btnHalf = Math.Min(220, (pw - 432) / 2);

        UiText.Draw("Preset de Controles (keybindings.json):", px + 22, y + 6, 14, AccentCyan);
        bool isClassic = activePreset == ControlPreset.ClassicFlash;
        if (DrawButton(new Rectangle(rightCol, y, btnHalf, 29), isClassic ? "[ATIVO] CLÁSSICO FLASH" : "CLÁSSICO FLASH", primary: isClassic, fontSize: 12))
        {
            PlayClick();
            onSelectPreset(ControlPreset.ClassicFlash);
        }
        if (DrawButton(new Rectangle(rightCol + btnHalf + 10, y, btnHalf, 29), !isClassic ? "[ATIVO] MODERNO WASD" : "MODERNO WASD", primary: !isClassic, fontSize: 12))
        {
            PlayClick();
            onSelectPreset(ControlPreset.ModernWasd);
        }
        y += 35;

        UiText.Draw("Mecânica da Voadora (Jump-Kick):", px + 22, y + 6, 14, AccentCyan);
        bool isRemakeKick = jumpKickMode == JumpKickMode.RemakeEnhanced;
        if (DrawButton(new Rectangle(rightCol, y, btnHalf, 29), isRemakeKick ? "[ATIVO] REMAKE (Recuo)" : "REMAKE (Recuo)", primary: isRemakeKick, fontSize: 12))
        {
            PlayClick();
            onSelectJumpKickMode(JumpKickMode.RemakeEnhanced);
        }
        if (DrawButton(new Rectangle(rightCol + btnHalf + 10, y, btnHalf, 29), !isRemakeKick ? "[ATIVO] FLASH CLÁSSICO" : "FLASH CLÁSSICO", primary: !isRemakeKick, fontSize: 12))
        {
            PlayClick();
            onSelectJumpKickMode(JumpKickMode.ClassicFlash);
        }
        y += 35;

        if (onChangeAudio != null)
        {
            int volPct = (int)Math.Round(masterVolume * 100f);
            UiText.Draw($"Volume Geral:  {(muted ? "MUDO" : $"{volPct}%")}", px + 22, y + 6, 14, AccentCyan);
            if (DrawButton(new Rectangle(rightCol, y, 50, 29), "-10", fontSize: 13))
                onChangeAudio(Math.Clamp(masterVolume - 0.1f, 0f, 1f), false);
            if (DrawButton(new Rectangle(rightCol + 56, y, 50, 29), "+10", fontSize: 13))
                onChangeAudio(Math.Clamp(masterVolume + 0.1f, 0f, 1f), false);
            if (DrawButton(new Rectangle(rightCol + 114, y, 106, 29), muted ? "ATIVAR SOM" : "MUTAR", danger: muted, fontSize: 12))
                onChangeAudio(masterVolume, !muted);
        }

        if (onToggleMenuDemo != null)
        {
            int dx = onChangeAudio != null ? rightCol + 230 : rightCol;
            int dw = Math.Max(180, px + pw - 22 - dx);
            string demoTxt = enableMenuDemo ? "DEMO MENU: AO VIVO" : "DEMO MENU: OFF";
            if (DrawButton(new Rectangle(dx, y, dw, 29), demoTxt, primary: enableMenuDemo, fontSize: 11))
            {
                PlayClick();
                onToggleMenuDemo(!enableMenuDemo);
            }
        }
        y += 40;
        Raylib.DrawLine(px + 20, y - 6, px + pw - 20, y - 6, new Color(64, 72, 86, 165));

        if (isClassic)
        {
            UiText.DrawTitle("PLAYER 1 — CLÁSSICO FLASH (ORIGINAL / GAMEPAD 1)", px + 22, y, 14, AccentGold, shadow: false); y += 20;
            UiText.Draw("Mover: Setas Esq/Dir   •   Pular / Escada: Seta Cima   •   Agachar / Rolar / Mergulhar: Seta Baixo (2x desce)", px + 22, y, 13, ChalkWhite); y += 18;
            UiText.Draw("Correr (Sprint): Duplo toque Esq/Dir ou RShift   •   Mergulho (Dive): Correndo + Baixo", px + 22, y, 13, AccentGreen); y += 18;
            UiText.Draw("Melee / Chute / Defletir: N   •   Mirar/Atirar: M   •   Granada/Molotov: ,   •   Powerup: .   •   Pegar/Trocar: Baixo + N", px + 22, y, 13, ChalkWhite); y += 26;

            UiText.DrawTitle("PLAYER 2 — CLÁSSICO FLASH (LOCAL / GAMEPAD 2)", px + 22, y, 14, AccentGold, shadow: false); y += 20;
            UiText.Draw("Mover: A / D   •   Pular: W   •   Agachar/Rolar: S   •   Sprint: Duplo A/D ou LShift   •   Melee: 1   •   Atirar: 2   •   Gran: 3   •   Pow: 4", px + 22, y, 13, ChalkWhite); y += 26;
        }
        else
        {
            UiText.DrawTitle("PLAYER 1 — MODERNO WASD (TECLADO / GAMEPAD 1)", px + 22, y, 14, AccentGold, shadow: false); y += 20;
            UiText.Draw("Mover: A / D   •   Mirar / Escada: W / S   •   Pular: Espaço   •   Correr: LShift (ou duplo A/D)", px + 22, y, 13, ChalkWhite); y += 18;
            UiText.Draw("Agachar/Rolar/Mergulhar: S   •   Melee: F   •   Mirar/Atirar: G   •   Arremessar: H   •   Pegar: E   •   Largar: Q   •   Pow: R", px + 22, y, 13, ChalkWhite); y += 26;

            UiText.DrawTitle("PLAYER 2 — MODERNO (LOCAL / GAMEPAD 2)", px + 22, y, 14, AccentGold, shadow: false); y += 20;
            UiText.Draw("Mover: Setas   •   Pular: RShift/Enter   •   Correr: RCtrl   •   Melee: Num1   •   Atirar: Num2   •   Gran: Num3   •   Pegar: Num5", px + 22, y, 13, ChalkWhite); y += 26;
        }

        UiText.DrawTitle("ATALHOS DE DEBUG, IA & TELEMETRIA", px + 22, y, 14, AccentCyan, shadow: false); y += 20;
        UiText.Draw("F1: Hitboxes Box2D + FPS/Ping/Watchdog   •   F2: Câmera Mapa Inteiro   •   F3: Grafo PathGrid da IA   •   F9: Bug Marker", px + 22, y, 13, ChalkWhite); y += 26;

        UiText.DrawTitle($"MODS CARREGADOS ({_content.LoadedMods.Count})  —  mods/ & --export-sprites", px + 22, y, 14, AccentGold, shadow: false); y += 20;
        foreach (var mod in _content.LoadedMods.Take(3))
        {
            UiText.Draw($"•  {mod.Name} ({mod.Id} v{mod.Version}) — {mod.Author}", px + 28, y, 12, MutedSteel);
            y += 17;
        }
        UiText.Draw($"Arsenal: {_content.Weapons.Count} armas   •   Mapas: {string.Join(", ", _content.Maps.Keys)}   •   Personagens: {_content.Characters.Count}", px + 22, y + 6, 12, AccentCyan);

        if (DrawButton(new Rectangle((sw - 220) / 2, py + ph - 48, 220, 38), "VOLTAR (ESC)", fontSize: 14) ||
            Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)
        {
            PlayClick(true);
            onBack();
        }

        DrawNoirHeader(st, sw, "CONTROLES, ÁUDIO, DEMO & MODS", padCount, brand, muted);
        DrawNoirFooter(sw, sh, "LB/RB Alternar Aba  •  Configurações salvas em keybindings.json  •  ESC Voltar", padCount, brand);
        DrawStatusBanner(st, sw, sh);
    }

    // =========================================================================
    //  6. IN-MATCH PAUSE — Sleek Left-Docked 2011 Noir Drawer
    // =========================================================================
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
            if (nav.Up || Raylib.IsKeyPressed(KeyboardKey.Up))
                navState.PauseNavIndex = (navState.PauseNavIndex + maxIdx) % (maxIdx + 1);
            if (nav.Down || Raylib.IsKeyPressed(KeyboardKey.Down))
                navState.PauseNavIndex = (navState.PauseNavIndex + 1) % (maxIdx + 1);
            navState.PauseNavIndex = Math.Clamp(navState.PauseNavIndex, 0, maxIdx);
        }
        int pSel = navState?.PauseNavIndex ?? 0;
        if (nav.Cancel) { PlayClick(true); onResume(); return; }

        float t = EaseOutCubic(_pauseDrawerAnim <= 0 ? 1f : _pauseDrawerAnim);
        int drawerW = Math.Clamp((int)(sw * 0.34f), 320, 392);
        int dx = (int)MathF.Round((t - 1f) * 60f);

        // Smooth dim veil + lateral gradient behind drawer
        Raylib.DrawRectangle(0, 0, sw, sh, new Color((byte)6, (byte)7, (byte)10, (byte)(145 * t)));
        Raylib.DrawRectangleGradientH(dx + drawerW, 0, 140, sh, new Color(6, 7, 10, 170), new Color(6, 7, 10, 0));

        // Left-docked Noir Pause Drawer
        Raylib.DrawRectangle(dx, 0, drawerW, sh, new Color(6, 8, 12, 246));
        Raylib.DrawRectangle(dx + drawerW - 2, 0, 2, sh, AccentRed);
        Raylib.DrawLine(dx + drawerW - 5, 0, dx + drawerW - 5, sh, new Color(255, 255, 255, 28));

        // Mini logo stripe inside drawer header
        int bx = dx + 26;
        int bw = drawerW - 54;
        int y = 28;
        var logoTex = _renderer?.GetOrLoadUiTexture("images/3.png");
        if (logoTex.HasValue && logoTex.Value.Width > 0)
        {
            float lw = MathF.Min(185f, bw);
            float lh = lw * (logoTex.Value.Height / (float)logoTex.Value.Width);
            Raylib.DrawTexturePro(logoTex.Value,
                new Rectangle(0, 0, logoTex.Value.Width, logoTex.Value.Height),
                new Rectangle(bx, y, lw, lh),
                System.Numerics.Vector2.Zero, 0f, ChalkWhite);
            y += (int)lh + 14;
        }

        string title = isOnline ? "MENU DA PARTIDA" : "PAUSADO";
        Raylib.DrawRectangle(bx, y, 4, 24, AccentRed);
        UiText.DrawTitle(title, bx + 12, y + 1, 22, ChalkWhite);
        y += 30;

        if (isOnline)
        {
            UiText.Draw("Partida multiplayer continua ativa ao fundo.", bx, y, 12, AccentCyan);
            y += 20;
        }
        Raylib.DrawLine(bx, y + 4, bx + bw, y + 4, new Color(72, 80, 96, 185));
        y += 22;

        if (DrawButton(new Rectangle(bx, y, bw, 42), "CONTINUAR (ESC)", primary: true, fontSize: 15, focused: showFocus && pSel == 0) || (nav.Confirm && pSel == 0))
        {
            PlayClick();
            onResume();
        }
        y += 54;

        // Volume row
        int volPct = (int)Math.Round(masterVolume * 100f);
        if (showFocus && pSel == 1) Raylib.DrawRectangle(bx - 5, y - 3, bw + 10, 40, new Color(245, 186, 48, 28));
        UiText.Draw($"Áudio: {(muted ? "MUDO" : $"{volPct}%")}", bx, y + 9, 14, ChalkWhite);
        if (DrawButton(new Rectangle(bx + 114, y, 46, 34), "-", fontSize: 17) || (pSel == 1 && nav.Left))
            onChangeAudio(Math.Clamp(masterVolume - 0.1f, 0f, 1f), false);
        if (DrawButton(new Rectangle(bx + 166, y, 46, 34), "+", fontSize: 17) || (pSel == 1 && nav.Right))
            onChangeAudio(Math.Clamp(masterVolume + 0.1f, 0f, 1f), false);
        if (DrawButton(new Rectangle(bx + 218, y, bw - 218, 34), muted ? "SOM" : "MUDO", danger: muted, fontSize: 12) || (pSel == 1 && nav.Confirm))
            onChangeAudio(masterVolume, !muted);
        y += 48;

        string presetLabel = activePreset == ControlPreset.ClassicFlash ? "Controles: CLÁSSICO FLASH" : "Controles: MODERNO WASD";
        if (DrawButton(new Rectangle(bx, y, bw, 38), presetLabel, fontSize: 13, focused: showFocus && pSel == 2) || (pSel == 2 && (nav.Confirm || nav.Left || nav.Right)))
        {
            PlayClick();
            onTogglePreset();
        }
        y += 46;

        string kickLabel = jumpKickMode == JumpKickMode.RemakeEnhanced ? "Voadora: REMAKE (Recuo)" : "Voadora: FLASH CLÁSSICO";
        if (DrawButton(new Rectangle(bx, y, bw, 38), kickLabel, fontSize: 13, focused: showFocus && pSel == 3) || (pSel == 3 && (nav.Confirm || nav.Left || nav.Right)))
        {
            PlayClick();
            onToggleJumpKick();
        }
        y += 52;

        Raylib.DrawLine(bx, y - 10, bx + bw, y - 10, new Color(64, 72, 86, 160));

        int exitIdx = 4;
        if (onRestartOrLobby != null)
        {
            exitIdx = 5;
            string midLabel = screen == AppScreen.HostMatch ? "VOLTAR AO LOBBY (Todos)" : "REINICIAR PARTIDA";
            if (DrawButton(new Rectangle(bx, y, bw, 38), midLabel, fontSize: 13, focused: showFocus && pSel == 4) || (pSel == 4 && nav.Confirm))
            {
                PlayClick();
                onRestartOrLobby();
            }
            y += 46;
        }

        string exitLabel = screen == AppScreen.HostMatch
            ? "ENCERRAR SALA (MENU)"
            : screen == AppScreen.ClientMatch
                ? "DESCONECTAR (MENU)"
                : "SAIR PARA MENU PRINCIPAL";
        if (DrawButton(new Rectangle(bx, y, bw, 38), exitLabel, danger: true, fontSize: 13, focused: showFocus && pSel == exitIdx) || (pSel == exitIdx && nav.Confirm))
        {
            PlayClick(true);
            onExitToMenu();
        }

        // Quick hotkey legend pinned to bottom of pause drawer
        UiText.Draw("F1 Hitboxes  •  F2 Câmera  •  F3 IA  •  F9 Bug", bx, sh - 28, 11, MutedSteel);
    }

    private static void DrawStatusBanner(MenuState st, int sw, int sh)
    {
        if (st.StatusBannerTimer <= 0 || string.IsNullOrWhiteSpace(st.StatusBanner)) return;
        int tw = UiText.Measure(st.StatusBanner, 14);
        int x = (sw - tw) / 2;
        int y = sh - FooterHeight - 40;
        Color bg = st.StatusBannerIsInfo ? new Color(18, 72, 42, 242) : new Color(135, 28, 20, 242);
        Color border = st.StatusBannerIsInfo ? AccentGreen : AccentGold;
        Raylib.DrawRectangle(x - 16, y - 6, tw + 32, 28, bg);
        Raylib.DrawRectangleLines(x - 16, y - 6, tw + 32, 28, border);
        UiText.Draw(st.StatusBanner, x, y, 14, ChalkWhite);
    }

    private static void DrawWrappedText(string text, int x, int y, int maxWidth, int fontSize, Color color)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string line = string.Empty;
        int cy = y;
        foreach (string w in words)
        {
            string test = line.Length == 0 ? w : $"{line} {w}";
            if (UiText.Measure(test, fontSize) > maxWidth && line.Length > 0)
            {
                UiText.Draw(line, x, cy, fontSize, color);
                cy += fontSize + 4;
                line = w;
            }
            else
            {
                line = test;
            }
        }
        if (line.Length > 0)
            UiText.Draw(line, x, cy, fontSize, color);
    }
}
