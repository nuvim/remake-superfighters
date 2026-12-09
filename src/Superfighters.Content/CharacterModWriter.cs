using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Superfighters.Content.Models;

namespace Superfighters.Content;

public sealed class SavedCustomCharacterMod
{
    public string ModFolderName { get; init; } = string.Empty;
    public string ModDirectory { get; init; } = string.Empty;
    public CharacterDef Character { get; init; } = new();
    public Dictionary<string, string> PoseSvgs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Pure C# reader/writer for zero-PNG custom character mods under mods/char_&lt;slug&gt;/.
/// Stores ONLY character.json + mod.json + delta .svg pose files (never copies copyrighted base PNGs!).
/// Shared by the in-game quick customizer, Character Studio web server, and xUnit tests.
/// </summary>
public static class CharacterModWriter
{
    private static readonly JsonSerializerOptions WriteOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static string SanitizeSlug(string? raw, string fallback = "fighter")
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string trimmed = raw.Trim();
        var sb = new StringBuilder(trimmed.Length);
        foreach (char ch in trimmed)
        {
            char c = ch switch
            {
                >= 'A' and <= 'Z' => char.ToLowerInvariant(ch),
                'À' or 'Á' or 'Â' or 'Ã' or 'Ä' or 'Å' or 'à' or 'á' or 'â' or 'ã' or 'ä' or 'å' => 'a',
                'Ç' or 'ç' => 'c',
                'È' or 'É' or 'Ê' or 'Ë' or 'è' or 'é' or 'ê' or 'ë' => 'e',
                'Ì' or 'Í' or 'Î' or 'Ï' or 'ì' or 'í' or 'î' or 'ï' => 'i',
                'Ñ' or 'ñ' => 'n',
                'Ò' or 'Ó' or 'Ô' or 'Õ' or 'Ö' or 'Ø' or 'ò' or 'ó' or 'ô' or 'õ' or 'ö' or 'ø' => 'o',
                'Ù' or 'Ú' or 'Û' or 'Ü' or 'ù' or 'ú' or 'û' or 'ü' => 'u',
                'Ý' or 'ý' or 'ÿ' => 'y',
                _ => ch
            };
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (c is ' ' or '-' or '_')
            {
                if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
            }
            if (sb.Length >= 28) break;
        }
        string res = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(res) ? fallback : res;
    }

