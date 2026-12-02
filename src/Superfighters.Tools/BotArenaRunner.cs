using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;

namespace Superfighters.Tools;

public sealed class BotArenaOptions
{
    public int Matches { get; set; } = 50;
    public int BotsPerMatch { get; set; } = 6;
    public int MaxTicksPerMatch { get; set; } = 1800; // 75s @ 24Hz
    public ulong BaseSeed { get; set; } = 202600;
    public string MapId { get; set; } = "storage";
    public string OutputDir { get; set; } = "logs/bot_arena";
    public int MaxParallelism { get; set; } = Math.Max(1, Environment.ProcessorCount);
}

public sealed class BotArenaMatchResult
{
    public int MatchIndex { get; init; }
    public ulong Seed { get; init; }
    public int TicksSimulated { get; init; }
    public int WinnerPlayerId { get; init; }
    public ulong FinalHash { get; init; }
    public long ShotsFired { get; init; }
    public long MeleeHits { get; init; }
    public long Explosions { get; init; }
    public long Dives { get; init; }
    public long DiveGrabs { get; init; }
    public long Kicks { get; init; }
    public long ObjectsDestroyed { get; init; }
    public int WatchdogErrors { get; init; }
    public int WatchdogWarnings { get; init; }
    public Dictionary<string, int> Anomalies { get; init; } = new();
    public List<string> AnomalyDetails { get; init; } = new();
    public string? SavedReproPath { get; set; }
    public string? ExceptionMessage { get; set; }
}

/// <summary>
/// High-throughput headless Bot-vs-Bot stress & telemetry arena runner.
/// Executes dozens/hundreds of deterministic matches in parallel, verifies determinism,
/// aggregates combat/physics stats, and dumps .sfrep repro files for any Watchdog anomaly.
/// </summary>
public static class BotArenaRunner
{
    private static readonly string[] StarterFirearms = { "PISTOL", "MAGNUM", "UZI", "SHOTGUN", "RIFLE", "SNIPER", "BAZOOKA", "FLAMETHROWER" };
    private static readonly string[] StarterMelees = { "PIPE", "KNIFE", "MACHETE", "AXE", "SWORD" };

    public static int Run(GameContentRegistry content, BotArenaOptions opts)
    {
        Directory.CreateDirectory(opts.OutputDir);
        var sw = Stopwatch.StartNew();

        // 1. Determinism canary check on Match 0
        var canaryA = SimulateMatch(content, opts, matchIndex: 0, recordReplay: false);
        var canaryB = SimulateMatch(content, opts, matchIndex: 0, recordReplay: false);
        bool deterministic = canaryA.FinalHash == canaryB.FinalHash && canaryA.TicksSimulated == canaryB.TicksSimulated;

        // 2. Parallel execution across all N matches
        var results = new BotArenaMatchResult[opts.Matches];
        results[0] = canaryA;

        var savedRepros = new ConcurrentBag<string>();
        int reproCap = 10;
        int savedReproCount = 0;

        Parallel.For(
            1,
            opts.Matches,
            new ParallelOptions { MaxDegreeOfParallelism = opts.MaxParallelism },
            idx =>
            {
                var r = SimulateMatch(content, opts, idx, recordReplay: true,
                    onAnomalySaveRepro: (sim, seed) =>
                    {
                        if (Interlocked.Increment(ref savedReproCount) <= reproCap)
                        {
                            string path = Path.Combine(opts.OutputDir, $"repro_match_{idx:D3}_seed_{seed}.sfrep");
                            sim.Replay?.Save(path, sim.ComputeStateHash());
                            savedRepros.Add(path);
                            return path;
                        }
                        return null;
                    });
                results[idx] = r;
            });

        sw.Stop();

        long totalTicks = results.Sum(r => (long)r.TicksSimulated);
        double ticksPerSec = sw.Elapsed.TotalSeconds > 0.001 ? totalTicks / sw.Elapsed.TotalSeconds : 0;
        long totalShots = results.Sum(r => r.ShotsFired);
        long totalMelee = results.Sum(r => r.MeleeHits);
        long totalExp = results.Sum(r => r.Explosions);
        long totalDives = results.Sum(r => r.Dives);
        long totalGrabs = results.Sum(r => r.DiveGrabs);
        long totalKicks = results.Sum(r => r.Kicks);
        long totalDestroyed = results.Sum(r => r.ObjectsDestroyed);
        int totalErrs = results.Sum(r => r.WatchdogErrors);
        int totalWarns = results.Sum(r => r.WatchdogWarnings);
        int crashes = results.Count(r => !string.IsNullOrEmpty(r.ExceptionMessage));
        int completedRounds = results.Count(r => r.WinnerPlayerId >= 0);

        var anomalyAgg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in results)
        {
            foreach (var kv in r.Anomalies)
                anomalyAgg[kv.Key] = anomalyAgg.GetValueOrDefault(kv.Key) + kv.Value;
        }

