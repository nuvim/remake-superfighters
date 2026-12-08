using Superfighters.Content.Models;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Stage;

/// <summary>
/// 1:1 port of Code/Handler/Portals.as + Code/Data/PortalData.as.
/// Handles player & dynamic body teleportation, InverseX/InverseY velocity & input inversion,
/// and InPortal collision suppression while bodies overlap portal boundaries.
/// </summary>
public sealed class PortalSystem
{
    private readonly GameSimulation _sim;
    private readonly List<B2Body> _bodiesInPortals = new();

    public PortalSystem(GameSimulation sim) => _sim = sim;

    public void Reset() => _bodiesInPortals.Clear();

    public void CheckBodyInsidePortal(B2Body body)
    {
        if (!body.IsDynamic() || body.UserData == null) return;
        if (!body.UserData.DrawHitBox && !body.UserData.DrawCloudBox) return;

        var portals = _sim.MapRuntime.Map.Portals;
        if (portals.Count == 0) return;

        if (BodyOverlapsAnyPortal(body, portals))
        {
            body.UserData.InPortal = true;
            if (body.UserData.Payload is BodyData bd) bd.InPortal = true;
            if (!_bodiesInPortals.Contains(body))
                _bodiesInPortals.Add(body);
        }
    }

    public void Update()
    {
        var portals = _sim.MapRuntime.Map.Portals;
        if (portals.Count == 0) return;

        // Clear InPortal flag once non-sleeping bodies move out of all portal rectangles (Portals.as:75-100)
        for (int i = _bodiesInPortals.Count - 1; i >= 0; i--)
        {
            var body = _bodiesInPortals[i];
            if (body.IsDestroyed || body.UserData == null)
            {
                _bodiesInPortals.RemoveAt(i);
                continue;
            }
            if (!body.IsSleeping() && !BodyOverlapsAnyPortal(body, portals))
            {
                body.UserData.InPortal = false;
                if (body.UserData.Payload is BodyData bd) bd.InPortal = false;
                _bodiesInPortals.RemoveAt(i);
            }
        }

        for (int pIdx = 0; pIdx < portals.Count; pIdx++)
        {
            var portal = portals[pIdx];

            // Players (Portals.as:104-128)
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
                        player.SetCoordinates(targetX, targetY, resetPrev: true, keepGrab: portal.AllowPlayers, inverseX: portal.InverseX);
                        _sim.EmitEvent(SimEventKind.PortalTeleport, "PLAYER", targetX, targetY, actorId: player.PlayerNr, param1: 3);
                        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "movement", "portal_teleport", TelemetrySeverity.Info, player.PlayerNr, targetX, targetY,
                            new Dictionary<string, object?> { ["inverseX"] = portal.InverseX, ["portalIdx"] = pIdx });
                    }
                    else
                    {
                        double clampX = player.State.PortalDirectionX > 0 ? portal.Rect1.X : portal.Rect1.X + portal.Rect1.Width;
                        player.SetCoordinates(clampX, player.PosY, resetPrev: false, keepGrab: true, inverseX: true);
                    }
                }
            }

            // Dynamic objects (Portals.as:129-169)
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

                if (portal.InverseX || portal.InverseY)
                {
                    var flipped = new B2Vec2(
                        portal.InverseX ? -vel.X : vel.X,
                        portal.InverseY ? -vel.Y : vel.Y);
                    body.SetLinearVelocity(flipped);
                }

                if (body.UserData?.Payload is BodyData bd)
                {
                    bd.ThroughPortal = true;
                    if (bd.CanGibb && !bd.InPortal)
                    {
                        bd.InPortal = true;
                        body.UserData.InPortal = true;
                        if (!_bodiesInPortals.Contains(body))
                            _bodiesInPortals.Add(body);
                    }
                }
            }
        }
    }

    private static bool BodyOverlapsAnyPortal(B2Body body, IReadOnlyList<PortalDef> portals)
    {
        var ud = body.UserData!;
        double cx = body.GetPosition().X * B2Settings.PixelsPerMeter;
        double cy = body.GetPosition().Y * B2Settings.PixelsPerMeter;
        double hw = ud.WidthPx * 0.5;
        double hh = ud.HeightPx * 0.5;
        double x0 = cx - hw, y0 = cy - hh, x1 = cx + hw, y1 = cy + hh;

        for (int i = 0; i < portals.Count; i++)
        {
            var r = portals[i].Rect1;
            if (PointInRect(r, x0, y0) || PointInRect(r, x1, y0) || PointInRect(r, x0, y1) || PointInRect(r, x1, y1))
                return true;
        }
        return false;
    }

    private static bool PointInRect(RectDef r, double x, double y)
    {
        return x > r.X && x < r.X + r.Width && y > r.Y && y < r.Y + r.Height;
    }
}
