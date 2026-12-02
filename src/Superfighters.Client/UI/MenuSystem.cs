using System.Numerics;
using Raylib_cs;
using Superfighters.Content;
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
    public int LocalTeam { get; set; }
    public int RoundsToWin { get; set; } = 5;
    public string RoomName { get; set; } = "Sala Superfighters";
    public string DirectIpInput { get; set; } = "127.0.0.1";
    public string DirectPortInput { get; set; } = NetConfig.DefaultGamePort.ToString();
    public bool EditingIp { get; set; }
    public bool EditingName { get; set; }
    public string StatusBanner { get; set; } = string.Empty;
    public double StatusBannerTimer { get; set; }
    public int SandboxWeaponIndex { get; set; }
}

/// <summary>
/// Clean, responsive Raylib-cs Menu & Multiplayer Lobby UI supporting:
/// Local 1v1, Practice/Sandbox, Host Room (LAN/Radmin VPN/Online), Auto-Discovered Room Browser,
/// Direct IP:Port connect, Character/Team/Rounds selection, and Controls/Mods inspection.
/// </summary>
public sealed class MenuSystem
{
    private static readonly Color BgDark = new(15, 18, 24, 255);
    private static readonly Color PanelBg = new(24, 29, 38, 245);
    private static readonly Color PanelBorder = new(68, 82, 102, 255);
    private static readonly Color AccentGold = new(255, 205, 65, 255);
    private static readonly Color AccentCyan = new(85, 210, 255, 255);
    private static readonly Color AccentGreen = new(70, 215, 110, 255);
    private static readonly Color AccentRed = new(235, 80, 75, 255);

    private readonly GameContentRegistry _content;

    public MenuSystem(GameContentRegistry content) => _content = content;

    public string GetCharName(int idx)
    {
        return _content.Characters.TryGetValue(idx, out var c) ? c.Name : $"Fighter {idx}";
    }

    public static bool DrawButton(Rectangle rect, string label, bool primary = false, bool danger = false)
    {
        var mouse = Raylib.GetMousePosition();
        bool hovered = Raylib.CheckCollisionPointRec(mouse, rect);
        bool clicked = hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);

        Color fill = danger
            ? (hovered ? new Color(175, 48, 45, 255) : new Color(130, 35, 35, 255))
            : primary
                ? (hovered ? new Color(46, 150, 82, 255) : new Color(34, 115, 62, 255))
                : (hovered ? new Color(48, 58, 76, 255) : new Color(32, 39, 52, 255));

        Color border = hovered ? AccentGold : (primary ? AccentGreen : PanelBorder);

        Raylib.DrawRectangleRec(rect, fill);
        Raylib.DrawRectangleLinesEx(rect, hovered ? 2f : 1f, border);