        string reportPath = Path.Combine(opts.OutputDir, "bot_arena_report.md");
        string jsonPath = Path.Combine(opts.OutputDir, "bot_arena_stats.json");

        var sb = new StringBuilder();
        sb.AppendLine("# Superfighters Headless Bot-vs-Bot Arena Report");
        sb.AppendLine();
        sb.AppendLine($"- **Map:** `{opts.MapId}`");
        sb.AppendLine($"- **Matches / Bots per Match:** `{opts.Matches}` matches × `{opts.BotsPerMatch}` bots");
        sb.AppendLine($"- **Total Ticks Simulated:** `{totalTicks:N0}` ({totalTicks / 24.0 / 60.0:F1} min of gameplay) in `{sw.Elapsed.TotalSeconds:F2}s` (**{ticksPerSec:N0} ticks/sec**)");
        sb.AppendLine($"- **Determinism Canary (Match 0):** `{(deterministic ? "PASS (bit-exact)" : "FAIL")}` (`{canaryA.FinalHash:X16}`)");
        sb.AppendLine($"- **Decisive Match Finishes:** `{completedRounds}` / `{opts.Matches}`");
        sb.AppendLine($"- **Exceptions / Crashes:** `{crashes}`");
        sb.AppendLine($"- **Watchdog Errors / Warnings:** `{totalErrs}` errors / `{totalWarns}` warnings");
        sb.AppendLine();
        sb.AppendLine("## Combat & Physics Totals");
        sb.AppendLine("| Metric | Total | Avg / Match |");
        sb.AppendLine("|---|---:|---:|");
        sb.AppendLine($"| Shots Fired | {totalShots:N0} | {(double)totalShots / opts.Matches:F1} |");
        sb.AppendLine($"| Melee Hits | {totalMelee:N0} | {(double)totalMelee / opts.Matches:F1} |");
        sb.AppendLine($"| Kicks / Jump-Kicks | {totalKicks:N0} | {(double)totalKicks / opts.Matches:F1} |");
        sb.AppendLine($"| Dives | {totalDives:N0} | {(double)totalDives / opts.Matches:F1} |");
        sb.AppendLine($"| Dive-Grabs | {totalGrabs:N0} | {(double)totalGrabs / opts.Matches:F1} |");
        sb.AppendLine($"| Explosions | {totalExp:N0} | {(double)totalExp / opts.Matches:F1} |");
        sb.AppendLine($"| Dynamic Objects Destroyed | {totalDestroyed:N0} | {(double)totalDestroyed / opts.Matches:F1} |");
        sb.AppendLine();
        sb.AppendLine("## Watchdog Anomaly Breakdown");
        if (anomalyAgg.Count == 0)
        {
            sb.AppendLine("- Zero anomalies detected across all matches.");
        }
        else
        {
            foreach (var kv in anomalyAgg.OrderByDescending(k => k.Value))
                sb.AppendLine($"- `{kv.Key}`: **{kv.Value}**");
            var details = results.Where(r => r != null).SelectMany(r => r.AnomalyDetails).Take(15).ToList();
            if (details.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("### Sample Anomaly Details");
                foreach (var d in details)
                    sb.AppendLine($"- {d}");
            }
        }
        if (!savedRepros.IsEmpty)
        {
            sb.AppendLine();
            sb.AppendLine("## Auto-Saved Anomaly Repro Files (`.sfrep`)");
            foreach (var p in savedRepros.OrderBy(x => x))
                sb.AppendLine($"- `{Path.GetFileName(p)}`");
        }
        sb.AppendLine();