    public static bool IsSafeFolderName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        !name.Contains("..", StringComparison.Ordinal) &&
        !name.Contains('/') &&
        !name.Contains('\\') &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>
    /// Saves (or updates) a custom character mod under mods/char_&lt;slug&gt;/ with ZERO PNGs.
    /// Removes stale pose SVGs that were cleared by the user.
    /// </summary>
    public static SavedCustomCharacterMod SaveCustomCharacter(
        string modsDir,
        CharacterDef def,
        IReadOnlyDictionary<string, string>? poseSvgs = null,
        string? existingModFolder = null)
    {
        if (string.IsNullOrWhiteSpace(modsDir))
            throw new ArgumentException("modsDir is required.", nameof(modsDir));

        string displayName = string.IsNullOrWhiteSpace(def.Name) ? $"Custom {def.Id}" : def.Name.Trim();
        if (displayName.Length > 24) displayName = displayName[..24].Trim();

        int id = Math.Clamp(def.Id, 9, 255);
        string slug = SanitizeSlug(displayName, $"fighter_{id}");
        string folderName = !string.IsNullOrWhiteSpace(existingModFolder) &&
                            IsSafeFolderName(existingModFolder) &&
                            existingModFolder.StartsWith("char_", StringComparison.OrdinalIgnoreCase)
            ? existingModFolder
            : $"char_{slug}";

        string fullModsRoot = Path.GetFullPath(modsDir);
        Directory.CreateDirectory(fullModsRoot);
        string modDir = Path.GetFullPath(Path.Combine(fullModsRoot, folderName));
        if (!modDir.StartsWith(fullModsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to write outside mods directory.");

        string charSlug = folderName.StartsWith("char_", StringComparison.OrdinalIgnoreCase)
            ? folderName[5..]
            : slug;

        // Clean empty palette values so JSON stays crisp and minimal
        CharacterPaletteDef? cleanPal = null;
        if (def.Palette != null)
        {
            var cp = new CharacterPaletteDef
            {
                Skin = CleanHex(def.Palette.Skin),
                Hair = CleanHex(def.Palette.Hair),
                Gloves = CleanHex(def.Palette.Gloves),
                Shades = CleanHex(def.Palette.Shades),
                Torso = CleanHex(def.Palette.Torso),
                Sleeves = CleanHex(def.Palette.Sleeves),
                Detail = CleanHex(def.Palette.Detail),
                Outline = CleanHex(def.Palette.Outline)
            };
            if (cp.HasAnyColor) cleanPal = cp;
        }

        // Clean PoseBases (keep only valid normalized overrides)
        Dictionary<string, string>? cleanPoses = null;
        if (def.PoseBases is { Count: > 0 })
        {
            cleanPoses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in def.PoseBases.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                string? norm = CharacterDef.NormalizeBuiltInKey(kv.Value);
                if (!string.IsNullOrEmpty(norm))
                    cleanPoses[kv.Key.Trim()] = norm;
            }
            if (cleanPoses.Count == 0) cleanPoses = null;
        }

        string baseChar = CharacterDef.NormalizeBuiltInKey(def.BaseCharacter) ?? "player_johnny";
        if (baseChar == "none") baseChar = "player_johnny";

        var savedDef = new CharacterDef
        {
            Id = id,
            Key = $"CUSTOM_{charSlug.ToUpperInvariant()}",
            Name = displayName,
            SpriteKey = $"custom_{charSlug}",
            BaseCharacter = baseChar,
            PoseBases = cleanPoses,
            Palette = cleanPal,
            IsCustom = true,
            Author = string.IsNullOrWhiteSpace(def.Author) ? "Local Creator" : def.Author.Trim(),
            LockedByDefault = false,
            Brightness = 0.05
        };

        Directory.CreateDirectory(modDir);
        string charsDir = Path.Combine(modDir, "characters");
        Directory.CreateDirectory(charsDir);

        var manifest = new ModManifest
        {
            Id = folderName,
            Name = $"Fighter: {displayName}",
            Version = "1.0.0",
            Author = savedDef.Author ?? "Local Creator",
            Description = "Custom zero-PNG character created with Superfighters Character Studio (JSON palette + Pixel-Vector SVG).",
            Enabled = true,
            Priority = 100
        };
        File.WriteAllText(Path.Combine(modDir, "mod.json"), JsonSerializer.Serialize(manifest, WriteOpts), new UTF8Encoding(false));

        // Remove any old character json inside this mod if renamed
        foreach (string oldJson in Directory.GetFiles(charsDir, "*.json"))
        {
            if (!Path.GetFileName(oldJson).Equals($"{charSlug}.json", StringComparison.OrdinalIgnoreCase))
                File.Delete(oldJson);
        }
        File.WriteAllText(Path.Combine(charsDir, $"{charSlug}.json"), JsonSerializer.Serialize(savedDef, WriteOpts), new UTF8Encoding(false));

        // Write pure delta .svg overlays (only modified poses — ZERO PNGs!)
        var writtenSvgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string posesDir = Path.Combine(modDir, "sprites", "characters", savedDef.SpriteKey, "poses");
        if (poseSvgs != null)
        {
            var keepFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in poseSvgs)
            {
                if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                string? normPoseId = NormalizePoseFileId(kv.Key);
                if (normPoseId == null) continue;
                Directory.CreateDirectory(posesDir);
                string fileName = $"{normPoseId}.svg";
                File.WriteAllText(Path.Combine(posesDir, fileName), kv.Value, new UTF8Encoding(false));
                keepFiles.Add(fileName);
                writtenSvgs[normPoseId] = kv.Value;
            }

            if (Directory.Exists(posesDir))
            {
                foreach (string existing in Directory.GetFiles(posesDir, "*.svg"))
                {
                    if (!keepFiles.Contains(Path.GetFileName(existing)))
                        File.Delete(existing);
                }
            }
        }

        return new SavedCustomCharacterMod
        {
            ModFolderName = folderName,
            ModDirectory = modDir,
            Character = savedDef,
            PoseSvgs = writtenSvgs
        };
    }

