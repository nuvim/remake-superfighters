using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Client.Rendering;

public sealed class RenderPlayerState
{
    public int PlayerId { get; set; }
    public string Name { get; set; } = "Fighter";
    public int CharacterIndex { get; set; } = 1;
    public string CharacterKey { get; set; } = "player_johnny";
    public int Team { get; set; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double MidPosY { get; set; }
    public int Facing { get; set; } = 1;
    public double Hp { get; set; } = 100;
    public double BarHp { get; set; } = 100;
    public double SprintEnergy { get; set; } = 100;
    public double PlayerHeight { get; set; } = 18;
    public double PlayerEdgeDistance { get; set; } = 4;
    public bool ShowHealthBar { get; set; }
    public bool IgnoreMe { get; set; }
    public bool Gone { get; set; }
    public bool CameraIgnoreMe { get; set; }
    public bool Burned { get; set; }
    public double BurnState { get; set; }
    public bool Aiming { get; set; }
    public double CurrentAimPitch { get; set; }
    public string Animation { get; set; } = "IDLE";
    public int AnimFrame { get; set; } = 1;
    public int WeaponFrameNr { get; set; } = 1;
    public double HelpRotation { get; set; }
    public double Alpha { get; set; } = 1.0;
    public string? RangeWeaponId { get; set; }
    public int RangeAmmo { get; set; }
    public string? MeleeWeaponId { get; set; }
    public string? ThrowableWeaponId { get; set; }
    public int ThrowableAmmo { get; set; }
    public string? PowerupWeaponId { get; set; }
    public bool LaserVisible { get; set; }
    public List<(double X, double Y)> LaserPoints { get; } = new();
    public int Kills { get; set; }
    public int Wins { get; set; }
}

public sealed class RenderBodyState
{
    public int Id { get; set; }
    public string PremadeType { get; set; } = string.Empty;
    public string SpriteFolder { get; set; } = string.Empty;
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double AngleRad { get; set; }
    public double WidthPx { get; set; }
    public double HeightPx { get; set; }
    public double Hp { get; set; }
    public int VisualFrame { get; set; } = 1;
    public bool OnFire { get; set; }
    public bool IsWeaponDrop { get; set; }
    public bool IsGlass { get; set; }
    public bool IsElevator { get; set; }
    public bool IsDebris { get; set; }
    public bool IsExplosive { get; set; }
    public bool DrawHitBox { get; set; }
}

public sealed class RenderProjectileState
{
    public int Id { get; set; }
    public bool IsRocket { get; set; }
    public double PrevX { get; set; }
    public double PrevY { get; set; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public double AngleDeg { get; set; }
}

public sealed class RenderFireState
{
    public double PosX { get; set; }
    public double PosY { get; set; }
    public bool IsFlamethrower { get; set; }
    public double Radius { get; set; }
}

public sealed class RenderRopeState
{
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
}

public sealed class VisualParticle
{
    public string Kind { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double Vx { get; set; }
    public double Vy { get; set; }
    public double Life { get; set; }
    public double MaxLife { get; set; }
    public double Size { get; set; } = 2.0;
}

/// <summary>
/// Unified frame state fed into FlashSpriteRenderer, CameraController, HudRenderer, and DebugOverlay.
/// Built from either a local GameSimulation (interpolated at 60-144 FPS) or a network WorldSnapshot.
/// </summary>
public sealed class RenderWorldState
{
    public MapDef Map { get; set; } = null!;
    public int Tick { get; set; }
    public int RoundNumber { get; set; } = 1;
    public int RoundsToWin { get; set; } = 5;
    public RoundPhase Phase { get; set; } = RoundPhase.Playing;
    public int CountdownTicks { get; set; }
    public int LastWinnerPlayerId { get; set; } = -1;
    public double Slowmo { get; set; } = 1.0;
    public double ShakeX { get; set; }
    public double ShakeY { get; set; }

