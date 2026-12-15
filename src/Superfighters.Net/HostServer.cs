using LiteNetLib;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Telemetry;

namespace Superfighters.Net;

/// <summary>
/// Authoritative 24 Hz UDP Listen/Dedicated Server powered by LiteNetLib.
/// Runs GameSimulation + optional AI bots, validates ContentHash, manages Lobby slots,
/// buffers redundant client inputs against packet loss, handles mid-match disconnect & spectator late-join,
/// broadcasts compact WorldSnapshots + ReliableEvents, and advertises open rooms on LAN & Radmin VPN.
/// </summary>
public sealed class HostServer : IDisposable
{
    private const int MaxInputQueueDepth = 6;
    private const int MaxSubstepsPerUpdate = 3;
    private const int KeyframeIntervalTicks = 48;
    private const int MaxWireDebris = 12;

    private sealed class ConnectedClient
    {
        public NetPeer Peer { get; init; } = null!;
        public int PlayerId { get; init; }
        public string Name { get; set; } = "Fighter";
        public int CharacterIndex { get; set; } = 1;
        public int Team { get; set; }
        public bool Ready { get; set; }
        public InputButtons LatestButtons { get; set; }
        public int HighestReceivedSequence { get; set; } = -1;
        public int LastKeyframeReplyTick { get; set; } = -1000;
        public readonly Queue<(int Sequence, InputButtons Buttons)> InputQueue = new();
    }

    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly EventBasedNetListener _listener = new();
    private readonly NetManager _server;
    private readonly Dictionary<int, ConnectedClient> _clientsByPeerId = new();
    private readonly List<LobbyPlayerInfo> _localPlayers = new();
    private readonly List<LobbyPlayerInfo> _botPlayers = new();
    private readonly Dictionary<int, InputButtons> _localInputs = new();
    private readonly List<InputFrame> _tickInputScratch = new(8);
    private readonly List<SimEvent> _hostPendingEvents = new(32);

    private CombatBotDriver? _botDriver;
    private LanRoomBeacon? _beacon;
    private LobbyStateSnapshot? _cachedLobbySnapshot;
    private bool _lobbyDirty = true;
    private double _lobbyPingBroadcastTimer;
    private double _tickAccumulator;
    private int _nextPlayerId = 1;
    private int _botNameCounter;
    private WorldSnapshot? _keyframeBaseline;
    private int _lastKeyframeTick = -1000;
    private int _lastBroadcastRound = -1;
    private int _roundStartTick;
    private bool _sentRoundSettleKeyframe;
    private long _snapshotBytesSum;
    private long _snapshotPacketCount;
    private bool _disposed;

    public string RoomName { get; set; } = "Superfighters Room";
    public string MapId { get; set; } = "storage";
    public int RoundsToWin { get; set; } = 5;
    public bool GiveDefaultStartLoadout { get; set; } = true;
    public BotDifficultyPreset BotDifficulty { get; set; } = BotDifficultyPreset.Normal;
    public JumpKickMode JumpKickMode { get; set; } = JumpKickMode.RemakeEnhanced;
    public int Port { get; private set; }
    public bool IsRunning => _server.IsRunning;
    public bool MatchRunning { get; private set; }
    public GameSimulation? Simulation { get; private set; }
    public WorldSnapshot? LatestSnapshot { get; private set; }
    public int LastSnapshotByteSize { get; private set; }
    public bool LastSnapshotWasDelta { get; private set; }
    public double AverageSnapshotByteSize => _snapshotPacketCount > 0 ? (double)_snapshotBytesSum / _snapshotPacketCount : 0.0;
    public int ReliablePromotedSnapshots { get; private set; }
    public int DroppedOversizedSnapshots { get; private set; }
    public int KeyframeRepliesSent { get; private set; }
    public int ConnectedClientCount => _clientsByPeerId.Count;
    public int BotCount => _botPlayers.Count;
    public int TotalPlayerCount => _localPlayers.Count + _botPlayers.Count + _clientsByPeerId.Count;
    public double TickAlpha => Math.Clamp(_tickAccumulator / GameSimulation.FixedTickSeconds, 0.0, 1.0);

    /// <summary>
    /// Optional Listen-Host input consumer invoked ONLY when a 24 Hz tick actually steps,
    /// preventing 60 FPS render frames from clearing InputEdgeLatch prematurely.
    /// </summary>
    public Func<int, int, InputButtons>? LocalInputProvider { get; set; }

