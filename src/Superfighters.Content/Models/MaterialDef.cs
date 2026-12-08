namespace Superfighters.Content.Models;

public sealed class MaterialDef
{
    public string Type { get; set; } = string.Empty;
    public double Density { get; set; }
    public double Friction { get; set; }
    public double Restitution { get; set; }
    public string ImpactEffect { get; set; } = string.Empty;
    public List<string> ImpactConditions { get; set; } = new();
    public string BulletHitEffect { get; set; } = string.Empty;
    public string BulletHitSound { get; set; } = string.Empty;
    public string BounceImpactSound { get; set; } = string.Empty;
}

public sealed class PremadeObjectDef
{
    public string Type { get; set; } = string.Empty;
    public string ShapeKind { get; set; } = "Box"; // Box, Circle, Polygon
    public double Width { get; set; } = 20;
    public double Height { get; set; } = 20;
    public double Radius { get; set; } = 10;
    public List<double[]> PolygonVerticesPx { get; set; } = new();
    public string Material { get; set; } = "WOOD";

    // BodyData durability & exact 4-channel damage multipliers (MapPremadeItems.as + BodyData.as)
    public double MaxHp { get; set; } = 50;
    public double ResistanceImpact { get; set; } = 1.0;
    public double ResistanceFire { get; set; } = 1.0;
    public double ResistanceBullet { get; set; } = 1.0;
    public double ResistanceExplosion { get; set; } = 1.0;
    public bool Destructible { get; set; } = true;
    public int Strength { get; set; } = 10;
    public double FireLifeSpan { get; set; }

    // Interaction & collision flags
    public bool DrawHitBox { get; set; }
    public bool IsCloud { get; set; }
    public bool AllowCover { get; set; }
    public bool Flammable { get; set; }
    public bool CanCarryFire { get; set; }
    public bool CanSmoke { get; set; }
    public bool OnlyBurnWhileWake { get; set; }
    public bool CanBlockExplosions { get; set; }
    public bool CanBlockFire { get; set; }
    public bool AffectedByExplosions { get; set; } = true;
    public bool CanGibb { get; set; }
    public bool CanKnockDownPlayer { get; set; } = true;
    public double CrushDamage { get; set; }
    public bool PlayerFragile { get; set; }
    public bool PlayerBounce { get; set; }
    public bool Kickable { get; set; }
    public double KickPower { get; set; }
    public bool KickWeightCalculation { get; set; }
    public bool BulletTransparent { get; set; }
    public bool AimTransparent { get; set; }
    public bool LaserTransparent { get; set; }
    public bool LaserVisibleOnObject { get; set; }
    public bool PlayerTransparent { get; set; }
    public bool FixedRotation { get; set; }
    public bool IsThrowableFragile { get; set; }
    public bool IsThrowableObject { get; set; }
    public bool IsGhost { get; set; }
    public ushort CategoryBits { get; set; } = 2;
    public ushort MaskBits { get; set; } = 0xFFFF;
    public double LinearDamping { get; set; }
    public double AngularDamping { get; set; }

    // Destruction chain metadata
    public bool IsExplosive { get; set; }
    public bool IsExplosiveBarrel { get; set; }
    public bool TriggersExplosion { get; set; }
    public string FireBurstType { get; set; } = string.Empty;
    public string WreckType { get; set; } = string.Empty;
    public string DestroySound { get; set; } = string.Empty;
    public List<string> DebrisTypes { get; set; } = new();
    public string SpriteFolder { get; set; } = string.Empty;
}
