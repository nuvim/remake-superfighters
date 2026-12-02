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
    public bool BloodVisible { get; set; }
    public bool FlashEffect { get; set; }
    public bool Aiming { get; set; }
    public double CurrentAimPitch { get; set; }
    public string Animation { get; set; } = "IDLE";
    public int AnimFrame { get; set; } = 1;
    public int WeaponFrameNr { get; set; } = 1;
    public double HelpRotation { get; set; }
    public double GrabRotation { get; set; }
    public bool GrabbedPlayer { get; set; }
    public bool GrabbedByPlayer { get; set; }
    public bool AimSquareVisible { get; set; }
    public double AimSquareX { get; set; }
    public double AimSquareY { get; set; }
    public double Alpha { get; set; } = 1.0;
    public string? RangeWeaponId { get; set; }
    public int RangeAmmo { get; set; }
    public string? MeleeWeaponId { get; set; }
    public string? ThrowableWeaponId { get; set; }
    public int ThrowableAmmo { get; set; }
    public string? PowerupWeaponId { get; set; }
    public int IndicationWeaponBodyId { get; set; }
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
    public double VisualAlpha { get; set; } = 1.0;
    public bool OnFire { get; set; }
    public bool IsWeaponDrop { get; set; }
    public bool IsGlass { get; set; }
    public bool IsElevator { get; set; }
    public bool IsDebris { get; set; }
    public bool IsExplosive { get; set; }
    public bool DrawHitBox { get; set; }
    public bool IsThrowable { get; set; }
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
    public int Id { get; set; }
    public double PosX { get; set; }
    public double PosY { get; set; }
    public bool IsFlamethrower { get; set; }
    public bool InAir { get; set; }
    public double Radius { get; set; }
    public int PlayerBurnRank { get; set; }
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
    public double AngleDeg { get; set; }
    public double AngularVelDeg { get; set; }
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public int VariantIndex { get; set; }
    public int StartFrame { get; set; } = 1;
    public double Gravity { get; set; }
    public double Age { get; set; }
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
    public double SlowmoBrightness { get; set; }
    public bool PortalFastSnapRequested { get; set; }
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
        SlowmoBrightness = sim.Slowmo.Brightness;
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
                BloodVisible = p.State.BloodVisible,
                FlashEffect = p.State.FlashEffectTimer > 0,
                Aiming = p.State.Aiming,
                CurrentAimPitch = p.State.CurrentAimPitch,
                Animation = p.Animation.CurrentAnimation,
                AnimFrame = p.Animation.CurrentFrame,
                WeaponFrameNr = p.Animation.WeaponFrameNr,
                HelpRotation = p.Animation.HelpRotation,
                GrabRotation = p.Animation.GrabRotation,
                GrabbedPlayer = p.State.GrabbedPlayer,
                GrabbedByPlayer = p.State.GrabbedByPlayer,
                AimSquareVisible = p.AimSquareVisible,
                AimSquareX = p.AimSquareX,
                AimSquareY = p.AimSquareY,
                Alpha = p.Animation.Alpha,
                RangeWeaponId = p.State.CurrentRangeWeapon?.Id,
                RangeAmmo = p.State.CurrentRangeWeapon?.Ammo ?? 0,
                MeleeWeaponId = p.State.CurrentMeleeWeapon?.Id,
                ThrowableWeaponId = p.State.CurrentThrowableWeapon?.Id,
                ThrowableAmmo = p.State.CurrentThrowableWeapon?.Ammo ?? 0,
                PowerupWeaponId = p.State.CurrentPowerupWeapon?.Id,
                IndicationWeaponBodyId = p.IndicationWeaponBodyId,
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
                VisualAlpha = bd?.VisualAlpha ?? 1.0,
                OnFire = bd?.ObjectOnFire ?? false,
                IsWeaponDrop = bd?.IsWeaponDrop ?? b.UserData.IsWeapon,
                IsGlass = bd?.IsGlass ?? b.UserData.IsGlass,
                IsElevator = bd?.IsElevator ?? false,
                IsDebris = bd?.IsDebris ?? false,
                IsExplosive = bd?.IsExplosive ?? false,
                DrawHitBox = b.UserData.DrawHitBox,
                IsThrowable = bd?.IsThrowable ?? false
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
                Id = fn.Id,
                PosX = fn.PosX,
                PosY = fn.PosY,
                IsFlamethrower = fn.IsFlamethrower,
                InAir = fn.InAir,
                Radius = fn.Radius,
                PlayerBurnRank = fn.PlayerBurnRank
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
        SlowmoBrightness = curr.SlowmoBrightness;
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
                BloodVisible = (cp.Flags & SnapshotPlayerFlags.BloodVisible) != 0,
                FlashEffect = (cp.Flags & SnapshotPlayerFlags.FlashEffect) != 0,
                Aiming = (cp.Flags & SnapshotPlayerFlags.Aiming) != 0,
                CurrentAimPitch = cp.CurrentAimPitch,
                Animation = cp.Animation,
                AnimFrame = cp.AnimFrame,
                WeaponFrameNr = cp.WeaponFrameNr,
                HelpRotation = cp.HelpRotation,
                GrabRotation = cp.GrabRotation,
                GrabbedPlayer = (cp.Flags & SnapshotPlayerFlags.GrabbedPlayer) != 0,
                GrabbedByPlayer = (cp.Flags & SnapshotPlayerFlags.GrabbedByPlayer) != 0,
                AimSquareVisible = (cp.Flags & SnapshotPlayerFlags.AimSquareVisible) != 0,
                AimSquareX = cp.AimSquareX,
                AimSquareY = cp.AimSquareY,
                Alpha = cp.Alpha,
                RangeWeaponId = string.IsNullOrEmpty(cp.RangeWeaponId) ? null : cp.RangeWeaponId,
                RangeAmmo = cp.RangeAmmo,
                MeleeWeaponId = string.IsNullOrEmpty(cp.MeleeWeaponId) ? null : cp.MeleeWeaponId,
                ThrowableWeaponId = string.IsNullOrEmpty(cp.ThrowableWeaponId) ? null : cp.ThrowableWeaponId,
                ThrowableAmmo = cp.ThrowableAmmo,
                PowerupWeaponId = string.IsNullOrEmpty(cp.PowerupWeaponId) ? null : cp.PowerupWeaponId,
                IndicationWeaponBodyId = cp.IndicationWeaponBodyId,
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
                VisualAlpha = cb.VisualAlpha,
                OnFire = (cb.Flags & SnapshotBodyFlags.OnFire) != 0,
                IsWeaponDrop = (cb.Flags & SnapshotBodyFlags.IsWeaponDrop) != 0,
                IsGlass = (cb.Flags & SnapshotBodyFlags.IsGlass) != 0,
                IsElevator = (cb.Flags & SnapshotBodyFlags.IsElevator) != 0,
                IsDebris = (cb.Flags & SnapshotBodyFlags.IsDebris) != 0,
                IsExplosive = (cb.Flags & SnapshotBodyFlags.IsExplosive) != 0,
                DrawHitBox = (cb.Flags & SnapshotBodyFlags.DrawHitBox) != 0,
                IsThrowable = (cb.Flags & SnapshotBodyFlags.IsThrowable) != 0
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
        for (int i = 0; i < curr.Fires.Count; i++)
        {
            var f = curr.Fires[i];
            Fires.Add(new RenderFireState
            {
                Id = Math.Abs((int)Math.Round(f.PosX * 3.0 + f.PosY * 7.0)) + i,
                PosX = f.PosX,
                PosY = f.PosY,
                IsFlamethrower = f.IsFlamethrower,
                Radius = f.Radius,
                PlayerBurnRank = f.PlayerBurnRank
            });
        }

        Ropes.Clear();
        foreach (var r in curr.Ropes)
        {
            Ropes.Add(new RenderRopeState { X1 = r.X1, Y1 = r.Y1, X2 = r.X2, Y2 = r.Y2 });
        }
    }

    private int _vfxSeq;

    public void IngestSimEvents(IReadOnlyList<SimEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            int seq = ++_vfxSeq;
            switch (ev.Kind)
            {
                case SimEventKind.Explosion:
                    // Exact 1:1 port of Code/Handler/Effects.as:268-290 (EXPLOSION_CENTRUM):
                    // 1 central explosion_circle starting at frame 3 + 6 radial explosion_circle clouds
                    // spaced every 60 deg (+-20 deg jitter), radius 12..19 px, starting at frames 1..3.
                    Particles.Add(new VisualParticle
                    {
                        Kind = "EXPLOSION_CENTRUM",
                        X = ev.X,
                        Y = ev.Y,
                        StartFrame = 3,
                        Life = 6.0 / 24.0,
                        MaxLife = 6.0 / 24.0,
                        Size = ev.Param1 > 0 ? ev.Param1 : 33.0
                    });
                    for (int deg = 0; deg < 360; deg += 60)
                    {
                        double h1 = Hash01(seq * 31 + deg);
                        double h2 = Hash01(seq * 57 + deg + 13);
                        double h3 = Hash01(seq * 97 + deg + 29);
                        double dist = 12.0 + h1 * 7.0;
                        double rad = (deg + h2 * 40.0 - 20.0) * (Math.PI / 180.0);
                        int sf = Math.Clamp((int)Math.Round(0.51 + h3 * 2.98), 1, 3);
                        double durExp = (9 - sf) / 24.0;
                        Particles.Add(new VisualParticle
                        {
                            Kind = "EXPLOSION_CIRCLE",
                            X = ev.X + Math.Cos(rad) * dist,
                            Y = ev.Y + Math.Sin(rad) * dist,
                            StartFrame = sf,
                            Life = durExp,
                            MaxLife = durExp,
                            Size = 24.0
                        });
                    }
                    // Inner fire flashes for flash-faithful detonation punch
                    for (int k = 0; k < 3; k++)
                    {
                        double rad = (k * 120.0 + Hash01(seq * 17 + k) * 50.0) * (Math.PI / 180.0);
                        double dist = 5.0 + Hash01(seq * 41 + k) * 8.0;
                        Particles.Add(new VisualParticle
                        {
                            Kind = "FIRE_CIRCLE",
                            X = ev.X + Math.Cos(rad) * dist,
                            Y = ev.Y + Math.Sin(rad) * dist,
                            StartFrame = 1,
                            Life = 6.0 / 24.0,
                            MaxLife = 6.0 / 24.0,
                            Size = 16.0
                        });
                    }
                    break;

                case SimEventKind.Effect:
                {
                    string upper = ev.Name.ToUpperInvariant();
                    if (upper.StartsWith("PICKUP_", StringComparison.Ordinal))
                    {
                        // AS3 Code/Particles/pickup_sign.as: drifts -0.5 px/tick (-12 px/s) for 24 ticks (1.0s)
                        Particles.Add(new VisualParticle
                        {
                            Kind = upper,
                            X = ev.X,
                            Y = ev.Y,
                            Vy = -12.0,
                            ScaleX = 0.75,
                            ScaleY = 0.75,
                            Life = 1.0,
                            MaxLife = 1.0
                        });
                        break;
                    }

                    double dur = upper.StartsWith("MUZZLE_FLASH_", StringComparison.Ordinal) ? (upper.Contains("RIFLE") ? 2.0 / 24.0 : upper.Contains("BAZOOKA") ? 4.0 / 24.0 : 3.0 / 24.0)
                        : upper.StartsWith("TRACE_", StringComparison.Ordinal) ? 3.0 / 24.0
                        : upper is "BULLET_IMPACT" or "BULLET_WHITE_SQUARE" or "DIVE_IMPACT" or "KICK_IMPACT" or "FIST_IMPACT" or "CRIT_HIT" or "GIB" ? 3.0 / 24.0
                        : upper == "PAPER_HIT" ? 12.0 / 24.0
                        : upper == "BLOOD" ? 0.32
                        : 0.18;

                    Particles.Add(new VisualParticle
                    {
                        Kind = upper,
                        X = ev.X,
                        Y = ev.Y,
                        Vx = ev.VelX * 16.0,
                        Vy = ev.VelY * 16.0,
                        AngleDeg = (upper == "BLOOD" || upper == "BULLET_HITMETAL") ? Hash01(seq * 13) * 360.0 : 0.0,
                        ScaleX = (upper == "PAPER_HIT" && (seq % 2) == 1) ? -1.0 : 1.0,
                        VariantIndex = seq,
                        Life = dur,
                        MaxLife = dur
                    });

                    // AS3 Effects.as:426-454 — firearm muzzle flashes also emit rising muzzle smoke puffs
                    if (upper.StartsWith("MUZZLE_FLASH_", StringComparison.Ordinal) && upper != "MUZZLE_FLASH_BAZOOKA")
                    {
                        int smokeCount = upper == "MUZZLE_FLASH_SHOTGUN" ? 3 : 2;
                        for (int s = 0; s < smokeCount; s++)
                        {
                            Particles.Add(new VisualParticle
                            {
                                Kind = "MUZZLE_WEAPON_SMOKE",
                                X = ev.X + (Hash01(seq * 19 + s) - 0.5) * 4.0,
                                Y = ev.Y + (Hash01(seq * 23 + s) - 0.5) * 3.0,
                                Vx = (Hash01(seq * 29 + s) - 0.5) * 14.0,
                                Vy = -10.0 - Hash01(seq * 37 + s) * 12.0,
                                Life = 0.28 + s * 0.06,
                                MaxLife = 0.40
                            });
                        }
                    }
                    break;
                }

                case SimEventKind.Particle:
                {
                    string upper = ev.Name.ToUpperInvariant();
                    // ExplosionSystem already fires SimEventKind.Explosion which spawns the full EXPLOSION_CENTRUM cluster
                    if (upper == "EXPLOSION_CENTRUM") break;

                    bool isShell = upper.StartsWith("EMPTY_SHELL_", StringComparison.Ordinal);
                    bool isBlood = upper.Contains("BLOOD", StringComparison.Ordinal);
                    bool isRocketTrace = upper == "TRACE_BAZOOKA_ROCKET";
                    bool isExplosionCircle = upper == "EXPLOSION_CIRCLE";

                    double dur = isExplosionCircle ? 7.0 / 24.0
                        : isRocketTrace ? 10.0 / 24.0
                        : upper == "BULLET_TRACE_SLOMO" ? 11.0 / 24.0
                        : isShell ? 0.65
                        : upper == "ELECTRIC_SPARK" ? 0.16
                        : 0.42;

                    Particles.Add(new VisualParticle
                    {
                        Kind = upper,
                        X = ev.X,
                        Y = ev.Y,
                        Vx = ev.VelX * 26.0,
                        Vy = ev.VelY * 26.0,
                        AngleDeg = upper == "BULLET_TRACE_SLOMO" ? ev.Param1 : (isShell ? Hash01(seq * 11) * 360.0 : 0.0),
                        AngularVelDeg = isShell ? (Hash01(seq * 43) - 0.5) * 720.0 : 0.0,
                        Gravity = (isShell || isBlood || upper == "SPARK") ? 190.0 : (upper.Contains("SMOKE") ? -18.0 : 0.0),
                        StartFrame = isExplosionCircle ? 2 : 1,
                        VariantIndex = seq,
                        Life = dur,
                        MaxLife = dur
                    });
                    break;
                }

                case SimEventKind.PortalTeleport:
                    PortalFastSnapRequested = true;
                    break;

                case SimEventKind.BulletDeflected:
                    Particles.Add(new VisualParticle
                    {
                        Kind = "DEFLECT_SPARK",
                        X = ev.X,
                        Y = ev.Y,
                        AngleDeg = Hash01(seq * 7) * 360.0,
                        VariantIndex = seq,
                        Life = 0.18,
                        MaxLife = 0.18
                    });
                    break;
            }
        }

        if (Particles.Count > 260)
            Particles.RemoveRange(0, Particles.Count - 260);
    }

    public void UpdateParticles(double dtSeconds)
    {
        for (int i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            p.Age += dtSeconds;
            p.Life -= dtSeconds;
            if (p.Life <= 0)
            {
                Particles.RemoveAt(i);
                continue;
            }
            p.X += p.Vx * dtSeconds;
            p.Y += p.Vy * dtSeconds;
            p.AngleDeg += p.AngularVelDeg * dtSeconds;
            p.Vy += p.Gravity * dtSeconds;
        }
    }

    private static double Hash01(int seed)
    {
        uint x = (uint)seed;
        x ^= x >> 16;
        x *= 0x7feb352du;
        x ^= x >> 15;
        x *= 0x846ca68bu;
        x ^= x >> 16;
        return (x & 0xFFFFFF) / (double)0x1000000;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static double LerpAngle(double a, double b, double t)
    {
        double diff = ((b - a + Math.PI) % (Math.PI * 2)) - Math.PI;
        if (diff < -Math.PI) diff += Math.PI * 2;
        return a + diff * t;
    }
}