    /// <summary>
    /// Invoked right before each authoritative 24 Hz simulation tick (e.g., CapturePreviousBodies on Listen-Host).
    /// </summary>
    public Action<GameSimulation>? OnBeforeTick { get; set; }

    // Network condition simulation hooks for automated testing (Layer 5)
    public bool SimulateLatency { get => _server.SimulateLatency; set => _server.SimulateLatency = value; }
    public int SimulationMinLatency { get => _server.SimulationMinLatency; set => _server.SimulationMinLatency = value; }
    public int SimulationMaxLatency { get => _server.SimulationMaxLatency; set => _server.SimulationMaxLatency = value; }
    public bool SimulatePacketLoss { get => _server.SimulatePacketLoss; set => _server.SimulatePacketLoss = value; }
    public int SimulationPacketLossChance { get => _server.SimulationPacketLossChance; set => _server.SimulationPacketLossChance = value; }

    public event Action<string>? OnLog;

    public HostServer(GameContentRegistry content, TelemetryLogger? telemetry = null)
    {
        _content = content;
        _telemetry = telemetry;
        _server = new NetManager(_listener)
        {
            AutoRecycle = true,
            UpdateTime = 15,
            DisconnectTimeout = 10000
        };

        _listener.ConnectionRequestEvent += OnConnectionRequest;
        _listener.PeerConnectedEvent += OnPeerConnected;
        _listener.PeerDisconnectedEvent += OnPeerDisconnected;
        _listener.NetworkReceiveEvent += OnNetworkReceive;
    }

    public bool Start(int port = NetConfig.DefaultGamePort, bool enableLanBeacon = true, int discoveryPort = NetConfig.DefaultDiscoveryPort)
    {
        if (!_server.Start(port))
            return false;

        Port = _server.LocalPort;
        if (enableLanBeacon)
            _beacon = new LanRoomBeacon(discoveryPort);

        Log($"HostServer listening on UDP port {Port} (map={MapId}, hash={_content.ContentHash[..Math.Min(12, _content.ContentHash.Length)]})");
        if (_telemetry != null)
        {
            _telemetry.Log(0, "network", "host_started", TelemetrySeverity.Info,
                data: new Dictionary<string, object?> { ["port"] = Port, ["room"] = RoomName, ["map"] = MapId });
        }
        return true;
    }

    /// <summary>
    /// Adds a local player on the Host machine (Listen Server mode: PlayerId = 0).
    /// </summary>
    public int AddLocalHostPlayer(string name, int characterIndex = 1, int team = 0)
    {
        int id = 0;
        if (_localPlayers.Any(p => p.PlayerId == id))
            id = _nextPlayerId++;

        _localPlayers.Add(new LobbyPlayerInfo
        {
            PlayerId = id,
            Name = name,
            CharacterIndex = _content.ClampCharacterId(characterIndex),
            Team = Math.Clamp(team, 0, 4),
            Ready = true,
            IsHost = id == 0,
            IsBot = false
        });
        MarkLobbyDirtyAndBroadcast();
        return id;
    }

    public void UpdateLocalHostPlayer(int playerId, int characterIndex, int team, string? name = null)
    {
        for (int i = 0; i < _localPlayers.Count; i++)
        {
            var lp = _localPlayers[i];
            if (lp.PlayerId != playerId) continue;
            lp.CharacterIndex = _content.ClampCharacterId(characterIndex);
            lp.Team = Math.Clamp(team, 0, 4);
            if (!string.IsNullOrWhiteSpace(name)) lp.Name = name.Trim();
            MarkLobbyDirtyAndBroadcast();
            return;
        }
    }

