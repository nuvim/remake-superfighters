using System.Text.Json;
using Superfighters.Content;

namespace Superfighters.Core.Simulation;

/// <summary>
/// Single official Stage Mode challenge mirroring Code/Data/Challenges.as (CHALLENGE_1P / CHALLENGE_2P).
/// </summary>
public sealed class StageDef
{
    public int Number { get; init; }
    public string Title { get; init; } = string.Empty;
    public string PreferredMapId { get; init; } = "rooftops";
    public string FallbackMapId { get; init; } = "backstreets";
    public BotDifficultyPreset[] EnemyDifficulties { get; init; } = Array.Empty<BotDifficultyPreset>();
    public int? BossCharacterIndex { get; init; }
    public bool IsBossStage => BossCharacterIndex.HasValue;
}

/// <summary>
/// Canonical 12-stage Superfighters Flash Stage Mode campaign (Challenges.as:8, MenuMain.as:578-635).
/// Stages 4, 8, and 12 target "hazardous" and cleanly fall back to "backstreets" until hazardous.json ships in v0.7.0.
/// </summary>
public static class StageCampaignCatalog
{
    public const int TotalStages = 12;
    public const int FunnymanCharacterIndex = 6;

    public static IReadOnlyList<StageDef> Stages { get; } = new[]
    {
        new StageDef
        {
            Number = 1,
            Title = "Rooftop Warmup",
            PreferredMapId = "rooftops",
            EnemyDifficulties = new[] { BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 2,
            Title = "Storage Duel",
            PreferredMapId = "storage",
            EnemyDifficulties = new[] { BotDifficultyPreset.Normal }
        },
        new StageDef
        {
            Number = 3,
            Title = "Precinct Patrol",
            PreferredMapId = "policestation",
            EnemyDifficulties = new[] { BotDifficultyPreset.Easy, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 4,
            Title = "Danger Zone",
            PreferredMapId = "hazardous",
            FallbackMapId = "backstreets",
            EnemyDifficulties = new[] { BotDifficultyPreset.Normal, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 5,
            Title = "Skyline Ambush",
            PreferredMapId = "rooftops",
            EnemyDifficulties = new[] { BotDifficultyPreset.Normal, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 6,
            Title = "Warehouse Enforcer",
            PreferredMapId = "storage",
            EnemyDifficulties = new[] { BotDifficultyPreset.Hard }
        },
        new StageDef
        {
            Number = 7,
            Title = "Precinct Siege",
            PreferredMapId = "policestation",
            EnemyDifficulties = new[] { BotDifficultyPreset.Normal, BotDifficultyPreset.Normal }
        },
        new StageDef
        {
            Number = 8,
            Title = "Three Against One",
            PreferredMapId = "hazardous",
            FallbackMapId = "backstreets",
            EnemyDifficulties = new[] { BotDifficultyPreset.Easy, BotDifficultyPreset.Easy, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 9,
            Title = "Rooftop Squad",
            PreferredMapId = "rooftops",
            EnemyDifficulties = new[] { BotDifficultyPreset.Normal, BotDifficultyPreset.Easy, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 10,
            Title = "Storage Showdown",
            PreferredMapId = "storage",
            EnemyDifficulties = new[] { BotDifficultyPreset.Hard, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 11,
            Title = "Precinct Assault",
            PreferredMapId = "policestation",
            EnemyDifficulties = new[] { BotDifficultyPreset.Hard, BotDifficultyPreset.Normal, BotDifficultyPreset.Easy }
        },
        new StageDef
        {
            Number = 12,
            Title = "Final Boss: Funnyman",
            PreferredMapId = "hazardous",
            FallbackMapId = "backstreets",
            EnemyDifficulties = new[]
            {
                BotDifficultyPreset.Hard,
                BotDifficultyPreset.Normal,
                BotDifficultyPreset.Normal,
                BotDifficultyPreset.Easy
            },
            BossCharacterIndex = FunnymanCharacterIndex
        }
    };

    public static StageDef GetStage(int stageNumber)
    {
        int idx = Math.Clamp(stageNumber, 1, TotalStages) - 1;
        return Stages[idx];
    }

    public static string ResolveMapId(StageDef stage, GameContentRegistry content, out bool isFallbackMap)
    {
        if (content.Maps.ContainsKey(stage.PreferredMapId))
        {
            isFallbackMap = false;
            return stage.PreferredMapId;
        }

        if (!string.IsNullOrWhiteSpace(stage.FallbackMapId) && content.Maps.ContainsKey(stage.FallbackMapId))
        {
            isFallbackMap = true;
            return stage.FallbackMapId;
        }

        isFallbackMap = true;
        return content.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "storage";
    }

    /// <summary>
    /// Builds deterministic spawn configs for a Stage Mode run: all local humans on Team 1,
    /// stage enemy squad on Team 2 with exact per-bot difficulty presets and Stage 12 Boss Funnyman.
    /// </summary>
    public static List<PlayerSpawnConfig> BuildSpawnConfigs(
        StageDef stage,
        IReadOnlyList<(int PlayerId, string Name, int CharacterIndex)> humans,
        GameContentRegistry content,
        ulong seed)
    {
        int[] roster = content.GetSortedCharacterIds();
        var usedChars = new HashSet<int>();
        var spawns = new List<PlayerSpawnConfig>(humans.Count + stage.EnemyDifficulties.Length);
        ulong mix = seed ^ ((ulong)stage.Number * 0x9E3779B97F4A7C15UL);

        int humanCount = Math.Max(1, Math.Min(4, humans.Count));
        for (int i = 0; i < humanCount; i++)
        {
            var h = i < humans.Count ? humans[i] : (PlayerId: i + 1, Name: $"P{i + 1}", CharacterIndex: 1);
            int resolvedChar = h.CharacterIndex == 0
                ? PickRosterChar(roster, ref mix, usedChars, excludeChar: null)
                : content.ClampCharacterId(h.CharacterIndex);
            usedChars.Add(resolvedChar);

            spawns.Add(new PlayerSpawnConfig
            {
                PlayerId = h.PlayerId,
                Name = string.IsNullOrWhiteSpace(h.Name) ? $"P{i + 1}" : h.Name,
                CharacterIndex = resolvedChar,
                Team = 1,
                IsBot = false,
                BotDifficulty = null
            });
        }

        int nextBotId = 10;
        for (int i = 0; i < stage.EnemyDifficulties.Length; i++)
        {
            bool isBoss = i == 0 && stage.BossCharacterIndex.HasValue;
            int enemyChar;
            string enemyName;
            if (isBoss)
            {
                enemyChar = content.ClampCharacterId(stage.BossCharacterIndex!.Value);
                enemyName = "FUNNYMAN";
            }
            else
            {
                enemyChar = PickRosterChar(roster, ref mix, usedChars, excludeChar: stage.BossCharacterIndex);
                enemyName = $"Enemy {i + 1}";
            }
            usedChars.Add(enemyChar);

            spawns.Add(new PlayerSpawnConfig
            {
                PlayerId = nextBotId++,
                Name = enemyName,
                CharacterIndex = enemyChar,
                Team = 2,
                IsBot = true,
                BotDifficulty = stage.EnemyDifficulties[i]
            });
        }

        return spawns;
    }

    private static int PickRosterChar(int[] roster, ref ulong mix, HashSet<int> usedChars, int? excludeChar)
    {
        if (roster.Length == 0) return 1;
        mix = unchecked(mix * 6364136223846793005UL + 1442695040888963407UL);
        int start = (int)((mix >> 16) % (ulong)roster.Length);
        for (int pass = 0; pass < 2; pass++)
        {
            for (int offset = 0; offset < roster.Length; offset++)
            {
                int candidate = roster[(start + offset) % roster.Length];
                if (excludeChar.HasValue && candidate == excludeChar.Value && roster.Length > 1)
                    continue;
                if (pass == 0 && usedChars.Contains(candidate))
                    continue;
                return candidate;
            }
        }
        return roster[start];
    }
}

public sealed class StageProgressData
{
    public List<int> ClearedStages { get; set; } = new();
    public int LastSelectedStage { get; set; } = 1;
}

/// <summary>
/// Persists cleared Stage Mode progress cleanly next to keybindings.json.
/// </summary>
public static class StageProgressStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static StageProgressData Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new StageProgressData();
            string json = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize<StageProgressData>(json);
            if (data == null) return new StageProgressData();
            data.ClearedStages = data.ClearedStages
                .Where(n => n >= 1 && n <= StageCampaignCatalog.TotalStages)
                .Distinct()
                .OrderBy(n => n)
                .ToList();
            data.LastSelectedStage = Math.Clamp(data.LastSelectedStage, 1, StageCampaignCatalog.TotalStages);
            return data;
        }
        catch
        {
            return new StageProgressData();
        }
    }

    public static void Save(string path, IEnumerable<int> clearedStages, int lastSelectedStage)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var data = new StageProgressData
            {
                ClearedStages = clearedStages
                    .Where(n => n >= 1 && n <= StageCampaignCatalog.TotalStages)
                    .Distinct()
                    .OrderBy(n => n)
                    .ToList(),
                LastSelectedStage = Math.Clamp(lastSelectedStage, 1, StageCampaignCatalog.TotalStages)
            };
            File.WriteAllText(path, JsonSerializer.Serialize(data, JsonOptions));
        }
        catch
        {
            // Never crash the game on read-only paths
        }
    }
}
