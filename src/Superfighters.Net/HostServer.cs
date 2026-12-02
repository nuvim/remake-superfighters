using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Telemetry;

namespace Superfighters.Net;

/// <summary>
/// Authoritative 24 Hz UDP Listen/Dedicated Server powered by LiteNetLib.
/// Runs GameSimulation, validates ContentHash, manages Lobby slots, broadcasts WorldSnapshots + ReliableEvents,
/// and advertises open rooms on LAN & Radmin VPN via LanRoomBeacon.
/// </summary>
public sealed class HostServer : IDisposable
{
    private sealed class ConnectedClient
    {
        public NetPeer Peer { get; init; } = null!;
        public int PlayerId { get; init; }
        public string Name { get; set; } = "Fighter";
        public int CharacterIndex { get; set; } = 1;
        public int Team { get; set; }
        public bool Ready { get; set; }
        public InputButtons LatestButtons { get; set; }
        public int LastInputSequence { get; set; } = -1;
    }

    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly EventBasedNetListener _listener = new();
    private readonly NetManager _server;
    private readonly Dictionary<int, ConnectedClient> _clientsByPeerId = new();
    private readonly List<LobbyPlayerInfo> _localPlayers = new();
    private readonly Dictionary<int, InputButtons> _localInputs = new();

    private LanRoomBeacon? _beacon;
    private double _tickAccumulator;
    private int _nextPlayerId = 1;
    private bool _disposed;

