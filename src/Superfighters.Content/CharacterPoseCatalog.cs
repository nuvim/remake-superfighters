using Superfighters.Content.Models;

namespace Superfighters.Content;

/// <summary>
/// Represents one canonical unique pose rectangle shared across all 8 aligned 600x400 Flash fighter atlases.
/// All 55 animations (307 timeline frames) reuse exactly 73 unique micro-poses (<= 32x29 px).
/// </summary>
public sealed class CharacterPoseEntry
{
    public int Index { get; init; } // 1..73
    public string Id => $"pose_{Index:D2}";
    public int SrcX { get; init; }
    public int SrcY { get; init; }
    public int SrcW { get; init; }
    public int SrcH { get; init; }
    public double DstX { get; init; }
    public double DstY { get; init; }
    public bool IsWeaponLayer { get; init; }
    public string PrimaryLabel { get; init; } = "IDLE";
    public int PrimaryFrame { get; init; } = 1;
    public string Category { get; init; } = "Base";
    public List<string> UsedByLabels { get; } = new();
    public List<string> UsedByLabelFrames { get; } = new();
}

/// <summary>
/// Deterministic catalog mapping the 55 Flash character animation labels onto their 73 unique atlas poses.
/// Pure C# (zero graphics dependencies) shared by client rendering, SVG exporter, Character Studio, and tests.
/// </summary>
public sealed class CharacterPoseCatalog
{
    public static readonly string[] BuiltInSpriteKeys =
    {
        "player_johnny",
        "player_boris",
        "player_agent",
        "player_billy",
        "player_scott",
        "player_funnyman",
        "player_mac",
        "player_jeff"
    };

    private static readonly string[] PreferredLabelOrder =
    {
        "IDLE", "RUN", "SPRINT", "JUMP", "FALL_F", "FALL_B", "KNEEL", "COVER",
        "ROLL", "DIVE", "SLIDE", "CLIMB", "STAGGER", "STUN_01", "STUN_02", "KNOCKDOWN",
        "GRABBED", "DEATH_KNEEL", "ROCKET_RIDE_L", "ROCKET_RIDE_R",
        "PUNCH_01", "PUNCH_02", "PUNCH_03", "KICK", "JUMPKICK", "THROW",
        "MACHETE_01", "MACHETE_02", "MACHETE_03",
        "AXE_01", "AXE_02", "AXE_03",
        "SWORD_01", "SWORD_02", "SWORD_03",
        "START_PISTOL", "AIM_PISTOL", "START_MAGNUM", "AIM_MAGNUM",
        "START_UZI", "AIM_UZI", "START_SHOTGUN", "AIM_SHOTGUN",
        "START_RIFLE", "AIM_RIFLE", "START_SNIPER", "AIM_SNIPER",
        "START_FLAMETHROWER", "AIM_FLAMETHROWER", "START_BAZOOKA", "AIM_BAZOOKA",
        "AIM_GRENADE", "AIM_MOLOTOV", "AIM_TURN"
    };

