using System.Diagnostics;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Net;

int port = NetConfig.DefaultGamePort;
string mapId = "storage";
int rounds = 5;
string roomName = "Superfighters Dedicated";
int minPlayers = 2;
int botCount = 0;
bool startLoadout = true;
BotDifficultyPreset botDifficulty = BotDifficultyPreset.Normal;

for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[i + 1], out int p)) port = Math.Clamp(p, 1, 65535);
    else if (args[i] == "--map" && i + 1 < args.Length) mapId = args[i + 1];
    else if (args[i] == "--rounds" && i + 1 < args.Length && int.TryParse(args[i + 1], out int r)) rounds = Math.Clamp(r, 1, 99);
    else if (args[i] == "--name" && i + 1 < args.Length) roomName = args[i + 1];
    else if (args[i] == "--min-players" && i + 1 < args.Length && int.TryParse(args[i + 1], out int mp)) minPlayers = Math.Clamp(mp, 1, 8);
    else if (args[i] == "--bots" && i + 1 < args.Length && int.TryParse(args[i + 1], out int bc)) botCount = Math.Clamp(bc, 0, 7);
    else if (args[i] == "--bot-difficulty" && i + 1 < args.Length && Enum.TryParse<BotDifficultyPreset>(args[i + 1], ignoreCase: true, out var bd)) botDifficulty = bd;
    else if (args[i] == "--no-start-loadout") startLoadout = false;
}

string root = FindRoot();
string contentBase = Path.Combine(root, "content", "base");
string modsDir = Path.Combine(root, "mods");
string assetsDir = Directory.Exists(Path.Combine(root, "assets"))
    ? Path.Combine(root, "assets")
    : Path.Combine(root, "decompiled", "assets");
string logsDir = Path.Combine(root, "logs");
Directory.CreateDirectory(modsDir);
Directory.CreateDirectory(logsDir);

var loader = new ModLoader();
var registry = loader.Load(contentBase, modsDir, assetsDir);

if (!string.Equals(mapId, "random", StringComparison.OrdinalIgnoreCase) && !registry.Maps.ContainsKey(mapId))
{
    Console.Error.WriteLine($"Map '{mapId}' not found. Available: random, {string.Join(", ", registry.Maps.Keys)}");
    return 1;
}

using var telemetry = new TelemetryLogger(logsDir, "dedicated_server")
{
    ModeLabel = "dedicated-server",
    MapId = mapId
};

using var server = new HostServer(registry, telemetry)
{
    RoomName = roomName,
    MapId = mapId,
    RoundsToWin = rounds,
    GiveDefaultStartLoadout = startLoadout,
    BotDifficulty = botDifficulty
};
server.OnLog += msg => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");

if (!server.Start(port, enableLanBeacon: true))
{
    Console.Error.WriteLine($"Failed to bind UDP port {port}.");
    return 2;
}

for (int b = 0; b < botCount; b++)
    server.AddBot();

Console.WriteLine("==========================================================");
Console.WriteLine($"  SUPERFIGHTERS DEDICATED SERVER (v0.6.2)");
Console.WriteLine($"  Room: {roomName} | Map: {mapId} | First to {rounds} | Bots: {botCount} ({botDifficulty}) | StartLoadout: {(startLoadout ? "PISTOL+3GREN" : "NONE")}");
Console.WriteLine($"  UDP Port: {port} | ContentHash: {registry.ContentHash[..12]}");
foreach (var ip in NetConfig.GetLocalIpv4Addresses())
{
    string tag = ip.IsRadminVpn ? "[RADMIN VPN]" : "[LAN]";
    Console.WriteLine($"  Connect {tag}: {ip.IpAddress}:{port}  ({ip.AdapterName})");
}
Console.WriteLine("  Press Ctrl+C to stop cleanly and write logs/latest_summary.md.");
Console.WriteLine("==========================================================");

bool running = true;
Console.CancelKeyPress += (_, e) => { e.Cancel = true; running = false; };

var sw = Stopwatch.StartNew();
double lastTime = sw.Elapsed.TotalSeconds;
double rematchTimer = 0;

while (running)
{
    double now = sw.Elapsed.TotalSeconds;
    double dt = Math.Clamp(now - lastTime, 0, 0.1);
    lastTime = now;

    server.Update(dt);

    // Auto-start when at least 1 human is connected, total >= max(2, minPlayers), and all players ready
    if (!server.MatchRunning)
    {
        var lobby = server.GetLobbySnapshot();
        int required = Math.Max(2, minPlayers);
        if (server.ConnectedClientCount >= 1 && lobby.Players.Count >= required && lobby.Players.All(p => p.Ready))
        {
            server.StartMatch(startWithCountdown: true);
        }
    }
    else if (server.Simulation?.Phase == RoundPhase.MatchOver)
    {
        rematchTimer += dt;
        if (rematchTimer >= 5.0)
        {
            rematchTimer = 0;
            server.ReturnToLobby();
        }
    }
    else if (server.ConnectedClientCount == 0)
    {
        server.ReturnToLobby();
    }

    Thread.Sleep(5);
}

Console.WriteLine("Shutting down dedicated server...");
return 0;

static string FindRoot()
{
    foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
    {
        var dir = new DirectoryInfo(start);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "content", "base")))
                return dir.FullName;
            dir = dir.Parent;
        }
    }
    return Directory.GetCurrentDirectory();
}