    public string RoomName { get; set; } = "Superfighters Room";
    public string MapId { get; set; } = "storage";
    public int RoundsToWin { get; set; } = 5;
    public JumpKickMode JumpKickMode { get; set; } = JumpKickMode.RemakeEnhanced;
    public int Port { get; private set; }
    public bool IsRunning => _server.IsRunning;
    public bool MatchRunning { get; private set; }
    public GameSimulation? Simulation { get; private set; }
    public WorldSnapshot? LatestSnapshot { get; private set; }
    public int ConnectedClientCount => _clientsByPeerId.Count;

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
        _telemetry?.Log(0, "network", "host_started", TelemetrySeverity.Info,
            data: new Dictionary<string, object?> { ["port"] = Port, ["room"] = RoomName, ["map"] = MapId });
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
            CharacterIndex = Math.Clamp(characterIndex, 1, 8),
            Team = team,
            Ready = true,
            IsHost = id == 0
        });
        BroadcastLobby();
        return id;
    }

    public void UpdateLocalHostPlayer(int playerId, int characterIndex, int team, string? name = null)
    {
        var lp = _localPlayers.FirstOrDefault(p => p.PlayerId == playerId);
        if (lp == null) return;
        lp.CharacterIndex = Math.Clamp(characterIndex, 1, 8);
        lp.Team = Math.Clamp(team, 0, 4);
        if (!string.IsNullOrWhiteSpace(name)) lp.Name = name;
        BroadcastLobby();
    }

    public void SetLocalInput(int playerId, InputButtons buttons) => _localInputs[playerId] = buttons;

    public LobbyStateSnapshot GetLobbySnapshot()
    {
        var lobby = new LobbyStateSnapshot
        {
            RoomName = RoomName,
            MapId = MapId,
            RoundsToWin = RoundsToWin,
            MatchRunning = MatchRunning
        };

        foreach (var lp in _localPlayers)
        {
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = lp.PlayerId,
                Name = lp.Name,
                CharacterIndex = lp.CharacterIndex,
                Team = lp.Team,
                Ready = lp.Ready,
                IsHost = lp.IsHost,
                PingMs = 0
            });
        }

        foreach (var cl in _clientsByPeerId.Values.OrderBy(c => c.PlayerId))
        {
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = cl.PlayerId,
                Name = cl.Name,
                CharacterIndex = cl.CharacterIndex,
                Team = cl.Team,
                Ready = cl.Ready,
                IsHost = false,
                PingMs = cl.Peer.Ping * 2
            });
        }

        return lobby;
    }

    public void StartMatch(ulong? seedOverride = null, bool startWithCountdown = true)
    {
        var lobby = GetLobbySnapshot();
        if (lobby.Players.Count == 0) return;

        ulong seed = seedOverride ?? (ulong)Environment.TickCount64;
        Simulation = new GameSimulation(_content, MapId, seed, _telemetry)
        {
            AutoManageRounds = true,
            RoundsToWin = RoundsToWin,
            JumpKickMode = JumpKickMode,
            Replay = new ReplayRecorder()
        };

        Simulation.ConfigurePlayers(lobby.Players.Select(p => new PlayerSpawnConfig
        {
            PlayerId = p.PlayerId,
            Name = p.Name,
            CharacterIndex = p.CharacterIndex,
            Team = p.Team
        }), startWithCountdown: startWithCountdown);

        MatchRunning = true;
        _tickAccumulator = 0;

        byte[] startPkt = SnapshotSerializer.WriteStartMatch(MapId, RoundsToWin);
        Broadcast(startPkt, DeliveryMethod.ReliableOrdered);
        BroadcastLobby();

        // Send initial snapshot immediately
        LatestSnapshot = WorldSnapshot.CaptureFrom(Simulation);
        Broadcast(SnapshotSerializer.WriteWorldSnapshot(LatestSnapshot), DeliveryMethod.ReliableOrdered);

        Log($"Match started on '{MapId}' with {lobby.Players.Count} fighters (First to {RoundsToWin})");
    }

    public void ReturnToLobby()
    {
        MatchRunning = false;
        Simulation = null;
        LatestSnapshot = null;
        byte[] pkt = { (byte)NetPacketType.ReturnToLobby };
        Broadcast(pkt, DeliveryMethod.ReliableOrdered);
        BroadcastLobby();
    }

    public void Update(double dtSeconds)
    {
        if (!_server.IsRunning) return;
        _server.PollEvents();

        int totalPlayers = _localPlayers.Count + _clientsByPeerId.Count;
        _beacon?.MaybeAnnounce(RoomName, MapId, Port, totalPlayers, NetConfig.MaxPlayers, MatchRunning, _content.ContentHash);

        if (!MatchRunning || Simulation == null) return;

        _tickAccumulator += Math.Clamp(dtSeconds, 0, 0.2);
        while (_tickAccumulator >= GameSimulation.FixedTickSeconds)
        {
            StepServerTick();
            _tickAccumulator -= GameSimulation.FixedTickSeconds;
        }
    }

    /// <summary>
    /// Advances exactly one authoritative 24 Hz simulation tick and broadcasts WorldSnapshot + ReliableEvents.
    /// Useful for both realtime Update() and deterministic integration tests.
    /// </summary>
    public void StepServerTick()
    {
        if (Simulation == null) return;

        var frames = new List<InputFrame>(Simulation.Players.Count);
        foreach (var p in Simulation.Players)
        {
            InputButtons btns = InputButtons.None;
            if (_localInputs.TryGetValue(p.PlayerNr, out var localB))
            {
                btns = localB;
            }
            else
            {
                foreach (var cl in _clientsByPeerId.Values)
                {
                    if (cl.PlayerId == p.PlayerNr)
                    {
                        btns = cl.LatestButtons;
                        break;
                    }
                }
            }
            frames.Add(new InputFrame(Simulation.Tick, p.PlayerNr, btns));
        }

        Simulation.Step(frames);
        LatestSnapshot = WorldSnapshot.CaptureFrom(Simulation);

        byte[] snapBytes = SnapshotSerializer.WriteWorldSnapshot(LatestSnapshot);
        Broadcast(snapBytes, DeliveryMethod.Unreliable);

        if (Simulation.LastTickEvents.Count > 0)
        {
            byte[] evBytes = SnapshotSerializer.WriteReliableEvents(Simulation.LastTickEvents);
            Broadcast(evBytes, DeliveryMethod.ReliableOrdered);
        }
    }

    private void OnConnectionRequest(ConnectionRequest req)
    {
        int totalPlayers = _localPlayers.Count + _clientsByPeerId.Count;
        if (totalPlayers >= NetConfig.MaxPlayers)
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
            _telemetry?.Log(Simulation?.Tick ?? 0, "network", "peer_disconnected", TelemetrySeverity.Info, cl.PlayerId,
                data: new Dictionary<string, object?> { ["reason"] = info.Reason.ToString() });
            BroadcastLobby();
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
                    var (ver, name, charIdx, hash) = SnapshotSerializer.ReadHello(br);
                    if (ver != SnapshotSerializer.ProtocolVersion)
                    {
                        peer.Send(SnapshotSerializer.WriteWelcome(false, -1, MapId, RoundsToWin, _content.ContentHash,
                            $"Protocol mismatch (server v{SnapshotSerializer.ProtocolVersion}, client v{ver})"), DeliveryMethod.ReliableOrdered);
                        return;
                    }
                    if (!string.IsNullOrEmpty(hash) && !string.Equals(hash, _content.ContentHash, StringComparison.OrdinalIgnoreCase))
                    {
                        peer.Send(SnapshotSerializer.WriteWelcome(false, -1, MapId, RoundsToWin, _content.ContentHash,
                            "Mod/Content mismatch! Make sure Host and Client have the same mods."), DeliveryMethod.ReliableOrdered);
                        return;
                    }

                    int assignedId = _nextPlayerId++;
                    var client = new ConnectedClient
                    {
                        Peer = peer,
                        PlayerId = assignedId,
                        Name = string.IsNullOrWhiteSpace(name) ? $"Player {assignedId}" : name.Trim(),
                        CharacterIndex = Math.Clamp(charIdx, 1, 8),
                        Team = 0,
                        Ready = false
                    };
                    _clientsByPeerId[peer.Id] = client;

                    peer.Send(SnapshotSerializer.WriteWelcome(true, assignedId, MapId, RoundsToWin, _content.ContentHash), DeliveryMethod.ReliableOrdered);
                    BroadcastLobby();

                    if (MatchRunning && LatestSnapshot != null)
                    {
                        peer.Send(SnapshotSerializer.WriteStartMatch(MapId, RoundsToWin), DeliveryMethod.ReliableOrdered);
                        peer.Send(SnapshotSerializer.WriteWorldSnapshot(LatestSnapshot), DeliveryMethod.ReliableOrdered);
                    }

                    Log($"Player '{client.Name}' joined as #{assignedId}");
                    _telemetry?.Log(Simulation?.Tick ?? 0, "network", "peer_joined", TelemetrySeverity.Info, assignedId,
                        data: new Dictionary<string, object?> { ["name"] = client.Name, ["char"] = client.CharacterIndex });
                    break;
                }

                case NetPacketType.LobbyAction:
                {
                    if (_clientsByPeerId.TryGetValue(peer.Id, out var cl))
                    {
                        var (charIdx, team, ready, name) = SnapshotSerializer.ReadLobbyAction(br);
                        cl.CharacterIndex = Math.Clamp(charIdx, 1, 8);
                        cl.Team = Math.Clamp(team, 0, 4);
                        cl.Ready = ready;
                        if (!string.IsNullOrWhiteSpace(name)) cl.Name = name.Trim();
                        BroadcastLobby();
                    }
                    break;
                }

                case NetPacketType.ClientInput:
                {
                    if (_clientsByPeerId.TryGetValue(peer.Id, out var cl))
                    {
                        var (frame, seq) = SnapshotSerializer.ReadClientInput(br);
                        if (seq >= cl.LastInputSequence)
                        {
                            cl.LastInputSequence = seq;
                            cl.LatestButtons = frame.Buttons;
                        }
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _telemetry?.Log(Simulation?.Tick ?? 0, "network", "packet_parse_error", TelemetrySeverity.Warn,
                data: new Dictionary<string, object?> { ["error"] = ex.Message });
        }
    }

    public void BroadcastLobby()
    {
        if (!_server.IsRunning) return;
        byte[] bytes = SnapshotSerializer.WriteLobbyUpdate(GetLobbySnapshot());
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
                // Auto-fragment via ReliableUnordered if modded map exceeds single UDP MTU
                effectiveMethod = DeliveryMethod.ReliableUnordered;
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
