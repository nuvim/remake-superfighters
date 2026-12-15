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
    public bool Diving { get; set; }
    public bool StuckToRocket { get; set; }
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
    public bool IsCircle { get; set; }
    public double RadiusPx { get; set; }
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

    public void Reset()
    {
        Kind = string.Empty;
        X = 0;
        Y = 0;
        Vx = 0;
        Vy = 0;
        AngleDeg = 0;
        AngularVelDeg = 0;
        ScaleX = 1.0;
        ScaleY = 1.0;
        VariantIndex = 0;
        StartFrame = 1;
        Gravity = 0;
        Age = 0;
        Life = 0;
        MaxLife = 0;
        Size = 2.0;
    }
}

/// <summary>
/// Unified frame state fed into FlashSpriteRenderer, CameraController, HudRenderer, and DebugOverlay.
/// Uses pooled state instances so 60-144 FPS rendering allocates zero objects per frame after warmup.
/// </summary>
public sealed class RenderWorldState
{
    private const int MaxActiveParticles = 260;
    private const int MaxParticlePoolSize = 320;

    public MapDef Map { get; set; } = null!;
    public int Tick { get; set; }
    public int RoundNumber { get; set; } = 1;
    public int RoundsToWin { get; set; } = 5;
    public RoundPhase Phase { get; set; } = RoundPhase.Playing;
    public int CountdownTicks { get; set; }
    public int LastWinnerPlayerId { get; set; } = -1;
    public int LastWinnerTeam { get; set; } = -1;
    public double Slowmo { get; set; } = 1.0;
    public double SlowmoBrightness { get; set; }
    public bool PortalFastSnapRequested { get; set; }
    public double ShakeX { get; set; }
    public double ShakeY { get; set; }

