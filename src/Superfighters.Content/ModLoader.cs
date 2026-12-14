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
            registry.FallbackAssetsDir = fallbackAssetsDir;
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

    /// <summary>
    /// Fast incremental hot-reload for custom character saves/deletions (~5 ms instead of ~800 ms):
    /// avoids re-parsing base maps, weapons, sounds, and the 1.87 MB <c>sprite_database.json</c>
    /// while recomputing the exact byte-identical <see cref="GameContentRegistry.ContentHash"/>.
    /// </summary>
    public void ReloadCharactersIncremental(
        GameContentRegistry registry,
        string contentBaseDir,
        string? modsDir = null,
        string? fallbackAssetsDir = null)
    {
        string? effectiveFallback = !string.IsNullOrWhiteSpace(fallbackAssetsDir)
            ? fallbackAssetsDir
            : registry.FallbackAssetsDir;

        registry.ClearAssetSearchRoots();
        if (!string.IsNullOrWhiteSpace(effectiveFallback))
            registry.AddAssetSearchRoot(effectiveFallback);

        registry.Characters.Clear();
        registry.CharactersByKey.Clear();
        foreach (var kv in registry.BaseCharacters)
        {
            registry.Characters[kv.Key] = kv.Value;
            registry.CharactersByKey[kv.Value.Key] = kv.Value;
        }

        registry.LoadedMods.Clear();
        if (registry.BaseManifest != null)
            registry.LoadedMods.Add(registry.BaseManifest);

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        if (Directory.Exists(contentBaseDir))
        {
            registry.AddAssetSearchRoot(contentBaseDir);
            HashLayerFilesOnly(contentBaseDir, sha, isBase: true);
        }

        if (!string.IsNullOrWhiteSpace(modsDir) && Directory.Exists(modsDir))
        {
            var modDirs = DiscoverOrderedMods(modsDir, registry);
            foreach (string modDir in modDirs)
            {
                ReloadModLayerCharactersAndHash(modDir, registry, sha);
            }
        }

        registry.ContentHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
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
        if (isBase)
            registry.BaseManifest = manifest;

        // Optional brand.json (emergency IP-rebrand manifest) — intentionally excluded from gameplay ContentHash
        LoadBrandFile(layerDir, registry);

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
            if (isBase)
                registry.BaseCharacters[item.Id] = item;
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

    private static void LoadBrandFile(string layerDir, GameContentRegistry registry)
    {
        string brandPath = Path.Combine(layerDir, "brand.json");
        if (!File.Exists(brandPath))
            return;

        try
        {
            var brand = JsonSerializer.Deserialize<BrandConfig>(File.ReadAllBytes(brandPath), JsonOptions);
            if (brand == null)
                return;

            if (!string.IsNullOrWhiteSpace(brand.GameName))
                registry.Brand.GameName = brand.GameName;
            if (!string.IsNullOrWhiteSpace(brand.WindowTitleTemplate))
                registry.Brand.WindowTitleTemplate = brand.WindowTitleTemplate;
            if (!string.IsNullOrWhiteSpace(brand.BadgeLabel))
                registry.Brand.BadgeLabel = brand.BadgeLabel;
            if (!string.IsNullOrWhiteSpace(brand.LogoAssetPath))
                registry.Brand.LogoAssetPath = brand.LogoAssetPath;
            if (!string.IsNullOrWhiteSpace(brand.DefaultRoomName))
                registry.Brand.DefaultRoomName = brand.DefaultRoomName;
            if (!string.IsNullOrWhiteSpace(brand.SaveFolderName))
                registry.Brand.SaveFolderName = brand.SaveFolderName;
            if (!string.IsNullOrWhiteSpace(brand.Credits))
                registry.Brand.Credits = brand.Credits;
            registry.Brand.EmergencyRebrandActive = brand.EmergencyRebrandActive;
        }
        catch (Exception ex)
        {
            registry.Warnings.Add($"Failed to parse brand config {brandPath}: {ex.Message}");
        }
    }

    /// <summary>
    /// Hashes all files of a content layer in the exact deterministic sequence as <see cref="LoadLayer"/>
    /// without running any JSON deserialization (used by <see cref="ReloadCharactersIncremental"/>).
    /// </summary>
    private static void HashLayerFilesOnly(string layerDir, IncrementalHash sha, bool isBase)
    {
        string manifestPath = Path.Combine(layerDir, "mod.json");
        if (File.Exists(manifestPath))
            HashFile(sha, layerDir, manifestPath, File.ReadAllBytes(manifestPath));

        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "materials"), sha,
            f => !Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "materials"), sha,
            f => Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "weapons"), sha);
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "characters"), sha,
            f => !Path.GetFileName(f).Contains("sprite_database", StringComparison.OrdinalIgnoreCase));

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
            HashFile(sha, layerDir, spriteDbPath, File.ReadAllBytes(spriteDbPath));

        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "maps"), sha,
            f => !Path.GetFileName(f).EndsWith("_raw.json", StringComparison.OrdinalIgnoreCase));
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "effects"), sha);
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "sounds"), sha);
    }

    private static void ReloadModLayerCharactersAndHash(string layerDir, GameContentRegistry registry, IncrementalHash sha)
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
                Id = Path.GetFileName(layerDir),
                Name = Path.GetFileName(layerDir),
                Version = "1.0.0"
            };
        }

        if (string.IsNullOrWhiteSpace(manifest.Id))
            manifest.Id = Path.GetFileName(layerDir);

        registry.LoadedMods.Add(manifest);
        LoadBrandFile(layerDir, registry);

        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "materials"), sha,
            f => !Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "materials"), sha,
            f => Path.GetFileName(f).Contains("premade", StringComparison.OrdinalIgnoreCase));
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "weapons"), sha);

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
            if (item.Id >= 9)
                item.IsCustom = true;
            registry.Characters[item.Id] = item;
            registry.CharactersByKey[item.Key] = item;
        }, fileFilter: f => !Path.GetFileName(f).Contains("sprite_database", StringComparison.OrdinalIgnoreCase));

        string modSpritesDir = Path.Combine(layerDir, "sprites");
        if (Directory.Exists(modSpritesDir))
        {
            foreach (string svgFile in Directory.GetFiles(modSpritesDir, "*.svg", SearchOption.AllDirectories)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                HashFile(sha, layerDir, svgFile, File.ReadAllBytes(svgFile));
            }
        }

        string spriteDbPath = Path.Combine(layerDir, "characters", "sprite_database.json");
        if (File.Exists(spriteDbPath))
            HashFile(sha, layerDir, spriteDbPath, File.ReadAllBytes(spriteDbPath));

        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "maps"), sha,
            f => !Path.GetFileName(f).EndsWith("_raw.json", StringComparison.OrdinalIgnoreCase));
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "effects"), sha);
        HashDirectoryJsonOnly(layerDir, Path.Combine(layerDir, "sounds"), sha);
    }

    private static void HashDirectoryJsonOnly(
        string layerDir,
        string directory,
        IncrementalHash sha,
        Func<string, bool>? fileFilter = null)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (string file in Directory.GetFiles(directory, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (fileFilter != null && !fileFilter(file))
                continue;
            HashFile(sha, layerDir, file, File.ReadAllBytes(file));
        }
    }
}
