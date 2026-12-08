using System.Text;
using Superfighters.Core.Simulation;

namespace Superfighters.Core.Snapshots;

/// <summary>
/// Compact binary serializer for all multiplayer packets (Hello, Welcome, Lobby, ClientInput,
/// WorldSnapshot with per-packet string palette to stay below UDP MTU, ReliableEvents, and ServerNotice).
/// Zero reflection, thread-safe pooled scratch buffers, bounded deserialization against malformed packets.
/// </summary>
public static class SnapshotSerializer
{
    public const ushort ProtocolVersion = 2;
    private const int MaxPlayersPerPacket = 16;
    private const int MaxBodiesPerPacket = 512;
    private const int MaxProjectilesPerPacket = 256;
    private const int MaxFiresPerPacket = 256;
    private const int MaxRopesPerPacket = 32;
    private const int MaxEventsPerPacket = 64;
    private const int MaxPaletteStrings = 256;
    private const int MaxInputBatch = 4;

    [ThreadStatic]
    private static MemoryStream? t_scratchStream;
    [ThreadStatic]
    private static Dictionary<string, byte>? t_paletteMap;
    [ThreadStatic]
    private static List<string>? t_paletteList;

    private static MemoryStream RentStream(int initialCapacity = 512)
    {
        var ms = t_scratchStream;
        if (ms == null)
        {
            ms = new MemoryStream(Math.Max(initialCapacity, 1024));
            t_scratchStream = ms;
        }
        ms.Position = 0;
        ms.SetLength(0);
        return ms;
    }

    private static string ReadBoundedString(BinaryReader br, int maxLen = 128)
    {
        string s = br.ReadString();
        return s.Length <= maxLen ? s : s[..maxLen];
    }

    public static byte[] WriteHello(string playerName, int characterIndex, string contentHash)
    {
        var ms = RentStream(128);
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
        string name = ReadBoundedString(br, 32);
        int charIdx = br.ReadByte();
        string hash = ReadBoundedString(br, 128);
        return (ver, name, charIdx, hash);
    }

    public static byte[] WriteWelcome(bool accepted, int playerId, string mapId, int roundsToWin, string contentHash, string rejectReason = "")
    {
        var ms = RentStream(128);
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
        return (
            br.ReadBoolean(),
            br.ReadInt32(),
            ReadBoundedString(br, 64),
            br.ReadByte(),
            ReadBoundedString(br, 128),
            ReadBoundedString(br, 256));
    }

