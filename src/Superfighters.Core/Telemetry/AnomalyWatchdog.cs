using Superfighters.Content.Models;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Telemetry;

public sealed class AnomalyRecord
{
    public int Tick { get; init; }
    public string Code { get; init; } = string.Empty;
    public TelemetrySeverity Severity { get; init; }
    public int? PlayerId { get; init; }
    public double? X { get; init; }
    public double? Y { get; init; }
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Automatic runtime & test-suite anomaly detector covering all 7 v0.1 invariants:
/// NAN_GUARD, STAIR_JITTER, PLAYER_STUCK, TUNNELING_TELEPORT, PROJECTILE_TUNNEL, OUT_OF_BOUNDS, NET_DESYNC.
/// </summary>
public sealed class AnomalyWatchdog
{
    private sealed class PlayerTracker
    {
        public bool Initialized;
        public double PrevX;
        public double PrevY;
        public bool PrevOnGround;
        public readonly Queue<int> GroundFlipTicks = new();
        public int StuckTicks;
    }

    private readonly Dictionary<int, PlayerTracker> _trackers = new();
    private readonly List<AnomalyRecord> _records = new();

    public IReadOnlyList<AnomalyRecord> Records => _records;
    public int ErrorCount { get; private set; }
    public int WarnCount { get; private set; }

    public void Reset()
    {
        _trackers.Clear();
        _records.Clear();
        ErrorCount = 0;
        WarnCount = 0;
    }

    public void InspectTick(
        int tick,
        IReadOnlyList<Player> players,
        B2World world,
        RectDef mapArea,
        TelemetryLogger? logger)
    {
        double minX = mapArea.X - 160;
        double maxX = mapArea.X + mapArea.Width + 160;
        double minY = mapArea.Y - 220;
        double maxY = mapArea.Y + mapArea.Height + 160;

        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p.State.Gone) continue;

            // 1. NAN_GUARD
            if (!IsFinite(p.PosX) || !IsFinite(p.PosY) || !IsFinite(p.State.AirVelocityX) || !IsFinite(p.State.AirVelocityY))
            {
                Report(tick, "NAN_GUARD", TelemetrySeverity.Error, p.PlayerNr, null, null,
                    $"Non-finite player kinematics: pos=({p.PosX},{p.PosY}) vel=({p.State.AirVelocityX},{p.State.AirVelocityY})", logger);
                continue;
            }

            if (!_trackers.TryGetValue(p.PlayerNr, out var tr))
            {
                tr = new PlayerTracker();
                _trackers[p.PlayerNr] = tr;
            }

            if (tr.Initialized && !p.TeleportedThisTick && !p.State.IgnoreMe && !p.State.GrabbedByPlayer)
            {
                double dx = p.PosX - tr.PrevX;
                double dy = p.PosY - tr.PrevY;
                double dist = Math.Sqrt(dx * dx + dy * dy);

                // 2. TUNNELING_TELEPORT (>25 px in 1 tick outside portal/reset/rocket or ballistic chain-explosion ragdoll)
                bool validBallisticFall = p.State.Falling && dist <= Math.Min(45.0, p.State.TotalAirVelocity + 4.0);
                if (dist > 25.0 && !p.State.StuckToRocket && !validBallisticFall)
                {
                    Report(tick, "TUNNELING_TELEPORT", TelemetrySeverity.Error, p.PlayerNr, p.PosX, p.PosY,
                        $"Player moved {dist:F2} px in 1 tick ({tr.PrevX:F2},{tr.PrevY:F2}) -> ({p.PosX:F2},{p.PosY:F2})", logger);
                }

                // 3. STAIR_JITTER (>3 onGround toggles within 10 ticks while walking on ground)
                if (p.State.OnGround != tr.PrevOnGround && !p.State.Climbing && !p.State.Diving && !p.State.Falling)
                {
                    tr.GroundFlipTicks.Enqueue(tick);
                }
                while (tr.GroundFlipTicks.Count > 0 && tick - tr.GroundFlipTicks.Peek() > 10)
                    tr.GroundFlipTicks.Dequeue();

                if (tr.GroundFlipTicks.Count > 4)
                {
                    Report(tick, "STAIR_JITTER", TelemetrySeverity.Warn, p.PlayerNr, p.PosX, p.PosY,
                        $"Rapid onGround oscillation ({tr.GroundFlipTicks.Count} toggles in 10 ticks)", logger);
                    tr.GroundFlipTicks.Clear();
                }

                // 4. PLAYER_STUCK (holding move on clear ground without cover/wall/attack for >15 ticks)
                bool holdingMove = p.State.ControllAble && !p.State.Aiming && !p.State.TakingCover && p.State.OnGround
                    && (p.CurrentInput.IsDown(InputButtons.Left) ^ p.CurrentInput.IsDown(InputButtons.Right));
                if (holdingMove && Math.Abs(dx) < 0.01 && !p.BlockedHorizontallyThisTick)
                {
                    tr.StuckTicks++;
                    if (tr.StuckTicks == 16)
                    {
                        Report(tick, "PLAYER_STUCK", TelemetrySeverity.Warn, p.PlayerNr, p.PosX, p.PosY,
                            "Player holding horizontal input with 0 displacement on unobstructed ground for 16 ticks", logger);
                    }
                }
                else
                {
                    tr.StuckTicks = 0;
                }
            }

