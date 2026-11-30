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
    public double MaxHp { get; set; } = 30;
    public bool Destructible { get; set; } = true;
    public bool Flammable { get; set; }
    public bool IsExplosive { get; set; }
    public bool IsCloud { get; set; }
    public bool AllowCover { get; set; }
    public bool BulletTransparent { get; set; }
    public bool PlayerTransparent { get; set; }
    public bool FixedRotation { get; set; }
    public double LinearDamping { get; set; }
    public double AngularDamping { get; set; }
    public string DestroySound { get; set; } = string.Empty;
    public List<string> DebrisTypes { get; set; } = new();
    public string SpriteFolder { get; set; } = string.Empty;
}
