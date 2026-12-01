using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Superfighters.Content.Models;

namespace Superfighters.Content;

public sealed class ModLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public GameContentRegistry Load(string contentBaseDir, string? modsDir = null, string? fallbackAssetsDir = null)
    {
        var registry = new GameContentRegistry();

        if (!string.IsNullOrWhiteSpace(fallbackAssetsDir))
        {
            registry.AddAssetSearchRoot(fallbackAssetsDir);
        }

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        if (Directory.Exists(contentBaseDir))
        {
            LoadLayer(contentBaseDir, registry, sha, isBase: true);
        }
        else
        {
            registry.Warnings.Add($"Base content directory not found: {contentBaseDir}");
        }

        if (!string.IsNullOrWhiteSpace(modsDir) && Directory.Exists(modsDir))
        {
            var modDirs = DiscoverOrderedMods(modsDir);
            foreach (string modDir in modDirs)
            {
                LoadLayer(modDir, registry, sha, isBase: false);
            }
        }

        registry.ContentHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        return registry;
    }

    private static List<string> DiscoverOrderedMods(string modsDir)
    {
        ModLoadOrderConfig? loadOrder = null;
        string orderPath = Path.Combine(modsDir, "load_order.json");
        if (File.Exists(orderPath))
        {
            try
            {
                loadOrder = JsonSerializer.Deserialize<ModLoadOrderConfig>(File.ReadAllText(orderPath), JsonOptions);
            }
            catch
            {
                // Keep default discovery order if load_order.json is malformed
            }
        }

        var disabled = new HashSet<string>(loadOrder?.Disabled ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var explicitOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (loadOrder != null)
        {
            for (int i = 0; i < loadOrder.Order.Count; i++)
            {
                explicitOrder[loadOrder.Order[i]] = i;
            }
        }

        var candidates = new List<(string Dir, ModManifest Manifest)>();
        foreach (string dir in Directory.GetDirectories(modsDir))
        {
            string folderName = Path.GetFileName(dir);
            if (folderName.StartsWith('.'))
                continue;

            string manifestPath = Path.Combine(dir, "mod.json");
            if (!File.Exists(manifestPath))
                continue;

            var manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(manifestPath), JsonOptions);
            if (manifest == null || !manifest.Enabled)
                continue;

            if (string.IsNullOrWhiteSpace(manifest.Id))
                manifest.Id = folderName;

            if (disabled.Contains(manifest.Id) || disabled.Contains(folderName))
                continue;

            candidates.Add((dir, manifest));
        }

        return candidates
            .OrderBy(c => explicitOrder.TryGetValue(c.Manifest.Id, out int idx) ? idx : int.MaxValue)
            .ThenBy(c => c.Manifest.Priority)
            .ThenBy(c => c.Manifest.Id, StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Dir)
            .ToList();
    }

    private static void LoadLayer(string layerDir, GameContentRegistry registry, IncrementalHash sha, bool isBase)
    {
        registry.AddAssetSearchRoot(layerDir);

        string manifestPath = Path.Combine(layerDir, "mod.json");
        ModManifest manifest;
        if (File.Exists(manifestPath))
        {
            byte[] raw = File.ReadAllBytes(manifestPath);
            HashFile(sha, manifestPath, raw);
            manifest = JsonSerializer.Deserialize<ModManifest>(raw, JsonOptions) ?? new ModManifest();
        }
        else
        {
            manifest = new ModManifest
            {
                Id = isBase ? "base-superfighters" : Path.GetFileName(layerDir),
                Name = isBase ? "Superfighters Base" : Path.GetFileName(layerDir),
                Version = "1.0.0"
            };
        }

        if (string.IsNullOrWhiteSpace(manifest.Id))
            manifest.Id = Path.GetFileName(layerDir);

        registry.LoadedMods.Add(manifest);

        LoadDirectoryJson<MaterialDef>(Path.Combine(layerDir, "materials"), "materials", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Type))
                registry.Materials[item.Type] = item;
        }, fileFilter: f => !Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));

        LoadDirectoryJson<PremadeObjectDef>(Path.Combine(layerDir, "materials"), "premade_objects", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Type))
                registry.PremadeObjects[item.Type] = item;
        }, fileFilter: f => Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));

        LoadDirectoryJson<WeaponDef>(Path.Combine(layerDir, "weapons"), "weapons", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Id))
                registry.Weapons[item.Id] = item;
        });

        LoadDirectoryJson<CharacterDef>(Path.Combine(layerDir, "characters"), "characters", sha, registry, (item) =>
        {
            if (item.Id > 0)
                registry.Characters[item.Id] = item;
            if (!string.IsNullOrWhiteSpace(item.Key))
                registry.CharactersByKey[item.Key] = item;
        }, fileFilter: f => !Path.GetFileName(f).Contains("sprite_database", StringComparison.OrdinalIgnoreCase));

        string spriteDbPath = Path.Combine(layerDir, "characters", "sprite_database.json");
        if (File.Exists(spriteDbPath))
        {
            byte[] raw = File.ReadAllBytes(spriteDbPath);
            HashFile(sha, spriteDbPath, raw);
            var db = JsonSerializer.Deserialize<SpriteDatabase>(raw, JsonOptions);
            if (db != null)
            {
                MergeSpriteDatabase(registry.SpriteDatabase, db);
            }
        }

        LoadDirectoryJson<MapDef>(Path.Combine(layerDir, "maps"), "maps", sha, registry, (item) =>
        {
            string key = !string.IsNullOrWhiteSpace(item.Id) ? item.Id : item.MapName;
            if (!string.IsNullOrWhiteSpace(key))
                registry.Maps[key] = item;
        }, fileFilter: f => !Path.GetFileName(f).EndsWith("_raw.json", StringComparison.OrdinalIgnoreCase));

        LoadDirectoryJson<EffectSpriteDef>(Path.Combine(layerDir, "effects"), "effects", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Key))
                registry.Effects[item.Key] = item;
        });

        string soundsDir = Path.Combine(layerDir, "sounds");
        if (Directory.Exists(soundsDir))
        {
            foreach (string file in Directory.GetFiles(soundsDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                byte[] raw = File.ReadAllBytes(file);
                HashFile(sha, file, raw);
                try
                {
                    var table = JsonSerializer.Deserialize<SoundTableDef>(raw, JsonOptions);
                    if (table != null)
                    {
                        MergeSoundTable(registry, table);
                    }
                }
                catch (Exception ex)
                {
                    registry.Warnings.Add($"Failed to parse sound file {file}: {ex.Message}");
                }
            }
        }
    }

    private static void LoadDirectoryJson<T>(
        string directory,
        string label,
        IncrementalHash sha,
        GameContentRegistry registry,
        Action<T> register,
        Func<string, bool>? fileFilter = null)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (string file in Directory.GetFiles(directory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (fileFilter != null && !fileFilter(file))
                continue;

            byte[] raw = File.ReadAllBytes(file);
            HashFile(sha, file, raw);

            try
            {
                using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });

                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    var list = JsonSerializer.Deserialize<List<T>>(raw, JsonOptions);
                    if (list != null)
                    {
                        foreach (var item in list)
                            register(item);
                    }
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var single = JsonSerializer.Deserialize<T>(raw, JsonOptions);
                    if (single != null)
                        register(single);
                }
            }
            catch (Exception ex)
            {
                registry.Warnings.Add($"Failed to parse {label} file {file}: {ex.Message}");
            }
        }
    }

    private static void MergeSpriteDatabase(SpriteDatabase target, SpriteDatabase incoming)
    {
        if (!string.IsNullOrWhiteSpace(incoming.GeneratedAt))
            target.GeneratedAt = incoming.GeneratedAt;

        foreach (var kv in incoming.Characters)
            target.Characters[kv.Key] = kv.Value;

        foreach (var kv in incoming.SubSprites)
            target.SubSprites[kv.Key] = kv.Value;
    }

    private static void MergeSoundTable(GameContentRegistry registry, SoundTableDef incoming)
    {
        if (!string.IsNullOrWhiteSpace(incoming.MenuMusic))
            registry.SoundTable.MenuMusic = incoming.MenuMusic;
        if (!string.IsNullOrWhiteSpace(incoming.AmbientMusic))
            registry.SoundTable.AmbientMusic = incoming.AmbientMusic;
        if (incoming.DefaultEffectVolume > 0)
            registry.SoundTable.DefaultEffectVolume = incoming.DefaultEffectVolume;

        foreach (var group in incoming.Groups)
        {
            if (!string.IsNullOrWhiteSpace(group.Key))
            {
                registry.SoundGroups[group.Key] = group;
            }
        }

        registry.SoundTable.Groups = registry.SoundGroups.Values.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void HashFile(IncrementalHash sha, string filePath, byte[] bytes)
    {
        sha.AppendData(Encoding.UTF8.GetBytes(Path.GetFileName(filePath)));
        sha.AppendData(bytes);
    }
}
