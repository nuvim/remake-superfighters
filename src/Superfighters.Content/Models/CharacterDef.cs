namespace Superfighters.Content.Models;

public sealed class CharacterDef
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SpriteKey { get; set; } = string.Empty;
    public string SpriteFolder { get; set; } = string.Empty;
    public bool LockedByDefault { get; set; }
    public double Brightness { get; set; } = 0.05;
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
