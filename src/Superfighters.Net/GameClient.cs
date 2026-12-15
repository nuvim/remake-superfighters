using LiteNetLib;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Telemetry;

namespace Superfighters.Net;

public enum ClientConnectionState
{
    Disconnected,
    Connecting,
    InLobby,
    InMatch,
    Rejected
}

/// <summary>
/// LiteNetLib UDP game client: connects to HostServer (LAN, Radmin VPN, or Direct IP:Port),
/// sends 24 Hz redundant input batches (last 3 ticks so packet loss never eats edge taps),
/// interpolates authoritative WorldSnapshots smoothly at 60-144 FPS using a monotonic dt accumulator,
/// and reports RTT / packet loss / NET_DESYNC to TelemetryLogger.
/// </summary>
public sealed class GameClient : IDisposable
{
    private const double ConnectTimeoutSeconds = 6.0;
    private const int InputRedundancyCount = 3;

    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly EventBasedNetListener _listener = new();
    private readonly NetManager _net;
    private readonly List<SimEvent> _pendingEvents = new(32);
    private readonly Queue<string> _pendingNotices = new();
    private readonly (int Sequence, int Tick, InputButtons Buttons)[] _inputHistory = new (int, int, InputButtons)[InputRedundancyCount];

    private NetPeer? _serverPeer;
    private int _inputSequence;
    private int _inputHistoryCount;
    private double _sinceLastSnapshot;
    private double _snapshotIntervalSmooth = GameSimulation.FixedTickSeconds;
    private double _jitterSmooth;
    private double _keyframeRequestCooldown;
    private WorldSnapshot? _keyframeBaseline;
    private double _connectingElapsed;
    private double _inputSendAccumulator;
    private double _rttSampleTimer;
    private bool _disposed;

    public ClientConnectionState ConnectionState { get; private set; } = ClientConnectionState.Disconnected;
    public string RejectOrDisconnectReason { get; private set; } = string.Empty;
    public string ConnectedEndpointLabel { get; private set; } = string.Empty;
    public int LocalPlayerId { get; private set; } = -1;
    public string PlayerName { get; set; } = "Fighter";
    public int SelectedCharacter { get; set; } = 1;
    public int SelectedTeam { get; set; }
    public bool IsReady { get; set; }

    public string MapId { get; private set; } = "storage";
    public int RoundsToWin { get; private set; } = 5;
    public LobbyStateSnapshot? Lobby { get; private set; }
    public WorldSnapshot? PreviousSnapshot { get; private set; }
    public WorldSnapshot? LatestSnapshot { get; private set; }
    public double InterpolationAlpha { get; private set; } = 1.0;
    public double ConnectingElapsedSeconds => _connectingElapsed;

    public bool IsSpectating
    {
        get
        {
            if (ConnectionState != ClientConnectionState.InMatch || LatestSnapshot == null || LocalPlayerId < 0)
                return false;
            var players = LatestSnapshot.Players;
            for (int i = 0; i < players.Count; i++)
                if (players[i].PlayerId == LocalPlayerId) return false;
            return true;
        }
    }

    public int PingMs => _serverPeer != null ? _serverPeer.Ping * 2 : 0;
    public int SnapshotsReceived { get; private set; }
    public int DeltaSnapshotsReceived { get; private set; }
    public int KeyframesRequested { get; private set; }
    public int OutOfOrderDropped { get; private set; }
    public int DesyncCount { get; private set; }

    /// <summary>
    /// Optional input consumer called ONLY when the 24 Hz network input send fires,
    /// ensuring 60 FPS render frames never wipe InputEdgeLatch before transmission.
    /// </summary>
    public Func<int, int, InputButtons>? InputProvider { get; set; }

    // Network condition simulation hooks for automated testing (Layer 5)
    public bool SimulateLatency { get => _net.SimulateLatency; set => _net.SimulateLatency = value; }
    public int SimulationMinLatency { get => _net.SimulationMinLatency; set => _net.SimulationMinLatency = value; }
    public int SimulationMaxLatency { get => _net.SimulationMaxLatency; set => _net.SimulationMaxLatency = value; }
    public bool SimulatePacketLoss { get => _net.SimulatePacketLoss; set => _net.SimulatePacketLoss = value; }
    public int SimulationPacketLossChance { get => _net.SimulationPacketLossChance; set => _net.SimulationPacketLossChance = value; }

    public GameClient(GameContentRegistry content, TelemetryLogger? telemetry = null)
    {
        _content = content;
        _telemetry = telemetry;
        _net = new NetManager(_listener)
        {
            AutoRecycle = true,
            UpdateTime = 15,
            DisconnectTimeout = 10000
        };

        _listener.PeerConnectedEvent += OnConnected;
        _listener.PeerDisconnectedEvent += OnDisconnected;
        _listener.NetworkReceiveEvent += OnNetworkReceive;
    }

