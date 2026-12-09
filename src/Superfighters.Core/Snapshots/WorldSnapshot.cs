using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Snapshots;

public enum NetPacketType : byte
{
    Hello = 1,
    Welcome = 2,
    LobbyUpdate = 3,
    LobbyAction = 4,
    StartMatch = 5,
    ReturnToLobby = 6,
    ClientInput = 7,
    WorldSnapshot = 8,
    ReliableEvents = 9,
    ServerNotice = 10,
    WorldSnapshotDelta = 11,
    RequestKeyframe = 12
}

public sealed class LobbyPlayerInfo
{
    public int PlayerId { get; set; }
    public string Name { get; set; } = "Fighter";
    public int CharacterIndex { get; set; } = 1;
    public int Team { get; set; }
    public bool Ready { get; set; }
    public bool IsHost { get; set; }
    public bool IsBot { get; set; }
    public BotDifficultyPreset BotDifficulty { get; set; } = BotDifficultyPreset.Normal;
    public int PingMs { get; set; }
}

public sealed class LobbyStateSnapshot
{
    public string RoomName { get; set; } = "Superfighters Room";
    public string MapId { get; set; } = "storage";
    public int RoundsToWin { get; set; } = 5;
    public bool MatchRunning { get; set; }
    public bool GiveDefaultStartLoadout { get; set; } = true;
    public BotDifficultyPreset BotDifficulty { get; set; } = BotDifficultyPreset.Normal;
    public List<LobbyPlayerInfo> Players { get; } = new();
}

[Flags]
public enum SnapshotPlayerFlags : ushort
{
    None = 0,
    FacingRight = 1 << 0,
    ShowHealthBar = 1 << 1,
    IgnoreMe = 1 << 2,
    Gone = 1 << 3,
    CameraIgnoreMe = 1 << 4,
    Burned = 1 << 5,
    Aiming = 1 << 6,
    LaserVisible = 1 << 7,
    Teleported = 1 << 8,
    GrabbedPlayer = 1 << 9,
    GrabbedByPlayer = 1 << 10,
    AimSquareVisible = 1 << 11,
    BloodVisible = 1 << 12,
    FlashEffect = 1 << 13
}

