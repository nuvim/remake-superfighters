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
    Records,
    LocalMatch,
    SandboxMatch,
    HostMatch,
    ClientMatch
}

public enum LocalSetupMode
{
    Versus = 0,
    Stage = 1,
    Survival = 2
}

public sealed class LocalFighterSlot
{
    public bool IsActive { get; set; }
    public bool IsBot { get; set; }
    /// <summary>0 = Random (? ALEATÓRIO), 1..255 = specific character ID.</summary>
    public int CharacterIndex { get; set; } = 1;
    /// <summary>0 = SOLO (FFA), 1..4 = Team 1..4.</summary>
    public int Team { get; set; }
    public BotDifficultyPreset Difficulty { get; set; } = BotDifficultyPreset.Normal;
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
    /// <summary>1..4 human players on the same PC (1 = Solo vs Bots, 2 = 1v1/Co-op, 3-4 = Couch Multiplayer with gamepads).</summary>
    public int LocalHumanCount { get; set; } = 2;
    public bool LocalVsBot
    {
        get => LocalHumanCount <= 1;
        set => LocalHumanCount = value ? 1 : Math.Max(2, LocalHumanCount);
    }
    public int LocalExtraBots { get; set; }
    public BotDifficultyPreset BotDifficulty { get; set; } = BotDifficultyPreset.Normal;
    public LocalSetupMode LocalMode { get; set; } = LocalSetupMode.Versus;
    public int SelectedStageNumber { get; set; } = 1;
    public HashSet<int> ClearedStages { get; } = new();
    public LocalFighterSlot[] LocalSlots { get; } = CreateDefaultLocalSlots();

    public static LocalFighterSlot[] CreateDefaultLocalSlots() => new[]
    {
        new LocalFighterSlot { IsActive = true, IsBot = false, CharacterIndex = 1, Team = 1, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = true, IsBot = false, CharacterIndex = 2, Team = 2, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = false, IsBot = true, CharacterIndex = 3, Team = 0, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = false, IsBot = true, CharacterIndex = 4, Team = 0, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = false, IsBot = true, CharacterIndex = 5, Team = 0, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = false, IsBot = true, CharacterIndex = 6, Team = 0, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = false, IsBot = true, CharacterIndex = 7, Team = 0, Difficulty = BotDifficultyPreset.Normal },
        new LocalFighterSlot { IsActive = false, IsBot = true, CharacterIndex = 8, Team = 0, Difficulty = BotDifficultyPreset.Normal }
    };

    /// <summary>
    /// Synchronizes slots 0..(LocalHumanCount-1) as active human fighters and remaining slots as bots/empty [+],
    /// keeping individual bot difficulty, team, and character customizations intact.
    /// </summary>
    public void SyncLocalSlotsWithHumanCount()
    {
        LocalHumanCount = Math.Clamp(LocalHumanCount, 1, 4);
        for (int i = 0; i < LocalSlots.Length; i++)
        {
            if (i < LocalHumanCount)
            {
                LocalSlots[i].IsActive = true;
                LocalSlots[i].IsBot = false;
            }
            else
            {
                LocalSlots[i].IsBot = true;
            }
        }

        // In 1P mode, guarantee at least 1 opponent bot active so the player can start immediately
        if (LocalHumanCount == 1 && CountActiveLocalSlots() < 2)
        {
            LocalSlots[1].IsActive = true;
            LocalSlots[1].IsBot = true;
            if (LocalSlots[1].Team == LocalSlots[0].Team && LocalSlots[0].Team != 0)
                LocalSlots[1].Team = LocalSlots[0].Team == 1 ? 2 : 1;
        }

        SyncLegacyPlayerChars();
    }

    public void SyncLegacyPlayerChars()
    {
        if (LocalSlots[0].CharacterIndex > 0) Player1Char = LocalSlots[0].CharacterIndex;
        if (LocalSlots[1].CharacterIndex > 0) Player2Char = LocalSlots[1].CharacterIndex;
        if (LocalSlots[2].CharacterIndex > 0) Player3Char = LocalSlots[2].CharacterIndex;
        if (LocalSlots[3].CharacterIndex > 0) Player4Char = LocalSlots[3].CharacterIndex;
    }

