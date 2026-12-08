using System.Text.Json.Serialization;

namespace Superfighters.Core.Simulation;

/// <summary>
/// Configurable air Jump-Kick ("voadora") feel:
/// - RemakeEnhanced (default): adds satisfying recoil bounce-back off struck targets.
/// - ClassicFlash: 1:1 original Flash superfighters.swf behavior (no recoil bounce-back).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JumpKickMode
{
    RemakeEnhanced,
    ClassicFlash
}

/// <summary>
/// High-level simulation ruleset profile so v1.0 Flash 1:1 parity and future v2.0 Deluxe
/// mechanics coexist deterministically without breaking classic gameplay.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RulesProfile : byte
{
    ClassicFlash = 0,
    DeluxeExperimental = 1
}

/// <summary>
/// Standard AI bot skill tiers mapped onto Flash Player.SetAI(0.0..1.0).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BotDifficultyPreset : byte
{
    Easy = 0,
    Normal = 1,
    Hard = 2,
    Insane = 3
}

public static class BotDifficultyExtensions
{
    public static double ToSkillValue(this BotDifficultyPreset preset) => preset switch
    {
        BotDifficultyPreset.Easy => 0.25,
        BotDifficultyPreset.Normal => 0.55,
        BotDifficultyPreset.Hard => 0.80,
        BotDifficultyPreset.Insane => 1.00,
        _ => 0.55
    };

    public static string ToDisplayLabel(this BotDifficultyPreset preset) => preset switch
    {
        BotDifficultyPreset.Easy => "FACIL",
        BotDifficultyPreset.Normal => "NORMAL",
        BotDifficultyPreset.Hard => "DIFICIL",
        BotDifficultyPreset.Insane => "INSANO",
        _ => "NORMAL"
    };
}

/// <summary>
/// Lifecycle rules for dropped weapons and items (defaults match Flash MapPremadeItems.as:2210-2259 1:1).
/// Enables v2.0 persistent disarms and empty-weapon throwing via pure config.
/// </summary>
public sealed class DroppedItemPolicy
{
    /// <summary>Ticks after first horizontal velocity change before an empty firearm starts fading (Flash = 12).</summary>
    public double EmptyFirearmFadeDelayTicks { get; set; } = 12.0;

    /// <summary>Fade-out duration in ticks for empty firearms (Flash = 50). Set <= 0 to keep indefinitely.</summary>
    public double EmptyFirearmFadeDurationTicks { get; set; } = 50.0;

    /// <summary>Whether empty firearms destroy immediately upon sleeping upright (Flash = true).</summary>
    public bool DestroyEmptyFirearmOnSleep { get; set; } = true;

    /// <summary>Reserved for v2.0: keep empty weapons collectible for melee throwing.</summary>
    public bool AllowPickupEmptyWeaponForThrow { get; set; }

    /// <summary>Optional lifetime cap in ticks for loaded dropped weapons (0 = never despawn, Flash default).</summary>
    public double LoadedWeaponDespawnTicks { get; set; }

    /// <summary>Reserved for v2.0: brief ticks before the disarmed owner can re-grab a dropped weapon.</summary>
    public int DisarmPickupCooldownTicks { get; set; } = 8;

    public static DroppedItemPolicy ClassicFlash() => new();

    public static DroppedItemPolicy DeluxePersistent() => new()
    {
        EmptyFirearmFadeDelayTicks = 240.0,
        EmptyFirearmFadeDurationTicks = 72.0,
        DestroyEmptyFirearmOnSleep = false,
        AllowPickupEmptyWeaponForThrow = true,
        LoadedWeaponDespawnTicks = 0,
        DisarmPickupCooldownTicks = 10
    };

    public DroppedItemPolicy Clone() => (DroppedItemPolicy)MemberwiseClone();
}

/// <summary>
/// Unified, deterministic match rule configuration shared by Local, Host, Dedicated Server, and future v2.0 mods.
/// Defaults preserve exact Flash 1:1 gameplay parity.
/// </summary>
public sealed class MatchRulesConfig
{
    public RulesProfile Profile { get; set; } = RulesProfile.ClassicFlash;
    public JumpKickMode JumpKickMode { get; set; } = JumpKickMode.RemakeEnhanced;
    public bool GiveDefaultStartLoadout { get; set; } = true;
    public BotDifficultyPreset BotDifficulty { get; set; } = BotDifficultyPreset.Normal;
    public DroppedItemPolicy DroppedItems { get; set; } = DroppedItemPolicy.ClassicFlash();

    // Reserved v2.0 Deluxe capability flags (kept false in ClassicFlash 0.x / 1.0)
    public bool EnableLedgeGrab { get; set; }
    public bool EnableWeaponThrow { get; set; }
    public bool EnableManualBlock { get; set; }
    public bool EnableDisarmOnHeavyHit { get; set; }

    public MatchRulesConfig Clone() => new()
    {
        Profile = Profile,
        JumpKickMode = JumpKickMode,
        GiveDefaultStartLoadout = GiveDefaultStartLoadout,
        BotDifficulty = BotDifficulty,
        DroppedItems = DroppedItems.Clone(),
        EnableLedgeGrab = EnableLedgeGrab,
        EnableWeaponThrow = EnableWeaponThrow,
        EnableManualBlock = EnableManualBlock,
        EnableDisarmOnHeavyHit = EnableDisarmOnHeavyHit
    };
}