public sealed class SnapshotPlayer
{
    public int PlayerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public byte CharacterIndex { get; set; } = 1;
    public byte Team { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public float MidPosY { get; set; }
    public float Hp { get; set; }
    public float BarHp { get; set; }
    public float SprintEnergy { get; set; }
    public float PlayerHeight { get; set; }
    public float BurnState { get; set; }
    public float CurrentAimPitch { get; set; }
    public float HelpRotation { get; set; }
    public float GrabRotation { get; set; }
    public float AimSquareX { get; set; }
    public float AimSquareY { get; set; }
    public float Alpha { get; set; } = 1f;
    public SnapshotPlayerFlags Flags { get; set; }
    public string Animation { get; set; } = "IDLE";
    public byte AnimFrame { get; set; } = 1;
    public byte WeaponFrameNr { get; set; } = 1;
    public string RangeWeaponId { get; set; } = string.Empty;
    public short RangeAmmo { get; set; }
    public string MeleeWeaponId { get; set; } = string.Empty;
    public string ThrowableWeaponId { get; set; } = string.Empty;
    public byte ThrowableAmmo { get; set; }
    public string PowerupWeaponId { get; set; } = string.Empty;
    public int IndicationWeaponBodyId { get; set; }
    public short Kills { get; set; }
    public short Wins { get; set; }
    public List<(float X, float Y)> LaserPoints { get; } = new();
}

[Flags]
public enum SnapshotBodyFlags : byte
{
    None = 0,
    OnFire = 1 << 0,
    IsWeaponDrop = 1 << 1,
    IsGlass = 1 << 2,
    IsElevator = 1 << 3,
    IsDebris = 1 << 4,
    IsExplosive = 1 << 5,
    DrawHitBox = 1 << 6,
    IsThrowable = 1 << 7
}

public sealed class SnapshotBody
{
    public int Id { get; set; }
    public string PremadeType { get; set; } = string.Empty;
    public string SpriteFolder { get; set; } = string.Empty;
    public float PosX { get; set; }
    public float PosY { get; set; }
    public float AngleRad { get; set; }
    public float WidthPx { get; set; }
    public float HeightPx { get; set; }
    public byte VisualFrame { get; set; } = 1;
    public float VisualAlpha { get; set; } = 1f;
    public SnapshotBodyFlags Flags { get; set; }
}

public sealed class SnapshotProjectile
{
    public int Id { get; set; }
    public bool IsRocket { get; set; }
    public float PrevX { get; set; }
    public float PrevY { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public float AngleDeg { get; set; }
}

public sealed class SnapshotFire
{
    public int Id { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public bool IsFlamethrower { get; set; }
    public bool InAir { get; set; }
    public float Radius { get; set; }
    public byte PlayerBurnRank { get; set; }
}

public sealed class SnapshotRope
{
    public float X1 { get; set; }
    public float Y1 { get; set; }
    public float X2 { get; set; }
    public float Y2 { get; set; }
}

/// <summary>
/// Authoritative 24 Hz simulation snapshot transmitted from HostServer to all GameClients.
/// </summary>
public sealed class WorldSnapshot
{
    public int Tick { get; set; }
    public ulong StateHash { get; set; }
    public byte RoundNumber { get; set; } = 1;
    public byte RoundsToWin { get; set; } = 5;
    public RoundPhase Phase { get; set; } = RoundPhase.Playing;
    public byte CountdownTicks { get; set; }
    public sbyte LastWinnerPlayerId { get; set; } = -1;
    public sbyte LastWinnerTeam { get; set; } = -1;
    public float Slowmo { get; set; } = 1f;
    public float SlowmoBrightness { get; set; }
    public float ShakeX { get; set; }
    public float ShakeY { get; set; }

    public List<SnapshotPlayer> Players { get; } = new();
    public List<SnapshotBody> Bodies { get; } = new();
    public List<SnapshotProjectile> Projectiles { get; } = new();
    public List<SnapshotFire> Fires { get; } = new();
    public List<SnapshotRope> Ropes { get; } = new();