        File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);

        var statsObj = new
        {
            mapId = opts.MapId,
            matches = opts.Matches,
            botsPerMatch = opts.BotsPerMatch,
            totalTicks,
            elapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 3),
            ticksPerSecond = Math.Round(ticksPerSec, 1),
            deterministic,
            crashes,
            watchdogErrors = totalErrs,
            watchdogWarnings = totalWarns,
            totals = new { totalShots, totalMelee, totalKicks, totalDives, totalGrabs, totalExp, totalDestroyed },
            anomalies = anomalyAgg,
            savedRepros = savedRepros.OrderBy(x => x).ToArray()
        };
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(statsObj, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);

        Console.WriteLine($"[BotArena] Completed {opts.Matches} matches ({opts.BotsPerMatch} bots each) = {totalTicks:N0} ticks in {sw.Elapsed.TotalSeconds:F2}s ({ticksPerSec:N0} ticks/sec)");
        Console.WriteLine($"           Determinism: {(deterministic ? "PASS" : "FAIL")} | Crashes: {crashes} | Watchdog: {totalErrs} errors, {totalWarns} warnings");
        Console.WriteLine($"           Combat: {totalShots:N0} shots, {totalMelee:N0} melee hits, {totalKicks:N0} kicks, {totalDives:N0} dives, {totalGrabs:N0} grabs, {totalExp:N0} explosions");
        Console.WriteLine($"           Report: {reportPath}");

        return (deterministic && crashes == 0 && totalErrs == 0) ? 0 : 1;
    }

    private static BotArenaMatchResult SimulateMatch(
        GameContentRegistry content,
        BotArenaOptions opts,
        int matchIndex,
        bool recordReplay,
        Func<GameSimulation, ulong, string?>? onAnomalySaveRepro = null)
    {
        ulong seed = opts.BaseSeed + (ulong)(matchIndex * 7919);
        var telemetry = new TelemetryLogger(logDirectory: null); // in-memory counters only (zero disk I/O overhead)
        long dives = 0, grabs = 0, kicks = 0, explosions = 0, destroyed = 0, meleeHits = 0;

        try
        {
            var sim = new GameSimulation(content, opts.MapId, seed: seed, telemetry: telemetry)
            {
                AutoManageRounds = true,
                RoundsToWin = 1,
                Replay = recordReplay ? new ReplayRecorder() : null
            };

            var configs = new List<PlayerSpawnConfig>(opts.BotsPerMatch);
            for (int b = 0; b < opts.BotsPerMatch; b++)
            {
                configs.Add(new PlayerSpawnConfig
                {
                    PlayerId = b,
                    Name = $"Bot_{b + 1}",
                    CharacterIndex = (b % 8) + 1,
                    Team = 0 // Free-for-all chaos
                });
            }
            sim.ConfigurePlayers(configs, startWithCountdown: false);

            var loadoutRng = new TickRng(seed ^ 0x55AA55AAUL);
            for (int b = 0; b < sim.Players.Count; b++)
            {
                var p = sim.Players[b];
                p.IsBot = true;
                // Equip varied weapons so all weapon classes get exercised across matches
                if (loadoutRng.NextDouble() < 0.75)
                {
                    string gun = StarterFirearms[(int)(loadoutRng.NextDouble() * StarterFirearms.Length) % StarterFirearms.Length];
                    p.GiveWeapon(gun);
                }
                if (loadoutRng.NextDouble() < 0.5)
                {
                    string melee = StarterMelees[(int)(loadoutRng.NextDouble() * StarterMelees.Length) % StarterMelees.Length];
                    p.GiveWeapon(melee);
                }
                if (loadoutRng.NextDouble() < 0.4)
                {
                    p.GiveWeapon(loadoutRng.NextDouble() < 0.5 ? "GRENADE" : "MOLOTOV");
                }
            }

            var driver = new CombatBotDriver(seed ^ 0x123456789ABCDEFUL);
            int ticks = 0;
            while (ticks < opts.MaxTicksPerMatch && sim.Phase == RoundPhase.Playing)
            {
                var inputs = driver.ComputeInputs(sim);
                sim.Step(inputs);
                ticks++;
            }

            // Count recent events from telemetry counters / anomaly map
            foreach (var ev in telemetry.GetRecentEvents())
            {
                switch (ev.EventType)
                {
                    case "dive_start": dives++; break;
                    case "dive_grab": grabs++; break;
                    case "kick": kicks++; break;
                    case "explosion_triggered": explosions++; break;
                    case "object_destroyed": destroyed++; break;
                    case "melee_hit": meleeHits++; break;
                }
            }

            var anomalyMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var anomalyDetails = new List<string>();
            foreach (var rec in sim.Watchdog.Records)
            {
                anomalyMap[rec.Code] = anomalyMap.GetValueOrDefault(rec.Code) + 1;
                if (anomalyDetails.Count < 5)
                    anomalyDetails.Add($"match={matchIndex} seed={seed} t={rec.Tick} p={rec.PlayerId} [{rec.Code}] {rec.Message}");
            }

            string? reproPath = null;
            if ((sim.Watchdog.ErrorCount > 0 || sim.Watchdog.WarnCount > 0) && onAnomalySaveRepro != null)
            {
                reproPath = onAnomalySaveRepro(sim, seed);
            }

            return new BotArenaMatchResult
            {
                MatchIndex = matchIndex,
                Seed = seed,
                TicksSimulated = ticks,
                WinnerPlayerId = sim.LastWinnerPlayerId,
                FinalHash = sim.ComputeStateHash(),
                ShotsFired = telemetry.ShotsFired,
                MeleeHits = meleeHits,
                Explosions = explosions,
                Dives = dives,
                DiveGrabs = grabs,
                Kicks = kicks,
                ObjectsDestroyed = destroyed,
                WatchdogErrors = sim.Watchdog.ErrorCount,
                WatchdogWarnings = sim.Watchdog.WarnCount,
                Anomalies = anomalyMap,
                AnomalyDetails = anomalyDetails,
                SavedReproPath = reproPath
            };
        }
        catch (Exception ex)
        {
            return new BotArenaMatchResult
            {
                MatchIndex = matchIndex,
                Seed = seed,
                ExceptionMessage = ex.ToString()
            };
        }
    }
}
