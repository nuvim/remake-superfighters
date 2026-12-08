namespace Superfighters.Physics;

/// <summary>
/// Strongly-typed replacement for Flash dynamic b2Body.GetUserData() metadata
/// used by b2ContactFilter, b2World body lists, and HitMask2D.
/// </summary>
public sealed class PhysicsBodyTag
{
    public int IdNumber { get; set; }
    public int TiltValue { get; set; }
    public bool AllowCover { get; set; }
    public bool IsCloud { get; set; }
    public bool IsLadder { get; set; }
    public bool IsWeapon { get; set; }
    public bool IsButton { get; set; }
    public bool IsMolotov { get; set; }
    public bool IsConveyorBelt { get; set; }
    public double ConveyorBeltSpeedX { get; set; }
    public double ConveyorBeltSpeedY { get; set; }

    public bool DrawHitBox { get; set; }
    public bool DrawCloudBox { get; set; }
    public bool DrawShapeMC { get; set; } = true;
    public bool IsGlass { get; set; }
    public bool CanBurn { get; set; }
    public double ResistanceFire { get; set; }
    public bool CanBeHazard { get; set; }
    public bool PartOfStaticWorld { get; set; }
    public bool CanCarryFire { get; set; }
    public bool BulletTransparent { get; set; }
    public bool LaserTransparent { get; set; }
    public bool LaserVisibleOnObject { get; set; }
    public bool AimTransparent { get; set; }
    public bool IsThrowableFragile { get; set; }
    public bool IsThrowableObject { get; set; }
    public int IgnoreCoverId { get; set; } = -1;
    public bool InPortal { get; set; }

    public string MaterialType { get; set; } = "GROUND";
    public double WidthPx { get; set; }
    public double HeightPx { get; set; }
    public bool IsCircle { get; set; }
    public double RadiusPx { get; set; }
    public double CollisionBoxOffsetYPx { get; set; }
    public double CollisionBoxHeightPx { get; set; }

    public Action? OnForceDestruction { get; set; }
    public object? Payload { get; set; }
}
