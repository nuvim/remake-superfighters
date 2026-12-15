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
public sealed partial class CombatBotDriver : IBotController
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
            if (!p.IsBot || p.BotPaused || !p.Activated || sim.Phase == RoundPhase.Countdown || p.State.Hp <= 0 || p.State.IgnoreMe || p.State.Gone)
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

}