    public List<RenderPlayerState> Players { get; } = new();
    public List<RenderBodyState> Bodies { get; } = new();
    public List<RenderProjectileState> Projectiles { get; } = new();
    public List<RenderFireState> Fires { get; } = new();
    public List<RenderRopeState> Ropes { get; } = new();
    public List<VisualParticle> Particles { get; } = new();

    private readonly Dictionary<int, (double X, double Y, double Angle)> _prevBodyTransforms = new();

    public void CapturePreviousBodies(GameSimulation sim)
    {
        _prevBodyTransforms.Clear();
        var list = sim.World.AllDynamicObjectList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.IsDestroyed || b.UserData == null) continue;
            var pos = b.GetPosition() * B2Settings.PixelsPerMeter;
            _prevBodyTransforms[b.UserData.IdNumber] = (pos.X, pos.Y, b.GetAngle());
        }
    }

    public void SyncFromSimulation(GameSimulation sim, double alpha)
    {
        alpha = Math.Clamp(alpha, 0.0, 1.0);
        Map = sim.MapRuntime.Map;
        Tick = sim.Tick;
        RoundNumber = sim.RoundNumber;
        RoundsToWin = sim.RoundsToWin;
        Phase = sim.Phase;
        CountdownTicks = sim.CountdownTicks;
        LastWinnerPlayerId = sim.LastWinnerPlayerId;
        Slowmo = sim.Slowmo.Slowmotion;
        ShakeX = sim.Shake.OffsetX;
        ShakeY = sim.Shake.OffsetY;

        Players.Clear();
        for (int i = 0; i < sim.Players.Count; i++)
        {
            var p = sim.Players[i];
            double ix = p.TeleportedThisTick ? p.PosX : Lerp(p.PrevPosX, p.PosX, alpha);
            double iy = p.TeleportedThisTick ? p.PosY : Lerp(p.PrevPosY, p.PosY, alpha);
            double dy = iy - p.PosY;

            var rp = new RenderPlayerState
            {
                PlayerId = p.PlayerNr,
                Name = p.Name,
                CharacterIndex = p.CharacterIndex,
                CharacterKey = p.CharacterKey,
                Team = p.State.Team,
                PosX = ix,
                PosY = iy,
                MidPosY = p.MidPosY + dy,
                Facing = p.Facing,
                Hp = p.State.Hp,
                BarHp = p.State.BarHp,
                SprintEnergy = p.State.SprintEnergy,
                PlayerHeight = p.State.PlayerHeight,
                PlayerEdgeDistance = p.State.PlayerEdgeDistance,
                ShowHealthBar = p.State.ShowHealthBar || p.State.Hp < 100,
                IgnoreMe = p.State.IgnoreMe,
                Gone = p.State.Gone,
                CameraIgnoreMe = p.State.CameraIgnoreMe,
                Burned = p.State.Burned,
                BurnState = p.State.BurnState,
                Aiming = p.State.Aiming,
                CurrentAimPitch = p.State.CurrentAimPitch,
                Animation = p.Animation.CurrentAnimation,
                AnimFrame = p.Animation.CurrentFrame,
                WeaponFrameNr = p.Animation.WeaponFrameNr,
                HelpRotation = p.Animation.HelpRotation,
                Alpha = p.Animation.Alpha,
                RangeWeaponId = p.State.CurrentRangeWeapon?.Id,
                RangeAmmo = p.State.CurrentRangeWeapon?.Ammo ?? 0,
                MeleeWeaponId = p.State.CurrentMeleeWeapon?.Id,
                ThrowableWeaponId = p.State.CurrentThrowableWeapon?.Id,
                ThrowableAmmo = p.State.CurrentThrowableWeapon?.Ammo ?? 0,
                PowerupWeaponId = p.State.CurrentPowerupWeapon?.Id,
                LaserVisible = p.LaserVisible,
                Kills = p.Kills,
                Wins = sim.WinsByPlayer.GetValueOrDefault(p.PlayerNr)
            };
            if (p.LaserVisible && p.LaserPoints.Count >= 2)
                rp.LaserPoints.AddRange(p.LaserPoints);
            Players.Add(rp);
        }

        Bodies.Clear();
        var dynList = sim.World.AllDynamicObjectList;
        for (int i = 0; i < dynList.Count; i++)
        {
            var b = dynList[i];
            if (b.IsDestroyed || b.UserData == null) continue;
            var pos = b.GetPosition() * B2Settings.PixelsPerMeter;
            double ang = b.GetAngle();
            double bx = pos.X, by = pos.Y, bang = ang;

            if (_prevBodyTransforms.TryGetValue(b.UserData.IdNumber, out var prev))
            {
                if (Math.Abs(pos.X - prev.X) < 40 && Math.Abs(pos.Y - prev.Y) < 40)
                {
                    bx = Lerp(prev.X, pos.X, alpha);
                    by = Lerp(prev.Y, pos.Y, alpha);
                    bang = LerpAngle(prev.Angle, ang, alpha);
                }
            }

            BodyData? bd = b.UserData.Payload as BodyData;
            if (bd == null && b.UserData.Payload is WeaponDropPayload wp)
                bd = wp.BodyData;

            Bodies.Add(new RenderBodyState
            {
                Id = b.UserData.IdNumber,
                PremadeType = bd?.PremadeType ?? "OBJ",
                SpriteFolder = bd?.SpriteFolder ?? string.Empty,
                PosX = bx,
                PosY = by,
                AngleRad = bang,
                WidthPx = b.UserData.WidthPx > 0 ? b.UserData.WidthPx : 14,
                HeightPx = b.UserData.HeightPx > 0 ? b.UserData.HeightPx : 14,
                Hp = bd?.Hp ?? 0,
                VisualFrame = bd?.VisualFrame ?? 1,
                OnFire = bd?.ObjectOnFire ?? false,
                IsWeaponDrop = bd?.IsWeaponDrop ?? b.UserData.IsWeapon,
                IsGlass = bd?.IsGlass ?? b.UserData.IsGlass,
                IsElevator = bd?.IsElevator ?? false,
                IsDebris = bd?.IsDebris ?? false,
                IsExplosive = bd?.IsExplosive ?? false,
                DrawHitBox = b.UserData.DrawHitBox
            });
        }

        Projectiles.Clear();
        foreach (var pr in sim.Projectiles.Projectiles)
        {
            Projectiles.Add(new RenderProjectileState
            {
                Id = pr.Id,
                IsRocket = false,
                PrevX = pr.PrevX,
                PrevY = pr.PrevY,
                PosX = Lerp(pr.PrevX, pr.PosX, alpha),
                PosY = Lerp(pr.PrevY, pr.PosY, alpha),
                AngleDeg = pr.Angle
            });
        }
        foreach (var rk in sim.Projectiles.Rockets)
        {
            Projectiles.Add(new RenderProjectileState
            {
                Id = rk.Id,
                IsRocket = true,
                PrevX = rk.PrevX,
                PrevY = rk.PrevY,
                PosX = Lerp(rk.PrevX, rk.PosX, alpha),
                PosY = Lerp(rk.PrevY, rk.PosY, alpha),
                AngleDeg = rk.Angle
            });
        }

        Fires.Clear();
        foreach (var fn in sim.Fires.Nodes)
        {
            Fires.Add(new RenderFireState
            {
                PosX = fn.PosX,
                PosY = fn.PosY,
                IsFlamethrower = fn.IsFlamethrower,
                Radius = fn.Radius
            });
        }

        Ropes.Clear();
        foreach (var rope in sim.MapRuntime.Ropes)
        {
            if (rope.Body1.IsDestroyed || rope.Body2.IsDestroyed) continue;
            var p1 = rope.Body1.GetWorldPoint(rope.LocalAnchor1) * B2Settings.PixelsPerMeter;
            var p2 = rope.Body2.GetWorldPoint(rope.LocalAnchor2) * B2Settings.PixelsPerMeter;
            Ropes.Add(new RenderRopeState { X1 = p1.X, Y1 = p1.Y, X2 = p2.X, Y2 = p2.Y });
        }
    }

