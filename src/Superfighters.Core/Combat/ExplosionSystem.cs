using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Combat;

/// <summary>
/// 1:1 port of Code/Handler/Explosions.as (416 lines):
/// 36-ray shockwave propagation with wall/cover occlusion, radial impulse + damage to players and Box2D objects,
/// and 1-tick buffered explosionBuffer for authentic chain reactions between barrels/gascans.
/// </summary>
public sealed class ExplosionSystem
{
    private const int RayCount = 36;
    private const double BaseRadius = 33.0;
    private const double RayStep = 3.0;
    private const double ExplosionPowerObjects = 5.0;
    private const double ExplosionPowerPlayers = 5.0;
    private const double ExplosionDamageObjects = 25.0;
    private const double ExplosionDamagePlayers = 20.0;

    private readonly GameSimulation _sim;
    private readonly double[] _dirX = new double[RayCount];
    private readonly double[] _dirY = new double[RayCount];
    private readonly List<(int Delay, B2Body Body, double Damage)> _explosionBuffer = new();

    public ExplosionSystem(GameSimulation sim)
    {
        _sim = sim;
        for (int i = 0; i < RayCount; i++)
        {
            double rad = i * (360.0 / RayCount) * (Math.PI / 180.0);
            _dirX[i] = Math.Cos(rad);
            _dirY[i] = Math.Sin(rad);
        }
    }

    public void Reset() => _explosionBuffer.Clear();

    public void Update(double gameSpeed)
    {
        for (int i = _explosionBuffer.Count - 1; i >= 0; i--)
        {
            var item = _explosionBuffer[i];
            item.Delay--;
            if (item.Delay <= 0)
            {
                if (!item.Body.IsDestroyed && item.Body.UserData?.Payload is BodyData bd)
                {
                    bd.ApplyExplosionDamage(item.Damage);
                }
                _explosionBuffer.RemoveAt(i);
            }
            else
            {
                _explosionBuffer[i] = item;
            }
        }
    }

    public bool TriggerExplosionAt(string sourceType, double x, double y)
    {
        // Shift slightly if triggered inside static world geometry (Explosions.as:161-191)
        if (_sim.HitMask.HitTestWorldExcludingDynamic(x, y, _sim.World))
        {
            bool foundFree = false;
            for (double ox = -5; ox <= 5 && !foundFree; ox += 5)
            {
                for (double oy = -5; oy <= 5 && !foundFree; oy += 5)
                {
                    if (!_sim.HitMask.HitTestWorldExcludingDynamic(x + ox, y + oy, _sim.World))
                    {
                        x += ox;
                        y += oy;
                        foundFree = true;
                    }
                }
            }
            if (!foundFree) return false;
        }

        _sim.Shake.Add(5, 4);
        // Only emit default sound when caller did not already emit a specific destroy/rocket explosion SFX
        if (string.IsNullOrWhiteSpace(sourceType))
            _sim.EmitSound("BARREL_EXPLOSION", x, y);
        _sim.EmitEvent(SimEventKind.Explosion, sourceType, x, y, param1: BaseRadius);
        _sim.EmitParticle("explosion_centrum", x, y);
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "explosion_triggered", TelemetrySeverity.Info,
            x: x, y: y,
            data: new Dictionary<string, object?> { ["source"] = sourceType, ["radius"] = BaseRadius });

        var rayEndX = new double[RayCount];
        var rayEndY = new double[RayCount];
        var rayBlocked = new bool[RayCount];
        var rayDist = new double[RayCount];

        double leftover = 0;
        int unblockedCount = RayCount;

        // First wave of 36 rays up to BaseRadius (Explosions.as:203-260)
        // Tests both static world AND static clouds (_static_world_cloud_hitbox_mc) plus dynamic CanBlockExplosions.
        for (int r = 0; r < RayCount; r++)
        {
            double px = x, py = y;
            for (double dist = 0; dist <= BaseRadius; dist += RayStep)
            {
                px += _dirX[r] * RayStep;
                py += _dirY[r] * RayStep;

                if (_sim.HitMask.HitTestWorldOnly(px, py) || _sim.HitMask.HitTestCloud(px, py))
                {
                    rayBlocked[r] = true;
                    rayDist[r] = dist;
                    leftover += BaseRadius - dist;
                    unblockedCount--;
                    break;
                }

                var dyn = _sim.HitMask.GetDynamicHitBodyAt(px, py, _sim.World, includeCloud: true);
                if (dyn?.UserData?.Payload is BodyData bd && bd.CanBlockExplosions)
                {
                    rayBlocked[r] = true;
                    rayDist[r] = dist;
                    leftover += BaseRadius - dist;
                    unblockedCount--;

                    if (bd.AffectedByExplosions)
                    {
                        double factor = Math.Min(1.0, (1.0 - dist / BaseRadius) * 4.0) * 0.01 * dyn.GetMass();
                        dyn.ApplyImpulse(new B2Vec2((px - x) * factor, (py - y - 10) * factor),
                            new B2Vec2(px / B2Settings.PixelsPerMeter, py / B2Settings.PixelsPerMeter));
                        bd.ApplyExplosionDamage(ExplosionDamageObjects * 0.1);
                    }
                    break;
                }
            }

            if (!rayBlocked[r]) rayDist[r] = BaseRadius;
            rayEndX[r] = px;
            rayEndY[r] = py;
        }