    public static WorldSnapshot CaptureFrom(GameSimulation sim)
    {
        var snap = new WorldSnapshot
        {
            Tick = sim.Tick,
            StateHash = sim.ComputeStateHash(),
            RoundNumber = (byte)Math.Clamp(sim.RoundNumber, 0, 255),
            RoundsToWin = (byte)Math.Clamp(sim.RoundsToWin, 1, 255),
            Phase = sim.Phase,
            CountdownTicks = (byte)Math.Clamp(sim.CountdownTicks, 0, 255),
            LastWinnerPlayerId = (sbyte)Math.Clamp(sim.LastWinnerPlayerId, -1, 127),
            LastWinnerTeam = (sbyte)Math.Clamp(sim.LastWinnerTeam, -1, 127),
            Slowmo = (float)sim.Slowmo.Slowmotion,
            SlowmoBrightness = (float)sim.Slowmo.Brightness,
            ShakeX = (float)sim.Shake.OffsetX,
            ShakeY = (float)sim.Shake.OffsetY
        };

        for (int i = 0; i < sim.Players.Count; i++)
        {
            var p = sim.Players[i];
            var flags = SnapshotPlayerFlags.None;
            if (p.Facing >= 0) flags |= SnapshotPlayerFlags.FacingRight;
            if (p.State.ShowHealthBar || p.State.Hp < 100) flags |= SnapshotPlayerFlags.ShowHealthBar;
            if (p.State.IgnoreMe) flags |= SnapshotPlayerFlags.IgnoreMe;
            if (p.State.Gone) flags |= SnapshotPlayerFlags.Gone;
            if (p.State.CameraIgnoreMe) flags |= SnapshotPlayerFlags.CameraIgnoreMe;
            if (p.State.Burned) flags |= SnapshotPlayerFlags.Burned;
            if (p.State.Aiming) flags |= SnapshotPlayerFlags.Aiming;
            if (p.LaserVisible) flags |= SnapshotPlayerFlags.LaserVisible;
            if (p.TeleportedThisTick) flags |= SnapshotPlayerFlags.Teleported;
            if (p.State.GrabbedPlayer) flags |= SnapshotPlayerFlags.GrabbedPlayer;
            if (p.State.GrabbedByPlayer) flags |= SnapshotPlayerFlags.GrabbedByPlayer;
            if (p.AimSquareVisible) flags |= SnapshotPlayerFlags.AimSquareVisible;
            if (p.State.BloodVisible) flags |= SnapshotPlayerFlags.BloodVisible;
            if (p.State.FlashEffectTimer > 0) flags |= SnapshotPlayerFlags.FlashEffect;

            var sp = new SnapshotPlayer
            {
                PlayerId = p.PlayerNr,
                Name = p.Name,
                CharacterIndex = (byte)p.CharacterIndex,
                Team = (byte)p.State.Team,
                PosX = (float)p.PosX,
                PosY = (float)p.PosY,
                MidPosY = (float)p.MidPosY,
                Hp = (float)p.State.Hp,
                BarHp = (float)p.State.BarHp,
                SprintEnergy = (float)p.State.SprintEnergy,
                PlayerHeight = (float)p.State.PlayerHeight,
                BurnState = (float)p.State.BurnState,
                CurrentAimPitch = (float)p.State.CurrentAimPitch,
                HelpRotation = (float)p.Animation.HelpRotation,
                GrabRotation = (float)p.Animation.GrabRotation,
                AimSquareX = (float)p.AimSquareX,
                AimSquareY = (float)p.AimSquareY,
                Alpha = (float)p.Animation.Alpha,
                Flags = flags,
                Animation = p.Animation.CurrentAnimation,
                AnimFrame = (byte)Math.Clamp(p.Animation.CurrentFrame, 1, 255),
                WeaponFrameNr = (byte)Math.Clamp(p.Animation.WeaponFrameNr, 1, 255),
                RangeWeaponId = p.State.CurrentRangeWeapon?.Id ?? string.Empty,
                RangeAmmo = (short)(p.State.CurrentRangeWeapon?.Ammo ?? 0),
                MeleeWeaponId = p.State.CurrentMeleeWeapon?.Id ?? string.Empty,
                ThrowableWeaponId = p.State.CurrentThrowableWeapon?.Id ?? string.Empty,
                ThrowableAmmo = (byte)Math.Clamp(p.State.CurrentThrowableWeapon?.Ammo ?? 0, 0, 255),
                PowerupWeaponId = p.State.CurrentPowerupWeapon?.Id ?? string.Empty,
                IndicationWeaponBodyId = p.IndicationWeaponBodyId,
                Kills = (short)p.Kills,
                Wins = (short)sim.WinsByPlayer.GetValueOrDefault(p.PlayerNr)
            };
            if (p.LaserVisible && p.LaserPoints.Count >= 2)
            {
                for (int k = 0; k < p.LaserPoints.Count; k++)
                    sp.LaserPoints.Add(((float)p.LaserPoints[k].X, (float)p.LaserPoints[k].Y));
            }
            snap.Players.Add(sp);
        }

        var dyn = sim.World.AllDynamicObjectList;
        for (int i = 0; i < dyn.Count; i++)
        {
            var b = dyn[i];
            if (b.IsDestroyed || b.UserData == null) continue;
            var pos = b.GetPosition() * B2Settings.PixelsPerMeter;
            BodyData? bd = b.UserData.Payload as BodyData;
            if (bd == null && b.UserData.Payload is WeaponDropPayload wp)
                bd = wp.BodyData;

            var bf = SnapshotBodyFlags.None;
            if (bd?.ObjectOnFire == true) bf |= SnapshotBodyFlags.OnFire;
            if (bd?.IsWeaponDrop == true || b.UserData.IsWeapon) bf |= SnapshotBodyFlags.IsWeaponDrop;
            if (bd?.IsGlass == true || b.UserData.IsGlass) bf |= SnapshotBodyFlags.IsGlass;
            if (bd?.IsElevator == true) bf |= SnapshotBodyFlags.IsElevator;
            if (bd?.IsDebris == true) bf |= SnapshotBodyFlags.IsDebris;
            if (bd?.IsExplosive == true) bf |= SnapshotBodyFlags.IsExplosive;
            if (b.UserData.DrawHitBox) bf |= SnapshotBodyFlags.DrawHitBox;
            if (bd?.IsThrowable == true) bf |= SnapshotBodyFlags.IsThrowable;

            snap.Bodies.Add(new SnapshotBody
            {
                Id = b.UserData.IdNumber,
                PremadeType = bd?.PremadeType ?? "OBJ",
                SpriteFolder = bd?.SpriteFolder ?? string.Empty,
                PosX = (float)pos.X,
                PosY = (float)pos.Y,
                AngleRad = (float)b.GetAngle(),
                WidthPx = (float)(b.UserData.WidthPx > 0 ? b.UserData.WidthPx : 14),
                HeightPx = (float)(b.UserData.HeightPx > 0 ? b.UserData.HeightPx : 14),
                VisualFrame = (byte)Math.Clamp(bd?.VisualFrame ?? 1, 1, 255),
                VisualAlpha = (float)Math.Clamp(bd?.VisualAlpha ?? 1.0, 0.0, 1.0),
                Flags = bf
            });
        }

        foreach (var pr in sim.Projectiles.Projectiles)
        {
            snap.Projectiles.Add(new SnapshotProjectile
            {
                Id = pr.Id,
                IsRocket = false,
                PrevX = (float)pr.PrevX,
                PrevY = (float)pr.PrevY,
                PosX = (float)pr.PosX,
                PosY = (float)pr.PosY,
                AngleDeg = (float)pr.Angle
            });
        }
        foreach (var rk in sim.Projectiles.Rockets)
        {
            snap.Projectiles.Add(new SnapshotProjectile
            {
                Id = rk.Id,
                IsRocket = true,
                PrevX = (float)rk.PrevX,
                PrevY = (float)rk.PrevY,
                PosX = (float)rk.PosX,
                PosY = (float)rk.PosY,
                AngleDeg = (float)rk.Angle
            });
        }

        foreach (var fn in sim.Fires.Nodes)
        {
            snap.Fires.Add(new SnapshotFire
            {
                Id = fn.Id,
                PosX = (float)fn.PosX,
                PosY = (float)fn.PosY,
                IsFlamethrower = fn.IsFlamethrower,
                InAir = fn.InAir,
                Radius = (float)fn.Radius,
                PlayerBurnRank = (byte)Math.Clamp(fn.PlayerBurnRank, 0, 2)
            });
        }

        foreach (var rope in sim.MapRuntime.Ropes)
        {
            if (rope.Body1.IsDestroyed || rope.Body2.IsDestroyed) continue;
            var p1 = rope.Body1.GetWorldPoint(rope.LocalAnchor1) * B2Settings.PixelsPerMeter;
            var p2 = rope.Body2.GetWorldPoint(rope.LocalAnchor2) * B2Settings.PixelsPerMeter;
            snap.Ropes.Add(new SnapshotRope { X1 = (float)p1.X, Y1 = (float)p1.Y, X2 = (float)p2.X, Y2 = (float)p2.Y });
        }

        return snap;
    }