    public bool Connect(string host, int port, string playerName, int characterIndex = 1)
    {
        Disconnect();
        PlayerName = string.IsNullOrWhiteSpace(playerName) ? "Fighter" : playerName.Trim();
        SelectedCharacter = Math.Clamp(characterIndex, 1, 8);
        RejectOrDisconnectReason = string.Empty;
        ConnectedEndpointLabel = $"{host}:{port}";
        _connectingElapsed = 0;
        _inputHistoryCount = 0;
        _inputSequence = 0;
        _sinceLastSnapshot = 0;
        _snapshotIntervalSmooth = GameSimulation.FixedTickSeconds;
        _jitterSmooth = 0;
        _keyframeRequestCooldown = 0;
        _keyframeBaseline = null;
        ConnectionState = ClientConnectionState.Connecting;

        if (!_net.Start()) return false;
        _serverPeer = _net.Connect(host, port, NetConfig.ConnectionKey);
        return _serverPeer != null;
    }

    public void Disconnect()
    {
        if (_net.IsRunning) _net.Stop();
        _serverPeer = null;
        ConnectionState = ClientConnectionState.Disconnected;
        LocalPlayerId = -1;
        Lobby = null;
        PreviousSnapshot = null;
        LatestSnapshot = null;
        _keyframeBaseline = null;
        _inputHistoryCount = 0;
        _sinceLastSnapshot = 0;
        _jitterSmooth = 0;
        _keyframeRequestCooldown = 0;
        _connectingElapsed = 0;
        _pendingEvents.Clear();
        _pendingNotices.Clear();
    }

    public void SendLobbyAction(int characterIndex, int team, bool ready, string? name = null)
    {
        SelectedCharacter = Math.Clamp(characterIndex, 1, 8);
        SelectedTeam = Math.Clamp(team, 0, 4);
        IsReady = ready;
        if (!string.IsNullOrWhiteSpace(name)) PlayerName = name.Trim();

        if (_serverPeer != null && _serverPeer.ConnectionState == LiteNetLib.ConnectionState.Connected)
        {
            _serverPeer.Send(
                SnapshotSerializer.WriteLobbyAction(SelectedCharacter, SelectedTeam, IsReady, PlayerName),
                DeliveryMethod.ReliableOrdered);
        }
    }

    public void SendInputNow(InputButtons buttons)
    {
        if (_serverPeer == null || _serverPeer.ConnectionState != LiteNetLib.ConnectionState.Connected || LocalPlayerId < 0)
            return;
        int tick = LatestSnapshot?.Tick ?? 0;
        int seq = ++_inputSequence;

        if (_inputHistoryCount < InputRedundancyCount)
        {
            _inputHistory[_inputHistoryCount++] = (seq, tick, buttons);
        }
        else
        {
            for (int i = 1; i < InputRedundancyCount; i++)
                _inputHistory[i - 1] = _inputHistory[i];
            _inputHistory[InputRedundancyCount - 1] = (seq, tick, buttons);
        }

        var (pktBuf, pktLen) = SnapshotSerializer.WriteClientInputBatchBuffer(LocalPlayerId, _inputHistory.AsSpan(0, _inputHistoryCount));
        _serverPeer.Send(pktBuf, 0, pktLen, DeliveryMethod.Unreliable);
    }

    public void Update(double dtSeconds, double nowSeconds = 0, InputButtons? liveButtons = null)
    {
        _ = nowSeconds; // Interpolation uses monotonic dt accumulator (immune to caller clock-epoch differences)
        if (!_net.IsRunning) return;
        double clampedDt = Math.Clamp(dtSeconds, 0.0, 0.1);

        _net.PollEvents();

        if (ConnectionState == ClientConnectionState.Connecting)
        {
            _connectingElapsed += clampedDt;
            if (_connectingElapsed >= ConnectTimeoutSeconds)
            {
                RejectOrDisconnectReason = $"Tempo esgotado ao conectar em {ConnectedEndpointLabel}. Verifique IP/porta, Radmin VPN ou Firewall UDP.";
                if (_net.IsRunning) _net.Stop();
                _serverPeer = null;
                ConnectionState = ClientConnectionState.Disconnected;
                return;
            }
        }

        if (ConnectionState == ClientConnectionState.InMatch && (InputProvider != null || liveButtons.HasValue))
        {
            _inputSendAccumulator = Math.Min(_inputSendAccumulator + clampedDt, GameSimulation.FixedTickSeconds * 3.0);
            while (_inputSendAccumulator >= GameSimulation.FixedTickSeconds)
            {
                _inputSendAccumulator -= GameSimulation.FixedTickSeconds;
                InputButtons toSend = InputProvider != null
                    ? InputProvider(LatestSnapshot?.Tick ?? 0, LocalPlayerId)
                    : liveButtons!.Value;
                SendInputNow(toSend);
            }
        }

        if (_keyframeRequestCooldown > 0)
            _keyframeRequestCooldown = Math.Max(0.0, _keyframeRequestCooldown - clampedDt);

        if (LatestSnapshot != null)
        {
            _sinceLastSnapshot += clampedDt;
            // Adaptive jitter buffer: stays near 1 tick on clean LAN/Radmin, widens smoothly up to 2 ticks on bursty Wi-Fi
            double targetDenom = _snapshotIntervalSmooth + _jitterSmooth * 0.6;
            double denom = Math.Clamp(targetDenom, GameSimulation.FixedTickSeconds * 0.85, GameSimulation.FixedTickSeconds * 2.25);
            InterpolationAlpha = Math.Clamp(_sinceLastSnapshot / denom, 0.0, 1.0);
        }

        _rttSampleTimer += clampedDt;
        if (_rttSampleTimer >= 1.0 && _serverPeer != null && _serverPeer.ConnectionState == LiteNetLib.ConnectionState.Connected)
        {
            _rttSampleTimer = 0;
            _telemetry?.RecordNetworkRtt(PingMs);
        }
    }

