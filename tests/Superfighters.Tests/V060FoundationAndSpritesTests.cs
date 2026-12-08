using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Verification for v0.6.0 Phase 0 &amp; Phase 1:
/// - MatchRulesConfig &amp; DroppedItemPolicy (ClassicFlash default vs DeluxePersistent v2.0 hook)
/// - InputButtons reserved v2.0 bits fit inside ushort wire mask
/// - SpriteAtlasShelfPacker non-overlapping multi-page shelf packing &amp; v2.0 label fallback chain
/// - MapDef backwards-compatible extensible schema
/// </summary>
public sealed class V060FoundationAndSpritesTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    [Fact]
    public void MatchRulesDefaultsPreserveClassicFlashAndExposeV2Hooks()
    {
        var rules = new MatchRulesConfig();
        Assert.Equal(RulesProfile.ClassicFlash, rules.Profile);
        Assert.True(rules.GiveDefaultStartLoadout);
        Assert.False(rules.EnableLedgeGrab);
        Assert.False(rules.EnableWeaponThrow);
        Assert.False(rules.EnableManualBlock);
        Assert.False(rules.EnableDisarmOnHeavyHit);
        Assert.Equal(12.0, rules.DroppedItems.EmptyFirearmFadeDelayTicks);
        Assert.Equal(50.0, rules.DroppedItems.EmptyFirearmFadeDurationTicks);
        Assert.True(rules.DroppedItems.DestroyEmptyFirearmOnSleep);

        var deluxe = DroppedItemPolicy.DeluxePersistent();
        Assert.False(deluxe.DestroyEmptyFirearmOnSleep);
        Assert.True(deluxe.AllowPickupEmptyWeaponForThrow);
        Assert.True(deluxe.EmptyFirearmFadeDelayTicks >= 200.0);

        // Verify reserved v2.0 bits stay inside ushort (zero wire expansion)
        Assert.Equal(1 << 13, (int)InputButtons.Block);
        Assert.Equal(1 << 14, (int)InputButtons.Interact);
        Assert.Equal(1 << 15, (int)InputButtons.AltAction);
    }

    [Fact]
    public void DroppedItemPolicyKeepsEmptyFirearmAliveUnderDeluxePersistentPolicy()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 6001UL, spawnDynamicObjects: false);
        sim.Rules.DroppedItems = DroppedItemPolicy.DeluxePersistent();
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1, SpawnX = 120, SpawnY = 247 }
        });

        var emptyPistol = new WeaponInstance(reg.Weapons["PISTOL"]) { Ammo = 0 };
        var body = sim.MapRuntime.SpawnWeaponPickup(emptyPistol, 220, 260, velX: 0, velY: 0);

        // Run 90 ticks: under ClassicFlash (destroy on sleep), it would already be gone; under DeluxePersistent (240t delay), it stays!
        for (int t = 0; t < 90; t++) sim.Step();
        Assert.False(body.IsDestroyed, "Empty firearm should remain collectible during DeluxePersistent delay.");
    }

    [Fact]
    public void ShelfPackerPacksMultiplePagesWithoutOverlapAndRespectsPadding()
    {
        var packer = new SpriteAtlasShelfPacker(pageSize: 64, padding: 2);
        var rects = new List<PackedAtlasRect>();
        for (int i = 0; i < 12; i++)
        {
            Assert.True(packer.TryPack(26, 26, out var r));
            rects.Add(r);
        }

        Assert.True(packer.PageCount >= 3, $"Expected >=3 pages of 64x64 for 12x(26x26), got {packer.PageCount}");

        for (int i = 0; i < rects.Count; i++)
        {
            var a = rects[i];
            Assert.True(a.X >= 2 && a.Y >= 2);
            Assert.True(a.X + a.Width + 2 <= 64);
            Assert.True(a.Y + a.Height + 2 <= 64);
            for (int j = i + 1; j < rects.Count; j++)
            {
                var b = rects[j];
                if (a.PageIndex != b.PageIndex) continue;
                bool separated =
                    a.X + a.Width + 2 <= b.X ||
                    b.X + b.Width + 2 <= a.X ||
                    a.Y + a.Height + 2 <= b.Y ||
                    b.Y + b.Height + 2 <= a.Y;
                Assert.True(separated, $"Packed rects {a} and {b} overlapped or violated 2px padding!");
            }
        }

        // Oversized rect cleanly rejected
        Assert.False(packer.TryPack(128, 16, out _));

        // V2 animation fallback labels map sensibly onto classic labels
        Assert.Equal("CLIMB", SpriteAtlasShelfPacker.ResolveFallbackLabel("LEDGE_GRAB"));
        Assert.Equal("THROW", SpriteAtlasShelfPacker.ResolveFallbackLabel("THROW_WEAPON"));
        Assert.Equal("COVER", SpriteAtlasShelfPacker.ResolveFallbackLabel("BLOCK_IDLE"));
        Assert.Equal("IDLE", SpriteAtlasShelfPacker.ResolveFallbackLabel("UNKNOWN_CUSTOM"));
    }

    [Fact]
    public void AssetSearchRootsPreserveModOverBasePriority()
    {
        var reg = LoadBase();
        Assert.True(reg.AssetSearchRoots.Count >= 2);
        Assert.Equal(Path.GetFullPath(RepoPaths.ContentBase), reg.AssetSearchRoots[0]);
    }

    [Fact]
    public void GamepadBrandDetectionAndAsciiSafeGlyphsCoverAllMajorControllers()
    {
        Assert.Equal(GamepadBrand.Xbox, GamepadMath.DetectBrand("Xbox Series X Controller (XInput)"));
        Assert.Equal(GamepadBrand.PlayStation, GamepadMath.DetectBrand("Sony Interactive Entertainment DualSense Wireless Controller"));
        Assert.Equal(GamepadBrand.PlayStation, GamepadMath.DetectBrand("PS4 DualShock 4"));
        Assert.Equal(GamepadBrand.Nintendo, GamepadMath.DetectBrand("Nintendo Switch Pro Controller"));
        Assert.Equal(GamepadBrand.Generic, GamepadMath.DetectBrand("USB Generic Gamepad"));
        Assert.Equal(GamepadBrand.Generic, GamepadMath.DetectBrand(null));

        Assert.Equal("[A]", GamepadMath.GetGlyph(GamepadBrand.Xbox, "South"));
        Assert.Equal("[X]", GamepadMath.GetGlyph(GamepadBrand.PlayStation, "South"));
        Assert.Equal("[R2]", GamepadMath.GetGlyph(GamepadBrand.PlayStation, "RT"));
        Assert.Equal("[ZR]", GamepadMath.GetGlyph(GamepadBrand.Nintendo, "RT"));
        Assert.Equal("[B1]", GamepadMath.GetGlyph(GamepadBrand.Generic, "South"));

        string psPrompt = GamepadMath.BuildHudPrompt(GamepadBrand.PlayStation, GamepadPreset.ModernAction);
        Assert.Contains("[PS]:", psPrompt);
        Assert.Contains("[R2]", psPrompt);
        Assert.Contains("[OPT]", psPrompt);
        Assert.All(psPrompt, ch => Assert.True(ch <= 0xFF, $"Non Latin-1 glyph detected: U+{(int)ch:X4}"));
    }

    [Fact]
    public void GamepadRadialDeadzoneTriggerNormalizationAndRightStickAiming()
    {
        // Inside deadzone -> zero
        var inside = GamepadMath.ApplyRadialDeadzone(0.14f, 0.14f, 0.22f);
        Assert.Equal(0f, inside.X);
        Assert.Equal(0f, inside.Y);
        Assert.Equal(0f, inside.Magnitude);

        // Full right -> (1, 0, 1)
        var right = GamepadMath.ApplyRadialDeadzone(1.0f, 0f, 0.20f);
        Assert.InRange(right.X, 0.99f, 1.0f);
        Assert.InRange(right.Magnitude, 0.99f, 1.0f);

        // Halfway between deadzone (0.20) and edge (1.0) -> magnitude ~0.5
        var mid = GamepadMath.ApplyRadialDeadzone(0.60f, 0f, 0.20f);
        Assert.InRange(mid.Magnitude, 0.49f, 0.51f);

        // GLFW [-1, +1] trigger normalization vs untouched 0.0 baseline
        Assert.Equal(0f, GamepadMath.NormalizeTriggerAxis(0f, seenNegativeBaseline: false));
        Assert.Equal(0.5f, GamepadMath.NormalizeTriggerAxis(0f, seenNegativeBaseline: true), 3);
        Assert.Equal(0f, GamepadMath.NormalizeTriggerAxis(-1f, seenNegativeBaseline: false), 3);
        Assert.Equal(1f, GamepadMath.NormalizeTriggerAxis(1f, seenNegativeBaseline: true), 3);

        // Right-stick aim emits pitch/turn ONLY while holding Fire
        Assert.Equal(InputButtons.None, GamepadMath.ComputeRightStickAimButtons(0.9f, -0.9f, 0.22f, isFireHeld: false));
        var aimUpRight = GamepadMath.ComputeRightStickAimButtons(0.8f, -0.7f, 0.22f, isFireHeld: true);
        Assert.True(aimUpRight.HasFlag(InputButtons.Up));
        Assert.True(aimUpRight.HasFlag(InputButtons.Right));
        Assert.False(aimUpRight.HasFlag(InputButtons.Down));
    }

    [Theory]
    [InlineData("storage", 73, 258, 1, 0)]
    [InlineData("rooftops", 47, 92, 1, 0)]
    [InlineData("policestation", 64, 165, 1, 1)]
    [InlineData("backstreets", 42, 92, 0, 0)]
    public void Batch1MapsLoadWithValidPathGridsMechanicsAndZeroWatchdogErrors(
        string mapId, int expectedNodes, int expectedBinds, int expectedElevators, int expectedRevolute)
    {
        var reg = LoadBase();
        Assert.True(reg.Maps.ContainsKey(mapId), $"Map '{mapId}' missing from base content.");
        var map = reg.Maps[mapId];
        Assert.NotNull(map.PathGrid);
        Assert.Equal(expectedNodes, map.PathGrid!.Nodes.Count);
        Assert.Equal(expectedBinds, map.PathGrid.Binds.Count);
        Assert.Equal(expectedElevators, map.Elevators.Count);
        Assert.Equal(expectedRevolute, map.RevoluteProps.Count);

        // Every bind endpoint must reference a valid node index
        foreach (var b in map.PathGrid.Binds)
        {
            Assert.InRange(b.FromId, 0, map.PathGrid.Nodes.Count - 1);
            Assert.InRange(b.ToId, 0, map.PathGrid.Nodes.Count - 1);
        }

        // Background & backdrop images must resolve to real files on disk
        Assert.NotNull(reg.ResolveAssetPath(map.BackgroundImage));
        if (!string.IsNullOrWhiteSpace(map.BackdropImage))
            Assert.NotNull(reg.ResolveAssetPath(map.BackdropImage));

        // Simulate 90 ticks with 4 fighters -> 0 watchdog errors, elevators move, revolute prop stays pinned
        var sim = new GameSimulation(reg, mapId, seed: 6042UL, spawnDynamicObjects: true);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 0 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "P2", CharacterIndex = 2, Team = 0 },
            new PlayerSpawnConfig { PlayerId = 2, Name = "P3", CharacterIndex = 3, Team = 0 },
            new PlayerSpawnConfig { PlayerId = 3, Name = "P4", CharacterIndex = 4, Team = 0 },
        });

        double? liftStartY = sim.MapRuntime.Elevators.Count > 0 ? sim.MapRuntime.Elevators[0].Body.GetPosition().Y : null;
        var propStart = mapId == "policestation" && sim.MapRuntime.NamedBodies.TryGetValue("propeller", out var propBody)
            ? propBody.GetPosition()
            : default;

        for (int t = 0; t < 90; t++) sim.Step();

        Assert.Equal(0, sim.Watchdog.ErrorCount);
        if (liftStartY.HasValue)
        {
            double liftEndY = sim.MapRuntime.Elevators[0].Body.GetPosition().Y;
            Assert.True(Math.Abs(liftEndY - liftStartY.Value) > 0.25, $"{mapId} elevator did not move!");
        }
        if (mapId == "policestation")
        {
            var propNow = sim.MapRuntime.NamedBodies["propeller"].GetPosition();
            double drift = Math.Sqrt(Math.Pow(propNow.X - propStart.X, 2) + Math.Pow(propNow.Y - propStart.Y, 2));
            Assert.True(drift < 0.2, $"PoliceStation WINDMILL_PROPELLER drifted off its revolute pin by {drift:F3} m!");
            Assert.Single(sim.MapRuntime.HitMask.WorldCircles);
        }
    }

    [Fact]
    public void HorizontalElevatorOscillatesAlongXAndKeepsYFixed()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 6050UL, spawnDynamicObjects: true);
        var el = sim.MapRuntime.Elevators[0];
        var horiz = new Superfighters.Core.Stage.ElevatorRuntime
        {
            Body = el.Body,
            OriginX = el.OriginX,
            OriginY = el.OriginY,
            TravelMeters = 4.0,
            Speed = 1.5,
            IsHorizontal = true,
            Phase = 0
        };
        sim.MapRuntime.Elevators[0] = horiz;

        for (int t = 0; t < 30; t++)
            sim.MapRuntime.UpdateElevators(1.0);

        Assert.True(Math.Abs(el.Body.GetPosition().X - horiz.OriginX) > 0.5, "Horizontal elevator must move along X.");
        Assert.Equal(horiz.OriginY, el.Body.GetPosition().Y, 6);
    }

    [Theory]
    [InlineData("storage")]
    [InlineData("rooftops")]
    [InlineData("policestation")]
    [InlineData("backstreets")]
    public void PathGridAStarFindsValidMultiFloorPathsAndMovesDynamicElevatorNodes(string mapId)
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, mapId, seed: 6100UL, spawnDynamicObjects: true);
        var grid = Superfighters.Core.AI.PathGrid.BuildFor(sim.MapRuntime);
        Assert.True(grid.Nodes.Count >= 40);

        // Verify A* routes between distant spawn pairs across floors
        var map = sim.MapRuntime.Map;
        var path = new List<Superfighters.Core.AI.PathStep>();
        int start = grid.FindNearestNode(map.PlayerSpawns[0].X, map.PlayerSpawns[0].Y);
        int goal = grid.FindNearestNode(map.PlayerSpawns[^1].X, map.PlayerSpawns[^1].Y);
        Assert.True(start >= 0 && goal >= 0);
        if (start != goal)
        {
            Assert.True(grid.FindPath(start, goal, path), $"Expected connected PathGrid route on {mapId} ({start} -> {goal}).");
            Assert.NotEmpty(path);
            Assert.Equal(goal, path[^1].Node.Index);
        }

        // Verify elevator-parented dynamic node moves when elevator advances
        if (sim.MapRuntime.Elevators.Count > 0)
        {
            var liftBody = sim.MapRuntime.Elevators[0].Body;
            var dynNode = grid.Nodes.First(n => ReferenceEquals(n.ParentBody, liftBody));
            double y0 = dynNode.PosY;
            for (int t = 0; t < 50; t++) sim.Step();
            grid.UpdateForTick(sim);
            Assert.True(Math.Abs(dynNode.PosY - y0) > 4.0, $"{mapId} elevator PathNode did not follow lift body (dy={Math.Abs(dynNode.PosY - y0):F2}px)!");
        }
    }

    [Fact]
    public void PathGridFallbackGeneratesNodesForCustomMapsWithoutExplicitPathGrid()
    {
        var reg = LoadBase();
        var clone = new MapDef
        {
            Id = "custom_mod",
            MapName = "CUSTOM",
            MapArea = reg.Maps["storage"].MapArea,
            GroundBoxes = reg.Maps["storage"].GroundBoxes,
            PathGrid = null
        };
        var runtime = new Superfighters.Core.Stage.MapRuntime(clone, reg, _ => { });
        runtime.Build(new TickRng(42), spawnDynamicObjects: false);
        var grid = Superfighters.Core.AI.PathGrid.BuildFor(runtime);
        Assert.True(grid.Nodes.Count >= 10, $"Expected fallback PathGrid nodes >= 10, got {grid.Nodes.Count}");
        Assert.True(grid.Binds.Count >= 10, $"Expected fallback PathGrid binds >= 10, got {grid.Binds.Count}");
    }

    [Theory]
    [InlineData("storage", BotDifficultyPreset.Hard)]
    [InlineData("rooftops", BotDifficultyPreset.Normal)]
    [InlineData("policestation", BotDifficultyPreset.Insane)]
    [InlineData("backstreets", BotDifficultyPreset.Easy)]
    public void CombatBotDriverIsDeterministicDealsCombatDamageAndZeroWatchdogErrors(string mapId, BotDifficultyPreset diff)
    {
        var reg = LoadBase();

        (ulong Hash, double TotalDamage, double TotalVerticalDelta, int WatchdogErrs) RunOnce()
        {
            var sim = new GameSimulation(reg, mapId, seed: 6200UL, spawnDynamicObjects: true)
            {
                AutoManageRounds = false
            };
            sim.Rules.BotDifficulty = diff;
            var spawns = Enumerable.Range(0, 4).Select(i => new PlayerSpawnConfig
            {
                PlayerId = i,
                Name = $"Bot{i + 1}",
                CharacterIndex = (i % 8) + 1,
                Team = 0,
                IsBot = true
            }).ToArray();
            sim.ConfigurePlayers(spawns, startWithCountdown: false);

            var driver = new Superfighters.Core.AI.CombatBotDriver(7777UL, diff);
            double[] startY = sim.Players.Select(p => p.PosY).ToArray();
            double[] maxDy = new double[4];

            for (int t = 0; t < 240; t++)
            {
                var inputs = driver.ComputeInputs(sim);
                sim.Step(inputs);
                for (int i = 0; i < 4; i++)
                    maxDy[i] = Math.Max(maxDy[i], Math.Abs(sim.Players[i].PosY - startY[i]));
            }

            ulong h = 14695981039346656037UL;
            double dmg = 0;
            foreach (var p in sim.Players)
            {
                dmg += Math.Max(0, 100.0 - p.State.Hp);
                h ^= (ulong)BitConverter.DoubleToInt64Bits(Math.Round(p.PosX, 6)); h *= 1099511628211UL;
                h ^= (ulong)BitConverter.DoubleToInt64Bits(Math.Round(p.PosY, 6)); h *= 1099511628211UL;
                h ^= (ulong)BitConverter.DoubleToInt64Bits(Math.Round(p.State.Hp, 6)); h *= 1099511628211UL;
            }
            return (h, dmg, maxDy.Sum(), sim.Watchdog.ErrorCount);
        }

        var runA = RunOnce();
        var runB = RunOnce();
        Assert.Equal(runA.Hash, runB.Hash);
        Assert.Equal(0, runA.WatchdogErrs);
        Assert.True(runA.TotalDamage > 0.0 || runA.TotalVerticalDelta > 20.0,
            $"{mapId}/{diff}: expected active combat or traversal (dmg={runA.TotalDamage:F1}, dy={runA.TotalVerticalDelta:F1}).");
    }

    [Fact]
    public void LobbySnapshotRoundTripsBotDifficultyUnderProtocolV4()
    {
        Assert.Equal((ushort)4, Superfighters.Core.Snapshots.SnapshotSerializer.ProtocolVersion);
        foreach (BotDifficultyPreset d in Enum.GetValues<BotDifficultyPreset>())
        {
            var src = new Superfighters.Core.Snapshots.LobbyStateSnapshot
            {
                RoomName = "AI Test Room",
                MapId = "policestation",
                RoundsToWin = 7,
                MatchRunning = false,
                GiveDefaultStartLoadout = true,
                BotDifficulty = d
            };
            byte[] wire = Superfighters.Core.Snapshots.SnapshotSerializer.WriteLobbyUpdate(src);
            using var ms = new MemoryStream(wire, 1, wire.Length - 1);
            using var br = new BinaryReader(ms);
            var dst = Superfighters.Core.Snapshots.SnapshotSerializer.ReadLobbyUpdate(br);
            Assert.Equal(d, dst.BotDifficulty);
            Assert.Equal("policestation", dst.MapId);
            Assert.True(dst.GiveDefaultStartLoadout);
        }
    }
}
