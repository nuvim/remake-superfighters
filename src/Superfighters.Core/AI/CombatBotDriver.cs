using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

/// <summary>
/// Deterministic headless Bot-vs-Bot input driver for large-scale arena stress testing
/// and automated parity/soak verification (100% headless).
/// Exercises movement, sprinting, jumping, ladders, pickups, aiming/shooting, melee,
/// jump-kicks, rolls, dive-grabs, throwables, and powerups.
/// </summary>
public sealed class CombatBotDriver
{
    private sealed class BotMemory
    {
        public readonly TickRng Rng;
        public int PatrolDir;
        public int AimHoldTicks;
        public int AimTargetTicks;
        public int ThrowHoldTicks;
        public int DiveHoldTicks;
        public int JumpHoldTicks;
        public int StuckTicks;
        public double LastX;
        public int ActionCooldown;
        public bool PrevLeft;
        public bool PrevRight;

        public BotMemory(ulong seed, int initialDir)
        {
            Rng = new TickRng(seed);
            PatrolDir = initialDir;
        }
    }

    private readonly Dictionary<int, BotMemory> _brains = new();
    private readonly ulong _baseSeed;

    public CombatBotDriver(ulong seed = 1337)
    {
        _baseSeed = seed;
    }

    public InputFrame[] ComputeInputs(GameSimulation sim)
    {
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

            if (!_brains.TryGetValue(p.PlayerNr, out var brain))
            {
                ulong botSeed = _baseSeed ^ ((ulong)(p.PlayerNr + 1) * 0x9E3779B97F4A7C15UL);
                brain = new BotMemory(botSeed, (p.PlayerNr % 2 == 0) ? 1 : -1) { LastX = p.PosX };
                _brains[p.PlayerNr] = brain;
            }

            var buttons = DecideButtons(sim, p, brain);
            frames[i] = new InputFrame(sim.Tick, p.PlayerNr, buttons);
        }

