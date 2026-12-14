using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

/// <summary>
/// Authentic deterministic Flash 1:1 Bot AI driver implementing Code/Handler/PathGrid.as +
/// Code/Data/Players/BotState.as + Player.as (L973-3003):
/// - A* traversal over Flash PathGrid nodes &amp; typed binds (ROAD, JUMP, SPRINTJUMP, CLOUDDOWN, DIVE, LADDER, PORTAL)
/// - Dynamic waiting &amp; riding on moving elevators (LIFT_01 / LIFT_SMALL_01)
/// - Threat-scored enemy targeting respecting teams (1-4) + explosive barrel trick shots
/// - True ray-marched line-of-sight &amp; accurate aim-pitch steering (never sprays into walls)
/// - Bullet &amp; rocket dodge-rolling + Hard/Insane melee bullet deflection
/// - Fire extinguishing rolls, hazard avoidance, rooftop edge safety, and smart weapon upgrading
/// - 4 difficulty presets (Easy, Normal, Hard, Insane) with 100% deterministic TickRng replay parity.
/// </summary>
public sealed class CombatBotDriver : IBotController
{
    private readonly Dictionary<int, BotBrainState> _brains = new();
    private readonly ulong _baseSeed;
    private readonly bool _explicitDifficulty;
    private BotDifficultyPreset _difficulty = BotDifficultyPreset.Normal;

    private MapRuntime? _cachedRuntime;
    private PathGrid? _grid;
    private int _lastRoundNumber = -1;

    public BotDifficultyPreset Difficulty
    {
        get => _difficulty;
        set => _difficulty = value;
    }

    public PathGrid? ActivePathGrid => _grid;

    public CombatBotDriver(ulong seed = 1337)
    {
        _baseSeed = seed;
        _explicitDifficulty = false;
    }

    public CombatBotDriver(ulong seed, BotDifficultyPreset difficulty)
    {
        _baseSeed = seed;
        _difficulty = difficulty;
        _explicitDifficulty = true;
    }

    public void Reset()
    {
        _brains.Clear();
        _cachedRuntime = null;
        _grid = null;
        _lastRoundNumber = -1;
    }

    public InputFrame[] ComputeInputs(GameSimulation sim)
    {
        if (!_explicitDifficulty)
            _difficulty = sim.Rules.BotDifficulty;

        if (!ReferenceEquals(_cachedRuntime, sim.MapRuntime) || _lastRoundNumber != sim.RoundNumber)
        {
            _cachedRuntime = sim.MapRuntime;
            _lastRoundNumber = sim.RoundNumber;
            _grid = PathGrid.BuildFor(sim.MapRuntime);
            foreach (var br in _brains.Values)
            {
                br.ClearPath();
                br.TargetPlayerId = -1;
                br.TargetWeapon = null;
                br.TargetHazardBarrel = null;
                br.Phase = BotPhase.Idle;
                br.ReplanTimer = 0;
                br.StuckTicks = 0;
            }
        }

        _grid?.UpdateForTick(sim);

        var players = sim.Players;
        var frames = new InputFrame[players.Count];

        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (!p.IsBot || p.State.Hp <= 0 || p.State.IgnoreMe || p.State.Gone)
            {
                frames[i] = new InputFrame(sim.Tick, p.PlayerNr, InputButtons.None);
                continue;
            }

            BotDifficultyPreset botDiff = p.BotDifficulty ?? _difficulty;

            if (!_brains.TryGetValue(p.PlayerNr, out var brain))
            {
                ulong botSeed = _baseSeed ^ ((ulong)(p.PlayerNr + 1) * 0x9E3779B97F4A7C15UL);
                brain = new BotBrainState(botSeed, (p.PlayerNr % 2 == 0) ? 1 : -1)
                {
                    LastX = p.PosX,
                    LastY = p.PosY,
                    ReplanTimer = i % 4 // Stagger initial replans across ticks
                };
                brain.RandomizeStyle(botDiff);
                _brains[p.PlayerNr] = brain;
            }

            var buttons = DecideButtons(sim, _grid!, p, brain, botDiff);
            frames[i] = new InputFrame(sim.Tick, p.PlayerNr, buttons);
        }

