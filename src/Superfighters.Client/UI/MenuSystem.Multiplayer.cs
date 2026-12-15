using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Net;

namespace Superfighters.Client.UI;

/// <summary>LAN/Radmin room browser and Host/Client multiplayer lobby screens.</summary>
public sealed partial class MenuSystem
{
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
        Action? onToggleMute = null,
        Action? onHostRoom = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int slide = GetSlideOffsetPx(18);
        int pw = Math.Min(sw - 36, 820);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + 22;

        // Discovered LAN / Radmin rooms panel
        DrawNoirPanel(px, py, pw, 278, topRedAccent: true, bgAlpha: 232);
        UiText.DrawTitle("MULTIPLAYER — SALAS LAN / RADMIN VPN", px + 18, py + 13, 15, ChalkWhite);
        if (onHostRoom != null)
        {
            if (DrawButton(new Rectangle(px + pw - 216, py + 7, 198, 26), "[+] CRIAR SALA (HOST)", primary: true, fontSize: 12))
            {
                PlayClick();
                onHostRoom();
                return;
            }
        }
        else
        {
            UiText.Draw($"UDP {NetConfig.DefaultDiscoveryPort}", px + 365, py + 15, 12, AccentCyan);
        }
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
        Action? onToggleMute = null,
        Action<int, int, int, BotDifficultyPreset>? onUpdateBotSlot = null,
        Action<int>? onRemoveBotById = null)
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
        int listH = Math.Min(292, Math.Max(246, availH - topH - 96));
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
                string iaLbl = $"IA PADRÃO: {GetBotDifficultyShortLabel(lobby.BotDifficulty)}";
                if (DrawButton(new Rectangle(px + pw - 372, ly + 6, 162, 26), iaLbl, primary: lobby.BotDifficulty >= BotDifficultyPreset.Hard, fontSize: 11))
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

        int rowH = Math.Clamp((listH - 46) / NetConfig.MaxPlayers, 25, 30);
        int rowY = ly + 42;
        for (int i = 0; i < lobby.Players.Count && i < NetConfig.MaxPlayers; i++)
        {
            var p = lobby.Players[i];
            bool isMe = p.PlayerId == myPlayerId;
            bool canEditBot = isHost && p.IsBot && onUpdateBotSlot != null;
            Color rowBg = isMe
                ? new Color(34, 42, 56, 240)
                : (p.IsBot ? new Color(16, 24, 26, 224) : new Color(14, 17, 23, 220));
            Raylib.DrawRectangle(px + 14, rowY, pw - 28, rowH - 2, rowBg);
            if (isMe)
                Raylib.DrawRectangle(px + 14, rowY, 3, rowH - 2, AccentGold);
            else if (p.IsBot)
                Raylib.DrawRectangle(px + 14, rowY, 3, rowH - 2, GetBotDifficultyColor(p.BotDifficulty));

            // Live animated mini chamfered portrait tile (color-coded by team!)
            int miniSize = rowH - 4;
            DrawFighterPortraitTile(px + 22, rowY + 1, miniSize, p.CharacterIndex, p.Team, poseSlot: isMe ? 8 : -1, highlighted: isMe);

            string role = p.IsHost ? "[HOST]" : p.IsBot ? "[BOT]" : $"#{p.PlayerId}";
            Color nameCol = isMe ? AccentGold : (p.IsBot ? new Color(148, 232, 192, 255) : ChalkWhite);
            int textY = rowY + (rowH - 14) / 2;
            string nameDisplay = $"{role} {p.Name}";
            if (nameDisplay.Length > 22) nameDisplay = nameDisplay[..22];
            UiText.Draw(nameDisplay, px + 32 + miniSize, textY, 13, nameCol);

            // Character column (editable < > for Host Bots!)
            int charColX = px + 266;
            string charLabel = GetCharName(p.CharacterIndex).ToUpperInvariant();
            if (charLabel.Length > 14) charLabel = charLabel[..14];
            if (canEditBot)
            {
                int btnH = rowH - 6;
                int btnY = rowY + 2;
                if (DrawButton(new Rectangle(charColX, btnY, 22, btnH), "<", fontSize: 11))
                {
                    PlayClick();
                    onUpdateBotSlot!(p.PlayerId, CycleCharacter(p.CharacterIndex, -1), p.Team, p.BotDifficulty);
                }
                int cnw = UiText.Measure(charLabel, 12);
                UiText.Draw(charLabel, charColX + 24 + (142 - cnw) / 2, textY, 12, AccentCyan);
                if (DrawButton(new Rectangle(charColX + 168, btnY, 22, btnH), ">", fontSize: 11))
                {
                    PlayClick();
                    onUpdateBotSlot!(p.PlayerId, CycleCharacter(p.CharacterIndex, +1), p.Team, p.BotDifficulty);
                }
            }
            else
            {
                UiText.Draw(charLabel, charColX + 4, textY, 12, AccentCyan);
            }

            // Team pill (clickable for Host Bots!)
            string teamStr = p.Team == 0 ? "SOLO" : $"TIME {p.Team}";
            Color tCol = GetTeamTileColor(p.Team);
            var teamRect = new Rectangle(px + 474, rowY + 2, 74, rowH - 6);
            if (DrawPillButton(teamRect, teamStr, tCol, fontSize: 10, clickable: canEditBot))
            {
                PlayClick();
                onUpdateBotSlot!(p.PlayerId, p.CharacterIndex, (p.Team + 1) % 5, p.BotDifficulty);
            }

            // Per-Bot Difficulty pill (clickable for Host, synced read-only badge for Clients!) or Ping for humans
            if (p.IsBot)
            {
                string diffStr = $"IA: {GetBotDifficultyShortLabel(p.BotDifficulty)}";
                Color dCol = GetBotDifficultyColor(p.BotDifficulty);
                var diffRect = new Rectangle(px + 562, rowY + 2, 114, rowH - 6);
                if (DrawPillButton(diffRect, diffStr, dCol, fontSize: 10, clickable: canEditBot))
                {
                    PlayClick();
                    var nextDiff = (BotDifficultyPreset)(((int)p.BotDifficulty + 1) % 4);
                    onUpdateBotSlot!(p.PlayerId, p.CharacterIndex, p.Team, nextDiff);
                }
            }
            else
            {
                UiText.Draw($"{p.PingMs} ms", px + 568, textY, 12, MutedSteel);
            }

            // Ready status + individual [×] remove button for Host Bots
            if (isHost && p.IsBot && onRemoveBotById != null)
            {
                UiText.DrawTitle("PRONTO", px + pw - 144, textY, 12, AccentGreen, shadow: false);
                if (DrawButton(new Rectangle(px + pw - 44, rowY + 2, 26, rowH - 6), "×", danger: true, fontSize: 13))
                {
                    PlayClick(true);
                    onRemoveBotById(p.PlayerId);
                }
            }
            else
            {
                UiText.DrawTitle(p.Ready ? "PRONTO" : "AGUARDANDO", px + pw - 134, textY, 12, p.Ready ? AccentGreen : AccentGold, shadow: false);
            }
            rowY += rowH;
        }

        // Classic 2011 inline [ + ] empty-slot bot button when Host has open slots
        if (isHost && onAddBot != null && lobby.Players.Count < NetConfig.MaxPlayers && rowY + rowH - 2 <= ly + listH - 4)
        {
            var addRowRect = new Rectangle(px + 14, rowY + 1, pw - 28, rowH - 3);
            bool hovAdd = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), addRowRect);
            Raylib.DrawRectangleRec(addRowRect, hovAdd ? new Color(24, 34, 30, 225) : new Color(10, 13, 18, 175));
            Raylib.DrawRectangleLinesEx(addRowRect, 1f, hovAdd ? AccentGold : new Color(56, 66, 80, 170));
            string addTxt = $"+   ADICIONAR BOT NESTE SLOT   (IA PADRÃO: {GetBotDifficultyShortLabel(lobby.BotDifficulty)}  •  clique no bot para editar individualmente)";
            int atw = UiText.Measure(addTxt, 11);
            UiText.Draw(addTxt, (int)(addRowRect.X + (addRowRect.Width - atw) * 0.5f), (int)addRowRect.Y + (rowH - 15) / 2, 11, hovAdd ? AccentGold : MutedSteel);
            if (hovAdd && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                PlayClick();
                onAddBot();
            }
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

}
