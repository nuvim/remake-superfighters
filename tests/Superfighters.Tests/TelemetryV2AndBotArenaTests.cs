using System.Text.Json;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Xunit;

namespace Superfighters.Tests;

public sealed class TelemetryV2AndBotArenaTests
{
    private static GameContentRegistry LoadContent()
    {
        var loader = new ModLoader();
        return loader.Load(
            Path.Combine(RepoPaths.Root, "content", "base"),
            Path.Combine(RepoPaths.Root, "mods"),
            Path.Combine(RepoPaths.Root, "decompiled", "assets"));
    }

    [Fact]
    public void TelemetryV2_SessionDir_FrameProfiler_And_Manifest_WriteCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"sf_telv2_{Guid.NewGuid():N}");
        string mirrorPath = Path.Combine(tempDir, "mirror_latest_summary.md");
        try
        {
            using (var tel = new TelemetryLogger(tempDir, "session", exactFileName: "telemetry.jsonl")
            {
                ModeLabel = "sandbox",
                MapId = "storage",
                EnablePlayerTickStream = true,
                MirrorSummaryPath = mirrorPath
            })
            {
                tel.RecordFrameProfile(10, 16.5, 1.2, 4.1, 0.8, 10.1, 0.3, 0);
                tel.RecordFrameProfile(11, 44.2, 1.5, 6.2, 1.0, 35.1, 0.4, 1); // spike
                tel.WriteSessionManifest("remake_test", "video.mp4", 30, DateTime.UtcNow);
                tel.Flush();

                Assert.Equal(1, tel.FrameSpikeCount);
                Assert.True(tel.TotalEvents >= 2);
            }

            string jsonl = Path.Combine(tempDir, "telemetry.jsonl");
            string summary = Path.Combine(tempDir, "latest_summary.md");
            string manifest = Path.Combine(tempDir, "session_manifest.json");

            Assert.True(File.Exists(jsonl));
            Assert.True(File.Exists(summary));
            Assert.True(File.Exists(mirrorPath));
            Assert.True(File.Exists(manifest));

            string summaryText = File.ReadAllText(summary);
            Assert.Contains("Frame-Phase Profiler Breakdown", summaryText);
            Assert.Contains("Present / VSync (`presentMs`)", summaryText);

            using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
            Assert.Equal(2, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("remake", doc.RootElement.GetProperty("source").GetString());
            Assert.Equal("telemetry.jsonl", doc.RootElement.GetProperty("telemetryFile").GetString());

            string[] lines = File.ReadAllLines(jsonl);
            Assert.Contains(lines, l => l.Contains("\"frame_profile\""));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CombatBotDriver_IsBitExactDeterministic_And_ExercisesCombatWithoutErrors()
    {
        var content = LoadContent();

        (ulong Hash, long Shots, int Errors) RunOnce(ulong seed)
        {
            var tel = new TelemetryLogger();
            var sim = new GameSimulation(content, "storage", seed: seed, telemetry: tel)
            {
                AutoManageRounds = false
            };

            var configs = Enumerable.Range(0, 6).Select(i => new PlayerSpawnConfig
            {
                PlayerId = i,
                Name = $"Bot_{i + 1}",
                CharacterIndex = (i % 8) + 1,
                Team = 0
            });
            sim.ConfigurePlayers(configs, startWithCountdown: false);

            string[] guns = { "PISTOL", "UZI", "SHOTGUN", "RIFLE", "MAGNUM", "SNIPER" };
            for (int i = 0; i < sim.Players.Count; i++)
            {
                sim.Players[i].IsBot = true;
                sim.Players[i].GiveWeapon(guns[i % guns.Length]);
                sim.Players[i].GiveWeapon("GRENADE");
            }

            var driver = new CombatBotDriver(seed ^ 0xCAFEBABEUL);
            for (int t = 0; t < 360; t++)
            {
                var inputs = driver.ComputeInputs(sim);
                sim.Step(inputs);
            }

            return (sim.ComputeStateHash(), tel.ShotsFired, sim.Watchdog.ErrorCount);
        }

        var runA = RunOnce(987654);
        var runB = RunOnce(987654);

        Assert.Equal(runA.Hash, runB.Hash);
        Assert.Equal(runA.Shots, runB.Shots);
        Assert.Equal(0, runA.Errors);
        Assert.True(runA.Shots > 0, "Bots should aim and fire weapons during 15s FFA combat.");
    }
}
