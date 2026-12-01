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
/// sends 24 Hz InputFrames, buffers authoritative WorldSnapshots for smooth interpolation,
/// and reports RTT / packet loss / NET_DESYNC to TelemetryLogger.
/// </summary>
public sealed class GameClient : IDisposable
{
    private readonly GameContentRegistry _content;
    private readonly TelemetryLogger? _telemetry;
    private readonly EventBasedNetListener _listener = new();
    private readonly NetManager _net;
    private readonly List<SimEvent> _pendingEvents = new();

    private NetPeer? _serverPeer;
    private int _inputSequence;
    private double _lastSnapshotTime;
    private double _inputSendAccumulator;
    private double _rttSampleTimer;
    private bool _disposed;

    public ClientConnectionState ConnectionState { get; private set; } = ClientConnectionState.Disconnected;
    public string RejectOrDisconnectReason { get; private set; } = string.Empty;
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

    public int PingMs => _serverPeer != null ? _serverPeer.Ping * 2 : 0;
    public int SnapshotsReceived { get; private set; }
    public int OutOfOrderDropped { get; private set; }
    public int DesyncCount { get; private set; }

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
        _pendingEvents.Clear();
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
        var frame = new InputFrame(tick, LocalPlayerId, buttons);
        _serverPeer.Send(SnapshotSerializer.WriteClientInput(frame, ++_inputSequence), DeliveryMethod.Unreliable);
    }

    public void Update(double dtSeconds, double nowSeconds, InputButtons? liveButtons = null)
    {
        if (!_net.IsRunning) return;
        _net.PollEvents();

        if (ConnectionState == ClientConnectionState.InMatch && liveButtons.HasValue)
        {
            _inputSendAccumulator += dtSeconds;
            if (_inputSendAccumulator >= GameSimulation.FixedTickSeconds)
            {
                _inputSendAccumulator %= GameSimulation.FixedTickSeconds;
                SendInputNow(liveButtons.Value);
            }
        }

        if (LatestSnapshot != null)
        {
            double elapsed = Math.Max(0, nowSeconds - _lastSnapshotTime);
            InterpolationAlpha = Math.Clamp(elapsed / GameSimulation.FixedTickSeconds, 0.0, 1.0);
        }

        _rttSampleTimer += dtSeconds;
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
            RejectOrDisconnectReason = $"Disconnected: {info.Reason}";
            ConnectionState = ClientConnectionState.Disconnected;
        }
        _serverPeer = null;
        _telemetry?.Log(LatestSnapshot?.Tick ?? 0, "network", "client_disconnected", TelemetrySeverity.Info, LocalPlayerId,
            data: new Dictionary<string, object?> { ["reason"] = info.Reason.ToString() });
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
                    ConnectionState = ClientConnectionState.InLobby;
                    _telemetry?.Log(0, "network", "client_welcomed", TelemetrySeverity.Info, pid,
                        data: new Dictionary<string, object?> { ["map"] = mapId, ["rounds"] = rounds });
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
                    _pendingEvents.Clear();
                    ConnectionState = ClientConnectionState.InMatch;
                    break;
                }

                case NetPacketType.ReturnToLobby:
                {
                    ConnectionState = ClientConnectionState.InLobby;
                    PreviousSnapshot = null;
                    LatestSnapshot = null;
                    break;
                }

                case NetPacketType.WorldSnapshot:
                {
                    var snap = SnapshotSerializer.ReadWorldSnapshot(br);
                    if (LatestSnapshot != null && snap.Tick < LatestSnapshot.Tick)
                    {
                        // Ignore stale out-of-order UDP snapshots unless a fresh round reset tick to 0
                        if (LatestSnapshot.Tick - snap.Tick < 24)
                        {
                            OutOfOrderDropped++;
                            return;
                        }
                    }

                    if (LatestSnapshot != null && snap.Tick - LatestSnapshot.Tick > 48)
                    {
                        DesyncCount++;
                        _telemetry?.Log(snap.Tick, "anomaly", "NET_DESYNC", TelemetrySeverity.Warn, LocalPlayerId,
                            data: new Dictionary<string, object?>
                            {
                                ["prevTick"] = LatestSnapshot.Tick,
                                ["newTick"] = snap.Tick,
                                ["pingMs"] = PingMs
                            });
                    }

                    PreviousSnapshot = LatestSnapshot ?? snap;
                    LatestSnapshot = snap;
                    SnapshotsReceived++;
                    _lastSnapshotTime = Environment.TickCount64 / 1000.0;
                    if (ConnectionState == ClientConnectionState.InLobby)
                        ConnectionState = ClientConnectionState.InMatch;
                    break;
                }

                case NetPacketType.ReliableEvents:
                {
                    var evs = SnapshotSerializer.ReadReliableEvents(br);
                    _pendingEvents.AddRange(evs);
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _telemetry?.Log(LatestSnapshot?.Tick ?? 0, "network", "client_packet_error", TelemetrySeverity.Warn, LocalPlayerId,
                data: new Dictionary<string, object?> { ["error"] = ex.Message });
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
    }
}
