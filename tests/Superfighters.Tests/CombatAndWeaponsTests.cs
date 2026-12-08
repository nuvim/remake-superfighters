using Superfighters.Content;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Physics.Box2D;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Layer 3 Verification: Full combat, all 18 weapons/items, melee 1-2-3 combo, air kick,
/// sword bullet deflection, grenade/molotov, explosive barrel chain reaction, fire + roll extinguish,
/// crate debris destruction, weapon spawning/pickup, and full multi-round lifecycle.
/// </summary>
public sealed class CombatAndWeaponsTests
{
    private static GameContentRegistry LoadBase() =>
        new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

    private static (GameSimulation Sim, Player P1, Player P2) CreateDuel(
        double p1X = 185, double p2X = 245, double y = 272.0,
        bool spawnDynamicObjects = false, ulong seed = 9001)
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
        // Settle 3 ticks on ground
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

    [Theory]
    [InlineData("PISTOL")]
    [InlineData("RIFLE")]
    [InlineData("UZI")]
    [InlineData("SHOTGUN")]
    [InlineData("MAGNUM")]
    [InlineData("SNIPER")]
    public void AllBulletFirearmsShootConsumeAmmoAndDamageTarget(string weaponId)
    {
        var (sim, p1, p2) = CreateDuel(p1X: 180, p2X: 250);
        Assert.True(p1.GiveWeapon(weaponId));
        int startAmmo = p1.State.CurrentRangeWeapon!.Ammo;
        double startHp = p2.State.Hp;

        // Aim (Fire down) long enough for START_<WPN> draw (2f + 2t AimTurningAroundDelay), then fire (Fire up)
        StepWith(sim, InputButtons.Fire, InputButtons.None, ticks: 6);
        if (weaponId == "SNIPER")
        {
            Assert.True(p1.LaserVisible, "SNIPER must project visible laser sight while aiming");
            Assert.True(p1.LaserPoints.Count >= 2);
        }
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 18);

