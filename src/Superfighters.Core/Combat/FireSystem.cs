using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Combat;

public sealed class FireNode
{
    public int Id { get; init; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double VelX { get; set; }
    public double VelY { get; set; }
    public double BurnTimer { get; set; }
    public double LifeSpan { get; set; }
    public bool InAir { get; set; } = true;
    public bool SlowingDown { get; set; } = true;
    public bool IsFlamethrower { get; set; }
    public double PassCloudTimer { get; set; }
    public int OwnerId { get; set; } = -1;
    public double OwnerResetTimer { get; set; } = 24.0;
    public Player? BurnPlayerTarget { get; set; }
    public int PlayerBurnRank { get; set; }
    public B2Body? BurningBody { get; set; }
    public B2Body? FollowBody { get; set; }
    public B2Vec2 FollowLocalPos { get; set; }
    public double StillTicks { get; set; }
    public bool Completed { get; set; }

    // AS3 FireNodeData.as:88 (radius 5) & 443-454 (burning objects capped cleanly so crates don't ignite across rooms)
    public double Radius
    {
        get
        {
            if (BurningBody?.UserData != null)
            {
                double w = BurningBody.UserData.WidthPx;
                double h = BurningBody.UserData.HeightPx;
                return Math.Clamp(Math.Sqrt(w * w + h * h) * 0.42, 5.0, 12.0);
            }
            return 5.0;
        }
    }

    public double TotalVel => Math.Sqrt(VelX * VelX + VelY * VelY);
    public bool CanBeMerged => !InAir && BurnPlayerTarget == null && BurningBody == null && FollowBody == null && !Completed;
}

/// <summary>
/// 1:1 port of Code/Handler/Fires.as + Code/Data/FireNodeData.as:
/// Airborne flames (flamethrower, molotov, gascan, barrel), ground fires, burning objects,
/// fire spread to crates/barrels/players, and player Rank 1 / Rank 2 burning.
/// </summary>
public sealed class FireSystem
{
    private const double DefaultBurnTimer = 96.0; // 4 seconds at 24 Hz (Fires.as:45)
    private readonly GameSimulation _sim;
    private readonly List<FireNode> _nodes = new();
    private int _nextId = 1;
    private int _updatePhase;

    public IReadOnlyList<FireNode> Nodes => _nodes;

    public FireSystem(GameSimulation sim) => _sim = sim;

    public void Reset()
    {
        _nodes.Clear();
        _nextId = 1;
        _updatePhase = 0;
    }

    public void AddFlame(double x, double y, double angleDeg, int ownerId)
    {
        double rad = angleDeg * (Math.PI / 180.0);
        double speed = 9.0 + _sim.Rng.NextDouble();
        _nodes.Add(new FireNode
        {
            Id = _nextId++,
            PosX = x,
            PosY = y,
            VelX = Math.Cos(rad) * speed,
            VelY = Math.Sin(rad) * speed,
            BurnTimer = DefaultBurnTimer,
            OwnerId = ownerId,
            IsFlamethrower = true,
            PassCloudTimer = 8.0
        });
    }

    public void AddFireToObject(B2Body body)
    {
        if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd) return;
        if (!bd.CanBurn || bd.ObjectOnFire) return;
        bd.ObjectOnFire = true;
        var pos = body.GetPosition() * B2Settings.PixelsPerMeter;
        _nodes.Add(new FireNode
        {
            Id = _nextId++,
            PosX = pos.X,
            PosY = pos.Y,
            InAir = false,
            BurnTimer = DefaultBurnTimer,
            BurningBody = body
        });
    }

    public void TriggerFireAt(string sourceType, double x, double y, int ownerId = -1)
    {
        if (_sim.HitMask.HitTestWorldExcludingDynamic(x, y, _sim.World))
            return;

        double baseSpeed = 3.0;
        double rndSpeed = 0.5;
        int count = 22;
        double igniteRadius = 20.0;

        if (sourceType.ToUpperInvariant() is "GASCAN" or "BARREL" or "BARREL_EXPLOSIVE")
        {
            igniteRadius = 16.0;
            baseSpeed = 2.2;
            rndSpeed = 0.4;
            count = 18;
        }

        for (int i = 0; i < count; i++)
        {
            double ang = Math.PI / (count * 0.5) * i;
            double spd = baseSpeed + _sim.Rng.NextDouble() * rndSpeed;
            _nodes.Add(new FireNode
            {
                Id = _nextId++,
                PosX = x + Math.Cos(ang) * 3.0,
                PosY = y + Math.Sin(ang) * 3.0,
                VelX = Math.Cos(ang) * spd,
                VelY = Math.Sin(ang) * spd - _sim.Rng.NextDouble() * 0.5,
                BurnTimer = DefaultBurnTimer,
                OwnerId = ownerId
            });
        }

        // Immediate ignition of nearby players with clear LOS (Fires.as:610-642)
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var p = _sim.Players[i];
            if (p.State.IgnoreMe || p.State.Gone) continue;
            double dx = p.MidPosX - x;
            double dy = p.MidPosY - y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist > igniteRadius) continue;

