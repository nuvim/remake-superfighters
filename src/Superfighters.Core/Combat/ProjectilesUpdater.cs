using Superfighters.Content.Models;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Combat;

public sealed class Projectile
{
    public int Id { get; init; }
    public ProjectileDef Properties { get; init; } = null!;
    public bool IsRocket { get; init; }
    public int OwnerId { get; init; }
    public int OwnerCoverObjectId { get; init; } = -1;

    public double PosX { get; set; }
    public double PosY { get; set; }
    public double PrevX { get; set; }
    public double PrevY { get; set; }

    private double _angle;
    public double Angle
    {
        get => _angle;
        set
        {
            _angle = value;
            double rad = _angle * (Math.PI / 180.0);
            DirectionX = Math.Cos(rad);
            DirectionY = Math.Sin(rad);
        }
    }

    public double AngleRad => _angle * (Math.PI / 180.0);
    public double DirectionX { get; private set; }
    public double DirectionY { get; private set; }
    public double BulletGameSpeed { get; set; } = 1.0;
    public double StrengthLeft { get; set; }
    public double TotalPenetrationLeft { get; set; }
    public double SinglePenetrationLeft { get; set; }
    public bool Penetrating { get; set; }
    public bool PenetratingCloud { get; set; }
    public bool DoExplode { get; set; }
    public Player? PlayerStuck { get; set; }
    public double VelocityX => DirectionX * Properties.Speed * BulletGameSpeed;
    public double VelocityY => DirectionY * Properties.Speed * BulletGameSpeed;

    private readonly HashSet<int> _avoidedPlayers = new();

    public void AddPlayerAvoided(int playerId) => _avoidedPlayers.Add(playerId);
    public bool IsPlayerAvoided(int playerId) => _avoidedPlayers.Contains(playerId);
    public void ResetPlayersAvoided() => _avoidedPlayers.Clear();
}

/// <summary>
/// 1:1 port of Code/Handler/ProjectilesUpdater.as (980 lines):
/// - Substepped bullet ray-marching with penetration, material sounds/effects, object impulse & damage
/// - Rocket flight with random wobble, Rocket Riding, and explosion trigger
/// - Melee bullet deflection (sword/axe/machete)
/// - Sniper laser sight calculation
/// - Swept AABB tunnel verification hooked directly into AnomalyWatchdog (PROJECTILE_TUNNEL)
/// </summary>
public sealed class ProjectilesUpdater
{
    private readonly GameSimulation _sim;
    private readonly List<Projectile> _projectiles = new();
    private readonly List<Projectile> _rockets = new();
    private int _nextId = 1;

    public IReadOnlyList<Projectile> Projectiles => _projectiles;
    public IReadOnlyList<Projectile> Rockets => _rockets;

    public Projectile? GetRocketById(int id)
    {
        for (int i = 0; i < _rockets.Count; i++)
            if (_rockets[i].Id == id) return _rockets[i];
        return null;
    }

    public ProjectilesUpdater(GameSimulation sim) => _sim = sim;

    public void Reset()
    {
        _projectiles.Clear();
        _rockets.Clear();
        _nextId = 1;
    }

    public Projectile SpawnBullet(ProjectileDef def, double x, double y, double angleDeg, Player owner)
    {
        var proj = new Projectile
        {
            Id = _nextId++,
            Properties = def,
            IsRocket = false,
            OwnerId = owner.PlayerNr,
            OwnerCoverObjectId = owner.State.CoverObjectId,
            PosX = x,
            PosY = y,
            PrevX = x,
            PrevY = y,
            Angle = angleDeg,
            StrengthLeft = def.Strength,
            TotalPenetrationLeft = def.TotalPenetrationDepth,
            SinglePenetrationLeft = def.SinglePenetrationDepth
        };
        proj.AddPlayerAvoided(owner.PlayerNr);
        // AS3 ProjectilesUpdater.as:134-145 — bots avoid shooting human teammates
        if (owner.IsBot && owner.State.Team > 0)
        {
            for (int i = 0; i < _sim.Players.Count; i++)
            {
                var p = _sim.Players[i];
                if (!p.IsBot && p.State.Team == owner.State.Team)
                    proj.AddPlayerAvoided(p.PlayerNr);
            }
        }
        _projectiles.Add(proj);
        return proj;
    }

