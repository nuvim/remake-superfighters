namespace Superfighters.Content.Models;

public sealed class RectDef
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

public sealed class Vec2Def
{
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class GroundBoxDef
{
    public string? VarName { get; set; }
    public string Material { get; set; } = "Ground";
    public double X { get; set; }
    public double Y { get; set; }
    public double Angle { get; set; }
    public double RawWidth { get; set; }
    public double RawHeight { get; set; }
    public double WidthExpanded { get; set; }
    public double HeightExpanded { get; set; }
    public List<string> Tags { get; set; } = new();
    public int TiltValue { get; set; }
}

public sealed class GroundPolygonDef
{
    public string? VarName { get; set; }
    public string Material { get; set; } = "Ground";
    public double X { get; set; }
    public double Y { get; set; }
    public double Angle { get; set; }
    public List<double[]> RawVertices { get; set; } = new();
    public List<double[]> ExpandedVertices { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public int TiltValue { get; set; }
}

public sealed class MapObjectSpawnDef
{
    public string? VarName { get; set; }
    public string TypeString { get; set; } = string.Empty;
    public string PrimaryType { get; set; } = string.Empty;
    public List<string> TypeOptions { get; set; } = new();
    public double X { get; set; }
    public double Y { get; set; }
    public double Angle { get; set; }
    public double AngularVelocity { get; set; }
    public double PixelWidth { get; set; } = 20;
    public double PixelHeight { get; set; } = 20;
    public bool IsFixedLamp { get; set; }
    public string? ConditionalGroup { get; set; }
}

public sealed class HangingLampDef
{
    public double CeilX { get; set; }
    public double CeilY { get; set; }
    public double LineLength { get; set; }
}

public sealed class HangingCrateDef
{
    public string CrateVarName { get; set; } = string.Empty;
    public double CeilY { get; set; }
}

public sealed class GlassWallDef
{
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
}

public sealed class ElevatorDef
{
    public string ObjectVarName { get; set; } = string.Empty;
    public double TravelPixels { get; set; }
    public double Speed { get; set; } = 1.0;
}

public sealed class PortalDef
{
    public RectDef Rect1 { get; set; } = new();
    public RectDef Rect2 { get; set; } = new();
    public Vec2Def Dir { get; set; } = new();
    public bool InverseX { get; set; }
    public bool InverseY { get; set; }
    public bool AllowPlayers { get; set; } = true;
    public bool AllowObjects { get; set; } = true;
}

public sealed class WeaponSpawnPointDef
{
    public double X { get; set; }
    public double Y { get; set; }
    public List<int> Chances { get; set; } = new();
}

public sealed class MapDef
{
    public string Id { get; set; } = string.Empty;
    public string MapName { get; set; } = string.Empty;
    public int FlashLevelIndex { get; set; }
    public string BackgroundImage { get; set; } = string.Empty;
    public double BackgroundOffsetX { get; set; }
    public double BackgroundOffsetY { get; set; }
    public RectDef MapArea { get; set; } = new();
    public List<Vec2Def> PlayerSpawns { get; set; } = new();
    public List<WeaponSpawnPointDef> WeaponSpawns { get; set; } = new();
    public List<PortalDef> Portals { get; set; } = new();
    public List<GroundBoxDef> GroundBoxes { get; set; } = new();
    public List<GroundPolygonDef> GroundPolygons { get; set; } = new();
    public List<MapObjectSpawnDef> Objects { get; set; } = new();
    public List<HangingLampDef> HangingLamps { get; set; } = new();
    public List<HangingCrateDef> HangingCrates { get; set; } = new();
    public List<GlassWallDef> GlassWalls { get; set; } = new();
    public List<ElevatorDef> Elevators { get; set; } = new();
}
