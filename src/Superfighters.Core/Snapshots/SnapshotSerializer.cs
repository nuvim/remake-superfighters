using System.Text;
using Superfighters.Core.Simulation;

namespace Superfighters.Core.Snapshots;

/// <summary>
/// Compact binary serializer for all multiplayer packets (Hello, Welcome, Lobby, ClientInput,
/// WorldSnapshot, and ReliableEvents). Zero reflection, deterministic byte layout.
/// </summary>
public static class SnapshotSerializer
{
    public const ushort ProtocolVersion = 1;

    public static byte[] WriteHello(string playerName, int characterIndex, string contentHash)
    {
        using var ms = new MemoryStream(128);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.Hello);
        bw.Write(ProtocolVersion);
        bw.Write(playerName ?? "Fighter");
        bw.Write((byte)Math.Clamp(characterIndex, 1, 8));
        bw.Write(contentHash ?? string.Empty);
        return ms.ToArray();
    }

    public static (ushort Version, string PlayerName, int CharacterIndex, string ContentHash) ReadHello(BinaryReader br)
    {
        ushort ver = br.ReadUInt16();
        string name = br.ReadString();
        int charIdx = br.ReadByte();
        string hash = br.ReadString();
        return (ver, name, charIdx, hash);
    }

    public static byte[] WriteWelcome(bool accepted, int playerId, string mapId, int roundsToWin, string contentHash, string rejectReason = "")
    {
        using var ms = new MemoryStream(128);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.Welcome);
        bw.Write(accepted);
        bw.Write(playerId);
        bw.Write(mapId);
        bw.Write((byte)Math.Clamp(roundsToWin, 1, 99));
        bw.Write(contentHash);
        bw.Write(rejectReason);
        return ms.ToArray();
    }

    public static (bool Accepted, int PlayerId, string MapId, int RoundsToWin, string ContentHash, string RejectReason) ReadWelcome(BinaryReader br)
    {
        return (br.ReadBoolean(), br.ReadInt32(), br.ReadString(), br.ReadByte(), br.ReadString(), br.ReadString());
    }

    public static byte[] WriteLobbyUpdate(LobbyStateSnapshot lobby)
    {
        using var ms = new MemoryStream(256);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.LobbyUpdate);
        bw.Write(lobby.RoomName);
        bw.Write(lobby.MapId);
        bw.Write((byte)Math.Clamp(lobby.RoundsToWin, 1, 99));
        bw.Write(lobby.MatchRunning);
        bw.Write((byte)lobby.Players.Count);
        foreach (var p in lobby.Players)
        {
            bw.Write(p.PlayerId);
            bw.Write(p.Name);
            bw.Write((byte)p.CharacterIndex);
            bw.Write((byte)p.Team);
            bw.Write(p.Ready);
            bw.Write(p.IsHost);
            bw.Write((short)Math.Clamp(p.PingMs, 0, short.MaxValue));
        }
        return ms.ToArray();
    }

    public static LobbyStateSnapshot ReadLobbyUpdate(BinaryReader br)
    {
        var lobby = new LobbyStateSnapshot
        {
            RoomName = br.ReadString(),
            MapId = br.ReadString(),
            RoundsToWin = br.ReadByte(),
            MatchRunning = br.ReadBoolean()
        };
        int count = br.ReadByte();
        for (int i = 0; i < count; i++)
        {
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = br.ReadInt32(),
                Name = br.ReadString(),
                CharacterIndex = br.ReadByte(),
                Team = br.ReadByte(),
                Ready = br.ReadBoolean(),
                IsHost = br.ReadBoolean(),
                PingMs = br.ReadInt16()
            });
        }
        return lobby;
    }

    public static byte[] WriteLobbyAction(int characterIndex, int team, bool ready, string name)
    {
        using var ms = new MemoryStream(64);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.LobbyAction);
        bw.Write((byte)Math.Clamp(characterIndex, 1, 8));
        bw.Write((byte)Math.Clamp(team, 0, 4));
        bw.Write(ready);
        bw.Write(name ?? "Fighter");
        return ms.ToArray();
    }

    public static (int CharacterIndex, int Team, bool Ready, string Name) ReadLobbyAction(BinaryReader br)
    {
        return (br.ReadByte(), br.ReadByte(), br.ReadBoolean(), br.ReadString());
    }

    public static byte[] WriteStartMatch(string mapId, int roundsToWin)
    {
        using var ms = new MemoryStream(32);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.StartMatch);
        bw.Write(mapId);
        bw.Write((byte)Math.Clamp(roundsToWin, 1, 99));
        return ms.ToArray();
    }

    public static (string MapId, int RoundsToWin) ReadStartMatch(BinaryReader br)
    {
        return (br.ReadString(), br.ReadByte());
    }

    public static byte[] WriteClientInput(InputFrame frame, int sequence)
    {
        using var ms = new MemoryStream(16);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.ClientInput);
        bw.Write(frame.Tick);
        bw.Write(frame.PlayerId);
        bw.Write((ushort)frame.Buttons);
        bw.Write(sequence);
        return ms.ToArray();
    }

    public static (InputFrame Frame, int Sequence) ReadClientInput(BinaryReader br)
    {
        int tick = br.ReadInt32();
        int pid = br.ReadInt32();
        var btns = (InputButtons)br.ReadUInt16();
        int seq = br.ReadInt32();
        return (new InputFrame(tick, pid, btns), seq);
    }

    public static byte[] WriteWorldSnapshot(WorldSnapshot snap)
    {
        using var ms = new MemoryStream(1024);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.WorldSnapshot);
        bw.Write(snap.Tick);
        bw.Write(snap.StateHash);
        bw.Write(snap.RoundNumber);
        bw.Write(snap.RoundsToWin);
        bw.Write((byte)snap.Phase);
        bw.Write(snap.CountdownTicks);
        bw.Write(snap.LastWinnerPlayerId);
        bw.Write(snap.Slowmo);
        bw.Write(snap.SlowmoBrightness);
        bw.Write(snap.ShakeX);
        bw.Write(snap.ShakeY);

        bw.Write((byte)snap.Players.Count);
        foreach (var p in snap.Players)
        {
            bw.Write(p.PlayerId);
            bw.Write(p.Name);
            bw.Write(p.CharacterIndex);
            bw.Write(p.Team);
            bw.Write(p.PosX);
            bw.Write(p.PosY);
            bw.Write(p.MidPosY);
            bw.Write(p.Hp);
            bw.Write(p.BarHp);
            bw.Write(p.SprintEnergy);
            bw.Write(p.PlayerHeight);
            bw.Write(p.BurnState);
            bw.Write(p.CurrentAimPitch);
            bw.Write(p.HelpRotation);
            bw.Write(p.GrabRotation);
            bw.Write(p.AimSquareX);
            bw.Write(p.AimSquareY);
            bw.Write(p.Alpha);
            bw.Write((ushort)p.Flags);
            bw.Write(p.Animation);
            bw.Write(p.AnimFrame);
            bw.Write(p.WeaponFrameNr);
            bw.Write(p.RangeWeaponId);
            bw.Write(p.RangeAmmo);
            bw.Write(p.MeleeWeaponId);
            bw.Write(p.ThrowableWeaponId);
            bw.Write(p.ThrowableAmmo);
            bw.Write(p.PowerupWeaponId);
            bw.Write(p.IndicationWeaponBodyId);
            bw.Write(p.Kills);
            bw.Write(p.Wins);
            bw.Write((byte)Math.Min(p.LaserPoints.Count, 8));
            for (int k = 0; k < Math.Min(p.LaserPoints.Count, 8); k++)
            {
                bw.Write(p.LaserPoints[k].X);
                bw.Write(p.LaserPoints[k].Y);
            }
        }

        bw.Write((ushort)snap.Bodies.Count);
        foreach (var b in snap.Bodies)
        {
            bw.Write(b.Id);
            bw.Write(b.PremadeType);
            bw.Write((short)Math.Clamp(Math.Round(b.PosX * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(b.PosY * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(b.AngleRad * 1000f), short.MinValue, short.MaxValue));
            bw.Write((byte)Math.Clamp(Math.Round(b.WidthPx), 1, 255));
            bw.Write((byte)Math.Clamp(Math.Round(b.HeightPx), 1, 255));
            bw.Write(b.VisualFrame);
            bw.Write((byte)Math.Clamp(Math.Round(b.VisualAlpha * 255f), 0, 255));
            bw.Write((byte)b.Flags);
        }

        bw.Write((ushort)snap.Projectiles.Count);
        foreach (var pr in snap.Projectiles)
        {
            bw.Write(pr.Id);
            bw.Write(pr.IsRocket);
            bw.Write(pr.PrevX);
            bw.Write(pr.PrevY);
            bw.Write(pr.PosX);
            bw.Write(pr.PosY);
            bw.Write(pr.AngleDeg);
        }

        bw.Write((ushort)snap.Fires.Count);
        foreach (var f in snap.Fires)
        {
            bw.Write(f.PosX);
            bw.Write(f.PosY);
            bw.Write(f.IsFlamethrower);
            bw.Write(f.Radius);
            bw.Write(f.PlayerBurnRank);
        }

        bw.Write((byte)Math.Min(snap.Ropes.Count, 32));
        for (int i = 0; i < Math.Min(snap.Ropes.Count, 32); i++)
        {
            var r = snap.Ropes[i];
            bw.Write(r.X1); bw.Write(r.Y1); bw.Write(r.X2); bw.Write(r.Y2);
        }

        return ms.ToArray();
    }

    public static WorldSnapshot ReadWorldSnapshot(BinaryReader br)
    {
        var snap = new WorldSnapshot
        {
            Tick = br.ReadInt32(),
            StateHash = br.ReadUInt64(),
            RoundNumber = br.ReadByte(),
            RoundsToWin = br.ReadByte(),
            Phase = (RoundPhase)br.ReadByte(),
            CountdownTicks = br.ReadByte(),
            LastWinnerPlayerId = br.ReadSByte(),
            Slowmo = br.ReadSingle(),
            SlowmoBrightness = br.ReadSingle(),
            ShakeX = br.ReadSingle(),
            ShakeY = br.ReadSingle()
        };

        int pCount = br.ReadByte();
        for (int i = 0; i < pCount; i++)
        {
            var p = new SnapshotPlayer
            {
                PlayerId = br.ReadInt32(),
                Name = br.ReadString(),
                CharacterIndex = br.ReadByte(),
                Team = br.ReadByte(),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                MidPosY = br.ReadSingle(),
                Hp = br.ReadSingle(),
                BarHp = br.ReadSingle(),
                SprintEnergy = br.ReadSingle(),
                PlayerHeight = br.ReadSingle(),
                BurnState = br.ReadSingle(),
                CurrentAimPitch = br.ReadSingle(),
                HelpRotation = br.ReadSingle(),
                GrabRotation = br.ReadSingle(),
                AimSquareX = br.ReadSingle(),
                AimSquareY = br.ReadSingle(),
                Alpha = br.ReadSingle(),
                Flags = (SnapshotPlayerFlags)br.ReadUInt16(),
                Animation = br.ReadString(),
                AnimFrame = br.ReadByte(),
                WeaponFrameNr = br.ReadByte(),
                RangeWeaponId = br.ReadString(),
                RangeAmmo = br.ReadInt16(),
                MeleeWeaponId = br.ReadString(),
                ThrowableWeaponId = br.ReadString(),
                ThrowableAmmo = br.ReadByte(),
                PowerupWeaponId = br.ReadString(),
                IndicationWeaponBodyId = br.ReadInt32(),
                Kills = br.ReadInt16(),
                Wins = br.ReadInt16()
            };
            int lCount = br.ReadByte();
            for (int k = 0; k < lCount; k++)
                p.LaserPoints.Add((br.ReadSingle(), br.ReadSingle()));
            snap.Players.Add(p);
        }

        int bCount = br.ReadUInt16();
        for (int i = 0; i < bCount; i++)
        {
            snap.Bodies.Add(new SnapshotBody
            {
                Id = br.ReadInt32(),
                PremadeType = br.ReadString(),
                PosX = br.ReadInt16() / 10f,
                PosY = br.ReadInt16() / 10f,
                AngleRad = br.ReadInt16() / 1000f,
                WidthPx = br.ReadByte(),
                HeightPx = br.ReadByte(),
                VisualFrame = br.ReadByte(),
                VisualAlpha = br.ReadByte() / 255f,
                Flags = (SnapshotBodyFlags)br.ReadByte()
            });
        }

        int prCount = br.ReadUInt16();
        for (int i = 0; i < prCount; i++)
        {
            snap.Projectiles.Add(new SnapshotProjectile
            {
                Id = br.ReadInt32(),
                IsRocket = br.ReadBoolean(),
                PrevX = br.ReadSingle(),
                PrevY = br.ReadSingle(),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                AngleDeg = br.ReadSingle()
            });
        }

        int fCount = br.ReadUInt16();
        for (int i = 0; i < fCount; i++)
        {
            snap.Fires.Add(new SnapshotFire
            {
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                IsFlamethrower = br.ReadBoolean(),
                Radius = br.ReadSingle(),
                PlayerBurnRank = br.ReadByte()
            });
        }

        int rCount = br.ReadByte();
        for (int i = 0; i < rCount; i++)
        {
            snap.Ropes.Add(new SnapshotRope
            {
                X1 = br.ReadSingle(),
                Y1 = br.ReadSingle(),
                X2 = br.ReadSingle(),
                Y2 = br.ReadSingle()
            });
        }

        return snap;
    }

    public static byte[] WriteReliableEvents(IReadOnlyList<SimEvent> events)
    {
        using var ms = new MemoryStream(256);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.ReliableEvents);
        int count = Math.Min(events.Count, 64);
        bw.Write((byte)count);
        for (int i = 0; i < count; i++)
        {
            var e = events[i];
            bw.Write(e.Tick);
            bw.Write((byte)e.Kind);
            bw.Write(e.Name);
            bw.Write((float)e.X);
            bw.Write((float)e.Y);
            bw.Write((float)e.VelX);
            bw.Write((float)e.VelY);
            bw.Write((float)e.Param1);
            bw.Write(e.ActorId);
            bw.Write(e.TargetId);
        }
        return ms.ToArray();
    }

    public static List<SimEvent> ReadReliableEvents(BinaryReader br)
    {
        int count = br.ReadByte();
        var list = new List<SimEvent>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(new SimEvent
            {
                Tick = br.ReadInt32(),
                Kind = (SimEventKind)br.ReadByte(),
                Name = br.ReadString(),
                X = br.ReadSingle(),
                Y = br.ReadSingle(),
                VelX = br.ReadSingle(),
                VelY = br.ReadSingle(),
                Param1 = br.ReadSingle(),
                ActorId = br.ReadInt32(),
                TargetId = br.ReadInt32()
            });
        }
        return list;
    }
}