    public List<RenderPlayerState> Players { get; } = new(8);
    public List<RenderBodyState> Bodies { get; } = new(128);
    public List<RenderProjectileState> Projectiles { get; } = new(32);
    public List<RenderFireState> Fires { get; } = new(64);
    public List<RenderRopeState> Ropes { get; } = new(16);
    public List<VisualParticle> Particles { get; } = new(MaxActiveParticles);
    public HashSet<string> ActivatedButtons { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<RenderPlayerState> _playerPool = new(8);
    private readonly List<RenderBodyState> _bodyPool = new(128);
    private readonly List<RenderProjectileState> _projPool = new(32);
    private readonly List<RenderFireState> _firePool = new(64);
    private readonly List<RenderRopeState> _ropePool = new(16);
    private readonly Stack<VisualParticle> _particlePool = new(MaxActiveParticles);

    private readonly Dictionary<int, (double X, double Y, double Angle)> _prevBodyTransforms = new(128);
    private readonly Dictionary<int, SnapshotBody> _prevBodyMap = new(128);
    private readonly Dictionary<int, SnapshotPlayer> _prevPlayerMap = new(8);
    private readonly Dictionary<string, string> _spriteFolderCache = new(StringComparer.OrdinalIgnoreCase);
    private GameContentRegistry? _cachedContent;
    private int _vfxSeq;

    private RenderPlayerState RentPlayer(int index)
    {
        while (_playerPool.Count <= index)
            _playerPool.Add(new RenderPlayerState());
        var rp = _playerPool[index];
        rp.LaserPoints.Clear();
        return rp;
    }

    private RenderBodyState RentBody(int index)
    {
        while (_bodyPool.Count <= index)
            _bodyPool.Add(new RenderBodyState());
        return _bodyPool[index];
    }

    private RenderProjectileState RentProjectile(int index)
    {
        while (_projPool.Count <= index)
            _projPool.Add(new RenderProjectileState());
        return _projPool[index];
    }

    private RenderFireState RentFire(int index)
    {
        while (_firePool.Count <= index)
            _firePool.Add(new RenderFireState());
        return _firePool[index];
    }

    private RenderRopeState RentRope(int index)
    {
        while (_ropePool.Count <= index)
            _ropePool.Add(new RenderRopeState());
        return _ropePool[index];
    }

    private VisualParticle SpawnParticle()
    {
        VisualParticle vp;
        if (_particlePool.Count > 0)
        {
            vp = _particlePool.Pop();
            vp.Reset();
        }
        else
        {
            vp = new VisualParticle();
        }
        Particles.Add(vp);
        return vp;
    }

    private void ReturnParticle(VisualParticle vp)
    {
        if (_particlePool.Count < MaxParticlePoolSize)
            _particlePool.Push(vp);
    }

    public void ClearParticles()
    {
        for (int i = 0; i < Particles.Count; i++)
            ReturnParticle(Particles[i]);
        Particles.Clear();
        ActivatedButtons.Clear();
    }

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
        LastWinnerTeam = sim.LastWinnerTeam;
        Slowmo = sim.Slowmo.Slowmotion;
        SlowmoBrightness = sim.Slowmo.Brightness;
        ShakeX = sim.Shake.OffsetX;
        ShakeY = sim.Shake.OffsetY;

        Players.Clear();
        var simPlayers = sim.Players;
        for (int i = 0; i < simPlayers.Count; i++)
        {
            var p = simPlayers[i];
            double ix = p.TeleportedThisTick ? p.PosX : Lerp(p.PrevPosX, p.PosX, alpha);
            double iy = p.TeleportedThisTick ? p.PosY : Lerp(p.PrevPosY, p.PosY, alpha);
            double dy = iy - p.PosY;

            var rp = RentPlayer(i);
            rp.PlayerId = p.PlayerNr;
            rp.Name = p.Name;
            rp.CharacterIndex = p.CharacterIndex;
            rp.CharacterKey = p.CharacterKey;
            rp.Team = p.State.Team;
            rp.PosX = ix;
            rp.PosY = iy;
            rp.MidPosY = p.MidPosY + dy;
            rp.Facing = p.Facing;
            rp.Hp = p.State.Hp;
            rp.BarHp = p.State.BarHp;
            rp.SprintEnergy = p.State.SprintEnergy;
            rp.PlayerHeight = p.State.PlayerHeight;
            rp.PlayerEdgeDistance = p.State.PlayerEdgeDistance;
            rp.ShowHealthBar = p.State.ShowHealthBar;
            rp.Diving = p.State.Diving;
            rp.StuckToRocket = p.State.StuckToRocket;
            rp.IgnoreMe = p.State.IgnoreMe;
            rp.Gone = p.State.Gone;
            rp.CameraIgnoreMe = p.State.CameraIgnoreMe;
            rp.Burned = p.State.Burned;
            rp.BurnState = p.State.BurnState;
            rp.BloodVisible = p.State.BloodVisible;
            rp.FlashEffect = p.State.FlashEffectTimer > 0;
            rp.Aiming = p.State.Aiming;
            rp.CurrentAimPitch = p.State.CurrentAimPitch;
            rp.Animation = p.Animation.CurrentAnimation;
            rp.AnimFrame = p.Animation.CurrentFrame;
            rp.WeaponFrameNr = p.Animation.WeaponFrameNr;
            rp.HelpRotation = p.Animation.HelpRotation;
            rp.GrabRotation = p.Animation.GrabRotation;
            rp.GrabbedPlayer = p.State.GrabbedPlayer;
            rp.GrabbedByPlayer = p.State.GrabbedByPlayer;
            rp.AimSquareVisible = p.AimSquareVisible;
            rp.AimSquareX = p.AimSquareX;
            rp.AimSquareY = p.AimSquareY;
            rp.Alpha = p.Animation.Alpha;
            rp.RangeWeaponId = p.State.CurrentRangeWeapon?.Id;
            rp.RangeAmmo = p.State.CurrentRangeWeapon?.Ammo ?? 0;
            rp.MeleeWeaponId = p.State.CurrentMeleeWeapon?.Id;
            rp.ThrowableWeaponId = p.State.CurrentThrowableWeapon?.Id;
            rp.ThrowableAmmo = p.State.CurrentThrowableWeapon?.Ammo ?? 0;
            rp.PowerupWeaponId = p.State.CurrentPowerupWeapon?.Id;
            rp.IndicationWeaponBodyId = p.IndicationWeaponBodyId;
            rp.LaserVisible = p.LaserVisible;
            rp.Kills = p.Kills;
            rp.Wins = sim.WinsByPlayer.TryGetValue(p.PlayerNr, out int w) ? w : 0;

            if (p.LaserVisible && p.LaserPoints.Count >= 2)
            {
                var lpts = p.LaserPoints;
                for (int l = 0; l < lpts.Count; l++)
                    rp.LaserPoints.Add(lpts[l]);
            }
            Players.Add(rp);
        }

        Bodies.Clear();
        var dynList = sim.World.AllDynamicObjectList;
        int bodyIdx = 0;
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

            var rb = RentBody(bodyIdx++);
            rb.Id = b.UserData.IdNumber;
            rb.PremadeType = bd?.PremadeType ?? "OBJ";
            rb.SpriteFolder = bd?.SpriteFolder ?? string.Empty;
            rb.PosX = bx;
            rb.PosY = by;
            rb.AngleRad = bang;
            rb.WidthPx = b.UserData.WidthPx > 0 ? b.UserData.WidthPx : 14;
            rb.HeightPx = b.UserData.HeightPx > 0 ? b.UserData.HeightPx : 14;
            rb.IsCircle = b.UserData.IsCircle;
            rb.RadiusPx = b.UserData.RadiusPx;
            rb.Hp = bd?.Hp ?? 0;
            rb.VisualFrame = bd?.VisualFrame ?? 1;
            rb.VisualAlpha = bd?.VisualAlpha ?? 1.0;
            rb.OnFire = bd?.ObjectOnFire ?? false;
            rb.IsWeaponDrop = bd?.IsWeaponDrop ?? b.UserData.IsWeapon;
            rb.IsGlass = bd?.IsGlass ?? b.UserData.IsGlass;
            rb.IsElevator = bd?.IsElevator ?? false;
            rb.IsDebris = bd?.IsDebris ?? false;
            rb.IsExplosive = bd?.IsExplosive ?? false;
            rb.DrawHitBox = b.UserData.DrawHitBox;
            rb.IsThrowable = bd?.IsThrowable ?? false;
            Bodies.Add(rb);
        }

