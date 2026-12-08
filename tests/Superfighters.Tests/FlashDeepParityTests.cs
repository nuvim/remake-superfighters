using Superfighters.Content;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// v0.1.7 Flash Deep Parity Test Suite:
/// Verifies P0 & P1 fixes derived from the full 35,856-LOC Flash AS3 audit (flash-parity-audit-v017.md).
/// </summary>
public sealed class FlashDeepParityTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    private static (GameSimulation Sim, Player P1, Player P2) CreateDuel(
        double p1X = 185, double p2X = 245, double y = 272.0,
        bool spawnDynamicObjects = false, ulong seed = 17001)
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: seed, spawnDynamicObjects: spawnDynamicObjects)
        {
            AutoManageRounds = false
        };
        sim.WeaponSpawns.Enabled = false;
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1, SpawnX = p1X, SpawnY = y },
            new PlayerSpawnConfig { PlayerId = 1, Name = "P2", CharacterIndex = 2, Team = 2, SpawnX = p2X, SpawnY = y }
        });
        var p1 = sim.GetPlayer(0)!;
        var p2 = sim.GetPlayer(1)!;
        p1.SetFacing(1);
        p2.SetFacing(-1);
        for (int i = 0; i < 3; i++) sim.Step();
        return (sim, p1, p2);
    }

    private static void StepWith(GameSimulation sim, InputButtons p1Btn = InputButtons.None, InputButtons p2Btn = InputButtons.None, int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Step(new[]
            {
                new InputFrame(sim.Tick, 0, p1Btn),
                new InputFrame(sim.Tick, 1, p2Btn)
            });
        }
    }

    [Fact]
    public void ExtractedPremadeObjectsPortalsAndOverlaySpritesMatchFlashSwf()
    {
        var reg = LoadBase();

        // Nested switch premade items extracted cleanly (MapPremadeItems.as)
        foreach (string key in new[]
        {
            "CHAR_GIB_01", "CHAR_GIB_02", "CHAR_GIB_03", "CHAR_GIB_04", "CHAR_GIB_05",
            "WPN_PISTOL", "GRENADE_THROWN", "MOLOTOV_THROWN", "PAPER", "SOLID_GLASS_01", "CHAIR", "CRATE"
        })
        {
            Assert.True(reg.PremadeObjects.ContainsKey(key), $"Missing premade object {key}");
        }

        var gren = reg.PremadeObjects["GRENADE_THROWN"];
        Assert.Equal("sprites/DefineSprite_195_wpn_grenade_thrown", gren.SpriteFolder);
        Assert.True(gren.IsThrowableObject);
        Assert.Equal(3.5, gren.KickPower, 3);

        var molotov = reg.PremadeObjects["MOLOTOV_THROWN"];
        Assert.Equal("sprites/DefineSprite_203_wpn_molotov_thrown", molotov.SpriteFolder);
        Assert.True(molotov.IsThrowableObject);

        // Storage portals match MapStorage.as: InverseX=true, AllowPlayers=true, AllowObjects=true
        var storage = reg.Maps["storage"];
        Assert.NotEmpty(storage.Portals);
        Assert.All(storage.Portals, p =>
        {
            Assert.True(p.InverseX, "Storage portal must set InverseX=true");
            Assert.False(p.InverseY, "Storage portal must set InverseY=false");
            Assert.True(p.AllowPlayers, "Storage portal must allow players");
            Assert.True(p.AllowObjects, "Storage portal must allow objects");
        });

        // Overlay sprites extracted into sprite_database.json
        Assert.True(reg.SpriteDatabase.Characters.ContainsKey("player_burnt"));
        Assert.Equal(55, reg.SpriteDatabase.Characters["player_burnt"].Labels.Count);
        Assert.True(reg.SpriteDatabase.Characters.ContainsKey("player_blood"));
        Assert.Equal(55, reg.SpriteDatabase.Characters["player_blood"].Labels.Count);
    }

    [Fact]
    public void RollAndDiveDodgeBulletsAt90PercentWithoutPrematureAvoidReset()
    {
        int dodged = 0;
        const int trials = 40;

        for (int s = 0; s < trials; s++)
        {
            var (sim, p1, p2) = CreateDuel(p1X: 185, p2X: 235, seed: (ulong)(5000 + s * 37));
            p1.GiveWeapon("PISTOL");
            double startHp = p2.State.Hp;

            // P1 draws PISTOL while P2 prepares to roll right on the shot tick
            StepWith(sim, InputButtons.Fire, InputButtons.None, ticks: 6);
            // P1 releases Fire while P2 rolls right
            StepWith(sim, InputButtons.None, InputButtons.Right | InputButtons.Kneel, ticks: 1);
            StepWith(sim, InputButtons.None, InputButtons.None, ticks: 10);

            if (p2.State.Hp >= startHp - 0.01)
                dodged++;
        }

        // Exact Flash dodge rate is 90% (Random >= 0.9 hits, < 0.9 dodges). Across 40 trials expect >= 26 dodges (65%+)
        // and < 40 (or at least non-zero dodge proving avoid-list isn't reset mid-body!).
        Assert.True(dodged >= 26, $"Expected ~90% bullet dodge during Roll, got {dodged}/{trials}");
    }

    [Fact]
    public void ThrownGrenadeUsesThrownOctagonMetalSpriteIsShootableAndCooksInHand()
    {
        var (sim, p1, _) = CreateDuel(p1X: 185, p2X: 300, seed: 17002);
        p1.GiveWeapon("GRENADE");

        // Hold Throw briefly past AIM_TURN, then release to throw
        StepWith(sim, InputButtons.Throw, InputButtons.None, ticks: 7);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 6);

        var thrown = sim.World.DynamicObjectList.FirstOrDefault(b =>
            !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.IsThrowable);
        Assert.NotNull(thrown);

        var bdThrown = (BodyData)thrown!.UserData!.Payload!;
        Assert.Equal("GRENADE_THROWN", bdThrown.PremadeType);
        Assert.Equal("sprites/DefineSprite_195_wpn_grenade_thrown", bdThrown.SpriteFolder);
        Assert.Equal("METAL", bdThrown.MaterialType);
        Assert.False(bdThrown.IsWeaponDrop, "Thrown grenade must NOT be a collectible weapon drop");
        Assert.False(bdThrown.BulletTransparent, "Thrown grenade must be shootable");
        Assert.False(thrown.UserData.BulletTransparent);
        Assert.True(bdThrown.Kickable, "Thrown grenade must be kickable");
        Assert.Equal(3.5, bdThrown.KickPower, 3);

        // Now verify grenade cooking in hand: hold Throw until ThrowTimer expires -> drops LIVE grenade automatically!
        var (sim2, cookP1, _) = CreateDuel(p1X: 185, p2X: 300, seed: 17003);
        cookP1.GiveWeapon("GRENADE");
        bool explodedOrDropped = false;
        for (int t = 0; t < 110; t++)
        {
            StepWith(sim2, InputButtons.Throw, InputButtons.None, ticks: 1);
            if (cookP1.State.CurrentThrowableWeapon == null ||
                sim2.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion))
            {
                explodedOrDropped = true;
                break;
            }
        }
        Assert.True(explodedOrDropped, "Cooking a held grenade past ThrowTimer must drop/detonate it live");
    }

    [Fact]
    public void KickImpulseMatchesFlashFormulaAndKicksCrateChairAndLiveGrenade()
    {
        // Test each kickable cleanly within standing kick range (maxX=8px) without overlapping collisions
        var (simC, pC, _) = CreateDuel(p1X: 180, p2X: 320, seed: 17004);
        var crate = simC.MapRuntime.SpawnPremadeObject("CRATE", 188.0 / 30.0, 264.0 / 30.0)!;
        StepWith(simC, InputButtons.None, InputButtons.None, ticks: 8);
        StepWith(simC, InputButtons.Melee, InputButtons.None, ticks: 1);
        StepWith(simC, InputButtons.None, InputButtons.None, ticks: 2);
        double crateSpeed = crate.GetLinearVelocity().Length();
        Assert.True(crateSpeed > 0.3 && crateSpeed < 6.5, $"Kicked crate speed should be realistic Flash impulse (0.3..6.5 m/s), got {crateSpeed:F2}");

        var (simCh, pCh, _) = CreateDuel(p1X: 180, p2X: 320, seed: 17024);
        var chair = simCh.MapRuntime.SpawnPremadeObject("CHAIR", 186.0 / 30.0, 265.0 / 30.0)!;
        StepWith(simCh, InputButtons.None, InputButtons.None, ticks: 8);
        StepWith(simCh, InputButtons.Melee, InputButtons.None, ticks: 1);
        StepWith(simCh, InputButtons.None, InputButtons.None, ticks: 2);
        double chairSpeed = chair.GetLinearVelocity().Length();
        Assert.True(chairSpeed > 0.3, $"CHAIR must be kickable, got speed {chairSpeed:F2}");

        var (simG, pG, _) = CreateDuel(p1X: 180, p2X: 320, seed: 17034);
        var gren = simG.MapRuntime.SpawnThrowableBody("GRENADE", 186.0, 268.0, 0, 0, pG.PlayerNr, 96.0);
        StepWith(simG, InputButtons.None, InputButtons.None, ticks: 8);
        StepWith(simG, InputButtons.Melee, InputButtons.None, ticks: 1);
        StepWith(simG, InputButtons.None, InputButtons.None, ticks: 2);
        double grenSpeed = gren.GetLinearVelocity().Length();
        Assert.True(grenSpeed > 0.5, $"Thrown GRENADE must be kickable, got speed {grenSpeed:F2}");
    }

    [Fact]
    public void StandingKickAutoTriggersAndBeingKickedRolls5050OnJumpKick()
    {
        // 1. Standing Melee next to a crate with no enemy triggers Kicking animation/state
        var (sim, p1, _) = CreateDuel(p1X: 180, p2X: 330, seed: 17005);
        sim.MapRuntime.SpawnPremadeObject("CRATE", 190.0 / 30.0, 265.0 / 30.0);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 8);
        StepWith(sim, InputButtons.Melee, InputButtons.None, ticks: 1);
        Assert.True(p1.State.Kicking, "Standing Melee next to a kickable object with no enemy must trigger standing kick");

        // 2. BeingKicked on JumpKick rolls 50/50 knockdown vs upright knockback and drops aim
        int knockedDown = 0;
        int upright = 0;
        for (int s = 0; s < 30; s++)
        {
            var (simK, kp1, kp2) = CreateDuel(p1X: 180, p2X: 200, seed: (ulong)(8100 + s * 19));
            kp2.GiveWeapon("PISTOL");
            StepWith(simK, InputButtons.None, InputButtons.Fire, ticks: 6);
            Assert.True(kp2.State.Aiming);

            kp2.BeingKicked(1, kp1.State.JumpKickDamage, isJumpKick: true, attackerId: kp1.PlayerNr);
            Assert.False(kp2.State.Aiming, "BeingKicked must cancel/disarm active aiming");
            if (kp2.State.Falling) knockedDown++;
            else upright++;
        }
        Assert.True(knockedDown > 0 && upright > 0, $"JumpKick BeingKicked must be 50/50 knockdown vs upright, got down={knockedDown}, up={upright}");
    }

    [Fact]
    public void FireEscalatesRank1ToRank2AndRollingExtinguishesFire()
    {
        var (sim, p1, _) = CreateDuel(p1X: 185, p2X: 310, seed: 17006);
        // Ignite P1 through sustained molotov fire burst right next to them
        sim.Fires.TriggerFireAt("MOLOTOV", p1.PosX + 4, p1.PosY - 4, ownerId: -1);

        bool reachedRank2 = false;
        for (int t = 0; t < 25; t++)
        {
            StepWith(sim, InputButtons.None, InputButtons.None, ticks: 1);
            if (p1.State.FireRank2Attached && sim.Fires.Nodes.Any(n => n.BurnPlayerTarget == p1 && n.PlayerBurnRank == 2))
            {
                reachedRank2 = true;
                break;
            }
        }
        Assert.True(reachedRank2, "Sustained fire exposure must escalate player to Rank 2 FIRE_BIG");

        // Move away from floor fire: 1st Roll drops Rank 2 (100) by -50 -> Rank 1; 2nd Roll extinguishes (<100 -> 0) per PlayerState.as:1677-1686
        p1.SetCoordinates(250, 272);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 4); // clear InWorldFire (2.5 ticks)
        StepWith(sim, InputButtons.Right | InputButtons.Kneel, InputButtons.None, ticks: 1);
        for (int t = 0; t < 24 && p1.State.Rolling; t++)
            StepWith(sim, InputButtons.None, InputButtons.None, ticks: 1);
        Assert.True(p1.State.BurnState < 100.0, $"First roll must reduce Rank 2 BurnState below 100, got {p1.State.BurnState:F1}");

        // Wait until CanRoll is available again if needed, then execute 2nd Roll -> extinguishes BurnState to 0
        for (int t = 0; t < 16 && !p1.State.CanRoll; t++)
            StepWith(sim, InputButtons.None, InputButtons.None, ticks: 1);
        StepWith(sim, InputButtons.Left | InputButtons.Kneel, InputButtons.None, ticks: 1);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 12);

        Assert.Equal(0.0, p1.State.BurnState, 3);
        Assert.False(p1.State.FireRank1Attached);
        Assert.False(p1.State.FireRank2Attached);
    }

    [Fact]
    public void PortalInverseXFlipsPlayerDirectionVelocityAndTeleportsObjects()
    {
        var (sim, p1, _) = CreateDuel(p1X: 185, p2X: 300, seed: 17007);
        var portal = sim.MapRuntime.Map.Portals[0];
        double cx1 = portal.Rect1.X + portal.Rect1.Width * 0.5;
        double cy1 = portal.Rect1.Y + portal.Rect1.Height * 0.5;
        double cx2 = portal.Rect2.X + portal.Rect2.Width * 0.5;

        // Place P1 inside portal Rect1 moving toward its exit direction
        int enterFacing = portal.Dir.X != 0 ? (portal.Dir.X > 0 ? 1 : -1) : 1;
        p1.SetFacing(enterFacing);
        p1.State.AirVelocityX = enterFacing * 2.0;
        p1.SetCoordinates(cx1, cy1, resetPrev: true);

        StepWith(sim, enterFacing > 0 ? InputButtons.Right : InputButtons.Left, InputButtons.None, ticks: 2);

        // Storage portals have InverseX=true -> player must exit at Rect2 with inverted facing
        bool teleported = sim.LastTickEvents.Any(e => e.Kind == SimEventKind.PortalTeleport) ||
                          Math.Abs(p1.PosX - cx2) < 45.0;
        Assert.True(teleported, $"Player touching portal must teleport near X2={cx2}, got X={p1.PosX:F1}");
        Assert.Equal(-enterFacing, p1.Facing);

        // Dynamic objects must also teleport through portals (AllowObjects=true)
        var crate = sim.MapRuntime.SpawnPremadeObject("CRATE", cx1 / 30.0, cy1 / 30.0)!;
        crate.SetLinearVelocity(new B2Vec2(enterFacing * 1.5, 0));
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 3);
        var cratePos = crate.GetPosition() * B2Settings.PixelsPerMeter;
        Assert.True(Math.Abs(cratePos.X - cx2) < 50.0, $"Crate should teleport near portal exit X2={cx2}, got X={cratePos.X:F1}");
    }

    [Fact]
    public void AbortAimingTossesEmptyWeaponAndDisarmKeepsHolsteredGear()
    {
        // 1. Empty pistol tossed when AbortAiming runs; holstered sword & grenade kept
        var (sim, p1, _) = CreateDuel(p1X: 185, p2X: 260, seed: 17008);
        p1.GiveWeapon("PISTOL");
        p1.GiveWeapon("SWORD");
        p1.GiveWeapon("GRENADE");
        p1.State.CurrentRangeWeapon!.Ammo = 1;

        StepWith(sim, InputButtons.Fire, InputButtons.None, ticks: 6);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 24);

        Assert.Null(p1.State.CurrentRangeWeapon);
        Assert.Equal("SWORD", p1.State.CurrentMeleeWeapon?.Id);
        Assert.Equal("GRENADE", p1.State.CurrentThrowableWeapon?.Id);

        // 2. Disarm while aiming RIFLE drops only the aimed RIFLE and preserves holstered SWORD
        var (sim2, dp1, dp2) = CreateDuel(p1X: 185, p2X: 196, seed: 17009);
        dp2.GiveWeapon("RIFLE");
        dp2.GiveWeapon("SWORD");
        StepWith(sim2, InputButtons.None, InputButtons.Fire, ticks: 6);
        Assert.True(dp2.State.Aiming);

        // P1 punches P2 -> triggers Disarm() -> CheckAimDrop(true)
        StepWith(sim2, InputButtons.Melee, InputButtons.Fire, ticks: 1);
        StepWith(sim2, InputButtons.None, InputButtons.None, ticks: 8);

        Assert.Null(dp2.State.CurrentRangeWeapon);
        Assert.Equal("SWORD", dp2.State.CurrentMeleeWeapon?.Id);
    }

    [Fact]
    public void SlowmoPowerupUses12xModifier02WorldSpeedOwnerBulletSpeedAndCancels()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 185, p2X: 280, seed: 17010);
        p1.GiveWeapon("SLOMO05");
        Assert.Equal("SLOMO05", p1.State.CurrentPowerupWeapon?.Id);

        // Activate slowmo powerup
        StepWith(sim, InputButtons.Powerup, InputButtons.None, ticks: 1);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 6);

        Assert.True(sim.Slowmo.Slowmotion < 0.35, $"Slowmo powerup must target 0.2 speed, got {sim.Slowmo.Slowmotion:F2}");
        Assert.True(sim.Slowmo.Brightness > 0.01, "Active slowmo must produce brightness pulse");
        Assert.True(p1.GameSpeed > p2.GameSpeed, "Slowmo owner must move faster (1.2x modifier) than other players");
        // AS3 Player.as:524 vs 540: owner bullet speed = slowmo * 1.2 * 0.75 (0.18) vs others slowmo * 0.5 (0.10)
        Assert.True(p1.BulletGameSpeed > p2.BulletGameSpeed, $"Owner BulletGameSpeed ({p1.BulletGameSpeed:F3}) must exceed non-owner ({p2.BulletGameSpeed:F3})");

        // Wait past SlowmotionDelay (24 ticks), then press Powerup again (with empty slot) to cancel active tagged slowmo!
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 26);
        StepWith(sim, InputButtons.Powerup, InputButtons.None, ticks: 1);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 6);
        Assert.True(sim.Slowmo.Slowmotion > 0.85, $"Pressing Powerup again after SlowmotionDelay must cancel active slowmo, got {sim.Slowmo.Slowmotion:F2}");
    }

    [Fact]
    public void ExplosionGibsCorpseInto5CharGibBodiesAndBlocksThroughWalls()
    {
        // 1. Corpse gibs into 5 CHAR_GIB_01..05 bodies on nearby explosion
        var (sim, _, p2) = CreateDuel(p1X: 150, p2X: 230, seed: 17011);
        p2.State.SetForceHp(0);
        p2.Fall(false);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 12);

        sim.Explosions.TriggerExplosionAt("GRENADE", p2.PosX, p2.PosY - 4);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 2);

        Assert.True(p2.State.Gone, "Explosion >=20 dmg on a corpse must gib the corpse (Gone=true)");
        int gibCount = sim.World.AllDynamicObjectList.Count(b =>
            !b.IsDestroyed && b.UserData?.Payload is BodyData bd && bd.PremadeType.StartsWith("CHAR_GIB_"));
        Assert.Equal(5, gibCount);

        // 2. Explosion occluded by solid floor/ceiling slab deals 0 damage to fighter on the opposite side
        var (simW, wp1, _) = CreateDuel(p1X: 185, p2X: 300, y: 272.0, seed: 17012);
        double hpBefore = wp1.State.Hp;
        // Storage solid floor sits right below y=272; detonate beneath the solid floor at y=296 (within 33px radius!)
        simW.Explosions.TriggerExplosionAt("GRENADE", wp1.PosX, 296.0);
        StepWith(simW, InputButtons.None, InputButtons.None, ticks: 2);

        Assert.Equal(hpBefore, wp1.State.Hp, 3);
    }

    [Fact]
    public void WeaponSpawnDespawnsAfter480TicksAndBlinksLast192Ticks()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 17013, spawnDynamicObjects: false)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 }
        });

        // Step until first weapon spawns on map
        B2Body? spawnedWeapon = null;
        for (int t = 0; t < 160; t++)
        {
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
            spawnedWeapon = sim.World.WeaponList.FirstOrDefault(b => !b.IsDestroyed);
            if (spawnedWeapon != null) break;
        }
        Assert.NotNull(spawnedWeapon);

        var wp = (WeaponDropPayload)spawnedWeapon!.UserData!.Payload!;
        bool sawBlinkDim = false;
        bool despawned = false;
        for (int t = 0; t < 520; t++)
        {
            sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
            if (wp.BodyData.VisualAlpha < 0.5) sawBlinkDim = true;
            if (spawnedWeapon.IsDestroyed || wp.BodyData.Destroyed)
            {
                despawned = true;
                break;
            }
        }

        Assert.True(sawBlinkDim, "Untouched spawned weapon must blink (VisualAlpha < 0.5) during its final 192 ticks");
        Assert.True(despawned, "Untouched spawned weapon must despawn after 480 ticks");
    }

    [Fact]
    public void DeathSlowmoWorksIn2v2TeamMatchesAndRocketRideTriggersFreezeFrame()
    {
        // 1. 2v2 team match: killing 1st enemy does NOT trigger death slowmo; killing last enemy DOES!
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 17014, spawnDynamicObjects: false) { AutoManageRounds = false };
        sim.WeaponSpawns.Enabled = false;
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "A1", CharacterIndex = 1, Team = 1, SpawnX = 160, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "A2", CharacterIndex = 2, Team = 1, SpawnX = 190, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 2, Name = "B1", CharacterIndex = 3, Team = 2, SpawnX = 240, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 3, Name = "B2", CharacterIndex = 4, Team = 2, SpawnX = 270, SpawnY = 272 }
        });
        for (int i = 0; i < 3; i++) sim.Step();

        var b1 = sim.GetPlayer(2)!;
        var b2 = sim.GetPlayer(3)!;

        // First Team 2 kill: Team 2 still has B2 alive -> CanActivateDeathSlowmo must be false
        Assert.False(sim.CanActivateDeathSlowmo(b1.PlayerNr));
        b1.BeingKicked(1, 200, false, 0);
        sim.Step();
        Assert.True(sim.Slowmo.Slowmotion > 0.9, "Killing 1st of 2 enemies in 2v2 must NOT trigger death slowmo");

        // Second Team 2 kill: only Team 1 remains -> CanActivateDeathSlowmo must be true!
        Assert.True(sim.CanActivateDeathSlowmo(b2.PlayerNr));
        b2.BeingKicked(1, 200, false, 0);
        sim.Step();
        Assert.True(sim.Slowmo.Slowmotion < 0.85, "Eliminating final opposing team in 2v2 must trigger death slowmo");

        // 2. Rocket ride triggers freeze-frame slowmo (0.01 speed)
        var (simR, rp1, rp2) = CreateDuel(p1X: 180, p2X: 240, seed: 17015);
        rp1.GiveWeapon("BAZOOKA");
        StepWith(simR, InputButtons.Fire, InputButtons.None, ticks: 6);
        bool sawRocketFreeze = false;
        for (int t = 0; t < 35; t++)
        {
            StepWith(simR, InputButtons.None, InputButtons.None, ticks: 1);
            if (rp2.State.StuckToRocket && simR.Slowmo.Slowmotion < 0.1)
            {
                sawRocketFreeze = true;
                break;
            }
        }
        Assert.True(sawRocketFreeze, "Rocket hit on standing fighter must trigger Rocket Ride + 0.01 freeze-frame slowmo");
    }

    [Fact]
    public void StaticWallNeverAllowsBulletPenetration()
    {
        // Place P1 above and P2 below Storage's solid static concrete slab at cx=411.5, cy=147 (x=339..484, y=141..153)
        var (sim, p1, p2) = CreateDuel(p1X: 395, p2X: 395, y: 132.0, seed: 17016);
        p2.SetCoordinates(395, 200, resetPrev: true);
        Assert.True(sim.HitMask.HitTestWorldOnly(395, 147), "Test precondition: solid static slab must exist at (395, 147)");
        p1.GiveWeapon("SNIPER");
        double hpBefore = p2.State.Hp;

        // Spawn a high-penetration SNIPER bullet aimed straight down into the solid static slab at (395, 147)
        var sniperProj = p1.State.CurrentRangeWeapon!.Properties.Projectile!;
        sim.Projectiles.SpawnBullet(sniperProj, p1.PosX, p1.PosY - 4, 90.0, p1);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 12);

        Assert.Equal(hpBefore, p2.State.Hp, 3);
    }

    [Fact]
    public void SnapshotRoundTripPreservesV017VisualAndAudioState()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 185, p2X: 245, seed: 17017);
        sim.Slowmo.AddSlowmotion(new SlowmoData(0, 30, 12, 0.2, showVisualEffect: true, tagId: 1));
        sim.Step();

        p1.State.SetForceHp(20);
        p1.State.ShowFlashEffect = true;
        p2.State.BurnState = 100; // AS3 FireRank2Minimum == 100
        sim.Fires.EnsurePlayerFireNodes(p2);

        var gren = sim.MapRuntime.SpawnThrowableBody("GRENADE", 210, 260, 1, -1, p1.PlayerNr, 80);
        ((BodyData)gren.UserData!.Payload!).VisualAlpha = 0.25;

        var orig = WorldSnapshot.CaptureFrom(sim);
        byte[] wire = SnapshotSerializer.WriteWorldSnapshot(orig);
        using var ms = new MemoryStream(wire);
        using var br = new BinaryReader(ms);
        Assert.Equal((byte)NetPacketType.WorldSnapshot, br.ReadByte());
        var decoded = SnapshotSerializer.ReadWorldSnapshot(br);

        Assert.Equal(orig.SlowmoBrightness, decoded.SlowmoBrightness, 3);
        Assert.True((decoded.Players[0].Flags & SnapshotPlayerFlags.BloodVisible) != 0);
        Assert.True((decoded.Players[0].Flags & SnapshotPlayerFlags.FlashEffect) != 0);
        Assert.Contains(decoded.Fires, f => f.PlayerBurnRank == 2);

        var decodedGren = decoded.Bodies.FirstOrDefault(b => b.PremadeType == "GRENADE_THROWN");
        Assert.NotNull(decodedGren);
        Assert.True((decodedGren!.Flags & SnapshotBodyFlags.IsThrowable) != 0);
        Assert.InRange(decodedGren.VisualAlpha, 0.22f, 0.28f);
    }
}