    public static byte[] WriteServerNotice(string message)
    {
        var ms = RentStream(128);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.ServerNotice);
        bw.Write(message ?? string.Empty);
        return ms.ToArray();
    }

    public static string ReadServerNotice(BinaryReader br) => ReadBoundedString(br, 200);

    public static byte[] WriteLobbyUpdate(LobbyStateSnapshot lobby)
    {
        var ms = RentStream(256);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.LobbyUpdate);
        bw.Write(lobby.RoomName);
        bw.Write(lobby.MapId);
        bw.Write((byte)Math.Clamp(lobby.RoundsToWin, 1, 99));
        bw.Write(lobby.MatchRunning);
        int count = Math.Min(lobby.Players.Count, MaxPlayersPerPacket);
        bw.Write((byte)count);
        for (int i = 0; i < count; i++)
        {
            var p = lobby.Players[i];
            bw.Write(p.PlayerId);
            bw.Write(p.Name);
            bw.Write((byte)p.CharacterIndex);
            bw.Write((byte)p.Team);
            byte roleFlags = 0;
            if (p.Ready) roleFlags |= 1 << 0;
            if (p.IsHost) roleFlags |= 1 << 1;
            if (p.IsBot) roleFlags |= 1 << 2;
            bw.Write(roleFlags);
            bw.Write((short)Math.Clamp(p.PingMs, 0, short.MaxValue));
        }
        return ms.ToArray();
    }

    public static LobbyStateSnapshot ReadLobbyUpdate(BinaryReader br)
    {
        var lobby = new LobbyStateSnapshot
        {
            RoomName = ReadBoundedString(br, 48),
            MapId = ReadBoundedString(br, 64),
            RoundsToWin = Math.Clamp((int)br.ReadByte(), 1, 99),
            MatchRunning = br.ReadBoolean()
        };
        int count = Math.Min((int)br.ReadByte(), MaxPlayersPerPacket);
        for (int i = 0; i < count; i++)
        {
            int pid = br.ReadInt32();
            string name = ReadBoundedString(br, 32);
            int charIdx = Math.Clamp((int)br.ReadByte(), 1, 8);
            int team = Math.Clamp((int)br.ReadByte(), 0, 4);
            byte roleFlags = br.ReadByte();
            int ping = br.ReadInt16();
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = pid,
                Name = name,
                CharacterIndex = charIdx,
                Team = team,
                Ready = (roleFlags & (1 << 0)) != 0,
                IsHost = (roleFlags & (1 << 1)) != 0,
                IsBot = (roleFlags & (1 << 2)) != 0,
                PingMs = ping
            });
        }
        return lobby;
    }

    public static byte[] WriteLobbyAction(int characterIndex, int team, bool ready, string name)
    {
        var ms = RentStream(64);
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
        return (br.ReadByte(), br.ReadByte(), br.ReadBoolean(), ReadBoundedString(br, 32));
    }

    public static byte[] WriteStartMatch(string mapId, int roundsToWin)
    {
        var ms = RentStream(32);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.StartMatch);
        bw.Write(mapId);
        bw.Write((byte)Math.Clamp(roundsToWin, 1, 99));
        return ms.ToArray();
    }

    public static (string MapId, int RoundsToWin) ReadStartMatch(BinaryReader br)
    {
        return (ReadBoundedString(br, 64), Math.Clamp((int)br.ReadByte(), 1, 99));
    }

    public static byte[] WriteClientInput(InputFrame frame, int sequence)
    {
        Span<(int Sequence, int Tick, InputButtons Buttons)> single = stackalloc (int, int, InputButtons)[1];
        single[0] = (sequence, frame.Tick, frame.Buttons);
        return WriteClientInputBatch(frame.PlayerId, single);
    }

    /// <summary>
    /// Writes up to 4 recent input entries (ordered oldest -> newest) in a single tiny UDP datagram
    /// so 1-2 dropped packets never lose an edge-triggered Jump/Melee/Fire/Dive/Double-Tap tap.
    /// </summary>
    public static byte[] WriteClientInputBatch(int playerId, ReadOnlySpan<(int Sequence, int Tick, InputButtons Buttons)> entries)
    {
        int count = Math.Clamp(entries.Length, 1, MaxInputBatch);
        var ms = RentStream(32);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.ClientInput);
        bw.Write(playerId);
        bw.Write((byte)count);
        for (int i = entries.Length - count; i < entries.Length; i++)
        {
            bw.Write(entries[i].Sequence);
            bw.Write(entries[i].Tick);
            bw.Write((ushort)entries[i].Buttons);
        }
        return ms.ToArray();
    }

    public static (int PlayerId, List<(int Sequence, int Tick, InputButtons Buttons)> Entries) ReadClientInputBatch(BinaryReader br)
    {
        int pid = br.ReadInt32();
        int count = Math.Clamp((int)br.ReadByte(), 0, MaxInputBatch);
        var list = new List<(int, int, InputButtons)>(count);
        for (int i = 0; i < count; i++)
        {
            int seq = br.ReadInt32();
            int tick = br.ReadInt32();
            var btns = (InputButtons)br.ReadUInt16();
            list.Add((seq, tick, btns));
        }
        return (pid, list);
    }

    public static (InputFrame Frame, int Sequence) ReadClientInput(BinaryReader br)
    {
        var (pid, entries) = ReadClientInputBatch(br);
        if (entries.Count == 0)
            return (new InputFrame(0, pid, InputButtons.None), -1);
        var last = entries[^1];
        return (new InputFrame(last.Tick, pid, last.Buttons), last.Sequence);
    }

    private static byte InternPalette(string? s, Dictionary<string, byte> map, List<string> list)
    {
        s ??= string.Empty;
        if (map.TryGetValue(s, out byte idx))
            return idx;
        if (list.Count >= MaxPaletteStrings)
            return 0;
        byte next = (byte)list.Count;
        map[s] = next;
        list.Add(s);
        return next;
    }

    public static byte[] WriteWorldSnapshot(WorldSnapshot snap)
    {
        var palMap = t_paletteMap ??= new Dictionary<string, byte>(64, StringComparer.Ordinal);
        var palList = t_paletteList ??= new List<string>(64);
        palMap.Clear();
        palList.Clear();
        InternPalette(string.Empty, palMap, palList); // index 0 = empty string

        int pCount = Math.Min(snap.Players.Count, MaxPlayersPerPacket);
        for (int i = 0; i < pCount; i++)
        {
            var p = snap.Players[i];
            InternPalette(p.Animation, palMap, palList);
            InternPalette(p.RangeWeaponId, palMap, palList);
            InternPalette(p.MeleeWeaponId, palMap, palList);
            InternPalette(p.ThrowableWeaponId, palMap, palList);
            InternPalette(p.PowerupWeaponId, palMap, palList);
        }

        int bCount = Math.Min(snap.Bodies.Count, MaxBodiesPerPacket);
        for (int i = 0; i < bCount; i++)
        {
            InternPalette(snap.Bodies[i].PremadeType, palMap, palList);
        }

        var ms = RentStream(1024);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.WorldSnapshot);
        bw.Write(snap.Tick);
        bw.Write(snap.StateHash);
        bw.Write(snap.RoundNumber);
        bw.Write(snap.RoundsToWin);
        bw.Write((byte)snap.Phase);
        bw.Write(snap.CountdownTicks);
        bw.Write(snap.LastWinnerPlayerId);
        bw.Write(snap.LastWinnerTeam);
        bw.Write(snap.Slowmo);
        bw.Write(snap.SlowmoBrightness);
        bw.Write((short)Math.Clamp(Math.Round(snap.ShakeX * 100f), short.MinValue, short.MaxValue));
        bw.Write((short)Math.Clamp(Math.Round(snap.ShakeY * 100f), short.MinValue, short.MaxValue));

        // Per-packet string palette (mod-safe & cuts repeated CRATE/BARREL/IDLE strings to 1 byte each)
        bw.Write((byte)(palList.Count - 1));
        for (int i = 1; i < palList.Count; i++)
            bw.Write(palList[i]);

        bw.Write((byte)pCount);
        for (int i = 0; i < pCount; i++)
        {
            var p = snap.Players[i];
            bw.Write(p.PlayerId);
            bw.Write(p.Name);
            bw.Write(p.CharacterIndex);
            bw.Write(p.Team);
            bw.Write(p.PosX);
            bw.Write(p.PosY);
            bw.Write(p.MidPosY);
            bw.Write((short)Math.Clamp(Math.Round(p.Hp * 10f), -1000, 10000));
            bw.Write((short)Math.Clamp(Math.Round(p.BarHp * 10f), -1000, 10000));
            bw.Write((byte)Math.Clamp(Math.Round(p.SprintEnergy * 2.5f), 0, 255));
            bw.Write((byte)Math.Clamp(Math.Round(p.PlayerHeight), 0, 255));
            bw.Write((byte)Math.Clamp(Math.Round(p.BurnState), 0, 255));
            bw.Write((short)Math.Clamp(Math.Round(p.CurrentAimPitch * 100f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(p.HelpRotation * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(p.GrabRotation * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(p.AimSquareX * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(p.AimSquareY * 10f), short.MinValue, short.MaxValue));
            bw.Write((byte)Math.Clamp(Math.Round(p.Alpha * 255f), 0, 255));
            bw.Write((ushort)p.Flags);
            bw.Write(InternPalette(p.Animation, palMap, palList));
            bw.Write(p.AnimFrame);
            bw.Write(p.WeaponFrameNr);
            bw.Write(InternPalette(p.RangeWeaponId, palMap, palList));
            bw.Write(p.RangeAmmo);
            bw.Write(InternPalette(p.MeleeWeaponId, palMap, palList));
            bw.Write(InternPalette(p.ThrowableWeaponId, palMap, palList));
            bw.Write(p.ThrowableAmmo);
            bw.Write(InternPalette(p.PowerupWeaponId, palMap, palList));
            bw.Write(p.IndicationWeaponBodyId);
            bw.Write(p.Kills);
            bw.Write(p.Wins);
            int lCount = Math.Min(p.LaserPoints.Count, 8);
            bw.Write((byte)lCount);
            for (int k = 0; k < lCount; k++)
            {
                bw.Write(p.LaserPoints[k].X);
                bw.Write(p.LaserPoints[k].Y);
            }
        }

        bw.Write((ushort)bCount);
        for (int i = 0; i < bCount; i++)
        {
            var b = snap.Bodies[i];
            bw.Write(b.Id);
            bw.Write(InternPalette(b.PremadeType, palMap, palList));
            bw.Write((short)Math.Clamp(Math.Round(b.PosX * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(b.PosY * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(b.AngleRad * 1000f), short.MinValue, short.MaxValue));
            bw.Write((byte)Math.Clamp(Math.Round(b.WidthPx), 1, 255));
            bw.Write((byte)Math.Clamp(Math.Round(b.HeightPx), 1, 255));
            bw.Write(b.VisualFrame);
            bw.Write((byte)Math.Clamp(Math.Round(b.VisualAlpha * 255f), 0, 255));
            bw.Write((byte)b.Flags);
        }

        int prCount = Math.Min(snap.Projectiles.Count, MaxProjectilesPerPacket);
        bw.Write((ushort)prCount);
        for (int i = 0; i < prCount; i++)
        {
            var pr = snap.Projectiles[i];
            bw.Write(pr.Id);
            bw.Write(pr.IsRocket);
            bw.Write(pr.PrevX);
            bw.Write(pr.PrevY);
            bw.Write(pr.PosX);
            bw.Write(pr.PosY);
            bw.Write(pr.AngleDeg);
        }

        int fCount = Math.Min(snap.Fires.Count, MaxFiresPerPacket);
        bw.Write((ushort)fCount);
        for (int i = 0; i < fCount; i++)
        {
            var f = snap.Fires[i];
            bw.Write(f.Id);
            bw.Write((short)Math.Clamp(Math.Round(f.PosX * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(f.PosY * 10f), short.MinValue, short.MaxValue));
            byte fireFlags = (byte)(f.PlayerBurnRank & 0x03);
            if (f.IsFlamethrower) fireFlags |= 1 << 2;
            if (f.InAir) fireFlags |= 1 << 3;
            bw.Write(fireFlags);
            bw.Write((byte)Math.Clamp(Math.Round(f.Radius * 10f), 1, 255));
        }

        int rCount = Math.Min(snap.Ropes.Count, MaxRopesPerPacket);
        bw.Write((byte)rCount);
        for (int i = 0; i < rCount; i++)
        {
            var r = snap.Ropes[i];
            bw.Write((short)Math.Clamp(Math.Round(r.X1 * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(r.Y1 * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(r.X2 * 10f), short.MinValue, short.MaxValue));
            bw.Write((short)Math.Clamp(Math.Round(r.Y2 * 10f), short.MinValue, short.MaxValue));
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
            LastWinnerTeam = br.ReadSByte(),
            Slowmo = br.ReadSingle(),
            SlowmoBrightness = br.ReadSingle(),
            ShakeX = br.ReadInt16() / 100f,
            ShakeY = br.ReadInt16() / 100f
        };

        int palEntries = br.ReadByte();
        var palette = new string[palEntries + 1];
        palette[0] = string.Empty;
        for (int i = 1; i <= palEntries; i++)
            palette[i] = ReadBoundedString(br, 64);

        static string Lookup(string[] pal, byte idx) => idx < pal.Length ? pal[idx] : string.Empty;

        int pCount = Math.Min((int)br.ReadByte(), MaxPlayersPerPacket);
        for (int i = 0; i < pCount; i++)
        {
            var p = new SnapshotPlayer
            {
                PlayerId = br.ReadInt32(),
                Name = ReadBoundedString(br, 32),
                CharacterIndex = Math.Clamp(br.ReadByte(), (byte)1, (byte)8),
                Team = Math.Clamp(br.ReadByte(), (byte)0, (byte)4),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                MidPosY = br.ReadSingle(),
                Hp = br.ReadInt16() / 10f,
                BarHp = br.ReadInt16() / 10f,
                SprintEnergy = br.ReadByte() / 2.5f,
                PlayerHeight = br.ReadByte(),
                BurnState = br.ReadByte(),
                CurrentAimPitch = br.ReadInt16() / 100f,
                HelpRotation = br.ReadInt16() / 10f,
                GrabRotation = br.ReadInt16() / 10f,
                AimSquareX = br.ReadInt16() / 10f,
                AimSquareY = br.ReadInt16() / 10f,
                Alpha = br.ReadByte() / 255f,
                Flags = (SnapshotPlayerFlags)br.ReadUInt16(),
                Animation = Lookup(palette, br.ReadByte()),
                AnimFrame = br.ReadByte(),
                WeaponFrameNr = br.ReadByte(),
                RangeWeaponId = Lookup(palette, br.ReadByte()),
                RangeAmmo = br.ReadInt16(),
                MeleeWeaponId = Lookup(palette, br.ReadByte()),
                ThrowableWeaponId = Lookup(palette, br.ReadByte()),
                ThrowableAmmo = br.ReadByte(),
                PowerupWeaponId = Lookup(palette, br.ReadByte()),
                IndicationWeaponBodyId = br.ReadInt32(),
                Kills = br.ReadInt16(),
                Wins = br.ReadInt16()
            };
            int lCount = Math.Min((int)br.ReadByte(), 8);
            for (int k = 0; k < lCount; k++)
                p.LaserPoints.Add((br.ReadSingle(), br.ReadSingle()));
            snap.Players.Add(p);
        }

        int bCount = Math.Min((int)br.ReadUInt16(), MaxBodiesPerPacket);
        for (int i = 0; i < bCount; i++)
        {
            snap.Bodies.Add(new SnapshotBody
            {
                Id = br.ReadInt32(),
                PremadeType = Lookup(palette, br.ReadByte()),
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

        int prCount = Math.Min((int)br.ReadUInt16(), MaxProjectilesPerPacket);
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

        int fCount = Math.Min((int)br.ReadUInt16(), MaxFiresPerPacket);
        for (int i = 0; i < fCount; i++)
        {
            int fid = br.ReadInt32();
            float fx = br.ReadInt16() / 10f;
            float fy = br.ReadInt16() / 10f;
            byte fireFlags = br.ReadByte();
            float rad = br.ReadByte() / 10f;
            snap.Fires.Add(new SnapshotFire
            {
                Id = fid,
                PosX = fx,
                PosY = fy,
                PlayerBurnRank = (byte)(fireFlags & 0x03),
                IsFlamethrower = (fireFlags & (1 << 2)) != 0,
                InAir = (fireFlags & (1 << 3)) != 0,
                Radius = rad
            });
        }

        int rCount = Math.Min((int)br.ReadByte(), MaxRopesPerPacket);
        for (int i = 0; i < rCount; i++)
        {
            snap.Ropes.Add(new SnapshotRope
            {
                X1 = br.ReadInt16() / 10f,
                Y1 = br.ReadInt16() / 10f,
                X2 = br.ReadInt16() / 10f,
                Y2 = br.ReadInt16() / 10f
            });
        }

        return snap;
    }

    public static byte[] WriteReliableEvents(IReadOnlyList<SimEvent> events)
    {
        var ms = RentStream(256);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.ReliableEvents);
        int count = Math.Min(events.Count, MaxEventsPerPacket);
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
        int count = Math.Min((int)br.ReadByte(), MaxEventsPerPacket);
        var list = new List<SimEvent>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(new SimEvent
            {
                Tick = br.ReadInt32(),
                Kind = (SimEventKind)br.ReadByte(),
                Name = ReadBoundedString(br, 64),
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
