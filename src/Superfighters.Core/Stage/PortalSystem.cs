using Superfighters.Content.Models;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Stage;

/// <summary>
/// 1:1 port of Code/Handler/Portals.as + Code/Data/PortalData.as.
/// </summary>
public sealed class PortalSystem
{
    private readonly GameSimulation _sim;

    public PortalSystem(GameSimulation sim) => _sim = sim;

    public void Update()
    {
        var portals = _sim.MapRuntime.Map.Portals;
        if (portals.Count == 0) return;

        for (int pIdx = 0; pIdx < portals.Count; pIdx++)
        {
            var portal = portals[pIdx];

            // Players
            for (int i = 0; i < _sim.Players.Count; i++)
            {
                var player = _sim.Players[i];
                if (player.State.IgnoreMe || player.State.Gone) continue;
                if (player.State.PortalSpeedX <= 0) continue;

                if (PointInRect(portal.Rect1, player.PosX, player.PosY - 6))
                {
                    bool dirMatches = (player.State.PortalDirectionX < 0 && portal.Dir.X < 0) ||
                                      (player.State.PortalDirectionX > 0 && portal.Dir.X > 0);
                    if (!dirMatches) continue;

                    if (portal.AllowPlayers || player.IsBot)
                    {
                        double targetX = portal.Rect2.X + portal.Rect2.Width * 0.5;
                        double targetY = portal.Rect2.Y + (player.PosY - portal.Rect1.Y);
                        player.SetCoordinates(targetX, targetY, resetPrev: true);
                        _sim.EmitEvent(SimEventKind.PortalTeleport, "PLAYER", targetX, targetY, actorId: player.PlayerNr);
                        _sim.Telemetry?.Log(_sim.Tick, "movement", "portal_teleport", TelemetrySeverity.Info, player.PlayerNr, targetX, targetY);
                    }
                    else
                    {
                        double clampX = player.State.PortalDirectionX > 0 ? portal.Rect1.X : portal.Rect1.X + portal.Rect1.Width;
                        player.SetCoordinates(clampX, player.PosY, resetPrev: false);
                    }
                }
            }

            // Dynamic objects
            if (!portal.AllowObjects) continue;
            var dynList = _sim.World.AllDynamicObjectList;
            for (int i = 0; i < dynList.Count; i++)
            {
                var body = dynList[i];
                if (body.IsDestroyed) continue;
                double bx = body.GetPosition().X * B2Settings.PixelsPerMeter;
                double by = body.GetPosition().Y * B2Settings.PixelsPerMeter;
                if (!PointInRect(portal.Rect1, bx, by)) continue;

                var vel = body.GetLinearVelocity();
                if (vel.Length() <= 1.0) continue;

                bool matches = (vel.X < -0.1 && portal.Dir.X < 0) ||
                               (vel.X > 0.1 && portal.Dir.X > 0) ||
                               (vel.Y < 0 && portal.Dir.Y < 0) ||
                               (vel.Y > 0 && portal.Dir.Y > 0);
                if (!matches) continue;

                double tx = (portal.Rect2.X + portal.Rect2.Width * 0.5) / B2Settings.PixelsPerMeter;
                double ty = (portal.Rect2.Y + (by - portal.Rect1.Y)) / B2Settings.PixelsPerMeter;
                body.SetXForm(new B2Vec2(tx, ty), body.GetAngle());
                if (body.UserData?.Payload is BodyData bd) bd.ThroughPortal = true;
            }
        }
    }

    private static bool PointInRect(RectDef r, double x, double y)
    {
        return x > r.X && x < r.X + r.Width && y > r.Y && y < r.Y + r.Height;
    }
}