        return frames;
    }

    private static InputButtons DecideButtons(GameSimulation sim, Player p, BotMemory b)
    {
        if (b.ActionCooldown > 0) b.ActionCooldown--;

        // Track horizontal progress to detect corners/walls and jump or reverse
        if (Math.Abs(p.PosX - b.LastX) < 0.15 && p.State.OnGround && !p.State.Aiming)
            b.StuckTicks++;
        else
            b.StuckTicks = 0;
        b.LastX = p.PosX;

        // 1. Continue an active throw hold
        if (b.ThrowHoldTicks > 0)
        {
            b.ThrowHoldTicks--;
            return b.ThrowHoldTicks > 0 ? InputButtons.Throw : InputButtons.None;
        }

        // 2. Continue an active aiming hold, steering aim pitch toward target, then release to fire
        var enemy = FindNearestEnemy(sim, p);
        if (b.AimHoldTicks > 0)
        {
            b.AimHoldTicks--;
            if (b.AimHoldTicks == 0)
            {
                // Release Fire to trigger RangedUp()
                b.ActionCooldown = 6;
                return InputButtons.None;
            }

            InputButtons aimBtns = InputButtons.Fire;
            if (enemy != null)
            {
                double dy = enemy.MidPosY - p.MidPosY;
                if (dy < -12) aimBtns |= InputButtons.Up;
                else if (dy > 12) aimBtns |= InputButtons.Down;
            }
            return aimBtns;
        }

        // 3. Continue active jump/dive holds
        InputButtons btns = InputButtons.None;
        if (b.DiveHoldTicks > 0)
        {
            b.DiveHoldTicks--;
            btns |= (b.PatrolDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel;
            return btns;
        }

        if (b.JumpHoldTicks > 0)
        {
            b.JumpHoldTicks--;
            btns |= InputButtons.Jump | InputButtons.Up;
        }

        // Use powerup opportunistically
        if (p.State.CurrentPowerupWeapon != null && b.Rng.NextDouble() < 0.03)
        {
            btns |= InputButtons.Powerup;
        }

        // Determine primary navigation target: nearby weapon if unarmed, otherwise nearest enemy
        double targetX = p.PosX + b.PatrolDir * 80.0;
        double targetY = p.PosY;
        bool chasingWeapon = false;

        if (p.State.CurrentRangeWeapon == null || p.State.CurrentRangeWeapon.Ammo <= 0)
        {
            var nearWpn = FindNearestWeapon(sim, p, maxDist: 160.0);
            if (nearWpn.HasValue)
            {
                targetX = nearWpn.Value.X;
                targetY = nearWpn.Value.Y;
                chasingWeapon = true;
            }
        }

        if (!chasingWeapon && enemy != null)
        {
            targetX = enemy.PosX;
            targetY = enemy.PosY;
        }

        double dx = targetX - p.PosX;
        double dyToTarget = targetY - p.PosY;
        int moveDir = dx >= 0 ? 1 : -1;

        if (b.StuckTicks >= 12)
        {
            // Break out of walls/corners with a jump or direction flip
            if (b.Rng.NextDouble() < 0.6)
            {
                b.JumpHoldTicks = 4;
                btns |= InputButtons.Jump | InputButtons.Up;
            }
            else
            {
                b.PatrolDir = -b.PatrolDir;
                moveDir = b.PatrolDir;
            }
            b.StuckTicks = 0;
        }

        // Combat decisions when an enemy is visible
        if (enemy != null && b.ActionCooldown <= 0)
        {
            double edx = enemy.PosX - p.PosX;
            double absEdx = Math.Abs(edx);
            double absEdy = Math.Abs(enemy.PosY - p.PosY);
            int enemyDir = edx >= 0 ? 1 : -1;

            // Close-quarters melee, kick, roll, or jump-kick
            if (absEdx <= 24 && absEdy <= 20)
            {
                if (p.Facing != enemyDir)
                {
                    btns |= enemyDir > 0 ? InputButtons.Right : InputButtons.Left;
                }
                double roll = b.Rng.NextDouble();
                if (!p.State.OnGround && p.State.Jumping)
                {
                    btns |= InputButtons.Melee; // Air Jump-Kick!
                    b.ActionCooldown = 8;
                }
                else if (roll < 0.55)
                {
                    btns |= InputButtons.Melee;
                    b.ActionCooldown = 4;
                }
                else if (roll < 0.78)
                {
                    btns |= InputButtons.Kneel | InputButtons.Down | InputButtons.Melee; // Standing kick
                    b.ActionCooldown = 8;
                }
                else
                {
                    btns |= (enemyDir > 0 ? InputButtons.Left : InputButtons.Right) | InputButtons.Down | InputButtons.Kneel; // Roll evade
                    b.ActionCooldown = 12;
                }
                return btns;
            }

            // Mid-range Sprint + Dive-Grab attempt
            if (p.State.OnGround && absEdx is >= 28 and <= 72 && absEdy <= 18 && p.State.SprintEnergy >= 25 && b.Rng.NextDouble() < 0.06)
            {
                b.PatrolDir = enemyDir;
                b.DiveHoldTicks = 3;
                b.ActionCooldown = 20;
                return (enemyDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel;
            }

            // Ranged weapon aim + fire
            if (p.State.OnGround && p.State.CurrentRangeWeapon != null && p.State.CurrentRangeWeapon.Ammo > 0 &&
                absEdx <= 260 && absEdy <= 85 && b.Rng.NextDouble() < 0.14)
            {
                if (p.Facing != enemyDir)
                {
                    return enemyDir > 0 ? InputButtons.Right : InputButtons.Left;
                }
                b.AimTargetTicks = 4 + (int)(b.Rng.NextDouble() * 5);
                b.AimHoldTicks = b.AimTargetTicks;
                return InputButtons.Fire;
            }

            // Throwable attack
            if (p.State.OnGround && p.State.CurrentThrowableWeapon != null && p.State.CurrentThrowableWeapon.Ammo > 0 &&
                absEdx is >= 55 and <= 170 && absEdy <= 60 && b.Rng.NextDouble() < 0.04)
            {
                if (p.Facing != enemyDir)
                {
                    return enemyDir > 0 ? InputButtons.Right : InputButtons.Left;
                }
                b.ThrowHoldTicks = 5;
                b.ActionCooldown = 18;
                return InputButtons.Throw;
            }
        }

        // Navigation steering
        if (Math.Abs(dx) > 6.0)
        {
            btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
            if (Math.Abs(dx) > 65.0 && p.State.SprintEnergy > 30)
                btns |= InputButtons.Sprint;
        }

        // Vertical traversal (jump up platforms, climb ladders, or drop through clouds)
        if (dyToTarget < -22.0 && p.State.OnGround && b.Rng.NextDouble() < 0.14)
        {
            b.JumpHoldTicks = 5;
            btns |= InputButtons.Jump | InputButtons.Up;
        }
        else if (p.State.Climbing)
        {
            btns |= dyToTarget < 0 ? InputButtons.Up : InputButtons.Down;
        }
        else if (dyToTarget > 32.0 && p.State.OnGround && b.Rng.NextDouble() < 0.06)
        {
            btns |= InputButtons.Down | InputButtons.Kneel;
        }

        // Occasional jump-kick while airborne near an enemy
        if (!p.State.OnGround && enemy != null && Math.Abs(enemy.PosX - p.PosX) < 32 && b.Rng.NextDouble() < 0.25)
        {
            btns |= InputButtons.Melee;
        }

        // Swap ground weapon occasionally if standing on one
        if (p.IndicationWeaponBodyId >= 0 && b.Rng.NextDouble() < 0.12)
        {
            btns |= InputButtons.Down | InputButtons.Kneel | InputButtons.Melee;
        }

        b.PrevLeft = (btns & InputButtons.Left) != 0;
        b.PrevRight = (btns & InputButtons.Right) != 0;
        return btns;
    }

    private static Player? FindNearestEnemy(GameSimulation sim, Player self)
    {
        Player? best = null;
        double bestDistSq = double.MaxValue;
        for (int i = 0; i < sim.Players.Count; i++)
        {
            var other = sim.Players[i];
            if (other.PlayerNr == self.PlayerNr || other.State.Hp <= 0 || other.State.IgnoreMe || other.State.Gone)
                continue;
            if (self.State.Team > 0 && other.State.Team == self.State.Team)
                continue;
            double dx = other.PosX - self.PosX;
            double dy = other.PosY - self.PosY;
            double dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = other;
            }
        }
        return best;
    }

    private static (double X, double Y)? FindNearestWeapon(GameSimulation sim, Player self, double maxDist)
    {
        double bestDistSq = maxDist * maxDist;
        (double X, double Y)? best = null;
        var list = sim.World.WeaponList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.IsDestroyed) continue;
            if (b.UserData?.Payload is Superfighters.Core.Stage.WeaponDropPayload wp && wp.Weapon.Ammo <= 0)
                continue;
            var pos = b.GetPosition() * B2Settings.PixelsPerMeter;
            double dx = pos.X - self.PosX;
            double dy = pos.Y - self.PosY;
            double dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = (pos.X, pos.Y);
            }
        }
        return best;
    }
}
