namespace Superfighters.Content.Models;

/// <summary>
/// Data-driven mapping from Flash effect names (Code/Handler/Effects.as) to original
/// exported Flash PNG sprite folders and animation playback parameters.
/// </summary>
public sealed class EffectSpriteDef
{
    public string Key { get; set; } = string.Empty;
    public List<string> VariantFolders { get; set; } = new();
    public int FrameCount { get; set; } = 1;
    public int StartFrame { get; set; } = 1;
    public double Fps { get; set; } = 24.0;
    public double Scale { get; set; } = 1.0;
    public double Alpha { get; set; } = 1.0;
    public bool Loop { get; set; }
    public bool FadeOut { get; set; }
    public int? FixedFrame { get; set; }
}
