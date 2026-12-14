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

public sealed class GroundCircleDef
{
    public string? VarName { get; set; }
    public string Material { get; set; } = "Metal";
    public double X { get; set; }
    public double Y { get; set; }
    public double RawRadius { get; set; }
    public double RadiusExpanded { get; set; }
    public List<string> Tags { get; set; } = new();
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
    /// <summary>Optional PathGrid node tag removed when the crate holder breaks (e.g. CRATE_1..CRATE_3).</summary>
    public string? PathTag { get; set; }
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
    /// <summary>When true, oscillates along X instead of Y (Flash Maps.as CreateHorizontalElevator).</summary>
    public bool IsHorizontal { get; set; }
}

/// <summary>
/// Motorized or freely pivoting prop pinned with a Box2D revolute joint (e.g. PoliceStation WINDMILL_PROPELLER).
/// </summary>
public sealed class RevolutePropDef
{
    public string ObjectVarName { get; set; } = string.Empty;
    public double AnchorX { get; set; }
    public double AnchorY { get; set; }
    public bool EnableMotor { get; set; }
    public double MotorSpeed { get; set; }
    public double MaxMotorTorque { get; set; }
    public double AngularVelocity { get; set; }
}

/// <summary>
/// Interactive map button / trapdoor trigger matching Flash Code/Data/ButtonData.as (TestingFloor &amp; Survival01).
/// </summary>
public sealed class ButtonTriggerDef
{
    public string Id { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double? VisualX { get; set; }
    public double? VisualY { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public string Action { get; set; } = "DESTROY_BODY";
    public string TargetVarName { get; set; } = string.Empty;
    public string ActivationSound { get; set; } = "NOAMMO_LIGHT";
    public string SpriteFolder { get; set; } = "sprites/DefineSprite_160_button_01";
    public double CooldownTicks { get; set; }
}

/// <summary>
/// Environmental hazard region (e.g. Hazardous acid pit — Maps.as:1738-1762).
/// </summary>
public sealed class HazardZoneDef
{
    public string Kind { get; set; } = "ACID";
    public RectDef Bounds { get; set; } = new();
    public double DamagePerTick { get; set; } = 10.0;
    public bool InstantKill { get; set; } = true;
    public double KillYThreshold { get; set; } = 325.0;
    public double ObjectDestroyY { get; set; } = 395.0;
    public string KillSound { get; set; } = "GIB";
    public double BubbleY { get; set; } = 312.0;
    public int BubbleIntervalTicks { get; set; } = 2;
    public List<double[]> BubbleRangesX { get; set; } = new();
}

/// <summary>
/// Lightweight ambient map animation matching Flash Code/Data/MapGraphic.as (spinning fans, acid pour, drifting clouds).
/// </summary>
public sealed class AmbientPropDef
{
    /// <summary>FAN (rotating propeller) | POURING (cycling liquid frames) | CLOUDS (scrolling sky backdrop)</summary>
    public string Kind { get; set; } = "FAN";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Speed { get; set; } = 1.0;
    public List<string> ImagePaths { get; set; } = new();
}

/// <summary>
/// Foreground occlusion strip mirroring Flash levels_front (DefineSprite_2564):
/// - If ColorHex is set, draws a solid mask (e.g. TestingFloor black roof wells hiding barrels above hatches).
/// - If ColorHex is empty, crops that exact world rect from Map.BackgroundImage on top of players/objects (e.g. Hazardous acid immersion &amp; portal arches).
/// </summary>
public sealed class ForegroundRectDef
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public string? ColorHex { get; set; }
}

/// <summary>
/// AI navigation node matching Flash Code/Data/PathNode.as (pixel coordinates).
/// </summary>
public sealed class PathNodeDef
{
    public int Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Node kind: GROUND, CLOUD, LADDER, ELEVATOR, PORTAL, EDGE.</summary>
    public string Kind { get; set; } = "GROUND";
    public string? Tag { get; set; }
    /// <summary>Optional dynamic body variable name (e.g. "lift") this node moves with (PathNode.as).</summary>
    public string? ParentVarName { get; set; }
}

/// <summary>
/// Directed edge between two PathNodes matching Flash Code/Data/PathBind.as.
/// </summary>
public sealed class PathBindDef
{
    public int FromId { get; set; }
    public int ToId { get; set; }
    /// <summary>Traversal type: ROAD, JUMP, SPRINTJUMP, CLOUDDOWN, DIVE, LADDER, PORTAL, ROLL.</summary>
    public string Kind { get; set; } = "ROAD";
    public bool IsDynamic { get; set; }
    public double Cost { get; set; } = 1.0;
    public bool Bidirectional { get; set; }
}

public sealed class PathGridDef
{
    public List<PathNodeDef> Nodes { get; set; } = new();
    public List<PathBindDef> Binds { get; set; } = new();
}

/// <summary>
/// Optional explicit ledge-grab anchor for v2.0 Deluxe movement (supplements automatic GroundBox corners).
/// </summary>
public sealed class LedgeAnchorDef
{
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>-1 = grab from left side facing right, +1 = grab from right side facing left.</summary>
    public int Side { get; set; } = -1;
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
    /// <summary>Optional far skyline / backdrop layer drawn behind transparent BackgroundImage (e.g. Rooftops, PoliceStation).</summary>
    public string? BackdropImage { get; set; }
    public double BackdropOffsetX { get; set; }
    public double BackdropOffsetY { get; set; }
    /// <summary>Optional solid Flash sky fill hex behind BackdropImage (e.g. "#000080" for Rooftops night sky).</summary>
    public string? SkyColorHex { get; set; }
    /// <summary>Optional solid fill below the bottom edge of BackgroundImage (e.g. "#80FF40" for Hazardous acid tank).</summary>
    public string? BottomFillHex { get; set; }
    public double BottomFillStartY { get; set; }
    public string? ForegroundImage { get; set; }
    public string? ThumbnailImage { get; set; }
    public RectDef MapArea { get; set; } = new();
    public List<Vec2Def> PlayerSpawns { get; set; } = new();
    public List<WeaponSpawnPointDef> WeaponSpawns { get; set; } = new();
    public List<PortalDef> Portals { get; set; } = new();
    public List<GroundBoxDef> GroundBoxes { get; set; } = new();
    public List<GroundPolygonDef> GroundPolygons { get; set; } = new();
    public List<GroundCircleDef> GroundCircles { get; set; } = new();
    public List<MapObjectSpawnDef> Objects { get; set; } = new();
    public List<HangingLampDef> HangingLamps { get; set; } = new();
    public List<HangingCrateDef> HangingCrates { get; set; } = new();
    public List<GlassWallDef> GlassWalls { get; set; } = new();
    public List<ElevatorDef> Elevators { get; set; } = new();
    public List<RevolutePropDef> RevoluteProps { get; set; } = new();
    public List<ButtonTriggerDef> Buttons { get; set; } = new();
    public List<HazardZoneDef> Hazards { get; set; } = new();
    public List<AmbientPropDef> AmbientProps { get; set; } = new();
    public List<ForegroundRectDef> ForegroundRects { get; set; } = new();
    public PathGridDef? PathGrid { get; set; }
    public List<LedgeAnchorDef> LedgeAnchors { get; set; } = new();
}
