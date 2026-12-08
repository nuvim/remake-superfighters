namespace Superfighters.Content.Models;

public sealed class SoundGroupDef
{
    public string Key { get; set; } = string.Empty;
    public double Volume { get; set; } = 1.0;
    public bool IsMighty { get; set; }
    public List<string> Files { get; set; } = new();
}

public sealed class SoundTableDef
{
    public double DefaultEffectVolume { get; set; } = 0.8;
    public string MenuMusic { get; set; } = string.Empty;
    public string AmbientMusic { get; set; } = string.Empty;
    public List<SoundGroupDef> Groups { get; set; } = new();
}
