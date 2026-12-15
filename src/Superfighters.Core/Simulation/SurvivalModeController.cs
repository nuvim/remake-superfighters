using Superfighters.Core.Players;

namespace Superfighters.Core.Simulation;

/// <summary>
/// 1:1 port of Code/Data/SurvivalTimePackage.as scoring and time breakdown.
/// </summary>
public sealed class SurvivalStats
{
    public int TotalMins { get; set; }
    public int TotalSecs { get; set; }
    public int TotalParts { get; set; }
    public int Wave { get; set; }
    public int Kills { get; set; }
    public int DamageBonus { get; set; }
    public int PlayerCount { get; set; } = 1;
    public bool BronzeMedal => Wave >= 4;
    public bool SilverMedal => Wave >= 6;
    public bool GoldMedal => Wave >= 8;

    public int WaveScore => Wave * 100;
    public int KillsScore => Kills * 500;
    public int DamageBonusScore => DamageBonus * 5;
    public int TimeScore => (int)Math.Round((TotalMins * 60 + TotalSecs + TotalParts * 0.01) * 50.0);
    public int TotalScore => WaveScore + KillsScore + DamageBonusScore + TimeScore;

    public string FormattedTime => $"{TotalMins:00}:{TotalSecs:00}:{TotalParts:00}";

    public SurvivalStats Clone() => new()
    {
        TotalMins = TotalMins,
        TotalSecs = TotalSecs,
        TotalParts = TotalParts,
        Wave = Wave,
        Kills = Kills,
        DamageBonus = DamageBonus,
        PlayerCount = PlayerCount
    };
}

/// <summary>
/// Deterministic 1:1 port of Code/Handler/Maps.as:2007-2318 (GenerateMapSurvival01).
/// Supports 1P Solo or 2P Co-op (Team 1) vs infinite 2-bot waves with all 30+ official Flash loadout tiers,
/// corpse despawn cleanup, MM:SS:CC timer, damage bonus, and Bronze/Silver/Gold Survivor medals.
/// </summary>
public sealed class SurvivalModeController
{
    public const double LeftChuteX = 47.0;
    public const double RightChuteX = 586.0;
    public const double ChuteY = 160.0;
    public const double InitialWaveDelayTicks = 24.0 * 2.0; // 2s before Wave 1
    public const double WaveIntervalTicks = 24.0 * 20.0;    // 20s between waves

    public SurvivalStats Stats { get; } = new();
    public bool IsGameOver { get; private set; }
    public int TotalBotsSpawned { get; private set; }

    private double _secondParts;
    private int _totalSeconds;
    private double _nextBotTicks;
    private int _botsToSpawn;
    private int _botWave;
    private int _timerDelay;
    private int _nextBotId = 100;

    public SurvivalModeController(int playerCount = 1)
    {
        Stats.PlayerCount = Math.Clamp(playerCount, 1, 2);
        Reset();
    }

    public void Reset()
    {
        IsGameOver = false;
        TotalBotsSpawned = 0;
        _secondParts = 0;
        _totalSeconds = 0;
        _nextBotTicks = InitialWaveDelayTicks;
        _botsToSpawn = 0;
        _botWave = 0;
        _timerDelay = 4;
        _nextBotId = 100;

        Stats.TotalMins = 0;
        Stats.TotalSecs = 0;
        Stats.TotalParts = 0;
        Stats.Wave = 0;
        Stats.Kills = 0;
        Stats.DamageBonus = 0;
    }

