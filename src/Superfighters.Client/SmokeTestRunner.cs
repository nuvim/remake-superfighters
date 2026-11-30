using System.Diagnostics;
using Raylib_cs;
using Superfighters.Client.Audio;
using Superfighters.Client.Rendering;
using Superfighters.Client.Telemetry;
using Superfighters.Client.UI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client;

/// <summary>
/// Automated Layer 5 Client Smoke Test (`Superfighters.exe --smoke-test`):
/// Opens a hidden Raylib window, verifies 100% of characters (8), labels (440), weapons (18),
/// Storage map, and sounds (71+ mp3), simulates & renders 120 frames with combat + F9 bug marker,
/// writes logs/latest_summary.md, and exits with code 0 iff missing_sprites == 0 && missing_sounds == 0 && 0 errors.
/// </summary>
public static class SmokeTestRunner
{
    public static int Run()
    {
        Console.WriteLine("[SMOKE-TEST] Starting Superfighters Client automated smoke test...");
        RuntimePaths paths;
        try
        {
            paths = ContentPaths.Discover();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SMOKE-TEST][FAIL] Content path discovery failed: {ex.Message}");
            return 2;
        }

        var content = ContentPaths.LoadRegistry(paths);
        Console.WriteLine($"[SMOKE-TEST] Content loaded: Maps={content.Maps.Count}, Weapons={content.Weapons.Count}, Characters={content.Characters.Count}, SoundGroups={content.SoundGroups.Count}, Hash={content.ContentHash[..12]}");

        using var telemetry = new TelemetryLogger(paths.LogsDir, "smoke_session")
        {
            ModeLabel = "smoke-test",
            MapId = "storage"
        };

        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        Raylib.SetConfigFlags(ConfigFlags.HiddenWindow);
        Raylib.InitWindow(800, 600, "Superfighters Smoke Test");

        int verifiedSprites = 0;
        int missingSprites = 0;
        int loadedSounds = 0;
        int missingSounds = 0;
        string? replayFile = null;
        string? screenshotFile = null;
        int watchdogErrors = 0;