    /// <summary>
    /// Populates interpolated render state from authoritative network WorldSnapshots (60-144 FPS over 24 Hz UDP).
    /// </summary>
    public void SyncFromSnapshot(MapDef map, WorldSnapshot? prev, WorldSnapshot curr, double alpha, GameContentRegistry content)
    {
        alpha = Math.Clamp(alpha, 0.0, 1.0);
        Map = map;
        Tick = curr.Tick;
        RoundNumber = curr.RoundNumber;
        RoundsToWin = curr.RoundsToWin;
        Phase = curr.Phase;
        CountdownTicks = curr.CountdownTicks;
        LastWinnerPlayerId = curr.LastWinnerPlayerId;
        Slowmo = curr.Slowmo;
        ShakeX = curr.ShakeX;
        ShakeY = curr.ShakeY;

        Players.Clear();
        for (int i = 0; i < curr.Players.Count; i++)
        {
            var cp = curr.Players[i];
            var pp = prev?.Players.FirstOrDefault(x => x.PlayerId == cp.PlayerId);
            bool teleported = (cp.Flags & SnapshotPlayerFlags.Teleported) != 0;
            double ix = (pp != null && !teleported && Math.Abs(cp.PosX - pp.PosX) < 35) ? Lerp(pp.PosX, cp.PosX, alpha) : cp.PosX;
            double iy = (pp != null && !teleported && Math.Abs(cp.PosY - pp.PosY) < 35) ? Lerp(pp.PosY, cp.PosY, alpha) : cp.PosY;
            double dy = iy - cp.PosY;

            string charKey = content.Characters.TryGetValue(cp.CharacterIndex, out var cd) ? cd.SpriteKey : "player_johnny";

            var rp = new RenderPlayerState
            {
                PlayerId = cp.PlayerId,
                Name = cp.Name,
                CharacterIndex = cp.CharacterIndex,
                CharacterKey = charKey,
                Team = cp.Team,
                PosX = ix,
                PosY = iy,
                MidPosY = cp.MidPosY + dy,
                Facing = (cp.Flags & SnapshotPlayerFlags.FacingRight) != 0 ? 1 : -1,
                Hp = cp.Hp,
                BarHp = cp.BarHp,
                SprintEnergy = cp.SprintEnergy,
                PlayerHeight = cp.PlayerHeight,
                PlayerEdgeDistance = 4.0,
                ShowHealthBar = (cp.Flags & SnapshotPlayerFlags.ShowHealthBar) != 0,
                IgnoreMe = (cp.Flags & SnapshotPlayerFlags.IgnoreMe) != 0,
                Gone = (cp.Flags & SnapshotPlayerFlags.Gone) != 0,
                CameraIgnoreMe = (cp.Flags & SnapshotPlayerFlags.CameraIgnoreMe) != 0,
                Burned = (cp.Flags & SnapshotPlayerFlags.Burned) != 0,
                BurnState = cp.BurnState,
                Aiming = (cp.Flags & SnapshotPlayerFlags.Aiming) != 0,
                CurrentAimPitch = cp.CurrentAimPitch,
                Animation = cp.Animation,
                AnimFrame = cp.AnimFrame,
                WeaponFrameNr = cp.WeaponFrameNr,
                HelpRotation = cp.HelpRotation,
                Alpha = cp.Alpha,
                RangeWeaponId = string.IsNullOrEmpty(cp.RangeWeaponId) ? null : cp.RangeWeaponId,
                RangeAmmo = cp.RangeAmmo,
                MeleeWeaponId = string.IsNullOrEmpty(cp.MeleeWeaponId) ? null : cp.MeleeWeaponId,
                ThrowableWeaponId = string.IsNullOrEmpty(cp.ThrowableWeaponId) ? null : cp.ThrowableWeaponId,
                ThrowableAmmo = cp.ThrowableAmmo,
                PowerupWeaponId = string.IsNullOrEmpty(cp.PowerupWeaponId) ? null : cp.PowerupWeaponId,
                LaserVisible = (cp.Flags & SnapshotPlayerFlags.LaserVisible) != 0,
                Kills = cp.Kills,
                Wins = cp.Wins
            };
            foreach (var lp in cp.LaserPoints)
                rp.LaserPoints.Add((lp.X, lp.Y));
            Players.Add(rp);
        }

        Bodies.Clear();
        Dictionary<int, SnapshotBody>? prevBodyMap = null;
        if (prev != null && prev.Bodies.Count > 0)
        {
            prevBodyMap = new Dictionary<int, SnapshotBody>(prev.Bodies.Count);
            for (int i = 0; i < prev.Bodies.Count; i++) prevBodyMap[prev.Bodies[i].Id] = prev.Bodies[i];
        }

        for (int i = 0; i < curr.Bodies.Count; i++)
        {
            var cb = curr.Bodies[i];
            double bx = cb.PosX, by = cb.PosY, bang = cb.AngleRad;
            if (prevBodyMap != null && prevBodyMap.TryGetValue(cb.Id, out var pb) &&
                Math.Abs(cb.PosX - pb.PosX) < 40 && Math.Abs(cb.PosY - pb.PosY) < 40)
            {
                bx = Lerp(pb.PosX, cb.PosX, alpha);
                by = Lerp(pb.PosY, cb.PosY, alpha);
                bang = LerpAngle(pb.AngleRad, cb.AngleRad, alpha);
            }

            string spriteFolder = cb.SpriteFolder;
            if (string.IsNullOrEmpty(spriteFolder))
            {
                if (cb.PremadeType.StartsWith("WEAPON_", StringComparison.OrdinalIgnoreCase) &&
                    content.Weapons.TryGetValue(cb.PremadeType["WEAPON_".Length..], out var wDef))
                {
                    spriteFolder = wDef.SpriteFolder;
                }
                else if (content.PremadeObjects.TryGetValue(cb.PremadeType, out var pDef))
                {
                    spriteFolder = pDef.SpriteFolder;
                }
                else if (cb.PremadeType == "GRENADE" && content.Weapons.TryGetValue("GRENADE", out var gDef))
                {
                    spriteFolder = gDef.SpriteFolder;
                }
                else if (cb.PremadeType == "MOLOTOV" && content.Weapons.TryGetValue("MOLOTOV", out var mDef))
                {
                    spriteFolder = mDef.SpriteFolder;
                }
            }

            Bodies.Add(new RenderBodyState
            {
                Id = cb.Id,
                PremadeType = cb.PremadeType,
                SpriteFolder = spriteFolder,
                PosX = bx,
                PosY = by,
                AngleRad = bang,
                WidthPx = cb.WidthPx,
                HeightPx = cb.HeightPx,
                VisualFrame = cb.VisualFrame,
                OnFire = (cb.Flags & SnapshotBodyFlags.OnFire) != 0,
                IsWeaponDrop = (cb.Flags & SnapshotBodyFlags.IsWeaponDrop) != 0,
                IsGlass = (cb.Flags & SnapshotBodyFlags.IsGlass) != 0,
                IsElevator = (cb.Flags & SnapshotBodyFlags.IsElevator) != 0,
                IsDebris = (cb.Flags & SnapshotBodyFlags.IsDebris) != 0,
                IsExplosive = (cb.Flags & SnapshotBodyFlags.IsExplosive) != 0,
                DrawHitBox = (cb.Flags & SnapshotBodyFlags.DrawHitBox) != 0
            });
        }

        Projectiles.Clear();
        foreach (var pr in curr.Projectiles)
        {
            Projectiles.Add(new RenderProjectileState
            {
                Id = pr.Id,
                IsRocket = pr.IsRocket,
                PrevX = pr.PrevX,
                PrevY = pr.PrevY,
                PosX = Lerp(pr.PrevX, pr.PosX, alpha),
                PosY = Lerp(pr.PrevY, pr.PosY, alpha),
                AngleDeg = pr.AngleDeg
            });
        }

        Fires.Clear();
        foreach (var f in curr.Fires)
        {
            Fires.Add(new RenderFireState
            {
                PosX = f.PosX,
                PosY = f.PosY,
                IsFlamethrower = f.IsFlamethrower,
                Radius = f.Radius
            });
        }

        Ropes.Clear();
        foreach (var r in curr.Ropes)
        {
            Ropes.Add(new RenderRopeState { X1 = r.X1, Y1 = r.Y1, X2 = r.X2, Y2 = r.Y2 });
        }
    }