            // 5. OUT_OF_BOUNDS (alive non-ignored player escaped far past map boundaries)
            if (!p.State.IgnoreMe && p.State.Hp > 0 && (p.PosX < minX || p.PosX > maxX || p.PosY < minY || p.PosY > maxY))
            {
                Report(tick, "OUT_OF_BOUNDS", TelemetrySeverity.Error, p.PlayerNr, p.PosX, p.PosY,
                    $"Alive player escaped map area ({p.PosX:F1},{p.PosY:F1})", logger);
            }

            tr.PrevX = p.PosX;
            tr.PrevY = p.PosY;
            tr.PrevOnGround = p.State.OnGround;
            tr.Initialized = true;
        }

        // Check Box2D dynamic bodies for NaN/Infinity
        var bodies = world.AllDynamicObjectList;
        for (int i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            if (b.IsDestroyed) continue;
            var pos = b.GetPosition();
            var vel = b.GetLinearVelocity();
            if (!IsFinite(pos.X) || !IsFinite(pos.Y) || !IsFinite(vel.X) || !IsFinite(vel.Y) || !IsFinite(b.GetAngle()))
            {
                Report(tick, "NAN_GUARD", TelemetrySeverity.Error, null, null, null,
                    $"Non-finite Box2D body id={b.UserData?.IdNumber} pos=({pos.X},{pos.Y}) vel=({vel.X},{vel.Y})", logger);
            }
        }
    }

    public void ReportProjectileTunnel(int tick, int ownerId, double x, double y, string detail, TelemetryLogger? logger)
    {
        Report(tick, "PROJECTILE_TUNNEL", TelemetrySeverity.Error, ownerId, x, y, detail, logger);
    }

    public void ReportNetDesync(int tick, int playerId, double distPx, TelemetryLogger? logger)
    {
        Report(tick, "NET_DESYNC", TelemetrySeverity.Warn, playerId, null, null,
            $"Network reconciliation delta {distPx:F2} px", logger);
    }

    private void Report(int tick, string code, TelemetrySeverity severity, int? playerId, double? x, double? y, string message, TelemetryLogger? logger)
    {
        var rec = new AnomalyRecord
        {
            Tick = tick,
            Code = code,
            Severity = severity,
            PlayerId = playerId,
            X = x,
            Y = y,
            Message = message
        };
        _records.Add(rec);
        if (severity == TelemetrySeverity.Error) ErrorCount++;
        else if (severity == TelemetrySeverity.Warn) WarnCount++;

        if (logger != null)
        {
            logger.Log(tick, "anomaly", code, severity, playerId, x, y, new Dictionary<string, object?>
            {
                ["message"] = message
            });
        }
    }

    private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
}
