using Superfighters.Core.Simulation;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

public enum BotPhase : byte
{
    Idle = 0,
    FollowPath = 1,
    GrabWeapon = 2,
    Melee = 3,
    Aim = 4,
    CancelAim = 5,
    Throw = 6,
    Evade = 7
}

/// <summary>
/// Per-bot FSM memory mirroring Flash Code/Data/Players/BotState.as (100% deterministic TickRng).
/// </summary>
public sealed class BotBrainState
{
    public const double LadderToleranceX = 3.0;
    public const double WalkToleranceX = 5.0;
    public const double NodeToleranceX = 9.0;
    public const double NodeToleranceYBelow = 12.0;
    public const double NodeToleranceYAbove = -26.0;

    public readonly TickRng Rng;
    public BotPhase Phase = BotPhase.Idle;
    public int PhaseDelay;

    public int TargetPlayerId = -1;
    public B2Body? TargetWeapon;
    public B2Body? TargetHazardBarrel;
    public bool TargetInSight;
    public bool RunAwayFromHazards;

    public readonly List<PathStep> Path = new(32);
    public int PathCursor;
    public int ReplanTimer;
    public int SightCheckTimer;
    public int RandomizeTimer;

    // Difficulty-modulated style parameters (Flash Player.as:983 BotRandomize & 2653 BotAimY)
    public double FollowToAimMinDist = 42.0;
    public bool RunOften = true;
    public bool IgnoreDodgeWhileAiming;
    public double AimJitterDeg = 5.0;
    public double AimOffsetDeg;

    // Input pulse / hold counters
    public int AimTicks;
    public int MaxAimTicks;
    public int FireReleaseCooldown;
    public int BurstHoldTicks;
    public int ThrowHoldTicks;
    public int GrenadeCooldown;
    public int MeleeCooldown;
    public int MeleePulseToggle;
    public int JumpHoldTicks;
    public int JumpPulseCooldown;
    public int CloudDropStage; // 0=idle, 1=down1, 2=release, 3=down2
    public int DiveHoldTicks;
    public int DiveCooldown;
    public int EvadeDir;
    public int EvadeTicks;
    public int PatrolDir;
    public int GrabWeaponTimer;
    public int BurnRollCooldown;

    // Stuck detection
    public double LastX;
    public double LastY;
    public int StuckTicks;

    // Temporary unreachable cooldowns (entity id -> expiry tick) & per-projectile one-shot dodge decisions
    public readonly Dictionary<int, int> UnavailablePlayers = new();
    public readonly Dictionary<int, int> UnavailableWeapons = new();
    public readonly Dictionary<int, bool> DodgeDecisions = new();

    public BotBrainState(ulong seed, int initialDir)
    {
        Rng = new TickRng(seed);
        PatrolDir = initialDir;
    }

    public void ClearPath()
    {
        Path.Clear();
        PathCursor = 0;
        CloudDropStage = 0;
    }

    public bool HasActiveStep => PathCursor < Path.Count;
    public PathStep CurrentStep => Path[PathCursor];

    public void RandomizeStyle(BotDifficultyPreset diff)
    {
        FollowToAimMinDist = diff switch
        {
            BotDifficultyPreset.Easy => 56.0 + Rng.NextInt(0, 3) * 30.0,
            BotDifficultyPreset.Normal => 34.0 + Rng.NextInt(0, 3) * 24.0,
            BotDifficultyPreset.Hard => 20.0 + Rng.NextInt(0, 3) * 18.0,
            _ => 16.0 + Rng.NextInt(0, 2) * 14.0
        };
        // Flash Player.as:999-1009 — Easy never sprints casually, Normal 40%, Hard/Insane always
        RunOften = diff switch
        {
            BotDifficultyPreset.Easy => false,
            BotDifficultyPreset.Normal => Rng.NextDouble() < 0.40,
            _ => true
        };
        IgnoreDodgeWhileAiming = diff switch
        {
            BotDifficultyPreset.Easy => true,
            BotDifficultyPreset.Normal => Rng.NextDouble() < 0.55,
            BotDifficultyPreset.Hard => Rng.NextDouble() < 0.25,
            _ => false
        };
        // Flash Player.as:2653-2679 — Easy ±16 deg, Normal ±10.5 deg, Hard ±4.5 deg, Insane ±1.2 deg
        AimJitterDeg = diff switch
        {
            BotDifficultyPreset.Easy => 16.0,
            BotDifficultyPreset.Normal => 10.5,
            BotDifficultyPreset.Hard => 4.5,
            _ => 1.2
        };
        RollNextAimOffset(diff);
        RandomizeTimer = 48 + Rng.NextInt(0, 48);
    }

    /// <summary>
    /// Samples a fixed per-shot angular error (mirroring Flash BotState.RandomFirePosition / BotAimY)
    /// so Easy &amp; Normal bots genuinely miss a fair percentage of shots even on flat ground!
    /// </summary>
    public void RollNextAimOffset(BotDifficultyPreset diff)
    {
        double u = Rng.NextDouble() * 2.0 - 1.0; // [-1, +1]
        double off = u * AimJitterDeg;
        if (diff == BotDifficultyPreset.Easy && Math.Abs(off) < 5.0 && Rng.NextDouble() < 0.55)
        {
            off = (off >= 0 ? 1.0 : -1.0) * (6.0 + Rng.NextDouble() * (AimJitterDeg - 6.0));
        }
        AimOffsetDeg = off;
    }

    public void SetPhase(BotPhase next, BotDifficultyPreset diff)
    {
        if (Phase == next) return;
        Phase = next;
        PhaseDelay = next is BotPhase.Idle or BotPhase.CancelAim or BotPhase.Evade
            ? 0
            : diff switch
            {
                BotDifficultyPreset.Easy => 7 + Rng.NextInt(0, 4),
                BotDifficultyPreset.Normal => 3 + Rng.NextInt(0, 3),
                BotDifficultyPreset.Hard => Rng.NextInt(0, 2),
                _ => 0
            };
    }

    public void PruneUnavailable(int tick)
    {
        if (UnavailablePlayers.Count > 0)
        {
            List<int>? rm = null;
            foreach (var kv in UnavailablePlayers)
                if (tick >= kv.Value) (rm ??= new()).Add(kv.Key);
            if (rm != null)
                for (int i = 0; i < rm.Count; i++) UnavailablePlayers.Remove(rm[i]);
        }
        if (UnavailableWeapons.Count > 0)
        {
            List<int>? rm = null;
            foreach (var kv in UnavailableWeapons)
                if (tick >= kv.Value) (rm ??= new()).Add(kv.Key);
            if (rm != null)
                for (int i = 0; i < rm.Count; i++) UnavailableWeapons.Remove(rm[i]);
        }
    }
}