    public static List<SavedCustomCharacterMod> ListCustomCharacters(string modsDir)
    {
        var result = new List<SavedCustomCharacterMod>();
        if (string.IsNullOrWhiteSpace(modsDir) || !Directory.Exists(modsDir))
            return result;

        foreach (string modDir in Directory.GetDirectories(modsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string folderName = Path.GetFileName(modDir);
            string charsDir = Path.Combine(modDir, "characters");
            if (!Directory.Exists(charsDir)) continue;

            foreach (string jsonFile in Directory.GetFiles(charsDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (Path.GetFileName(jsonFile).Contains("sprite_database", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    string raw = File.ReadAllText(jsonFile).Trim();
                    List<CharacterDef> defs = new();
                    if (raw.StartsWith('['))
                    {
                        var arr = JsonSerializer.Deserialize<List<CharacterDef>>(raw, ReadOpts);
                        if (arr != null) defs.AddRange(arr);
                    }
                    else
                    {
                        var one = JsonSerializer.Deserialize<CharacterDef>(raw, ReadOpts);
                        if (one != null) defs.Add(one);
                    }

                    foreach (var d in defs)
                    {
                        if (d.Id < 9 || d.Id > 255) continue;
                        if (string.IsNullOrWhiteSpace(d.SpriteKey))
                            d.SpriteKey = $"custom_{SanitizeSlug(d.Key ?? d.Name, $"fighter_{d.Id}")}";

                        var svgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        string posesDir = Path.Combine(modDir, "sprites", "characters", d.SpriteKey, "poses");
                        if (!Directory.Exists(posesDir))
                        {
                            string altDir = Path.Combine(modDir, "sprites", "characters", SanitizeSlug(d.Name), "poses");
                            if (Directory.Exists(altDir)) posesDir = altDir;
                        }
                        if (Directory.Exists(posesDir))
                        {
                            foreach (string sf in Directory.GetFiles(posesDir, "*.svg").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                            {
                                string? pid = NormalizePoseFileId(Path.GetFileNameWithoutExtension(sf));
                                if (pid != null)
                                    svgs[pid] = File.ReadAllText(sf);
                            }
                        }

                        result.Add(new SavedCustomCharacterMod
                        {
                            ModFolderName = folderName,
                            ModDirectory = modDir,
                            Character = d,
                            PoseSvgs = svgs
                        });
                    }
                }
                catch
                {
                    // Skip malformed mod character file safely
                }
            }
        }

        return result.OrderBy(r => r.Character.Id).ToList();
    }

    public static bool DeleteCustomCharacterMod(string modsDir, string modFolderName)
    {
        if (string.IsNullOrWhiteSpace(modsDir) || !IsSafeFolderName(modFolderName))
            return false;
        if (!modFolderName.StartsWith("char_", StringComparison.OrdinalIgnoreCase))
            return false;

        string root = Path.GetFullPath(modsDir);
        string target = Path.GetFullPath(Path.Combine(root, modFolderName));
        if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Directory.Exists(target))
            return false;

        Directory.Delete(target, recursive: true);
        return true;
    }

    private static string? CleanHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        return CharacterPaletteRules.TryParseHexColor(hex, out byte r, out byte g, out byte b, out _)
            ? CharacterPaletteRules.ToHex(r, g, b)
            : null;
    }

    private static string? NormalizePoseFileId(string raw)
    {
        string s = raw.Trim().ToLowerInvariant();
        if (s.StartsWith("pose_", StringComparison.Ordinal)) s = s[5..];
        if (int.TryParse(s, out int n) && n is >= 1 and <= 255)
            return $"pose_{n:D2}";
        return null;
    }
}