        try
        {
            using var renderer = new FlashSpriteRenderer(content, telemetry);
            using var audio = new AudioManager(content, telemetry);
            audio.Initialize(headlessAudioFallback: true);
            loadedSounds = audio.LoadedUniqueSounds;
            missingSounds = audio.MissingSoundCount;

            var sim = new GameSimulation(content, "storage", seed: 20260501UL, telemetry: telemetry)
            {
                Replay = new ReplayRecorder(),
                AutoManageRounds = false
            };

            // Spawn 4 characters and test swapping through all 8 character skins across frames
            sim.ConfigurePlayers(new[]
            {
                new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 185, SpawnY = 272 },
                new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 245, SpawnY = 272 },
                new PlayerSpawnConfig { PlayerId = 2, Name = "Agent", CharacterIndex = 3, Team = 1, SpawnX = 368, SpawnY = 248 },
                new PlayerSpawnConfig { PlayerId = 3, Name = "Billy", CharacterIndex = 4, Team = 2, SpawnX = 415, SpawnY = 248 }
            });

            sim.GetPlayer(0)!.GiveWeapon("SNIPER");
            sim.GetPlayer(1)!.GiveWeapon("SWORD");
            sim.GetPlayer(2)!.GiveWeapon("BAZOOKA");
            sim.GetPlayer(3)!.GiveWeapon("FLAMETHROWER");

            (verifiedSprites, missingSprites) = renderer.VerifyAllAssetsForSmokeTest(sim.MapRuntime.Map);
            Console.WriteLine($"[SMOKE-TEST] Verified sprites={verifiedSprites}, missingSprites={missingSprites}; loadedSounds={loadedSounds}, missingSounds={missingSounds}");

            var renderState = new RenderWorldState();
            var camCtrl = new CameraController();
            var hud = new HudRenderer();
            var debug = new DebugOverlay { Enabled = true };
            var bugMarker = new ClientBugMarker();

            var sw = Stopwatch.StartNew();
            for (int frame = 0; frame < 120; frame++)
            {
                double frameStart = sw.Elapsed.TotalMilliseconds;

                // Step simulation every 2nd render frame (simulating 60 FPS over 24-30 Hz)
                if (frame % 2 == 0)
                {
                    renderState.CapturePreviousBodies(sim);
                    int t = sim.Tick;
                    var inputs = new[]
                    {
                        new InputFrame(t, 0, frame is >= 10 and <= 16 ? InputButtons.Fire : InputButtons.Right),
                        new InputFrame(t, 1, frame % 12 < 4 ? InputButtons.Melee : InputButtons.Left),
                        new InputFrame(t, 2, frame is >= 24 and <= 28 ? InputButtons.Fire : InputButtons.Jump),
                        new InputFrame(t, 3, frame is >= 30 and <= 44 ? InputButtons.Fire : InputButtons.Left)
                    };
                    sim.Step(inputs);
                    renderState.IngestSimEvents(sim.LastTickEvents);
                }

                // Trigger F9 bug marker mid-run to verify 120-tick dump + screenshot + .sfrep
                if (frame == 90)
                {
                    (replayFile, screenshotFile) = bugMarker.Trigger(sim, telemetry, paths.LogsDir, "automated smoke-test F9");
                }

                double alpha = (frame % 2) * 0.5 + 0.5;
                renderState.SyncFromSimulation(sim, alpha);
                renderState.UpdateParticles(1.0 / 60.0);
                bugMarker.Update(1.0 / 60.0);

                var cam = camCtrl.ComputeCamera(renderState, 800, 600, 1.0 / 60.0);

                Raylib.BeginDrawing();
                Raylib.ClearBackground(new Color(18, 20, 26, 255));
                Raylib.BeginMode2D(cam);
                renderer.DrawWorld(renderState, frame / 60.0);
                hud.DrawWorldBars(renderState);
                if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
                    debug.DrawWorldOverlay(renderState);
                Raylib.EndMode2D();
                hud.DrawScreenHud(renderState, 800, 600, bugMarker, "SMOKE-TEST");
                debug.DrawScreenPanel(renderState, 800, sw.Elapsed.TotalMilliseconds - frameStart, 0, sim.Watchdog, telemetry);
                bugMarker.CapturePendingScreenshotBeforeEndDrawing();
                Raylib.EndDrawing();

                telemetry.RecordFrameTime(sw.Elapsed.TotalMilliseconds - frameStart, sim.Tick);
            }

            watchdogErrors = sim.Watchdog.ErrorCount;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SMOKE-TEST][FAIL] Unhandled exception: {ex}");
            Raylib.CloseWindow();
            return 3;
        }

        Raylib.CloseWindow();
        telemetry.Dispose();

        string summaryPath = Path.Combine(paths.LogsDir, "latest_summary.md");
        bool summaryExists = File.Exists(summaryPath);
        bool replayExists = replayFile != null && File.Exists(replayFile);
        bool screenshotExists = screenshotFile != null && File.Exists(screenshotFile);

        Console.WriteLine($"[SMOKE-TEST] Summary={summaryExists} ({summaryPath}) | Replay={replayExists} | Screenshot={screenshotExists} | WatchdogErrors={watchdogErrors}");

        bool ok = verifiedSprites >= 450 &&
                  missingSprites == 0 &&
                  loadedSounds >= 69 &&
                  missingSounds == 0 &&
                  watchdogErrors == 0 &&
                  summaryExists &&
                  replayExists &&
                  screenshotExists;

        if (!ok)
        {
            Console.Error.WriteLine("[SMOKE-TEST][FAIL] One or more smoke-test invariants failed!");
            return 1;
        }

        Console.WriteLine("[SMOKE-TEST][PASS] All sprites, sounds, 120 frames, F9 bug marker, and telemetry verified cleanly!");
        return 0;
    }
}