    public int CountActiveLocalSlots()
    {
        int count = 0;
        for (int i = 0; i < LocalSlots.Length; i++)
            if (LocalSlots[i].IsActive) count++;
        return count;
    }
    public string SelectedMapId { get; set; } = "storage";
    public int LocalTeam { get; set; }
    public int RoundsToWin { get; set; } = 5;
    public bool GiveDefaultStartLoadout { get; set; } = true;
    public int ControlsTab { get; set; } // 0 = Geral/Vídeo/Áudio, 1 = Teclado (P1 & P2), 2 = Controle / Gamepad
    public string? RemappingGamepadAction { get; set; }
    public int RemappingKeyboardSlot { get; set; } = -1;
    public string? RemappingKeyboardAction { get; set; }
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
    public const string DisplayVersion = "v1.0.0-rc1";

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
        "Modo VS clássico de 8 slots com bots individuais, times, 7 arenas e modo Sandbox.",
        "Campanha oficial de 12 fases em Co-op local (1-4P) até o Boss Funnyman.",
        "Modo Survival 1:1 Flash (1P Solo ou 2P Co-op): ondas infinitas, cronômetro e medalhas.",
        "15 lições interativas guiadas exibindo suas teclas configuradas ou controle SFD Pro.",
        "Jogue em LAN, Radmin VPN ou IP direto: crie sua sala (Host) ou entre em partidas abertas.",
        "Personalize lutadores (cores SFD, cosméticos e editor .SVG — 0 PNGs em disco).",
        "Configure vídeo (tela cheia/FPS), áudio, remapeamento livre de teclado (P1/P2), gamepad e mods.",
        "Veja seu progresso de Stage Mode, recordes de Survival 1P/2P e conquistas locais.",
        "Encerrar o jogo e salvar automaticamente a telemetria da sessão."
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
        _mapIds = content.Maps.Keys
            .Where(k => !k.Equals("tutorial", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (_mapIds.Length == 0) _mapIds = new[] { "storage" };
    }

    public int ComputeMainRailWidth(int screenWidth) => Math.Clamp((int)(screenWidth * 0.30f), 288, 360);

    public string GetCharName(int idx)
    {
        if (idx <= 0) return "ALEATÓRIO";
        return _content.Characters.TryGetValue(idx, out var c) ? c.Name : $"Fighter {idx}";
    }

    public int CycleCharacter(int currentId, int delta)
    {
        int[] ids = _content.GetSortedCharacterIds();
        if (ids.Length == 0) return Math.Clamp(currentId, 1, 8);
        int pos = Array.IndexOf(ids, currentId);
        if (pos < 0) pos = 0;
        pos = (pos + delta % ids.Length + ids.Length) % ids.Length;
        return ids[pos];
    }

    public int CycleCharacterWithRandom(int currentId, int delta)
    {
        int[] ids = _content.GetSortedCharacterIds();
        int total = ids.Length + 1; // index 0 = Random (0), 1..ids.Length = ids[pos-1]
        int pos = currentId <= 0 ? 0 : (Array.IndexOf(ids, currentId) + 1);
        if (pos < 0) pos = 0;
        pos = (pos + delta % total + total) % total;
        return pos == 0 ? 0 : ids[pos - 1];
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
        Action? onCustomizer = null,
        Action? onStage = null,
        Action? onSurvival = null,
        Action? onTutorial = null,
        Action? onRecords = null)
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
            ("VS MODE", "LOCAL 1-8", true, false, onLocal, 0),
            ("STAGE MODE", $"{st.ClearedStages.Count}/12 FASES", false, false, onStage ?? onLocal, 1),
            ("SURVIVAL", "1-2P ONDAS", false, false, onSurvival ?? onLocal, 2),
            ("TUTORIAL", "15 LIÇÕES", false, false, onTutorial ?? onSandbox, 3),
            ("MULTIPLAYER", "HOST / LAN", false, false, onJoin, 4),
        };
        if (onCustomizer != null)
            itemList.Add(("CUSTOMIZAR", "SFD / .SVG", false, false, onCustomizer, 5));
        itemList.Add(("CONFIGURAÇÕES", "VÍDEO / TECL", false, false, onControls, 6));
        if (onRecords != null)
            itemList.Add(("RECORDES", "CONQUISTAS", false, false, onRecords, 7));
        itemList.Add(("SAIR", "ESC", false, true, onExit, 8));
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

