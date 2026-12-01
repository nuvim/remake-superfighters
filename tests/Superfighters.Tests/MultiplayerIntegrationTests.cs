using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Net;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Layer 5 Verification: Real LiteNetLib UDP multiplayer integration tests:
/// 1. HostServer + 4 real GameClients over UDP loopback with simulated 50-100ms latency & 2% packet loss
///    playing 3 full rounds cleanly with synchronized combat, explosions, and scoreboard.
/// 2. ContentHash mismatch rejection on handshake.
/// 3. LAN / Radmin VPN UDP room discovery (LanRoomBeacon <-> LanRoomBrowser).
/// </summary>
public sealed class MultiplayerIntegrationTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    [Fact]
    public void HostAndFourClientsPlayThreeFullRoundsUnder100msLatencyAnd2PercentLoss()
    {
        var reg = LoadBase();

        using var server = new HostServer(reg)
        {
            RoomName = "IntegrationTestRoom",
            MapId = "storage",
            RoundsToWin = 3,
            SimulateLatency = true,
            SimulationMinLatency = 50,
            SimulationMaxLatency = 100,
            SimulatePacketLoss = true,
            SimulationPacketLossChance = 2
        };

        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        int port = server.Port;
        Assert.True(port > 0);

        var clients = new GameClient[4];
        try
        {
            for (int i = 0; i < 4; i++)
            {
                clients[i] = new GameClient(reg)
                {
                    SimulateLatency = true,
                    SimulationMinLatency = 50,
                    SimulationMaxLatency = 100,
                    SimulatePacketLoss = true,
                    SimulationPacketLossChance = 2
                };
                Assert.True(clients[i].Connect("127.0.0.1", port, $"Fighter{i + 1}", characterIndex: i + 1));
            }

            // 1. Wait for all 4 clients to complete UDP handshake + Welcome
            PollUntil(server, clients, () => clients.All(c => c.ConnectionState == ClientConnectionState.InLobby), timeoutMs: 5000);
            Assert.All(clients, c => Assert.Equal(ClientConnectionState.InLobby, c.ConnectionState));
            Assert.Equal(4, server.ConnectedClientCount);

            // 2. Clients choose characters, teams (solo = 0), and mark Ready
            for (int i = 0; i < 4; i++)
                clients[i].SendLobbyAction(characterIndex: i + 1, team: 0, ready: true);

            PollUntil(server, clients, () =>
                clients.All(c => c.Lobby != null && c.Lobby.Players.Count == 4 && c.Lobby.Players.All(p => p.Ready)),
                timeoutMs: 4000);

            Assert.All(clients, c => Assert.Equal(4, c.Lobby!.Players.Count));

            // 3. Start match & drive 3 complete rounds over real impaired UDP
            server.StartMatch(seedOverride: 20260601UL, startWithCountdown: false);
            PollUntil(server, clients, () => clients.All(c => c.ConnectionState == ClientConnectionState.InMatch), timeoutMs: 4000);

            int roundsCompleted = 0;
            int safetyIterations = 0;

            while (roundsCompleted < 3 && safetyIterations < 900)
            {
                safetyIterations++;

                // Pump real UDP packets + advance authoritative 24 Hz tick
                for (int i = 0; i < clients.Length; i++)
                {
                    InputButtons btns = (safetyIterations + i * 7) % 20 < 10 ? InputButtons.Right : InputButtons.Left;
                    if (safetyIterations % 15 == i) btns |= InputButtons.Jump;
                    if (safetyIterations % 9 == i) btns |= InputButtons.Melee;
                    clients[i].SendInputNow(btns);
                }

                server.StepServerTick();

                // Periodically conclude each round cleanly via authoritative combat/explosion so all 3 rounds finish fast
                var sim = server.Simulation!;
                if (sim.Phase == RoundPhase.Playing && (sim.Tick % 55 == 35))
                {
                    var pWinner = sim.Players[0];
                    pWinner.GiveWeapon("SNIPER");
                    foreach (var other in sim.Players.Skip(1))
                    {
                        if (other.State.Hp > 0 && !other.State.IgnoreMe)
                        {
                            other.ExplosionHit(0, 4.0, 120.0);
                        }
                    }
                }

                PumpOnce(server, clients, sleepMs: 6);

                if (sim.Phase == RoundPhase.MatchOver)
                {
                    roundsCompleted = 3;
                    break;
                }
                roundsCompleted = Math.Max(roundsCompleted, sim.RoundNumber - 1);
            }

            // Let final snapshots propagate through simulated 100ms latency
            for (int f = 0; f < 45; f++)
            {
                server.StepServerTick();
                PumpOnce(server, clients, sleepMs: 10);
            }

            Assert.Equal(RoundPhase.MatchOver, server.Simulation!.Phase);
            Assert.Equal(3, server.Simulation.RoundNumber);
            Assert.Equal(0, server.Simulation.Watchdog.ErrorCount);

            // Verify all 4 remote clients stayed connected, received continuous snapshots, and saw MatchOver + 3 wins
            foreach (var cl in clients)
            {
                Assert.Equal(ClientConnectionState.InMatch, cl.ConnectionState);
                Assert.NotNull(cl.LatestSnapshot);
                Assert.True(cl.SnapshotsReceived >= 30, $"Client {cl.PlayerName} only received {cl.SnapshotsReceived} snapshots");
                Assert.Equal(RoundPhase.MatchOver, cl.LatestSnapshot!.Phase);
                Assert.Equal(3, cl.LatestSnapshot.RoundNumber);
                Assert.Contains(cl.LatestSnapshot.Players, p => p.Wins >= 3);
            }
        }
        finally
        {
            foreach (var c in clients) c?.Dispose();
        }
    }

    [Fact]
    public void ClientWithMismatchedContentHashIsRejectedCleanly()
    {
        var serverReg = LoadBase();
        var clientReg = LoadBase();
        // Simulate client having different mods installed
        typeof(GameContentRegistry).GetProperty(nameof(GameContentRegistry.ContentHash))!
            .SetValue(clientReg, "DIFFERENT_MOD_HASH_999999");

        using var server = new HostServer(serverReg);
        Assert.True(server.Start(port: 0, enableLanBeacon: false));

        using var badClient = new GameClient(clientReg);
        Assert.True(badClient.Connect("127.0.0.1", server.Port, "ModMismatchPlayer"));

        PollUntil(server, new[] { badClient }, () => badClient.ConnectionState == ClientConnectionState.Rejected, timeoutMs: 3000);

        Assert.Equal(ClientConnectionState.Rejected, badClient.ConnectionState);
        Assert.Contains("Mod/Content mismatch", badClient.RejectOrDisconnectReason);
        Assert.Equal(0, server.ConnectedClientCount);
    }

    [Fact]
    public void LanDiscoveryBeaconAdvertisesRoomToBrowser()
    {
        using var browser = new LanRoomBrowser();
        browser.Start(0); // Ephemeral port so parallel tests never collide
        Assert.True(browser.IsListening, $"LanRoomBrowser failed to bind: {browser.LastError}");
        Assert.True(browser.BoundPort > 0);

        using var beacon = new LanRoomBeacon(browser.BoundPort);

        List<DiscoveredRoom> found = new();
        for (int attempt = 0; attempt < 30; attempt++)
        {
            beacon.MaybeAnnounce("RadminTestSala", "storage", 7777, 2, 8, false, "ABC123", intervalSeconds: 0.05);
            Thread.Sleep(50);
            found = browser.GetActiveRooms();
            if (found.Any(r => r.RoomName == "RadminTestSala")) break;
        }

        Assert.Contains(found, r => r.RoomName == "RadminTestSala" && r.MapId == "storage" && r.GamePort == 7777 && r.PlayerCount == 2);
    }

    private static void PumpOnce(HostServer server, GameClient[] clients, int sleepMs = 10)
    {
        server.Update(0);
        double now = Environment.TickCount64 / 1000.0;
        for (int i = 0; i < clients.Length; i++)
            clients[i].Update(0.016, now);
        Thread.Sleep(sleepMs);
    }

    private static void PollUntil(HostServer server, GameClient[] clients, Func<bool> condition, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            PumpOnce(server, clients, sleepMs: 12);
        }
    }
}
