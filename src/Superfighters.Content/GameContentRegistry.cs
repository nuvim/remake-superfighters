using Superfighters.Content.Models;

namespace Superfighters.Content;

public sealed class GameContentRegistry
{
    public List<ModManifest> LoadedMods { get; } = new();
    public List<string> Warnings { get; } = new();
    public string ContentHash { get; internal set; } = string.Empty;
    public BrandConfig Brand { get; internal set; } = new();

    internal ModManifest? BaseManifest { get; set; }
    internal Dictionary<int, CharacterDef> BaseCharacters { get; } = new();
    internal string? FallbackAssetsDir { get; set; }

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

    internal void ClearAssetSearchRoots() => _assetSearchRoots.Clear();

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

    public int[] GetSortedCharacterIds()
    {
        if (Characters.Count == 0)
            return new[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        return Characters.Keys.OrderBy(id => id).ToArray();
    }

    public int ClampCharacterId(int candidate)
    {
        if (Characters.ContainsKey(candidate))
            return candidate;
        if (Characters.Count == 0)
            return Math.Clamp(candidate, 1, 8);
        return Characters.Keys.OrderBy(id => id).First();
    }

    public int AllocateNextCustomCharacterId()
    {
        int next = 9;
        while (Characters.ContainsKey(next) && next < 255)
            next++;
        return next;
    }

    /// <summary>
    /// Hot-reloads character definitions, loaded mod manifests, asset search roots, and ContentHash
    /// from a freshly loaded registry so newly saved custom characters appear immediately without restart.
    /// </summary>
    public void ReplaceCharactersAndModStateFrom(GameContentRegistry fresh)
    {
        Characters.Clear();
        foreach (var kv in fresh.Characters) Characters[kv.Key] = kv.Value;

        CharactersByKey.Clear();
        foreach (var kv in fresh.CharactersByKey) CharactersByKey[kv.Key] = kv.Value;

        LoadedMods.Clear();
        LoadedMods.AddRange(fresh.LoadedMods);

        _assetSearchRoots.Clear();
        _assetSearchRoots.AddRange(fresh._assetSearchRoots);

        ContentHash = fresh.ContentHash;
    }
}