        Projectiles.Clear();
        int projIdx = 0;
        var simProj = sim.Projectiles.Projectiles;
        for (int i = 0; i < simProj.Count; i++)
        {
            var pr = simProj[i];
            var rpr = RentProjectile(projIdx++);
            rpr.Id = pr.Id;
            rpr.IsRocket = false;
            rpr.PrevX = pr.PrevX;
            rpr.PrevY = pr.PrevY;
            rpr.PosX = Lerp(pr.PrevX, pr.PosX, alpha);
            rpr.PosY = Lerp(pr.PrevY, pr.PosY, alpha);
            rpr.AngleDeg = pr.Angle;
            Projectiles.Add(rpr);
        }
        var simRockets = sim.Projectiles.Rockets;
        for (int i = 0; i < simRockets.Count; i++)
        {
            var rk = simRockets[i];
            var rrk = RentProjectile(projIdx++);
            rrk.Id = rk.Id;
            rrk.IsRocket = true;
            rrk.PrevX = rk.PrevX;
            rrk.PrevY = rk.PrevY;
            rrk.PosX = Lerp(rk.PrevX, rk.PosX, alpha);
            rrk.PosY = Lerp(rk.PrevY, rk.PosY, alpha);
            rrk.AngleDeg = rk.Angle;
            Projectiles.Add(rrk);
        }

        Fires.Clear();
        var simFires = sim.Fires.Nodes;
        for (int i = 0; i < simFires.Count; i++)
        {
            var fn = simFires[i];
            var rf = RentFire(i);
            rf.Id = fn.Id;
            rf.PosX = fn.PosX;
            rf.PosY = fn.PosY;
            rf.IsFlamethrower = fn.IsFlamethrower;
            rf.InAir = fn.InAir;
            rf.Radius = fn.Radius;
            rf.PlayerBurnRank = fn.PlayerBurnRank;
            Fires.Add(rf);
        }

