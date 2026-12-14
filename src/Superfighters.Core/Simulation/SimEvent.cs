namespace Superfighters.Core.Simulation;

public enum SimEventKind : byte
{
    Sound = 1,
    Particle = 2,
    Effect = 3,
    Explosion = 4,
    ScreenShake = 5,
    PlayerKilled = 6,
    RoundStarted = 7,
    RoundEnded = 8,
    PortalTeleport = 9,
    BulletDeflected = 10,
    MapButtonActivated = 11
}

/// <summary>
/// Presentation/network event emitted by headless simulation during a tick.
/// Consumed locally by Superfighters.Client and broadcast reliably by HostServer.
/// </summary>
public sealed class SimEvent
{
    public int Tick { get; set; }
    public SimEventKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double VelX { get; set; }
    public double VelY { get; set; }
    public double Param1 { get; set; }
    public double Param2 { get; set; }
    public int ActorId { get; set; } = -1;
    public int TargetId { get; set; } = -1;
}
