using System.Text.Json;
using Superfighters.Content;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// v0.1.5 1:1 Flash Parity Test Suite verified against live Flash SWF telemetry
/// captured in logs/flash_capture_20261201_155432.jsonl (golden fixture: Fixtures/flash_capture_golden.json).
/// </summary>
public sealed class FlashParityCaptureTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    private static JsonDocument LoadGoldenFixture()
    {
        string path = Path.Combine(RepoPaths.Root, "tests", "Superfighters.Tests", "Fixtures", "flash_capture_golden.json");
        Assert.True(File.Exists(path), $"Golden Flash fixture missing at {path}");
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    private static GameSimulation CreateStorageSim(GameContentRegistry reg, bool spawnDynamic = false, ulong seed = 20261201UL)
    {
        var sim = new GameSimulation(reg, "storage", seed: seed, spawnDynamicObjects: spawnDynamic)
        {
            AutoManageRounds = false
        };
        sim.WeaponSpawns.Enabled = false;
        return sim;
    }

    [Fact]
    public void InputEdgeLatch_LatchesOneFrameTapAcross60HzTo24HzAndDetectsDoubleTapSprint()
    {
        var latch = new InputEdgeLatch();

        // Simulate a 1-frame Jump + Fire tap on render frame 1 (60 Hz), then released on frame 2 before 24 Hz sim tick
        latch.Poll(InputButtons.Jump | InputButtons.Fire, nowSeconds: 1.000);
        latch.Poll(InputButtons.None, nowSeconds: 1.016);

        var consumed = latch.Consume(InputButtons.None);
        Assert.True((consumed & InputButtons.Jump) != 0, "1-frame Jump tap must be latched for the next 24 Hz tick");
        Assert.True((consumed & InputButtons.Fire) != 0, "1-frame Fire tap must be latched for the next 24 Hz tick");

        // Subsequent tick should NOT repeat the latched tap
        var next = latch.Consume(InputButtons.None);
        Assert.Equal(InputButtons.None, next);

        // Classic Flash double-tap Right within 240 ms triggers Sprint pulse on the next tick
        latch.Reset();
        latch.Poll(InputButtons.Right, nowSeconds: 2.000);
        latch.Poll(InputButtons.None, nowSeconds: 2.050);
        latch.Poll(InputButtons.Right, nowSeconds: 2.120);
        var sprintTick = latch.Consume(InputButtons.Right);
        Assert.True((sprintTick & InputButtons.Right) != 0);
        Assert.True((sprintTick & InputButtons.Sprint) != 0, "Double-tap Right within 240 ms must activate Sprint");

        // Releasing Right clears double-tap Sprint
        latch.Poll(InputButtons.None, nowSeconds: 2.200);
        var released = latch.Consume(InputButtons.None);
        Assert.True((released & InputButtons.Sprint) == 0);
    }

    [Fact]
    public void ClassicFlashControls_AutoPickupEmptySlot_SwapWithDownMelee_AndAbortAimWithMelee()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        sim.GiveDefaultStartLoadout = false; // Specifically tests auto-pickup into an empty ranged slot
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 }
        });
        var p0 = sim.GetPlayer(0)!;
        for (int i = 0; i < 4; i++) sim.Step();

        // 1. Empty range slot auto-picks up a PISTOL on the floor without pressing any button
        var pistolBody = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons["PISTOL"]), 202, 270, 0, 0);
        for (int i = 0; i < 4; i++) sim.Step();
        Assert.Equal("PISTOL", p0.State.CurrentRangeWeapon?.Id);
        Assert.True(pistolBody.IsDestroyed, "Auto-picked weapon body must be removed from world");

        // 2. Occupied range slot highlights nearby RIFLE via IndicationWeaponBodyId instead of auto-swapping
        var rifleBody = sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(reg.Weapons["RIFLE"]), 202, 270, 0, 0);
        int rifleBodyId = rifleBody.UserData!.IdNumber;
        for (int i = 0; i < 3; i++) sim.Step();
        Assert.Equal("PISTOL", p0.State.CurrentRangeWeapon?.Id);
        Assert.Equal(rifleBodyId, p0.IndicationWeaponBodyId);

        // 3. Pressing DOWN + MELEE swaps PISTOL -> RIFLE and does NOT immediately re-grab dropped PISTOL
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Down | InputButtons.Kneel) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Down | InputButtons.Kneel | InputButtons.Melee) });
        for (int i = 0; i < 4; i++) sim.Step();
        Assert.Equal("RIFLE", p0.State.CurrentRangeWeapon?.Id);

        // 4. Hold Fire to draw & aim rifle (DrawDelay=3), then press Melee while still aiming -> aborts aim cleanly without shooting or swinging
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Fire) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Fire) });
        Assert.True(p0.State.Aiming, "Player should be aiming while holding Fire");

        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Fire | InputButtons.Melee) });
        Assert.False(p0.State.Aiming, "Pressing Melee while aiming must abort aim (Flash Player.as:6965)");
        Assert.False(p0.Animation.CurrentAnimation.StartsWith("PUNCH_", StringComparison.Ordinal), "Aborting aim with Melee must NOT trigger a melee swing");
    }

    [Fact]
    public void DiveKinematicsAndHelpRotation_MatchLiveFlashGoldenCapture()
    {
        using var fixture = LoadGoldenFixture();
        var dives = fixture.RootElement.GetProperty("dives");
        Assert.True(dives.GetArrayLength() >= 1, "Golden fixture must contain recorded Flash dives");

        // Verify live Flash golden dive parameters
        var firstDive = dives[0];
        double flashInitVy = firstDive.GetProperty("initVy").GetDouble();
        double flashDiveSpeed = firstDive.GetProperty("diveSpeed").GetDouble();
        var flashArc = firstDive.GetProperty("arc");
        double flashFrame1Rot = flashArc[0].GetProperty("helpRot").GetDouble();
        double flashFrame2Rot = flashArc[1].GetProperty("helpRot").GetDouble();

        Assert.Equal(-3.0, flashInitVy, precision: 2);
        Assert.Equal(3.5, flashDiveSpeed, precision: 2);
        Assert.InRange(flashFrame1Rot, -13.0, -12.6);
        Assert.InRange(flashFrame2Rot - flashFrame1Rot, 1.4, 1.6);

        // Run identical SPRINT + DOWN dive in C# simulation
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 160, SpawnY = 272 }
        });
        var p0 = sim.GetPlayer(0)!;
        for (int i = 0; i < 4; i++) sim.Step();

        // Build sprint
        for (int i = 0; i < 10; i++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint) });

        // Trigger DIVE (Classic Flash: SPRINT + DOWN|KNEEL)
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel) });
        Assert.Equal("DIVE", p0.Animation.CurrentAnimation);
        Assert.Equal(flashDiveSpeed, Math.Abs(p0.State.AirVelocityX), precision: 2);
        Assert.InRange(p0.Animation.HelpRotation, flashFrame1Rot - 0.1, flashFrame1Rot + 0.1);

        double prevRot = p0.Animation.HelpRotation;
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right) });
        Assert.Equal("DIVE", p0.Animation.CurrentAnimation);
        Assert.InRange(p0.Animation.HelpRotation - prevRot, 1.45, 1.55);

        // Continue until landing — must transition automatically into ROLL like all 11 Flash dives
        bool landedIntoRoll = false;
        for (int i = 0; i < 30; i++)
        {
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
            if (p0.Animation.CurrentAnimation == "ROLL")
            {
                landedIntoRoll = true;
                break;
            }
        }
        Assert.True(landedIntoRoll, "DIVE must land automatically into ROLL (matching all 11 live Flash dives)");
    }

    [Fact]
    public void ItemDurabilityAndResistanceMultipliers_MatchLiveFlashCapture()
    {
        using var fixture = LoadGoldenFixture();
        var flashItems = fixture.RootElement.GetProperty("itemResistances");
        var reg = LoadBase();

        // BARREL_EXPLOSIVE (barrel_01)
        var expBarrel = reg.PremadeObjects["BARREL_EXPLOSIVE"];
        var fBarrel01 = flashItems.GetProperty("barrel_01").GetProperty("multipliers");
        Assert.Equal(50.0, expBarrel.MaxHp);
        Assert.Equal(fBarrel01.GetProperty("IMPACT").GetDouble(), expBarrel.ResistanceImpact, precision: 2);
        Assert.Equal(fBarrel01.GetProperty("BULLET").GetDouble(), expBarrel.ResistanceBullet, precision: 2);
        Assert.Equal(fBarrel01.GetProperty("EXPLOSION").GetDouble(), expBarrel.ResistanceExplosion, precision: 2);
        Assert.Equal(0.7, expBarrel.ResistanceFire, precision: 2);
        Assert.Equal(6.0, expBarrel.FireLifeSpan, precision: 2);
        Assert.True(expBarrel.DrawHitBox);
        Assert.True(expBarrel.IsExplosiveBarrel);
        Assert.True(expBarrel.TriggersExplosion);

        // BARREL (barrel_02) indestructible
        var plainBarrel = reg.PremadeObjects["BARREL"];
        Assert.False(plainBarrel.Destructible);
        Assert.Equal(0.0, plainBarrel.ResistanceBullet);
        Assert.Equal(0.0, plainBarrel.ResistanceExplosion);

        // CRATE (crate_01)
        var crate = reg.PremadeObjects["CRATE"];
        var fCrate = flashItems.GetProperty("crate_01").GetProperty("multipliers");
        Assert.Equal(40.0, crate.MaxHp);
        Assert.Equal(fCrate.GetProperty("BULLET").GetDouble(), crate.ResistanceBullet, precision: 2);
        Assert.Equal(fCrate.GetProperty("EXPLOSION").GetDouble(), crate.ResistanceExplosion, precision: 2);
        Assert.Equal(fCrate.GetProperty("IMPACT").GetDouble(), crate.ResistanceImpact, precision: 2);

        // GASCAN (DrawHitBox=false, fireburst-only)
        var gascan = reg.PremadeObjects["GASCAN"];
        Assert.Equal(50.0, gascan.MaxHp);
        Assert.False(gascan.DrawHitBox);
        Assert.True(gascan.IsExplosiveBarrel);
        Assert.False(gascan.TriggersExplosion);
        Assert.Equal("GASCAN", gascan.FireBurstType);

        // LAMP_1 & HANGING_LAMP
        var lamp1 = reg.PremadeObjects["LAMP_1"];
        var hangLamp = reg.PremadeObjects["HANGING_LAMP"];
        Assert.Equal(flashItems.GetProperty("lamp_1").GetProperty("multipliers").GetProperty("BULLET").GetDouble(), lamp1.ResistanceBullet, precision: 2);
        Assert.Equal(flashItems.GetProperty("hanging_lamp").GetProperty("multipliers").GetProperty("BULLET").GetDouble(), hangLamp.ResistanceBullet, precision: 2);
        Assert.False(hangLamp.DrawHitBox);
    }

    [Fact]
    public void ExplosiveBarrel_TwoStageChainReaction_SpawnsBurningWreckAndDetonatesIntoRealDebris()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        var barrel = sim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", 215.0 / 30.0, 265.0 / 30.0)!;
        var bd = (BodyData)barrel.UserData!.Payload!;

        // 1. Impact does 0 damage to BARREL_EXPLOSIVE
        bd.ApplyImpactDamage(12.0);
        Assert.Equal(50.0, bd.Hp);

        // 2. Single pistol bullet (10 raw * 100 mult = 1000 dmg) switches barrel to Frame 2 alert for 1 tick
        bd.ApplyBulletDamage(10.0);
        Assert.Equal(0.0, bd.Hp);
        Assert.Equal(2, bd.VisualFrame);
        Assert.False(barrel.IsDestroyed);

        // 3. Next tick explodes (stage 1) and spawns burning BARREL_WRECK
        bool sawStage1Explosion = false;
        B2Body? wreck = null;
        for (int t = 0; t < 4; t++)
        {
            sim.Step();
            if (sim.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion && e.Name == "BARREL_EXPLOSIVE"))
                sawStage1Explosion = true;
            wreck ??= sim.World.AllDynamicObjectList.FirstOrDefault(b => (b.UserData?.Payload as BodyData)?.PremadeType == "BARREL_WRECK");
        }
        Assert.True(sawStage1Explosion, "BARREL_EXPLOSIVE must trigger stage-1 explosion after 1-tick frame 2 delay");
        Assert.NotNull(wreck);
        var wreckData = (BodyData)wreck!.UserData!.Payload!;
        Assert.True(wreckData.ObjectOnFire, "BARREL_WRECK must spawn on fire");

        // 4. After ObjectTimer (6 ticks) expires, BARREL_WRECK arms (ResistanceImpact=100, Explosion=100, Bullet=100)
        //    and explodes a 2nd time into real BARREL_DEBRIS_01..03 bodies!
        bool sawStage2Explosion = false;
        bool sawBarrelDebris = false;
        for (int t = 0; t < 90; t++)
        {
            sim.Step();
            if (sim.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion && e.Name == "BARREL_WRECK"))
                sawStage2Explosion = true;
            if (sim.World.AllDynamicObjectList.Any(b => (b.UserData?.Payload as BodyData)?.PremadeType.StartsWith("BARREL_DEBRIS_") == true))
                sawBarrelDebris = true;
            if (sawStage2Explosion && sawBarrelDebris) break;
        }
        Assert.True(sawStage2Explosion, "BARREL_WRECK must detonate a 2nd time once armed (impact or sleep+fire)");
        Assert.True(sawBarrelDebris, "BARREL_WRECK detonation must spawn real BARREL_DEBRIS_01..03 premade bodies");
    }

    [Fact]
    public void GascanDestruction_EmitsFireOnlyWithoutExplosionShockwave()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        var gascan = sim.MapRuntime.SpawnPremadeObject("GASCAN", 215.0 / 30.0, 265.0 / 30.0)!;
        var bd = (BodyData)gascan.UserData!.Payload!;

        bd.ApplyBulletDamage(10.0);
        Assert.Equal(2, bd.VisualFrame);

        bool anyExplosion = false;
        for (int t = 0; t < 5; t++)
        {
            sim.Step();
            if (sim.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion))
                anyExplosion = true;
        }

        Assert.True(gascan.IsDestroyed);
        Assert.False(anyExplosion, "GASCAN must NOT trigger an explosion shockwave (Flash MapPremadeItems.as:988-992)");
        Assert.True(sim.Fires.Nodes.Count >= 10, "GASCAN must release a fireburst of fire nodes");
    }

    [Fact]
    public void PlayerAndBarrelGroundClearance_NeverOverlapsBody()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 215, SpawnY = 272 }
        });
        var barrel = sim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", 190.0 / 30.0, 265.0 / 30.0)!;
        var p0 = sim.GetPlayer(0)!;

        // Settle barrel, walk left into it, then kneel (Down | Kneel) into COVER
        for (int t = 0; t < 35; t++)
        {
            InputButtons btns = t < 12 ? InputButtons.None
                : t < 24 ? InputButtons.Left
                : InputButtons.Down | InputButtons.Kneel;
            sim.Step(new[] { new InputFrame(sim.Tick, 0, btns) });
        }

        double bx = barrel.GetPosition().X * B2Settings.PixelsPerMeter;
        double dx = Math.Abs(p0.PosX - bx);
        Assert.True(dx >= 9.0, $"Player must stay outside barrel hitbox (|dx|={dx:F2}px, expected >= 9.0px)");
    }

    [Fact]
    public void SpriteDatabaseMultiLayerAndCoverOffsets_All8CharactersValid()
    {
        var reg = LoadBase();
        var db = reg.SpriteDatabase;
        string[] fighters =
        {
            "player_johnny", "player_boris", "player_agent", "player_billy",
            "player_scott", "player_funnyman", "player_mac", "player_jeff"
        };

        foreach (string key in fighters)
        {
            Assert.True(db.Characters.TryGetValue(key, out var ch), $"Missing character {key} in sprite_database.json");
            Assert.True(ch!.Labels.TryGetValue("COVER", out var coverLabel));
            var coverSub = db.SubSprites[coverLabel!.ChildId!.Value.ToString()];
            Assert.True(coverSub.OffsetX < 0, $"{key} COVER OffsetX must be negative (-6.5), got {coverSub.OffsetX}");

            Assert.True(ch.Labels.TryGetValue("DIVE", out var diveLabel));
            var diveSub = db.SubSprites[diveLabel!.ChildId!.Value.ToString()];
            Assert.True(diveSub.HelpMcChildId.HasValue, $"{key} DIVE must link to its unrotated HELPMC inner sprite");
            Assert.True(db.SubSprites.ContainsKey(diveSub.HelpMcChildId.Value.ToString()));

            int aimMultiCount = 0;
            foreach (var (label, def) in ch.Labels)
            {
                if (label.StartsWith("AIM_", StringComparison.Ordinal) && label != "AIM_TURN")
                {
                    Assert.True(def.Layers.Count >= 2, $"{key}.{label} must preserve ANIM torso + ANIM_WPN layers (got {def.Layers.Count})");
                    Assert.Contains(def.Layers, l => string.Equals(l.ChildName, "ANIM", StringComparison.OrdinalIgnoreCase));
                    Assert.Contains(def.Layers, l => string.Equals(l.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase));
                    aimMultiCount++;
                }
            }
            Assert.Equal(10, aimMultiCount);
        }
    }

    [Fact]
    public void EffectsJson_AllOriginalFlashSpriteFoldersExistOnDisk()
    {
        var reg = LoadBase();
        Assert.True(reg.Effects.Count >= 40, $"Expected >= 40 Flash effect mappings in effects.json, got {reg.Effects.Count}");
        Assert.True(reg.Effects.ContainsKey("EXPLOSION_CENTRUM"));
        Assert.True(reg.Effects.ContainsKey("EXPLOSION_CIRCLE"));
        Assert.True(reg.Effects.ContainsKey("FIRE"));
        Assert.True(reg.Effects.ContainsKey("MUZZLE_FLASH_PISTOL"));
        Assert.True(reg.Effects.ContainsKey("PICKUP_RIFLE"));

        foreach (var (key, def) in reg.Effects)
        {
            Assert.NotEmpty(def.VariantFolders);
            int start = def.FixedFrame ?? 1;
            int end = def.FixedFrame ?? Math.Max(1, def.FrameCount);
            foreach (string folder in def.VariantFolders)
            {
                for (int frame = start; frame <= end; frame++)
                {
                    string rel = $"{folder.TrimEnd('/')}/{frame}.png";
                    string? resolved = reg.ResolveAssetPath(rel);
                    Assert.True(resolved != null && File.Exists(resolved), $"Effect '{key}' missing PNG frame: {rel}");
                }
            }
        }
    }

    [Fact]
    public void AimPersistence_ConsecutiveShotsPreserveAimAngleWithoutReset()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 180, SpawnY = 272 }
        });
        var p0 = sim.GetPlayer(0)!;
        p0.GiveWeapon("PISTOL");
        int startAmmo = p0.State.CurrentRangeWeapon!.Ammo;

        // Draw pistol and tilt aim upward
        for (int t = 0; t < 8; t++)
        {
            var btns = InputButtons.Fire | (t >= 3 && t <= 6 ? InputButtons.Up : InputButtons.None);
            sim.Step(new[] { new InputFrame(sim.Tick, 0, btns) });
        }
        double aimedPitch = p0.State.CurrentAimPitch;
        Assert.True(aimedPitch < -10.0, $"Expected upward aim pitch < -10 deg, got {aimedPitch:F2}");

        // Release Fire -> fires Shot 1 while KEEPING Aiming=true & exact CurrentAimPitch (Flash BackToIdleTimer=6)
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
        Assert.Equal(startAmmo - 1, p0.State.CurrentRangeWeapon.Ammo);
        Assert.True(p0.State.Aiming, "Must stay aiming after releasing Fire (Flash BackToIdleTimer=6)");
        Assert.Equal(aimedPitch, p0.State.CurrentAimPitch, precision: 2);

        // Press Fire again within BackToIdleTimer window and hold through cooldown -> must NOT reset CurrentAimPitch!
        for (int t = 0; t < 7; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Fire) });
        Assert.True(p0.State.Aiming);
        Assert.Equal(aimedPitch, p0.State.CurrentAimPitch, precision: 2);

        // Release Fire -> fires Shot 2 at the EXACT same angle
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
        Assert.Equal(startAmmo - 2, p0.State.CurrentRangeWeapon.Ammo);
        Assert.Equal(aimedPitch, p0.State.CurrentAimPitch, precision: 2);

        // Release and wait past BackToIdleTimer -> returns cleanly to IDLE
        for (int t = 0; t < 12; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
        Assert.False(p0.State.Aiming, "Should exit aiming cleanly after BackToIdleTimer expires");
    }

    [Fact]
    public void WeaponSockets_MatchLiveFlashSniperPistolShotgunRifleAndAimSquare()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 }
        });
        var p0 = sim.GetPlayer(0)!;
        p0.GiveWeapon("SNIPER");

        // Aim straight right (CurrentAimPitch = 0) past START_SNIPER draw (2f + 2t AimTurningAroundDelay)
        for (int t = 0; t < 6; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Fire) });

        // Live SWF values for Johnny AIM_SNIPER: ANIM_WPN=(-4,-12), LAZER_CENTER=(10,-3.5), FIRE_CENTER=(18.5,-1)
        var (lazerX, lazerY) = p0.GetWeaponSocketWorld("SNIPER", "LAZER_CENTER");
        Assert.Equal(p0.PosX - 4.0 + 10.0, lazerX, precision: 2);
        Assert.Equal(p0.PosY - 12.0 - 3.5, lazerY, precision: 2);
        Assert.True(p0.LaserVisible && p0.LaserPoints.Count >= 2);
        Assert.Equal(lazerX, p0.LaserPoints[0].X, precision: 2);
        Assert.Equal(lazerY, p0.LaserPoints[0].Y, precision: 2);
        Assert.True(p0.AimSquareVisible, "Human player must display Flash white aim square (_aim_mc)");

        // Live Flash capture values for PISTOL, SHOTGUN, RIFLE FIRE_CENTER
        var (pistolX, pistolY) = p0.GetWeaponSocketWorld("PISTOL", "FIRE_CENTER");
        Assert.Equal(p0.PosX - 3.0 + 8.05, pistolX, precision: 2);
        Assert.Equal(p0.PosY - 12.0 - 3.5, pistolY, precision: 2);

        var (shotgunX, shotgunY) = p0.GetWeaponSocketWorld("SHOTGUN", "FIRE_CENTER");
        Assert.Equal(p0.PosX - 4.0 + 13.5, shotgunX, precision: 2);
        Assert.Equal(p0.PosY - 12.0 - 1.0, shotgunY, precision: 2);

        var (rifleX, rifleY) = p0.GetWeaponSocketWorld("RIFLE", "FIRE_CENTER");
        Assert.Equal(p0.PosX - 4.0 + 16.0, rifleX, precision: 2);
        Assert.Equal(p0.PosY - 12.0 - 1.0, rifleY, precision: 2);
    }

    [Fact]
    public void DiveGrab_FreezesDiveFrame_RotatesVictimDoll_AndTracksSmoothly()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 155, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 212, SpawnY = 272 }
        });
        var p0 = sim.GetPlayer(0)!;
        var p1 = sim.GetPlayer(1)!;

        for (int t = 0; t < 13; t++)
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint), new InputFrame(sim.Tick, 1, InputButtons.None) });
        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel), new InputFrame(sim.Tick, 1, InputButtons.None) });

        bool sawGrab = false;
        for (int t = 0; t < 10; t++)
        {
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right), new InputFrame(sim.Tick, 1, InputButtons.None) });
            if (p0.State.GrabbedPlayer)
            {
                sawGrab = true;
                Assert.True(p1.State.GrabbedByPlayer);
                Assert.Equal("DIVE", p0.Animation.CurrentAnimation);
                Assert.Equal(1, p0.Animation.CurrentFrame);
                Assert.Equal("GRABBED", p1.Animation.CurrentAnimation);
                Assert.True(Math.Abs(p1.Animation.GrabRotation + p0.Animation.HelpRotation) <= 2.0,
                    $"Victim GrabRotation ({p1.Animation.GrabRotation:F2}) should mirror -HelpRotation ({-p0.Animation.HelpRotation:F2})");
                Assert.True(Math.Abs(p1.PosX - p1.PrevPosX) < 10.0,
                    $"Grabbed victim PrevPosX must track smoothly (delta={Math.Abs(p1.PosX - p1.PrevPosX):F2})");
            }
        }
        Assert.True(sawGrab, "Diver should catch Boris mid-dive");
    }

    [Fact]
    public void JumpKickMode_RemakeEnhancedRecoils_ClassicFlashDoesNotRecoil()
    {
        var reg = LoadBase();

        (double vx, double vy, double victimHp) RunJumpKick(JumpKickMode mode)
        {
            var sim = CreateStorageSim(reg);
            sim.JumpKickMode = mode;
            sim.ConfigurePlayers(new[]
            {
                new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 190, SpawnY = 272 },
                new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 208, SpawnY = 272 }
            });
            var p0 = sim.GetPlayer(0)!;
            var p1 = sim.GetPlayer(1)!;
            for (int t = 0; t < 3; t++) sim.Step();
            // Jump right toward Boris, then trigger JumpKick once airborne >= 2.5 ticks
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Jump), new InputFrame(sim.Tick, 1, InputButtons.None) });
            for (int t = 0; t < 4; t++)
                sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Melee), new InputFrame(sim.Tick, 1, InputButtons.None) });
            return (p0.State.AirVelocityX, p0.State.AirVelocityY, p1.State.Hp);
        }

        var remake = RunJumpKick(JumpKickMode.RemakeEnhanced);
        var classic = RunJumpKick(JumpKickMode.ClassicFlash);

        Assert.True(remake.victimHp < 100.0, "RemakeEnhanced JumpKick must damage opponent");
        Assert.True(classic.victimHp < 100.0, "ClassicFlash JumpKick must damage opponent");
        Assert.True(remake.vx < -0.5, $"RemakeEnhanced must apply backward recoil (got vx={remake.vx:F2})");
        Assert.True(classic.vx >= 0.0, $"ClassicFlash must NOT apply artificial backward recoil (got vx={classic.vx:F2})");
    }

    [Fact]
    public void ElevatorStance_KinematicLiftMatchesFlashFeetOffsetWithoutGap()
    {
        var reg = LoadBase();
        var sim = CreateStorageSim(reg, spawnDynamic: true);
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 86.5, SpawnY = 250.0 }
        });
        // Grab active elevator AFTER ConfigurePlayers (which rebuilds MapRuntime via ResetRound)
        Assert.NotEmpty(sim.MapRuntime.Elevators);
        var lift = sim.MapRuntime.Elevators[0].Body;
        var p0 = sim.GetPlayer(0)!;

        // Let lift rise out of the floor pit into the shaft, then place Johnny cleanly on the deck
        for (int t = 0; t < 35; t++) sim.Step();
        var lpStart = lift.GetPosition() * B2Settings.PixelsPerMeter;
        p0.SetCoordinates(lpStart.X, lpStart.Y - 3.5, resetPrev: true);
        for (int t = 0; t < 4; t++) sim.Step();

        var diffs = new List<double>();
        for (int t = 0; t < 40; t++)
        {
            sim.Step();
            var lp = lift.GetPosition() * B2Settings.PixelsPerMeter;
            if (p0.State.OnGround)
                diffs.Add(lp.Y - p0.PosY);
        }

        Assert.True(diffs.Count >= 30, $"Player must stay grounded on kinematic elevator (grounded {diffs.Count}/40 ticks)");
        double avg = diffs.Average();
        Assert.InRange(avg, 2.5, 4.4);
    }
}
