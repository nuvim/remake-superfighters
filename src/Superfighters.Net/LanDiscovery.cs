using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Superfighters.Net;

public sealed class DiscoveredRoom
{
    public string Magic { get; set; } = "SF01";
    public string RoomName { get; set; } = "Superfighters Room";
    public string MapId { get; set; } = "storage";
    public int GamePort { get; set; } = NetConfig.DefaultGamePort;
    public int PlayerCount { get; set; }
    public int MaxPlayers { get; set; } = NetConfig.MaxPlayers;
    public bool InMatch { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public string HostIp { get; set; } = string.Empty;
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// UDP room advertiser broadcasting across 255.255.255.255 AND every active subnet broadcast
/// (including Radmin VPN virtual adapters) so friends automatically see open rooms.
/// </summary>
public sealed class LanRoomBeacon : IDisposable
{
    private readonly Socket _socket;
    private readonly int _discoveryPort;
    private DateTime _lastBroadcastUtc = DateTime.MinValue;
    private bool _disposed;

    public LanRoomBeacon(int discoveryPort = NetConfig.DefaultDiscoveryPort)
    {
        _discoveryPort = discoveryPort;
        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
    }

    public void MaybeAnnounce(string roomName, string mapId, int gamePort, int playerCount, int maxPlayers, bool inMatch, string contentHash, double intervalSeconds = 1.0)
    {
        if (_disposed) return;
        if ((DateTime.UtcNow - _lastBroadcastUtc).TotalSeconds < intervalSeconds) return;
        _lastBroadcastUtc = DateTime.UtcNow;

        var payload = new DiscoveredRoom
        {
            Magic = "SF01",
            RoomName = roomName,
            MapId = mapId,
            GamePort = gamePort,
            PlayerCount = playerCount,
            MaxPlayers = maxPlayers,
            InMatch = inMatch,
            ContentHash = contentHash
        };

        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var targets = NetConfig.GetBroadcastAddresses();
        targets.Add(IPAddress.Loopback);
        foreach (var target in targets)
        {
            try
            {
                _socket.SendTo(bytes, new IPEndPoint(target, _discoveryPort));
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _socket.Close(); _socket.Dispose(); } catch { }
    }
}

/// <summary>
/// Listens for LAN / Radmin VPN room broadcasts on UDP port 7778 (with ReuseAddress so host & client can coexist)
/// using a dedicated background thread (immune to ThreadPool saturation).
/// </summary>
public sealed class LanRoomBrowser : IDisposable
{
    private readonly ConcurrentDictionary<string, DiscoveredRoom> _rooms = new();
    private Socket? _socket;
    private Thread? _listenThread;
    private volatile bool _running;
    private bool _disposed;

    public bool IsListening => _running;
    public int BoundPort { get; private set; }
    public string? LastError { get; private set; }

    public void Start(int discoveryPort = NetConfig.DefaultDiscoveryPort)
    {
        if (_socket != null) return;
        try
        {
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
            sock.ReceiveTimeout = 200;
            sock.Bind(new IPEndPoint(IPAddress.Any, discoveryPort));

            BoundPort = ((IPEndPoint)sock.LocalEndPoint!).Port;
            _socket = sock;
            _running = true;
            _listenThread = new Thread(ReceiveLoop)
            {
                IsBackground = true,
                Name = "SF-LanRoomBrowser"
            };
            _listenThread.Start();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _running = false;
        }
    }

    private void ReceiveLoop()
    {
        byte[] buffer = new byte[4096];
        EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);

        while (_running && _socket != null)
        {
            try
            {
                int received = _socket.ReceiveFrom(buffer, ref remoteEp);
                if (received <= 0) continue;

                string json = Encoding.UTF8.GetString(buffer, 0, received);
                var room = JsonSerializer.Deserialize<DiscoveredRoom>(json);
                if (room != null && room.Magic == "SF01")
                {
                    room.HostIp = ((IPEndPoint)remoteEp).Address.ToString();
                    room.LastSeenUtc = DateTime.UtcNow;
                    string key = $"{room.HostIp}:{room.GamePort}";
                    _rooms[key] = room;
                }
            }
            catch (SocketException sex) when (sex.SocketErrorCode == SocketError.TimedOut)
            {
                // Expected periodic timeout so shutdown is responsive
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (!_running) break;
            }
            catch
            {
            }
        }
    }

    public List<DiscoveredRoom> GetActiveRooms()
    {
        var cutoff = DateTime.UtcNow.AddSeconds(-4.5);
        foreach (var kv in _rooms)
        {
            if (kv.Value.LastSeenUtc < cutoff)
                _rooms.TryRemove(kv.Key, out _);
        }
        return _rooms.Values
            .OrderBy(r => r.RoomName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _running = false;
        try { _socket?.Close(); _socket?.Dispose(); } catch { }
        try { _listenThread?.Join(500); } catch { }
    }
}
