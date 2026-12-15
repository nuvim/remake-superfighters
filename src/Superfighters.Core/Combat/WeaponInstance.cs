using Superfighters.Content.Models;

namespace Superfighters.Core.Combat;

/// <summary>
/// Runtime weapon/item instance held by a player or dropped as a Box2D weapon pickup.
/// Mirrors Code/Data/Weapons/WeaponData.as, WeaponMeleeData.as, WeaponThrowableData.as, WeaponPowerupData.as.
/// </summary>
public sealed class WeaponInstance
{
    public WeaponDef Properties { get; }
    public int Ammo { get; set; }
    public int Cooldown { get; set; }
    public bool InfiniteAmmo { get; set; }

    public string Id => Properties.Id;
    public WeaponCategory Category => Properties.Category;

    public WeaponInstance(WeaponDef def, int? ammoOverride = null)
    {
        Properties = def;
        Ammo = ammoOverride ?? def.MaxAmmo;
        Cooldown = 0;
    }

    public double TotalDamage
    {
        get
        {
            if (Properties.Category == WeaponCategory.Melee)
            {
                double sum = 0;
                foreach (double d in Properties.MeleeDamage) sum += d;
                return sum;
            }
            if (Properties.Projectile != null)
            {
                return Properties.Projectile.Damage * Math.Max(1, Ammo);
            }
            return 0;
        }
    }

    public bool CanShootDown => Properties.Id is not ("BAZOOKA" or "GRENADE" or "MOLOTOV");
}
