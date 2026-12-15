using System.Text.Json;

namespace Superfighters.Core.Simulation;

public sealed class SurvivalRecord
{
    public int BestScore { get; set; }
    public int BestWave { get; set; }
    public int BestKills { get; set; }
    public int BestDamageBonus { get; set; }
    public string BestTimeFormatted { get; set; } = "00:00:00";
    public double BestTimeSeconds { get; set; }
}

public sealed record AchievementDef(string Id, string Title, string Description);

public static class AchievementCatalog
{
    public const string TutorialComplete = "TUTORIAL_COMPLETE";
    public const string SurvivorBronze = "SURVIVOR_BRONZE";
    public const string SurvivorSilver = "SURVIVOR_SILVER";
    public const string SurvivorGold = "SURVIVOR_GOLD";
    public const string StageHalfway = "STAGE_HALFWAY";
    public const string StageComplete = "STAGE_COMPLETE";
    public const string BossFunnyman = "BOSS_FUNNYMAN";
    public const string CombatMaster = "COMBAT_MASTER";

    public static IReadOnlyList<AchievementDef> All { get; } = new AchievementDef[]
    {
        new(TutorialComplete, "Tutorial Concluído", "Complete todas as 15 lições do modo Tutorial."),
        new(SurvivorBronze, "Bronze Survivor", "Alcance a Onda 4 no modo Survival."),
        new(SurvivorSilver, "Silver Survivor", "Alcance a Onda 6 no modo Survival."),
        new(SurvivorGold, "Gold Survivor", "Alcance a Onda 8 no modo Survival."),
        new(StageHalfway, "Veterano de Arena", "Conclua 6 fases do Stage Mode."),
        new(StageComplete, "Campeão do Stage Mode", "Conclua todas as 12 fases do Stage Mode."),
        new(BossFunnyman, "Fim da Piada", "Derrote o Boss Funnyman na Fase 12."),
        new(CombatMaster, "Mestre do Combate", "Acumule 50 abates ou 10 partidas concluídas.")
    };
}

/// <summary>
/// Unified v1.0 savegame persisted in savegame.json (auto-migrating legacy stage_progress.json).
/// </summary>
public sealed class SaveGameData
{
    public int SchemaVersion { get; set; } = 1;
    public List<int> ClearedStages { get; set; } = new();
    public int LastSelectedStage { get; set; } = 1;
    public bool TutorialCompleted { get; set; }
    public SurvivalRecord BestSurvivalSolo { get; set; } = new();
    public SurvivalRecord BestSurvivalCoop { get; set; } = new();
    public int TotalMatchesPlayed { get; set; }
    public int TotalSurvivalRuns { get; set; }
    public int TotalKills { get; set; }
    public List<string> UnlockedAchievements { get; set; } = new();