    public void Update(GameSimulation sim, double gameSpeed)
    {
        if (IsGameOver) return;

        // 1. Check Team 1 human players (1P Solo or 2P Co-op)
        bool anyHumanAlive = false;
        bool allDeadCanDespawn = true;
        int humanCount = 0;

        for (int i = 0; i < sim.Players.Count; i++)
        {
            var p = sim.Players[i];
            if (p.IsBot || p.State.Team != 1) continue;
            humanCount++;
            if (p.State.Hp > 0 && !p.State.IgnoreMe && !p.State.Gone)
                anyHumanAlive = true;
            else if (!p.CanDespawn)
                allDeadCanDespawn = false;
        }

        if (humanCount > 0)
            Stats.PlayerCount = Math.Clamp(humanCount, 1, 2);

        if (!anyHumanAlive)
        {
            if (allDeadCanDespawn)
            {
                IsGameOver = true;
                sim.SetMatchOver(winnerPlayerId: -1, winnerTeam: 2);
            }
        }
        else
        {
            // 2. Advance MM:SS:CC survival timer & live kills/damage bonus
            _secondParts += gameSpeed;
            if (_secondParts >= 24.0)
            {
                _secondParts -= 24.0;
                _totalSeconds++;
            }

            if (_timerDelay > 0)
            {
                _timerDelay--;
            }
            else
            {
                Stats.TotalMins = _totalSeconds / 60;
                Stats.TotalSecs = _totalSeconds % 60;
                Stats.TotalParts = Math.Clamp((int)Math.Floor(_secondParts / 24.0 * 100.0), 0, 99);

                double dmgBonus = 0;
                int aliveBots = 0;
                for (int i = 0; i < sim.Players.Count; i++)
                {
                    var p = sim.Players[i];
                    if (!p.IsBot || p.State.IgnoreMe || p.State.Gone) continue;
                    if (p.State.Hp > 0)
                    {
                        dmgBonus += Math.Max(0.0, 100.0 - p.State.Hp);
                        aliveBots++;
                    }
                }
                Stats.Kills = Math.Max(0, TotalBotsSpawned - aliveBots);
                Stats.DamageBonus = (int)Math.Round(dmgBonus);
            }

            _nextBotTicks -= gameSpeed;
        }

        // 3. Trigger next 2-bot wave
        if (_nextBotTicks <= 0)
        {
            _botsToSpawn = 2;
            _nextBotTicks = WaveIntervalTicks;
            _botWave++;
            Stats.Wave = _botWave;
            sim.EmitEvent(SimEventKind.Effect, $"WAVE_{_botWave}", 320, 96, param1: _botWave);
        }

        // 4. Spawn 1 queued wave bot per tick from left/right ceiling chutes
        if (_botsToSpawn > 0)
        {
            _botsToSpawn--;
            TotalBotsSpawned++;
            double spawnX = _botsToSpawn == 1 ? LeftChuteX : RightChuteX;
            BotDifficultyPreset diff = _botWave < 10
                ? BotDifficultyPreset.Easy
                : _botWave < 20
                    ? BotDifficultyPreset.Normal
                    : BotDifficultyPreset.Hard;

            int charIdx = 1 + (sim.Rng.NextInt(0, 8));
            var bot = sim.SpawnRuntimePlayer(new PlayerSpawnConfig
            {
                PlayerId = _nextBotId++,
                Name = $"WAVE {_botWave} BOT",
                CharacterIndex = charIdx,
                Team = 2,
                IsBot = true,
                BotDifficulty = diff,
                SpawnX = spawnX,
                SpawnY = ChuteY
            }, giveDefaultLoadout: false);

            ApplyWaveLoadout(bot, _botWave);
        }

        // 5. Despawn fallen enemy bot corpses to keep Wave 20..50+ CPU/RAM flat
        for (int i = sim.Players.Count - 1; i >= 0; i--)
        {
            var p = sim.Players[i];
            if (p.IsBot && p.CanDespawn)
                sim.DespawnPlayer(p);
        }
    }

    // Exact 30+ official Flash loadout tiers (Maps.as:2216-2307)
    public static (string? Firearm, string? Throwable, string? Melee) GetWaveLoadout(int wave) => wave switch
    {
        1 or 10 or 20 => (null, "GRENADE", null),
        2 or 11 or 21 => ("PISTOL", "GRENADE", null),
        3 or 4 or 12 or 13 or 22 => ("UZI", "GRENADE", null),
        5 or 14 => ("RIFLE", "GRENADE", null),
        6 or 8 or 15 or 17 or 25 => ("SHOTGUN", "GRENADE", "MACHETE"),
        7 or 16 or 24 => ("RIFLE", "GRENADE", "MACHETE"),
        9 or 18 or 19 => ("FLAMETHROWER", "GRENADE", "AXE"),
        23 => ("UZI", "GRENADE", "MACHETE"),
        26 => ("RIFLE", "GRENADE", "AXE"),
        27 => ("SHOTGUN", "GRENADE", "AXE"),
        28 => ("MAGNUM", "GRENADE", "SWORD"),
        29 => ("SNIPER", "GRENADE", "SWORD"),
        _ => ("BAZOOKA", "GRENADE", "SWORD")
    };

    private static void ApplyWaveLoadout(Player bot, int wave)
    {
        var (firearm, throwable, melee) = GetWaveLoadout(wave);
        if (firearm != null) bot.GiveWeapon(firearm);
        if (throwable != null) bot.GiveWeapon(throwable, 3);
        if (melee != null) bot.GiveWeapon(melee);
    }
}