    private readonly List<CharacterPoseEntry> _poses = new();
    private readonly Dictionary<string, CharacterPoseEntry> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int SrcX, int SrcY), CharacterPoseEntry> _byOrigin = new();
    private readonly Dictionary<string, int> _builtInBitmapIds = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<CharacterPoseEntry> Poses => _poses;
    public IReadOnlyDictionary<string, int> BuiltInBitmapIds => _builtInBitmapIds;

    public static CharacterPoseCatalog Build(SpriteDatabase db)
    {
        var catalog = new CharacterPoseCatalog();
        if (db.Characters.Count == 0 || db.SubSprites.Count == 0)
            return catalog;

        // Discover the 600x400 bitmap ID for each built-in character (509, 230, 1022, 1232, 1373, 1546, 1687, 1828)
        foreach (string key in BuiltInSpriteKeys)
        {
            if (!db.Characters.TryGetValue(key, out var cs)) continue;
            int bmp = FindPrimaryBitmapId(db, cs);
            if (bmp > 0)
                catalog._builtInBitmapIds[key] = bmp;
        }

        if (!db.Characters.TryGetValue("player_johnny", out var johnny))
            return catalog;

        // Track maximum width/height across all 8 fighters at each (SrcX, SrcY) origin
        // (handles the single 2px width diff on AIM_FLAMETHROWER#1: 25x13 vs 23x13 cleanly).
        var maxSizeByOrigin = new Dictionary<(int X, int Y), (int W, int H)>();
        foreach (string key in BuiltInSpriteKeys)
        {
            if (!db.Characters.TryGetValue(key, out var cs)) continue;
            foreach (var lbl in cs.Labels.Values)
            {
                foreach (var sub in EnumerateSubSprites(db, lbl))
                {
                    foreach (var fr in sub.Sub.Frames)
                    {
                        if (fr.Slices == null) continue;
                        foreach (var sl in fr.Slices)
                        {
                            var orig = (sl.SrcX, sl.SrcY);
                            if (maxSizeByOrigin.TryGetValue(orig, out var prev))
                                maxSizeByOrigin[orig] = (Math.Max(prev.W, sl.SrcW), Math.Max(prev.H, sl.SrcH));
                            else
                                maxSizeByOrigin[orig] = (sl.SrcW, sl.SrcH);
                        }
                    }
                }
            }
        }

        // Order labels intuitively so IDLE/RUN/PUNCH appear first
        var orderedLabels = new List<string>(johnny.Labels.Count);
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pref in PreferredLabelOrder)
        {
            if (johnny.Labels.ContainsKey(pref) && seenLabels.Add(pref))
                orderedLabels.Add(pref);
        }
        foreach (string lbl in johnny.Labels.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (seenLabels.Add(lbl))
                orderedLabels.Add(lbl);
        }

        foreach (string label in orderedLabels)
        {
            var lblDef = johnny.Labels[label];
            foreach (var (sub, isWeapon) in EnumerateSubSprites(db, lblDef))
            {
                for (int fi = 0; fi < sub.Frames.Count; fi++)
                {
                    var slices = sub.Frames[fi].Slices;
                    if (slices == null) continue;
                    int frameNum = fi + 1;
                    string lfTag = $"{label}#{frameNum}";

                    foreach (var sl in slices)
                    {
                        var orig = (sl.SrcX, sl.SrcY);
                        if (!catalog._byOrigin.TryGetValue(orig, out var entry))
                        {
                            var (mw, mh) = maxSizeByOrigin.GetValueOrDefault(orig, (sl.SrcW, sl.SrcH));
                            entry = new CharacterPoseEntry
                            {
                                Index = catalog._poses.Count + 1,
                                SrcX = sl.SrcX,
                                SrcY = sl.SrcY,
                                SrcW = mw,
                                SrcH = mh,
                                DstX = sl.DstX,
                                DstY = sl.DstY,
                                IsWeaponLayer = isWeapon,
                                PrimaryLabel = label,
                                PrimaryFrame = frameNum,
                                Category = CategorizeLabel(label, isWeapon)
                            };
                            catalog._poses.Add(entry);
                            catalog._byOrigin[orig] = entry;
                            catalog._byId[entry.Id] = entry;
                            catalog._byId[entry.Index.ToString()] = entry;
                        }

                        if (!entry.UsedByLabels.Contains(label, StringComparer.OrdinalIgnoreCase))
                            entry.UsedByLabels.Add(label);
                        if (!entry.UsedByLabelFrames.Contains(lfTag, StringComparer.OrdinalIgnoreCase))
                            entry.UsedByLabelFrames.Add(lfTag);
                    }
                }
            }
        }

        return catalog;
    }

    public bool TryGetById(string idOrNumber, out CharacterPoseEntry entry)
    {
        entry = null!;
        if (string.IsNullOrWhiteSpace(idOrNumber)) return false;
        string trimmed = idOrNumber.Trim();
        if (_byId.TryGetValue(trimmed, out var found))
        {
            entry = found;
            return true;
        }
        if (trimmed.StartsWith("pose_", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(trimmed[5..], out int num) &&
            num >= 1 && num <= _poses.Count)
        {
            entry = _poses[num - 1];
            return true;
        }
        if (int.TryParse(trimmed, out int rawNum) && rawNum >= 1 && rawNum <= _poses.Count)
        {
            entry = _poses[rawNum - 1];
            return true;
        }
        return false;
    }

    public bool TryGetByOrigin(int srcX, int srcY, out CharacterPoseEntry entry) =>
        _byOrigin.TryGetValue((srcX, srcY), out entry!);

    /// <summary>
    /// Resolves which built-in fighter sprite key ("player_johnny".."player_jeff", or "none") provides pixels
    /// for a given canonical pose on a custom character.
    /// Priority: explicit pose_NN / NN -> LABEL#frame -> LABEL -> BaseCharacter -> SpriteKey -> player_johnny.
    /// </summary>
    public static string ResolvePoseBaseKey(CharacterDef def, CharacterPoseEntry pose, SpriteDatabase? db = null)
    {
        if (def.PoseBases is { Count: > 0 })
        {
            if (TryLookupNormalized(def.PoseBases, pose.Id, out string? byPose))
                return byPose!;
            if (TryLookupNormalized(def.PoseBases, pose.Index.ToString(), out string? byNum))
                return byNum!;
            if (TryLookupNormalized(def.PoseBases, pose.Index.ToString("D2"), out string? byPad))
                return byPad!;

            string primaryLf = $"{pose.PrimaryLabel}#{pose.PrimaryFrame}";
            if (TryLookupNormalized(def.PoseBases, primaryLf, out string? byPrimaryLf))
                return byPrimaryLf!;
            if (TryLookupNormalized(def.PoseBases, pose.PrimaryLabel, out string? byPrimaryLbl))
                return byPrimaryLbl!;

            foreach (string lf in pose.UsedByLabelFrames)
            {
                if (TryLookupNormalized(def.PoseBases, lf, out string? byLf))
                    return byLf!;
            }
            foreach (string lbl in pose.UsedByLabels)
            {
                if (TryLookupNormalized(def.PoseBases, lbl, out string? byLbl))
                    return byLbl!;
            }
        }

        return def.ResolveBaseSpriteKey(db);
    }

    /// <summary>
    /// Checks if a character explicitly assigns a different base fighter to a specific animation label/frame
    /// (prevents aliasing when two labels share the same underlying atlas slice).
    /// </summary>
    public static string? ResolveExplicitLabelBaseKey(CharacterDef def, string label, int frame)
    {
        if (def.PoseBases == null || def.PoseBases.Count == 0)
            return null;

        string upper = label.ToUpperInvariant();
        if (TryLookupNormalized(def.PoseBases, $"{upper}#{Math.Max(1, frame)}", out string? lfVal))
            return lfVal;
        if (TryLookupNormalized(def.PoseBases, upper, out string? lVal))
            return lVal;
        return null;
    }

    private static bool TryLookupNormalized(Dictionary<string, string> map, string key, out string? normalized)
    {
        normalized = null;
        foreach (var kv in map)
        {
            if (!kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            string? n = CharacterDef.NormalizeBuiltInKey(kv.Value);
            if (!string.IsNullOrEmpty(n))
            {
                normalized = n;
                return true;
            }
        }
        return false;
    }

    private static string CategorizeLabel(string label, bool isWeapon)
    {
        if (isWeapon || label.StartsWith("AIM_", StringComparison.Ordinal) || label.StartsWith("START_", StringComparison.Ordinal))
            return "Armas";
        if (label.StartsWith("PUNCH_", StringComparison.Ordinal) || label is "KICK" or "JUMPKICK" or "THROW")
            return "Combate";
        if (label.StartsWith("MACHETE_", StringComparison.Ordinal) || label.StartsWith("AXE_", StringComparison.Ordinal) || label.StartsWith("SWORD_", StringComparison.Ordinal))
            return "Melee";
        if (label is "STAGGER" or "STUN_01" or "STUN_02" or "KNOCKDOWN" or "GRABBED" or "DEATH_KNEEL" or "ROCKET_RIDE_L" or "ROCKET_RIDE_R")
            return "Reacoes";
        return "Movimento";
    }

    private static int FindPrimaryBitmapId(SpriteDatabase db, CharacterSpriteDef cs)
    {
        foreach (var lbl in cs.Labels.Values)
        {
            foreach (var (sub, _) in EnumerateSubSprites(db, lbl))
            {
                foreach (var fr in sub.Frames)
                {
                    if (fr.Slices == null) continue;
                    foreach (var sl in fr.Slices)
                        if (sl.BitmapId > 0) return sl.BitmapId;
                }
            }
        }
        return 0;
    }

    private static IEnumerable<(SubSpriteDef Sub, bool IsWeapon)> EnumerateSubSprites(SpriteDatabase db, AnimationLabelDef lbl)
    {
        if (lbl.Layers.Count > 0)
        {
            foreach (var layer in lbl.Layers.OrderBy(l => l.Depth))
            {
                if (!db.SubSprites.TryGetValue(layer.ChildId.ToString(), out var sub)) continue;
                bool isWpn = string.Equals(layer.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase);
                yield return (sub, isWpn);
                if (sub.HelpMcChildId.HasValue && db.SubSprites.TryGetValue(sub.HelpMcChildId.Value.ToString(), out var helpSub))
                    yield return (helpSub, isWpn);
                if (sub.DollChildId.HasValue && db.SubSprites.TryGetValue(sub.DollChildId.Value.ToString(), out var dollSub))
                    yield return (dollSub, isWpn);
            }
            yield break;
        }

        if (lbl.ChildId.HasValue && db.SubSprites.TryGetValue(lbl.ChildId.Value.ToString(), out var single))
        {
            bool isWpn = string.Equals(lbl.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase);
            yield return (single, isWpn);
            if (single.HelpMcChildId.HasValue && db.SubSprites.TryGetValue(single.HelpMcChildId.Value.ToString(), out var helpSub))
                yield return (helpSub, isWpn);
            if (single.DollChildId.HasValue && db.SubSprites.TryGetValue(single.DollChildId.Value.ToString(), out var dollSub))
                yield return (dollSub, isWpn);
        }
    }
}