    /// <summary>
    /// Reconstructs a full WorldSnapshot by combining a keyframe baseline (or last known snapshot)
    /// with a keyframe-relative delta packet. Preserves baseline immutability for future deltas.
    /// </summary>
    public static WorldSnapshot ApplyDelta(WorldSnapshot? baseline, WorldSnapshotDelta delta)
    {
        var snap = new WorldSnapshot
        {
            Tick = delta.Tick,
            StateHash = delta.StateHash,
            RoundNumber = delta.RoundNumber,
            RoundsToWin = delta.RoundsToWin,
            Phase = delta.Phase,
            CountdownTicks = delta.CountdownTicks,
            LastWinnerPlayerId = delta.LastWinnerPlayerId,
            LastWinnerTeam = delta.LastWinnerTeam,
            Slowmo = delta.Slowmo,
            SlowmoBrightness = delta.SlowmoBrightness,
            ShakeX = delta.ShakeX,
            ShakeY = delta.ShakeY
        };

        snap.Players.AddRange(delta.Players);
        snap.Projectiles.AddRange(delta.Projectiles);
        snap.Fires.AddRange(delta.Fires);
        snap.Ropes.AddRange(delta.Ropes);

        HashSet<int>? removed = delta.RemovedBodyIds.Count > 0 ? new HashSet<int>(delta.RemovedBodyIds) : null;
        Dictionary<int, SnapshotBody>? changedById = null;
        if (delta.ChangedBodies.Count > 0)
        {
            changedById = new Dictionary<int, SnapshotBody>(delta.ChangedBodies.Count);
            for (int i = 0; i < delta.ChangedBodies.Count; i++)
                changedById[delta.ChangedBodies[i].Id] = delta.ChangedBodies[i];
        }

        if (baseline != null)
        {
            var baseBodies = baseline.Bodies;
            for (int i = 0; i < baseBodies.Count; i++)
            {
                var bb = baseBodies[i];
                if (removed != null && removed.Contains(bb.Id))
                    continue;
                if (changedById != null && changedById.Remove(bb.Id, out var updated))
                    snap.Bodies.Add(updated);
                else
                    snap.Bodies.Add(bb);
            }
        }

        if (changedById != null && changedById.Count > 0)
        {
            // Newly spawned bodies added since baseline (preserve wire order)
            for (int i = 0; i < delta.ChangedBodies.Count; i++)
            {
                var cb = delta.ChangedBodies[i];
                if (changedById.ContainsKey(cb.Id))
                    snap.Bodies.Add(cb);
            }
        }

        return snap;
    }
}

/// <summary>
/// Compact keyframe-relative delta snapshot: always carries full Players/Projectiles/Fires/Ropes
/// plus only Bodies that spawned, moved/changed since BaselineTick, or were removed.
/// Losing an intermediate delta never invalidates subsequent deltas against the same BaselineTick.
/// </summary>
public sealed class WorldSnapshotDelta
{
    public int BaselineTick { get; set; }
    public int Tick { get; set; }
    public ulong StateHash { get; set; }
    public byte RoundNumber { get; set; } = 1;
    public byte RoundsToWin { get; set; } = 5;
    public RoundPhase Phase { get; set; } = RoundPhase.Playing;
    public byte CountdownTicks { get; set; }
    public sbyte LastWinnerPlayerId { get; set; } = -1;
    public sbyte LastWinnerTeam { get; set; } = -1;
    public float Slowmo { get; set; } = 1f;
    public float SlowmoBrightness { get; set; }
    public float ShakeX { get; set; }
    public float ShakeY { get; set; }

    public List<SnapshotPlayer> Players { get; } = new();
    public List<SnapshotBody> ChangedBodies { get; } = new();
    public List<int> RemovedBodyIds { get; } = new();
    public List<SnapshotProjectile> Projectiles { get; } = new();
    public List<SnapshotFire> Fires { get; } = new();
    public List<SnapshotRope> Ropes { get; } = new();
}
