using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Net;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// v0.7.0 Automated Verification Suite:
/// - Map 5: Hazardous (acid pit instant-kill + bubbles, horizontal/vertical elevators, hanging crate PathGrid disabling, 4 portals, ambient props & levels_front)
/// - Map 6: TestingFloor (interactive BUTTON_01 Melee trigger destroying hatch_left/hatch_right in Box2D & HitMask2D + waking overhead barrels + round reset)
/// - Ambient Props across existing maps (Rooftops clouds + fans, PoliceStation fans, Backstreets fans)
/// - Stage Mode 12/12 real official maps (0 fallbacks — Stages 4, 8, and 12 Boss Funnyman run directly on Hazardous)
/// - Real UDP Multiplayer (Protocol v4 preserved + MapButtonActivated reliable event received by GameClient)
/// </summary>
public sealed class V070MapsHazardsTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    [Fact]
    public void Hazardous_LoadsCompleteFlashSchema_AndSimulatesDeterministically()
    {
        var reg = LoadBase();
        Assert.True(reg.Maps.TryGetValue("hazardous", out var map));
        Assert.Equal("HAZARDOUS", map!.MapName);
        Assert.Equal(5, map.FlashLevelIndex);
        Assert.Equal("images/2230.png", map.BackgroundImage);
        Assert.Equal("#80FF40", map.BottomFillHex);
        Assert.Equal(15, map.PlayerSpawns.Count);
        Assert.Equal(6, map.WeaponSpawns.Count);
        Assert.Equal(4, map.Portals.Count);
        Assert.Equal(3, map.Elevators.Count);
        Assert.Equal(2, map.Elevators.Count(e => e.IsHorizontal));
        Assert.Equal(1, map.Elevators.Count(e => !e.IsHorizontal));
        Assert.Equal(3, map.HangingCrates.Count);
        Assert.Equal(2, map.GlassWalls.Count);
        Assert.Single(map.Hazards);
        Assert.Equal(7, map.AmbientProps.Count); // 4 fans + 3 pouring streams
        Assert.Equal(3, map.ForegroundRects.Count);
        Assert.NotNull(map.PathGrid);
        Assert.Equal(52, map.PathGrid!.Nodes.Count);
        Assert.Equal(107, map.PathGrid.Binds.Count);

        // Two independent simulations with identical seed & inputs MUST stay bit-identical over 96 ticks
        var simA = new GameSimulation(reg, "hazardous", seed: 70001UL, spawnDynamicObjects: true) { AutoManageRounds = false };
        var simB = new GameSimulation(reg, "hazardous", seed: 70001UL, spawnDynamicObjects: true) { AutoManageRounds = false };
        var spawns = new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 0, IsBot = true },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 0, IsBot = true },
            new PlayerSpawnConfig { PlayerId = 2, Name = "Jeff", CharacterIndex = 3, Team = 0, IsBot = true },
            new PlayerSpawnConfig { PlayerId = 3, Name = "Billy", CharacterIndex = 4, Team = 0, IsBot = true }
        };
        simA.ConfigurePlayers(spawns, startWithCountdown: false);
        simB.ConfigurePlayers(spawns, startWithCountdown: false);

        var botA = new CombatBotDriver(70001UL, BotDifficultyPreset.Normal);
        var botB = new CombatBotDriver(70001UL, BotDifficultyPreset.Normal);

        for (int t = 0; t < 96; t++)
        {
            simA.Step(botA.ComputeInputs(simA));
            simB.Step(botB.ComputeInputs(simB));
        }

        Assert.Equal(0, simA.Watchdog.ErrorCount);
        Assert.Equal(simA.ComputeStateHash(), simB.ComputeStateHash());
    }

    [Fact]
    public void Hazardous_AcidPit_InstantKillsPlayer_EmitsBubbles_AndCleansDeepObjects()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "hazardous", seed: 70002UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        // Spawn Johnny right above the acid tank (x=240 is inside [158..349], y=308 so he falls past MidPosY > 325)
        // and Boris safely on the upper platform so Johnny is not the last survivor
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Victim", CharacterIndex = 1, Team = 1, SpawnX = 240, SpawnY = 308 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Safe", CharacterIndex = 2, Team = 2, SpawnX = 320, SpawnY = 191 }
        }, startWithCountdown: false);

        // Also drop a wooden crate into the acid pit to verify deep object cleanup (> 395 px)
        var sunkCrate = sim.MapRuntime.SpawnPremadeObject("CRATE", 240.0 / 30.0, 360.0 / 30.0);
        Assert.NotNull(sunkCrate);

        var bubbles = new List<SimEvent>();
        bool gotGibSound = false;
        bool gotAcidKillEvent = false;

        for (int t = 0; t < 48; t++)
        {
            sim.Step();
            foreach (var ev in sim.LastTickEvents)
            {
                if (ev.Kind == SimEventKind.Effect && ev.Name == "BUBBLE")
                    bubbles.Add(ev);
                if (ev.Kind == SimEventKind.Sound && ev.Name == "GIB")
                    gotGibSound = true;
                if (ev.Kind == SimEventKind.PlayerKilled && ev.TargetId == 0 && ev.Name == "ACID")
                    gotAcidKillEvent = true;
            }
        }

        var victim = sim.GetPlayer(0)!;
        Assert.True(victim.State.IgnoreMe, "Player falling into Hazardous acid pit must be immediately eliminated.");
        Assert.Equal(0.0, victim.State.Hp);
        Assert.True(gotGibSound, "Acid pit elimination must emit the classic GIB sound (Maps.as:1750-1762).");
        Assert.True(gotAcidKillEvent, "Acid pit elimination must emit PlayerKilled with cause ACID.");
        Assert.True(sunkCrate!.IsDestroyed, "Dynamic objects sinking past ObjectDestroyY (395px) must be cleaned up.");

        // Bubbles spawn every 2 ticks across [158..349] and [430..508] at y=312
        Assert.True(bubbles.Count >= 20, $"Expected ~24 acid bubbles over 48 ticks, got {bubbles.Count}");
        Assert.All(bubbles, b =>
        {
            Assert.Equal(312.0, b.Y, 3);
            bool inLeft = b.X >= 158.0 && b.X <= 349.0;
            bool inRight = b.X >= 430.0 && b.X <= 508.0;
            Assert.True(inLeft || inRight, $"Bubble X={b.X:F2} outside Flash acid ranges [158..349] / [430..508]");
        });
    }

    [Fact]
    public void Hazardous_HorizontalElevator_OscillatesAlongX_AndCarriesStandingFighter()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "hazardous", seed: 70003UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false
        };

        var initialLiftPx = sim.MapRuntime.Elevators.First(e => e.IsHorizontal).Body.GetPosition() * B2Settings.PixelsPerMeter;

        // Place Johnny directly on top of the horizontal elevator platform
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Rider", CharacterIndex = 1, Team = 1, SpawnX = initialLiftPx.X, SpawnY = initialLiftPx.Y - 4.0 }
        }, startWithCountdown: false);

        // Fetch live elevator reference AFTER ConfigurePlayers rebuilds MapRuntime!
        var horizLift = sim.MapRuntime.Elevators.First(e => e.IsHorizontal);
        var startPx = horizLift.Body.GetPosition() * B2Settings.PixelsPerMeter;

        var p0 = sim.GetPlayer(0)!;
        double minLiftX = startPx.X;
        double maxLiftX = startPx.X;
        double minPlayerX = p0.PosX;
        double maxPlayerX = p0.PosX;

        for (int t = 0; t < 48; t++)
        {
            sim.Step();
            double lx = horizLift.Body.GetPosition().X * B2Settings.PixelsPerMeter;
            minLiftX = Math.Min(minLiftX, lx);
            maxLiftX = Math.Max(maxLiftX, lx);
            minPlayerX = Math.Min(minPlayerX, p0.PosX);
            maxPlayerX = Math.Max(maxPlayerX, p0.PosX);
        }

        Assert.True(maxLiftX - minLiftX > 15.0, $"Horizontal lift barely moved along X ({maxLiftX - minLiftX:F2}px).");
        Assert.True(maxPlayerX - minPlayerX > 10.0, $"Standing fighter was not carried horizontally by lift ({maxPlayerX - minPlayerX:F2}px).");
        Assert.False(p0.State.IgnoreMe, "Rider should remain alive on the horizontal elevator without falling into acid.");
        Assert.InRange(Math.Abs(p0.PosX - horizLift.Body.GetPosition().X * B2Settings.PixelsPerMeter), 0.0, 20.0);
    }

    [Fact]
    public void Hazardous_BreakingHangingCrate_DisablesTaggedPathGridNode()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "hazardous", seed: 70004UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 320, SpawnY = 191 }
        }, startWithCountdown: false);

        var grid = PathGrid.BuildFor(sim.MapRuntime);
        grid.UpdateForTick(sim);

        var crateNode = grid.Nodes.First(n => string.Equals(n.Tag, "CRATE_1", StringComparison.OrdinalIgnoreCase));
        Assert.False(crateNode.Disabled);

        Assert.True(sim.MapRuntime.NamedBodies.TryGetValue("crate_hanging_1", out var crateBody));
        sim.QueueBodyDestruction(crateBody!);
        sim.Step();
        grid.UpdateForTick(sim);

        Assert.Contains("CRATE_1", sim.MapRuntime.RemovedPathTags);
        Assert.True(crateNode.Disabled, "Destroying h_crate1 MUST disable PathGrid node tagged CRATE_1.");

        // Ensure A* never routes through the disabled CRATE_1 node
        var outPath = new List<PathStep>();
        int startIdx = grid.FindNearestNode(320, 191);
        Assert.False(grid.FindPath(startIdx, crateNode.Index, outPath));
    }

    [Fact]
    public void TestingFloor_LoadsCompleteSchema_AndMeleeButtonDestroysHatchAndDropsBarrels()
    {
        var reg = LoadBase();
        Assert.True(reg.Maps.TryGetValue("testingfloor", out var map));
        Assert.Equal("TESTING FLOOR", map!.MapName);
        Assert.Equal(7, map.FlashLevelIndex);
        Assert.Equal("images/2242.png", map.BackgroundImage);
        Assert.Equal(14, map.PlayerSpawns.Count);
        Assert.Equal(2, map.Buttons.Count);
        Assert.Equal(40, map.Objects.Count);
        Assert.Equal(7, map.HangingLamps.Count);
        Assert.Equal(4, map.AmbientProps.Count);
        Assert.Equal(2, map.ForegroundRects.Count);
        Assert.NotNull(map.PathGrid);
        Assert.Equal(69, map.PathGrid!.Nodes.Count);
        Assert.Equal(237, map.PathGrid.Binds.Count);

        var sim = new GameSimulation(reg, "testingfloor", seed: 70005UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false
        };
        // Spawn Johnny standing on the center cloud platform right beside btn_left (x=285, y=155.5; floor y=168)
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 294, SpawnY = 166 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Target", CharacterIndex = 2, Team = 2, SpawnX = 213, SpawnY = 221 }
        }, startWithCountdown: false);

        // Settle onto the platform for 4 ticks before facing left and punching btn_left
        for (int s = 0; s < 4; s++)
            sim.Step();

        Assert.True(sim.MapRuntime.NamedBodies.TryGetValue("hatch_left", out var hatchLeft));
        Assert.False(hatchLeft!.IsDestroyed);
        var btnLeft = sim.MapRuntime.Buttons.First(b => b.Id == "btn_left");
        Assert.True(btnLeft.Enabled);

        // Confirm hatch_left is solid in HitMask2D before activation (center around x=210, y=68)
        var hatchCenterPx = hatchLeft.GetPosition() * B2Settings.PixelsPerMeter;
        Assert.True(sim.MapRuntime.HitMask.HitTestWorldOnly(hatchCenterPx.X, hatchCenterPx.Y));

        // Capture overhead dynamic objects stacked above hatch_left (x in [165..256], y < 70)
        var overheadBodies = sim.World.AllDynamicObjectList
            .Where(b => !b.IsDestroyed && b.GetPosition().X * 30.0 is >= 165.0 and <= 256.0 && b.GetPosition().Y * 30.0 < 72.0)
            .ToList();
        Assert.True(overheadBodies.Count >= 4, $"Expected stacked overhead barrels/crates above hatch_left, found {overheadBodies.Count}");
        double initialAvgY = overheadBodies.Average(b => b.GetPosition().Y * 30.0);

        // Face left toward btn_left (2 ticks turns left right beside btn_left at x=285), then punch it with Melee
        bool sawClickSound = false;
        bool sawButtonEvent = false;
        for (int t = 0; t < 24; t++)
        {
            InputButtons btns = t < 2 ? InputButtons.Left : (t < 6 ? InputButtons.Melee : InputButtons.None);
            sim.Step(new[]
            {
                new InputFrame(sim.Tick, 0, btns),
                new InputFrame(sim.Tick, 1, InputButtons.None)
            });
            foreach (var ev in sim.LastTickEvents)
            {
                if (ev.Kind == SimEventKind.Sound && ev.Name == "NOAMMO_LIGHT")
                    sawClickSound = true;
                if (ev.Kind == SimEventKind.MapButtonActivated && ev.Name == "btn_left")
                    sawButtonEvent = true;
            }
        }

        Assert.False(btnLeft.Enabled, "btn_left must transition to disabled/pressed state after Melee hit.");
        Assert.True(hatchLeft.IsDestroyed, "hatch_left Box2D body must be destroyed when btn_left is activated.");
        Assert.False(sim.MapRuntime.HitMask.HitTestWorldOnly(hatchCenterPx.X, hatchCenterPx.Y),
            "hatch_left must also be removed from HitMask2D so players and bullets pass through.");
        Assert.True(sawClickSound, "Activating btn_left must emit NOAMMO_LIGHT sound.");
        Assert.True(sawButtonEvent, "Activating btn_left must emit SimEventKind.MapButtonActivated for network clients.");

        double afterAvgY = overheadBodies.Where(b => !b.IsDestroyed).Average(b => b.GetPosition().Y * 30.0);
        Assert.True(afterAvgY - initialAvgY > 30.0, $"Overhead barrels/crates should have dropped cleanly into the arena (dy={afterAvgY - initialAvgY:F1}px).");

        // Starting a new round MUST restore both hatches & buttons cleanly!
        sim.ResetRound(startWithCountdown: false);
        Assert.True(sim.MapRuntime.NamedBodies.TryGetValue("hatch_left", out var restoredHatch));
        Assert.False(restoredHatch!.IsDestroyed);
        Assert.All(sim.MapRuntime.Buttons, b => Assert.True(b.Enabled));
    }

    [Fact]
    public void StageMode_All12StagesResolveRealOfficialMapsWithZeroFallbacks()
    {
        var reg = LoadBase();
        Assert.True(reg.Maps.Count >= 6);

        for (int stageNum = 1; stageNum <= StageCampaignCatalog.TotalStages; stageNum++)
        {
            var stage = StageCampaignCatalog.GetStage(stageNum);
            string resolved = StageCampaignCatalog.ResolveMapId(stage, reg, out bool isFallback);
            Assert.False(isFallback, $"Stage {stageNum} ({stage.Title}) unexpectedly fell back from '{stage.PreferredMapId}' to '{resolved}'.");
            Assert.Equal(stage.PreferredMapId, resolved);
        }

        // Verify Stage 4, 8, and 12 (Boss Funnyman) directly target Hazardous and simulate cleanly!
        Assert.Equal("hazardous", StageCampaignCatalog.GetStage(4).PreferredMapId);
        Assert.Equal("hazardous", StageCampaignCatalog.GetStage(8).PreferredMapId);
        var stage12 = StageCampaignCatalog.GetStage(12);
        Assert.Equal("hazardous", stage12.PreferredMapId);
        Assert.True(stage12.IsBossStage);

        var sim = new GameSimulation(reg, "hazardous", seed: 70012UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false
        };
        var spawns = StageCampaignCatalog.BuildSpawnConfigs(stage12, new[] { (0, "Hero", 1) }, reg, 70012UL);
        sim.ConfigurePlayers(spawns, startWithCountdown: false);
        var botDrv = new CombatBotDriver(70012UL, BotDifficultyPreset.Hard);

        for (int t = 0; t < 60; t++)
            sim.Step(botDrv.ComputeInputs(sim));

        Assert.Equal(0, sim.Watchdog.ErrorCount);
    }

    [Fact]
    public void AmbientProps_PresentAcrossAllIndustrialMaps_AndBubbleEffectRegistered()
    {
        var reg = LoadBase();
        Assert.True(reg.Effects.TryGetValue("BUBBLE", out var bubble));
        Assert.Equal(12, bubble!.FrameCount);

        Assert.Contains(reg.Maps["rooftops"].AmbientProps, p => p.Kind == "CLOUDS");
        Assert.Equal(3, reg.Maps["rooftops"].AmbientProps.Count(p => p.Kind == "FAN"));
        Assert.Equal(4, reg.Maps["policestation"].AmbientProps.Count(p => p.Kind == "FAN"));
        Assert.Equal(3, reg.Maps["backstreets"].AmbientProps.Count(p => p.Kind == "FAN"));
        Assert.Equal(4, reg.Maps["hazardous"].AmbientProps.Count(p => p.Kind == "FAN"));
        Assert.Equal(3, reg.Maps["hazardous"].AmbientProps.Count(p => p.Kind == "POURING"));
        Assert.Equal(4, reg.Maps["testingfloor"].AmbientProps.Count(p => p.Kind == "FAN"));
    }

    [Fact]
    public void Multiplayer_ProtocolV4Preserved_AndButtonActivationSyncsReliablyOverUdp()
    {
        Assert.Equal(4, SnapshotSerializer.ProtocolVersion);

        var reg = LoadBase();
        using var server = new HostServer(reg)
        {
            RoomName = "V070TestingFloorRoom",
            MapId = "testingfloor",
            RoundsToWin = 3
        };
        Assert.True(server.Start(port: 0, enableLanBeacon: false));

        using var clientA = new GameClient(reg);
        using var clientB = new GameClient(reg);
        Assert.True(clientA.Connect("127.0.0.1", server.Port, "Alice", characterIndex: 1));
        Assert.True(clientB.Connect("127.0.0.1", server.Port, "Bob", characterIndex: 2));

        PollUntil(server, new[] { clientA, clientB },
            () => clientA.ConnectionState == ClientConnectionState.InLobby && clientB.ConnectionState == ClientConnectionState.InLobby,
            timeoutMs: 4000);

        clientA.SendLobbyAction(1, 1, ready: true);
        clientB.SendLobbyAction(2, 2, ready: true);
        PollUntil(server, new[] { clientA, clientB },
            () => clientA.Lobby?.Players.Count == 2 && clientA.Lobby.Players.All(p => p.Ready),
            timeoutMs: 3000);

        server.StartMatch(seedOverride: 70099UL, startWithCountdown: false);
        PollUntil(server, new[] { clientA, clientB },
            () => clientA.ConnectionState == ClientConnectionState.InMatch && clientB.ConnectionState == ClientConnectionState.InMatch,
            timeoutMs: 4000);

        // Position clientA's exact LocalPlayerId standing on the center cloud platform beside btn_left (y=168)
        var sim = server.Simulation!;
        int aliceId = clientA.LocalPlayerId;
        int bobId = clientB.LocalPlayerId;
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = aliceId, Name = "Alice", CharacterIndex = 1, Team = 1, SpawnX = 294, SpawnY = 166 },
            new PlayerSpawnConfig { PlayerId = bobId, Name = "Bob", CharacterIndex = 2, Team = 2, SpawnX = 213, SpawnY = 221 }
        }, startWithCountdown: false);

        var receivedEventsB = new List<SimEvent>();
        var scratch = new List<SimEvent>();
        for (int i = 0; i < 45; i++)
        {
            InputButtons aliceBtns = i < 4 ? InputButtons.None : (i < 6 ? InputButtons.Left : (i < 16 ? InputButtons.Melee : InputButtons.None));
            clientA.SendInputNow(aliceBtns);
            clientB.SendInputNow(InputButtons.None);
            PumpOnce(server, new[] { clientA, clientB }, sleepMs: 6);
            server.StepServerTick();
            PumpOnce(server, new[] { clientA, clientB }, sleepMs: 6);

            scratch.Clear();
            clientB.DrainPendingEvents(scratch);
            receivedEventsB.AddRange(scratch);
            if (receivedEventsB.Any(e => e.Kind == SimEventKind.MapButtonActivated && e.Name == "btn_left"))
                break;
        }

        Assert.Contains(receivedEventsB, e => e.Kind == SimEventKind.MapButtonActivated && e.Name == "btn_left");
        Assert.True(sim.MapRuntime.NamedBodies["hatch_left"].IsDestroyed);
    }

    private static void PumpOnce(HostServer server, GameClient[] clients, int sleepMs)
    {
        server.Update(0.0);
        double now = Environment.TickCount64 / 1000.0;
        for (int i = 0; i < clients.Length; i++)
            clients[i].Update(0.0, now);
        if (sleepMs > 0) Thread.Sleep(sleepMs);
    }

    private static void PollUntil(HostServer server, GameClient[] clients, Func<bool> predicate, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!predicate() && sw.ElapsedMilliseconds < timeoutMs)
            PumpOnce(server, clients, sleepMs: 10);
    }
}