    public Projectile SpawnRocket(ProjectileDef def, double x, double y, double angleDeg, Player owner)
    {
        var proj = new Projectile
        {
            Id = _nextId++,
            Properties = def,
            IsRocket = true,
            OwnerId = owner.PlayerNr,
            OwnerCoverObjectId = owner.State.CoverObjectId,
            PosX = x,
            PosY = y,
            PrevX = x,
            PrevY = y,
            Angle = angleDeg,
            StrengthLeft = def.Strength,
            TotalPenetrationLeft = def.TotalPenetrationDepth,
            SinglePenetrationLeft = def.SinglePenetrationDepth
        };
        proj.AddPlayerAvoided(owner.PlayerNr);
        if (owner.IsBot && owner.State.Team > 0)
        {
            for (int i = 0; i < _sim.Players.Count; i++)
            {
                var p = _sim.Players[i];
                if (!p.IsBot && p.State.Team == owner.State.Team)
                    proj.AddPlayerAvoided(p.PlayerNr);
            }
        }
        _rockets.Add(proj);
        return proj;
    }

    // AS3: ProjectilesUpdater.as:149-180
    public int DeflectBullets(Player swinger)
    {
        int deflected = 0;
        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var proj = _projectiles[i];
            double dy = Math.Abs(proj.PosY - swinger.MidPosY);
            if (dy >= 20) continue;

            double dx = proj.PosX - swinger.MidPosX;
            bool inFront = (dx > 0 && swinger.State.LastDirX == 1) || (dx < 0 && swinger.State.LastDirX == -1);
            if (!inFront) continue;

            if (Math.Abs(dx) <= swinger.State.MeleeWeaponRange + proj.BulletGameSpeed * proj.Properties.Speed * 0.5)
            {
                double dist = Math.Sqrt(Math.Pow(swinger.MidPosX + swinger.State.LastDirX * 4 - proj.PosX, 2) + dy * dy);
                if (dist <= swinger.State.MeleeWeaponRange - 2)
                {
                    _sim.EmitEffect("BULLET_WHITE_SQUARE", proj.PosX, proj.PosY);
                    proj.Angle = -90 + swinger.State.LastDirX * 90 + (80 - _sim.Rng.NextDouble() * 160);
                    proj.ResetPlayersAvoided();
                    _sim.EmitSound("BULLET_HITMETAL", swinger.MidPosX, swinger.MidPosY);
                    _sim.EmitEvent(SimEventKind.BulletDeflected, proj.Properties.BulletType, proj.PosX, proj.PosY, actorId: swinger.PlayerNr);
                    if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "bullet_deflected", TelemetrySeverity.Info, swinger.PlayerNr, proj.PosX, proj.PosY,
                        new Dictionary<string, object?> { ["newAngle"] = Math.Round(proj.Angle, 1) });
                    deflected++;
                }
            }
        }
        return deflected;
    }

    // AS3: ProjectilesUpdater.as:340-485 — queries LaserSolidList, records red dots on glass/clouds, backtracks 0.1x, full 900px range
    public List<(double X, double Y)> CalculateLaser(double startX, double startY, double angleDeg, int coverObjectId, Player owner)
    {
        var pts = new List<(double X, double Y)>(4);
        CalculateLaserInto(startX, startY, angleDeg, coverObjectId, owner, pts, includeStartPoint: false);
        return pts;
    }

    public void CalculateLaserInto(
        double startX,
        double startY,
        double angleDeg,
        int coverObjectId,
        Player owner,
        List<(double X, double Y)> pts,
        bool includeStartPoint = true)
    {
        pts.Clear();
        if (includeStartPoint)
            pts.Add((startX, startY));
        double rad = angleDeg * (Math.PI / 180.0);
        double stepX = Math.Cos(rad) * 2.0;
        double stepY = Math.Sin(rad) * 2.0;
        double x = startX;
        double y = startY;
        bool inCloud = false;
        int lastGlassId = -1;

        for (int step = 0; step < 460; step++)
        {
            x += stepX;
            y += stepY;

            if (OutsideWorld(x, y))
            {
                pts.Add((x, y));
                return;
            }

            if (!inCloud && _sim.HitMask.HitTestCloud(x, y, _sim.World))
            {
                pts.Add((x, y));
                inCloud = true;
            }
            else if (inCloud && !_sim.HitMask.HitTestCloud(x, y, _sim.World))
            {
                inCloud = false;
            }

            var hitDyn = _sim.HitMask.GetLaserSolidAt(x, y, _sim.World);
            if (hitDyn != null && hitDyn.UserData?.IdNumber != coverObjectId)
            {
                if (hitDyn.UserData?.LaserTransparent == true)
                {
                    if (hitDyn.UserData.LaserVisibleOnObject && hitDyn.UserData.IdNumber != lastGlassId)
                    {
                        pts.Add((x, y));
                        lastGlassId = hitDyn.UserData.IdNumber;
                    }
                }
                else
                {
                    double fx = stepX * 0.1, fy = stepY * 0.1;
                    for (int k = 0; k < 10; k++)
                    {
                        x -= fx; y -= fy;
                        if (_sim.HitMask.GetLaserSolidAt(x, y, _sim.World) != hitDyn) break;
                    }
                    if (hitDyn.UserData?.LaserVisibleOnObject != false)
                        pts.Add((x, y));
                    return;
                }
            }
            else
            {
                lastGlassId = -1;
            }

            if (HitAnyPlayer(x, y, owner.PlayerNr) != null)
            {
                double fx = stepX * 0.1, fy = stepY * 0.1;
                for (int k = 0; k < 10; k++)
                {
                    x -= fx; y -= fy;
                    if (HitAnyPlayer(x, y, owner.PlayerNr) == null) break;
                }
                pts.Add((x, y));
                return;
            }

            if (_sim.HitMask.HitTestWorldOnly(x, y))
            {
                var stCover = _sim.HitMask.GetStaticCoverAt(x, y);
                if (stCover?.UserData?.IdNumber != coverObjectId)
                {
                    double fx = stepX * 0.1, fy = stepY * 0.1;
                    for (int k = 0; k < 10; k++)
                    {
                        x -= fx; y -= fy;
                        if (!_sim.HitMask.HitTestWorldOnly(x, y)) break;
                    }
                    pts.Add((x, y));
                    return;
                }
            }
        }

        pts.Add((x, y));
    }

    // AS3: ProjectilesUpdater.as:182-286 — computes white aim square (_aim_mc) up to AIM_SQUARE_DISTANCE (8 steps × 2px = 16px)
    public (double X, double Y) CalculateAimSquare(double startX, double startY, double angleDeg, int coverObjectId, int maxSteps, Player owner)
    {
        double x = startX;
        double y = startY;
        double rad = angleDeg * (Math.PI / 180.0);
        double stepX = Math.Cos(rad) * 2.0;
        double stepY = Math.Sin(rad) * 2.0;

        bool IsBlockedAt(double px, double py)
        {
            var dyn = GetAimSolidAt(px, py);
            if (dyn != null && dyn.UserData?.IdNumber != coverObjectId)
                return true;
            if (HitAnyPlayer(px, py, owner.PlayerNr) != null || OutsideWorld(px, py))
                return true;
            if (_sim.HitMask.HitTestWorldOnly(px, py))
            {
                var stCover = _sim.HitMask.GetStaticCoverAt(px, py);
                if (stCover?.UserData?.IdNumber != coverObjectId)
                    return true;
            }
            return false;
        }

        if (IsBlockedAt(x, y))
            return (x, y);

        for (int step = 1; step <= maxSteps; step++)
        {
            x += stepX;
            y += stepY;
            if (IsBlockedAt(x, y))
            {
                double fineX = stepX * 0.1;
                double fineY = stepY * 0.1;
                for (int k = 0; k < 10; k++)
                {
                    x -= fineX;
                    y -= fineY;
                    if (!IsBlockedAt(x, y))
                        break;
                }
                return (x, y);
            }
        }

        return (x, y);
    }

    private B2Body? GetAimSolidAt(double x, double y)
    {
        var list = _sim.World.AimSolidList;
        for (int i = 0; i < list.Count; i++)
        {
            var body = list[i];
            if (body.IsDestroyed) continue;
            if (_sim.HitMask.PointInDynamicBody(body, x, y, pad: 0.25))
                return body;
        }
        return null;
    }

    public void Update(double gameSpeed)
    {
        UpdateBullets(gameSpeed);
        UpdateRockets(gameSpeed);
    }

    private void UpdateBullets(double gameSpeed)
    {
        double fallbackSpeed = gameSpeed < 1.0 ? gameSpeed * 0.5 : gameSpeed;

        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var proj = _projectiles[i];
            var owner = _sim.GetPlayer(proj.OwnerId);
            // AS3 ProjectileData.as:354-357 — bullet uses owner's BulletGameSpeed (0.9x worldSpeed for slowmo user vs 0.5x for others)
            proj.BulletGameSpeed = owner != null ? owner.BulletGameSpeed : fallbackSpeed;
            int liveCoverId = owner != null ? owner.State.CoverObjectId : proj.OwnerCoverObjectId;
            proj.PrevX = proj.PosX;
            proj.PrevY = proj.PosY;

            double travel = proj.Properties.Speed * proj.BulletGameSpeed;
            if (travel <= 0) continue;

            if (proj.BulletGameSpeed < 0.8)
            {
                _sim.EmitParticle("BULLET_TRACE_SLOMO", proj.PosX, proj.PosY, proj.DirectionX, proj.DirectionY);
            }

            // Step at <= 2 px increments to match AS3 ProjectilesUpdater.as:511-525 and prevent tunneling
            double stepSize = 2.0;
            int numSteps = Math.Max(1, (int)Math.Ceiling(travel / stepSize));
            double dx = (proj.DirectionX * travel) / numSteps;
            double dy = (proj.DirectionY * travel) / numSteps;

            bool destroy = false;
            bool showHitEffect = true;
            bool touchedAnyPlayer = false;

            for (int s = 0; s < numSteps; s++)
            {
                double segStartX = proj.PosX;
                double segStartY = proj.PosY;
                proj.PosX += dx;
                proj.PosY += dy;

                var dynBody = GetBulletSolidAt(proj.PosX, proj.PosY);
                bool hitDyn = dynBody != null && dynBody.UserData?.IdNumber != liveCoverId;
                if (hitDyn)
                {
                    var bd = dynBody!.UserData?.Payload as BodyData;
                    var mat = _sim.Content.GetMaterialOrDefault(dynBody.UserData?.MaterialType);

                    if (bd != null && bd.PlayerCoverLevel <= 0)
                    {
                        dynBody.ApplyImpulse(
                            new B2Vec2(proj.DirectionX * proj.Properties.ImpulseForce, proj.DirectionY * proj.Properties.ImpulseForce),
                            new B2Vec2(proj.PosX / B2Settings.PixelsPerMeter, proj.PosY / B2Settings.PixelsPerMeter));
                    }

                    _sim.EmitSound(mat.BulletHitSound, proj.PosX, proj.PosY);
                    if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "projectile", "projectile_hit", TelemetrySeverity.Info, proj.OwnerId, proj.PosX, proj.PosY,
                        new Dictionary<string, object?>
                        {
                            ["target"] = "object",
                            ["type"] = bd?.PremadeType ?? "OBJ",
                            ["material"] = mat.Type,
                            ["damage"] = proj.Properties.Damage
                        });

                    if (bd != null && !bd.Indestructible && bd.Strength <= proj.StrengthLeft)
                    {
                        // AS3 ProjectilesUpdater.as:544-550 — second impulse when breaking through object
                        if (bd.PlayerCoverLevel <= 0)
                        {
                            dynBody.ApplyImpulse(
                                new B2Vec2(proj.DirectionX * proj.Properties.ImpulseForce, proj.DirectionY * proj.Properties.ImpulseForce),
                                new B2Vec2(proj.PosX / B2Settings.PixelsPerMeter, proj.PosY / B2Settings.PixelsPerMeter));
                        }
                        proj.StrengthLeft -= bd.Strength;
                        bd.ForceDestruction();
                        if (proj.StrengthLeft <= 0) destroy = true;
                    }
                    else
                    {
                        bd?.ApplyBulletDamage(proj.Properties.Damage);
                        _sim.EmitEffect(mat.BulletHitEffect, proj.PosX, proj.PosY);
                        destroy = true;
                    }
                }

                if (!destroy)
                {
                    // AS3 ProjectilesUpdater.as:559-605, 686-689:
                    // Check ALL overlapping players even on break-through substeps so bullets never tunnel
                    // through a fighter standing inside/behind a shattered crate or glass pane!
                    bool hitNewPlayer = false;
                    var players = _sim.Players;
                    for (int pIdx = 0; pIdx < players.Count; pIdx++)
                    {
                        var victim = players[pIdx];
                        if (victim.State.IgnoreMe || victim.State.Gone) continue;
                        if (!victim.ContainsPoint(proj.PosX, proj.PosY)) continue;

                        touchedAnyPlayer = true;
                        if (proj.IsPlayerAvoided(victim.PlayerNr)) continue;

                        hitNewPlayer = true;
                        if (victim.BulletWillHit())
                        {
                            victim.BulletDamage(proj);
                            _sim.EmitSound("BULLET_HITFLESH", proj.PosX, proj.PosY);
                            if (!victim.State.Burned)
                            {
                                _sim.EmitEffect("BLOOD", proj.PosX, proj.PosY);
                                for (int b = 0; b < 3; b++)
                                    _sim.EmitParticle("PARTICLE_BLOOD", proj.PosX, proj.PosY,
                                        proj.DirectionX * (0.8 + _sim.Rng.NextDouble() * 0.6),
                                        proj.DirectionY + _sim.Rng.Range(-0.5, 0.3));
                            }
                            else
                            {
                                _sim.EmitEffect("PLAYER_BURNED_HITDEFAULT", proj.PosX, proj.PosY);
                            }
                            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "projectile", "projectile_hit", TelemetrySeverity.Info, proj.OwnerId, proj.PosX, proj.PosY,
                                new Dictionary<string, object?>
                                {
                                    ["target"] = "player",
                                    ["victimId"] = victim.PlayerNr,
                                    ["damage"] = proj.Properties.Damage,
                                    ["victimHpAfter"] = Math.Round(victim.State.Hp, 1)
                                });
                            destroy = true;
                            break;
                        }
                        else
                        {
                            proj.AddPlayerAvoided(victim.PlayerNr);
                        }
                    }

                    if (!hitDyn && !hitNewPlayer && !destroy)
                    {
                        if (_sim.HitMask.HitTestWorldOnly(proj.PosX, proj.PosY) || _sim.HitMask.HitTestCloud(proj.PosX, proj.PosY))
                        {
                            var cover = _sim.HitMask.GetStaticCoverAt(proj.PosX, proj.PosY);
                            bool isOwnCover = cover != null && cover.UserData?.IdNumber == liveCoverId;
                            if (!isOwnCover)
                            {
                                bool hitStaticWall = _sim.HitMask.HitTestWorldOnly(proj.PosX, proj.PosY);
                                if (hitStaticWall)
                                {
                                    // AS3 ProjectilesUpdater.as:619-662 — CollisionStatic ALWAYS destroys bullets immediately
                                    var stBody = _sim.HitMask.GetStaticBodyAt(proj.PosX, proj.PosY);
                                    var mat = _sim.Content.GetMaterialOrDefault(stBody?.UserData?.MaterialType ?? "GROUND");
                                    _sim.EmitSound(mat.BulletHitSound, proj.PosX, proj.PosY);
                                    _sim.EmitEffect(mat.BulletHitEffect, proj.PosX, proj.PosY);
                                    destroy = true;
                                }
                                else if (!proj.PenetratingCloud)
                                {
                                    // Static cloud allows pass-through while emitting one impact spark on entry
                                    var stBody = _sim.HitMask.GetStaticBodyAt(proj.PosX, proj.PosY);
                                    var mat = _sim.Content.GetMaterialOrDefault(stBody?.UserData?.MaterialType ?? "METAL");
                                    _sim.EmitSound(mat.BulletHitSound, proj.PosX, proj.PosY);
                                    _sim.EmitEffect(mat.BulletHitEffect, proj.PosX, proj.PosY);
                                    proj.PenetratingCloud = true;
                                }
                            }
                        }
                        else if (OutsideWorld(proj.PosX, proj.PosY))
                        {
                            destroy = true;
                            showHitEffect = false;
                        }
                        else if (proj.PenetratingCloud)
                        {
                            proj.PenetratingCloud = false;
                        }
                    }
                }

                if (destroy)
                {
                    if (showHitEffect) _sim.EmitEffect("BULLET_WHITE_SQUARE", proj.PosX, proj.PosY);
                    _projectiles.RemoveAt(i);
                    break;
                }
                else
                {
                    // Swept-segment tunnel sanity check against non-avoided alive players
                    VerifyNoPlayerTunnel(proj, segStartX, segStartY, proj.PosX, proj.PosY);
                }
            }

            if (!destroy && !touchedAnyPlayer)
            {
                proj.ResetPlayersAvoided();
            }
        }
    }

    private void UpdateRockets(double gameSpeed)
    {
        double fallbackSpeed = gameSpeed < 1.0 ? gameSpeed * 0.5 : gameSpeed;

        for (int i = _rockets.Count - 1; i >= 0; i--)
        {
            var r = _rockets[i];
            var owner = _sim.GetPlayer(r.OwnerId);
            r.BulletGameSpeed = owner != null ? owner.BulletGameSpeed : fallbackSpeed;
            int liveCoverId = owner != null ? owner.State.CoverObjectId : r.OwnerCoverObjectId;
            r.PrevX = r.PosX;
            r.PrevY = r.PosY;

            // AS3 ProjectilesUpdater.as:718-725 — wobble accumulates onto Angle (player steering also adds directly to r.Angle)
            r.Angle += (_sim.Rng.NextDouble() * 8 - 4) * gameSpeed;
            if (r.PlayerStuck != null)
            {
                r.PlayerStuck.State.RocketRideAngle = r.Angle;
            }

            double travel = r.Properties.Speed * r.BulletGameSpeed * (r.PlayerStuck != null ? 0.5 : 1.0);
            int numSteps = Math.Max(1, (int)Math.Ceiling(travel / 2.0));
            double dx = (r.DirectionX * travel) / numSteps;
            double dy = (r.DirectionY * travel) / numSteps;

            bool destroy = false;
            bool explode = false;
            bool touchedAnyPlayer = false;
            double prevX = r.PosX, prevY = r.PosY;

            for (int s = 0; s < numSteps; s++)
            {
                prevX = r.PosX;
                prevY = r.PosY;
                r.PosX += dx;
                r.PosY += dy;

                if (s % 2 == 0)
                {
                    _sim.EmitParticle("TRACE_BAZOOKA_ROCKET", r.PosX - r.DirectionX * 4, r.PosY - r.DirectionY * 4, r.DirectionX, r.DirectionY);
                    if (_sim.Rng.NextDouble() < 0.3)
                        _sim.EmitParticle("SMOKE_FIRE", r.PosX - r.DirectionX * 5, r.PosY - r.DirectionY * 5, 0, -0.3);
                }

                var dynBody = _sim.HitMask.GetDynamicHitBodyAt(r.PosX, r.PosY, _sim.World, includeCloud: false);
                if (dynBody != null && dynBody.UserData?.IdNumber != liveCoverId)
                {
                    var bd = dynBody.UserData?.Payload as BodyData;
                    dynBody.ApplyImpulse(
                        new B2Vec2(r.DirectionX * r.Properties.ImpulseForce, r.DirectionY * r.Properties.ImpulseForce),
                        new B2Vec2(r.PosX / B2Settings.PixelsPerMeter, r.PosY / B2Settings.PixelsPerMeter));
                    if (bd != null && !bd.Indestructible && bd.Strength <= r.StrengthLeft)
                    {
                        dynBody.ApplyImpulse(
                            new B2Vec2(r.DirectionX * r.Properties.ImpulseForce, r.DirectionY * r.Properties.ImpulseForce),
                            new B2Vec2(r.PosX / B2Settings.PixelsPerMeter, r.PosY / B2Settings.PixelsPerMeter));
                        bd.ForceDestruction();
                    }
                    else
                    {
                        bd?.ApplyBulletDamage(r.Properties.Damage);
                        destroy = true;
                        explode = true;
                    }
                }
                else if (_sim.HitMask.HitTestWorldOnly(r.PosX, r.PosY))
                {
                    var cover = _sim.HitMask.GetStaticCoverAt(r.PosX, r.PosY);
                    if (cover == null || cover.UserData?.IdNumber != liveCoverId)
                    {
                        destroy = true;
                        explode = true;
                    }
                }
                else
                {
                    bool hitNewPlayer = false;
                    var players = _sim.Players;
                    for (int pIdx = 0; pIdx < players.Count; pIdx++)
                    {
                        var victim = players[pIdx];
                        if (victim.State.IgnoreMe || victim.State.Gone) continue;
                        if (!victim.ContainsPoint(r.PosX, r.PosY)) continue;

                        touchedAnyPlayer = true;
                        if (r.IsPlayerAvoided(victim.PlayerNr)) continue;

                        hitNewPlayer = true;
                        if (victim.RocketWillHit())
                        {
                            if (victim.State.StuckToRocket)
                            {
                                // AS3 ProjectilesUpdater.as:803-823 — hitting another rocket rider explodes both (or transfers if empty)
                                var otherRocket = GetRocketById(victim.State.RocketRideProjectileId);
                                if (r.PlayerStuck != null)
                                {
                                    if (otherRocket != null) otherRocket.DoExplode = true;
                                    victim.GibPlayer();
                                    destroy = true;
                                    explode = true;
                                }
                                else if (otherRocket != null)
                                {
                                    otherRocket.DoExplode = true;
                                    destroy = true;
                                    explode = true;
                                }
                            }
                            else if (r.PlayerStuck != null)
                            {
                                victim.GibPlayer();
                                destroy = true;
                                explode = true;
                            }
                            else if (victim.State.Hp > 0)
                            {
                                r.ResetPlayersAvoided();
                                victim.StuckToRocket(r);
                                r.PlayerStuck = victim;
                                r.PosX = victim.MidPosX;
                                r.PosY = victim.MidPosY;
                                r.AddPlayerAvoided(victim.PlayerNr);
                            }
                            else
                            {
                                victim.GibPlayer();
                                destroy = true;
                                explode = true;
                            }
                            break;
                        }
                        else
                        {
                            r.AddPlayerAvoided(victim.PlayerNr);
                        }
                    }

                    if (!hitNewPlayer && !destroy && OutsideWorld(r.PosX, r.PosY))
                    {
                        destroy = true;
                    }
                }

                if (r.PlayerStuck != null)
                {
                    r.PlayerStuck.SetCoordinates(r.PosX, r.PosY, resetPrev: true);
                    r.PlayerStuck.State.RocketRideDirX = r.DirectionX;
                    r.PlayerStuck.State.RocketRideVelX = r.VelocityX;
                    if (r.PlayerStuck.State.RocketRideTimer > 150)
                    {
                        r.DoExplode = true;
                    }
                }

                if (destroy || r.DoExplode)
                {
                    if (r.PlayerStuck != null)
                    {
                        r.PlayerStuck.GibPlayer();
                        r.PlayerStuck = null;
                    }
                    if (explode || r.DoExplode)
                    {
                        _sim.EmitSound("ROCKET_EXPLOSION", r.PosX, r.PosY);
                        if (!_sim.Explosions.TriggerExplosionAt("BAZOOKA_ROCKET", prevX + dx, prevY + dy))
                            _sim.Explosions.TriggerExplosionAt("BAZOOKA_ROCKET", prevX - dx, prevY - dy);
                    }
                    _rockets.RemoveAt(i);
                    break;
                }
            }

            if (!destroy && !r.DoExplode && !touchedAnyPlayer && r.PlayerStuck == null)
            {
                r.ResetPlayersAvoided();
            }
        }
    }

    private B2Body? GetBulletSolidAt(double xPx, double yPx)
    {
        var list = _sim.World.BulletSolidList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.IsDestroyed) continue;
            if (_sim.HitMask.PointInDynamicBody(b, xPx, yPx, 0.25))
                return b;
        }
        return null;
    }

    private Player? HitAnyPlayer(double xPx, double yPx, int ignorePlayerId, Projectile? proj = null)
    {
        var players = _sim.Players;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p.PlayerNr == ignorePlayerId || p.State.IgnoreMe || p.State.Gone) continue;
            if (proj != null && proj.IsPlayerAvoided(p.PlayerNr)) continue;
            if (p.ContainsPoint(xPx, yPx)) return p;
        }
        return null;
    }

    private void VerifyNoPlayerTunnel(Projectile proj, double x0, double y0, double x1, double y1)
    {
        var players = _sim.Players;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p.State.IgnoreMe || p.State.Gone || proj.IsPlayerAvoided(p.PlayerNr)) continue;
            if (p.State.Diving || p.State.Falling || p.State.GrabbedByPlayer || p.State.StuckToRocket) continue;
            if (p.State.Knockdowned && p.Animation.CurrentFrame <= 8) continue;
            // Tight inner AABB check (shrunk by 2px so grazing edges don't false-positive)
            double minX = p.PosX - 2.0, maxX = p.PosX + 2.0;
            double minY = p.PosY - p.State.PlayerHeight + 2.0, maxY = p.PosY - 2.0;
            if (minY < maxY && SegmentIntersectsAABB(x0, y0, x1, y1, minX, minY, maxX, maxY))
            {
                _sim.Watchdog.ReportProjectileTunnel(_sim.Tick, proj.OwnerId, x1, y1,
                    $"Bullet {proj.Id} segment ({x0:F1},{y0:F1})->({x1:F1},{y1:F1}) crossed player {p.PlayerNr} AABB without hit",
                    _sim.Telemetry);
            }
        }
    }

    private static bool SegmentIntersectsAABB(double x0, double y0, double x1, double y1, double minX, double minY, double maxX, double maxY)
    {
        double dx = x1 - x0;
        double dy = y1 - y0;
        double tMin = 0.0, tMax = 1.0;

        if (!ClipAxis(dx, minX - x0, maxX - x0, ref tMin, ref tMax)) return false;
        if (!ClipAxis(dy, minY - y0, maxY - y0, ref tMin, ref tMax)) return false;
        return tMin <= tMax;
    }

    private static bool ClipAxis(double d, double minD, double maxD, ref double tMin, ref double tMax)
    {
        if (Math.Abs(d) < 1e-12) return minD <= 0 && maxD >= 0;
        double inv = 1.0 / d;
        double t1 = minD * inv;
        double t2 = maxD * inv;
        if (t1 > t2) (t1, t2) = (t2, t1);
        tMin = Math.Max(tMin, t1);
        tMax = Math.Min(tMax, t2);
        return tMin <= tMax;
    }

    private bool OutsideWorld(double x, double y)
    {
        var a = _sim.MapRuntime.Map.MapArea;
        return x < a.X || y < a.Y || x > a.X + a.Width || y > a.Y + a.Height;
    }
}