        // Pressure redistribution to unblocked rays (Explosions.as:261-309)
        double maxRadius = BaseRadius;
        if (leftover > 0 && unblockedCount > 0)
        {
            double extra = Math.Min(BaseRadius * 0.5, (leftover / unblockedCount) * 0.25);
            maxRadius = BaseRadius + extra;
            for (int r = 0; r < RayCount; r++)
            {
                if (rayBlocked[r]) continue;
                double px = rayEndX[r], py = rayEndY[r];
                for (double d = 1; d <= extra; d += RayStep)
                {
                    px += _dirX[r] * RayStep;
                    py += _dirY[r] * RayStep;
                    if (_sim.HitMask.HitTestWorldOnly(px, py) || _sim.HitMask.HitTestCloud(px, py))
                    {
                        rayBlocked[r] = true;
                        rayDist[r] += d;
                        break;
                    }
                    var dyn = _sim.HitMask.GetDynamicHitBodyAt(px, py, _sim.World, includeCloud: true);
                    if (dyn?.UserData?.Payload is BodyData bd && bd.CanBlockExplosions)
                    {
                        rayBlocked[r] = true;
                        rayDist[r] += d;
                        if (bd.AffectedByExplosions)
                        {
                            double factor = Math.Min(1.0, (1.0 - (BaseRadius + d) / maxRadius) * 4.0) * 0.01 * dyn.GetMass();
                            dyn.ApplyImpulse(new B2Vec2((px - x) * factor, (py - y - 10) * factor),
                                new B2Vec2(px / B2Settings.PixelsPerMeter, py / B2Settings.PixelsPerMeter));
                            bd.ApplyExplosionDamage(ExplosionDamageObjects * 0.1);
                        }
                        break;
                    }
                }
                if (!rayBlocked[r]) rayDist[r] += extra;
                rayEndX[r] = px;
                rayEndY[r] = py;
            }
        }

        // Damage & launch players inside exact 36-vertex shockwave polygon (Explosions.as:310-374)
        int playersHit = 0;
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var p = _sim.Players[i];
            if (p.State.Gone || p.State.IgnoreMe) continue;
            double dx = p.MidPosX - x;
            double dy = p.MidPosY - y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist > maxRadius + 8.0) continue;

            if (IsInsideExplosionPolygon(p.MidPosX, p.MidPosY, x, y, dist, rayEndX, rayEndY))
            {
                double falloff = dist <= maxRadius * 0.5 ? 1.0 : Math.Max(0.0, 1.0 - (dist - maxRadius * 0.5) / (maxRadius * 0.5));
                if (falloff > 0)
                {
                    double ang = Math.Atan2(dy, dx);
                    p.ExplosionHit(ang, ExplosionPowerPlayers * falloff, ExplosionDamagePlayers * falloff);
                    if (!p.State.IgnoreMe && p.State.Hp > 0) playersHit++;
                }
            }
        }

        if (playersHit >= 2) _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 24, 12, 0.25));
        if (playersHit >= 1) _sim.Shake.Add(2, 2);

        // Damage & launch dynamic Box2D objects (Explosions.as:375-410)
        var dynAll = _sim.World.AllDynamicObjectList;
        for (int i = 0; i < dynAll.Count; i++)
        {
            var body = dynAll[i];
            if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd || !bd.AffectedByExplosions) continue;
            double bx = body.GetPosition().X * B2Settings.PixelsPerMeter;
            double by = body.GetPosition().Y * B2Settings.PixelsPerMeter;
            double dx = bx - x;
            double dy = (by - 4) - y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist > maxRadius + 8.0) continue;

            if (IsInsideExplosionPolygon(bx, by - 4, x, y, dist, rayEndX, rayEndY))
            {
                double falloff = dist <= maxRadius * 0.5 ? 1.0 : Math.Max(0.0, 1.0 - (dist * 2 - maxRadius) / maxRadius);
                if (falloff > 0)
                {
                    double ang = Math.Atan2(dy, dx);
                    _explosionBuffer.Add((1, body, ExplosionDamageObjects));
                    body.ApplyImpulse(
                        new B2Vec2(Math.Cos(ang) * body.GetMass() * ExplosionPowerObjects * falloff,
                                   Math.Sin(ang) * body.GetMass() * ExplosionPowerObjects * falloff),
                        body.GetWorldPoint(new B2Vec2(-Math.Cos(ang) * 0.2, -Math.Sin(ang) * 0.1)));
                }
            }
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "physics", "explosion", TelemetrySeverity.Info, null, x, y,
            new Dictionary<string, object?> { ["source"] = sourceType, ["radius"] = Math.Round(maxRadius, 1), ["playersHit"] = playersHit });
        return true;
    }

    private static bool IsInsideExplosionPolygon(double px, double py, double cx, double cy, double dist, double[] polyX, double[] polyY)
    {
        // Exact ray-casting point-in-polygon matching Flash _explosion_mc.hitTestPoint (Explosions.as:310-337)
        if (dist < 3.0) return true;
        bool inside = false;
        for (int i = 0, j = RayCount - 1; i < RayCount; j = i++)
        {
            double xi = polyX[i], yi = polyY[i];
            double xj = polyX[j], yj = polyY[j];
            if (((yi > py) != (yj > py)) && (px < (xj - xi) * (py - yi) / (yj - yi) + xi))
                inside = !inside;
        }
        return inside;
    }
}
