using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Telemetry;
using Superfighters.Net;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Regression & parity test suite for v0.5.1:
/// 1. Keyframe-relative delta snapshots stay well below UDP MTU and survive dropped intermediate deltas.
/// 2. Live UDP HostServer + GameClient uses Sequenced deltas with 0 ReliableUnordered promotions.
/// 3. Flash 1:1 starter loadout (PISTOL 12 + GRENADE 3) enabled by default + opt-out & lobby sync.
/// 4. AddBox +1 px Flash parity & circular HitMask2D test for COMFY_CHAIR.
/// 5. Remote client combat telemetry counters & OS window minimize/drag pause filtering.
/// </summary>
public sealed class V051FixesAndNetcodeTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    [Fact]
    public void DeltaSnapshotShrinksPayloadAndReconstructsMovedAddedRemovedBodies()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5101UL);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Host", CharacterIndex = 1, Team = 1 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "João Kauê", CharacterIndex = 2, Team = 2 }
        }, startWithCountdown: false);

        // Settle map props so baseline represents normal gameplay
        for (int t = 0; t < 40; t++) sim.Step();

        var baseline = WorldSnapshot.CaptureFrom(sim);
        byte[] fullBytes = SnapshotSerializer.WriteWorldSnapshot(baseline, maxDebris: 12);

        // Step one calm tick: only elevator / tiny motion should delta
        sim.Step();
        var next = WorldSnapshot.CaptureFrom(sim);
        byte[] deltaBytes = SnapshotSerializer.WriteWorldSnapshotDelta(baseline, next, maxDebris: 12);

        Assert.True(deltaBytes.Length < fullBytes.Length * 0.55,
            $"Expected delta ({deltaBytes.Length} B) to be <55% of full keyframe ({fullBytes.Length} B).");
        Assert.True(deltaBytes.Length < 450,
            $"Expected 2P calm delta < 450 B, got {deltaBytes.Length} B.");

        // Spawn a new barrel and destroy an existing dynamic body; reconstruct against ORIGINAL baseline (simulating dropped middle deltas)
        var added = sim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", 220.0 / B2Settings.PixelsPerMeter, 200.0 / B2Settings.PixelsPerMeter);
        int addedId = added!.UserData!.IdNumber;
        var toRemove = sim.World.AllDynamicObjectList.First(b => !b.IsDestroyed && b.UserData != null && b.UserData.IdNumber != addedId);
        int removedId = toRemove.UserData!.IdNumber;
        sim.QueueBodyDestruction(toRemove);
        sim.Step();
        sim.Step();

        var afterMut = WorldSnapshot.CaptureFrom(sim);
        byte[] mutDeltaBytes = SnapshotSerializer.WriteWorldSnapshotDelta(baseline, afterMut, maxDebris: 12);

        using var ms = new MemoryStream(mutDeltaBytes);
        using var br = new BinaryReader(ms);
        Assert.Equal(NetPacketType.WorldSnapshotDelta, (NetPacketType)br.ReadByte());
        var parsedDelta = SnapshotSerializer.ReadWorldSnapshotDelta(br);
        Assert.Equal(baseline.Tick, parsedDelta.BaselineTick);

        var reconstructed = WorldSnapshot.ApplyDelta(baseline, parsedDelta);
        Assert.Equal(afterMut.Tick, reconstructed.Tick);
        Assert.Contains(reconstructed.Bodies, b => b.Id == addedId);
        Assert.DoesNotContain(reconstructed.Bodies, b => b.Id == removedId);
        Assert.Contains(reconstructed.Players, p => p.Name == "João Kauê");
    }

    [Fact]
    public void LiveHostAndClientStreamCompactSequencedDeltasWithoutReliablePromotion()
    {
        var reg = LoadBase();
        using var server = new HostServer(reg)
        {
            RoomName = "DeltaNetTest",
            MapId = "storage",
            RoundsToWin = 3,
            GiveDefaultStartLoadout = true
        };
        Assert.True(server.Start(port: 0, enableLanBeacon: false));

        using var client = new GameClient(reg);
        Assert.True(client.Connect("127.0.0.1", server.Port, "João Kauê", characterIndex: 3));

        WaitUntil(server, client, () => client.ConnectionState == ClientConnectionState.InLobby, 3000);
        Assert.NotNull(client.Lobby);
        Assert.True(client.Lobby!.GiveDefaultStartLoadout);

        // Toggle lobby loadout off -> back on and confirm sync
        server.GiveDefaultStartLoadout = false;
        server.BroadcastLobby();
        WaitUntil(server, client, () => client.Lobby != null && !client.Lobby.GiveDefaultStartLoadout, 2000);
        Assert.False(client.Lobby!.GiveDefaultStartLoadout);

        server.GiveDefaultStartLoadout = true;
        server.BroadcastLobby();
        WaitUntil(server, client, () => client.Lobby != null && client.Lobby.GiveDefaultStartLoadout, 2000);

        server.AddLocalHostPlayer("Host", characterIndex: 1, team: 1);
        server.StartMatch(seedOverride: 5102UL, startWithCountdown: false);
        WaitUntil(server, client, () => client.ConnectionState == ClientConnectionState.InMatch && client.LatestSnapshot != null, 3000);

        // Run 70 ticks (covers initial keyframe + 47 deltas + 1 periodic keyframe + 22 deltas)
        for (int i = 0; i < 70; i++)
        {
            server.StepServerTick();
            server.Update(0.001);
            client.Update(0.016);
            Thread.Sleep(4);
        }

        Assert.Equal(0, server.ReliablePromotedSnapshots);
        Assert.Equal(0, server.DroppedOversizedSnapshots);
        Assert.True(server.AverageSnapshotByteSize < 450.0,
            $"Expected average 2P snapshot < 450 B, got {server.AverageSnapshotByteSize:F1} B.");
        Assert.True(client.DeltaSnapshotsReceived >= 30,
            $"Expected >= 30 delta snapshots received, got {client.DeltaSnapshotsReceived}.");
        Assert.Equal(0, client.DesyncCount);

        // Confirm client sees UTF-8 name + default starter loadout (PISTOL + 3 GRENADE)
        var remotePlayer = client.LatestSnapshot!.Players.First(p => p.PlayerId == client.LocalPlayerId);
        Assert.Equal("João Kauê", remotePlayer.Name);
        Assert.Equal("PISTOL", remotePlayer.RangeWeaponId);
        Assert.Equal(12, remotePlayer.RangeAmmo);
        Assert.Equal("GRENADE", remotePlayer.ThrowableWeaponId);
        Assert.Equal(3, remotePlayer.ThrowableAmmo);
    }

    [Fact]
    public void StarterLoadoutMatchesFlashDefaultAndCanBeDisabled()
    {
        var reg = LoadBase();

        var simDefault = new GameSimulation(reg, "storage", seed: 5103UL, spawnDynamicObjects: false);
        Assert.True(simDefault.GiveDefaultStartLoadout);
        simDefault.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "P2", CharacterIndex = 2, Team = 2 }
        });

        foreach (var p in simDefault.Players)
        {
            Assert.Equal("PISTOL", p.State.CurrentRangeWeapon?.Id);
            Assert.Equal(12, p.State.CurrentRangeWeapon?.Ammo);
            Assert.Equal("GRENADE", p.State.CurrentThrowableWeapon?.Id);
            Assert.Equal(3, p.State.CurrentThrowableWeapon?.Ammo);
        }

        var simUnarmed = new GameSimulation(reg, "storage", seed: 5104UL, spawnDynamicObjects: false)
        {
            GiveDefaultStartLoadout = false
        };
        simUnarmed.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1 }
        });
        Assert.Null(simUnarmed.Players[0].State.CurrentRangeWeapon);
        Assert.Null(simUnarmed.Players[0].State.CurrentThrowableWeapon);
    }

    [Fact]
    public void AddBoxExpandsByOnePixelAndComfyChairUsesCircularHitMask()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 5105UL, spawnDynamicObjects: false);

        // FILECAB in premade_objects.json is 11x13; Flash AddBox expands size.x += 1, size.y += 1 => 12x14
        var filecab = sim.MapRuntime.SpawnPremadeObject("FILECAB", 200.0 / B2Settings.PixelsPerMeter, 200.0 / B2Settings.PixelsPerMeter);
        Assert.NotNull(filecab?.UserData);
        Assert.Equal(12.0, filecab!.UserData!.WidthPx, precision: 4);
        Assert.Equal(14.0, filecab.UserData.HeightPx, precision: 4);
        Assert.False(filecab.UserData.IsCircle);

        // COMFY_CHAIR is ShapeKind=Circle, r=6.5 (+0.5 px expansion = 7.0 px)
        double cx = 260.0;
        double cy = 200.0;
        var chair = sim.MapRuntime.SpawnPremadeObject("COMFY_CHAIR", cx / B2Settings.PixelsPerMeter, cy / B2Settings.PixelsPerMeter);
        Assert.NotNull(chair?.UserData);
        Assert.True(chair!.UserData!.IsCircle);
        Assert.Equal(7.0, chair.UserData.RadiusPx, precision: 4);

        // Inside circle (dx=4, dy=4 => dist=5.66 <= 7.0+pad) hits chair
        Assert.True(sim.HitMask.HitTestWorld(cx + 4.0, cy + 4.0, sim.World));
        // Inside old square box (6.2, 6.2 <= 6.5+pad) but OUTSIDE circle (dist=8.77 > 7.25) must NOT hit!
        Assert.False(sim.HitMask.HitTestWorld(cx + 6.2, cy + 6.2, sim.World));
    }

    [Fact]
    public void RemoteTelemetryCountsCombatEventsAndFiltersOsWindowPauses()
    {
        using var log = new TelemetryLogger();

        log.RecordRemoteSimEvents(new[]
        {
            new SimEvent { Tick = 10, Kind = SimEventKind.Effect, Name = "MUZZLE_FLASH_PISTOL" },
            new SimEvent { Tick = 10, Kind = SimEventKind.Sound, Name = "PISTOL_FIRE" },
            new SimEvent { Tick = 10, Kind = SimEventKind.Sound, Name = "FLAMETHROWER_FIRE" },
            new SimEvent { Tick = 10, Kind = SimEventKind.Sound, Name = "BULLET_HITFLESH" },
            new SimEvent { Tick = 11, Kind = SimEventKind.Sound, Name = "MELEE_HIT" },
            new SimEvent { Tick = 11, Kind = SimEventKind.Sound, Name = "KATANA_HIT" },
            new SimEvent { Tick = 12, Kind = SimEventKind.Sound, Name = "KICK_SWING" },
            new SimEvent { Tick = 13, Kind = SimEventKind.Explosion, Name = "BARREL_EXPLOSIVE" },
            new SimEvent { Tick = 13, Kind = SimEventKind.Sound, Name = "GLASS_BREAK" },
            new SimEvent { Tick = 14, Kind = SimEventKind.PlayerKilled, Name = "PISTOL", ActorId = 0, TargetId = 1 }
        });

        // PISTOL_FIRE + FLAMETHROWER_FIRE = 2 (MUZZLE_FLASH_PISTOL must NOT double-count)
        Assert.Equal(2, log.ShotsFired);
        Assert.Equal(1, log.ProjectileHits);
        Assert.Equal(2, log.MeleeHits);
        Assert.Equal(1, log.Kicks);
        Assert.Equal(1, log.Explosions);
        Assert.Equal(1, log.ObjectsDestroyed);

        // Normal 60fps frame
        log.RecordFrameProfile(20, frameMs: 16.6, simMs: 0.05, renderMs: 0.1, uiMs: 0.1, presentMs: 16.3, audioMs: 0.01, gcGen0Delta: 0);
        // Simulated minimize / title-bar drag stall on SwapBuffers (3,481 ms present, 0.2 ms work)
        log.RecordFrameProfile(21, frameMs: 100.0, simMs: 0.02, renderMs: 0.07, uiMs: 0.09, presentMs: 3481.63, audioMs: 0.0, gcGen0Delta: 0);

        Assert.Equal(0, log.FrameSpikeCount);
        Assert.Equal(1, log.WindowPauseCount);
        string md = log.BuildSummaryMarkdown();
        Assert.Contains("OS Window Pauses", md);
    }

    private static void WaitUntil(HostServer server, GameClient client, Func<bool> cond, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs)
        {
            server.Update(0.005);
            client.Update(0.005);
            Thread.Sleep(5);
        }
    }
}