        int itemH = itemCount >= 9 ? (railH >= 560 ? 40 : 34)
            : itemCount >= 7 ? (railH >= 540 ? 45 : 40)
            : (railH >= 520 ? 50 : 44);
        int itemGap = itemCount >= 9 ? (railH >= 560 ? 4 : 3)
            : itemCount >= 7 ? (railH >= 540 ? 6 : 4)
            : (railH >= 520 ? 8 : 5);
        int blockH = itemCount * itemH + (itemCount - 1) * itemGap;
        int startY = railTop + Math.Max(22, (railH - blockH - 76) / 2);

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

        // Hotkeys 1..8 & R (switch live background arena)
        if (!st.EditingName)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.One)) { PlayClick(); onLocal(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Two)) { PlayClick(); (onStage ?? onLocal)(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Three)) { PlayClick(); (onSurvival ?? onLocal)(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Four)) { PlayClick(); (onTutorial ?? onSandbox)(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Five)) { PlayClick(); onJoin(); }
            else if (onCustomizer != null && Raylib.IsKeyPressed(KeyboardKey.Six)) { PlayClick(); onCustomizer(); }
            else if (Raylib.IsKeyPressed(KeyboardKey.Seven)) { PlayClick(); onControls(); }
            else if (onRecords != null && Raylib.IsKeyPressed(KeyboardKey.Eight)) { PlayClick(); onRecords(); }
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
                : "Setas/Mouse Navegar  •  ENTER Confirmar  •  1-6 Atalhos  •  R Trocar Arena",
            connectedGamepads, activeBrand);
        DrawStatusBanner(st, sw, sh);
    }

    // DrawLocalSetup (Classic 2011 8-slot VS + 12-stage Stage Mode organizer) lives in MenuSystem.LocalSetup.cs


    // =========================================================================
    //  5. SETTINGS, KEYBOARD REMAPPING (P1/P2), GAMEPAD & MODS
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
        Action<bool>? onToggleMenuDemo = null,
        Action<bool, int, int, int>? onApplyVideo = null,
        Action? onResetAllSettings = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int padCount = inputMgr?.ConnectedGamepads.Count ?? 0;
        var brand = inputMgr?.LastActiveBrand ?? GamepadBrand.Xbox;
        st.ControlsTab = Math.Clamp(st.ControlsTab, 0, 2);

        bool remappingAny = !string.IsNullOrEmpty(st.RemappingGamepadAction) || !string.IsNullOrEmpty(st.RemappingKeyboardAction);
        if (!remappingAny)
        {
            if (nav.PrevTab) { PlayClick(); st.ControlsTab = (st.ControlsTab + 2) % 3; }
            if (nav.NextTab) { PlayClick(); st.ControlsTab = (st.ControlsTab + 1) % 3; }
        }

        int slide = GetSlideOffsetPx(18);
        int availH = sh - HeaderHeight - FooterHeight;
        int pw = Math.Min(sw - 32, 940);
        int ph = Math.Min(availH - 14, 578);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(6, (availH - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 238);

        int tabGap = 10;
        int tabW = (pw - 36 - tabGap * 2) / 3;
        if (DrawButton(new Rectangle(px + 18, py + 12, tabW, 32), "GERAL, VÍDEO & ÁUDIO", primary: st.ControlsTab == 0, fontSize: 12))
        {
            PlayClick();
            st.ControlsTab = 0;
            st.RemappingGamepadAction = null;
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
        }
        if (DrawButton(new Rectangle(px + 18 + (tabW + tabGap), py + 12, tabW, 32), "TECLADO (P1 & P2)", primary: st.ControlsTab == 1, fontSize: 12))
        {
            PlayClick();
            st.ControlsTab = 1;
            st.RemappingGamepadAction = null;
        }
        if (DrawButton(new Rectangle(px + 18 + (tabW + tabGap) * 2, py + 12, tabW, 32), $"CONTROLE / GAMEPAD ({padCount})", primary: st.ControlsTab == 2, fontSize: 12))
        {
            PlayClick();
            st.ControlsTab = 2;
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
        }

        if (st.ControlsTab == 0)
        {
            DrawGeneralSettingsTab(
                st, px, py, pw, ph,
                activePreset, onSelectPreset,
                jumpKickMode, onSelectJumpKickMode,
                masterVolume, muted, onChangeAudio,
                inputMgr, enableMenuDemo, onToggleMenuDemo,
                onApplyVideo, onResetAllSettings);
        }
        else if (st.ControlsTab == 1 && inputMgr != null)
        {
            DrawKeyboardRemapTab(st, px, py, pw, ph, activePreset, onSelectPreset, inputMgr);
        }
        else if (inputMgr != null)
        {
            DrawGamepadTab(st, px, py, pw, ph, inputMgr, onTestRumble);
        }

        bool backAllowed = string.IsNullOrEmpty(st.RemappingGamepadAction) && string.IsNullOrEmpty(st.RemappingKeyboardAction);
        if (DrawButton(new Rectangle((sw - 220) / 2, py + ph - 48, 220, 38), "VOLTAR (ESC)", fontSize: 14) ||
            (backAllowed && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
        {
            st.RemappingGamepadAction = null;
            st.RemappingKeyboardAction = null;
            st.RemappingKeyboardSlot = -1;
            PlayClick(true);
            onBack();
        }

        string hdrTitle = st.ControlsTab switch
        {
            1 => "CONFIGURAÇÕES — TECLADO (P1 & P2)",
            2 => "CONFIGURAÇÕES — CONTROLE / GAMEPAD",
            _ => "CONFIGURAÇÕES — VÍDEO, ÁUDIO & GERAL"
        };
        string footerTxt = st.ControlsTab switch
        {
            1 => "LB/RB Alternar Aba  •  Clique em qualquer tecla para personalizar (DEL limpa, ESC cancela)  •  Salvo em keybindings.json",
            2 => "LB/RB Alternar Aba  •  Clique numa ação para remapear no controle  •  ESC Voltar",
            _ => "LB/RB Alternar Aba  •  F11 Tela Cheia  •  Alterações salvas automaticamente em keybindings.json"
        };

        DrawNoirHeader(st, sw, hdrTitle, padCount, brand, muted);
        DrawNoirFooter(sw, sh, footerTxt, padCount, brand);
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
        bool showFocus = false,
        bool isFullscreen = false,
        Action? onToggleFullscreen = null)
    {
        bool isOnline = screen is AppScreen.HostMatch or AppScreen.ClientMatch;
        int maxIdx = (onRestartOrLobby != null ? 5 : 4) + (onToggleFullscreen != null ? 1 : 0);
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
        y += 46;

        int nextIdx = 4;
        if (onToggleFullscreen != null)
        {
            string fsLabel = isFullscreen ? "Tela: TELA CHEIA (F11)" : "Tela: JANELA (F11)";
            if (DrawButton(new Rectangle(bx, y, bw, 38), fsLabel, fontSize: 13, focused: showFocus && pSel == nextIdx) || (pSel == nextIdx && (nav.Confirm || nav.Left || nav.Right)))
            {
                PlayClick();
                onToggleFullscreen();
            }
            y += 46;
            nextIdx++;
        }
        y += 6;

        Raylib.DrawLine(bx, y - 10, bx + bw, y - 10, new Color(64, 72, 86, 160));

        int exitIdx = nextIdx;
        if (onRestartOrLobby != null)
        {
            exitIdx = nextIdx + 1;
            string midLabel = screen == AppScreen.HostMatch ? "VOLTAR AO LOBBY (Todos)" : "REINICIAR PARTIDA";
            if (DrawButton(new Rectangle(bx, y, bw, 38), midLabel, fontSize: 13, focused: showFocus && pSel == nextIdx) || (pSel == nextIdx && nav.Confirm))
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

