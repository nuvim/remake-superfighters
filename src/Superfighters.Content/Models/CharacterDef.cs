namespace Superfighters.Content.Models;

public sealed class CharacterPaletteDef
{
    public string? Skin { get; set; }
    public string? Hair { get; set; }
    public string? Gloves { get; set; }
    public string? Shades { get; set; }
    public string? Torso { get; set; }
    public string? Sleeves { get; set; }
    public string? Detail { get; set; }
    public string? Outline { get; set; }

    public bool HasAnyColor =>
        !string.IsNullOrWhiteSpace(Skin) ||
        !string.IsNullOrWhiteSpace(Hair) ||
        !string.IsNullOrWhiteSpace(Gloves) ||
        !string.IsNullOrWhiteSpace(Shades) ||
        !string.IsNullOrWhiteSpace(Torso) ||
        !string.IsNullOrWhiteSpace(Sleeves) ||
        !string.IsNullOrWhiteSpace(Detail) ||
        !string.IsNullOrWhiteSpace(Outline);

    public CharacterPaletteDef Clone() => new()
    {
        Skin = Skin,
        Hair = Hair,
        Gloves = Gloves,
        Shades = Shades,
        Torso = Torso,
        Sleeves = Sleeves,
        Detail = Detail,
        Outline = Outline
    };
}

/// <summary>
/// Modular SFD-style cosmetic piece overrides composited at runtime from the 8 aligned built-in
/// atlases (zero PNGs on disk, works across all 77 canonical poses and all 55 Flash animations).
/// </summary>
public sealed class CharacterCosmeticsDef
{
    /// <summary>Default (inherit base) | Bald | BillyCap | JeffHat</summary>
    public string? HeadGear { get; set; }
    /// <summary>Default (inherit base) | Clean | AgentShades | FunnymanFace</summary>
    public string? FaceGear { get; set; }
    /// <summary>Default (inherit base) | Tank | Vest | Suit | ClownSuit | Jacket | Coat</summary>
    public string? TorsoStyle { get; set; }
    /// <summary>Default (inherit base) | Bare | Sleeves | Cuffed</summary>
    public string? ArmsStyle { get; set; }
    /// <summary>Default (inherit base) | Bare | Gloves</summary>
    public string? HandsStyle { get; set; }

    public bool HasAnyCosmetic =>
        !string.IsNullOrWhiteSpace(HeadGear) ||
        !string.IsNullOrWhiteSpace(FaceGear) ||
        !string.IsNullOrWhiteSpace(TorsoStyle) ||
        !string.IsNullOrWhiteSpace(ArmsStyle) ||
        !string.IsNullOrWhiteSpace(HandsStyle);

    public CharacterCosmeticsDef Clone() => new()
    {
        HeadGear = HeadGear,
        FaceGear = FaceGear,
        TorsoStyle = TorsoStyle,
        ArmsStyle = ArmsStyle,
        HandsStyle = HandsStyle
    };
}