    public bool UnlockAchievement(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        for (int i = 0; i < UnlockedAchievements.Count; i++)
        {
            if (string.Equals(UnlockedAchievements[i], id, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        UnlockedAchievements.Add(id);
        return true;
    }

    public bool HasAchievement(string id)
    {
        for (int i = 0; i < UnlockedAchievements.Count; i++)
        {
            if (string.Equals(UnlockedAchievements[i], id, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public void RecordStageCleared(int stageNumber)
    {
        if (stageNumber is < 1 or > StageCampaignCatalog.TotalStages) return;
        if (!ClearedStages.Contains(stageNumber))
        {
            ClearedStages.Add(stageNumber);
            ClearedStages.Sort();
        }
        LastSelectedStage = Math.Min(StageCampaignCatalog.TotalStages, Math.Max(LastSelectedStage, stageNumber));
        TotalMatchesPlayed++;
        EvaluateDerivedAchievements();
    }

    public void RecordTutorialCompleted()
    {
        TutorialCompleted = true;
        UnlockAchievement(AchievementCatalog.TutorialComplete);
    }

    public bool RecordSurvivalRun(SurvivalStats stats)
    {
        TotalSurvivalRuns++;
        TotalMatchesPlayed++;
        TotalKills += Math.Max(0, stats.Kills);

        if (stats.BronzeMedal) UnlockAchievement(AchievementCatalog.SurvivorBronze);
        if (stats.SilverMedal) UnlockAchievement(AchievementCatalog.SurvivorSilver);
        if (stats.GoldMedal) UnlockAchievement(AchievementCatalog.SurvivorGold);

        var target = stats.PlayerCount >= 2 ? BestSurvivalCoop : BestSurvivalSolo;
        bool isNewBest = stats.TotalScore > target.BestScore ||
                         (stats.TotalScore == target.BestScore && stats.Wave > target.BestWave);
        if (isNewBest)
        {
            target.BestScore = stats.TotalScore;
            target.BestWave = stats.Wave;
            target.BestKills = stats.Kills;
            target.BestDamageBonus = stats.DamageBonus;
            target.BestTimeFormatted = stats.FormattedTime;
            target.BestTimeSeconds = stats.TotalMins * 60.0 + stats.TotalSecs + stats.TotalParts * 0.01;
        }

        EvaluateDerivedAchievements();
        return isNewBest;
    }

    public void RecordMatchCompleted(int kills)
    {
        TotalMatchesPlayed++;
        TotalKills += Math.Max(0, kills);
        EvaluateDerivedAchievements();
    }

    public void EvaluateDerivedAchievements()
    {
        if (TutorialCompleted)
            UnlockAchievement(AchievementCatalog.TutorialComplete);
        if (ClearedStages.Count >= 6)
            UnlockAchievement(AchievementCatalog.StageHalfway);
        if (ClearedStages.Count >= StageCampaignCatalog.TotalStages)
            UnlockAchievement(AchievementCatalog.StageComplete);
        if (ClearedStages.Contains(StageCampaignCatalog.TotalStages))
            UnlockAchievement(AchievementCatalog.BossFunnyman);
        if (TotalKills >= 50 || TotalMatchesPlayed >= 10)
            UnlockAchievement(AchievementCatalog.CombatMaster);
    }

    public void Normalize()
    {
        ClearedStages = ClearedStages
            .Where(n => n is >= 1 and <= StageCampaignCatalog.TotalStages)
            .Distinct()
            .OrderBy(n => n)
            .ToList();
        LastSelectedStage = Math.Clamp(LastSelectedStage, 1, StageCampaignCatalog.TotalStages);
        BestSurvivalSolo ??= new SurvivalRecord();
        BestSurvivalCoop ??= new SurvivalRecord();
        UnlockedAchievements = UnlockedAchievements
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        EvaluateDerivedAchievements();
    }
}

public static class SaveGameManager
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static SaveGameData Load(string savePath, string? legacyStageProgressPath = null)
    {
        try
        {
            if (File.Exists(savePath))
            {
                string json = File.ReadAllText(savePath);
                var data = JsonSerializer.Deserialize<SaveGameData>(json) ?? new SaveGameData();
                data.Normalize();
                return data;
            }
        }
        catch
        {
            // Fall through to migration / fresh save
        }

        var fresh = new SaveGameData();
        if (!string.IsNullOrWhiteSpace(legacyStageProgressPath) && File.Exists(legacyStageProgressPath))
        {
            var legacy = StageProgressStore.Load(legacyStageProgressPath);
            fresh.ClearedStages.AddRange(legacy.ClearedStages);
            fresh.LastSelectedStage = legacy.LastSelectedStage;
            fresh.Normalize();
            Save(savePath, fresh);
        }
        return fresh;
    }

    public static void Save(string savePath, SaveGameData data)
    {
        try
        {
            data.Normalize();
            string? dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(savePath, JsonSerializer.Serialize(data, JsonOptions));
        }
        catch
        {
            // Never crash on read-only paths
        }
    }
}
