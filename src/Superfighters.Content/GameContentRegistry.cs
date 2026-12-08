using Superfighters.Content.Models;

namespace Superfighters.Content;

public sealed class GameContentRegistry
{
    public List<ModManifest> LoadedMods { get; } = new();
    public List<string> Warnings { get; } = new();
    public string ContentHash { get; internal set; } = string.Empty;

    public Dictionary<string, WeaponDef> Weapons { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, MapDef> Maps { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, CharacterDef> Characters { get; } = new();
    public Dictionary<string, CharacterDef> CharactersByKey { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, MaterialDef> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PremadeObjectDef> PremadeObjects { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SoundTableDef SoundTable { get; internal set; } = new();
    public Dictionary<string, SoundGroupDef> SoundGroups { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, EffectSpriteDef> Effects { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SpriteDatabase SpriteDatabase { get; internal set; } = new();

    // Ordered highest priority first (mods override base, base overrides decompiled/assets)
    private readonly List<string> _assetSearchRoots = new();

    public IReadOnlyList<string> AssetSearchRoots => _assetSearchRoots;

    public void AddAssetSearchRoot(string rootPath)
    {
        if (!string.IsNullOrWhiteSpace(rootPath) && Directory.Exists(rootPath))
        {
            _assetSearchRoots.Insert(0, Path.GetFullPath(rootPath));
        }
    }

    public string? ResolveAssetPath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;

        string normalized = relativePath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
        if (normalized.StartsWith("assets" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.Substring("assets".Length + 1);
        }

        foreach (string root in _assetSearchRoots)
        {
            string direct = Path.Combine(root, normalized);
            if (File.Exists(direct))
                return direct;

            string underAssets = Path.Combine(root, "assets", normalized);
            if (File.Exists(underAssets))
                return underAssets;
        }

        return null;
    }

    public MaterialDef GetMaterialOrDefault(string? materialName)
    {
        if (!string.IsNullOrWhiteSpace(materialName) && Materials.TryGetValue(materialName, out var found))
            return found;
        if (Materials.TryGetValue("GROUND", out var ground))
            return ground;
        return new MaterialDef { Type = "GROUND", Density = 1, Friction = 0.5, Restitution = 0.2 };
    }
}
