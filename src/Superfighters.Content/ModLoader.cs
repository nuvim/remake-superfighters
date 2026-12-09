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
            var modDirs = DiscoverOrderedMods(modsDir, registry);
            foreach (string modDir in modDirs)
            {
                LoadLayer(modDir, registry, sha, isBase: false);
            }
        }

        ValidateRegistry(registry);
        registry.ContentHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        return registry;
    }

    private static void ValidateRegistry(GameContentRegistry registry)
    {
        if (registry.Maps.Count == 0)
            registry.Warnings.Add("No maps loaded in content registry.");
        foreach (var kv in registry.Maps)
        {
            if (kv.Value.PlayerSpawns.Count == 0)
                registry.Warnings.Add($"Map '{kv.Key}' defines 0 player spawn points.");
        }
    }

    private static List<string> DiscoverOrderedMods(string modsDir, GameContentRegistry registry)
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

            ModManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<ModManifest>(File.ReadAllText(manifestPath), JsonOptions);
            }
            catch (Exception ex)
            {
                registry.Warnings.Add($"Skipping malformed mod manifest {manifestPath}: {ex.Message}");
                continue;
            }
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
            HashFile(sha, layerDir, manifestPath, raw);
            try
            {
                manifest = JsonSerializer.Deserialize<ModManifest>(raw, JsonOptions) ?? new ModManifest();
            }
            catch (Exception ex)
            {
                registry.Warnings.Add($"Failed to parse manifest {manifestPath}: {ex.Message}");
                manifest = new ModManifest();
            }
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

        LoadDirectoryJson<MaterialDef>(layerDir, Path.Combine(layerDir, "materials"), "materials", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Type))
                registry.Materials[item.Type] = item;
        }, fileFilter: f => !Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));

        LoadDirectoryJson<PremadeObjectDef>(layerDir, Path.Combine(layerDir, "materials"), "premade_objects", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Type))
                registry.PremadeObjects[item.Type] = item;
        }, fileFilter: f => Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));

        LoadDirectoryJson<WeaponDef>(layerDir, Path.Combine(layerDir, "weapons"), "weapons", sha, registry, (item) =>
        {
            if (!string.IsNullOrWhiteSpace(item.Id))
                registry.Weapons[item.Id] = item;
        });

        LoadDirectoryJson<CharacterDef>(layerDir, Path.Combine(layerDir, "characters"), "characters", sha, registry, (item) =>
        {
            if (item.Id is < 1 or > 255)
                return;
            if (string.IsNullOrWhiteSpace(item.Key))
                item.Key = $"CHAR_{item.Id}";
            if (string.IsNullOrWhiteSpace(item.Name))
                item.Name = item.Key;
            if (string.IsNullOrWhiteSpace(item.SpriteKey))
                item.SpriteKey = $"custom_{item.Key.Trim().ToLowerInvariant().Replace(' ', '_')}";
            if (!isBase && item.Id >= 9)
                item.IsCustom = true;
            registry.Characters[item.Id] = item;
            registry.CharactersByKey[item.Key] = item;
        }, fileFilter: f => !Path.GetFileName(f).Contains("sprite_database", StringComparison.OrdinalIgnoreCase));

        // Hash custom .svg sprites inside mod folders so multiplayer detects SVG visual mods accurately
        if (!isBase)
        {
            string modSpritesDir = Path.Combine(layerDir, "sprites");
            if (Directory.Exists(modSpritesDir))
            {
                foreach (string svgFile in Directory.GetFiles(modSpritesDir, "*.svg", SearchOption.AllDirectories)
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    HashFile(sha, layerDir, svgFile, File.ReadAllBytes(svgFile));
                }
            }
        }

        string spriteDbPath = Path.Combine(layerDir, "characters", "sprite_database.json");
        if (File.Exists(spriteDbPath))
        {
            byte[] raw = File.ReadAllBytes(spriteDbPath);
            HashFile(sha, layerDir, spriteDbPath, raw);
            try
            {
                var db = JsonSerializer.Deserialize<SpriteDatabase>(raw, JsonOptions);
                if (db != null)
                {
                    MergeSpriteDatabase(registry.SpriteDatabase, db);
                }
            }
            catch (Exception ex)
            {
                registry.Warnings.Add($"Failed to parse sprite database {spriteDbPath}: {ex.Message}");
            }
        }

        LoadDirectoryJson<MapDef>(layerDir, Path.Combine(layerDir, "maps"), "maps", sha, registry, (item) =>
        {
            string key = !string.IsNullOrWhiteSpace(item.Id) ? item.Id : item.MapName;
            if (!string.IsNullOrWhiteSpace(key))
                registry.Maps[key] = item;
        }, fileFilter: f => !Path.GetFileName(f).EndsWith("_raw.json", StringComparison.OrdinalIgnoreCase));

        LoadDirectoryJson<EffectSpriteDef>(layerDir, Path.Combine(layerDir, "effects"), "effects", sha, registry, (item) =>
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
                HashFile(sha, layerDir, file, raw);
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
        string layerDir,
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
            HashFile(sha, layerDir, file, raw);

            try
            {
                byte firstToken = FindFirstJsonTokenByte(raw);
                if (firstToken == (byte)'[')
                {
                    var list = JsonSerializer.Deserialize<List<T>>(raw, JsonOptions);
                    if (list != null)
                    {
                        foreach (var item in list)
                            register(item);
                    }
                }
                else if (firstToken == (byte)'{')
                {
                    var single = JsonSerializer.Deserialize<T>(raw, JsonOptions);
                    if (single != null)
                        register(single);
                }
                else
                {
                    using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions
                    {
                        CommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true
                    });
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        var list = doc.RootElement.Deserialize<List<T>>(JsonOptions);
                        if (list != null) foreach (var item in list) register(item);
                    }
                    else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        var single = doc.RootElement.Deserialize<T>(JsonOptions);
                        if (single != null) register(single);
                    }
                }
            }
            catch (Exception ex)
            {
                registry.Warnings.Add($"Failed to parse {label} file {file}: {ex.Message}");
            }
        }
    }

    private static byte FindFirstJsonTokenByte(byte[] raw)
    {
        int i = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
        while (i < raw.Length && (raw[i] == (byte)' ' || raw[i] == (byte)'\t' || raw[i] == (byte)'\r' || raw[i] == (byte)'\n'))
            i++;
        return i < raw.Length ? raw[i] : (byte)0;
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

    // Include relative path (avoid cross-folder collisions) & normalize CRLF -> LF (prevent false multiplayer mismatches)
    private static void HashFile(IncrementalHash sha, string layerDir, string filePath, byte[] bytes)
    {
        string rel = Path.GetRelativePath(layerDir, filePath).Replace('\\', '/').ToLowerInvariant();
        sha.AppendData(Encoding.UTF8.GetBytes(rel));
        int start = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            start = 3;

        int segStart = start;
        for (int i = start; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\r')
            {
                if (i > segStart)
                    sha.AppendData(bytes, segStart, i - segStart);
                segStart = i + 1;
            }
        }
        if (bytes.Length > segStart)
            sha.AppendData(bytes, segStart, bytes.Length - segStart);
    }
}
