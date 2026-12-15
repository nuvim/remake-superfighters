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
    public const ushort ProtocolVersion = 4;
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
    [ThreadStatic]
    private static List<SnapshotBody>? t_bodyFilterScratch;
    [ThreadStatic]
    private static Dictionary<int, SnapshotBody>? t_baseBodyMap;
    [ThreadStatic]
    private static HashSet<int>? t_currBodyIdSet;
    [ThreadStatic]
    private static List<int>? t_removedBodyIdsScratch;
    [ThreadStatic]
    private static List<SnapshotBody>? t_changedBodiesScratch;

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
        bw.Write((byte)Math.Clamp(characterIndex, 1, 255));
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
        byte lobbyFlags = 0;
        if (lobby.MatchRunning) lobbyFlags |= 1 << 0;
        if (lobby.GiveDefaultStartLoadout) lobbyFlags |= 1 << 1;
        lobbyFlags |= (byte)(((int)lobby.BotDifficulty & 0x3) << 2);
        bw.Write(lobbyFlags);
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
            if (p.IsBot)
            {
                roleFlags |= 1 << 2;
                roleFlags |= 1 << 3; // Per-bot individual difficulty packed in bits 4..5 (Protocol v4 compatible)
                roleFlags |= (byte)(((int)p.BotDifficulty & 0x3) << 4);
            }
            bw.Write(roleFlags);
            bw.Write((short)Math.Clamp(p.PingMs, 0, short.MaxValue));
        }
        return ms.ToArray();
    }

    public static LobbyStateSnapshot ReadLobbyUpdate(BinaryReader br)
    {
        string roomName = ReadBoundedString(br, 48);
        string mapId = ReadBoundedString(br, 64);
        int roundsToWin = Math.Clamp((int)br.ReadByte(), 1, 99);
        byte lobbyFlags = br.ReadByte();
        var lobby = new LobbyStateSnapshot
        {
            RoomName = roomName,
            MapId = mapId,
            RoundsToWin = roundsToWin,
            MatchRunning = (lobbyFlags & (1 << 0)) != 0,
            GiveDefaultStartLoadout = (lobbyFlags & (1 << 1)) != 0,
            BotDifficulty = (BotDifficultyPreset)((lobbyFlags >> 2) & 0x3)
        };
        int count = Math.Min((int)br.ReadByte(), MaxPlayersPerPacket);
        for (int i = 0; i < count; i++)
        {
            int pid = br.ReadInt32();
            string name = ReadBoundedString(br, 32);
            int charIdx = Math.Clamp((int)br.ReadByte(), 1, 255);
            int team = Math.Clamp((int)br.ReadByte(), 0, 4);
            byte roleFlags = br.ReadByte();
            int ping = br.ReadInt16();
            bool isBot = (roleFlags & (1 << 2)) != 0;
            BotDifficultyPreset botDiff = (roleFlags & (1 << 3)) != 0
                ? (BotDifficultyPreset)((roleFlags >> 4) & 0x3)
                : lobby.BotDifficulty;
            lobby.Players.Add(new LobbyPlayerInfo
            {
                PlayerId = pid,
                Name = name,
                CharacterIndex = charIdx,
                Team = team,
                Ready = (roleFlags & (1 << 0)) != 0,
                IsHost = (roleFlags & (1 << 1)) != 0,
                IsBot = isBot,
                BotDifficulty = botDiff,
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
        bw.Write((byte)Math.Clamp(characterIndex, 1, 255));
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
        var (buf, len) = WriteClientInputBatchBuffer(playerId, entries);
        return buf.AsSpan(0, len).ToArray();
    }

    public static (byte[] Buffer, int Length) WriteClientInputBatchBuffer(int playerId, ReadOnlySpan<(int Sequence, int Tick, InputButtons Buttons)> entries)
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
        bw.Flush();
        return (ms.GetBuffer(), (int)ms.Length);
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

    public static byte[] WriteRequestKeyframe(int lastKnownTick)
    {
        var ms = RentStream(8);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.RequestKeyframe);
        bw.Write(lastKnownTick);
        return ms.ToArray();
    }

    public static int ReadRequestKeyframe(BinaryReader br) => br.ReadInt32();

    private static List<SnapshotBody> FilterBodiesForWire(IReadOnlyList<SnapshotBody> bodies, int maxDebris)
    {
        var list = t_bodyFilterScratch ??= new List<SnapshotBody>(64);
        list.Clear();
        int debrisCount = 0;
        int limit = Math.Min(bodies.Count, MaxBodiesPerPacket);
        // Walk forward for normal bodies and newest debris (reverse-counting keeps most recent visible shards)
        int totalDebris = 0;
        if (maxDebris < MaxBodiesPerPacket)
        {
            for (int i = 0; i < limit; i++)
                if ((bodies[i].Flags & SnapshotBodyFlags.IsDebris) != 0)
                    totalDebris++;
        }
        int skipDebris = Math.Max(0, totalDebris - Math.Max(0, maxDebris));
        for (int i = 0; i < limit; i++)
        {
            var b = bodies[i];
            if ((b.Flags & SnapshotBodyFlags.IsDebris) != 0)
            {
                if (maxDebris <= 0 || b.VisualAlpha < 0.08f) continue;
                if (skipDebris > 0) { skipDebris--; continue; }
                if (debrisCount >= maxDebris) continue;
                debrisCount++;
            }
            list.Add(b);
        }
        return list;
    }

    private static short QuantPos(float v) => (short)Math.Clamp(Math.Round(v * 10f), short.MinValue, short.MaxValue);
    private static short QuantAng(float v) => (short)Math.Clamp(Math.Round(v * 1000f), short.MinValue, short.MaxValue);
    private static byte QuantByte(float v, float scale = 1f, int min = 0) => (byte)Math.Clamp(Math.Round(v * scale), min, 255);

    private static bool BodyDiffers(SnapshotBody a, SnapshotBody b)
    {
        if (a.Flags != b.Flags || a.VisualFrame != b.VisualFrame) return true;
        if (Math.Abs(QuantPos(a.PosX) - QuantPos(b.PosX)) > 1) return true; // >= 0.2 px
        if (Math.Abs(QuantPos(a.PosY) - QuantPos(b.PosY)) > 1) return true;
        if (Math.Abs(QuantAng(a.AngleRad) - QuantAng(b.AngleRad)) > 8) return true; // ~0.008 rad (~0.45 deg)
        if (Math.Abs(QuantByte(a.VisualAlpha, 255f) - QuantByte(b.VisualAlpha, 255f)) > 3) return true;
        if (QuantByte(a.WidthPx, 1f, 1) != QuantByte(b.WidthPx, 1f, 1)) return true;
        if (QuantByte(a.HeightPx, 1f, 1) != QuantByte(b.HeightPx, 1f, 1)) return true;
        if (!string.Equals(a.PremadeType, b.PremadeType, StringComparison.Ordinal)) return true;
        return false;
    }

    public static byte[] WriteWorldSnapshot(WorldSnapshot snap, int maxDebris = MaxBodiesPerPacket)
    {
        var (buf, len) = WriteWorldSnapshotBuffer(snap, maxDebris);
        return buf.AsSpan(0, len).ToArray();
    }

    public static (byte[] Buffer, int Length) WriteWorldSnapshotBuffer(WorldSnapshot snap, int maxDebris = MaxBodiesPerPacket)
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

        var bodies = maxDebris < MaxBodiesPerPacket ? FilterBodiesForWire(snap.Bodies, maxDebris) : snap.Bodies;
        int bCount = Math.Min(bodies.Count, MaxBodiesPerPacket);
        for (int i = 0; i < bCount; i++)
        {
            InternPalette(bodies[i].PremadeType, palMap, palList);
        }

        var ms = RentStream(1024);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.WorldSnapshot);
        WriteHeaderAndPlayers(bw, snap.Tick, snap.StateHash, snap.RoundNumber, snap.RoundsToWin, snap.Phase,
            snap.CountdownTicks, snap.LastWinnerPlayerId, snap.LastWinnerTeam, snap.Slowmo, snap.SlowmoBrightness,
            snap.ShakeX, snap.ShakeY, snap.Players, pCount, palMap, palList);

        bw.Write((ushort)bCount);
        for (int i = 0; i < bCount; i++)
            WriteBody(bw, bodies[i], palMap, palList);

        WriteProjectilesFiresRopes(bw, snap.Projectiles, snap.Fires, snap.Ropes);
        bw.Flush();
        return (ms.GetBuffer(), (int)ms.Length);
    }

    /// <summary>
    /// Writes a compact keyframe-relative delta snapshot containing full Players/Projectiles/Fires/Ropes
    /// and ONLY bodies that changed, spawned, or were removed relative to <paramref name="baseline"/>.
    /// Typical payload shrinks from ~1,050-1,845 B down to ~180-350 B (well under UDP MTU).
    /// </summary>
    public static byte[] WriteWorldSnapshotDelta(WorldSnapshot baseline, WorldSnapshot current, int maxDebris = 12)
    {
        var (buf, len) = WriteWorldSnapshotDeltaBuffer(baseline, current, maxDebris);
        return buf.AsSpan(0, len).ToArray();
    }

    public static (byte[] Buffer, int Length) WriteWorldSnapshotDeltaBuffer(WorldSnapshot baseline, WorldSnapshot current, int maxDebris = 12)
    {
        var baseMap = t_baseBodyMap ??= new Dictionary<int, SnapshotBody>(64);
        var currIds = t_currBodyIdSet ??= new HashSet<int>(64);
        var removed = t_removedBodyIdsScratch ??= new List<int>(16);
        var changed = t_changedBodiesScratch ??= new List<SnapshotBody>(16);
        baseMap.Clear();
        currIds.Clear();
        removed.Clear();
        changed.Clear();

        for (int i = 0; i < baseline.Bodies.Count; i++)
        {
            var bb = baseline.Bodies[i];
            baseMap[bb.Id] = bb;
        }

        var filteredCurr = FilterBodiesForWire(current.Bodies, maxDebris);
        for (int i = 0; i < filteredCurr.Count; i++)
        {
            var cb = filteredCurr[i];
            currIds.Add(cb.Id);
            if (!baseMap.TryGetValue(cb.Id, out var bb) || BodyDiffers(bb, cb))
                changed.Add(cb);
        }

        for (int i = 0; i < baseline.Bodies.Count; i++)
        {
            int bid = baseline.Bodies[i].Id;
            if (!currIds.Contains(bid))
                removed.Add(bid);
        }

        var palMap = t_paletteMap ??= new Dictionary<string, byte>(64, StringComparer.Ordinal);
        var palList = t_paletteList ??= new List<string>(64);
        palMap.Clear();
        palList.Clear();
        InternPalette(string.Empty, palMap, palList);

        int pCount = Math.Min(current.Players.Count, MaxPlayersPerPacket);
        for (int i = 0; i < pCount; i++)
        {
            var p = current.Players[i];
            InternPalette(p.Animation, palMap, palList);
            InternPalette(p.RangeWeaponId, palMap, palList);
            InternPalette(p.MeleeWeaponId, palMap, palList);
            InternPalette(p.ThrowableWeaponId, palMap, palList);
            InternPalette(p.PowerupWeaponId, palMap, palList);
        }
        int cCount = Math.Min(changed.Count, MaxBodiesPerPacket);
        for (int i = 0; i < cCount; i++)
            InternPalette(changed[i].PremadeType, palMap, palList);

        var ms = RentStream(512);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write((byte)NetPacketType.WorldSnapshotDelta);
        bw.Write(baseline.Tick);
        WriteHeaderAndPlayers(bw, current.Tick, current.StateHash, current.RoundNumber, current.RoundsToWin, current.Phase,
            current.CountdownTicks, current.LastWinnerPlayerId, current.LastWinnerTeam, current.Slowmo, current.SlowmoBrightness,
            current.ShakeX, current.ShakeY, current.Players, pCount, palMap, palList);

        bw.Write((ushort)cCount);
        for (int i = 0; i < cCount; i++)
            WriteBody(bw, changed[i], palMap, palList);

        int rmCount = Math.Min(removed.Count, MaxBodiesPerPacket);
        bw.Write((ushort)rmCount);
        for (int i = 0; i < rmCount; i++)
            bw.Write(removed[i]);

        WriteProjectilesFiresRopes(bw, current.Projectiles, current.Fires, current.Ropes);
        bw.Flush();
        return (ms.GetBuffer(), (int)ms.Length);
    }

    private static void WriteHeaderAndPlayers(
        BinaryWriter bw,
        int tick, ulong stateHash, byte roundNumber, byte roundsToWin, RoundPhase phase,
        byte countdownTicks, sbyte lastWinnerPlayerId, sbyte lastWinnerTeam,
        float slowmo, float slowmoBrightness, float shakeX, float shakeY,
        IReadOnlyList<SnapshotPlayer> players, int pCount,
        Dictionary<string, byte> palMap, List<string> palList)
    {
        bw.Write(tick);
        bw.Write(stateHash);
        bw.Write(roundNumber);
        bw.Write(roundsToWin);
        bw.Write((byte)phase);
        bw.Write(countdownTicks);
        bw.Write(lastWinnerPlayerId);
        bw.Write(lastWinnerTeam);
        bw.Write(slowmo);
        bw.Write(slowmoBrightness);
        bw.Write((short)Math.Clamp(Math.Round(shakeX * 100f), short.MinValue, short.MaxValue));
        bw.Write((short)Math.Clamp(Math.Round(shakeY * 100f), short.MinValue, short.MaxValue));

        // Per-packet string palette (mod-safe & cuts repeated CRATE/BARREL/IDLE strings to 1 byte each)
        bw.Write((byte)(palList.Count - 1));
        for (int i = 1; i < palList.Count; i++)
            bw.Write(palList[i]);

        bw.Write((byte)pCount);
        for (int i = 0; i < pCount; i++)
        {
            var p = players[i];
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
    }

    private static void WriteBody(BinaryWriter bw, SnapshotBody b, Dictionary<string, byte> palMap, List<string> palList)
    {
        bw.Write(b.Id);
        bw.Write(InternPalette(b.PremadeType, palMap, palList));
        bw.Write(QuantPos(b.PosX));
        bw.Write(QuantPos(b.PosY));
        bw.Write(QuantAng(b.AngleRad));
        bw.Write(QuantByte(b.WidthPx, 1f, 1));
        bw.Write(QuantByte(b.HeightPx, 1f, 1));
        bw.Write(b.VisualFrame);
        bw.Write(QuantByte(b.VisualAlpha, 255f));
        bw.Write((byte)b.Flags);
    }

    private static void WriteProjectilesFiresRopes(
        BinaryWriter bw,
        IReadOnlyList<SnapshotProjectile> projectiles,
        IReadOnlyList<SnapshotFire> fires,
        IReadOnlyList<SnapshotRope> ropes)
    {
        int prCount = Math.Min(projectiles.Count, MaxProjectilesPerPacket);
        bw.Write((ushort)prCount);
        for (int i = 0; i < prCount; i++)
        {
            var pr = projectiles[i];
            bw.Write(pr.Id);
            bw.Write(pr.IsRocket);
            bw.Write(pr.PrevX);
            bw.Write(pr.PrevY);
            bw.Write(pr.PosX);
            bw.Write(pr.PosY);
            bw.Write(pr.AngleDeg);
        }

        int fCount = Math.Min(fires.Count, MaxFiresPerPacket);
        bw.Write((ushort)fCount);
        for (int i = 0; i < fCount; i++)
        {
            var f = fires[i];
            bw.Write(f.Id);
            bw.Write(QuantPos(f.PosX));
            bw.Write(QuantPos(f.PosY));
            byte fireFlags = (byte)(f.PlayerBurnRank & 0x03);
            if (f.IsFlamethrower) fireFlags |= 1 << 2;
            if (f.InAir) fireFlags |= 1 << 3;
            bw.Write(fireFlags);
            bw.Write((byte)Math.Clamp(Math.Round(f.Radius * 10f), 1, 255));
        }

        int rCount = Math.Min(ropes.Count, MaxRopesPerPacket);
        bw.Write((byte)rCount);
        for (int i = 0; i < rCount; i++)
        {
            var r = ropes[i];
            bw.Write(QuantPos(r.X1));
            bw.Write(QuantPos(r.Y1));
            bw.Write(QuantPos(r.X2));
            bw.Write(QuantPos(r.Y2));
        }
    }

    public static WorldSnapshot ReadWorldSnapshot(BinaryReader br)
    {
        var snap = new WorldSnapshot();
        var palette = ReadHeaderAndPlayers(br, out int tick, out ulong hash, out byte rnd, out byte rtw, out var phase,
            out byte cd, out sbyte winPid, out sbyte winTeam, out float slowmo, out float slowBright,
            out float shakeX, out float shakeY, snap.Players);
        snap.Tick = tick;
        snap.StateHash = hash;
        snap.RoundNumber = rnd;
        snap.RoundsToWin = rtw;
        snap.Phase = phase;
        snap.CountdownTicks = cd;
        snap.LastWinnerPlayerId = winPid;
        snap.LastWinnerTeam = winTeam;
        snap.Slowmo = slowmo;
        snap.SlowmoBrightness = slowBright;
        snap.ShakeX = shakeX;
        snap.ShakeY = shakeY;

        int bCount = Math.Min((int)br.ReadUInt16(), MaxBodiesPerPacket);
        for (int i = 0; i < bCount; i++)
            snap.Bodies.Add(ReadBody(br, palette));

        ReadProjectilesFiresRopes(br, snap.Projectiles, snap.Fires, snap.Ropes);
        return snap;
    }

    public static WorldSnapshotDelta ReadWorldSnapshotDelta(BinaryReader br)
    {
        var delta = new WorldSnapshotDelta
        {
            BaselineTick = br.ReadInt32()
        };
        var palette = ReadHeaderAndPlayers(br, out int tick, out ulong hash, out byte rnd, out byte rtw, out var phase,
            out byte cd, out sbyte winPid, out sbyte winTeam, out float slowmo, out float slowBright,
            out float shakeX, out float shakeY, delta.Players);
        delta.Tick = tick;
        delta.StateHash = hash;
        delta.RoundNumber = rnd;
        delta.RoundsToWin = rtw;
        delta.Phase = phase;
        delta.CountdownTicks = cd;
        delta.LastWinnerPlayerId = winPid;
        delta.LastWinnerTeam = winTeam;
        delta.Slowmo = slowmo;
        delta.SlowmoBrightness = slowBright;
        delta.ShakeX = shakeX;
        delta.ShakeY = shakeY;

        int cCount = Math.Min((int)br.ReadUInt16(), MaxBodiesPerPacket);
        for (int i = 0; i < cCount; i++)
            delta.ChangedBodies.Add(ReadBody(br, palette));

        int rmCount = Math.Min((int)br.ReadUInt16(), MaxBodiesPerPacket);
        for (int i = 0; i < rmCount; i++)
            delta.RemovedBodyIds.Add(br.ReadInt32());

        ReadProjectilesFiresRopes(br, delta.Projectiles, delta.Fires, delta.Ropes);
        return delta;
    }

    private static string LookupPalette(string[] pal, byte idx) => idx < pal.Length ? pal[idx] : string.Empty;

    private static string[] ReadHeaderAndPlayers(
        BinaryReader br,
        out int tick, out ulong stateHash, out byte roundNumber, out byte roundsToWin, out RoundPhase phase,
        out byte countdownTicks, out sbyte lastWinnerPlayerId, out sbyte lastWinnerTeam,
        out float slowmo, out float slowmoBrightness, out float shakeX, out float shakeY,
        List<SnapshotPlayer> players)
    {
        tick = br.ReadInt32();
        stateHash = br.ReadUInt64();
        roundNumber = br.ReadByte();
        roundsToWin = br.ReadByte();
        phase = (RoundPhase)br.ReadByte();
        countdownTicks = br.ReadByte();
        lastWinnerPlayerId = br.ReadSByte();
        lastWinnerTeam = br.ReadSByte();
        slowmo = br.ReadSingle();
        slowmoBrightness = br.ReadSingle();
        shakeX = br.ReadInt16() / 100f;
        shakeY = br.ReadInt16() / 100f;

        int palEntries = br.ReadByte();
        var palette = new string[palEntries + 1];
        palette[0] = string.Empty;
        for (int i = 1; i <= palEntries; i++)
            palette[i] = ReadBoundedString(br, 64);

        int pCount = Math.Min((int)br.ReadByte(), MaxPlayersPerPacket);
        for (int i = 0; i < pCount; i++)
        {
            var p = new SnapshotPlayer
            {
                PlayerId = br.ReadInt32(),
                Name = ReadBoundedString(br, 32),
                CharacterIndex = Math.Clamp(br.ReadByte(), (byte)1, (byte)255),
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
                Animation = LookupPalette(palette, br.ReadByte()),
                AnimFrame = br.ReadByte(),
                WeaponFrameNr = br.ReadByte(),
                RangeWeaponId = LookupPalette(palette, br.ReadByte()),
                RangeAmmo = br.ReadInt16(),
                MeleeWeaponId = LookupPalette(palette, br.ReadByte()),
                ThrowableWeaponId = LookupPalette(palette, br.ReadByte()),
                ThrowableAmmo = br.ReadByte(),
                PowerupWeaponId = LookupPalette(palette, br.ReadByte()),
                IndicationWeaponBodyId = br.ReadInt32(),
                Kills = br.ReadInt16(),
                Wins = br.ReadInt16()
            };
            int lCount = Math.Min((int)br.ReadByte(), 8);
            for (int k = 0; k < lCount; k++)
                p.LaserPoints.Add((br.ReadSingle(), br.ReadSingle()));
            players.Add(p);
        }

        return palette;
    }

    private static SnapshotBody ReadBody(BinaryReader br, string[] palette)
    {
        return new SnapshotBody
        {
            Id = br.ReadInt32(),
            PremadeType = LookupPalette(palette, br.ReadByte()),
            PosX = br.ReadInt16() / 10f,
            PosY = br.ReadInt16() / 10f,
            AngleRad = br.ReadInt16() / 1000f,
            WidthPx = br.ReadByte(),
            HeightPx = br.ReadByte(),
            VisualFrame = br.ReadByte(),
            VisualAlpha = br.ReadByte() / 255f,
            Flags = (SnapshotBodyFlags)br.ReadByte()
        };
    }

    private static void ReadProjectilesFiresRopes(
        BinaryReader br,
        List<SnapshotProjectile> projectiles,
        List<SnapshotFire> fires,
        List<SnapshotRope> ropes)
    {
        int prCount = Math.Min((int)br.ReadUInt16(), MaxProjectilesPerPacket);
        for (int i = 0; i < prCount; i++)
        {
            projectiles.Add(new SnapshotProjectile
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
            fires.Add(new SnapshotFire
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
            ropes.Add(new SnapshotRope
            {
                X1 = br.ReadInt16() / 10f,
                Y1 = br.ReadInt16() / 10f,
                X2 = br.ReadInt16() / 10f,
                Y2 = br.ReadInt16() / 10f
            });
        }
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
