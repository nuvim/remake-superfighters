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

    [Fact]
    public void ClientInterpolationAlphaAdvancesWithProcessRelativeClock()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg);
        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        server.AddLocalHostPlayer("Host", 1, 0);

        using var client = new GameClient(reg);
        Assert.True(client.Connect("127.0.0.1", server.Port, "ClientRelClock", 2));
        PollUntil(server, new[] { client }, () => client.ConnectionState == ClientConnectionState.InLobby, timeoutMs: 3000);

        server.StartMatch(seedOverride: 7001UL, startWithCountdown: false);
        PollUntil(server, new[] { client }, () => client.ConnectionState == ClientConnectionState.InMatch && client.LatestSnapshot != null, timeoutMs: 3000);

        // Simulate Program.cs Stopwatch clock starting near 0.0s (NOT Environment.TickCount64 epoch!)
        server.StepServerTick();
        double processClock = 0.016;
        bool sawIntermediate = false;
        double maxAlpha = 0;
        for (int i = 0; i < 6; i++)
        {
            processClock += 0.012;
            client.Update(0.012, processClock);
            if (client.InterpolationAlpha > 0.05 && client.InterpolationAlpha < 0.99)
                sawIntermediate = true;
            maxAlpha = Math.Max(maxAlpha, client.InterpolationAlpha);
        }

        Assert.True(sawIntermediate || maxAlpha >= 0.9, $"Expected monotonic interpolation alpha progression, max={maxAlpha:F3}");
        Assert.True(maxAlpha >= 0.85, $"Expected InterpolationAlpha to approach 1.0 after ~72ms, got {maxAlpha:F3}");
    }

    [Fact]
    public void SnapshotSerializerCompactPaletteStaysBelowMtuAndPreservesFireAndTeamFields()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 7002UL, spawnDynamicObjects: true) { AutoManageRounds = false };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1, SpawnX = 160, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "P2", CharacterIndex = 2, Team = 2, SpawnX = 220, SpawnY = 272 }
        }, startWithCountdown: false);
        sim.Fires.AddFlame(180, 260, 0, ownerId: 0);
        for (int t = 0; t < 5; t++) sim.Step();

        var snap = WorldSnapshot.CaptureFrom(sim);
        snap.LastWinnerTeam = 2;
        if (snap.Fires.Count > 0)
        {
            snap.Fires[0].Id = 4242;
            snap.Fires[0].InAir = true;
        }

        byte[] bytes = SnapshotSerializer.WriteWorldSnapshot(snap);
        Assert.True(bytes.Length < 1200, $"Expected compact palette snapshot < 1200 bytes (UDP MTU), got {bytes.Length} bytes.");

        using var ms = new MemoryStream(bytes);
        using var br = new BinaryReader(ms);
        Assert.Equal((byte)NetPacketType.WorldSnapshot, br.ReadByte());
        var roundTrip = SnapshotSerializer.ReadWorldSnapshot(br);

        Assert.Equal(snap.Tick, roundTrip.Tick);
        Assert.Equal(2, roundTrip.LastWinnerTeam);
        Assert.Equal(snap.Players.Count, roundTrip.Players.Count);
        Assert.Equal(snap.Fires.Count, roundTrip.Fires.Count);
        if (roundTrip.Fires.Count > 0)
        {
            Assert.Equal(4242, roundTrip.Fires[0].Id);
            Assert.True(roundTrip.Fires[0].InAir);
        }

        // Verify 3-tick redundant input batch serialization round-trip
        var batch = new (int Seq, int Tick, InputButtons Buttons)[]
        {
            (10, 100, InputButtons.Right),
            (11, 101, InputButtons.Right | InputButtons.Jump),
            (12, 102, InputButtons.Melee)
        };
        byte[] inBytes = SnapshotSerializer.WriteClientInputBatch(1, batch);
        using var ims = new MemoryStream(inBytes);
        using var ibr = new BinaryReader(ims);
        Assert.Equal((byte)NetPacketType.ClientInput, ibr.ReadByte());
        var decoded = SnapshotSerializer.ReadClientInputBatch(ibr);
        Assert.Equal(1, decoded.PlayerId);
        Assert.Equal(3, decoded.Entries.Count);
        Assert.Equal(InputButtons.Right | InputButtons.Jump, decoded.Entries[1].Buttons);
    }

    [Fact]
    public void RedundantInputBatchRecoversEdgeTapWhenEarlierPacketsDropped()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg);
        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        server.AddLocalHostPlayer("Host", 1, 1);

        var listener = new LiteNetLib.EventBasedNetListener();
        var rawClient = new LiteNetLib.NetManager(listener) { AutoRecycle = true };
        try
        {
            int assignedId = -1;
            listener.PeerConnectedEvent += p =>
                p.Send(SnapshotSerializer.WriteHello("RawClient", 2, reg.ContentHash), LiteNetLib.DeliveryMethod.ReliableOrdered);
            listener.NetworkReceiveEvent += (_, reader, _, _) =>
            {
                byte[] data = reader.GetRemainingBytes();
                if (data.Length == 0) return;
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                if ((NetPacketType)br.ReadByte() == NetPacketType.Welcome)
                {
                    var w = SnapshotSerializer.ReadWelcome(br);
                    if (w.Accepted) assignedId = w.PlayerId;
                }
            };

            Assert.True(rawClient.Start());
            var peer = rawClient.Connect("127.0.0.1", server.Port, NetConfig.ConnectionKey);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (assignedId < 0 && DateTime.UtcNow < deadline)
            {
                server.Update(0);
                rawClient.PollEvents();
                Thread.Sleep(10);
            }
            Assert.True(assignedId > 0);

            server.StartMatch(seedOverride: 7003UL, startWithCountdown: false);
            for (int i = 0; i < 4; i++) server.StepServerTick();

            // Simulate packets seq=1 (None) and seq=2 (Jump tap!) dropped on the wire: only send packet 3 carrying [1, 2, 3]!
            var batch = new (int, int, InputButtons)[]
            {
                (1, 5, InputButtons.None),
                (2, 6, InputButtons.Jump),
                (3, 7, InputButtons.None)
            };
            peer.Send(SnapshotSerializer.WriteClientInputBatch(assignedId, batch), LiteNetLib.DeliveryMethod.ReliableOrdered);

            for (int i = 0; i < 6; i++)
            {
                rawClient.PollEvents();
                server.Update(0);
                Thread.Sleep(10);
            }

            bool sawJump = false;
            for (int t = 0; t < 6; t++)
            {
                server.StepServerTick();
                var pl = server.Simulation!.GetPlayer(assignedId)!;
                if (pl.State.Jumping || !pl.State.OnGround)
                    sawJump = true;
            }
            Assert.True(sawJump, "Expected server input queue to recover the dropped seq=2 Jump edge tap from redundant batch packet!");
        }
        finally
        {
            rawClient.Stop();
        }
    }

    [Fact]
    public void MidMatchDisconnectRemovesPlayerCleanlyWithoutHangingRound()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg) { RoundsToWin = 2 };
        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        server.AddLocalHostPlayer("Host", 1, 1);

        var client = new GameClient(reg);
        Assert.True(client.Connect("127.0.0.1", server.Port, "Leaver", 2));
        PollUntil(server, new[] { client }, () => client.ConnectionState == ClientConnectionState.InLobby, timeoutMs: 3000);

        server.StartMatch(seedOverride: 7004UL, startWithCountdown: false);
        PollUntil(server, new[] { client }, () => client.ConnectionState == ClientConnectionState.InMatch, timeoutMs: 3000);
        Assert.Equal(RoundPhase.Playing, server.Simulation!.Phase);

        // Client disconnects abruptly mid-round
        client.Dispose();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (server.ConnectedClientCount > 0 && DateTime.UtcNow < deadline)
        {
            server.Update(0);
            Thread.Sleep(10);
        }
        Assert.Equal(0, server.ConnectedClientCount);

        server.StepServerTick();
        Assert.True(server.Simulation.Phase is RoundPhase.RoundOver or RoundPhase.MatchOver,
            $"Expected round to conclude cleanly after opponent disconnected, got {server.Simulation.Phase}.");
    }

    [Fact]
    public void LateJoinClientStartsAsSpectatorAndSpawnsNextRound()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg) { RoundsToWin = 3 };
        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        server.AddLocalHostPlayer("Host", 1, 1);
        server.AddBot("Bot1", 2, 2);

        server.StartMatch(seedOverride: 7005UL, startWithCountdown: false);
        for (int i = 0; i < 5; i++) server.StepServerTick();

        // Late-joiner connects while round 1 is active
        using var lateClient = new GameClient(reg);
        Assert.True(lateClient.Connect("127.0.0.1", server.Port, "LateJoiner", 3));
        PollUntil(server, new[] { lateClient }, () =>
            lateClient.ConnectionState == ClientConnectionState.InMatch && lateClient.LatestSnapshot != null,
            timeoutMs: 4000);

        Assert.True(lateClient.IsSpectating, "Late-join client MUST spectate the ongoing round.");

        // Finish round 1 so round 2 resets and spawns late-joiner
        server.Simulation!.Players[1].ExplosionHit(0, 4.0, 200.0);
        for (int t = 0; t < 95; t++)
        {
            server.StepServerTick();
            PumpOnce(server, new[] { lateClient }, sleepMs: 4);
        }

        Assert.True(server.Simulation.RoundNumber >= 2);
        Assert.False(lateClient.IsSpectating, "Late-join client MUST spawn as active fighter in round 2!");
        Assert.Contains(lateClient.LatestSnapshot!.Players, p => p.PlayerId == lateClient.LocalPlayerId);
    }

    [Fact]
    public void HostAndClientWithAiBotsPlayMatchCleanly()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg) { RoundsToWin = 1 };
        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        server.AddLocalHostPlayer("Host", 1, 0);
        int botA = server.AddBot("AlphaBot", 3, 0);
        int botB = server.AddBot("BetaBot", 4, 0);
        Assert.True(botA > 0 && botB > 0);
        Assert.Equal(2, server.BotCount);
        Assert.True(server.RemoveLastBot());
        Assert.Equal(1, server.BotCount);

        using var client = new GameClient(reg);
        Assert.True(client.Connect("127.0.0.1", server.Port, "Human2", 2));
        PollUntil(server, new[] { client }, () =>
            client.ConnectionState == ClientConnectionState.InLobby &&
            client.Lobby != null &&
            client.Lobby.Players.Count == 3, timeoutMs: 3000);

        Assert.Contains(client.Lobby!.Players, p => p.IsBot && p.Name == "AlphaBot");

        server.StartMatch(seedOverride: 7006UL, startWithCountdown: false);
        for (int t = 0; t < 40; t++)
        {
            server.StepServerTick();
            PumpOnce(server, new[] { client }, sleepMs: 5);
        }
        Assert.Equal(3, server.Simulation!.Players.Count);
        Assert.Equal(0, server.Simulation.Watchdog.ErrorCount);
        Assert.True(server.LastSnapshotByteSize > 0 && server.LastSnapshotByteSize < 1400);
    }

    [Fact]
    public void FullEightPlayerRoomRejectsNinthPlayer()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg);
        Assert.True(server.Start(port: 0, enableLanBeacon: false));
        server.AddLocalHostPlayer("Host", 1, 0);
        for (int i = 0; i < 7; i++)
            Assert.True(server.AddBot($"Bot{i + 1}") > 0);
        Assert.Equal(NetConfig.MaxPlayers, server.TotalPlayerCount);
        Assert.Equal(-1, server.AddBot("OverflowBot"));

        using var ninth = new GameClient(reg);
        Assert.True(ninth.Connect("127.0.0.1", server.Port, "NinthPlayer", 5));
        PollUntil(server, new[] { ninth }, () =>
            ninth.ConnectionState is ClientConnectionState.Rejected or ClientConnectionState.Disconnected,
            timeoutMs: 3000);

        Assert.NotEqual(ClientConnectionState.InLobby, ninth.ConnectionState);
        Assert.Equal(0, server.ConnectedClientCount);
    }

    [Fact]
    public void WrongProtocolAndMalformedPacketsDoNotCrashServer()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg);
        Assert.True(server.Start(port: 0, enableLanBeacon: false));

        var listener = new LiteNetLib.EventBasedNetListener();
        var rogue = new LiteNetLib.NetManager(listener) { AutoRecycle = true };
        try
        {
            bool rejected = false;
            listener.PeerConnectedEvent += p =>
            {
                // Send truncated garbage first, then Hello with obsolete ProtocolVersion = 1
                p.Send(new byte[] { (byte)NetPacketType.ClientInput, 0xFF }, LiteNetLib.DeliveryMethod.Unreliable);
                using var ms = new MemoryStream();
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write((byte)NetPacketType.Hello);
                    bw.Write((ushort)1); // Old protocol version (current is 2)
                    bw.Write("OldClient");
                    bw.Write((byte)1);
                    bw.Write(reg.ContentHash);
                }
                p.Send(ms.ToArray(), LiteNetLib.DeliveryMethod.ReliableOrdered);
            };
            listener.NetworkReceiveEvent += (_, reader, _, _) =>
            {
                byte[] data = reader.GetRemainingBytes();
                if (data.Length == 0) return;
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                if ((NetPacketType)br.ReadByte() == NetPacketType.Welcome)
                {
                    var w = SnapshotSerializer.ReadWelcome(br);
                    if (!w.Accepted) rejected = true;
                }
            };

            Assert.True(rogue.Start());
            rogue.Connect("127.0.0.1", server.Port, NetConfig.ConnectionKey);

            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!rejected && DateTime.UtcNow < deadline)
            {
                server.Update(0);
                rogue.PollEvents();
                Thread.Sleep(10);
            }

            Assert.True(server.IsRunning);
            Assert.True(rejected, "Expected server to reject mismatched ProtocolVersion cleanly.");
            Assert.Equal(0, server.ConnectedClientCount);
        }
        finally
        {
            rogue.Stop();
        }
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