public sealed class CharacterDef
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SpriteKey { get; set; } = string.Empty;
    public string SpriteFolder { get; set; } = string.Empty;
    public bool LockedByDefault { get; set; }
    public double Brightness { get; set; } = 0.05;

    /// <summary>
    /// Optional base character key/name/id (defaults to "player_johnny" for custom characters).
    /// Enables creating new fighters (#9..#255) by inheriting all 55 Flash animations without duplicating atlases.
    /// </summary>
    public string? BaseCharacter { get; set; }

    /// <summary>
    /// Optional per-pose or per-animation base fighter overrides.
    /// Keys may be canonical pose IDs ("pose_01".."pose_73"), numeric ("1".."73"),
    /// animation labels ("PUNCH_01"), or label+frame ("IDLE#2").
    /// Values may be "player_boris", "boris", "2", or "none"/"empty" for a blank canvas pose.
    /// </summary>
    public Dictionary<string, string>? PoseBases { get; set; }

    /// <summary>
    /// Optional SFD-style semantic recolor palette applied at runtime with zero PNG generation.
    /// </summary>
    public CharacterPaletteDef? Palette { get; set; }

    /// <summary>
    /// Optional modular SFD-style cosmetic pieces (cap, hat, shades, clown face, jackets, cuffs, gloves)
    /// extracted from the 8 aligned built-in atlases with zero PNG generation.
    /// </summary>
    public CharacterCosmeticsDef? Cosmetics { get; set; }

    /// <summary>
    /// Marks user/mod-authored fighters created via Character Studio or the in-game customizer.
    /// </summary>
    public bool IsCustom { get; set; }

    /// <summary>
    /// Optional author metadata shown in Character Studio.
    /// </summary>
    public string? Author { get; set; }

    public bool HasCustomAppearance =>
        IsCustom ||
        !string.IsNullOrWhiteSpace(BaseCharacter) ||
        (PoseBases is { Count: > 0 }) ||
        (Palette?.HasAnyColor == true) ||
        (Cosmetics?.HasAnyCosmetic == true);

    public string ResolveBaseSpriteKey(SpriteDatabase? db = null)
    {
        string? normalized = NormalizeBuiltInKey(BaseCharacter);
        if (!string.IsNullOrEmpty(normalized))
            return normalized;

        if (!string.IsNullOrWhiteSpace(SpriteKey) &&
            (db == null || db.Characters.ContainsKey(SpriteKey)))
        {
            string? ownBuiltIn = NormalizeBuiltInKey(SpriteKey);
            if (!string.IsNullOrEmpty(ownBuiltIn))
                return ownBuiltIn;
            if (db != null && db.Characters.ContainsKey(SpriteKey))
                return SpriteKey;
        }

        return "player_johnny";
    }

    public static string? NormalizeBuiltInKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string t = raw.Trim().ToLowerInvariant().Replace(' ', '_');
        return t switch
        {
            "1" or "johnny" or "player_johnny" or "character_1" => "player_johnny",
            "2" or "boris" or "player_boris" or "character_2" => "player_boris",
            "3" or "agent" or "player_agent" or "character_3" => "player_agent",
            "4" or "billy" or "player_billy" or "character_4" => "player_billy",
            "5" or "scott" or "player_scott" or "character_5" => "player_scott",
            "6" or "funnyman" or "player_funnyman" or "character_6" => "player_funnyman",
            "7" or "mac" or "player_mac" or "character_7" => "player_mac",
            "8" or "jeff" or "player_jeff" or "character_8" => "player_jeff",
            "none" or "empty" or "blank" or "0" => "none",
            _ => null
        };
    }

    public static int BuiltInSpriteKeyToId(string? spriteKey) => NormalizeBuiltInKey(spriteKey) switch
    {
        "player_johnny" => 1,
        "player_boris" => 2,
        "player_agent" => 3,
        "player_billy" => 4,
        "player_scott" => 5,
        "player_funnyman" => 6,
        "player_mac" => 7,
        "player_jeff" => 8,
        _ => 1
    };
}

public sealed class SpriteMatrixDef
{
    public double X { get; set; }
    public double Y { get; set; }
    public double ScaleX { get; set; } = 1.0;
    public double ScaleY { get; set; } = 1.0;
    public double Rotation { get; set; }
}

public sealed class AnimationLayerDef
{
    public int Depth { get; set; }
    public int ChildId { get; set; }
    public string? ChildName { get; set; }
    public SpriteMatrixDef? Matrix { get; set; }
}

public sealed class AnimationLabelDef
{
    public int FrameNumber { get; set; }
    public int? ChildId { get; set; }
    public string? ChildName { get; set; }
    public SpriteMatrixDef? Matrix { get; set; }
    public List<AnimationLayerDef> Layers { get; set; } = new();
}

public sealed class CharacterSpriteDef
{
    public int SpriteId { get; set; }
    public int FrameCount { get; set; }
    public Dictionary<string, AnimationLabelDef> Labels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AtlasSliceDef
{
    public int BitmapId { get; set; }
    public int SrcX { get; set; }
    public int SrcY { get; set; }
    public int SrcW { get; set; }
    public int SrcH { get; set; }
    public double DstX { get; set; }
    public double DstY { get; set; }
    public double DstW { get; set; }
    public double DstH { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
}

public sealed class FrameOffsetDef
{
    public double X { get; set; }
    public double Y { get; set; }
    public List<AtlasSliceDef>? Slices { get; set; }
}

public sealed class WeaponSocketsDef
{
    public FrameOffsetDef? FireCenter { get; set; }
    public FrameOffsetDef? LazerCenter { get; set; }
    public FrameOffsetDef? AimPosition { get; set; }
    public FrameOffsetDef? MuzzleCenter { get; set; }
    public FrameOffsetDef? ShellCenter { get; set; }
}

public sealed class SubSpriteDef
{
    public int SpriteId { get; set; }
    public string DirName { get; set; } = string.Empty;
    public int FrameCount { get; set; }
    public string BasePath { get; set; } = string.Empty;
    public double OffsetX { get; set; }
    public double OffsetY { get; set; }
    public double BoundsWidth { get; set; }
    public double BoundsHeight { get; set; }
    public int? HelpMcChildId { get; set; }
    public double HelpMcX { get; set; }
    public double HelpMcY { get; set; }
    public int? DollChildId { get; set; }
    public double DollX { get; set; }
    public double DollY { get; set; }
    public WeaponSocketsDef? Sockets { get; set; }
    public List<FrameOffsetDef> Frames { get; set; } = new();
}

public sealed class SpriteDatabase
{
    public string GeneratedAt { get; set; } = string.Empty;
    public Dictionary<string, CharacterSpriteDef> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, SubSpriteDef> SubSprites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
