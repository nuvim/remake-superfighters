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

    // Difficulty-modulated style parameters (Flash Player.as:983 BotRandomize)
    public double FollowToAimMinDist = 42.0;
    public bool RunOften = true;
    public bool IgnoreDodgeWhileAiming;
    public double AimJitterDeg = 5.0;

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
    public int EvadeDir;
    public int EvadeTicks;
    public int PatrolDir;
    public int GrabWeaponTimer;
    public int BurnRollCooldown;

    // Stuck detection
    public double LastX;
    public double LastY;
    public int StuckTicks;

    // Temporary unreachable cooldowns (entity id -> expiry tick)
    public readonly Dictionary<int, int> UnavailablePlayers = new();
    public readonly Dictionary<int, int> UnavailableWeapons = new();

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
        double skill = diff.ToSkillValue();
        FollowToAimMinDist = diff switch
        {
            BotDifficultyPreset.Easy => 48.0 + Rng.NextInt(0, 3) * 25.0,
            BotDifficultyPreset.Normal => 26.0 + Rng.NextInt(0, 3) * 22.0,
            BotDifficultyPreset.Hard => 18.0 + Rng.NextInt(0, 3) * 18.0,
            _ => 16.0 + Rng.NextInt(0, 2) * 16.0
        };
        RunOften = diff >= BotDifficultyPreset.Hard || Rng.NextDouble() < skill * 0.85;
        IgnoreDodgeWhileAiming = diff == BotDifficultyPreset.Easy || (diff == BotDifficultyPreset.Normal && Rng.NextDouble() < 0.45);
        AimJitterDeg = diff switch
        {
            BotDifficultyPreset.Easy => 13.0,
            BotDifficultyPreset.Normal => 6.0,
            BotDifficultyPreset.Hard => 2.5,
            _ => 0.8
        };
        RandomizeTimer = 48 + Rng.NextInt(0, 48);
    }

    public void SetPhase(BotPhase next, BotDifficultyPreset diff)
    {
        if (Phase == next) return;
        Phase = next;
        PhaseDelay = next is BotPhase.Idle or BotPhase.CancelAim or BotPhase.Evade
            ? 0
            : diff switch
            {
                BotDifficultyPreset.Easy => 5 + Rng.NextInt(0, 3),
                BotDifficultyPreset.Normal => 2 + Rng.NextInt(0, 3),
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