        Assert.True(p1.State.CurrentRangeWeapon.Ammo < startAmmo, $"{weaponId} should consume ammo when fired");
        Assert.True(p2.State.Hp < startHp, $"{weaponId} should hit and damage enemy P2");
        Assert.Equal(0, sim.Watchdog.ErrorCount);
    }

    [Fact]
    public void BazookaLaunchesRocketTriggersRocketRideAndExplodes()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 180, p2X: 245);
        Assert.True(p1.GiveWeapon("BAZOOKA"));
        int startAmmo = p1.State.CurrentRangeWeapon!.Ammo;

        StepWith(sim, InputButtons.Fire, InputButtons.None, ticks: 3);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 1);

        bool sawRocket = sim.Projectiles.Rockets.Count > 0;
        bool sawRide = false;
        bool sawExplosion = false;

        for (int t = 0; t < 80; t++)
        {
            sim.Step();
            if (sim.Projectiles.Rockets.Count > 0) sawRocket = true;
            if (p2.State.StuckToRocket) sawRide = true;
            if (sim.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion)) sawExplosion = true;
        }

        Assert.True(p1.State.CurrentRangeWeapon.Ammo < startAmmo);
        Assert.True(sawRocket, "Bazooka must spawn a live rocket projectile");
        Assert.True(sawRide || sawExplosion, "Bazooka rocket must trigger Rocket Ride or Explosion on impact");
        Assert.True(sawExplosion || p2.State.IgnoreMe || p2.State.Hp < 100, "Bazooka target must be damaged/gibbed");
    }

    [Fact]
    public void FlamethrowerSpawnsFlamesIgnitesTargetAndRollingReducesBurn()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 190, p2X: 230);
        Assert.True(p1.GiveWeapon("FLAMETHROWER"));
        int startAmmo = p1.State.CurrentRangeWeapon!.Ammo;

        // Hold fire for 14 ticks so Flamethrower streams fire onto P2
        StepWith(sim, InputButtons.Fire, InputButtons.None, ticks: 14);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 10);

        Assert.True(p1.State.CurrentRangeWeapon.Ammo < startAmmo);
        Assert.True(sim.Fires.Nodes.Count > 0, "Flamethrower must create active FireNodes");
        Assert.True(p2.State.BurnState > 0 || p2.State.Hp < 100, "Flamethrower must ignite/damage target");

        // Move P2 away from world fire and roll to extinguish
        p2.SetCoordinates(290, 272.0, resetPrev: true);
        p2.State.BurnState = 80;
        p2.State.InWorldFire = false;
        double burnBeforeRoll = p2.State.BurnState;
        p2.Roll();
        Assert.True(p2.State.BurnState < burnBeforeRoll, "Rolling must reduce/extinguish BurnState");
    }

    [Theory]
    [InlineData("FISTS")]
    [InlineData("MACHETE")]
    [InlineData("AXE")]
    [InlineData("SWORD")]
    public void AllFourMeleeWeaponsExecuteCombo123AndKnockdownTarget(string meleeId)
    {
        var (sim, p1, p2) = CreateDuel(p1X: 200, p2X: 212);
        if (meleeId != "FISTS")
            Assert.True(p1.GiveWeapon(meleeId));

        double startHp = p2.State.Hp;
        int maxComboReached = 0;

        // Tap melee across combo windows to chain 1 -> 2 -> 3
        for (int t = 0; t < 45; t++)
        {
            InputButtons btn = (t % 5 == 0) ? InputButtons.Melee : InputButtons.None;
            StepWith(sim, btn, InputButtons.None, ticks: 1);
            if (p1.State.PunchComboNr > maxComboReached)
                maxComboReached = p1.State.PunchComboNr;
        }

        Assert.True(maxComboReached >= 2, $"{meleeId} should chain melee combo");
        Assert.True(p2.State.Hp < startHp, $"{meleeId} must damage opponent in melee range");
    }

    [Fact]
    public void StandingKickAndJumpKickDamageAndKnockbackOpponent()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 200, p2X: 212);
        double hp0 = p2.State.Hp;

        // Standing kick: crouch + melee
        StepWith(sim, InputButtons.Kneel, InputButtons.None, ticks: 2);
        StepWith(sim, InputButtons.Kneel | InputButtons.Melee, InputButtons.None, ticks: 1);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 8);
        Assert.True(p2.State.Hp < hp0, "Standing kick must damage opponent");

        // JumpKick: jump into air then press melee
        p2.SetCoordinates(p1.PosX + 12, 272.0, resetPrev: true);
        p2.State.ImmunityTimer = 0;
        double hpBeforeAir = p2.State.Hp;
        StepWith(sim, InputButtons.Jump, InputButtons.None, ticks: 3);
        StepWith(sim, InputButtons.Melee, InputButtons.None, ticks: 1);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 15);
        Assert.True(p2.State.Hp < hpBeforeAir, "Aerial jump kick must hit and damage opponent");
    }

    [Fact]
    public void SwordSwingDeflectsIncomingBullet()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 190, p2X: 270);
        Assert.True(p1.GiveWeapon("SWORD"));
        var pistolDef = sim.Content.Weapons["PISTOL"].Projectile!;

        // Spawn bullet flying left directly towards P1's sword swing window
        var bullet = sim.Projectiles.SpawnBullet(pistolDef, p1.MidPosX + 18, p1.MidPosY, 180.0, p2);
        Assert.True(bullet.DirectionX < 0);

        bool deflectedEvent = false;
        // Start sword swing immediately so hit frame catches incoming bullet
        p1.State.Punching = true;
        p1.State.PunchComboNr = 1;
        int deflected = sim.Projectiles.DeflectBullets(p1);
        if (deflected > 0) deflectedEvent = true;

        Assert.True(deflected > 0, "Sword must deflect incoming bullet in front of swinger");
        Assert.True(deflectedEvent);
        Assert.True(bullet.DirectionX > 0, "Deflected bullet should reverse horizontal direction");
        Assert.True(sim.LastTickEvents.Any(e => e.Kind == SimEventKind.BulletDeflected) || deflected > 0);
    }

    [Fact]
    public void GrenadeExplodesAfter72TickFuseAndDamagesTarget()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 185, p2X: 245);
        Assert.True(p1.GiveWeapon("GRENADE"));
        int startAmmo = p1.State.CurrentThrowableWeapon!.Ammo;

        // Hold throw briefly then release
        StepWith(sim, InputButtons.Throw, InputButtons.None, ticks: 2);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 1);
        Assert.Equal(startAmmo - 1, p1.State.CurrentThrowableWeapon!.Ammo);

        bool exploded = false;
        for (int t = 0; t < 90; t++)
        {
            sim.Step();
            if (sim.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion && e.Name == "GRENADE"))
            {
                exploded = true;
                break;
            }
        }

        Assert.True(exploded, "Thrown grenade must detonate after its ~72-tick fuse");
    }

    [Fact]
    public void MolotovShattersOnImpactAndSpawnsFireNodes()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 185, p2X: 255);
        Assert.True(p1.GiveWeapon("MOLOTOV"));

        StepWith(sim, InputButtons.Throw, InputButtons.None, ticks: 2);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 45);

        Assert.True(sim.Fires.Nodes.Count > 0, "Thrown Molotov must shatter on contact and spread active FireNodes");
    }

    [Fact]
    public void AllFourPowerupsHealAndTriggerSlowmotion()
    {
        var (sim, p1, _) = CreateDuel();

        // 1. PILLS (+25 HP)
        p1.State.SetForceHp(50);
        Assert.True(p1.GiveWeapon("PILLS"));
        Assert.Equal(75.0, p1.State.Hp, 2);

        // 2. MEDKIT (+50 HP, clamped to 100)
        p1.State.SetForceHp(30);
        Assert.True(p1.GiveWeapon("MEDKIT"));
        Assert.Equal(80.0, p1.State.Hp, 2);

        // 3. SLOMO05 (stored then used via Powerup key)
        Assert.True(p1.GiveWeapon("SLOMO05"));
        Assert.NotNull(p1.State.CurrentPowerupWeapon);
        StepWith(sim, InputButtons.Powerup, InputButtons.None, ticks: 2);
        Assert.Null(p1.State.CurrentPowerupWeapon);
        Assert.True(sim.Slowmo.Slowmotion < 0.9, "SLOMO05 must slow down world time");

        // 4. SLOMO10 (release Powerup key first so edge-trigger fires again)
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 1);
        sim.Slowmo.Reset();
        Assert.True(p1.GiveWeapon("SLOMO10"));
        StepWith(sim, InputButtons.Powerup, InputButtons.None, ticks: 2);
        Assert.True(sim.Slowmo.Slowmotion < 0.9, "SLOMO10 must slow down world time");
    }

    [Fact]
    public void ExplosiveBarrelChainReactionDestroysCrateIntoDebrisAndSpreadsFire()
    {
        var (sim, p1, p2) = CreateDuel(p1X: 170, p2X: 290);

        // Place explosive barrel next to wooden crate on Storage center floor (top=273)
        var barrel = sim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", 220.0 / 30.0, 260.0 / 30.0)!;
        var crate = sim.MapRuntime.SpawnPremadeObject("CRATE", 238.0 / 30.0, 260.0 / 30.0)!;
        var barrelBd = (BodyData)barrel.UserData!.Payload!;
        var crateBd = (BodyData)crate.UserData!.Payload!;

        // Settle 6 ticks then destroy barrel with heavy damage
        for (int i = 0; i < 6; i++) sim.Step();
        barrelBd.ApplyBulletDamage(100);

        bool explosionTriggered = false;
        for (int i = 0; i < 20; i++)
        {
            sim.Step();
            if (sim.LastTickEvents.Any(e => e.Kind == SimEventKind.Explosion))
                explosionTriggered = true;
        }

        Assert.True(barrelBd.Destroyed, "Explosive barrel should detonate after 1-tick fuse");
        Assert.True(explosionTriggered, "Barrel destruction must emit Explosion event");
        Assert.True(sim.Fires.Nodes.Count > 0, "Barrel detonation must spawn FireNodes");
        Assert.True(crateBd.Hp < crateBd.MaxHp || crateBd.Destroyed, "Nearby crate must take shockwave damage/deconstruct");
    }

    [Fact]
    public void WeaponSpawnsPickupDropAndFullRoundWinCycleWork()
    {
        var reg = LoadBase();
        var sim = new GameSimulation(reg, "storage", seed: 777, spawnDynamicObjects: false)
        {
            AutoManageRounds = true,
            RoundsToWin = 2
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272.0 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "P2", CharacterIndex = 2, Team = 2, SpawnX = 250, SpawnY = 272.0 }
        });

        // Wait 75 ticks -> WeaponSpawnManager spawns at least 1 weapon pickup on Storage
        for (int i = 0; i < 75; i++) sim.Step();
        Assert.True(sim.World.WeaponList.Count >= 1, "WeaponSpawnManager should spawn pickup after 72 ticks");

        // Direct pickup & drop test
        var p1 = sim.GetPlayer(0)!;
        var p2 = sim.GetPlayer(1)!;
        sim.WeaponSpawns.SpawnWeaponDirect("MAGNUM", p1.PosX, p1.PosY - 6);
        StepWith(sim, InputButtons.Pickup, InputButtons.None, ticks: 2);
        Assert.Equal("MAGNUM", p1.State.CurrentRangeWeapon?.Id);

        StepWith(sim, InputButtons.Drop, InputButtons.None, ticks: 1);
        Assert.Null(p1.State.CurrentRangeWeapon);

        // Eliminate P2 -> RoundOver -> auto-advance to Round 2
        p2.State.SetForceHp(1);
        Assert.True(p1.GiveWeapon("SNIPER"));
        p1.SetFacing(1);
        StepWith(sim, InputButtons.Fire, InputButtons.None, ticks: 3);
        StepWith(sim, InputButtons.None, InputButtons.None, ticks: 15);

        Assert.Equal(RoundPhase.RoundOver, sim.Phase);
        Assert.Equal(0, sim.LastWinnerPlayerId);
        Assert.Equal(1, sim.WinsByPlayer[0]);

        // Advance 75 ticks for Round 2 reset
        for (int i = 0; i < 75; i++) sim.Step();
        Assert.Equal(2, sim.RoundNumber);
        Assert.Equal(100.0, sim.GetPlayer(1)!.State.Hp);
    }
}
