namespace Superfighters.Content.Models;

public sealed class ModManifest
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Priority { get; set; } = 100;
    public bool Enabled { get; set; } = true;
    public string TargetVersion { get; set; } = string.Empty;
    public string MinGameVersion { get; set; } = string.Empty;
    public bool RequiresDeluxeRules { get; set; }
    public List<string> Capabilities { get; set; } = new();
    public List<string> Dependencies { get; set; } = new();
}

public sealed class ModLoadOrderConfig
{
    public List<string> Order { get; set; } = new();
    public List<string> Disabled { get; set; } = new();
}
