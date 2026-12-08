using System.Text.Json;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Xunit;

namespace Superfighters.Tests;

public sealed class TelemetryAndReplayTests
{
    [Fact]
    public void HeadlessStorage300TicksProducesValidJsonlZeroWatchdogErrorsAndDeterministicReplay()
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

        string tempLogDir = Path.Combine(Path.GetTempPath(), "sf_telemetry_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            ulong hash1;
            string replayPath;
            string? jsonlPath;

            using (var logger = new TelemetryLogger(tempLogDir, "test_session"))
            {
                jsonlPath = logger.JsonlFilePath;
                var sim = new GameSimulation(reg, "storage", seed: 202601, telemetry: logger)
                {
                    Replay = new ReplayRecorder(),
                    AutoManageRounds = false
                };

                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "P1", CharacterIndex = 1, Team = 1 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "P2", CharacterIndex = 2, Team = 2 }
                });

                for (int t = 0; t < 300; t++)
                {
                    InputButtons b0 = (t / 40) % 2 == 0 ? InputButtons.Right : InputButtons.Left;
                    if (t % 45 == 10) b0 |= InputButtons.Jump;
                    InputButtons b1 = (t / 35) % 2 == 0 ? InputButtons.Left : InputButtons.Right;
                    if (t % 50 == 20) b1 |= InputButtons.Jump;

                    sim.Step(new[]
                    {
                        new InputFrame(t, 0, b0),
                        new InputFrame(t, 1, b1)
                    });
                }

                Assert.Equal(0, sim.Watchdog.ErrorCount);
                Assert.Equal(TickRingBuffer.DefaultCapacity, sim.RingBuffer.Count);

                replayPath = sim.TriggerUserBugMarker(tempLogDir, "automated test F9")!;
                hash1 = sim.ComputeStateHash();
            }

            // Verify JSONL file has valid JSON on every line and contains USER_BUG_MARKER
            Assert.NotNull(jsonlPath);
            Assert.True(File.Exists(jsonlPath));
            var lines = File.ReadAllLines(jsonlPath!);
            Assert.NotEmpty(lines);
            bool foundMarker = false;
            foreach (string line in lines)
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("EventType", out var et) && et.GetString() == "USER_BUG_MARKER")
                    foundMarker = true;
            }
            Assert.True(foundMarker, "Expected USER_BUG_MARKER in JSONL log.");

            // Verify latest_summary.md exists and has Metrics section
            string summaryPath = Path.Combine(tempLogDir, "latest_summary.md");
            Assert.True(File.Exists(summaryPath));
            string summaryText = File.ReadAllText(summaryPath);
            Assert.Contains("# Superfighters Session Telemetry Summary", summaryText);
            Assert.Contains("User Bug Markers (F9)", summaryText);

            // Replay .sfrep from scratch and verify bit-identical final state hash!
            var replay = ReplayRecorder.Load(replayPath);
            Assert.Equal(300, replay.Ticks.Count);
            Assert.Equal(hash1, replay.ExpectedFinalHash);

            var sim2 = new GameSimulation(reg, replay.MapId, seed: replay.Seed) { AutoManageRounds = false };
            sim2.ConfigurePlayers(replay.Players.Select(p => new PlayerSpawnConfig
            {
                PlayerId = p.PlayerId,
                Name = p.Name,
                CharacterIndex = p.CharacterIndex,
                Team = p.Team,
                SpawnX = p.SpawnX,
                SpawnY = p.SpawnY
            }));

            foreach (var tickRow in replay.Ticks)
            {
                var frames = new List<InputFrame>(replay.Players.Count);
                for (int i = 0; i < replay.Players.Count; i++)
                {
                    frames.Add(new InputFrame(tickRow.Tick, replay.Players[i].PlayerId, (InputButtons)tickRow.ButtonsByPlayer[i]));
                }
                sim2.Step(frames);
            }

            Assert.Equal(hash1, sim2.ComputeStateHash());
        }
        finally
        {
            if (Directory.Exists(tempLogDir))
                Directory.Delete(tempLogDir, recursive: true);
        }
    }

    [Fact]
    public void TelemetryLoggerFlushesSessionStartImmediatelyBeforeDispose()
    {
        string tempLogDir = Path.Combine(Path.GetTempPath(), "sf_telemetry_flush_" + Guid.NewGuid().ToString("N"));
        try
        {
            using var logger = new TelemetryLogger(tempLogDir, "flush_check");
            logger.Flush();

            Assert.NotNull(logger.JsonlFilePath);
            Assert.True(File.Exists(logger.JsonlFilePath));

            // Read with FileShare.ReadWrite while logger is still open (simulating abrupt exit / live tail)
            using var fs = new FileStream(logger.JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            string content = sr.ReadToEnd();
            Assert.False(string.IsNullOrWhiteSpace(content));
            Assert.Contains("\"session_start\"", content);
        }
        finally
        {
            if (Directory.Exists(tempLogDir))
                Directory.Delete(tempLogDir, recursive: true);
        }
    }
}