    /// <summary>
    /// Adds an authoritative server-controlled AI Bot to the lobby (up to NetConfig.MaxPlayers).
    /// </summary>
    public int AddBot(string? name = null, int? characterIndex = null, int team = 0, BotDifficultyPreset? difficulty = null)
    {
        if (TotalPlayerCount >= NetConfig.MaxPlayers)
            return -1;

        int id = _nextPlayerId++;
        _botNameCounter++;
        int[] roster = _content.GetSortedCharacterIds();
        int charIdx = characterIndex.HasValue ? _content.ClampCharacterId(characterIndex.Value) : roster[_botNameCounter % roster.Length];
        _botPlayers.Add(new LobbyPlayerInfo
        {
            PlayerId = id,
            Name = string.IsNullOrWhiteSpace(name) ? $"Bot {_botNameCounter}" : name.Trim(),
            CharacterIndex = charIdx,
            Team = Math.Clamp(team, 0, 4),
            Ready = true,
            IsHost = false,
            IsBot = true,
            BotDifficulty = difficulty ?? BotDifficulty
        });
        MarkLobbyDirtyAndBroadcast();
        return id;
    }

    /// <summary>
    /// Updates an individual lobby bot's character, team, and individual AI difficulty preset.
    /// </summary>
    public bool UpdateBotSlot(int playerId, int characterIndex, int team, BotDifficultyPreset difficulty)
    {
        for (int i = 0; i < _botPlayers.Count; i++)
        {
            var bp = _botPlayers[i];
            if (bp.PlayerId != playerId) continue;
            bp.CharacterIndex = _content.ClampCharacterId(characterIndex);
            bp.Team = Math.Clamp(team, 0, 4);
            bp.BotDifficulty = difficulty;
            MarkLobbyDirtyAndBroadcast();
            return true;
        }
        return false;
    }

    public bool RemoveLastBot()
    {
        if (_botPlayers.Count == 0) return false;
        _botPlayers.RemoveAt(_botPlayers.Count - 1);
        MarkLobbyDirtyAndBroadcast();
        return true;
    }

    public bool RemoveBot(int playerId)
    {
        int removed = _botPlayers.RemoveAll(b => b.PlayerId == playerId);
        if (removed > 0)
        {
            MarkLobbyDirtyAndBroadcast();
            return true;
        }
        return false;
    }

    public void SetLocalInput(int playerId, InputButtons buttons) => _localInputs[playerId] = buttons;

    public void DrainHostEvents(List<SimEvent> destination)
    {
        if (_hostPendingEvents.Count == 0) return;
        destination.AddRange(_hostPendingEvents);
        _hostPendingEvents.Clear();
    }