    public List<SimEvent> DrainPendingEvents()
    {
        if (_pendingEvents.Count == 0) return new List<SimEvent>();
        var copy = new List<SimEvent>(_pendingEvents);
        _pendingEvents.Clear();
        return copy;
    }

    public void DrainPendingEvents(List<SimEvent> destination)
    {
        if (_pendingEvents.Count == 0) return;
        destination.AddRange(_pendingEvents);
        _pendingEvents.Clear();
    }

    public string? ConsumeNotice() => _pendingNotices.Count > 0 ? _pendingNotices.Dequeue() : null;

    private void OnConnected(NetPeer peer)
    {
        _serverPeer = peer;
        peer.Send(
            SnapshotSerializer.WriteHello(PlayerName, SelectedCharacter, _content.ContentHash),
            DeliveryMethod.ReliableOrdered);
    }

    private void OnDisconnected(NetPeer peer, DisconnectInfo info)
    {
        if (ConnectionState != ClientConnectionState.Rejected)
        {
            RejectOrDisconnectReason = info.Reason switch
            {
                DisconnectReason.ConnectionRejected => "Conexao recusada (sala cheia ou versao incompativel).",
                DisconnectReason.Timeout => "Conexao perdida com o Host (timeout).",
                DisconnectReason.RemoteConnectionClose => "O Host encerrou a sala.",
                _ => $"Desconectado: {info.Reason}"
            };
            ConnectionState = ClientConnectionState.Disconnected;
        }
        _serverPeer = null;
        if (_telemetry != null)
        {
            _telemetry.Log(LatestSnapshot?.Tick ?? 0, "network", "client_disconnected", TelemetrySeverity.Info, LocalPlayerId,
                data: new Dictionary<string, object?> { ["reason"] = info.Reason.ToString() });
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
                case NetPacketType.Welcome:
                {
                    var (accepted, pid, mapId, rounds, hash, reason) = SnapshotSerializer.ReadWelcome(br);
                    if (!accepted)
                    {
                        RejectOrDisconnectReason = reason;
                        ConnectionState = ClientConnectionState.Rejected;
                        peer.Disconnect();
                        return;
                    }
                    LocalPlayerId = pid;
                    MapId = mapId;
                    RoundsToWin = rounds;
                    _connectingElapsed = 0;
                    ConnectionState = ClientConnectionState.InLobby;
                    if (_telemetry != null)
                    {
                        _telemetry.Log(0, "network", "client_welcomed", TelemetrySeverity.Info, pid,
                            data: new Dictionary<string, object?> { ["map"] = mapId, ["rounds"] = rounds });
                    }
                    break;
                }

                case NetPacketType.LobbyUpdate:
                {
                    Lobby = SnapshotSerializer.ReadLobbyUpdate(br);
                    MapId = Lobby.MapId;
                    RoundsToWin = Lobby.RoundsToWin;
                    if (!Lobby.MatchRunning && ConnectionState == ClientConnectionState.InMatch)
                        ConnectionState = ClientConnectionState.InLobby;
                    break;
                }

                case NetPacketType.StartMatch:
                {
                    var (mapId, rounds) = SnapshotSerializer.ReadStartMatch(br);
                    MapId = mapId;
                    RoundsToWin = rounds;
                    PreviousSnapshot = null;
                    LatestSnapshot = null;
                    _keyframeBaseline = null;
                    _sinceLastSnapshot = 0;
                    _jitterSmooth = 0;
                    _keyframeRequestCooldown = 0;
                    _inputSendAccumulator = 0;
                    _inputHistoryCount = 0;
                    _pendingEvents.Clear();
                    ConnectionState = ClientConnectionState.InMatch;
                    break;
                }

                case NetPacketType.ReturnToLobby:
                {
                    ConnectionState = ClientConnectionState.InLobby;
                    IsReady = false;
                    PreviousSnapshot = null;
                    LatestSnapshot = null;
                    _keyframeBaseline = null;
                    _sinceLastSnapshot = 0;
                    _jitterSmooth = 0;
                    _keyframeRequestCooldown = 0;
                    break;
                }

                case NetPacketType.WorldSnapshot:
                {
                    var snap = SnapshotSerializer.ReadWorldSnapshot(br);
                    // Always store a newer or reset keyframe baseline (handles targeted RequestKeyframe replies cleanly)
                    if (_keyframeBaseline == null || snap.Tick >= _keyframeBaseline.Tick || _keyframeBaseline.Tick - snap.Tick >= 24)
                        _keyframeBaseline = snap;

                    AcceptReceivedSnapshot(snap, isDelta: false);
                    break;
                }

                case NetPacketType.WorldSnapshotDelta:
                {
                    var delta = SnapshotSerializer.ReadWorldSnapshotDelta(br);
                    bool haveExactBaseline = _keyframeBaseline != null && _keyframeBaseline.Tick == delta.BaselineTick;
                    if (!haveExactBaseline && _keyframeRequestCooldown <= 0 && _serverPeer != null)
                    {
                        _keyframeRequestCooldown = 0.5;
                        KeyframesRequested++;
                        _serverPeer.Send(
                            SnapshotSerializer.WriteRequestKeyframe(_keyframeBaseline?.Tick ?? -1),
                            DeliveryMethod.Unreliable);
                    }

                    // Even while waiting for a missed keyframe, apply delta onto LatestSnapshot so players/bullets/HUD never stall
                    var baseSnap = haveExactBaseline ? _keyframeBaseline : LatestSnapshot;
                    var reconstructed = WorldSnapshot.ApplyDelta(baseSnap, delta);
                    AcceptReceivedSnapshot(reconstructed, isDelta: true);
                    break;
                }

                case NetPacketType.ReliableEvents:
                {
                    var evs = SnapshotSerializer.ReadReliableEvents(br);
                    _pendingEvents.AddRange(evs);
                    break;
                }

                case NetPacketType.ServerNotice:
                {
                    string msg = SnapshotSerializer.ReadServerNotice(br);
                    if (!string.IsNullOrWhiteSpace(msg))
                        _pendingNotices.Enqueue(msg);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            if (_telemetry != null)
            {
                _telemetry.Log(LatestSnapshot?.Tick ?? 0, "network", "client_packet_error", TelemetrySeverity.Warn, LocalPlayerId,
                    data: new Dictionary<string, object?> { ["error"] = ex.Message });
            }
        }
    }

    private void AcceptReceivedSnapshot(WorldSnapshot snap, bool isDelta)
    {
        if (LatestSnapshot != null && snap.Tick < LatestSnapshot.Tick)
        {
            // Ignore stale out-of-order UDP snapshots unless a fresh match reset tick back near 0
            if (LatestSnapshot.Tick - snap.Tick < 24)
            {
                OutOfOrderDropped++;
                return;
            }
        }

        if (LatestSnapshot != null && snap.Tick - LatestSnapshot.Tick > 48)
        {
            DesyncCount++;
            if (_telemetry != null)
            {
                _telemetry.Log(snap.Tick, "anomaly", "NET_DESYNC", TelemetrySeverity.Warn, LocalPlayerId,
                    data: new Dictionary<string, object?>
                    {
                        ["prevTick"] = LatestSnapshot.Tick,
                        ["newTick"] = snap.Tick,
                        ["pingMs"] = PingMs
                    });
            }
        }

        if (LatestSnapshot != null && _sinceLastSnapshot > 0.005 && _sinceLastSnapshot < 0.2)
        {
            double dev = Math.Abs(_sinceLastSnapshot - GameSimulation.FixedTickSeconds);
            _jitterSmooth = _jitterSmooth * 0.85 + Math.Min(dev, GameSimulation.FixedTickSeconds) * 0.15;
            _snapshotIntervalSmooth = _snapshotIntervalSmooth * 0.8 + _sinceLastSnapshot * 0.2;
        }
        else
        {
            _snapshotIntervalSmooth = GameSimulation.FixedTickSeconds;
            _jitterSmooth *= 0.8;
        }

        PreviousSnapshot = LatestSnapshot ?? snap;
        LatestSnapshot = snap;
        SnapshotsReceived++;
        if (isDelta) DeltaSnapshotsReceived++;
        _sinceLastSnapshot = 0.0;
        InterpolationAlpha = 0.0;
        if (ConnectionState == ClientConnectionState.InLobby)
            ConnectionState = ClientConnectionState.InMatch;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
    }
}
