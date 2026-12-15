using System.Diagnostics;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// v1.0.0 End-to-End Verification Suite:
/// - Phase 1: Playtest fixes (Countdown lock, _cancelAimingAsap zero weapon lockout, collectable disarms, crate physics/cover escape, symmetric 3s HP regen, PoliceStation fans)
/// - Phase 2: Map 7/8 (Survival01) + SurvivalModeController waves, loadouts, medals, corpse despawn & determinism
/// - Phase 3: Map 8/8 (Tutorial) + all 15 interactive lessons -> completion, Lesson 13 crate auto-respawn, auto-revive
/// - Phase 4: Unified SaveGameManager (savegame.json roundtrip, legacy stage_progress.json migration, all 8 achievements)
/// - Phase 6: Portable vs Installed (%LOCALAPPDATA%\SuperfightersRemake) UserDataPathResolver
/// - Phase 7: All 8/8 official maps bit-for-bit determinism + 1,000-tick 4P combat performance & GC allocation gate
/// </summary>
public sealed class V100ReleaseCandidateTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public V100ReleaseCandidateTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    [Fact]
    public void Phase1_CountdownLock_BlocksHumanAndBotMovementUntilFight()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 100001UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = true,
            GiveDefaultStartLoadout = true
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Hero", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Bot", CharacterIndex = 2, Team = 2, IsBot = true, SpawnX = 285, SpawnY = 272 }
        }, startWithCountdown: true);

        var botDriver = new CombatBotDriver(100001UL, BotDifficultyPreset.Hard);
        var p0 = sim.GetPlayer(0)!;
        var p1 = sim.GetPlayer(1)!;

        // Let them settle vertically on tick 1..2 while countdown is active
        sim.Step();
        double lockedX0 = p0.PosX;
        double lockedX1 = p1.PosX;
        int startAmmo0 = p0.State.CurrentRangeWeapon?.Ammo ?? 0;

        for (int t = 0; t < 28; t++)
        {
            Assert.Equal(RoundPhase.Countdown, sim.Phase);
            Assert.False(p0.Activated);
            Assert.False(p1.Activated);

            var inputs = new List<InputFrame>
            {
                new(sim.Tick, 0, InputButtons.Right | InputButtons.Jump | InputButtons.Fire | InputButtons.Melee)
            };
            inputs.AddRange(botDriver.ComputeInputs(sim));
            sim.Step(inputs);

            Assert.Empty(sim.Projectiles.Projectiles);
            Assert.InRange(Math.Abs(p0.PosX - lockedX0), 0.0, 0.25);
            Assert.InRange(Math.Abs(p1.PosX - lockedX1), 0.0, 0.25);
        }

        Assert.Equal(startAmmo0, p0.State.CurrentRangeWeapon?.Ammo ?? 0);

        // Advance past countdown into Playing
        for (int t = 0; t < 40 && sim.Phase == RoundPhase.Countdown; t++)
            sim.Step();

        Assert.Equal(RoundPhase.Playing, sim.Phase);
        Assert.True(p0.Activated);
        Assert.True(p1.Activated);

        double startFightX = p0.PosX;
        for (int t = 0; t < 12; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right) });

        Assert.True(p0.PosX > startFightX + 5.0, "Player must move freely once FIGHT starts.");
    }

    [Fact]
    public void Phase1_AbortAimingOnFall_NeverLeavesWeaponLockedOut()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 100002UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Shooter", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Dummy", CharacterIndex = 2, Team = 2, SpawnX = 320, SpawnY = 272 }
        }, startWithCountdown: false);

        var p0 = sim.GetPlayer(0)!;
        p0.GiveWeapon("PISTOL");
        Assert.NotNull(p0.State.CurrentRangeWeapon);

        // Begin raising/aiming gun, then immediately knock player down mid-AFS!
        for (int t = 0; t < 3; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Fire) });

        p0.Fall(addInputVel: false);
        for (int t = 0; t < 48; t++)
            sim.Step();

        Assert.False(p0.State.Falling);
        Assert.True(p0.State.ControllAble);

        // Equip a fresh firearm and verify aiming + firing works cleanly on the first attempt!
        p0.GiveWeapon("PISTOL");
        int ammoBefore = p0.State.CurrentRangeWeapon!.Ammo;
        bool sawBullet = false;
        for (int t = 0; t < 20; t++)
        {
            var btn = t < 10 ? InputButtons.Fire : InputButtons.None;
            sim.Step(new[] { new InputFrame(sim.Tick, 0, btn) });
            if (sim.Projectiles.Projectiles.Count > 0)
                sawBullet = true;
        }

        Assert.True(sawBullet || p0.State.CurrentRangeWeapon!.Ammo < ammoBefore,
            "Firearm MUST NOT lock out after an interrupted aim/AFS knockdown.");
    }

    [Fact]
    public void Phase1_DisarmedFirearm_PreservesAmmoAndIsRecollectable_EmptyDropsAsZero()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 100003UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Fighter", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Puncher", CharacterIndex = 2, Team = 2, SpawnX = 212, SpawnY = 272 }
        }, startWithCountdown: false);

        var p0 = sim.GetPlayer(0)!;
        for (int i = 0; i < 4; i++) sim.Step();

        p0.GiveWeapon("PISTOL");
        p0.State.CurrentRangeWeapon!.Ammo = 7;

        // P0 aims PISTOL while P1 faces left and punches to disarm (CheckAimDrop(force: true))!
        for (int t = 0; t < 12 && p0.State.CurrentRangeWeapon != null; t++)
        {
            var p1Btn = t < 2 ? InputButtons.Left : InputButtons.Melee;
            sim.Step(new[]
            {
                new InputFrame(sim.Tick, 0, InputButtons.AimHold),
                new InputFrame(sim.Tick, 1, p1Btn)
            });
        }
        Assert.Null(p0.State.CurrentRangeWeapon);

        var dropBody = sim.World.WeaponList
            .FirstOrDefault(b => !b.IsDestroyed && b.UserData?.Payload is WeaponDropPayload);
        Assert.NotNull(dropBody);
        var payload = (WeaponDropPayload)dropBody!.UserData!.Payload!;
        Assert.Equal("PISTOL", payload.Weapon.Id);
        Assert.Equal(7, payload.Weapon.Ammo);

        // Wait past recovery + 12-tick pickup cooldown, then walk onto the dropped gun to re-collect it
        for (int t = 0; t < 60 && p0.State.CurrentRangeWeapon == null; t++)
        {
            double dx = dropBody.GetPosition().X * B2Settings.PixelsPerMeter - p0.MidPosX;
            InputButtons move = dx > 4 ? InputButtons.Right : dx < -4 ? InputButtons.Left : InputButtons.None;
            sim.Step(new[] { new InputFrame(sim.Tick, 0, move) });
        }

        Assert.NotNull(p0.State.CurrentRangeWeapon);
        Assert.Equal("PISTOL", p0.State.CurrentRangeWeapon!.Id);
        Assert.Equal(7, p0.State.CurrentRangeWeapon.Ammo);

        // Now shoot/empty the gun (1 bullet left -> fire -> tosses empty scrap with Ammo == 0)
        p0.State.CurrentRangeWeapon.Ammo = 1;
        for (int t = 0; t < 24 && p0.State.CurrentRangeWeapon != null; t++)
        {
            var btn = t < 10 ? InputButtons.Fire : InputButtons.None;
            sim.Step(new[] { new InputFrame(sim.Tick, 0, btn) });
        }
        Assert.Null(p0.State.CurrentRangeWeapon);
        var emptyDrop = sim.World.WeaponList
            .LastOrDefault(b => !b.IsDestroyed && b.UserData?.Payload is WeaponDropPayload wp && wp.Weapon.Ammo == 0);
        Assert.NotNull(emptyDrop);
    }

    [Fact]
    public void Phase1_TakingCoverRollEscape_Symmetric3sRegen_AndPoliceStationFanScale()
    {
        var reg = LoadBase();

        // 1. PoliceStation fans scaled to Flash 0.8684x (9.55 x 9.55)
        Assert.True(reg.Maps.TryGetValue("policestation", out var psMap));
        var fans = psMap!.AmbientProps.Where(p => p.Kind == "FAN").ToList();
        Assert.Equal(4, fans.Count);
        Assert.All(fans, f =>
        {
            Assert.InRange(f.Width, 9.50, 9.60);
            Assert.InRange(f.Height, 9.50, 9.60);
        });

        // 2. Symmetric 3s (72 ticks) HP regeneration for Human and Bot
        var sim = new GameSimulation(reg, "storage", seed: 100004UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Human", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Bot", CharacterIndex = 2, Team = 2, IsBot = true, SpawnX = 285, SpawnY = 272 }
        }, startWithCountdown: false);

        var human = sim.GetPlayer(0)!;
        var bot = sim.GetPlayer(1)!;
        human.ExplosionHit(0, 0, 10);
        bot.ExplosionHit(0, 0, 10);
        Assert.Equal(90.0, human.State.Hp, 2);
        Assert.Equal(90.0, bot.State.Hp, 2);

        // Before 3s (60 ticks), neither should regenerate yet
        for (int t = 0; t < 60; t++) sim.Step();
        Assert.Equal(90.0, human.State.Hp, 2);
        Assert.Equal(90.0, bot.State.Hp, 2);

        // After 5s total (120 ticks), BOTH must have regenerated identically!
        for (int t = 0; t < 60; t++) sim.Step();
        Assert.True(human.State.Hp > 93.0, $"Expected human HP regen > 93, got {human.State.Hp:F2}");
        Assert.Equal(human.State.Hp, bot.State.Hp, 3);

        // 3. Roll cleanly exits TakingCover
        human.State.TakingCover = true;
        human.State.Kneeling = true;
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Down | InputButtons.Kneel) });
        Assert.False(human.State.TakingCover, "Rolling while TakingCover must immediately exit cover.");
    }

    [Fact]
    public void Phase2_Survival01_Schema_Waves_Medals_CorpseDespawn_AndDeterminism()
    {
        var reg = LoadBase();
        Assert.True(reg.Maps.TryGetValue("survival01", out var map));
        Assert.Equal("SURVIVAL", map!.MapName);
        Assert.Equal(10, map.FlashLevelIndex);
        Assert.Equal("images/2547.png", map.BackgroundImage);
        Assert.Equal(20, map.GroundBoxes.Count);
        Assert.Equal(2, map.GroundPolygons.Count);
        Assert.Equal(2, map.Portals.Count);
        Assert.All(map.Portals, p =>
        {
            Assert.False(p.InverseX);
            Assert.False(p.InverseY);
        });
        Assert.Equal(2, map.Buttons.Count);
        Assert.Equal(7, map.HangingLamps.Count);
        Assert.Equal(4, map.AmbientProps.Count);
        Assert.Equal(3, map.ForegroundRects.Count);
        Assert.NotNull(map.PathGrid);
        Assert.Equal(37, map.PathGrid!.Nodes.Count);
        Assert.Equal(110, map.PathGrid.Binds.Count);

        // Official 30+ Flash wave loadouts
        Assert.Equal((null, "GRENADE", null), SurvivalModeController.GetWaveLoadout(1));
        Assert.Equal(("PISTOL", "GRENADE", null), SurvivalModeController.GetWaveLoadout(2));
        Assert.Equal(("SHOTGUN", "GRENADE", "MACHETE"), SurvivalModeController.GetWaveLoadout(6));
        Assert.Equal(("FLAMETHROWER", "GRENADE", "AXE"), SurvivalModeController.GetWaveLoadout(9));
        Assert.Equal(("MAGNUM", "GRENADE", "SWORD"), SurvivalModeController.GetWaveLoadout(28));
        Assert.Equal(("SNIPER", "GRENADE", "SWORD"), SurvivalModeController.GetWaveLoadout(29));
        Assert.Equal(("BAZOOKA", "GRENADE", "SWORD"), SurvivalModeController.GetWaveLoadout(30));

        // Medal thresholds & score formula
        var stats = new SurvivalStats { Wave = 8, Kills = 14, DamageBonus = 60, TotalMins = 2, TotalSecs = 30, TotalParts = 0 };
        Assert.True(stats.BronzeMedal && stats.SilverMedal && stats.GoldMedal);
        Assert.Equal(8 * 100 + 14 * 500 + 60 * 5 + 150 * 50, stats.TotalScore);

        // Deterministic twin Survival runs through Wave 2 (550 ticks > 2s + 20s)
        var simA = new GameSimulation(reg, "survival01", seed: 100020UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false,
            SurvivalMode = new SurvivalModeController(1)
        };
        var simB = new GameSimulation(reg, "survival01", seed: 100020UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false,
            SurvivalMode = new SurvivalModeController(1)
        };
        var spawns = new[] { new PlayerSpawnConfig { PlayerId = 0, Name = "Survivor", CharacterIndex = 1, Team = 1, SpawnX = 320, SpawnY = 230 } };
        simA.ConfigurePlayers(spawns, startWithCountdown: false);
        simB.ConfigurePlayers(spawns, startWithCountdown: false);

        var botA = new CombatBotDriver(100020UL, BotDifficultyPreset.Normal);
        var botB = new CombatBotDriver(100020UL, BotDifficultyPreset.Normal);

        for (int t = 0; t < 560; t++)
        {
            // Keep human topped up so test deterministically reaches Wave 2
            if (simA.Players[0].State.Hp < 80) simA.Players[0].State.Hp = 100;
            if (simB.Players[0].State.Hp < 80) simB.Players[0].State.Hp = 100;

            simA.Step(botA.ComputeInputs(simA));
            simB.Step(botB.ComputeInputs(simB));
        }

        Assert.Equal(0, simA.Watchdog.ErrorCount);
        Assert.Equal(simA.ComputeStateHash(), simB.ComputeStateHash());
        Assert.True(simA.SurvivalMode.Stats.Wave >= 2, $"Expected Wave >= 2, got {simA.SurvivalMode.Stats.Wave}");
        Assert.True(simA.SurvivalMode.TotalBotsSpawned >= 4);

        // Corpse despawn cleanup keeps player count bounded when bots are killed
        foreach (var bot in simA.Players.Where(p => p.IsBot).ToList())
            bot.ExplosionHit(0, 0, 150);

        for (int t = 0; t < 160; t++)
        {
            if (simA.Players[0].State.Hp < 80) simA.Players[0].State.Hp = 100;
            simA.Step();
        }
        Assert.DoesNotContain(simA.Players, p => p.IsBot && p.CanDespawn);
    }

    [Fact]
    public void Phase3_Tutorial_All15LessonsToCompletion_CrateRespawn_AndAutoRevive()
    {
        var reg = LoadBase();
        Assert.True(reg.Maps.TryGetValue("tutorial", out var map));
        Assert.Equal("TUTORIAL", map!.MapName);
        Assert.Equal(1, map.FlashLevelIndex);
        Assert.Equal("images/2516.png", map.BackgroundImage);
        Assert.Equal(4, map.GroundBoxes.Count);
        Assert.NotNull(map.PathGrid);
        Assert.Equal(10, map.PathGrid!.Nodes.Count);
        Assert.Equal(18, map.PathGrid.Binds.Count);
        Assert.True(reg.PremadeObjects.ContainsKey("TUTORIAL_TARGET"));
        Assert.True(reg.PremadeObjects.ContainsKey("TUTORIAL_TARGET_R"));

        var tut = new TutorialModeController();
        var sim = new GameSimulation(reg, "tutorial", seed: 100030UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false,
            GiveDefaultStartLoadout = false,
            TutorialMode = tut
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Trainee", CharacterIndex = 1, Team = 1, SpawnX = 170, SpawnY = 198 }
        }, startWithCountdown: false);

        var p0 = sim.GetPlayer(0)!;
        void StepBtns(InputButtons btn, int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
                sim.Step(new[] { new InputFrame(sim.Tick, 0, btn) });
        }

        // Step 1: Move Left & Right
        StepBtns(InputButtons.None, 2);
        StepBtns(InputButtons.Left, 6);
        StepBtns(InputButtons.Right, 6);
        Assert.Equal(2, tut.CurrentStep);

        // Step 2: Jump & Crouch (wait for touchdown before kneeling)
        StepBtns(InputButtons.Jump, 4);
        for (int i = 0; i < 36 && !p0.State.OnGround; i++)
            StepBtns(InputButtons.None, 1);
        StepBtns(InputButtons.Down | InputButtons.Kneel, 4);
        Assert.Equal(3, tut.CurrentStep);

        // Step 3: Roll
        StepBtns(InputButtons.Right | InputButtons.Down | InputButtons.Kneel, 4);
        StepBtns(InputButtons.None, 14);
        Assert.Equal(4, tut.CurrentStep);

        // Step 4: Sprint Left & Right
        StepBtns(InputButtons.None, 2);
        StepBtns(InputButtons.Left | InputButtons.Sprint, 8);
        StepBtns(InputButtons.Right | InputButtons.Sprint, 8);
        Assert.Equal(5, tut.CurrentStep);

        // Step 5: Dive
        StepBtns(InputButtons.Right | InputButtons.DiveAction, 4);
        StepBtns(InputButtons.None, 20);
        Assert.Equal(6, tut.CurrentStep);

        // Step 6: Defeat paused training bot
        var bot = sim.Players.FirstOrDefault(p => p.IsBot);
        Assert.NotNull(bot);
        Assert.True(bot!.BotPaused);
        bot.ExplosionHit(0, 0, 150);
        StepBtns(InputButtons.None, 2);
        Assert.Equal(7, tut.CurrentStep);

        // Step 7: Pick up Pistol (infinite ammo)
        var pistolDrop = sim.World.WeaponList.First(b => !b.IsDestroyed && b.UserData?.Payload is WeaponDropPayload);
        Assert.True(((WeaponDropPayload)pistolDrop.UserData!.Payload!).Weapon.InfiniteAmmo);
        p0.GiveWeapon("PISTOL");
        StepBtns(InputButtons.None, 2);
        Assert.Equal(8, tut.CurrentStep);
        Assert.Equal(3, tut.TargetsRemaining);

        // Step 8: Destroy all 3 pistol targets
        foreach (var tb in sim.World.AllDynamicObjectList.Where(b => !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.PremadeType.StartsWith("TUTORIAL_TARGET")).ToList())
            sim.QueueBodyDestruction(tb);
        StepBtns(InputButtons.None, 2);
        Assert.Equal(9, tut.CurrentStep);

        // Step 9: Swap to Rifle
        p0.GiveWeapon("RIFLE");
        StepBtns(InputButtons.None, 2);
        Assert.Equal(10, tut.CurrentStep);
        Assert.Equal(4, tut.TargetsRemaining);

        // Step 10: Destroy all 4 rifle targets
        foreach (var tb in sim.World.AllDynamicObjectList.Where(b => !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.PremadeType.StartsWith("TUTORIAL_TARGET")).ToList())
            sim.QueueBodyDestruction(tb);
        StepBtns(InputButtons.None, 2);
        Assert.Equal(11, tut.CurrentStep);

        // Step 11: Pick up Grenade
        p0.GiveWeapon("GRENADE", 3);
        StepBtns(InputButtons.None, 2);
        Assert.Equal(12, tut.CurrentStep);
        Assert.Equal(2, tut.TargetsRemaining);

        // Step 12: Destroy both grenade targets -> spawns Lesson 13 CRATE
        foreach (var tb in sim.World.AllDynamicObjectList.Where(b => !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.PremadeType.StartsWith("TUTORIAL_TARGET")).ToList())
            sim.QueueBodyDestruction(tb);
        StepBtns(InputButtons.None, 2);
        Assert.Equal(13, tut.CurrentStep);

        // Step 13a: Verify CRATE auto-respawns if destroyed!
        var crate = sim.World.AllDynamicObjectList.FirstOrDefault(b => !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.PremadeType == "CRATE");
        Assert.NotNull(crate);
        sim.QueueBodyDestruction(crate!);
        StepBtns(InputButtons.None, 3);
        var respawnedCrate = sim.World.AllDynamicObjectList.FirstOrDefault(b => !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.PremadeType == "CRATE");
        Assert.NotNull(respawnedCrate);

        // Step 13b: Walk beside respawned crate, stop, then push into it to take real Flash cover -> Step 14
        for (int i = 0; i < 80 && tut.CurrentStep == 13; i++)
        {
            double crateX = respawnedCrate!.GetPosition().X * B2Settings.PixelsPerMeter;
            double dx = crateX - p0.MidPosX;
            if (Math.Abs(dx) > 16.0)
            {
                StepBtns(dx > 0 ? InputButtons.Right : InputButtons.Left, 1);
            }
            else
            {
                StepBtns(InputButtons.None, 2);
                StepBtns(dx > 0 ? InputButtons.Right : InputButtons.Left, 1);
            }
        }
        Assert.Equal(14, tut.CurrentStep);

        // Auto-revive check: if player dies in Tutorial, auto-revive at (124, 199) with full HP!
        p0.KillByHazard("TEST", "GIB");
        StepBtns(InputButtons.None, 2);
        Assert.Equal(100.0, p0.State.Hp, 2);
        Assert.False(p0.State.IgnoreMe);
        Assert.InRange(Math.Abs(p0.PosX - 124.0), 0.0, 2.0);

        // Step 14: Pick up SLOMO10 -> Step 15
        p0.GiveWeapon("SLOMO10", 1);
        StepBtns(InputButtons.None, 2);
        Assert.Equal(15, tut.CurrentStep);

        // Step 15: Activate Slowmo powerup -> Step 16 (Completed!)
        StepBtns(InputButtons.Powerup, 2);
        Assert.Equal(TutorialModeController.CompletedStep, tut.CurrentStep);
        Assert.True(tut.Completed);
        Assert.Equal(RoundPhase.MatchOver, sim.Phase);
    }

    [Fact]
    public void Phase4_SaveGameManager_MigratesLegacyProgress_TracksRecords_AndUnlocksAll8Achievements()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"sf_save_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string legacyPath = Path.Combine(tmpDir, "stage_progress.json");
            string savePath = Path.Combine(tmpDir, "savegame.json");
            File.WriteAllText(legacyPath, "{ \"ClearedStages\": [1, 2, 3, 4, 5, 6], \"LastSelectedStage\": 7 }");

            // Automatic migration from legacy stage_progress.json -> savegame.json
            var save = SaveGameManager.Load(savePath, legacyStageProgressPath: legacyPath);
            Assert.Equal(6, save.ClearedStages.Count);
            Assert.Equal(7, save.LastSelectedStage);
            Assert.True(save.HasAchievement(AchievementCatalog.StageHalfway));
            Assert.True(File.Exists(savePath));

            // Record Tutorial, Survival Solo (Wave 8 -> Bronze+Silver+Gold), Co-op, remaining Stages (incl. Stage 12 Boss), and 50+ kills
            save.RecordTutorialCompleted();
            bool soloBest = save.RecordSurvivalRun(new SurvivalStats { PlayerCount = 1, Wave = 8, Kills = 35, DamageBonus = 120, TotalMins = 3, TotalSecs = 10 });
            bool coopBest = save.RecordSurvivalRun(new SurvivalStats { PlayerCount = 2, Wave = 5, Kills = 20, DamageBonus = 40, TotalMins = 2, TotalSecs = 5 });
            Assert.True(soloBest);
            Assert.True(coopBest);

            for (int st = 7; st <= 12; st++)
                save.RecordStageCleared(st);

            SaveGameManager.Save(savePath, save);

            var reloaded = SaveGameManager.Load(savePath);
            Assert.True(reloaded.TutorialCompleted);
            Assert.Equal(12, reloaded.ClearedStages.Count);
            Assert.Equal(8, reloaded.BestSurvivalSolo.BestWave);
            Assert.Equal(5, reloaded.BestSurvivalCoop.BestWave);
            Assert.Equal(AchievementCatalog.All.Count, reloaded.UnlockedAchievements.Count);
            foreach (var ach in AchievementCatalog.All)
                Assert.True(reloaded.HasAchievement(ach.Id), $"Expected achievement '{ach.Id}' unlocked.");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Phase6_UserDataPathResolver_DistinguishesPortableFlag_VsInstalledAndReadOnlyDirs()
    {
        string root = Path.Combine(Path.GetTempPath(), $"sf_paths_test_{Guid.NewGuid():N}");
        string installPortable = Path.Combine(root, "PortableCopy");
        string installSetup = Path.Combine(root, "InstalledCopy");
        string fakeLocalAppData = Path.Combine(root, "LocalAppData");
        Directory.CreateDirectory(installPortable);
        Directory.CreateDirectory(installSetup);
        Directory.CreateDirectory(fakeLocalAppData);

        try
        {
            // 1. Explicit portable.flag + writable -> Portable mode beside exe
            File.WriteAllText(Path.Combine(installPortable, UserDataPathResolver.PortableFlagFileName), "portable=true");
            var portableRes = UserDataPathResolver.Resolve(installPortable, fakeLocalAppData, _ => true);
            Assert.True(portableRes.IsPortable);
            Assert.Equal(Path.GetFullPath(installPortable), portableRes.UserDataDir);
            Assert.Equal(Path.Combine(Path.GetFullPath(installPortable), "savegame.json"), portableRes.SaveGamePath);

            // 2. Installed copy with unins000.exe (no portable.flag) -> %LOCALAPPDATA%\SuperfightersRemake
            File.WriteAllText(Path.Combine(installSetup, "unins000.exe"), "stub");
            string legacyAppDir = Path.Combine(fakeLocalAppData, UserDataPathResolver.LegacyAppFolderName);
            Directory.CreateDirectory(legacyAppDir);
            File.WriteAllText(Path.Combine(legacyAppDir, "savegame.json"), "{ \"TutorialCompleted\": true }");

            var installedRes = UserDataPathResolver.Resolve(installSetup, fakeLocalAppData, _ => true);
            string expectedAppData = Path.Combine(Path.GetFullPath(fakeLocalAppData), UserDataPathResolver.InstalledAppFolderName);
            Assert.False(installedRes.IsPortable);
            Assert.Equal(expectedAppData, installedRes.UserDataDir);
            Assert.True(File.Exists(installedRes.SaveGamePath), "Legacy %LOCALAPPDATA%\\Superfighters\\savegame.json must migrate automatically.");

            // 3. Read-only directory (even with portable.flag) -> graceful fallback to %LOCALAPPDATA%\SuperfightersRemake
            var readOnlyRes = UserDataPathResolver.Resolve(installPortable, fakeLocalAppData, _ => false);
            Assert.False(readOnlyRes.IsPortable);
            Assert.Equal(expectedAppData, readOnlyRes.UserDataDir);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Phase7_All8OfficialMaps_LoadAndSimulateDeterministically()
    {
        var reg = LoadBase();
        string[] expectedMaps = { "storage", "rooftops", "policestation", "backstreets", "hazardous", "testingfloor", "survival01", "tutorial" };
        Assert.Equal(8, reg.Maps.Count);
        foreach (string id in expectedMaps)
            Assert.True(reg.Maps.ContainsKey(id), $"Missing official map '{id}'.");

        foreach (string mapId in expectedMaps)
        {
            ulong seed = 100700UL + (ulong)mapId.Length * 31UL;
            var simA = new GameSimulation(reg, mapId, seed: seed, spawnDynamicObjects: true) { AutoManageRounds = false };
            var simB = new GameSimulation(reg, mapId, seed: seed, spawnDynamicObjects: true) { AutoManageRounds = false };

            var spawns = new[]
            {
                new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, IsBot = true },
                new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, IsBot = true }
            };
            simA.ConfigurePlayers(spawns, startWithCountdown: false);
            simB.ConfigurePlayers(spawns, startWithCountdown: false);

            var botA = new CombatBotDriver(seed, BotDifficultyPreset.Normal);
            var botB = new CombatBotDriver(seed, BotDifficultyPreset.Normal);

            for (int t = 0; t < 120; t++)
            {
                simA.Step(botA.ComputeInputs(simA));
                simB.Step(botB.ComputeInputs(simB));
            }

            Assert.Equal(0, simA.Watchdog.ErrorCount);
            Assert.Equal(simA.ComputeStateHash(), simB.ComputeStateHash());
        }
    }

    [Fact]
    public void Phase7_PerformanceAndGcAllocationGate_1000Ticks4PlayerCombat()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 100999UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, IsBot = true },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, IsBot = true },
            new PlayerSpawnConfig { PlayerId = 2, Name = "Agent", CharacterIndex = 3, Team = 3, IsBot = true },
            new PlayerSpawnConfig { PlayerId = 3, Name = "Billy", CharacterIndex = 4, Team = 4, IsBot = true }
        }, startWithCountdown: false);

        sim.GetPlayer(0)!.GiveWeapon("SNIPER");
        sim.GetPlayer(1)!.GiveWeapon("UZI");
        sim.GetPlayer(2)!.GiveWeapon("SWORD");
        sim.GetPlayer(3)!.GiveWeapon("PISTOL");

        var bots = new CombatBotDriver(100999UL, BotDifficultyPreset.Hard);

        // Warmup 120 ticks so JIT / TieredPGO caches are hot
        for (int w = 0; w < 120; w++)
        {
            for (int pi = 0; pi < sim.Players.Count; pi++)
                if (sim.Players[pi].State.Hp < 60) sim.Players[pi].State.Hp = 100;
            sim.Step(bots.ComputeInputs(sim));
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var swTotal = Stopwatch.StartNew();
        double aiTotalMs = 0;
        double simTotalMs = 0;
        const int MeasuredTicks = 1000;
        for (int t = 0; t < MeasuredTicks; t++)
        {
            for (int pi = 0; pi < sim.Players.Count; pi++)
            {
                if (sim.Players[pi].State.Hp < 60) sim.Players[pi].State.Hp = 100;
                if (sim.Players[pi].State.CurrentRangeWeapon is { Ammo: <= 1 } rw) rw.Ammo = 12;
            }
            double t0 = swTotal.Elapsed.TotalMilliseconds;
            var frames = bots.ComputeInputs(sim);
            double t1 = swTotal.Elapsed.TotalMilliseconds;
            sim.Step(frames);
            double t2 = swTotal.Elapsed.TotalMilliseconds;
            aiTotalMs += t1 - t0;
            simTotalMs += t2 - t1;
        }
        swTotal.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        double avgTotalMs = swTotal.Elapsed.TotalMilliseconds / MeasuredTicks;
        double avgAiMs = aiTotalMs / MeasuredTicks;
        double avgSimMs = simTotalMs / MeasuredTicks;
        double bytesPerTick = (allocAfter - allocBefore) / (double)MeasuredTicks;
        _output.WriteLine($"[PERF 1000-tick 4P] total={avgTotalMs:F3} ms/tick (sim={avgSimMs:F3} ms, ai={avgAiMs:F3} ms), alloc={bytesPerTick:F0} B/tick");

        Assert.Equal(0, sim.Watchdog.ErrorCount);
        Assert.True(avgTotalMs < 2.5, $"Average 4P combat tick exceeded budget: total={avgTotalMs:F3} ms (sim={avgSimMs:F3}, ai={avgAiMs:F3}, limit < 2.5 ms).");
        Assert.True(bytesPerTick < 16384.0, $"Average 4P combat GC allocation exceeded budget: {bytesPerTick:F0} bytes/tick (limit < 16384 B).");
    }

    [Fact]
    public void V100_BotBreaksVerticalGlassWindow_ToReachObjective()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "rooftops", seed: 101001UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = false,
            GiveDefaultStartLoadout = false
        };

        // Reproduce exact Rooftops lift-window scenario: bot inside room right beside the vertical
        // glass wall at x=245 (y=247..285), enemy on the left rooftop building across the gap
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Bot", CharacterIndex = 1, Team = 2, IsBot = true, BotDifficulty = BotDifficultyPreset.Normal, SpawnX = 258, SpawnY = 283 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Target", CharacterIndex = 2, Team = 1, IsBot = false, SpawnX = 160, SpawnY = 278 }
        }, startWithCountdown: false);

        var windowGlass = sim.World.IsGlassList
            .FirstOrDefault(g => !g.IsDestroyed && Math.Abs(g.GetPosition().X * B2Settings.PixelsPerMeter - 245.0) < 5.0);
        Assert.NotNull(windowGlass);

        var bots = new CombatBotDriver(101001UL, BotDifficultyPreset.Normal);
        for (int t = 0; t < 96 && !windowGlass!.IsDestroyed; t++)
        {
            var inputs = bots.ComputeInputs(sim);
            sim.Step(inputs);
        }

        Assert.True(windowGlass!.IsDestroyed, "Bot MUST shatter the blocking 3px vertical glass window to reach its path objective.");
    }

    [Fact]
    public void V100_ComfyChair_HasCompoundFlatBaseAndDoesNotRollAway()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 101002UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Observer", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 }
        }, startWithCountdown: false);

        // Spawn COMFY_CHAIR on flat Storage floor (x=250 px, y=268 px)
        var chair = sim.MapRuntime.SpawnPremadeObject("COMFY_CHAIR", 250.0 / B2Settings.PixelsPerMeter, 266.0 / B2Settings.PixelsPerMeter);
        Assert.NotNull(chair);
        Assert.Equal(2, chair!.Shapes.Count); // Circle + flat 14x9 bottom box (MapPremadeItems.as:2014-2023)

        // Let it settle onto the floor
        for (int t = 0; t < 30; t++) sim.Step();
        double settledX = chair.GetPosition().X * B2Settings.PixelsPerMeter;

        // Give a gentle nudge — with flat base, it should settle upright rather than rolling endlessly
        chair.WakeUp();
        chair.SetLinearVelocity(new B2Vec2(0.8, 0.0));
        for (int t = 0; t < 96; t++) sim.Step();

        double finalX = chair.GetPosition().X * B2Settings.PixelsPerMeter;
        double finalSpeed = Math.Abs(chair.GetLinearVelocity().X) + Math.Abs(chair.GetAngularVelocity());
        Assert.InRange(Math.Abs(finalX - settledX), 0.0, 45.0);
        Assert.True(finalSpeed < 0.25, $"COMFY_CHAIR kept rolling unexpectedly (speed={finalSpeed:F3}).");
    }

    [Fact]
    public void V100_FlashWorldBars_ShowHealthBarHidesAtFullHp_AndTriggersOnDamageAndSprint()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 101003UL, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Fighter", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 }
        }, startWithCountdown: false);

        var p0 = sim.GetPlayer(0)!;
        sim.Step();

        // At steady full HP & full stamina, Flash hides BOTH world bars!
        Assert.False(p0.State.ShowHealthBar);
        Assert.Equal(100.0, p0.State.SprintEnergy, 2);

        // Taking damage immediately shows the translucent health bar, then hides it after ~30 ticks (~1.25s)
        p0.ExplosionHit(0, 0, 10);
        Assert.True(p0.State.ShowHealthBar);
        for (int t = 0; t < 34; t++) sim.Step();
        Assert.False(p0.State.ShowHealthBar, "Health bar should fade out after _showHealthTimer reaches -24.");

        // Sprinting drains SprintEnergy < 100 so the translucent white bottom stamina bar renders!
        for (int t = 0; t < 8; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint) });
        Assert.True(p0.State.SprintEnergy < 100.0, "Sprinting must lower SprintEnergy below 100 to reveal bottom stamina bar.");
    }
}
