namespace Superfighters.Content.Models;

/// <summary>
/// Optional anim.json placed inside a readable folder-based animation override, e.g.:
///   mods/my-mod/sprites/characters/boris/IDLE/anim.json
///   assets/custom/characters/boris/LEDGE_GRAB/anim.json
/// </summary>
public sealed class LooseAnimManifest
{
    /// <summary>Horizontal pivot relative to frame left (in px when NormalizedAnchor=false, or 0..1 when true).</summary>
    public double AnchorX { get; set; } = 0.5;

    /// <summary>Vertical pivot relative to frame top (feet anchor: 1.0 when NormalizedAnchor=true, or px when false).</summary>
    public double AnchorY { get; set; } = 1.0;

    /// <summary>When true, AnchorX/AnchorY are fractions of frame width/height (default 0.5, 1.0 = bottom-center feet).</summary>
    public bool NormalizedAnchor { get; set; } = true;

    /// <summary>Optional display scale multiplier (default 1.0 = 1:1 Flash world pixel).</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>Optional author metadata for frame rate & looping (used by custom v2.0 animations).</summary>
    public double Fps { get; set; } = 24.0;
    public bool Loop { get; set; }

    /// <summary>Optional fallback label if a dependent skin/overlay lacks this animation.</summary>
    public string? FallbackLabel { get; set; }

    /// <summary>Optional weapon/hand sockets relative to the anchor.</summary>
    public WeaponSocketsDef? Sockets { get; set; }
}

/// <summary>
/// Character-level summary exported by --export-sprites for artists and modders.
/// </summary>
public sealed class ExportedCharacterManifest
{
    public int CharacterId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string SpriteKey { get; set; } = string.Empty;
    public Dictionary<string, int> Animations { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string[] ReservedV2Animations { get; set; } =
    {
        "LEDGE_GRAB",
        "LEDGE_CLIMB",
        "THROW_WEAPON",
        "BLOCK_IDLE",
        "BLOCK_HIT",
        "DISARMED"
    };
}

public readonly record struct PackedAtlasRect(int PageIndex, int X, int Y, int Width, int Height);

/// <summary>
/// Deterministic, headless shelf-based rectangle packer used to bundle loose mod/custom PNGs
/// into compact GPU atlas pages with 1px padding (zero texture bleed, zero extra draw calls).
/// </summary>
public sealed class SpriteAtlasShelfPacker
{
    private readonly int _pageSize;
    private readonly int _padding;
    private int _pageIndex;
    private int _cursorX;
    private int _cursorY;
    private int _shelfHeight;

    public int PageSize => _pageSize;
    public int PageCount { get; private set; }

    public SpriteAtlasShelfPacker(int pageSize = 1024, int padding = 1)
    {
        _pageSize = Math.Clamp(pageSize, 64, 4096);
        _padding = Math.Max(0, padding);
        Reset();
    }

    public void Reset()
    {
        _pageIndex = 0;
        _cursorX = _padding;
        _cursorY = _padding;
        _shelfHeight = 0;
        PageCount = 0;
    }

    public bool TryPack(int width, int height, out PackedAtlasRect rect)
    {
        if (width <= 0 || height <= 0 || width + _padding * 2 > _pageSize || height + _padding * 2 > _pageSize)
        {
            rect = default;
            return false;
        }

        if (PageCount == 0)
            PageCount = 1;

        if (_cursorX + width + _padding > _pageSize)
        {
            _cursorX = _padding;
            _cursorY += _shelfHeight + _padding;
            _shelfHeight = 0;
        }

        if (_cursorY + height + _padding > _pageSize)
        {
            _pageIndex++;
            PageCount = _pageIndex + 1;
            _cursorX = _padding;
            _cursorY = _padding;
            _shelfHeight = 0;
        }

        rect = new PackedAtlasRect(_pageIndex, _cursorX, _cursorY, width, height);
        _cursorX += width + _padding;
        if (height > _shelfHeight)
            _shelfHeight = height;
        return true;
    }

    /// <summary>
    /// Standard fallback chain so future v2.0 animation labels gracefully render on classic skins
    /// that haven't drawn custom sprites for them yet.
    /// </summary>
    public static string ResolveFallbackLabel(string animationLabel)
    {
        if (string.IsNullOrWhiteSpace(animationLabel)) return "IDLE";
        return animationLabel.ToUpperInvariant() switch
        {
            "LEDGE_GRAB" or "LEDGE_HANG" => "CLIMB",
            "LEDGE_CLIMB" => "JUMP",
            "THROW_WEAPON" or "THROW_ITEM" => "THROW",
            "BLOCK" or "BLOCK_IDLE" or "BLOCK_HIT" => "COVER",
            "DISARMED" or "STAGGER" => "STAGGER_01",
            _ => "IDLE"
        };
    }
}
