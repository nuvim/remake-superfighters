namespace Superfighters.Content.Models;

public enum WeaponCategory
{
    Firearm,
    Melee,
    Throwable,
    Powerup
}

public sealed class WeaponSequencePartDef
{
    public int Bullets { get; set; }
    public bool UseMuzzleEffect { get; set; }
    public bool UseShellEffect { get; set; }
    public string FrameSound { get; set; } = "NONE";
    public int FrameNr { get; set; } = 1;
    public bool End { get; set; }
}

public sealed class ProjectileDef
{
    public string BulletType { get; set; } = string.Empty;
    public double Speed { get; set; } = 30;
    public double Damage { get; set; } = 10;
    public double CriticalChance { get; set; }
    public double CriticalDamage { get; set; }
    public double PushbackPower { get; set; }
    public double TotalPenetrationDepth { get; set; }
    public double SinglePenetrationDepth { get; set; }
    public string BulletEffect { get; set; } = string.Empty;
    public string BulletSlomoEffect { get; set; } = string.Empty;
    public double Strength { get; set; } = 5;
    public double ImpulseForce { get; set; } = 0.5;
    public bool IsRocket { get; set; }
    public bool IsFlame { get; set; }
}

public sealed class WeaponDef
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public WeaponCategory Category { get; set; } = WeaponCategory.Firearm;
    public string AnimType { get; set; } = string.Empty;
    public int MaxAmmo { get; set; }
    public int WeaponCooldown { get; set; }
    public double AccuracyDeflection { get; set; }
    public string AimSound { get; set; } = string.Empty;
    public string EmptySound { get; set; } = string.Empty;
    public string PickupSound { get; set; } = string.Empty;
    public double PickupRadius { get; set; } = 10;
    public bool LaserSight { get; set; }
    public double LaserDeflection { get; set; }
    public string MuzzleFlashEffect { get; set; } = string.Empty;
    public string ShellEffect { get; set; } = string.Empty;
    public double ShootRange { get; set; } = 300;
    public List<WeaponSequencePartDef> FireSequence { get; set; } = new();
    public ProjectileDef? Projectile { get; set; }

    // Melee properties (Weapons.as:87-134)
    public List<double> MeleeDamage { get; set; } = new();
    public List<double> MeleeRange { get; set; } = new();
    public string HitSound { get; set; } = string.Empty;
    public List<string> SwingComboSounds { get; set; } = new();
    public List<string> SwingComboEffects { get; set; } = new();
    public Dictionary<string, string> HitMaterialSounds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> HitMaterialEffects { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Throwable properties (Weapons.as:135-150)
    public string ThrowType { get; set; } = string.Empty;
    public int ThrowTimer { get; set; }

    // Powerup properties (Weapons.as:325-336)
    public double HealAmount { get; set; }
    public double SlowmoDuration { get; set; }

    // Visual reference
    public string SpriteFolder { get; set; } = string.Empty;
    public int SpawnTableIndex { get; set; } = -1;
}