    public void IngestSimEvents(IReadOnlyList<SimEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            switch (ev.Kind)
            {
                case SimEventKind.Explosion:
                    Particles.Add(new VisualParticle
                    {
                        Kind = "EXPLOSION_RING",
                        X = ev.X,
                        Y = ev.Y,
                        Life = 0.38,
                        MaxLife = 0.38,
                        Size = ev.Param1 > 0 ? ev.Param1 : 36
                    });
                    for (int k = 0; k < 14; k++)
                    {
                        double ang = k * (Math.PI * 2.0 / 14.0);
                        double spd = 35 + (k % 3) * 28;
                        Particles.Add(new VisualParticle
                        {
                            Kind = "FIRE_SPARK",
                            X = ev.X,
                            Y = ev.Y,
                            Vx = Math.Cos(ang) * spd,
                            Vy = Math.Sin(ang) * spd - 20,
                            Life = 0.35 + (k % 4) * 0.08,
                            MaxLife = 0.65,
                            Size = 3.5
                        });
                    }
                    break;

                case SimEventKind.Effect:
                    double dur = ev.Name.Contains("MUZZLE", StringComparison.OrdinalIgnoreCase) ? 0.09
                        : ev.Name.Contains("TRACE_", StringComparison.OrdinalIgnoreCase) ? 0.14
                        : ev.Name.Contains("BLOOD", StringComparison.OrdinalIgnoreCase) ? 0.35
                        : 0.22;
                    Particles.Add(new VisualParticle
                    {
                        Kind = ev.Name,
                        X = ev.X,
                        Y = ev.Y,
                        Vx = ev.VelX * 16,
                        Vy = ev.VelY * 16,
                        Life = dur,
                        MaxLife = dur,
                        Size = ev.Name.Contains("MUZZLE", StringComparison.OrdinalIgnoreCase) ? 5.5 : 3.5
                    });
                    break;

                case SimEventKind.Particle:
                    Particles.Add(new VisualParticle
                    {
                        Kind = ev.Name,
                        X = ev.X,
                        Y = ev.Y,
                        Vx = ev.VelX * 28,
                        Vy = ev.VelY * 28,
                        Life = 0.55,
                        MaxLife = 0.55,
                        Size = ev.Name.Contains("SHELL", StringComparison.OrdinalIgnoreCase) ? 2.0 : 2.8
                    });
                    break;

                case SimEventKind.BulletDeflected:
                    Particles.Add(new VisualParticle
                    {
                        Kind = "DEFLECT_SPARK",
                        X = ev.X,
                        Y = ev.Y,
                        Life = 0.2,
                        MaxLife = 0.2,
                        Size = 8.0
                    });
                    break;
            }
        }

        if (Particles.Count > 240)
            Particles.RemoveRange(0, Particles.Count - 240);
    }

    public void UpdateParticles(double dtSeconds)
    {
        for (int i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            p.Life -= dtSeconds;
            if (p.Life <= 0)
            {
                Particles.RemoveAt(i);
                continue;
            }
            p.X += p.Vx * dtSeconds;
            p.Y += p.Vy * dtSeconds;
            if (p.Kind.Contains("SHELL", StringComparison.OrdinalIgnoreCase) || p.Kind.Contains("BLOOD", StringComparison.OrdinalIgnoreCase))
            {
                p.Vy += 180.0 * dtSeconds;
            }
            else if (p.Kind.Contains("SMOKE", StringComparison.OrdinalIgnoreCase))
            {
                p.Vy -= 15.0 * dtSeconds;
            }
        }
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static double LerpAngle(double a, double b, double t)
    {
        double diff = ((b - a + Math.PI) % (Math.PI * 2)) - Math.PI;
        if (diff < -Math.PI) diff += Math.PI * 2;
        return a + diff * t;
    }
}