    public LobbyStateSnapshot GetLobbySnapshot(bool forceRefresh = false)
    {
        if (!forceRefresh && !_lobbyDirty && _cachedLobbySnapshot != null &&
            _cachedLobbySnapshot.RoomName == RoomName &&
            _cachedLobbySnapshot.MapId == MapId &&
            _cachedLobbySnapshot.RoundsToWin == RoundsToWin &&
            _cachedLobbySnapshot.MatchRunning == MatchRunning &&
            _cachedLobbySnapshot.GiveDefaultStartLoadout == GiveDefaultStartLoadout &&
            _cachedLobbySnapshot.BotDifficulty == BotDifficulty)
        {
            return _cachedLobbySnapshot;
        }

        var lobby = new LobbyStateSnapshot
        {
            RoomName = RoomName,
            MapId = MapId,
            RoundsToWin = RoundsToWin,
            MatchRunning = MatchRunning,
            GiveDefaultStartLoadout = GiveDefaultStartLoadout,
            BotDifficulty = BotDifficulty
        };

        for (int i = 0; i < _localPlayers.Count; i++)
        {
            var lp = _localPlayers[i];
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = lp.PlayerId,
                Name = lp.Name,
                CharacterIndex = lp.CharacterIndex,
                Team = lp.Team,
                Ready = lp.Ready,
                IsHost = lp.IsHost,
                IsBot = false,
                PingMs = 0
            });
        }

        var sortedClients = new List<ConnectedClient>(_clientsByPeerId.Count);
        foreach (var cl in _clientsByPeerId.Values) sortedClients.Add(cl);
        sortedClients.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));
        for (int ci = 0; ci < sortedClients.Count; ci++)
        {
            var cl = sortedClients[ci];
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = cl.PlayerId,
                Name = cl.Name,
                CharacterIndex = cl.CharacterIndex,
                Team = cl.Team,
                Ready = cl.Ready,
                IsHost = false,
                IsBot = false,
                PingMs = cl.Peer.Ping * 2
            });
        }

        for (int i = 0; i < _botPlayers.Count; i++)
        {
            var bp = _botPlayers[i];
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = bp.PlayerId,
                Name = bp.Name,
                CharacterIndex = bp.CharacterIndex,
                Team = bp.Team,
                Ready = true,
                IsHost = false,
                IsBot = true,
                BotDifficulty = bp.BotDifficulty,
                PingMs = 0
            });
        }

        _cachedLobbySnapshot = lobby;
        _lobbyDirty = false;
        return lobby;
    }

    public void StartMatch(ulong? seedOverride = null, bool startWithCountdown = true)
    {
        var lobby = GetLobbySnapshot(forceRefresh: true);
        if (lobby.Players.Count == 0) return;

        ulong seed = seedOverride ?? (ulong)Environment.TickCount64;
        string effectiveMap;
        if (string.Equals(MapId, "random", StringComparison.OrdinalIgnoreCase) && _content.Maps.Count > 0)
        {
            var sorted = _content.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
            effectiveMap = sorted[(int)(seed % (ulong)sorted.Length)];
        }
        else
        {
            effectiveMap = _content.Maps.ContainsKey(MapId) ? MapId : _content.Maps.Keys.First();
        }
        MapId = effectiveMap;

        Simulation = new GameSimulation(_content, effectiveMap, seed, _telemetry)
        {
            AutoManageRounds = true,
            RoundsToWin = RoundsToWin,
            GiveDefaultStartLoadout = GiveDefaultStartLoadout,
            JumpKickMode = JumpKickMode,
            Replay = new ReplayRecorder()
        };
        Simulation.Rules.BotDifficulty = BotDifficulty;

        _botDriver = _botPlayers.Count > 0 ? new CombatBotDriver(seed ^ 0xA5A55A5AUL, BotDifficulty) : null;
        _hostPendingEvents.Clear();

        foreach (var cl in _clientsByPeerId.Values)
        {
            cl.InputQueue.Clear();
            cl.LatestButtons = InputButtons.None;
        }

        Simulation.ConfigurePlayers(lobby.Players.Select(p => new PlayerSpawnConfig
        {
            PlayerId = p.PlayerId,
            Name = p.Name,
            CharacterIndex = p.CharacterIndex,
            Team = p.Team,
            IsBot = p.IsBot,
            BotDifficulty = p.IsBot ? p.BotDifficulty : null
        }), startWithCountdown: startWithCountdown);

        MatchRunning = true;
        _tickAccumulator = 0;

        byte[] startPkt = SnapshotSerializer.WriteStartMatch(effectiveMap, RoundsToWin);
        Broadcast(startPkt, DeliveryMethod.ReliableOrdered);
        MarkLobbyDirtyAndBroadcast();

        // Send initial keyframe reliably so all connected clients start with an exact baseline
        LatestSnapshot = WorldSnapshot.CaptureFrom(Simulation);
        _keyframeBaseline = LatestSnapshot;
        _lastKeyframeTick = LatestSnapshot.Tick;
        _lastBroadcastRound = Simulation.RoundNumber;
        _roundStartTick = LatestSnapshot.Tick;
        _sentRoundSettleKeyframe = false;
        _snapshotBytesSum = 0;
        _snapshotPacketCount = 0;
        ReliablePromotedSnapshots = 0;
        DroppedOversizedSnapshots = 0;
        KeyframeRepliesSent = 0;

        byte[] snapBytes = SnapshotSerializer.WriteWorldSnapshot(LatestSnapshot, MaxWireDebris);
        LastSnapshotByteSize = snapBytes.Length;
        LastSnapshotWasDelta = false;
        Broadcast(snapBytes, DeliveryMethod.ReliableOrdered);

        Log($"Match started on '{effectiveMap}' with {lobby.Players.Count} fighters ({_botPlayers.Count} bots, First to {RoundsToWin})");
    }

    public void ReturnToLobby()
    {
        MatchRunning = false;
        Simulation = null;
        LatestSnapshot = null;
        _keyframeBaseline = null;
        _lastKeyframeTick = -1000;
        _lastBroadcastRound = -1;
        _botDriver = null;
        _hostPendingEvents.Clear();
        foreach (var cl in _clientsByPeerId.Values)
        {
            cl.Ready = false;
            cl.InputQueue.Clear();
            cl.LatestButtons = InputButtons.None;
        }
        byte[] pkt = { (byte)NetPacketType.ReturnToLobby };
        Broadcast(pkt, DeliveryMethod.ReliableOrdered);
        MarkLobbyDirtyAndBroadcast();
    }

    public void Update(double dtSeconds)
    {
        if (!_server.IsRunning) return;
        _server.PollEvents();

        _beacon?.MaybeAnnounce(RoomName, MapId, Port, TotalPlayerCount, NetConfig.MaxPlayers, MatchRunning, _content.ContentHash);

        if (!MatchRunning || Simulation == null)
        {
            if (_clientsByPeerId.Count > 0)
            {
                _lobbyPingBroadcastTimer += Math.Clamp(dtSeconds, 0, 0.1);
                if (_lobbyPingBroadcastTimer >= 1.2)
                {
                    _lobbyPingBroadcastTimer = 0;
                    MarkLobbyDirtyAndBroadcast();
                }
            }
            return;
        }

        double clampedDt = Math.Clamp(dtSeconds, 0, 0.1);
        _tickAccumulator = Math.Min(_tickAccumulator + clampedDt, GameSimulation.FixedTickSeconds * MaxSubstepsPerUpdate);

        int steps = 0;
        while (_tickAccumulator >= GameSimulation.FixedTickSeconds && steps < MaxSubstepsPerUpdate)
        {
            StepServerTick();
            _tickAccumulator -= GameSimulation.FixedTickSeconds;
            steps++;
        }
    }

    /// <summary>
    /// Advances exactly one authoritative 24 Hz simulation tick and broadcasts WorldSnapshot + ReliableEvents.
    /// Useful for both realtime Update() and deterministic integration tests.
    /// </summary>
    public void StepServerTick()
    {
        if (Simulation == null) return;

        OnBeforeTick?.Invoke(Simulation);

        InputFrame[]? botFrames = _botDriver != null ? _botDriver.ComputeInputs(Simulation) : null;

        _tickInputScratch.Clear();
        var players = Simulation.Players;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            InputButtons btns = InputButtons.None;
            if (p.IsBot && botFrames != null && i < botFrames.Length)
            {
                btns = botFrames[i].Buttons;
            }
            else if (IsLocalPlayer(p.PlayerNr))
            {
                btns = LocalInputProvider != null
                    ? LocalInputProvider(Simulation.Tick, p.PlayerNr)
                    : _localInputs.GetValueOrDefault(p.PlayerNr, InputButtons.None);
            }
            else
            {
                foreach (var cl in _clientsByPeerId.Values)
                {
                    if (cl.PlayerId == p.PlayerNr)
                    {
                        if (cl.InputQueue.Count > 0)
                        {
                            var next = cl.InputQueue.Dequeue();
                            btns = next.Buttons;
                            cl.LatestButtons = btns;
                        }
                        else
                        {
                            btns = cl.LatestButtons;
                        }
                        break;
                    }
                }
            }
            _tickInputScratch.Add(new InputFrame(Simulation.Tick, p.PlayerNr, btns));
        }

        Simulation.Step(_tickInputScratch);

        if (Simulation.LastTickEvents.Count > 0)
        {
            _hostPendingEvents.AddRange(Simulation.LastTickEvents);
            if (_hostPendingEvents.Count > 512)
                _hostPendingEvents.RemoveRange(0, _hostPendingEvents.Count - 512);
        }

        LatestSnapshot = WorldSnapshot.CaptureFrom(Simulation);

        if (_clientsByPeerId.Count > 0)
        {
            bool roundChanged = Simulation.RoundNumber != _lastBroadcastRound;
            // Refresh baseline once at +16 ticks after round start so props that dropped onto floors stop delta-repeating
            bool needSettleKeyframe = !_sentRoundSettleKeyframe && (LatestSnapshot.Tick - _roundStartTick) >= 16;
            bool needPeriodicKeyframe = _keyframeBaseline == null || needSettleKeyframe || (LatestSnapshot.Tick - _lastKeyframeTick) >= KeyframeIntervalTicks;

            if (roundChanged || _keyframeBaseline == null)
            {
                // Round reset rebuilds all map bodies: push one reliable keyframe per round as the new baseline
                var (kfBuf, kfLen) = SnapshotSerializer.WriteWorldSnapshotBuffer(LatestSnapshot, MaxWireDebris);
                _keyframeBaseline = LatestSnapshot;
                _lastKeyframeTick = LatestSnapshot.Tick;
                _lastBroadcastRound = Simulation.RoundNumber;
                _roundStartTick = LatestSnapshot.Tick;
                _sentRoundSettleKeyframe = false;
                RecordSnapshotWireSize(kfLen, isDelta: false);
                BroadcastSlice(kfBuf, kfLen, DeliveryMethod.ReliableOrdered);
            }
            else if (needPeriodicKeyframe)
            {
                int minMtu = GetMinPeerSinglePacketSize(DeliveryMethod.Sequenced);
                var (kfBuf, kfLen) = SnapshotSerializer.WriteWorldSnapshotBuffer(LatestSnapshot, MaxWireDebris);
                if (kfLen > minMtu)
                    (kfBuf, kfLen) = SnapshotSerializer.WriteWorldSnapshotBuffer(LatestSnapshot, maxDebris: 0);

                if (kfLen <= minMtu)
                {
                    _keyframeBaseline = LatestSnapshot;
                    _lastKeyframeTick = LatestSnapshot.Tick;
                    if (needSettleKeyframe) _sentRoundSettleKeyframe = true;
                    RecordSnapshotWireSize(kfLen, isDelta: false);
                    BroadcastSnapshotSequencedSlice(kfBuf, kfLen);
                }
                else
                {
                    // Never promote periodic 24 Hz snapshots to ReliableUnordered: stay on delta against existing baseline
                    SendDeltaTick(LatestSnapshot, minMtu);
                }
            }
            else
            {
                int minMtu = GetMinPeerSinglePacketSize(DeliveryMethod.Sequenced);
                SendDeltaTick(LatestSnapshot, minMtu);
            }

            if (Simulation.LastTickEvents.Count > 0)
            {
                byte[] evBytes = SnapshotSerializer.WriteReliableEvents(Simulation.LastTickEvents);
                Broadcast(evBytes, DeliveryMethod.ReliableOrdered);
            }
        }
    }

    private void SendDeltaTick(WorldSnapshot current, int minMtu)
    {
        var baseline = _keyframeBaseline!;
        var (deltaBuf, deltaLen) = SnapshotSerializer.WriteWorldSnapshotDeltaBuffer(baseline, current, MaxWireDebris);
        if (deltaLen > minMtu)
            (deltaBuf, deltaLen) = SnapshotSerializer.WriteWorldSnapshotDeltaBuffer(baseline, current, maxDebris: 0);

        RecordSnapshotWireSize(deltaLen, isDelta: true);
        BroadcastSnapshotSequencedSlice(deltaBuf, deltaLen);
    }

    private void RecordSnapshotWireSize(int len, bool isDelta)
    {
        LastSnapshotByteSize = len;
        LastSnapshotWasDelta = isDelta;
        _snapshotBytesSum += len;
        _snapshotPacketCount++;
    }

    private int GetMinPeerSinglePacketSize(DeliveryMethod method)
    {
        int min = int.MaxValue;
        foreach (var cl in _clientsByPeerId.Values)
        {
            int cap = cl.Peer.GetMaxSinglePacketSize(method);
            if (cap > 0 && cap < min) min = cap;
        }
        return min == int.MaxValue ? 1200 : min;
    }

    private void BroadcastSlice(byte[] data, int length, DeliveryMethod method)
    {
        foreach (var cl in _clientsByPeerId.Values)
            cl.Peer.Send(data, 0, length, method);
    }

    private void BroadcastSnapshotSequencedSlice(byte[] data, int length)
    {
        foreach (var cl in _clientsByPeerId.Values)
        {
            int cap = cl.Peer.GetMaxSinglePacketSize(DeliveryMethod.Sequenced);
            if (length > cap)
            {
                // Drop oversized periodic snapshot rather than causing ReliableUnordered retransmission stalls on lossy Wi-Fi
                DroppedOversizedSnapshots++;
                continue;
            }
            cl.Peer.Send(data, 0, length, DeliveryMethod.Sequenced);
        }
    }

    private bool IsLocalPlayer(int playerId)
    {
        for (int i = 0; i < _localPlayers.Count; i++)
            if (_localPlayers[i].PlayerId == playerId) return true;
        return false;
    }

    private void OnConnectionRequest(ConnectionRequest req)
    {
        if (TotalPlayerCount >= NetConfig.MaxPlayers)
        {
            req.Reject();
            return;
        }
        req.AcceptIfKey(NetConfig.ConnectionKey);
    }

    private void OnPeerConnected(NetPeer peer)
    {
        Log($"Peer {peer.Id} connected from {peer.Address}:{peer.Port}");
    }

    private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
    {
        if (_clientsByPeerId.Remove(peer.Id, out var cl))
        {
            Log($"Player '{cl.Name}' (#{cl.PlayerId}) disconnected ({info.Reason})");
            if (MatchRunning && Simulation != null)
            {
                Simulation.RemoveDisconnectedPlayer(cl.PlayerId);
                Broadcast(SnapshotSerializer.WriteServerNotice($"{cl.Name} desconectou."), DeliveryMethod.ReliableOrdered);
            }
            if (_telemetry != null)
            {
                _telemetry.Log(Simulation?.Tick ?? 0, "network", "peer_disconnected", TelemetrySeverity.Info, cl.PlayerId,
                    data: new Dictionary<string, object?> { ["reason"] = info.Reason.ToString() });
            }
            MarkLobbyDirtyAndBroadcast();
        }
    }

    private void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod deliveryMethod)
    {
        try
        {
            byte[] raw = reader.GetRemainingBytes();
            if (raw.Length == 0) return;

            using var ms = new MemoryStream(raw);
            using var br = new BinaryReader(ms);
            var type = (NetPacketType)br.ReadByte();

            switch (type)
            {
                case NetPacketType.Hello:
                {
                    if (TotalPlayerCount >= NetConfig.MaxPlayers && !_clientsByPeerId.ContainsKey(peer.Id))
                    {
                        peer.Send(SnapshotSerializer.WriteWelcome(false, -1, MapId, RoundsToWin, _content.ContentHash,
                            "Sala cheia (maximo 8 jogadores)."), DeliveryMethod.ReliableOrdered);
                        return;
                    }

                    var (ver, name, charIdx, hash) = SnapshotSerializer.ReadHello(br);
                    if (ver != SnapshotSerializer.ProtocolVersion)
                    {
                        peer.Send(SnapshotSerializer.WriteWelcome(false, -1, MapId, RoundsToWin, _content.ContentHash,
                            $"Versao incompativel (servidor v{SnapshotSerializer.ProtocolVersion}, cliente v{ver})."), DeliveryMethod.ReliableOrdered);
                        return;
                    }
                    if (!string.IsNullOrEmpty(hash) && !string.Equals(hash, _content.ContentHash, StringComparison.OrdinalIgnoreCase))
                    {
                        peer.Send(SnapshotSerializer.WriteWelcome(false, -1, MapId, RoundsToWin, _content.ContentHash,
                            "Mod/Content mismatch! Make sure Host and Client have the same version and mods."), DeliveryMethod.ReliableOrdered);
                        return;
                    }

                    int assignedId = _nextPlayerId++;
                    var client = new ConnectedClient
                    {
                        Peer = peer,
                        PlayerId = assignedId,
                        Name = string.IsNullOrWhiteSpace(name) ? $"Player {assignedId}" : name.Trim(),
                        CharacterIndex = _content.ClampCharacterId(charIdx),
                        Team = 0,
                        Ready = false
                    };
                    _clientsByPeerId[peer.Id] = client;

                    peer.Send(SnapshotSerializer.WriteWelcome(true, assignedId, MapId, RoundsToWin, _content.ContentHash), DeliveryMethod.ReliableOrdered);
                    MarkLobbyDirtyAndBroadcast();

                    if (MatchRunning && Simulation != null && LatestSnapshot != null)
                    {
                        // Spectator late-join: automatically spawns into the very next round
                        Simulation.AddSpawnConfigForNextRound(new PlayerSpawnConfig
                        {
                            PlayerId = client.PlayerId,
                            Name = client.Name,
                            CharacterIndex = client.CharacterIndex,
                            Team = client.Team,
                            IsBot = false
                        });
                        peer.Send(SnapshotSerializer.WriteStartMatch(MapId, RoundsToWin), DeliveryMethod.ReliableOrdered);
                        peer.Send(SnapshotSerializer.WriteWorldSnapshot(_keyframeBaseline ?? LatestSnapshot, MaxWireDebris), DeliveryMethod.ReliableOrdered);
                        peer.Send(SnapshotSerializer.WriteServerNotice("ESPECTADOR: voce entra automaticamente no proximo round!"), DeliveryMethod.ReliableOrdered);
                        Broadcast(SnapshotSerializer.WriteServerNotice($"{client.Name} entrou (espectador ate o proximo round)."), DeliveryMethod.ReliableOrdered);
                    }

                    Log($"Player '{client.Name}' joined as #{assignedId}");
                    if (_telemetry != null)
                    {
                        _telemetry.Log(Simulation?.Tick ?? 0, "network", "peer_joined", TelemetrySeverity.Info, assignedId,
                            data: new Dictionary<string, object?> { ["name"] = client.Name, ["char"] = client.CharacterIndex });
                    }
                    break;
                }

                case NetPacketType.LobbyAction:
                {
                    if (_clientsByPeerId.TryGetValue(peer.Id, out var cl))
                    {
                        var (charIdx, team, ready, name) = SnapshotSerializer.ReadLobbyAction(br);
                        cl.CharacterIndex = _content.ClampCharacterId(charIdx);
                        cl.Team = Math.Clamp(team, 0, 4);
                        cl.Ready = ready;
                        if (!string.IsNullOrWhiteSpace(name)) cl.Name = name.Trim();
                        MarkLobbyDirtyAndBroadcast();
                    }
                    break;
                }

                case NetPacketType.ClientInput:
                {
                    if (_clientsByPeerId.TryGetValue(peer.Id, out var cl))
                    {
                        var (_, entries) = SnapshotSerializer.ReadClientInputBatch(br);
                        for (int i = 0; i < entries.Count; i++)
                        {
                            var (seq, _, btns) = entries[i];
                            if (seq > cl.HighestReceivedSequence)
                            {
                                cl.HighestReceivedSequence = seq;
                                cl.LatestButtons = btns;
                                if (cl.InputQueue.Count >= MaxInputQueueDepth)
                                    cl.InputQueue.Dequeue();
                                cl.InputQueue.Enqueue((seq, btns));
                            }
                        }
                    }
                    break;
                }

                case NetPacketType.RequestKeyframe:
                {
                    _ = SnapshotSerializer.ReadRequestKeyframe(br);
                    if (_clientsByPeerId.TryGetValue(peer.Id, out var cl) && MatchRunning && Simulation != null)
                    {
                        var baseline = _keyframeBaseline ?? LatestSnapshot;
                        if (baseline != null && Simulation.Tick - cl.LastKeyframeReplyTick >= 12)
                        {
                            cl.LastKeyframeReplyTick = Simulation.Tick;
                            KeyframeRepliesSent++;
                            byte[] kf = SnapshotSerializer.WriteWorldSnapshot(baseline, MaxWireDebris);
                            peer.Send(kf, DeliveryMethod.ReliableUnordered);
                        }
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            if (_telemetry != null)
            {
                _telemetry.Log(Simulation?.Tick ?? 0, "network", "packet_parse_error", TelemetrySeverity.Warn,
                    data: new Dictionary<string, object?> { ["error"] = ex.Message });
            }
        }
    }

    public void MarkLobbyDirtyAndBroadcast()
    {
        _lobbyDirty = true;
        BroadcastLobby();
    }

    public void BroadcastLobby()
    {
        if (!_server.IsRunning) return;
        _lobbyDirty = true;
        if (_clientsByPeerId.Count == 0) return;
        byte[] bytes = SnapshotSerializer.WriteLobbyUpdate(GetLobbySnapshot(forceRefresh: true));
        Broadcast(bytes, DeliveryMethod.ReliableOrdered);
    }

    private void Broadcast(byte[] data, DeliveryMethod method)
    {
        foreach (var cl in _clientsByPeerId.Values)
        {
            var effectiveMethod = method;
            if (method is DeliveryMethod.Unreliable or DeliveryMethod.Sequenced &&
                data.Length > cl.Peer.GetMaxSinglePacketSize(method))
            {
                effectiveMethod = DeliveryMethod.ReliableUnordered;
                ReliablePromotedSnapshots++;
            }
            cl.Peer.Send(data, effectiveMethod);
        }
    }

    private void Log(string msg) => OnLog?.Invoke(msg);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _beacon?.Dispose();
        _server.Stop();
    }
}