            bool blocked = false;
            int steps = Math.Max(1, (int)Math.Ceiling(dist));
            for (int s = 1; s <= steps; s++)
            {
                double sx = x + dx * s / steps;
                double sy = y + dy * s / steps;
                if (IsFireBlockedAt(sx, sy))
                {
                    blocked = true;
                    break;
                }
            }

            if (!blocked)
            {
                p.State.BurnState = 100;
                EnsurePlayerFireNodes(p);
            }
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "physics", "fire_triggered", TelemetrySeverity.Info, ownerId >= 0 ? ownerId : null, x, y,
            new Dictionary<string, object?> { ["source"] = sourceType, ["nodes"] = count });
    }

    public void EnsurePlayerFireNodes(Player p)
    {
        if (p.State.BurnState <= 0) return;

        if (!p.State.FireRank1Attached && p.State.BurnState >= p.State.FireRank1Minimum)
        {
            p.State.FireRank1Attached = true;
            _nodes.Add(new FireNode
            {
                Id = _nextId++,
                PosX = p.MidPosX,
                PosY = p.MidPosY,
                InAir = false,
                BurnTimer = DefaultBurnTimer,
                BurnPlayerTarget = p,
                PlayerBurnRank = 1
            });
        }
        if (!p.State.FireRank2Attached && p.State.BurnState >= p.State.FireRank2Minimum)
        {
            p.State.FireRank2Attached = true;
            _nodes.Add(new FireNode
            {
                Id = _nextId++,
                PosX = p.MidPosX,
                PosY = p.MidPosY,
                InAir = false,
                BurnTimer = DefaultBurnTimer,
                BurnPlayerTarget = p,
                PlayerBurnRank = 2
            });
        }
    }

    public void Update(double gameSpeed)
    {
        if (gameSpeed <= 0) return;

        // 1. Update individual fire nodes (Fires.as:243-398)
        for (int i = _nodes.Count - 1; i >= 0; i--)
        {
            var n = _nodes[i];
            if (n.PassCloudTimer > 0) n.PassCloudTimer -= gameSpeed;
            if (n.OwnerResetTimer > 0)
            {
                n.OwnerResetTimer -= gameSpeed;
                if (n.OwnerResetTimer <= 0) n.OwnerId = -1;
            }

            if (n.BurnPlayerTarget != null)
            {
                var p = n.BurnPlayerTarget;
                if (p.State.IgnoreMe || p.State.Gone)
                {
                    n.Completed = true;
                }
                else if (n.PlayerBurnRank == 1 && p.State.BurnState < p.State.FireRank1Minimum)
                {
                    p.State.FireRank1Attached = false;
                    n.Completed = true;
                }
                else if (n.PlayerBurnRank == 2 && p.State.BurnState < p.State.FireRank2Minimum)
                {
                    p.State.FireRank2Attached = false;
                    n.Completed = true;
                }
                else if (p.State.BurnState > 0)
                {
                    // Apply self-burn ONCE per burning player per tick (never double-tick Rank 1 + Rank 2 simultaneously!)
                    bool isPrimaryBurnNode = (n.PlayerBurnRank == 2) || (n.PlayerBurnRank == 1 && !p.State.FireRank2Attached);
                    if (isPrimaryBurnNode)
                    {
                        double selfMult = n.PlayerBurnRank == 2 ? 0.85 : 0.65;
                        p.FireContact(false, selfMult);
                    }
                    n.PosX = p.MidPosX;
                    n.PosY = p.MidPosY;
                }
            }
            else if (n.BurningBody != null)
            {
                if (n.BurningBody.IsDestroyed || n.BurningBody.UserData?.Payload is not BodyData bd || bd.Destroyed)
                {
                    n.Completed = true;
                }
                else
                {
                    var wp = n.BurningBody.GetWorldPoint(B2Vec2.Zero);
                    n.PosX = wp.X * B2Settings.PixelsPerMeter;
                    n.PosY = wp.Y * B2Settings.PixelsPerMeter;
                    n.LifeSpan += gameSpeed;
                    bd.ApplyFireDamage(gameSpeed);
                    if (bd.OnlyBurnWhileWake)
                    {
                        // AS3 FireNodeData.as:184-199 — extinguish after 10 ticks of vel² < 0.1 (resetting if moved)
                        if (n.BurningBody.IsSleeping())
                        {
                            bd.ObjectOnFire = false;
                            n.Completed = true;
                        }
                        else if (n.BurningBody.GetLinearVelocity().LengthSquared() < 0.1)
                        {
                            n.StillTicks += gameSpeed;
                            if (n.StillTicks >= 10.0)
                            {
                                bd.ObjectOnFire = false;
                                n.Completed = true;
                            }
                        }
                        else
                        {
                            n.StillTicks = 0;
                        }
                    }
                    else if (bd.FireLifeSpan > 0 && n.LifeSpan > bd.FireLifeSpan)
                    {
                        bd.ObjectOnFire = false;
                        n.Completed = true;
                    }
                }
            }
            else
            {
                n.BurnTimer -= gameSpeed;
                if (n.BurnTimer <= 0) n.Completed = true;

                if (n.FollowBody != null)
                {
                    if (n.FollowBody.IsDestroyed)
                    {
                        n.FollowBody = null;
                        n.InAir = true;
                    }
                    else
                    {
                        var wp = n.FollowBody.GetWorldPoint(n.FollowLocalPos);
                        n.PosX = wp.X * B2Settings.PixelsPerMeter;
                        n.PosY = wp.Y * B2Settings.PixelsPerMeter;
                    }
                }
                else if (n.InAir)
                {
                    StepAirFireNode(n, gameSpeed);
                }
            }

            if (n.Completed) _nodes.RemoveAt(i);
        }

        // 2. Overlap checks (Fires.as:401-513)
        _updatePhase = (_updatePhase + 1) % 2;
        if (_updatePhase == 0)
        {
            CheckObjectOverlap(gameSpeed);
        }
        else
        {
            CheckPlayerOverlap();
        }
    }

    private void StepAirFireNode(FireNode n, double gameSpeed)
    {
        n.VelX *= n.IsFlamethrower ? 0.93 + 0.07 * (1 - gameSpeed) : 0.9 + 0.1 * (1 - gameSpeed);
        if (n.SlowingDown)
        {
            n.VelY *= n.IsFlamethrower ? 0.95 + 0.05 * (1 - gameSpeed) : 0.9 + 0.1 * (1 - gameSpeed);
            if (n.TotalVel <= 2.0) n.SlowingDown = false;
        }
        else
        {
            n.VelY += 0.2 * gameSpeed;
        }

        int steps = Math.Max(1, (int)Math.Round(n.TotalVel / 4.0));
        for (int s = 0; s < steps; s++)
        {
            n.PosX += n.VelX * gameSpeed / steps;
            n.PosY += n.VelY * gameSpeed / steps;

            bool ignoreCloud = n.VelY < 0 || n.PassCloudTimer > 0;
            bool hitStatic = _sim.HitMask.HitTestWorldOnly(n.PosX, n.PosY) ||
                             (!ignoreCloud && _sim.HitMask.HitTestCloud(n.PosX, n.PosY));
            if (hitStatic)
            {
                for (int back = 0; back < 10; back++)
                {
                    n.PosX -= n.VelX * gameSpeed / (steps * 4.0);
                    n.PosY -= n.VelY * gameSpeed / (steps * 4.0);
                    if (!_sim.HitMask.HitTestWorldOnly(n.PosX, n.PosY) && !_sim.HitMask.HitTestCloud(n.PosX, n.PosY))
                        break;
                }

                // AS3 Fires.as:307-326 (_letFireDrop): only stick if floor is underneath; otherwise slide down walls!
                bool floorBelow = _sim.HitMask.HitTestWorldOnly(n.PosX, n.PosY + 2.0) ||
                                  (!ignoreCloud && _sim.HitMask.HitTestCloud(n.PosX, n.PosY + 2.0));
                if (floorBelow)
                {
                    n.InAir = false;
                    // AS3 FireNodeData.as:248-255 — landed flamethrower embers become normal ground fire!
                    n.IsFlamethrower = false;
                    n.OwnerId = -1;
                    n.OwnerResetTimer = 0;
                }
                else
                {
                    n.VelY = 0;
                    n.VelX = n.VelX < 0 ? 0.1 : (n.VelX > 0 ? -0.1 : 0);
                }
                break;
            }

            // AS3 Fires.as:332-375 — query FireCarrierList (includes non-hitbox carriers like BEACHBALL & HANGING_LAMP)
            // and stick via FollowBody (without forcing AddFireToObject here; CheckObjectOverlap ignites burnables).
            var carrier = _sim.HitMask.GetFireCarrierAt(n.PosX, n.PosY, _sim.World);
            if (carrier != null)
            {
                n.InAir = false;
                n.IsFlamethrower = false;
                n.OwnerId = -1;
                n.OwnerResetTimer = 0;
                n.FollowBody = carrier;
                n.FollowLocalPos = carrier.GetLocalPoint(new B2Vec2(n.PosX / B2Settings.PixelsPerMeter, n.PosY / B2Settings.PixelsPerMeter));
                break;
            }
        }

        // Merge nearby ground fire nodes to cap node count (Fires.as:380-391)
        if (!n.InAir && n.CanBeMerged)
        {
            for (int j = 0; j < _nodes.Count; j++)
            {
                var other = _nodes[j];
                if (other == n || !other.CanBeMerged) continue;
                double dx = other.PosX - n.PosX;
                double dy = other.PosY - n.PosY;
                if (dx * dx + dy * dy < 9.0) // < 3 px
                {
                    if (n.BurnTimer > other.BurnTimer) other.BurnTimer = n.BurnTimer;
                    n.Completed = true;
                    break;
                }
            }
        }
    }

    private bool IsFireBlockedAt(double x, double y)
    {
        if (_sim.HitMask.HitTestWorldOnly(x, y) || _sim.HitMask.HitTestCloud(x, y))
            return true;
        var dyn = _sim.HitMask.GetDynamicHitBodyAt(x, y, _sim.World, includeCloud: true);
        return dyn?.UserData?.Payload is BodyData bd && bd.CanBlockFire;
    }

    private void CheckObjectOverlap(double gameSpeed)
    {
        var burnList = _sim.World.BurnObjectList;
        for (int i = 0; i < burnList.Count; i++)
        {
            var body = burnList[i];
            if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd || bd.ObjectOnFire) continue;
            var pos = body.GetPosition() * B2Settings.PixelsPerMeter;
            double baseHw = body.UserData.WidthPx * 0.5;
            double baseHh = body.UserData.HeightPx * 0.5;

            for (int n = _nodes.Count - 1; n >= 0; n--)
            {
                var fn = _nodes[n];
                // AS3 FireNodeData.as:584-591 — burning dynamic objects wait LifeSpan > 6 ticks before spreading fire
                if (fn.BurningBody != null && fn.LifeSpan <= 6.0) continue;
                double rad = fn.Radius;
                if (Math.Abs(fn.PosX - pos.X) <= baseHw + rad && Math.Abs(fn.PosY - pos.Y) <= baseHh + rad)
                {
                    AddFireToObject(body);
                    break;
                }
            }
        }

        var fireDmgList = _sim.World.CanTakeFireDamageList;
        for (int i = 0; i < fireDmgList.Count; i++)
        {
            var body = fireDmgList[i];
            if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd) continue;
            var pos = body.GetPosition() * B2Settings.PixelsPerMeter;
            double baseHw = body.UserData.WidthPx * 0.5;
            double baseHh = body.UserData.HeightPx * 0.5;
            for (int n = _nodes.Count - 1; n >= 0; n--)
            {
                var fn = _nodes[n];
                if (fn.BurningBody != null && fn.LifeSpan <= 6.0) continue;
                double rad = fn.Radius;
                if (Math.Abs(fn.PosX - pos.X) <= baseHw + rad && Math.Abs(fn.PosY - pos.Y) <= baseHh + rad)
                {
                    bd.ApplyFireDamage(gameSpeed * (fn.IsFlamethrower ? 6.0 : 2.0));
                    break;
                }
            }
        }
    }

    private void CheckPlayerOverlap()
    {
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var p = _sim.Players[i];
            if (p.State.Gone || p.State.IgnoreMe) continue;

            for (int n = _nodes.Count - 1; n >= 0; n--)
            {
                var fn = _nodes[n];
                if (fn.OwnerId == p.PlayerNr || fn.BurnPlayerTarget == p) continue;
                if (fn.BurningBody != null && fn.LifeSpan <= 6.0) continue;
                double rad = fn.Radius;
                if (Math.Abs(fn.PosX - p.MidPosX) <= 3.5 + rad &&
                    fn.PosY <= p.PosY + 2.0 &&
                    fn.PosY >= p.PosY - p.State.PlayerHeight - rad * 0.6)
                {
                    if (fn.IsFlamethrower && fn.InAir) p.State.BurnState += 12;
                    p.FireContact(true, 1.4);
                    break;
                }
            }

            EnsurePlayerFireNodes(p);
        }
    }
}