        return frames;
    }

    private static InputButtons DecideButtons(
        GameSimulation sim, PathGrid grid, Player p, BotBrainState b, BotDifficultyPreset diff)
    {
        // Tick down cooldowns
        if (b.PhaseDelay > 0) b.PhaseDelay--;
        if (b.FireReleaseCooldown > 0) b.FireReleaseCooldown--;
        if (b.GrenadeCooldown > 0) b.GrenadeCooldown--;
        if (b.MeleeCooldown > 0) b.MeleeCooldown--;
        if (b.JumpPulseCooldown > 0) b.JumpPulseCooldown--;
        if (b.DiveCooldown > 0) b.DiveCooldown--;
        if (b.BurnRollCooldown > 0) b.BurnRollCooldown--;
        if (b.ReplanTimer > 0) b.ReplanTimer--;
        if (b.SightCheckTimer > 0) b.SightCheckTimer--;
        if (b.RandomizeTimer > 0) b.RandomizeTimer--;
        else b.RandomizeStyle(diff);

        // Stuck tracking (while trying to traverse)
        double moved = Math.Abs(p.PosX - b.LastX) + Math.Abs(p.PosY - b.LastY);
        if (moved < 0.45 && !p.State.Aiming && !p.State.Knockdowned && b.Phase is BotPhase.FollowPath or BotPhase.GrabWeapon)
            b.StuckTicks++;
        else if (moved >= 1.2)
            b.StuckTicks = 0;
        b.LastX = p.PosX;
        b.LastY = p.PosY;

        // 0. Continue active CloudDown 2x-Down pulse sequence (Player.cs drops on fresh double-tap Down)
        if (b.CloudDropStage > 0)
        {
            int st = b.CloudDropStage;
            b.CloudDropStage = st >= 3 ? 0 : st + 1;
            if (st is 1 or 3) return InputButtons.Down | InputButtons.Kneel;
            return InputButtons.None;
        }

        // 1. Continue active grenade / molotov cook & release
        if (b.ThrowHoldTicks > 0)
        {
            b.ThrowHoldTicks--;
            if (b.ThrowHoldTicks == 0)
            {
                b.SetPhase(BotPhase.Idle, diff);
                return InputButtons.None; // Release triggers throw!
            }
            return InputButtons.Throw;
        }

        // 2. Continue active dive or roll evade
        if (b.DiveHoldTicks > 0)
        {
            b.DiveHoldTicks--;
            var dirBtn = b.EvadeDir >= 0 ? InputButtons.Right : InputButtons.Left;
            return dirBtn | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel;
        }
        if (b.EvadeTicks > 0)
        {
            b.EvadeTicks--;
            var dirBtn = b.EvadeDir >= 0 ? InputButtons.Right : InputButtons.Left;
            return b.EvadeTicks >= 2
                ? dirBtn | InputButtons.Down | InputButtons.Kneel
                : dirBtn;
        }

        // 3. Extinguish active burning by rolling on safe ground (Flash survival habit!)
        if (p.State.BurnState > 8.0 && p.State.OnGround && p.State.CanRoll && !p.State.Aiming && b.BurnRollCooldown <= 0)
        {
            int rollDir = ChooseSafeHorizontalDir(sim, p, p.Facing);
            if (rollDir != 0)
            {
                b.EvadeDir = rollDir;
                b.EvadeTicks = 4;
                b.BurnRollCooldown = 14;
                return (rollDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Down | InputButtons.Kneel;
            }
        }

        // 4. Cancel aim cleanly with a Melee tap (Flash Player.as:1894 BotStateCancelAim)
        if (b.Phase == BotPhase.CancelAim)
        {
            if (p.State.Aiming)
            {
                b.MeleePulseToggle ^= 1;
                return b.MeleePulseToggle == 1 ? InputButtons.Melee : InputButtons.None;
            }
            b.AimTicks = 0;
            b.BurstHoldTicks = 0;
            b.SetPhase(BotPhase.Idle, diff);
        }

        // 5. Bullet & rocket evasion / melee bullet deflection (Flash BotDodgeRocket / BotDodgeBullet)
        var dodgeBtn = TryDodgeOrDeflectIncoming(sim, p, b, diff);
        if (dodgeBtn != InputButtons.None)
            return dodgeBtn;

        // 6. Periodic target selection & PathGrid A* replanning
        var target = ResolvePlayer(sim, b.TargetPlayerId);
        if (target == null || target.State.Hp <= 0 || target.State.Gone || target.State.IgnoreMe)
        {
            b.TargetPlayerId = -1;
            target = null;
        }
        if (b.TargetWeapon != null && (b.TargetWeapon.IsDestroyed ||
            (b.TargetWeapon.UserData?.Payload is WeaponDropPayload wp0 && wp0.Weapon.Ammo <= 0)))
        {
            b.TargetWeapon = null;
        }
        if (b.TargetHazardBarrel != null && b.TargetHazardBarrel.IsDestroyed)
            b.TargetHazardBarrel = null;

        if (b.ReplanTimer <= 0 || (target == null && b.TargetWeapon == null && !b.RunAwayFromHazards))
        {
            b.PruneUnavailable(sim.Tick);
            ChooseTargetAndPlan(sim, grid, p, b, diff);
            target = ResolvePlayer(sim, b.TargetPlayerId);
            b.ReplanTimer = diff switch
            {
                BotDifficultyPreset.Easy => 16,
                BotDifficultyPreset.Normal => 11,
                BotDifficultyPreset.Hard => 8,
                _ => 6
            };
        }

        // Periodic line-of-sight refresh
        if (b.SightCheckTimer <= 0)
        {
            b.SightCheckTimer = 3;
            b.TargetInSight = target != null && HasLineOfSight(sim, p, target.MidPosX, target.MidPosY, target.PlayerNr, ignoreBody: null);
        }

        // Opportunistic slowmo powerup activation during intense combat
        InputButtons extra = InputButtons.None;
        if (p.State.CurrentPowerupWeapon != null && !p.State.Aiming && target != null && b.TargetInSight &&
            diff >= BotDifficultyPreset.Normal && (p.State.Hp <= 65 || target.State.Aiming) &&
            b.Rng.NextDouble() < (diff == BotDifficultyPreset.Insane ? 0.14 : 0.05))
        {
            extra |= InputButtons.Powerup;
        }

        // 7. Execute active Aim & Shoot state (Flash BotStateAim / BotStateShoot)
        if (b.Phase == BotPhase.Aim || p.State.Aiming)
        {
            return extra | ExecuteAimAndShoot(sim, p, b, target, diff);
        }

        // 8. Check immediate melee engagement when adjacent to enemy (not escaping active grenade/fire)
        if (target != null && !p.State.Climbing && !b.RunAwayFromHazards)
        {
            double edx = target.MidPosX - p.MidPosX;
            double edy = target.MidPosY - p.MidPosY;
            double absEdx = Math.Abs(edx);
            double absEdy = Math.Abs(edy);

            if (absEdx <= 26.0 && absEdy <= 22.0)
            {
                b.SetPhase(BotPhase.Melee, diff);
                return extra | ExecuteMelee(sim, p, b, target, diff);
            }

            // Tactical Sprint + Dive-Grab at mid-close range on flat ground (Normal+ only, avoids cliffs!)
            int eDir = edx >= 0 ? 1 : -1;
            if (diff >= BotDifficultyPreset.Normal && b.DiveCooldown <= 0 &&
                p.State.OnGround && absEdx is >= 32.0 and <= 68.0 && absEdy <= 14.0 &&
                p.State.SprintEnergy >= 35.0 && !IsDeepEdge(sim, p, eDir, 44) &&
                (p.State.CurrentRangeWeapon == null || p.State.CurrentRangeWeapon.Ammo <= 0 || diff >= BotDifficultyPreset.Hard) &&
                b.Rng.NextDouble() < (diff == BotDifficultyPreset.Normal ? 0.015 : 0.045))
            {
                b.EvadeDir = eDir;
                b.DiveHoldTicks = 3;
                b.DiveCooldown = 28;
                return extra | (eDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel;
            }

            // Transition to Ranged Aim when in sight & has ammo
            var gun = p.State.CurrentRangeWeapon;
            if (p.State.OnGround && b.FireReleaseCooldown <= 0 && gun != null && gun.Ammo > 0 && b.TargetInSight)
            {
                double dist = Math.Sqrt(edx * edx + edy * edy);
                double maxRange = GetEffectiveWeaponRange(gun);
                bool safeBazooka = gun.Id != "BAZOOKA" || dist >= 78.0;
                if (safeBazooka && dist >= b.FollowToAimMinDist && dist <= maxRange)
                {
                    if (p.Facing != eDir)
                        return extra | (eDir > 0 ? InputButtons.Right : InputButtons.Left);

                    StartAim(b, gun, diff);
                    return extra | InputButtons.Fire;
                }
            }

            // Safe Grenade / Molotov throw when enemy is mid-range and path ahead isn't a wall
            var throwable = p.State.CurrentThrowableWeapon;
            double throwChance = diff switch
            {
                BotDifficultyPreset.Easy => 0.0025,
                BotDifficultyPreset.Normal => 0.011,
                BotDifficultyPreset.Hard => 0.026,
                _ => 0.040
            };
            if (p.State.OnGround && b.GrenadeCooldown <= 0 && throwable != null && throwable.Ammo > 0 &&
                absEdx is >= 70.0 and <= 175.0 && absEdy <= 58.0 &&
                !IsFriendlyNear(sim, p, target.MidPosX, target.MidPosY, 58.0) &&
                HasClearThrowLane(sim, p, eDir) &&
                b.Rng.NextDouble() < throwChance)
            {
                if (p.Facing != eDir)
                    return extra | (eDir > 0 ? InputButtons.Right : InputButtons.Left);

                b.ThrowHoldTicks = Math.Clamp((int)Math.Round(absEdx / 24.0), 3, 9);
                b.GrenadeCooldown = diff switch
                {
                    BotDifficultyPreset.Easy => 160,
                    BotDifficultyPreset.Normal => 110,
                    BotDifficultyPreset.Hard => 65,
                    _ => 48
                };
                b.SetPhase(BotPhase.Throw, diff);
                return extra | InputButtons.Throw;
            }
        }

        // Explosive barrel trick shot (Flash Player.as:2349)
        if (b.TargetHazardBarrel != null && !b.TargetHazardBarrel.IsDestroyed && p.State.OnGround &&
            b.FireReleaseCooldown <= 0 && p.State.CurrentRangeWeapon is { Ammo: > 0 } barrelGun &&
            barrelGun.Id is not ("FLAMETHROWER" or "BAZOOKA"))
        {
            var bPos = b.TargetHazardBarrel.GetPosition() * B2Settings.PixelsPerMeter;
            int bDir = bPos.X >= p.MidPosX ? 1 : -1;
            if (p.Facing != bDir)
                return extra | (bDir > 0 ? InputButtons.Right : InputButtons.Left);
            StartAim(b, barrelGun, diff);
            return extra | InputButtons.Fire;
        }

        // 9. Weapon grab phase when standing near desired weapon drop
        if (b.TargetWeapon != null && !b.TargetWeapon.IsDestroyed)
        {
            var wPos = b.TargetWeapon.GetPosition() * B2Settings.PixelsPerMeter;
            double wdx = wPos.X - p.PosX;
            double wdy = wPos.Y - p.PosY;
            if (Math.Abs(wdx) <= 14.0 && Math.Abs(wdy) <= 18.0)
            {
                b.GrabWeaponTimer++;
                if (b.GrabWeaponTimer > 20)
                {
                    int wid = b.TargetWeapon.UserData?.IdNumber ?? -1;
                    if (wid >= 0) b.UnavailableWeapons[wid] = sim.Tick + 120;
                    b.TargetWeapon = null;
                    b.GrabWeaponTimer = 0;
                }
                else
                {
                    InputButtons pick = extra;
                    if (Math.Abs(wdx) > 4.0)
                        pick |= wdx > 0 ? InputButtons.Right : InputButtons.Left;
                    // Auto-pickup happens automatically for empty slots; press Down+Melee when swapping
                    if (p.IndicationWeaponBodyId == (b.TargetWeapon.UserData?.IdNumber ?? -999) &&
                        ShouldSwapWithBody(p, b.TargetWeapon))
                    {
                        pick |= InputButtons.Down | InputButtons.Kneel | InputButtons.Melee;
                    }
                    return pick;
                }
            }
        }

        // Opportunistic swap if passing right over a strictly better weapon
        if (p.IndicationWeaponBodyId >= 0 && b.MeleeCooldown <= 0 && p.State.OnGround && !b.RunAwayFromHazards)
        {
            var drop = FindWeaponById(sim, p.IndicationWeaponBodyId);
            if (drop != null && ShouldSwapWithBody(p, drop))
            {
                b.MeleeCooldown = 10;
                return extra | InputButtons.Down | InputButtons.Kneel | InputButtons.Melee;
            }
        }

        // Opportunistic trapdoor button activation (TestingFloor: Normal+ bots drop barrels on enemies below!)
        if (diff >= BotDifficultyPreset.Normal && b.MeleeCooldown <= 0 && p.State.OnGround && target != null && sim.MapRuntime.Buttons.Count > 0)
        {
            var buttons = sim.MapRuntime.Buttons;
            for (int bi = 0; bi < buttons.Count; bi++)
            {
                var br = buttons[bi];
                if (!br.Enabled || br.Body.IsDestroyed) continue;
                double bx = br.Body.GetPosition().X * B2Settings.PixelsPerMeter;
                double by = br.Body.GetPosition().Y * B2Settings.PixelsPerMeter;
                if (Math.Abs(bx - p.MidPosX) <= 15.0 && Math.Abs(by - p.MidPosY) <= 12.0)
                {
                    if (!string.IsNullOrWhiteSpace(br.Def.TargetVarName) &&
                        sim.MapRuntime.NamedBodies.TryGetValue(br.Def.TargetVarName, out var hatch) &&
                        !hatch.IsDestroyed)
                    {
                        double hx = hatch.GetPosition().X * B2Settings.PixelsPerMeter;
                        double hy = hatch.GetPosition().Y * B2Settings.PixelsPerMeter;
                        if (Math.Abs(target.PosX - hx) <= 68.0 && target.PosY > hy + 12.0)
                        {
                            b.MeleeCooldown = 14;
                            var faceBtn = bx >= p.MidPosX ? InputButtons.Right : InputButtons.Left;
                            return extra | faceBtn | InputButtons.Melee;
                        }
                    }
                }
            }
        }

        // 10. Follow active Flash PathGrid route
        if (b.HasActiveStep)
        {
            b.Phase = BotPhase.FollowPath;
            return extra | ExecuteFollowPath(sim, grid, p, b, target, diff);
        }

        // 11. Direct fallback steering when already on the target's PathNode
        double goalX = p.PosX + b.PatrolDir * 40.0;
        double goalY = p.PosY;
        if (b.TargetWeapon != null && !b.TargetWeapon.IsDestroyed)
        {
            var wp = b.TargetWeapon.GetPosition() * B2Settings.PixelsPerMeter;
            goalX = wp.X;
            goalY = wp.Y;
        }
        else if (target != null)
        {
            goalX = target.PosX;
            goalY = target.PosY;
        }

        double ddx = goalX - p.PosX;
        double ddy = goalY - p.PosY;
        int moveDir = ddx >= 0 ? 1 : -1;

        // Avoid walking straight off a deep cliff when no DIVE bind asked us to
        if (p.State.OnGround && Math.Abs(ddy) < 28.0 && IsDeepEdge(sim, p, moveDir, 16))
        {
            b.PatrolDir = -moveDir;
            return extra;
        }

        InputButtons btns = extra;
        if (Math.Abs(ddx) > 5.0)
        {
            btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
            if (b.RunOften && Math.Abs(ddx) > 48.0 && p.State.SprintEnergy > 28.0)
                btns |= InputButtons.Sprint;
            btns |= CheckObstacleResponse(sim, p, b, moveDir);
        }

        if (p.State.Climbing)
            btns |= ddy < 0 ? InputButtons.Up : InputButtons.Down;
        else if (ddy < -20.0 && p.State.OnGround && b.JumpPulseCooldown <= 0)
        {
            btns |= InputButtons.Jump | InputButtons.Up;
            b.JumpPulseCooldown = 8;
        }
        else if (ddy > 26.0 && p.State.OnGround && sim.HitMask.HitTestCloud(p.PosX, p.PosY + 4.0, sim.World))
        {
            b.CloudDropStage = 2;
            btns |= InputButtons.Down | InputButtons.Kneel;
        }

        // Jump-kick while airborne near enemy (Flash Player.as:1331 — Normal+ only!)
        if (diff >= BotDifficultyPreset.Normal && !p.State.OnGround && target != null &&
            Math.Abs(target.MidPosX - p.MidPosX) < 30.0 && Math.Abs(target.MidPosY - p.MidPosY) < 22.0)
            btns |= InputButtons.Melee;

        return btns;
    }

    private static InputButtons TryDodgeOrDeflectIncoming(
        GameSimulation sim, Player p, BotBrainState b, BotDifficultyPreset diff)
    {
        // Flash Player.as:1031 & 1065 — Easy bots NEVER dodge bullets or rockets!
        if (diff == BotDifficultyPreset.Easy)
            return InputButtons.None;

        if (!p.State.OnGround || p.State.Punching || p.State.Knockdowned)
            return InputButtons.None;

        if (b.DodgeDecisions.Count > 48)
            b.DodgeDecisions.Clear();

        double rocketChance = diff switch
        {
            BotDifficultyPreset.Normal => 0.40,
            BotDifficultyPreset.Hard => 0.80,
            _ => 0.96
        };
        double bulletChance = diff switch
        {
            BotDifficultyPreset.Normal => 0.24,
            BotDifficultyPreset.Hard => 0.62,
            _ => 0.88
        };

        // Check rockets first (highest lethality!) — roll ONCE per projectile ID (never compound every tick!)
        var rockets = sim.Projectiles.Rockets;
        for (int i = 0; i < rockets.Count; i++)
        {
            var r = rockets[i];
            if (r.OwnerId == p.PlayerNr) continue;
            if (!WillHitPlayerSoon(r, p, maxTicks: 15.0, padX: 14.0, padY: 16.0)) continue;
            int rKey = r.Id ^ 0x40000000;
            if (!b.DodgeDecisions.TryGetValue(rKey, out bool willDodgeRocket))
            {
                willDodgeRocket = b.Rng.NextDouble() < rocketChance;
                b.DodgeDecisions[rKey] = willDodgeRocket;
            }
            if (!willDodgeRocket) continue;
            return PerformEvadeAction(sim, p, b, r.VelocityX >= 0 ? 1 : -1, allowDeflect: false, diff);
        }

        if (p.State.Aiming && b.IgnoreDodgeWhileAiming)
            return InputButtons.None;

        // Check bullets — roll ONCE per bullet ID so Normal=24%, Hard=62%, Insane=88% truly match!
        var bullets = sim.Projectiles.Projectiles;
        for (int i = 0; i < bullets.Count; i++)
        {
            var bl = bullets[i];
            if (bl.OwnerId == p.PlayerNr || bl.IsPlayerAvoided(p.PlayerNr)) continue;
            if (!WillHitPlayerSoon(bl, p, maxTicks: 7.0, padX: 10.0, padY: 10.0)) continue;
            if (!b.DodgeDecisions.TryGetValue(bl.Id, out bool willDodgeBullet))
            {
                willDodgeBullet = b.Rng.NextDouble() < bulletChance;
                b.DodgeDecisions[bl.Id] = willDodgeBullet;
            }
            if (!willDodgeBullet) continue;

            bool hasBlade = p.State.CurrentMeleeWeapon != null &&
                            p.State.CurrentMeleeWeapon.Id is "SWORD" or "AXE" or "MACHETE";
            bool allowDeflect = hasBlade && !p.State.Aiming && diff >= BotDifficultyPreset.Hard &&
                                b.Rng.NextDouble() < (diff == BotDifficultyPreset.Insane ? 0.55 : 0.28);
            return PerformEvadeAction(sim, p, b, bl.VelocityX >= 0 ? -1 : 1, allowDeflect, diff);
        }

        return InputButtons.None;
    }

    private static InputButtons PerformEvadeAction(
        GameSimulation sim, Player p, BotBrainState b, int faceIncomingDir, bool allowDeflect, BotDifficultyPreset diff)
    {
        if (allowDeflect)
        {
            b.MeleeCooldown = 6;
            var face = faceIncomingDir > 0 ? InputButtons.Right : InputButtons.Left;
            return face | InputButtons.Melee;
        }

        if (p.State.Aiming)
        {
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        if (p.State.CanRoll)
        {
            int dir = ChooseSafeHorizontalDir(sim, p, b.Rng.NextDouble() < 0.5 ? faceIncomingDir : -faceIncomingDir);
            if (dir != 0)
            {
                b.EvadeDir = dir;
                b.EvadeTicks = 4;
                return (dir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Down | InputButtons.Kneel;
            }
        }

        // Duck / take cover if near cover or rolling on cooldown
        return InputButtons.Down | InputButtons.Kneel;
    }

    private static bool WillHitPlayerSoon(Projectile proj, Player p, double maxTicks, double padX, double padY)
    {
        double vx = proj.VelocityX;
        double vy = proj.VelocityY;
        double speedSq = vx * vx + vy * vy;
        if (speedSq < 0.25) return false;

        double rx = p.MidPosX - proj.PosX;
        double ry = p.MidPosY - proj.PosY;
        double t = (rx * vx + ry * vy) / speedSq;
        if (t < 0.0 || t > maxTicks) return false;

        double closestX = proj.PosX + vx * t;
        double closestY = proj.PosY + vy * t;
        return Math.Abs(closestX - p.MidPosX) <= padX && Math.Abs(closestY - p.MidPosY) <= padY;
    }

    private static void ChooseTargetAndPlan(
        GameSimulation sim, PathGrid grid, Player p, BotBrainState b, BotDifficultyPreset diff)
    {
        b.TargetHazardBarrel = null;
        int myNode = grid.FindNearestNode(p.MidPosX, p.MidPosY);

        // 1. If standing inside active fire/hazard, immediately escape to nearest safe node!
        if (myNode >= 0 && grid.Nodes[myNode].Avoid)
        {
            if (grid.FindPath(myNode, myNode == 0 ? Math.Min(1, grid.Nodes.Count - 1) : 0, b.Path, allowHazardNodes: false))
            {
                b.PathCursor = 0;
                b.RunAwayFromHazards = true;
                return;
            }
        }
        b.RunAwayFromHazards = false;

        // 2. Threat-score living enemy players (Flash Player.as:2303-2342)
        int bestEnemyId = -1;
        double bestScore = double.MaxValue;
        Player? bestEnemy = null;
        double gunRange = p.State.CurrentRangeWeapon != null ? GetEffectiveWeaponRange(p.State.CurrentRangeWeapon) : 0.0;

        for (int i = 0; i < sim.Players.Count; i++)
        {
            var other = sim.Players[i];
            if (other.PlayerNr == p.PlayerNr || other.State.Hp <= 0 || other.State.IgnoreMe || other.State.Gone)
                continue;
            if (p.State.Team > 0 && other.State.Team == p.State.Team)
                continue;
            if (b.UnavailablePlayers.ContainsKey(other.PlayerNr))
                continue;

            double dx = other.MidPosX - p.MidPosX;
            double dy = other.MidPosY - p.MidPosY;
            double dist = Math.Sqrt(dx * dx + dy * dy);

            double aimThreat = other.State.Aiming ? ((other.Facing > 0) == (dx < 0) ? 1.0 : 0.4) : 0.0;
            double wpnThreat = other.State.CurrentRangeWeapon is { Ammo: > 0 } rw
                ? Math.Clamp(rw.TotalDamage / 120.0, 0.2, 1.0)
                : (other.State.CurrentMeleeWeapon != null ? 0.3 : 0.0);
            double weaknessThreat = Math.Clamp((100.0 - other.State.Hp) / 100.0, 0.0, 1.0);

            double score = dist * (1.0 - 0.33 * aimThreat) * (1.0 - 0.25 * wpnThreat) * (1.0 - 0.40 * weaknessThreat);
            if (dist < 52.0 && Math.Abs(dy) < 22.0)
                score *= 0.35;
            else if (gunRange > dist && score * 0.38 < bestScore &&
                     HasLineOfSight(sim, p, other.MidPosX, other.MidPosY, other.PlayerNr, null))
                score *= 0.38;

            if (score < bestScore)
            {
                bestScore = score;
                bestEnemyId = other.PlayerNr;
                bestEnemy = other;
            }
        }

        // If every enemy was temporarily blacklisted, clear blacklist and pick nearest enemy
        if (bestEnemy == null && b.UnavailablePlayers.Count > 0)
        {
            b.UnavailablePlayers.Clear();
            for (int i = 0; i < sim.Players.Count; i++)
            {
                var other = sim.Players[i];
                if (other.PlayerNr == p.PlayerNr || other.State.Hp <= 0 || other.State.IgnoreMe || other.State.Gone) continue;
                if (p.State.Team > 0 && other.State.Team == p.State.Team) continue;
                double d = Math.Sqrt(Math.Pow(other.MidPosX - p.MidPosX, 2) + Math.Pow(other.MidPosY - p.MidPosY, 2));
                if (d < bestScore)
                {
                    bestScore = d;
                    bestEnemy = other;
                    bestEnemyId = other.PlayerNr;
                }
            }
        }

        // 3. Explosive barrel trick shot (Flash Player.as:2349-2381)
        if (diff >= BotDifficultyPreset.Normal && p.State.OnGround && bestEnemy != null &&
            p.State.CurrentRangeWeapon is { Ammo: > 0 } myGun && myGun.Id is not ("FLAMETHROWER" or "BAZOOKA"))
        {
            var bodies = sim.World.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd || !bd.IsExplosiveBarrel)
                    continue;
                var bp = body.GetPosition() * B2Settings.PixelsPerMeter;
                double dEnemy = Math.Sqrt(Math.Pow(bp.X - bestEnemy.MidPosX, 2) + Math.Pow(bp.Y - bestEnemy.MidPosY, 2));
                if (dEnemy > 54.0) continue;
                double dSelf = Math.Sqrt(Math.Pow(bp.X - p.MidPosX, 2) + Math.Pow(bp.Y - p.MidPosY, 2));
                if (dSelf < 72.0 || dSelf > GetEffectiveWeaponRange(myGun)) continue;
                if (HasLineOfSight(sim, p, bp.X, bp.Y, ignorePlayerId: -1, ignoreBody: body))
                {
                    b.TargetHazardBarrel = body;
                    b.TargetPlayerId = bestEnemyId;
                    return;
                }
            }
        }

        // 4. Smart weapon scavenging / upgrade search (Flash Player.as:2385-2472)
        B2Body? bestWpn = null;
        double myRangeDmg = p.State.CurrentRangeWeapon is { Ammo: > 0 } curR ? curR.TotalDamage : 0.0;
        double myMeleeDmg = p.State.CurrentMeleeWeapon != null ? p.State.CurrentMeleeWeapon.TotalDamage : 0.0;
        bool wantWeapon = myRangeDmg <= 0 || !b.TargetInSight;

        if (wantWeapon)
        {
            double bestWpnScore = myRangeDmg <= 0 ? bestScore * 1.45 : bestScore * 0.85;
            var wList = sim.World.WeaponList;
            for (int i = 0; i < wList.Count; i++)
            {
                var wb = wList[i];
                if (wb.IsDestroyed || wb.UserData?.Payload is not WeaponDropPayload wp || wp.Weapon.Ammo <= 0)
                    continue;
                int wid = wb.UserData.IdNumber;
                if (b.UnavailableWeapons.ContainsKey(wid)) continue;

                var pos = wb.GetPosition() * B2Settings.PixelsPerMeter;
                int wn = grid.FindNearestNode(pos.X, pos.Y, 160.0);
                if (wn < 0 || grid.Nodes[wn].Avoid) continue;

                double d = Math.Sqrt(Math.Pow(pos.X - p.MidPosX, 2) + Math.Pow(pos.Y - p.MidPosY, 2));
                double wScore = double.MaxValue;
                if (wp.Weapon.Category == WeaponCategory.Firearm && wp.Weapon.TotalDamage > myRangeDmg * 1.25)
                    wScore = d - 0.25 * (wp.Weapon.TotalDamage - myRangeDmg);
                else if (wp.Weapon.Category == WeaponCategory.Melee && wp.Weapon.TotalDamage > myMeleeDmg)
                    wScore = d - 0.22 * (wp.Weapon.TotalDamage - myMeleeDmg);
                else if (wp.Weapon.Category == WeaponCategory.Throwable && p.State.CurrentThrowableWeapon == null)
                    wScore = d + 15.0;
                else if (wp.Weapon.Category == WeaponCategory.Powerup && p.State.CurrentPowerupWeapon == null && diff >= BotDifficultyPreset.Normal)
                    wScore = d - 18.0;

                if (wb == b.TargetWeapon) wScore *= 0.80;
                if (wScore < bestWpnScore)
                {
                    bestWpnScore = wScore;
                    bestWpn = wb;
                }
            }
        }

        b.TargetPlayerId = bestEnemyId;
        b.TargetWeapon = bestWpn;

        // Avoid discarding an active mid-air jump / dive / ladder climb mid-transition
        if (b.HasActiveStep && b.CurrentStep.IncomingBind is { } activeBind)
        {
            if (p.State.Climbing && activeBind.Kind == PathBindKind.Ladder) return;
            if (!p.State.OnGround && activeBind.Kind is PathBindKind.SprintJump or PathBindKind.Dive) return;
        }

        if (myNode < 0) return;

        // Plan path to weapon first if chosen
        if (bestWpn != null)
        {
            var wp = bestWpn.GetPosition() * B2Settings.PixelsPerMeter;
            int wNode = grid.FindNearestNode(wp.X, wp.Y);
            if (wNode >= 0 && grid.FindPath(myNode, wNode, b.Path))
            {
                b.PathCursor = 0;
                return;
            }
            if (wNode != myNode)
            {
                int wid = bestWpn.UserData?.IdNumber ?? -1;
                if (wid >= 0) b.UnavailableWeapons[wid] = sim.Tick + 120;
                b.TargetWeapon = null;
            }
        }

        // Plan path to best enemy
        if (bestEnemy != null)
        {
            int eNode = grid.FindNearestNode(bestEnemy.MidPosX, bestEnemy.MidPosY);
            if (eNode >= 0 && grid.FindPath(myNode, eNode, b.Path))
            {
                b.PathCursor = 0;
                return;
            }

            // If enemy is on a disconnected island, move to a reachable shootable vantage node!
            if (p.State.CurrentRangeWeapon is { Ammo: > 0 })
            {
                var reach = grid.LastReachableNodes;
                for (int i = 0; i < reach.Count; i++)
                {
                    var rn = grid.Nodes[reach[i]];
                    if (!rn.IsEndNode || rn.Avoid) continue;
                    if (HasLineOfSightFrom(sim, rn.PosX, rn.PosY - 8.0, bestEnemy.MidPosX, bestEnemy.MidPosY, p.PlayerNr, bestEnemy.PlayerNr, null))
                    {
                        if (grid.FindPath(myNode, rn.Index, b.Path))
                        {
                            b.PathCursor = 0;
                            return;
                        }
                    }
                }
            }
        }
    }

    private static InputButtons ExecuteFollowPath(
        GameSimulation sim, PathGrid grid, Player p, BotBrainState b, Player? enemy, BotDifficultyPreset diff)
    {
        // Advance cursor when close enough to current waypoint (Flash BotCheckPathProgress)
        while (b.HasActiveStep)
        {
            var step = b.CurrentStep;
            double dx = p.MidPosX - step.Node.PosX;
            double dy = p.MidPosY - step.Node.PosY;
            if (Math.Abs(dx) <= BotBrainState.NodeToleranceX &&
                dy >= BotBrainState.NodeToleranceYAbove && dy <= BotBrainState.NodeToleranceYBelow)
            {
                b.PathCursor++;
                b.StuckTicks = 0;
            }
            else if (p.State.MovingDirectionInversed != 0 && step.IncomingBind?.Kind == PathBindKind.Portal)
            {
                // Just warped through portal!
                b.PathCursor++;
                p.State.MovingDirectionInversed = 0;
                b.StuckTicks = 0;
            }
            else
            {
                break;
            }
        }

        if (!b.HasActiveStep)
            return InputButtons.None;

        var curr = b.CurrentStep;
        var node = curr.Node;
        var bind = curr.IncomingBind;

        // Recover if stuck on dynamic prop / corner
        if (b.StuckTicks >= 16)
        {
            if (b.StuckTicks >= 34)
            {
                b.StuckTicks = 0;
                if (b.TargetWeapon != null)
                {
                    int wid = b.TargetWeapon.UserData?.IdNumber ?? -1;
                    if (wid >= 0) b.UnavailableWeapons[wid] = sim.Tick + 96;
                    b.TargetWeapon = null;
                }
                else if (b.TargetPlayerId >= 0)
                {
                    b.UnavailablePlayers[b.TargetPlayerId] = sim.Tick + 60;
                }
                b.ClearPath();
                b.ReplanTimer = 0;
                return InputButtons.Jump | InputButtons.Up;
            }

            // Kick obstacle or hop over it
            int sDir = node.PosX >= p.PosX ? 1 : -1;
            var dirBtn = sDir > 0 ? InputButtons.Right : InputButtons.Left;
            if (b.StuckTicks % 6 == 0)
                return dirBtn | InputButtons.Melee;
            if (b.StuckTicks % 8 == 3 && p.State.OnGround)
                return dirBtn | InputButtons.Jump | InputButtons.Up;
        }

        // Exit cover if pinned while trying to move
        if (p.State.TakingCover)
            return InputButtons.Up | InputButtons.Jump;

        // Wait calmly for moving elevator alignment (Flash PathBind.TargetNodeCloseEnough)
        if (bind != null && bind.IsDynamic && !bind.IsTargetCloseEnough())
        {
            b.StuckTicks = 0; // Waiting on elevator is NOT being stuck!
            double sdx = bind.Source.PosX - p.PosX;
            if (Math.Abs(sdx) > BotBrainState.WalkToleranceX)
                return sdx > 0 ? InputButtons.Right : InputButtons.Left;
            return InputButtons.None;
        }

        int moveDir = 0;
        if (p.PosX > node.PosX + BotBrainState.WalkToleranceX) moveDir = -1;
        else if (p.PosX < node.PosX - BotBrainState.WalkToleranceX) moveDir = 1;

        InputButtons btns = InputButtons.None;

        if (bind != null)
        {
            switch (bind.Kind)
            {
                case PathBindKind.CloudDown:
                    if (p.State.OnGround && !p.State.Jumping)
                    {
                        b.CloudDropStage = 2;
                        return InputButtons.Down | InputButtons.Kneel;
                    }
                    break;

                case PathBindKind.Ladder:
                    bool goingUp = node.PosY < bind.Source.PosY;
                    if (goingUp)
                    {
                        // Align tightly to source ladder X first, then target X near top
                        double lx = Math.Abs(node.PosY - p.MidPosY) < 16.0 ? node.PosX : bind.Source.PosX;
                        if (p.PosX > lx + BotBrainState.LadderToleranceX) btns |= InputButtons.Left;
                        else if (p.PosX < lx - BotBrainState.LadderToleranceX) btns |= InputButtons.Right;
                        btns |= InputButtons.Up;
                        // Pop off the top when ladder ends right above us
                        if (p.State.Climbing && !sim.HitMask.HitTestLadder(p.MidPosX, p.MidPosY - 4.0))
                            btns |= InputButtons.Jump;
                        return btns;
                    }
                    else
                    {
                        double lx = node.PosX;
                        if (p.PosX > lx + BotBrainState.LadderToleranceX) btns |= InputButtons.Left;
                        else if (p.PosX < lx - BotBrainState.LadderToleranceX) btns |= InputButtons.Right;
                        btns |= InputButtons.Down;
                        return btns;
                    }

                case PathBindKind.Jump:
                    if (moveDir != 0) btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
                    if (p.State.OnGround && !p.State.Jumping && b.JumpPulseCooldown <= 0)
                    {
                        btns |= InputButtons.Jump | InputButtons.Up;
                        b.JumpPulseCooldown = 6;
                    }
                    return btns;

                case PathBindKind.SprintJump:
                    int sjDir = moveDir != 0 ? moveDir : (node.PosX >= bind.Source.PosX ? 1 : -1);
                    btns |= (sjDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint;
                    if (p.State.OnGround && !p.State.Jumping && b.JumpPulseCooldown <= 0)
                    {
                        btns |= InputButtons.Jump | InputButtons.Up;
                        b.JumpPulseCooldown = 6;
                    }
                    else if (!p.State.OnGround && HasObstacleAhead(sim, p, sjDir))
                    {
                        btns |= InputButtons.Melee;
                    }
                    return btns;

                case PathBindKind.Dive:
                    int dvDir = moveDir != 0 ? moveDir : (node.PosX >= bind.Source.PosX ? 1 : -1);
                    btns |= (dvDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint;
                    if (b.DiveCooldown <= 0 && p.State.OnGround && !p.State.Diving)
                    {
                        double dFromSrc = Math.Abs(p.PosX - bind.Source.PosX);
                        if (dFromSrc <= 16.0 || IsDeepEdge(sim, p, dvDir, 12))
                        {
                            if (p.State.Sprinting)
                            {
                                b.DiveCooldown = 24;
                                btns |= InputButtons.Down | InputButtons.Kneel;
                            }
                        }
                    }
                    return btns;

                case PathBindKind.Roll:
                    if (moveDir != 0) btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
                    if (p.State.OnGround && p.State.CanRoll)
                        btns |= InputButtons.Down | InputButtons.Kneel;
                    return btns;

                case PathBindKind.Portal:
                    int pDir = node.PosX >= p.PosX ? 1 : -1;
                    return (pDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint;
            }
        }

        // Standard ROAD traversal
        if (p.State.Climbing)
            return InputButtons.Down | (moveDir > 0 ? InputButtons.Right : moveDir < 0 ? InputButtons.Left : InputButtons.None);

        if (moveDir != 0)
        {
            btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
            if ((b.RunOften || b.RunAwayFromHazards) && p.State.SprintEnergy > 24.0 &&
                (b.Path.Count - b.PathCursor >= 2 || Math.Abs(node.PosX - p.PosX) > 36.0))
            {
                btns |= InputButtons.Sprint;
            }
            btns |= CheckObstacleResponse(sim, p, b, moveDir);
        }
        else if (p.MidPosY - node.PosY >= 8.0 && p.State.OnGround && b.JumpPulseCooldown <= 0)
        {
            btns |= InputButtons.Jump | InputButtons.Up;
            b.JumpPulseCooldown = 7;
        }

        // Grab enemy mid-air if flying past them
        if (!p.State.OnGround && enemy != null && Math.Abs(enemy.MidPosX - p.MidPosX) < 26.0 && Math.Abs(enemy.MidPosY - p.MidPosY) < 20.0)
            btns |= InputButtons.Melee;

        return btns;
    }

    private static void StartAim(BotBrainState b, WeaponInstance gun, BotDifficultyPreset diff)
    {
        b.SetPhase(BotPhase.Aim, diff);
        b.RollNextAimOffset(diff);
        b.AimTicks = 0;
        b.BurstHoldTicks = gun.Id is "UZI" or "FLAMETHROWER" ? 5 + b.Rng.NextInt(0, 5) : 0;
        b.MaxAimTicks = diff switch
        {
            BotDifficultyPreset.Easy => 28 + b.Rng.NextInt(0, 10),
            BotDifficultyPreset.Normal => 17 + b.Rng.NextInt(0, 7),
            BotDifficultyPreset.Hard => 9 + b.Rng.NextInt(0, 4),
            _ => 6 + b.Rng.NextInt(0, 3)
        };
    }

    private static InputButtons ExecuteAimAndShoot(
        GameSimulation sim, Player p, BotBrainState b, Player? enemy, BotDifficultyPreset diff)
    {
        var gun = p.State.CurrentRangeWeapon;
        if (gun == null || gun.Ammo <= 0 || !p.State.OnGround || b.RunAwayFromHazards)
        {
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        // Determine aim point (explosive barrel trick shot or enemy center mass)
        double tx, ty;
        bool hasTarget;
        if (b.TargetHazardBarrel != null && !b.TargetHazardBarrel.IsDestroyed)
        {
            var bp = b.TargetHazardBarrel.GetPosition() * B2Settings.PixelsPerMeter;
            tx = bp.X;
            ty = bp.Y;
            hasTarget = HasLineOfSight(sim, p, tx, ty, -1, b.TargetHazardBarrel);
        }
        else if (enemy != null)
        {
            tx = enemy.MidPosX;
            ty = enemy.State.Kneeling || enemy.State.Knockdowned ? enemy.PosY - 4.0 : enemy.MidPosY;
            double dist = Math.Sqrt(Math.Pow(tx - p.MidPosX, 2) + Math.Pow(ty - p.MidPosY, 2));
            if ((dist < 22.0 && !enemy.State.Knockdowned) || (gun.Id == "BAZOOKA" && dist < 72.0))
            {
                b.SetPhase(BotPhase.CancelAim, diff);
                return InputButtons.Melee;
            }
            hasTarget = HasLineOfSight(sim, p, tx, ty, enemy.PlayerNr, null);
        }
        else
        {
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        if (!hasTarget && b.AimTicks >= 3)
        {
            b.TargetHazardBarrel = null;
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        b.AimTicks++;
        double dx = tx - p.MidPosX;
        double dy = ty - (p.MidPosY - 2.0);
        int desiredDir = dx >= 0 ? 1 : -1;

        InputButtons btns = InputButtons.Fire;
        if (p.Facing != desiredDir)
        {
            btns |= desiredDir > 0 ? InputButtons.Right : InputButtons.Left;
            return btns;
        }

        // Compute desired vertical pitch in degrees matching Player.Combat.cs (-90 up .. +90 down)
        // Add real per-shot AimOffsetDeg (Flash Player.as:2653-2685) so Easy/Normal bots aren't flat-ground aimbots!
        double horiz = Math.Max(4.0, Math.Abs(dx));
        double desiredPitchDeg = Math.Atan2(dy, horiz) * (180.0 / Math.PI) + b.AimOffsetDeg;
        if (!gun.CanShootDown && desiredPitchDeg > 0) desiredPitchDeg = 0;
        desiredPitchDeg = Math.Clamp(desiredPitchDeg, -p.State.UpperAimPitch, p.State.LowerAimPitch);

        double pitchErr = desiredPitchDeg - p.State.CurrentAimPitch;
        const double steerTol = 3.2;
        if (pitchErr < -steerTol) btns |= InputButtons.Up;
        else if (pitchErr > steerTol) btns |= InputButtons.Down;

        // Enforce PhaseDelay (Flash BotState.SetDelay) before pulling trigger
        if (b.PhaseDelay > 0)
            return btns;

        int minDraw = diff switch
        {
            BotDifficultyPreset.Easy => 12,
            BotDifficultyPreset.Normal => 7,
            BotDifficultyPreset.Hard => 4,
            _ => 2
        };

        // Flash Player.as:2010-2030 trigger hesitation per tick once aligned
        double fireChance = diff switch
        {
            BotDifficultyPreset.Easy => 0.16,
            BotDifficultyPreset.Normal => 0.28,
            BotDifficultyPreset.Hard => 0.55,
            _ => 0.85
        };

        bool aligned = Math.Abs(pitchErr) <= steerTol + 2.5;
        bool readyToShoot = (aligned && b.AimTicks >= minDraw && b.Rng.NextDouble() < fireChance) ||
                            b.AimTicks >= b.MaxAimTicks;
        if (readyToShoot)
        {
            // Automatic weapons (UZI / FLAMETHROWER) hold Fire briefly, semi-auto releases to fire!
            if (b.BurstHoldTicks > 0)
            {
                b.BurstHoldTicks--;
                return btns;
            }

            b.TargetHazardBarrel = null;
            b.AimTicks = 0;
            b.RollNextAimOffset(diff);
            b.FireReleaseCooldown = diff switch
            {
                BotDifficultyPreset.Easy => 22,
                BotDifficultyPreset.Normal => 12,
                BotDifficultyPreset.Hard => 5,
                _ => 2
            };
            b.SetPhase(BotPhase.Idle, diff);
            return InputButtons.None; // Release Fire triggers shot!
        }

        return btns;
    }

    private static InputButtons ExecuteMelee(
        GameSimulation sim, Player p, BotBrainState b, Player enemy, BotDifficultyPreset diff)
    {
        double edx = enemy.MidPosX - p.MidPosX;
        int eDir = edx >= 0 ? 1 : -1;
        InputButtons btns = InputButtons.None;

        if (p.Facing != eDir)
            btns |= eDir > 0 ? InputButtons.Right : InputButtons.Left;
        else if (Math.Abs(edx) > 13.0 && !IsDeepEdge(sim, p, eDir, 18))
            btns |= eDir > 0 ? InputButtons.Right : InputButtons.Left;

        if (!p.State.OnGround)
        {
            if (diff == BotDifficultyPreset.Easy) return btns;
            b.MeleeCooldown = 6;
            return btns | InputButtons.Melee; // Air Jump-Kick (Normal+ only!)
        }

        if (b.PhaseDelay > 0 || b.MeleeCooldown > 0)
            return btns;

        // Flash Player.as:1338-1358 — Easy hesitates strongly in melee, Normal moderately, Hard/Insane crisp
        double skipChance = diff switch
        {
            BotDifficultyPreset.Easy => 0.62,
            BotDifficultyPreset.Normal => 0.38,
            BotDifficultyPreset.Hard => 0.14,
            _ => 0.0
        };
        if (skipChance > 0 && b.Rng.NextDouble() < skipChance)
            return btns;

        int swingCooldown = diff switch
        {
            BotDifficultyPreset.Easy => 10,
            BotDifficultyPreset.Normal => 6,
            BotDifficultyPreset.Hard => 3,
            _ => 2
        };

        double roll = b.Rng.NextDouble();
        if (roll < 0.70 || diff == BotDifficultyPreset.Easy)
        {
            b.MeleePulseToggle ^= 1;
            b.MeleeCooldown = swingCooldown;
            return btns | InputButtons.Melee;
        }
        if (roll < 0.86)
        {
            b.MeleeCooldown = swingCooldown + 4;
            return btns | InputButtons.Down | InputButtons.Kneel | InputButtons.Melee; // Standing kick
        }
        // Tactical evade roll behind/away if safe from cliff (Normal+ only)
        int away = ChooseSafeHorizontalDir(sim, p, -eDir);
        if (away != 0 && p.State.CanRoll)
        {
            b.EvadeDir = away;
            b.EvadeTicks = 4;
            b.MeleeCooldown = swingCooldown + 5;
            return (away > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Down | InputButtons.Kneel;
        }
        b.MeleeCooldown = swingCooldown;
        return btns | InputButtons.Melee;
    }

    private static InputButtons CheckObstacleResponse(GameSimulation sim, Player p, BotBrainState b, int dir)
    {
        if (!HasObstacleAhead(sim, p, dir)) return InputButtons.None;
        if (p.State.OnGround && !p.State.Jumping && b.JumpPulseCooldown <= 0)
        {
            // Kick glass or low crates if a cloud platform is directly overhead, otherwise jump
            if (b.MeleeCooldown <= 0 && b.Rng.NextDouble() < 0.42)
            {
                b.MeleeCooldown = 6;
                return InputButtons.Melee;
            }
            b.JumpPulseCooldown = 8;
            return InputButtons.Jump | InputButtons.Up;
        }
        if (!p.State.OnGround && b.MeleeCooldown <= 0)
        {
            b.MeleeCooldown = 8;
            return InputButtons.Melee;
        }
        return InputButtons.None;
    }

    private static bool HasObstacleAhead(GameSimulation sim, Player p, int dir)
    {
        double probeX = p.PosX + dir * 10.0;
        double probeY = p.PosY - 6.0;
        var dyn = sim.HitMask.GetDynamicHitBodyAt(probeX, probeY, sim.World, includeCloud: false);
        if (dyn != null && dyn.UserData?.Payload is BodyData bd && (bd.Kickable || bd.IsGlass))
            return true;
        return false;
    }

    private static bool IsDeepEdge(GameSimulation sim, Player p, int dir, int lookAheadPx)
    {
        for (int dx = 6; dx <= lookAheadPx; dx += 4)
        {
            double px = p.PosX + dir * dx;
            if (sim.HitMask.HitTestWorld(px, p.PosY - 6.0, sim.World))
                return false; // wall blocks us, not an edge
            bool floorFound = false;
            for (int dy = -2; dy <= 42; dy += 6)
            {
                if (sim.HitMask.HitTestWorld(px, p.PosY + dy, sim.World) ||
                    sim.HitMask.HitTestCloud(px, p.PosY + dy, sim.World))
                {
                    floorFound = true;
                    break;
                }
            }
            if (!floorFound) return true;
        }
        return false;
    }

    private static int ChooseSafeHorizontalDir(GameSimulation sim, Player p, int preferredDir)
    {
        int d = preferredDir >= 0 ? 1 : -1;
        if (!IsDeepEdge(sim, p, d, 30)) return d;
        if (!IsDeepEdge(sim, p, -d, 30)) return -d;
        return 0;
    }

    private static bool HasClearThrowLane(GameSimulation sim, Player p, int dir)
    {
        for (int d = 8; d <= 36; d += 6)
        {
            if (sim.HitMask.HitTestWorldOnly(p.MidPosX + dir * d, p.MidPosY - 6.0))
                return false;
        }
        return true;
    }

    private static bool IsFriendlyNear(GameSimulation sim, Player self, double x, double y, double radius)
    {
        if (self.State.Team <= 0) return false;
        double rSq = radius * radius;
        for (int i = 0; i < sim.Players.Count; i++)
        {
            var o = sim.Players[i];
            if (o.PlayerNr == self.PlayerNr || o.State.Hp <= 0 || o.State.Team != self.State.Team) continue;
            double dx = o.MidPosX - x;
            double dy = o.MidPosY - y;
            if (dx * dx + dy * dy <= rSq) return true;
        }
        return false;
    }

    private static bool HasLineOfSight(
        GameSimulation sim, Player self, double tx, double ty, int ignorePlayerId, B2Body? ignoreBody)
    {
        return HasLineOfSightFrom(sim, self.MidPosX, self.MidPosY - 2.0, tx, ty, self.PlayerNr, ignorePlayerId, ignoreBody);
    }

    private static bool HasLineOfSightFrom(
        GameSimulation sim, double sx, double sy, double tx, double ty, int selfId, int targetPlayerId, B2Body? ignoreBody)
    {
        double dx = tx - sx;
        double dy = ty - sy;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 4.0) return true;
        int steps = Math.Clamp((int)(dist / 5.0), 1, 90);
        double inv = 1.0 / steps;

        for (int s = 1; s < steps; s++)
        {
            double px = sx + dx * (s * inv);
            double py = sy + dy * (s * inv);
            if (sim.HitMask.HitTestWorldOnly(px, py))
                return false;

            var dyn = sim.HitMask.GetDynamicHitBodyAt(px, py, sim.World, includeCloud: false);
            if (dyn != null && dyn != ignoreBody && dyn.UserData != null)
            {
                if (!dyn.UserData.BulletTransparent &&
                    dyn.UserData.Payload is BodyData bd && !bd.IsGlass)
                {
                    // Allow shooting slightly over very close low cover
                    if (s * 5.0 > 18.0) return false;
                }
            }

            // Don't shoot through a teammate standing in the lane
            if (selfId >= 0)
            {
                var self = ResolvePlayer(sim, selfId);
                if (self != null && self.State.Team > 0)
                {
                    for (int i = 0; i < sim.Players.Count; i++)
                    {
                        var o = sim.Players[i];
                        if (o.PlayerNr == selfId || o.PlayerNr == targetPlayerId || o.State.Hp <= 0 || o.State.Team != self.State.Team)
                            continue;
                        if (Math.Abs(o.MidPosX - px) <= 6.0 && Math.Abs(o.MidPosY - py) <= 9.0)
                            return false;
                    }
                }
            }
        }
        return true;
    }

    private static double GetEffectiveWeaponRange(WeaponInstance wpn) => wpn.Id switch
    {
        "FLAMETHROWER" => 115.0,
        "SHOTGUN" => 175.0,
        "UZI" => 235.0,
        "SNIPER" => 480.0,
        "BAZOOKA" => 360.0,
        _ => 300.0
    };

    private static bool ShouldSwapWithBody(Player p, B2Body body)
    {
        if (body.IsDestroyed || body.UserData?.Payload is not WeaponDropPayload wp || wp.Weapon.Ammo <= 0)
            return false;
        return wp.Weapon.Category switch
        {
            WeaponCategory.Firearm => p.State.CurrentRangeWeapon == null ||
                                     p.State.CurrentRangeWeapon.Ammo <= 0 ||
                                     wp.Weapon.TotalDamage > p.State.CurrentRangeWeapon.TotalDamage * 1.25,
            WeaponCategory.Melee => p.State.CurrentMeleeWeapon == null ||
                                    wp.Weapon.TotalDamage > p.State.CurrentMeleeWeapon.TotalDamage,
            WeaponCategory.Throwable => p.State.CurrentThrowableWeapon == null || p.State.CurrentThrowableWeapon.Ammo <= 0,
            WeaponCategory.Powerup => p.State.CurrentPowerupWeapon == null,
            _ => false
        };
    }

    private static B2Body? FindWeaponById(GameSimulation sim, int bodyId)
    {
        var list = sim.World.WeaponList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (!b.IsDestroyed && b.UserData?.IdNumber == bodyId)
                return b;
        }
        return null;
    }

    private static Player? ResolvePlayer(GameSimulation sim, int playerId)
    {
        if (playerId < 0) return null;
        for (int i = 0; i < sim.Players.Count; i++)
        {
            if (sim.Players[i].PlayerNr == playerId)
                return sim.Players[i];
        }
        return null;
    }
}