        Ropes.Clear();
        var simRopes = sim.MapRuntime.Ropes;
        int ropeIdx = 0;
        for (int i = 0; i < simRopes.Count; i++)
        {
            var rope = simRopes[i];
            if (rope.Body1.IsDestroyed || rope.Body2.IsDestroyed) continue;
            var p1 = rope.Body1.GetWorldPoint(rope.LocalAnchor1) * B2Settings.PixelsPerMeter;
            var p2 = rope.Body2.GetWorldPoint(rope.LocalAnchor2) * B2Settings.PixelsPerMeter;
            var rr = RentRope(ropeIdx++);
            rr.X1 = p1.X;
            rr.Y1 = p1.Y;
            rr.X2 = p2.X;
            rr.Y2 = p2.Y;
            Ropes.Add(rr);
        }

        ActivatedButtons.Clear();
        var simButtons = sim.MapRuntime.Buttons;
        for (int i = 0; i < simButtons.Count; i++)
        {
            if (!simButtons[i].Enabled)
                ActivatedButtons.Add(simButtons[i].Id);
        }
    }

    /// <summary>
    /// Populates interpolated render state from authoritative network WorldSnapshots (60-144 FPS over 24 Hz UDP).
    /// </summary>
    public void SyncFromSnapshot(MapDef map, WorldSnapshot? prev, WorldSnapshot curr, double alpha, GameContentRegistry content)
    {
        if (!ReferenceEquals(_cachedContent, content))
        {
            _cachedContent = content;
            _spriteFolderCache.Clear();
        }

        alpha = Math.Clamp(alpha, 0.0, 1.0);
        if (!ReferenceEquals(Map, map) || RoundNumber != curr.RoundNumber)
            ActivatedButtons.Clear();
        Map = map;
        Tick = curr.Tick;
        RoundNumber = curr.RoundNumber;
        RoundsToWin = curr.RoundsToWin;
        Phase = curr.Phase;
        CountdownTicks = curr.CountdownTicks;
        LastWinnerPlayerId = curr.LastWinnerPlayerId;
        LastWinnerTeam = curr.LastWinnerTeam;
        Slowmo = curr.Slowmo;
        SlowmoBrightness = curr.SlowmoBrightness;
        ShakeX = curr.ShakeX;
        ShakeY = curr.ShakeY;

        _prevPlayerMap.Clear();
        if (prev != null)
        {
            for (int i = 0; i < prev.Players.Count; i++)
                _prevPlayerMap[prev.Players[i].PlayerId] = prev.Players[i];
        }

        Players.Clear();
        for (int i = 0; i < curr.Players.Count; i++)
        {
            var cp = curr.Players[i];
            _prevPlayerMap.TryGetValue(cp.PlayerId, out var pp);
            bool teleported = (cp.Flags & SnapshotPlayerFlags.Teleported) != 0;
            double ix = (pp != null && !teleported && Math.Abs(cp.PosX - pp.PosX) < 35) ? Lerp(pp.PosX, cp.PosX, alpha) : cp.PosX;
            double iy = (pp != null && !teleported && Math.Abs(cp.PosY - pp.PosY) < 35) ? Lerp(pp.PosY, cp.PosY, alpha) : cp.PosY;
            double dy = iy - cp.PosY;

            string charKey = content.Characters.TryGetValue(cp.CharacterIndex, out var cd) ? cd.SpriteKey : "player_johnny";

            var rp = RentPlayer(i);
            rp.PlayerId = cp.PlayerId;
            rp.Name = cp.Name;
            rp.CharacterIndex = cp.CharacterIndex;
            rp.CharacterKey = charKey;
            rp.Team = cp.Team;
            rp.PosX = ix;
            rp.PosY = iy;
            rp.MidPosY = cp.MidPosY + dy;
            rp.Facing = (cp.Flags & SnapshotPlayerFlags.FacingRight) != 0 ? 1 : -1;
            rp.Hp = cp.Hp;
            rp.BarHp = cp.BarHp;
            rp.SprintEnergy = cp.SprintEnergy;
            rp.PlayerHeight = cp.PlayerHeight;
            rp.PlayerEdgeDistance = 4.0;
            rp.ShowHealthBar = (cp.Flags & SnapshotPlayerFlags.ShowHealthBar) != 0;
            rp.Diving = string.Equals(cp.Animation, "DIVE", StringComparison.OrdinalIgnoreCase);
            rp.StuckToRocket = false;
            rp.IgnoreMe = (cp.Flags & SnapshotPlayerFlags.IgnoreMe) != 0;
            rp.Gone = (cp.Flags & SnapshotPlayerFlags.Gone) != 0;
            rp.CameraIgnoreMe = (cp.Flags & SnapshotPlayerFlags.CameraIgnoreMe) != 0;
            rp.Burned = (cp.Flags & SnapshotPlayerFlags.Burned) != 0;
            rp.BurnState = cp.BurnState;
            rp.BloodVisible = (cp.Flags & SnapshotPlayerFlags.BloodVisible) != 0;
            rp.FlashEffect = (cp.Flags & SnapshotPlayerFlags.FlashEffect) != 0;
            rp.Aiming = (cp.Flags & SnapshotPlayerFlags.Aiming) != 0;
            rp.CurrentAimPitch = cp.CurrentAimPitch;
            rp.Animation = cp.Animation;
            rp.AnimFrame = cp.AnimFrame;
            rp.WeaponFrameNr = cp.WeaponFrameNr;
            rp.HelpRotation = cp.HelpRotation;
            rp.GrabRotation = cp.GrabRotation;
            rp.GrabbedPlayer = (cp.Flags & SnapshotPlayerFlags.GrabbedPlayer) != 0;
            rp.GrabbedByPlayer = (cp.Flags & SnapshotPlayerFlags.GrabbedByPlayer) != 0;
            rp.AimSquareVisible = (cp.Flags & SnapshotPlayerFlags.AimSquareVisible) != 0;
            rp.AimSquareX = cp.AimSquareX;
            rp.AimSquareY = cp.AimSquareY;
            rp.Alpha = cp.Alpha;
            rp.RangeWeaponId = string.IsNullOrEmpty(cp.RangeWeaponId) ? null : cp.RangeWeaponId;
            rp.RangeAmmo = cp.RangeAmmo;
            rp.MeleeWeaponId = string.IsNullOrEmpty(cp.MeleeWeaponId) ? null : cp.MeleeWeaponId;
            rp.ThrowableWeaponId = string.IsNullOrEmpty(cp.ThrowableWeaponId) ? null : cp.ThrowableWeaponId;
            rp.ThrowableAmmo = cp.ThrowableAmmo;
            rp.PowerupWeaponId = string.IsNullOrEmpty(cp.PowerupWeaponId) ? null : cp.PowerupWeaponId;
            rp.IndicationWeaponBodyId = cp.IndicationWeaponBodyId;
            rp.LaserVisible = (cp.Flags & SnapshotPlayerFlags.LaserVisible) != 0;
            rp.Kills = cp.Kills;
            rp.Wins = cp.Wins;

            for (int l = 0; l < cp.LaserPoints.Count; l++)
            {
                var lp = cp.LaserPoints[l];
                rp.LaserPoints.Add((lp.X, lp.Y));
            }
            Players.Add(rp);
        }

        _prevBodyMap.Clear();
        if (prev != null && prev.Bodies.Count > 0)
        {
            for (int i = 0; i < prev.Bodies.Count; i++)
                _prevBodyMap[prev.Bodies[i].Id] = prev.Bodies[i];
        }

        Bodies.Clear();
        bool hasPrevBodies = _prevBodyMap.Count > 0;
        for (int i = 0; i < curr.Bodies.Count; i++)
        {
            var cb = curr.Bodies[i];
            double bx = cb.PosX, by = cb.PosY, bang = cb.AngleRad;
            if (hasPrevBodies && _prevBodyMap.TryGetValue(cb.Id, out var pb) &&
                Math.Abs(cb.PosX - pb.PosX) < 40 && Math.Abs(cb.PosY - pb.PosY) < 40)
            {
                bx = Lerp(pb.PosX, cb.PosX, alpha);
                by = Lerp(pb.PosY, cb.PosY, alpha);
                bang = LerpAngle(pb.AngleRad, cb.AngleRad, alpha);
            }

            string spriteFolder = cb.SpriteFolder;
            if (string.IsNullOrEmpty(spriteFolder) && !string.IsNullOrEmpty(cb.PremadeType))
                spriteFolder = ResolvePremadeSpriteFolder(cb.PremadeType, content);

            var rb = RentBody(i);
            rb.Id = cb.Id;
            rb.PremadeType = cb.PremadeType;
            rb.SpriteFolder = spriteFolder;
            rb.PosX = bx;
            rb.PosY = by;
            rb.AngleRad = bang;
            rb.WidthPx = cb.WidthPx;
            rb.HeightPx = cb.HeightPx;
            if (content.PremadeObjects.TryGetValue(cb.PremadeType, out var premDef) &&
                string.Equals(premDef.ShapeKind, "Circle", StringComparison.OrdinalIgnoreCase))
            {
                rb.IsCircle = true;
                rb.RadiusPx = Math.Max(2.0, premDef.Radius) + 0.5;
            }
            else
            {
                rb.IsCircle = false;
                rb.RadiusPx = 0;
            }
            rb.Hp = 0;
            rb.VisualFrame = cb.VisualFrame;
            rb.VisualAlpha = cb.VisualAlpha;
            rb.OnFire = (cb.Flags & SnapshotBodyFlags.OnFire) != 0;
            rb.IsWeaponDrop = (cb.Flags & SnapshotBodyFlags.IsWeaponDrop) != 0;
            rb.IsGlass = (cb.Flags & SnapshotBodyFlags.IsGlass) != 0;
            rb.IsElevator = (cb.Flags & SnapshotBodyFlags.IsElevator) != 0;
            rb.IsDebris = (cb.Flags & SnapshotBodyFlags.IsDebris) != 0;
            rb.IsExplosive = (cb.Flags & SnapshotBodyFlags.IsExplosive) != 0;
            rb.DrawHitBox = (cb.Flags & SnapshotBodyFlags.DrawHitBox) != 0;
            rb.IsThrowable = (cb.Flags & SnapshotBodyFlags.IsThrowable) != 0;
            Bodies.Add(rb);
        }

        Projectiles.Clear();
        for (int i = 0; i < curr.Projectiles.Count; i++)
        {
            var pr = curr.Projectiles[i];
            var rpr = RentProjectile(i);
            rpr.Id = pr.Id;
            rpr.IsRocket = pr.IsRocket;
            rpr.PrevX = pr.PrevX;
            rpr.PrevY = pr.PrevY;
            rpr.PosX = Lerp(pr.PrevX, pr.PosX, alpha);
            rpr.PosY = Lerp(pr.PrevY, pr.PosY, alpha);
            rpr.AngleDeg = pr.AngleDeg;
            Projectiles.Add(rpr);
        }

        Fires.Clear();
        for (int i = 0; i < curr.Fires.Count; i++)
        {
            var f = curr.Fires[i];
            var rf = RentFire(i);
            rf.Id = f.Id != 0 ? f.Id : Math.Abs((int)Math.Round(f.PosX * 3.0 + f.PosY * 7.0)) + i;
            rf.PosX = f.PosX;
            rf.PosY = f.PosY;
            rf.IsFlamethrower = f.IsFlamethrower;
            rf.InAir = f.InAir;
            rf.Radius = f.Radius;
            rf.PlayerBurnRank = f.PlayerBurnRank;
            Fires.Add(rf);
        }

        Ropes.Clear();
        for (int i = 0; i < curr.Ropes.Count; i++)
        {
            var r = curr.Ropes[i];
            var rr = RentRope(i);
            rr.X1 = r.X1;
            rr.Y1 = r.Y1;
            rr.X2 = r.X2;
            rr.Y2 = r.Y2;
            Ropes.Add(rr);
        }
    }

    private string ResolvePremadeSpriteFolder(string premadeType, GameContentRegistry content)
    {
        if (_spriteFolderCache.TryGetValue(premadeType, out string? cached))
            return cached;

        string folder = string.Empty;
        if (premadeType.StartsWith("WEAPON_", StringComparison.OrdinalIgnoreCase) &&
            content.Weapons.TryGetValue(premadeType["WEAPON_".Length..], out var wDef))
        {
            folder = wDef.SpriteFolder;
        }
        else if (content.PremadeObjects.TryGetValue(premadeType, out var pDef))
        {
            folder = pDef.SpriteFolder;
        }
        else if (premadeType.Equals("GRENADE", StringComparison.OrdinalIgnoreCase) && content.Weapons.TryGetValue("GRENADE", out var gDef))
        {
            folder = gDef.SpriteFolder;
        }
        else if (premadeType.Equals("MOLOTOV", StringComparison.OrdinalIgnoreCase) && content.Weapons.TryGetValue("MOLOTOV", out var mDef))
        {
            folder = mDef.SpriteFolder;
        }

        _spriteFolderCache[premadeType] = folder;
        return folder;
    }

    public void IngestSimEvents(IReadOnlyList<SimEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            int seq = ++_vfxSeq;
            switch (ev.Kind)
            {
                case SimEventKind.Explosion:
                {
                    // Exact 1:1 port of Code/Handler/Effects.as:268-290 (EXPLOSION_CENTRUM):
                    // 1 central explosion_circle starting at frame 3 + 6 radial explosion_circle clouds
                    // spaced every 60 deg (+-20 deg jitter), radius 12..19 px, starting at frames 1..3.
                    var center = SpawnParticle();
                    center.Kind = "EXPLOSION_CENTRUM";
                    center.X = ev.X;
                    center.Y = ev.Y;
                    center.StartFrame = 3;
                    center.Life = 6.0 / 24.0;
                    center.MaxLife = 6.0 / 24.0;
                    center.Size = ev.Param1 > 0 ? ev.Param1 : 33.0;

                    for (int deg = 0; deg < 360; deg += 60)
                    {
                        double h1 = Hash01(seq * 31 + deg);
                        double h2 = Hash01(seq * 57 + deg + 13);
                        double h3 = Hash01(seq * 97 + deg + 29);
                        double dist = 12.0 + h1 * 7.0;
                        double rad = (deg + h2 * 40.0 - 20.0) * (Math.PI / 180.0);
                        int sf = Math.Clamp((int)Math.Round(0.51 + h3 * 2.98), 1, 3);
                        double durExp = (9 - sf) / 24.0;
                        var cloud = SpawnParticle();
                        cloud.Kind = "EXPLOSION_CIRCLE";
                        cloud.X = ev.X + Math.Cos(rad) * dist;
                        cloud.Y = ev.Y + Math.Sin(rad) * dist;
                        cloud.StartFrame = sf;
                        cloud.Life = durExp;
                        cloud.MaxLife = durExp;
                        cloud.Size = 24.0;
                    }
                    // Inner fire flashes for flash-faithful detonation punch
                    for (int k = 0; k < 3; k++)
                    {
                        double rad = (k * 120.0 + Hash01(seq * 17 + k) * 50.0) * (Math.PI / 180.0);
                        double dist = 5.0 + Hash01(seq * 41 + k) * 8.0;
                        var flash = SpawnParticle();
                        flash.Kind = "FIRE_CIRCLE";
                        flash.X = ev.X + Math.Cos(rad) * dist;
                        flash.Y = ev.Y + Math.Sin(rad) * dist;
                        flash.StartFrame = 1;
                        flash.Life = 6.0 / 24.0;
                        flash.MaxLife = 6.0 / 24.0;
                        flash.Size = 16.0;
                    }
                    break;
                }

                case SimEventKind.Effect:
                {
                    string upper = ev.Name.ToUpperInvariant();
                    if (upper.StartsWith("PICKUP_", StringComparison.Ordinal))
                    {
                        // AS3 Code/Particles/pickup_sign.as: drifts -0.5 px/tick (-12 px/s) for 24 ticks (1.0s)
                        var sign = SpawnParticle();
                        sign.Kind = upper;
                        sign.X = ev.X;
                        sign.Y = ev.Y;
                        sign.Vy = -12.0;
                        sign.ScaleX = 0.75;
                        sign.ScaleY = 0.75;
                        sign.Life = 1.0;
                        sign.MaxLife = 1.0;
                        break;
                    }

                    double dur = upper.StartsWith("MUZZLE_FLASH_", StringComparison.Ordinal) ? (upper.Contains("RIFLE") ? 2.0 / 24.0 : upper.Contains("BAZOOKA") ? 4.0 / 24.0 : 3.0 / 24.0)
                        : upper.StartsWith("TRACE_", StringComparison.Ordinal) ? 3.0 / 24.0
                        : upper is "BULLET_IMPACT" or "BULLET_WHITE_SQUARE" or "DIVE_IMPACT" or "KICK_IMPACT" or "FIST_IMPACT" or "CRIT_HIT" or "GIB" ? 3.0 / 24.0
                        : upper == "PAPER_HIT" ? 12.0 / 24.0
                        : upper == "BUBBLE" ? 12.0 / 24.0
                        : upper == "BLOOD" ? 0.32
                        : 0.18;

                    var fx = SpawnParticle();
                    fx.Kind = upper;
                    fx.X = ev.X;
                    fx.Y = ev.Y;
                    fx.Vx = ev.VelX * 16.0;
                    fx.Vy = upper == "BUBBLE" ? -6.0 : ev.VelY * 16.0;
                    fx.AngleDeg = (upper == "BLOOD" || upper == "BULLET_HITMETAL") ? Hash01(seq * 13) * 360.0 : 0.0;
                    fx.ScaleX = (upper == "PAPER_HIT" && (seq % 2) == 1) ? -1.0 : 1.0;
                    fx.VariantIndex = seq;
                    fx.Life = dur;
                    fx.MaxLife = dur;

                    // AS3 Effects.as:426-454 — firearm muzzle flashes also emit rising muzzle smoke puffs
                    if (upper.StartsWith("MUZZLE_FLASH_", StringComparison.Ordinal) && upper != "MUZZLE_FLASH_BAZOOKA")
                    {
                        int smokeCount = upper == "MUZZLE_FLASH_SHOTGUN" ? 3 : 2;
                        for (int s = 0; s < smokeCount; s++)
                        {
                            var sm = SpawnParticle();
                            sm.Kind = "MUZZLE_WEAPON_SMOKE";
                            sm.X = ev.X + (Hash01(seq * 19 + s) - 0.5) * 4.0;
                            sm.Y = ev.Y + (Hash01(seq * 23 + s) - 0.5) * 3.0;
                            sm.Vx = (Hash01(seq * 29 + s) - 0.5) * 14.0;
                            sm.Vy = -10.0 - Hash01(seq * 37 + s) * 12.0;
                            sm.Life = 0.28 + s * 0.06;
                            sm.MaxLife = 0.40;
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

                    var pt = SpawnParticle();
                    pt.Kind = upper;
                    pt.X = ev.X;
                    pt.Y = ev.Y;
                    pt.Vx = ev.VelX * 26.0;
                    pt.Vy = ev.VelY * 26.0;
                    pt.AngleDeg = upper == "BULLET_TRACE_SLOMO" ? ev.Param1 : (isShell ? Hash01(seq * 11) * 360.0 : 0.0);
                    pt.AngularVelDeg = isShell ? (Hash01(seq * 43) - 0.5) * 720.0 : 0.0;
                    pt.Gravity = (isShell || isBlood || upper == "SPARK") ? 190.0 : (upper.Contains("SMOKE") ? -18.0 : 0.0);
                    pt.StartFrame = isExplosionCircle ? 2 : 1;
                    pt.VariantIndex = seq;
                    pt.Life = dur;
                    pt.MaxLife = dur;
                    break;
                }

                case SimEventKind.PortalTeleport:
                    PortalFastSnapRequested = true;
                    break;

                case SimEventKind.RoundStarted:
                    ActivatedButtons.Clear();
                    break;

                case SimEventKind.MapButtonActivated:
                    if (!string.IsNullOrWhiteSpace(ev.Name))
                        ActivatedButtons.Add(ev.Name);
                    break;

                case SimEventKind.BulletDeflected:
                {
                    var sp = SpawnParticle();
                    sp.Kind = "DEFLECT_SPARK";
                    sp.X = ev.X;
                    sp.Y = ev.Y;
                    sp.AngleDeg = Hash01(seq * 7) * 360.0;
                    sp.VariantIndex = seq;
                    sp.Life = 0.18;
                    sp.MaxLife = 0.18;
                    break;
                }
            }
        }

        if (Particles.Count > MaxActiveParticles)
        {
            int excess = Particles.Count - MaxActiveParticles;
            for (int i = 0; i < excess; i++)
                ReturnParticle(Particles[i]);
            Particles.RemoveRange(0, excess);
        }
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
                ReturnParticle(p);
                int last = Particles.Count - 1;
                Particles[i] = Particles[last];
                Particles.RemoveAt(last);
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
