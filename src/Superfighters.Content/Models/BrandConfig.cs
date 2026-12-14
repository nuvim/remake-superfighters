namespace Superfighters.Content.Models;

/// <summary>
/// Configurable brand identity &amp; IP-contingency ("Botão de Emergência") manifest.
/// Loaded from <c>content/base/brand.json</c> and overridable by any mod layer without
/// altering the deterministic gameplay <c>ContentHash</c>.
/// </summary>
public sealed class BrandConfig
{
    public string GameName { get; set; } = "Superfighters Remake";
    public string WindowTitleTemplate { get; set; } = "{GameName} {Version} — C# (.NET 8)";
    public string BadgeLabel { get; set; } = "REMAKE";
    public string LogoAssetPath { get; set; } = "images/3.png";
    public string DefaultRoomName { get; set; } = "Sala Superfighters";
    public string SaveFolderName { get; set; } = "Superfighters";
    public string Credits { get; set; } = "Non-commercial fan remake honoring MythoLogic Interactive's Superfighters (2011).";
    public bool EmergencyRebrandActive { get; set; }

    public string FormatWindowTitle(string version)
    {
        string name = string.IsNullOrWhiteSpace(GameName) ? "Superfighters Remake" : GameName;
        string template = string.IsNullOrWhiteSpace(WindowTitleTemplate) ? "{GameName} {Version}" : WindowTitleTemplate;
        return template.Replace("{GameName}", name).Replace("{Version}", version);
    }
}