        int fontSize = 18;
        int tw = Raylib.MeasureText(label, fontSize);
        Raylib.DrawText(label, (int)(rect.X + (rect.Width - tw) * 0.5f), (int)(rect.Y + (rect.Height - fontSize) * 0.5f), fontSize, Color.White);
        return clicked;
    }

    public static void HandleTextInput(ref string value, int maxLen, bool ipCharsOnly = false)
    {
        int key = Raylib.GetCharPressed();
        while (key > 0)
        {
            char c = (char)key;
            bool allowed = ipCharsOnly
                ? char.IsDigit(c) || c == '.' || c == ':'
                : c >= 32 && c <= 126;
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

        string sub = $"v0.1.6 C# (.NET 8)  |  {subtitle}  |  Mods: {_content.LoadedMods.Count}  |  Hash: {_content.ContentHash[..Math.Min(10, _content.ContentHash.Length)]}";
        int swText = Raylib.MeasureText(sub, 14);
        Raylib.DrawText(sub, (sw - swText) / 2, 60, 14, Color.LightGray);
    }

    public void DrawMainMenu(MenuState st, int sw, int sh,
        Action onLocal, Action onSandbox, Action onHost, Action onJoin, Action onControls, Action onExit)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "MENU PRINCIPAL");

        int bw = 390;
        int bh = 46;
        int bx = (sw - bw) / 2;
        int by = 135;
        int gap = 14;

        // Player nickname quick box
        Raylib.DrawText("Seu Nome:", bx, by - 26, 15, Color.LightGray);
        var nameRect = new Rectangle(bx + 90, by - 31, bw - 90, 28);
        bool nameClick = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), nameRect) && Raylib.IsMouseButtonPressed(MouseButton.Left);
        if (nameClick) st.EditingName = true;
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingName = false;
        if (st.EditingName)
        {
            string n = st.PlayerName;
            HandleTextInput(ref n, 16);
            st.PlayerName = n;
        }
        Raylib.DrawRectangleRec(nameRect, new Color(20, 24, 32, 255));
        Raylib.DrawRectangleLinesEx(nameRect, 1.5f, st.EditingName ? AccentGold : PanelBorder);
        Raylib.DrawText(st.PlayerName + (st.EditingName ? "_" : ""), (int)nameRect.X + 8, (int)nameRect.Y + 6, 16, Color.White);

        by += 18;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "1. JOGAR LOCAL 1v1 (Mesmo PC)", primary: true)) onLocal();
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "2. PRATICA / SANDBOX (Testar 18 Armas)")) onSandbox();
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "3. CRIAR SALA (Host LAN / Radmin VPN)")) onHost();
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "4. ENTRAR NA SALA (LAN / Radmin / IP)")) onJoin();
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "5. CONTROLES, TELEMETRIA (F9) & MODS")) onControls();
        by += bh + gap;
        if (DrawButton(new Rectangle(bx, by, bw, bh), "6. SAIR", danger: true)) onExit();

        if (!st.EditingName)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.One)) onLocal();
            else if (Raylib.IsKeyPressed(KeyboardKey.Two)) onSandbox();
            else if (Raylib.IsKeyPressed(KeyboardKey.Three)) onHost();
            else if (Raylib.IsKeyPressed(KeyboardKey.Four)) onJoin();
            else if (Raylib.IsKeyPressed(KeyboardKey.Five)) onControls();
        }

        DrawStatusBanner(st, sw, sh);
    }

    public void DrawLocalSetup(MenuState st, int sw, int sh, bool classicFlashControls, Action onStartLocal, Action onBack)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "CONFIGURAR PARTIDA LOCAL 1v1");

        int pw = 560, ph = 340;
        int px = (sw - pw) / 2, py = 125;
        Raylib.DrawRectangle(px, py, pw, ph, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, ph, PanelBorder);

        int y = py + 24;
        Raylib.DrawText("Mapa: STORAGE (Fidelidade 1:1 Box2DFlash)", px + 24, y, 18, AccentCyan);
        y += 46;

        // Player 1 char
        string p1Label = classicFlashControls ? "Player 1 (Setas + N/M)" : "Player 1 (WASD + F/G/H)";
        Raylib.DrawText($"{p1Label}:  {GetCharName(st.Player1Char)}", px + 24, y + 8, 17, Color.White);
        if (DrawButton(new Rectangle(px + 370, y, 42, 34), "<")) st.Player1Char = st.Player1Char <= 1 ? 8 : st.Player1Char - 1;
        if (DrawButton(new Rectangle(px + 420, y, 42, 34), ">")) st.Player1Char = st.Player1Char >= 8 ? 1 : st.Player1Char + 1;
        y += 52;

        // Player 2 char
        string p2Label = classicFlashControls ? "Player 2 (WASD + 1/2/3)" : "Player 2 (Setas + Num1-3)";
        Raylib.DrawText($"{p2Label}: {GetCharName(st.Player2Char)}", px + 24, y + 8, 17, Color.White);
        if (DrawButton(new Rectangle(px + 370, y, 42, 34), "<")) st.Player2Char = st.Player2Char <= 1 ? 8 : st.Player2Char - 1;
        if (DrawButton(new Rectangle(px + 420, y, 42, 34), ">")) st.Player2Char = st.Player2Char >= 8 ? 1 : st.Player2Char + 1;
        y += 52;

        // Rounds to win
        Raylib.DrawText($"Rounds para vencer:  {st.RoundsToWin}", px + 24, y + 8, 17, Color.White);
        if (DrawButton(new Rectangle(px + 370, y, 42, 34), "-")) st.RoundsToWin = Math.Max(1, st.RoundsToWin - 1);
        if (DrawButton(new Rectangle(px + 420, y, 42, 34), "+")) st.RoundsToWin = Math.Min(15, st.RoundsToWin + 1);
        y += 72;

        if (DrawButton(new Rectangle(px + 24, y, 250, 46), "INICIAR PARTIDA", primary: true) || Raylib.IsKeyPressed(KeyboardKey.Enter))
            onStartLocal();
        if (DrawButton(new Rectangle(px + 290, y, 246, 46), "VOLTAR (ESC)") || Raylib.IsKeyPressed(KeyboardKey.Escape))
            onBack();
    }

    public void DrawJoinBrowser(MenuState st, int sw, int sh, List<DiscoveredRoom> rooms, Action<string, int> onConnect, Action onBack)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "ENTRAR NA SALA - LAN / RADMIN VPN / IP DIRETO");

        int pw = 760;
        int px = (sw - pw) / 2;
        int py = 116;

        // Discovered LAN / Radmin rooms panel
        Raylib.DrawRectangle(px, py, pw, 260, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, 260, PanelBorder);
        Raylib.DrawText($"Salas Detectadas Automaticamente (LAN / Radmin VPN UDP {NetConfig.DefaultDiscoveryPort}):", px + 16, py + 12, 16, AccentCyan);

        if (rooms.Count == 0)
        {
            Raylib.DrawText("Procurando salas abertas na LAN e no Radmin VPN...", px + 16, py + 54, 16, Color.Gray);
            Raylib.DrawText("Dica: Se o amigo estiver no Radmin VPN, a sala aparece aqui automaticamente ou conecte pelo IP 26.x.x.x abaixo!", px + 16, py + 84, 13, Color.DarkGray);
        }
        else
        {
            int ry = py + 44;
            for (int i = 0; i < Math.Min(rooms.Count, 5); i++)
            {
                var r = rooms[i];
                string line = $"{r.RoomName}  |  {r.HostIp}:{r.GamePort}  |  Mapa: {r.MapId}  |  {r.PlayerCount}/{r.MaxPlayers}" + (r.InMatch ? " [EM JOGO]" : " [LOBBY]");
                if (DrawButton(new Rectangle(px + 16, ry, pw - 32, 36), line, primary: !r.InMatch))
                {
                    onConnect(r.HostIp, r.GamePort);
                }
                ry += 42;
            }
        }

        // Direct IP:Port section
        int dy = py + 280;
        Raylib.DrawRectangle(px, dy, pw, 128, PanelBg);
        Raylib.DrawRectangleLines(px, dy, pw, 128, PanelBorder);
        Raylib.DrawText("Conexao Direta por IP (Radmin VPN / LAN / Internet):", px + 16, dy + 12, 16, AccentGold);

        var ipRect = new Rectangle(px + 16, dy + 44, 340, 38);
        bool clickedIp = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), ipRect) && Raylib.IsMouseButtonPressed(MouseButton.Left);
        if (clickedIp) st.EditingIp = true;
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingIp = false;
        if (st.EditingIp)
        {
            string s = st.DirectIpInput;
            HandleTextInput(ref s, 24, ipCharsOnly: true);
            st.DirectIpInput = s;
        }
        Raylib.DrawRectangleRec(ipRect, new Color(16, 20, 28, 255));
        Raylib.DrawRectangleLinesEx(ipRect, 1.5f, st.EditingIp ? AccentGold : PanelBorder);
        Raylib.DrawText(st.DirectIpInput + (st.EditingIp ? "_" : ""), (int)ipRect.X + 10, (int)ipRect.Y + 10, 18, Color.White);

        if (DrawButton(new Rectangle(px + 372, dy + 44, 190, 38), "CONECTAR", primary: true) || Raylib.IsKeyPressed(KeyboardKey.Enter))
        {
            string raw = st.DirectIpInput.Trim();
            string host = raw;
            int port = NetConfig.DefaultGamePort;
            if (raw.Contains(':'))
            {
                var parts = raw.Split(':');
                host = parts[0];
                if (parts.Length > 1 && int.TryParse(parts[1], out int parsed)) port = parsed;
            }
            if (!string.IsNullOrWhiteSpace(host))
                onConnect(host, port);
        }

        if (DrawButton(new Rectangle(px + 576, dy + 44, 168, 38), "VOLTAR (ESC)") || Raylib.IsKeyPressed(KeyboardKey.Escape))
            onBack();

        Raylib.DrawText($"Porta padrao: {NetConfig.DefaultGamePort} (voce pode digitar IP ou IP:Porta, ex: 26.10.20.30:7777)", px + 16, dy + 94, 13, Color.LightGray);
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
        Action onLeave)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, isHost ? "LOBBY DO HOST (SERVIDOR AUTORITATIVO 24 Hz)" : "LOBBY MULTIPLAYER");

        int pw = 820;
        int px = (sw - pw) / 2;
        int py = 110;

        // Room & IP info bar
        Raylib.DrawRectangle(px, py, pw, 92, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, 92, PanelBorder);
        Raylib.DrawText($"Sala: {lobby.RoomName}   |   Mapa: {lobby.MapId.ToUpperInvariant()}   |   Primeiro a {lobby.RoundsToWin} rounds", px + 16, py + 12, 17, AccentGold);

        if (isHost)
        {
            var ips = NetConfig.GetLocalIpv4Addresses();
            string ipLine = ips.Count > 0
                ? string.Join("   |   ", ips.Take(3).Select(a => $"{(a.IsRadminVpn ? "[RADMIN]" : "[LAN]")} {a.IpAddress}:{hostPort}"))
                : $"localhost:{hostPort}";
            Raylib.DrawText("Passe um destes IPs para seus amigos (ou eles acham automatico na aba Entrar):", px + 16, py + 40, 13, Color.LightGray);
            Raylib.DrawText(ipLine, px + 16, py + 60, 16, AccentCyan);

            if (onChangeRounds != null)
            {
                if (DrawButton(new Rectangle(px + pw - 110, py + 8, 42, 28), "-")) onChangeRounds(Math.Max(1, lobby.RoundsToWin - 1));
                if (DrawButton(new Rectangle(px + pw - 60, py + 8, 42, 28), "+")) onChangeRounds(Math.Min(15, lobby.RoundsToWin + 1));
            }
        }
        else
        {
            Raylib.DrawText("Conectado ao Host! Escolha seu personagem, time e clique em PRONTO.", px + 16, py + 48, 15, AccentCyan);
        }

        // Players list
        int ly = py + 106;
        Raylib.DrawRectangle(px, ly, pw, 260, PanelBg);
        Raylib.DrawRectangleLines(px, ly, pw, 260, PanelBorder);
        Raylib.DrawText($"Jogadores na Sala ({lobby.Players.Count}/{NetConfig.MaxPlayers}):", px + 16, ly + 10, 16, Color.White);

        int rowY = ly + 38;
        foreach (var p in lobby.Players)
        {
            bool isMe = p.PlayerId == myPlayerId;
            Raylib.DrawRectangle(px + 14, rowY, pw - 28, 30, isMe ? new Color(36, 48, 66, 255) : new Color(20, 24, 32, 255));
            string role = p.IsHost ? "[HOST]" : $"#{p.PlayerId}";
            string teamStr = p.Team == 0 ? "SOLO" : $"TIME {p.Team}";
            Raylib.DrawText($"{role} {p.Name}", px + 24, rowY + 6, 15, isMe ? AccentGold : Color.White);
            Raylib.DrawText($"Char: {GetCharName(p.CharacterIndex)}", px + 260, rowY + 6, 15, AccentCyan);
            Raylib.DrawText(teamStr, px + 455, rowY + 6, 15, Color.LightGray);
            Raylib.DrawText($"{p.PingMs} ms", px + 575, rowY + 6, 15, Color.LightGray);
            Raylib.DrawText(p.Ready ? "PRONTO" : "AGUARDANDO", px + 665, rowY + 6, 15, p.Ready ? AccentGreen : Color.Yellow);
            rowY += 34;
        }

        // Bottom controls (Character, Team, Ready / Start)
        int cy = ly + 276;
        var me = lobby.Players.FirstOrDefault(p => p.PlayerId == myPlayerId);
        int curChar = me?.CharacterIndex ?? st.Player1Char;
        int curTeam = me?.Team ?? st.LocalTeam;
        bool curReady = me?.Ready ?? false;

        if (DrawButton(new Rectangle(px, cy, 46, 42), "<")) onUpdateMySlot(curChar <= 1 ? 8 : curChar - 1, curTeam, curReady);
        Raylib.DrawRectangle(px + 52, cy, 170, 42, PanelBg);
        Raylib.DrawRectangleLines(px + 52, cy, 170, 42, PanelBorder);
        Raylib.DrawText(GetCharName(curChar), px + 64, cy + 12, 16, AccentCyan);
        if (DrawButton(new Rectangle(px + 228, cy, 46, 42), ">")) onUpdateMySlot(curChar >= 8 ? 1 : curChar + 1, curTeam, curReady);

        string teamLabel = curTeam == 0 ? "Time: SOLO" : $"Time: {curTeam}";
        if (DrawButton(new Rectangle(px + 288, cy, 130, 42), teamLabel)) onUpdateMySlot(curChar, (curTeam + 1) % 3, curReady);

        if (isHost && onStartMatch != null)
        {
            if (DrawButton(new Rectangle(px + 432, cy, 220, 42), "INICIAR PARTIDA", primary: true) || Raylib.IsKeyPressed(KeyboardKey.Enter))
                onStartMatch();
        }
        else
        {
            if (DrawButton(new Rectangle(px + 432, cy, 220, 42), curReady ? "PRONTO (OK)" : "MARCAR PRONTO", primary: !curReady))
                onUpdateMySlot(curChar, curTeam, !curReady);
        }

        if (DrawButton(new Rectangle(px + 664, cy, 156, 42), "SAIR", danger: true) || Raylib.IsKeyPressed(KeyboardKey.Escape))
            onLeave();

        DrawStatusBanner(st, sw, sh);
    }

    public void DrawControlsAndMods(
        MenuState st,
        int sw,
        int sh,
        Superfighters.Client.Input.ControlPreset activePreset,
        Action<Superfighters.Client.Input.ControlPreset> onSelectPreset,
        Superfighters.Core.Simulation.JumpKickMode jumpKickMode,
        Action<Superfighters.Core.Simulation.JumpKickMode> onSelectJumpKickMode,
        Action onBack)
    {
        Raylib.ClearBackground(BgDark);
        DrawHeader(sw, "CONTROLES, OPCOES, TELEMETRIA & MODS");

        int pw = 880, ph = 540;
        int px = (sw - pw) / 2, py = 100;
        Raylib.DrawRectangle(px, py, pw, ph, PanelBg);
        Raylib.DrawRectangleLines(px, py, pw, ph, PanelBorder);

        int y = py + 14;
        Raylib.DrawText("PRESET DE CONTROLES (salvo em keybindings.json):", px + 22, y + 6, 15, AccentCyan);
        bool isClassic = activePreset == Superfighters.Client.Input.ControlPreset.ClassicFlash;
        if (DrawButton(new Rectangle(px + 420, y, 215, 32), isClassic ? "[ATIVO] CLASSICO FLASH" : "CLASSICO FLASH", primary: isClassic))
            onSelectPreset(Superfighters.Client.Input.ControlPreset.ClassicFlash);
        if (DrawButton(new Rectangle(px + 645, y, 210, 32), !isClassic ? "[ATIVO] MODERNO WASD" : "MODERNO WASD", primary: !isClassic))
            onSelectPreset(Superfighters.Client.Input.ControlPreset.ModernWasd);
        y += 40;

        Raylib.DrawText("MECANICA DA VOADORA (Jump-Kick):", px + 22, y + 6, 15, AccentCyan);
        bool isRemakeKick = jumpKickMode == Superfighters.Core.Simulation.JumpKickMode.RemakeEnhanced;
        if (DrawButton(new Rectangle(px + 420, y, 215, 32), isRemakeKick ? "[ATIVO] REMAKE (Recuo)" : "REMAKE (Recuo)", primary: isRemakeKick))
            onSelectJumpKickMode(Superfighters.Core.Simulation.JumpKickMode.RemakeEnhanced);
        if (DrawButton(new Rectangle(px + 645, y, 210, 32), !isRemakeKick ? "[ATIVO] FLASH CLASSICO" : "FLASH CLASSICO", primary: !isRemakeKick))
            onSelectJumpKickMode(Superfighters.Core.Simulation.JumpKickMode.ClassicFlash);
        y += 44;

        if (isClassic)
        {
            Raylib.DrawText("PLAYER 1 - CLASSICO FLASH (Original / Gamepad 1):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: Setas Esq/Dir   |   Pular/Escada: Seta Cima   |   Agachar/Rolar/Mergulhar: Seta Baixo", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Correr (Sprint): Duplo toque Esq/Dir (ou RShift)   |   Mergulho (Dive): Correndo + Baixo", px + 22, y, 14, AccentGreen); y += 20;
            Raylib.DrawText("Melee / Chute / Defletir: N   |   Mirar/Atirar: M   |   Granada/Molotov: ,   |   Powerup: .", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Pegar Arma: Automatico (slot vazio)   |   Trocar Arma: Segure Baixo + N", px + 22, y, 14, Color.LightGray); y += 30;

            Raylib.DrawText("PLAYER 2 - CLASSICO FLASH (Local 1v1 / Gamepad 2):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: A / D   |   Pular: W   |   Agachar/Rolar/Mergulhar: S   |   Sprint: Duplo A/D (ou LShift)", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Melee: 1   |   Mirar/Atirar: 2   |   Arremessar: 3   |   Powerup: 4   |   Trocar Arma: S + 1", px + 22, y, 14, Color.White); y += 30;
        }
        else
        {
            Raylib.DrawText("PLAYER 1 - MODERNO WASD (Teclado / Gamepad 1):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: A / D   |   Mirar / Escada: W / S   |   Pular: Espaco   |   Correr: LShift (ou duplo A/D)", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Agachar/Rolar/Mergulhar: S   |   Melee: F   |   Mirar/Atirar: G   |   Arremessar: H", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Pegar/Trocar Arma: E (ou auto-pickup / S+F)   |   Largar: Q   |   Powerup: R", px + 22, y, 14, Color.LightGray); y += 30;

            Raylib.DrawText("PLAYER 2 - MODERNO (Local 1v1 / Gamepad 2):", px + 22, y, 16, AccentGold); y += 22;
            Raylib.DrawText("Mover: Setas   |   Pular: RShift/Enter   |   Correr: RCtrl   |   Melee: Num1/J   |   Atirar: Num2/K", px + 22, y, 14, Color.White); y += 20;
            Raylib.DrawText("Arremessar: Num3/L   |   Pegar: Num5/U   |   Largar: Num4/O   |   Powerup: Num6/P", px + 22, y, 14, Color.White); y += 30;
        }

        Raylib.DrawText("OBSERVABILIDADE & TESTE DE BUGS:", px + 22, y, 16, AccentCyan); y += 22;
        Raylib.DrawText("F1: Hitboxes Box2D + Painel FPS/Ping/Watchdog   |   F2: Camera Mapa Inteiro   |   F9: Bug Marker", px + 22, y, 14, Color.White); y += 30;

        Raylib.DrawText($"MODS CARREGADOS ({_content.LoadedMods.Count}) - Pasta mods/ sobrescreve content/base/:", px + 22, y, 16, AccentGold); y += 22;
        foreach (var mod in _content.LoadedMods.Take(3))
        {
            Raylib.DrawText($"- {mod.Name} ({mod.Id} v{mod.Version}) by {mod.Author}", px + 30, y, 14, Color.LightGray);
            y += 18;
        }
        Raylib.DrawText($"Arsenal: {_content.Weapons.Count} armas  |  Mapas: {string.Join(", ", _content.Maps.Keys)}  |  Personagens: {_content.Characters.Count}", px + 22, y + 6, 14, AccentCyan);

        if (DrawButton(new Rectangle((sw - 220) / 2, py + ph - 52, 220, 40), "VOLTAR (ESC)") || Raylib.IsKeyPressed(KeyboardKey.Escape))
            onBack();

        DrawStatusBanner(st, sw, sh);
    }

    private static void DrawStatusBanner(MenuState st, int sw, int sh)
    {
        if (st.StatusBannerTimer <= 0 || string.IsNullOrWhiteSpace(st.StatusBanner)) return;
        int tw = Raylib.MeasureText(st.StatusBanner, 16);
        int x = (sw - tw) / 2;
        int y = sh - 52;
        Raylib.DrawRectangle(x - 16, y - 6, tw + 32, 30, new Color(130, 42, 38, 240));
        Raylib.DrawRectangleLines(x - 16, y - 6, tw + 32, 30, AccentGold);
        Raylib.DrawText(st.StatusBanner, x, y, 16, Color.White);
    }
}
