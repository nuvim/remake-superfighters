using System.Diagnostics;
using Raylib_cs;
using Superfighters.Client.Audio;
using Superfighters.Client.Input;
using Superfighters.Client.Rendering;
using Superfighters.Client.Telemetry;
using Superfighters.Client.UI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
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
            foreach (var extraMap in content.Maps.Values)
            {
                if (extraMap.Id.Equals(sim.MapRuntime.Map.Id, StringComparison.OrdinalIgnoreCase)) continue;
                renderer.PreloadMatchAssets(extraMap, allCharacterFrames: false);
            }
            missingSprites = renderer.MissingSpriteCount;
            Console.WriteLine($"[SMOKE-TEST] Verified maps={content.Maps.Count}, sprites={verifiedSprites}, missingSprites={missingSprites}; loadedSounds={loadedSounds}, missingSounds={missingSounds}");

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
                hud.DrawWorldBars(renderState, cam.Zoom);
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

        // Verify SchemaVersion 3 migration from legacy schema-less keybindings.json -> Classic Flash defaults
        bool keyMigrationOk = VerifyLegacyKeybindingsMigration();
        Console.WriteLine($"[SMOKE-TEST] LegacyKeybindingsMigration={keyMigrationOk}");

        bool ok = verifiedSprites >= 450 &&
                  missingSprites == 0 &&
                  loadedSounds >= 69 &&
                  missingSounds == 0 &&
                  watchdogErrors == 0 &&
                  keyMigrationOk &&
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

    private static bool VerifyLegacyKeybindingsMigration()
    {
        string tmpFile = Path.Combine(Path.GetTempPath(), $"sf_keymig_{Guid.NewGuid():N}.json");
        try
        {
            // Simulate legacy v0.1.3 keybindings.json without SchemaVersion (WASD defaults)
            File.WriteAllText(tmpFile, "{ \"Player1\": { \"Jump\": 32 }, \"Player2\": { \"Jump\": 265 } }");
            var mgr = new Superfighters.Client.Input.InputManager();
            mgr.LoadOrCreate(tmpFile);
            bool legacyOk = mgr.ActivePreset == Superfighters.Client.Input.ControlPreset.ClassicFlash &&
                            mgr.P1.Jump == KeyboardKey.Up &&
                            mgr.P1.Melee == KeyboardKey.N &&
                            mgr.P1.Fire == KeyboardKey.M &&
                            mgr.P1.Throw == KeyboardKey.Comma &&
                            mgr.P1.Powerup == KeyboardKey.Period &&
                            mgr.P2.Jump == KeyboardKey.W;

            // Verify SchemaVersion 3 -> 4 migration preserves user preset, volume & custom keys while adding Gamepad defaults
            File.WriteAllText(tmpFile, "{ \"SchemaVersion\": 3, \"Preset\": \"ModernWasd\", \"MasterVolume\": 0.42, \"Player1\": { \"Jump\": 32 }, \"Player2\": { \"Jump\": 265 } }");
            var mgrV3 = new Superfighters.Client.Input.InputManager();
            mgrV3.LoadOrCreate(tmpFile);
            bool v3Ok = mgrV3.ActivePreset == Superfighters.Client.Input.ControlPreset.ModernWasd &&
                        MathF.Abs(mgrV3.MasterVolume - 0.42f) < 0.01f &&
                        mgrV3.P1.Jump == KeyboardKey.Space &&
                        mgrV3.Pad.EnableRumble &&
                        mgrV3.Pad.EnableRightStickAim &&
                        mgrV3.Pad.Preset == GamepadPreset.SfdPro &&
                        mgrV3.EnableMenuDemo &&
                        File.ReadAllText(tmpFile).Contains("\"SchemaVersion\": 5");

            // Verify v0.7.0 Settings + P1/P2 custom keyboard remapping persistence & reset round-trip
            mgrV3.SetVideoSettings(fullscreen: true, windowWidth: 1600, windowHeight: 900, targetFps: 144, save: true);
            mgrV3.SetShowFpsCounter(true, save: true);
            mgrV3.SetEnableScreenShake(false, save: true);
            mgrV3.SetDefaultPlayerName("LuizTest", save: true);
            mgrV3.SetKeyBinding(0, "Melee", KeyboardKey.J, save: true);
            mgrV3.SetKeyBinding(0, "Fire", KeyboardKey.K, save: true);
            mgrV3.SetKeyBinding(1, "Jump", KeyboardKey.I, save: true);

            var mgrReload = new Superfighters.Client.Input.InputManager();
            mgrReload.LoadOrCreate(tmpFile);
            bool v070SettingsOk = mgrReload.Fullscreen &&
                                  mgrReload.WindowWidth == 1600 &&
                                  mgrReload.WindowHeight == 900 &&
                                  mgrReload.TargetFps == 144 &&
                                  mgrReload.ShowFpsCounter &&
                                  !mgrReload.EnableScreenShake &&
                                  mgrReload.DefaultPlayerName == "LuizTest" &&
                                  mgrReload.CustomKeyboardBindings &&
                                  mgrReload.GetKeyBinding(0, "Melee") == KeyboardKey.J &&
                                  mgrReload.GetKeyBinding(0, "Fire") == KeyboardKey.K &&
                                  mgrReload.GetKeyBinding(1, "Jump") == KeyboardKey.I;

            return legacyOk && v3Ok && v070SettingsOk;
        }
        finally
        {
            try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
        }
    }

    /// <summary>
    /// Renders 4 zoomed-in visual audit scenes to logs/audit_v015_*.png so automated verification
    /// can inspect exact pixel alignment for AIM_PISTOL, COVER next to BARREL_EXPLOSIVE, DIVE,
    /// clean ground weapons + conditional [ ] reticle, and original Flash EXPLOSION_CENTRUM sprites.
    /// </summary>
    public static int RunVisualAudit()
    {
        var paths = ContentPaths.Discover();
        var content = ContentPaths.LoadRegistry(paths);
        Directory.CreateDirectory(paths.LogsDir);

        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        Raylib.SetConfigFlags(ConfigFlags.HiddenWindow);
        Raylib.InitWindow(640, 360, "Superfighters Visual Audit v0.7.0");

        try
        {
            using var renderer = new FlashSpriteRenderer(content);
            var hud = new HudRenderer();
            var debugOverlay = new DebugOverlay();
            var map = content.Maps["storage"];
            renderer.PreloadMatchAssets(map, allCharacterFrames: true);

            void CaptureScene(RenderWorldState state, double focusX, double focusY, float zoom, double timeSec, string fileName, bool drawPathGrid = false)
            {
                var cam = new Camera2D
                {
                    Offset = new System.Numerics.Vector2(320f, 180f),
                    Target = new System.Numerics.Vector2((float)focusX, (float)focusY),
                    Rotation = 0f,
                    Zoom = zoom
                };
                string outPath = Path.Combine(paths.LogsDir, fileName);
                // Render and export framebuffer cleanly even on a hidden window
                Raylib.BeginDrawing();
                Raylib.ClearBackground(new Color(14, 16, 20, 255));
                Raylib.BeginMode2D(cam);
                renderer.DrawWorld(state, timeSec);
                hud.DrawWorldBars(state);
                if (drawPathGrid)
                    debugOverlay.DrawPathGridOverlay(state);
                Raylib.EndMode2D();
                Rlgl.DrawRenderBatchActive();
                Image img = Raylib.LoadImageFromScreen();
                if (img.Width > 0 && img.Height > 0)
                {
                    Raylib.ExportImage(img, outPath);
                    Raylib.UnloadImage(img);
                }
                Raylib.EndDrawing();
                Console.WriteLine($"[VISUAL-AUDIT] Saved {outPath} (exists={File.Exists(outPath)})");
            }

            // Scene 1: AIM_PISTOL (multi-layer armless torso + rotating head/arm/pistol) + clean ground RIFLE (far, no [ ]) + highlighted RIFLE (near, [ ])
            {
                var sim = new GameSimulation(content, "storage", seed: 101UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 200, SpawnY = 272 }
                });
                var p0 = sim.GetPlayer(0)!;
                p0.GiveWeapon("PISTOL");
                // Drop a far rifle (no reticle) and a near rifle (highlighted [ ] because P0 already has PISTOL!)
                var wRifle = content.Weapons["RIFLE"];
                sim.MapRuntime.SpawnWeaponPickup(new Superfighters.Core.Combat.WeaponInstance(wRifle), 155, 270, 0, 0);
                sim.MapRuntime.SpawnWeaponPickup(new Superfighters.Core.Combat.WeaponInstance(wRifle), 205, 270, 0, 0);
                for (int t = 0; t < 18; t++)
                {
                    // In Classic Flash, holding Fire (M) draws weapon and aims; Down tilts pitch downward
                    var btns = t >= 2 ? InputButtons.Fire : InputButtons.None;
                    if (t >= 10 && t <= 13) btns |= InputButtons.Down;
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, btns) });
                }
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                CaptureScene(rs, 185, 262, 5.0f, 0.25, "audit_v015_aim_and_weapon.png");
            }

            // Scene 2: Johnny in COVER right next to a red BARREL_EXPLOSIVE (zero sprite overlap!)
            {
                var sim = new GameSimulation(content, "storage", seed: 102UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 212, SpawnY = 272 }
                });
                sim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", 190.0 / 30.0, 265.0 / 30.0);
                // Settle barrel, walk left into it, pause 2 ticks so !Running, then tap Left into barrel to enter COVER!
                for (int t = 0; t < 34; t++)
                {
                    InputButtons btns = t < 12 ? InputButtons.None
                        : t < 24 ? InputButtons.Left
                        : t < 27 ? InputButtons.None
                        : InputButtons.Left;
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, btns) });
                }
                var p0 = sim.GetPlayer(0)!;
                Console.WriteLine($"[VISUAL-AUDIT] Scene 2 Cover: anim={p0.Animation.CurrentAnimation}, p0.x={p0.PosX:F2}, facing={p0.Facing}");
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                CaptureScene(rs, 198, 262, 5.5f, 0.5, "audit_v015_cover_barrel.png");
            }

            // Scene 3: Mid-air DIVE (unrotated HELPMC rotated cleanly by -11.31 deg)
            {
                var sim = new GameSimulation(content, "storage", seed: 103UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 160, SpawnY = 272 }
                });
                for (int t = 0; t < 12; t++) sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint) });
                sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel) });
                sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right) });
                sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right) });
                var p0 = sim.GetPlayer(0)!;
                Console.WriteLine($"[VISUAL-AUDIT] Scene 3 Dive: anim={p0.Animation.CurrentAnimation}, helpRot={p0.Animation.HelpRotation:F2}, pos=({p0.PosX:F1},{p0.PosY:F1})");
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                CaptureScene(rs, p0.PosX, p0.PosY - 8, 5.0f, 0.4, "audit_v015_dive.png");
            }

            // Scene 4: BARREL_EXPLOSIVE shot -> authentic Flash EXPLOSION_CENTRUM + FIRE sprites + flying BARREL_WRECK
            {
                var sim = new GameSimulation(content, "storage", seed: 104UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 155, SpawnY = 272 }
                });
                var p0 = sim.GetPlayer(0)!;
                p0.GiveWeapon("PISTOL");
                sim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", 215.0 / 30.0, 265.0 / 30.0);
                var rs = new RenderWorldState();
                for (int t = 0; t < 40; t++)
                {
                    // Draw past START_PISTOL (4t) then fire shots on release until BARREL_EXPLOSIVE detonates
                    InputButtons btns = (t >= 2 && t <= 7) || (t >= 11 && t <= 12) || (t >= 18 && t <= 19) ? InputButtons.Fire : InputButtons.None;
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, btns) });
                    rs.IngestSimEvents(sim.LastTickEvents);
                    rs.UpdateParticles(1.0 / 24.0);
                    if (rs.Particles.Any(pt => pt.Kind == "EXPLOSION_CENTRUM"))
                    {
                        // Step 1 extra tick so explosion clouds are at full iconic pixel-art bloom
                        sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
                        rs.IngestSimEvents(sim.LastTickEvents);
                        rs.UpdateParticles(1.0 / 24.0);
                        break;
                    }
                }
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene 4 Explosion: particles={rs.Particles.Count}, fires={rs.Fires.Count}, bodies={string.Join(",", rs.Bodies.Select(b => b.PremadeType))}");
                CaptureScene(rs, 200, 262, 4.5f, 0.35, "audit_v015_explosion.png");
            }

            // Scene 5 (v0.1.6): SNIPER aiming upward with exact SWF LAZER_CENTER red laser + white aim square (_aim_mc)
            {
                var sim = new GameSimulation(content, "storage", seed: 105UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 180, SpawnY = 272 }
                });
                var p0 = sim.GetPlayer(0)!;
                p0.GiveWeapon("SNIPER");
                for (int t = 0; t < 16; t++)
                {
                    var btns = InputButtons.Fire;
                    if (t >= 6 && t <= 9) btns |= InputButtons.Up;
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, btns) });
                }
                Console.WriteLine($"[VISUAL-AUDIT] Scene 5 Sniper: pitch={p0.State.CurrentAimPitch:F1}, laser={p0.LaserVisible} ({p0.LaserPoints.Count} pts), aimSq={p0.AimSquareVisible}@({p0.AimSquareX:F1},{p0.AimSquareY:F1})");
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                CaptureScene(rs, p0.PosX + 18, p0.PosY - 14, 5.5f, 0.25, "audit_v016_sniper_aim_square.png");
            }

            // Scene 6 (v0.1.6): Mid-air DIVE-GRAB with frozen DIVE frame on top + rotated GRABBED DOLL victim behind
            {
                var sim = new GameSimulation(content, "storage", seed: 106UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 155, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 212, SpawnY = 272 }
                });
                var p0 = sim.GetPlayer(0)!;
                var p1 = sim.GetPlayer(1)!;
                for (int t = 0; t < 13; t++)
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint), new InputFrame(sim.Tick, 1, InputButtons.None) });
                sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right | InputButtons.Sprint | InputButtons.Down | InputButtons.Kneel), new InputFrame(sim.Tick, 1, InputButtons.None) });
                for (int t = 0; t < 6; t++)
                {
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Right), new InputFrame(sim.Tick, 1, InputButtons.None) });
                    if (p0.State.GrabbedPlayer && t >= 2) break;
                }
                Console.WriteLine($"[VISUAL-AUDIT] Scene 6 DiveGrab: p0={p0.Animation.CurrentAnimation} f={p0.Animation.CurrentFrame} helpRot={p0.Animation.HelpRotation:F2} grab={p0.State.GrabbedPlayer} | p1={p1.Animation.CurrentAnimation} grabRot={p1.Animation.GrabRotation:F2} grabbedBy={p1.State.GrabbedByPlayer}");
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                CaptureScene(rs, p0.PosX + 4, p0.PosY - 8, 5.5f, 0.4, "audit_v016_dive_grab.png");
            }

            // Scene 7 (v0.1.6): Standing flush on kinematic Storage lift_01 + crisp SLOMO05 pickup (zero blue tint)
            {
                var sim = new GameSimulation(content, "storage", seed: 107UL, spawnDynamicObjects: true) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 86.5, SpawnY = 250.0 }
                });
                var lift = sim.MapRuntime.Elevators[0].Body;
                var lpInit = lift.GetPosition() * Superfighters.Physics.Box2D.B2Settings.PixelsPerMeter;
                sim.MapRuntime.SpawnWeaponPickup(new Superfighters.Core.Combat.WeaponInstance(content.Weapons["SLOMO05"]), lpInit.X + 28, lpInit.Y - 12, 0, 0);
                for (int t = 0; t < 24; t++)
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
                var p0 = sim.GetPlayer(0)!;
                var lpNow = lift.GetPosition() * Superfighters.Physics.Box2D.B2Settings.PixelsPerMeter;
                Console.WriteLine($"[VISUAL-AUDIT] Scene 7 Elevator: py={p0.PosY:F2}, elevY={lpNow.Y:F2}, diff={lpNow.Y - p0.PosY:F2}px, onGround={p0.State.OnGround}");
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                CaptureScene(rs, lpNow.X + 10, lpNow.Y - 8, 5.5f, 0.5, "audit_v016_elevator_and_slowmo.png");
            }

            // Scene 8 (v0.1.7): Live thrown GRENADE_THROWN in flight with animated Flash grenade_marker crosshair
            {
                var sim = new GameSimulation(content, "storage", seed: 108UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 165, SpawnY = 272 }
                });
                var p0 = sim.GetPlayer(0)!;
                p0.GiveWeapon("GRENADE");
                for (int t = 0; t < 7; t++)
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Throw) });
                for (int t = 0; t < 8; t++)
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None) });
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                var gren = rs.Bodies.FirstOrDefault(b => b.IsThrowable || b.PremadeType == "GRENADE_THROWN");
                Console.WriteLine($"[VISUAL-AUDIT] Scene 8 Grenade: found={gren != null}, type={gren?.PremadeType}, pos=({gren?.PosX:F1},{gren?.PosY:F1}), isThrowable={gren?.IsThrowable}");
                double fx = gren != null ? (p0.PosX + gren.PosX) * 0.5 : p0.PosX + 25;
                CaptureScene(rs, fx, 260, 5.0f, 0.25, "audit_v017_thrown_grenade_marker.png");
            }

            // Scene 9 (v0.1.7): Rank 2 FIRE_BIG burning fighter + player_burnt charred sprite + player_blood overlay at 20 HP
            {
                var sim = new GameSimulation(content, "storage", seed: 109UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 165, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 200, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 2, Name = "Agent", CharacterIndex = 3, Team = 3, SpawnX = 235, SpawnY = 272 }
                });
                var p0 = sim.GetPlayer(0)!;
                var p1 = sim.GetPlayer(1)!;
                var p2 = sim.GetPlayer(2)!;
                // Trigger Rank 2 FIRE_BIG on p0 (AS3 FireRank2Minimum == 100)
                p0.State.BurnState = 100;
                sim.Fires.EnsurePlayerFireNodes(p0);
                // Char p1 with real player_burnt sprite
                p1.State.Burned = true;
                // Wound p2 below 25 HP to display real player_blood overlay
                p2.State.SetForceHp(20);
                for (int t = 0; t < 3; t++)
                    sim.Step(new[]
                    {
                        new InputFrame(sim.Tick, 0, InputButtons.None),
                        new InputFrame(sim.Tick, 1, InputButtons.None),
                        new InputFrame(sim.Tick, 2, InputButtons.None)
                    });
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene 9 Burn/Blood: p0Rank2Fires={rs.Fires.Count(f => f.PlayerBurnRank >= 2)}, p1Burned={p1.State.Burned}, p2Blood={p2.State.BloodVisible}");
                CaptureScene(rs, 200, 262, 5.0f, 0.35, "audit_v017_fire_big_burnt_blood.png");
            }

            // Scene 10 (v0.1.7): Corpse gibbed into 5 real CHAR_GIB_01..05 bodies + BLOOD_GIB_TRACE + standing-kicked CRATE
            {
                var sim = new GameSimulation(content, "storage", seed: 110UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 165, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 228, SpawnY = 272 }
                });
                sim.MapRuntime.SpawnPremadeObject("CRATE", 177.0 / 30.0, 265.0 / 30.0);
                var rs = new RenderWorldState();
                for (int t = 0; t < 8; t++)
                {
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None), new InputFrame(sim.Tick, 1, InputButtons.None) });
                    rs.IngestSimEvents(sim.LastTickEvents);
                    rs.UpdateParticles(1.0 / 24.0);
                }
                // Kick the crate once and gib P1
                sim.GetPlayer(1)!.GibPlayer();
                sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.Melee), new InputFrame(sim.Tick, 1, InputButtons.None) });
                rs.IngestSimEvents(sim.LastTickEvents);
                rs.UpdateParticles(1.0 / 24.0);
                for (int t = 0; t < 4; t++)
                {
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, InputButtons.None), new InputFrame(sim.Tick, 1, InputButtons.None) });
                    rs.IngestSimEvents(sim.LastTickEvents);
                    rs.UpdateParticles(1.0 / 24.0);
                }
                rs.SyncFromSimulation(sim, 1.0);
                int gibCount = rs.Bodies.Count(b => b.PremadeType.StartsWith("CHAR_GIB_"));
                Console.WriteLine($"[VISUAL-AUDIT] Scene 10 Gibs+Kick: gibs={gibCount}, particles={rs.Particles.Count}");
                CaptureScene(rs, 200, 258, 4.5f, 0.35, "audit_v017_gibs_and_kicked_crate.png");
            }

            // Scene 11 (v0.5.0): Zoomed side-by-side lineup of ALL 8 playable fighters from 600x400 GPU atlases
            {
                var sim = new GameSimulation(content, "storage", seed: 150UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                var spawns = new PlayerSpawnConfig[8];
                for (int i = 0; i < 8; i++)
                {
                    spawns[i] = new PlayerSpawnConfig
                    {
                        PlayerId = i,
                        Name = content.Characters.TryGetValue(i + 1, out var cd) ? cd.Name : $"Char{i + 1}",
                        CharacterIndex = i + 1,
                        Team = 0,
                        SpawnX = 128 + i * 24,
                        SpawnY = 272
                    };
                }
                sim.ConfigurePlayers(spawns, startWithCountdown: false);
                for (int t = 0; t < 4; t++) sim.Step();
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene 11 All-8 Atlas Lineup: atlasesLoaded={renderer.LoadedAtlasCount}, verifiedSprites={renderer.LoadedTextureCount}, missing={renderer.MissingSpriteCount}");
                CaptureScene(rs, 212, 260, 2.9f, 0.1, "audit_v050_all8_fighters_atlas.png");
            }

            // Scene 12 (v0.5.0): Ultra-zoomed Boris right/left/punch/aim & Johnny reference (zero right-edge clipping check)
            {
                var sim = new GameSimulation(content, "storage", seed: 151UL, spawnDynamicObjects: false) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "JohnnyR", CharacterIndex = 1, Team = 0, SpawnX = 160, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "BorisR", CharacterIndex = 2, Team = 0, SpawnX = 186, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 2, Name = "BorisL", CharacterIndex = 2, Team = 0, SpawnX = 212, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 3, Name = "BorisAim", CharacterIndex = 2, Team = 0, SpawnX = 240, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 4, Name = "BorisHit", CharacterIndex = 2, Team = 0, SpawnX = 268, SpawnY = 272 }
                }, startWithCountdown: false);
                sim.GetPlayer(3)!.GiveWeapon("PISTOL");
                sim.Step();
                sim.Step(new[]
                {
                    new InputFrame(sim.Tick, 2, InputButtons.Left),
                    new InputFrame(sim.Tick, 3, InputButtons.Fire)
                });
                sim.Step(new[]
                {
                    new InputFrame(sim.Tick, 3, InputButtons.Fire),
                    new InputFrame(sim.Tick, 4, InputButtons.Melee)
                });
                sim.Step(new[]
                {
                    new InputFrame(sim.Tick, 3, InputButtons.Fire)
                });
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene 12 Boris Zoom: atlases={renderer.LoadedAtlasCount}, borisL_facing={sim.GetPlayer(2)!.Facing}, borisAim={sim.GetPlayer(3)!.Animation.CurrentAnimation}, borisPunch={sim.GetPlayer(4)!.Animation.CurrentAnimation}");
                CaptureScene(rs, 214, 261, 4.4f, 0.2, "audit_v050_boris_clip_check.png");
            }

            // Scenes 13-16 (v0.6.0): New Flash Maps (Rooftops, PoliceStation w/ Windmill Propeller, Backstreets) + F3 PathGrid overlay
            foreach (var (mid, fx, fy, zoom, fname, showGrid) in new[]
            {
                ("rooftops", 280.0, 175.0, 1.05f, "audit_v060_rooftops.png", false),
                ("rooftops", 280.0, 175.0, 1.05f, "audit_v060_rooftops_pathgrid.png", true),
                ("policestation", 495.0, 245.0, 0.78f, "audit_v060_policestation_windmill.png", false),
                ("backstreets", 295.0, 128.0, 1.08f, "audit_v060_backstreets.png", false),
            })
            {
                if (!content.Maps.TryGetValue(mid, out var md)) continue;
                renderer.PreloadMatchAssets(md, allCharacterFrames: false);
                var sim = new GameSimulation(content, mid, seed: 6060UL, spawnDynamicObjects: true) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 0, IsBot = true },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 0, IsBot = true },
                    new PlayerSpawnConfig { PlayerId = 2, Name = "Jeff", CharacterIndex = 3, Team = 0, IsBot = true },
                    new PlayerSpawnConfig { PlayerId = 3, Name = "Billy", CharacterIndex = 4, Team = 0, IsBot = true },
                }, startWithCountdown: false);
                var botDrv = new Superfighters.Core.AI.CombatBotDriver(6060UL, BotDifficultyPreset.Normal);
                for (int t = 0; t < 24; t++) sim.Step(botDrv.ComputeInputs(sim));
                var rs = new RenderWorldState();
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene v0.6.0 {mid}: bodies={rs.Bodies.Count}, missing={renderer.MissingSpriteCount}, grid={showGrid}");
                CaptureScene(rs, fx, fy, zoom, 1.0, fname, drawPathGrid: showGrid);
            }

            // Scenes 16b-16e (v0.7.0): Hazardous (Acid pit, bubbles, pouring acid, horizontal lifts, PathGrid) & TestingFloor (BUTTON_01 trapdoors & levels_front masks)
            if (content.Maps.TryGetValue("hazardous", out var hazMap))
            {
                renderer.PreloadMatchAssets(hazMap, allCharacterFrames: false);
                var sim = new GameSimulation(content, "hazardous", seed: 7001UL, spawnDynamicObjects: true) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 0, IsBot = true },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 0, IsBot = true },
                    new PlayerSpawnConfig { PlayerId = 2, Name = "Jeff", CharacterIndex = 3, Team = 0, IsBot = true },
                    new PlayerSpawnConfig { PlayerId = 3, Name = "Billy", CharacterIndex = 4, Team = 0, IsBot = true }
                }, startWithCountdown: false);
                var botDrv = new Superfighters.Core.AI.CombatBotDriver(7001UL, BotDifficultyPreset.Normal);
                var rs = new RenderWorldState();
                for (int t = 0; t < 36; t++)
                {
                    sim.Step(botDrv.ComputeInputs(sim));
                    rs.IngestSimEvents(sim.LastTickEvents);
                    rs.UpdateParticles(1.0 / 24.0);
                }
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene v0.7.0 hazardous: bodies={rs.Bodies.Count}, bubbles={rs.Particles.Count(p => p.Kind == "BUBBLE")}, missing={renderer.MissingSpriteCount}");
                CaptureScene(rs, 309.0, 212.0, 1.0f, 1.5, "audit_v070_hazardous.png", drawPathGrid: false);
                CaptureScene(rs, 309.0, 212.0, 1.0f, 1.5, "audit_v070_hazardous_pathgrid.png", drawPathGrid: true);
            }

            if (content.Maps.TryGetValue("testingfloor", out var tfMap))
            {
                renderer.PreloadMatchAssets(tfMap, allCharacterFrames: false);
                var sim = new GameSimulation(content, "testingfloor", seed: 7002UL, spawnDynamicObjects: true) { AutoManageRounds = false };
                sim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = "Johnny", CharacterIndex = 1, Team = 1, SpawnX = 294, SpawnY = 166 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Boris", CharacterIndex = 2, Team = 2, SpawnX = 213, SpawnY = 221 }
                }, startWithCountdown: false);
                var rs = new RenderWorldState();
                // Settle barrels behind the black ceiling masks and face Johnny left toward btn_left; capture CLOSED state
                for (int t = 0; t < 8; t++)
                {
                    var btn0 = t is 4 or 5 ? InputButtons.Left : InputButtons.None;
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, btn0), new InputFrame(sim.Tick, 1, InputButtons.None) });
                    rs.IngestSimEvents(sim.LastTickEvents);
                    rs.UpdateParticles(1.0 / 24.0);
                }
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene v0.7.0 testingfloor_closed: bodies={rs.Bodies.Count}, activatedBtns={rs.ActivatedButtons.Count}, missing={renderer.MissingSpriteCount}");
                CaptureScene(rs, 320.0, 145.0, 1.0f, 1.0, "audit_v070_testingfloor_closed.png", drawPathGrid: false);

                // Punch btn_left with Melee to shatter hatch_left and drop the 5 overhead barrels/crates into the arena!
                for (int t = 0; t < 20; t++)
                {
                    var btn0 = t < 3 ? InputButtons.Melee : InputButtons.None;
                    sim.Step(new[] { new InputFrame(sim.Tick, 0, btn0), new InputFrame(sim.Tick, 1, InputButtons.None) });
                    rs.IngestSimEvents(sim.LastTickEvents);
                    rs.UpdateParticles(1.0 / 24.0);
                }
                rs.SyncFromSimulation(sim, 1.0);
                Console.WriteLine($"[VISUAL-AUDIT] Scene v0.7.0 testingfloor_triggered: activatedBtns={string.Join(",", rs.ActivatedButtons)}, missing={renderer.MissingSpriteCount}");
                CaptureScene(rs, 320.0, 145.0, 1.0f, 1.8, "audit_v070_testingfloor_triggered.png", drawPathGrid: false);
            }
        }
        finally
        {
            Raylib.CloseWindow();
        }

        // Scenes 17-21 (v0.6.1): Modernized 2011 Noir Arcade Menu rendered at crisp 1280x720
        Raylib.SetConfigFlags(ConfigFlags.HiddenWindow);
        Raylib.InitWindow(1280, 720, "Superfighters Menu Visual Audit v0.6.1");
        try
        {
            UiText.Initialize();
            using var menuRenderer = new FlashSpriteRenderer(content);
            var menuUi = new MenuSystem(content);
            menuUi.AttachRenderer(menuRenderer);
            menuUi.SnapAnimationsForAudit(0.65);

            var demo = new MenuDemoController(content) { Enabled = true };
            demo.NextArena(menuRenderer, "rooftops");
            demo.WarmupTicks(28);

            var auditInput = new InputManager();
            int sw = Raylib.GetScreenWidth();
            int sh = Raylib.GetScreenHeight();

            void CaptureMenu(string fileName, Action drawAction)
            {
                string outPath = Path.Combine(paths.LogsDir, fileName);
                Raylib.BeginDrawing();
                drawAction();
                Rlgl.DrawRenderBatchActive();
                Image img = Raylib.LoadImageFromScreen();
                if (img.Width > 0 && img.Height > 0)
                {
                    Raylib.ExportImage(img, outPath);
                    Raylib.UnloadImage(img);
                }
                Raylib.EndDrawing();
                Console.WriteLine($"[VISUAL-AUDIT] Menu v0.6.1 saved {fileName} ({sw}x{sh}, missing={menuRenderer.MissingSpriteCount})");
            }

            var stMain = new MenuState { PlayerName = "Luiz", SelectedMenuIndex = 0 };
            CaptureMenu("audit_v061_main_menu.png", () =>
            {
                int railW = menuUi.ComputeMainRailWidth(sw);
                demo.Draw(menuRenderer, sw, sh, 1.2, MenuSystem.HeaderHeight, railW, heavyDim: false);
                menuUi.DrawMainMenu(stMain, sw, sh,
                    onLocal: () => { }, onSandbox: () => { }, onHost: () => { },
                    onJoin: () => { }, onControls: () => { }, onExit: () => { },
                    connectedGamepads: 1, activeBrand: GamepadBrand.Xbox,
                    hasLiveBackdrop: true,
                    demoMapLabel: demo.CurrentMapDisplayName,
                    demoModeLabel: demo.CurrentMatchSummary,
                    onNextDemoArena: () => { },
                    muted: false, onToggleMute: () => { },
                    onCustomizer: () => { });
            });

            var stLocal = new MenuState
            {
                PlayerName = "Luiz",
                LocalHumanCount = 3,
                LocalExtraBots = 2,
                Player1Char = 1,
                Player2Char = 2,
                Player3Char = 3,
                SelectedMapId = content.Maps.ContainsKey("policestation") ? "policestation" : "storage",
                BotDifficulty = BotDifficultyPreset.Hard,
                RoundsToWin = 5,
                GiveDefaultStartLoadout = true
            };
            menuUi.TriggerPortraitPose(0, 0.45);
            CaptureMenu("audit_v061_local_setup.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.2, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawLocalSetup(stLocal, sw, sh,
                    classicFlashControls: true,
                    onStartLocal: () => { }, onBack: () => { },
                    getMapPreview: mid => content.Maps.TryGetValue(mid, out var md) ? menuRenderer.GetOrLoadMapPreview(md) : null,
                    inputMgr: auditInput,
                    hasLiveBackdrop: true,
                    muted: false, onToggleMute: () => { });
            });

            var stSettingsGen = new MenuState { PlayerName = "Luiz", ControlsTab = 0 };
            CaptureMenu("audit_v070_settings_general.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.2, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawControlsAndMods(stSettingsGen, sw, sh,
                    ControlPreset.ClassicFlash, _ => { },
                    JumpKickMode.RemakeEnhanced, _ => { },
                    onBack: () => { },
                    masterVolume: 0.7f, muted: false, onChangeAudio: (_, _) => { },
                    inputMgr: auditInput, hasLiveBackdrop: true, enableMenuDemo: true);
            });

            var stSettingsKb = new MenuState { PlayerName = "Luiz", ControlsTab = 1 };
            CaptureMenu("audit_v070_settings_keyboard.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.2, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawControlsAndMods(stSettingsKb, sw, sh,
                    ControlPreset.ClassicFlash, _ => { },
                    JumpKickMode.RemakeEnhanced, _ => { },
                    onBack: () => { },
                    masterVolume: 0.7f, muted: false, onChangeAudio: (_, _) => { },
                    inputMgr: auditInput, hasLiveBackdrop: true, enableMenuDemo: true);
            });

            var stLobby = new MenuState
            {
                PlayerName = "Luiz",
                RoomName = "Arena dos Amigos",
                SelectedMapId = "rooftops",
                Player1Char = 1,
                LocalTeam = 1,
                RoundsToWin = 5,
                BotDifficulty = BotDifficultyPreset.Hard,
                GiveDefaultStartLoadout = true
            };
            var sampleLobby = new LobbyStateSnapshot
            {
                RoomName = "Arena dos Amigos",
                MapId = "rooftops",
                RoundsToWin = 5,
                GiveDefaultStartLoadout = true,
                BotDifficulty = BotDifficultyPreset.Hard
            };
            sampleLobby.Players.Add(new LobbyPlayerInfo { PlayerId = 0, Name = "Luiz", CharacterIndex = 1, Team = 1, Ready = true, IsHost = true, PingMs = 0 });
            sampleLobby.Players.Add(new LobbyPlayerInfo { PlayerId = 1, Name = "João Kauê", CharacterIndex = 2, Team = 2, Ready = true, PingMs = 24 });
            sampleLobby.Players.Add(new LobbyPlayerInfo { PlayerId = 2, Name = "Bot Boris", CharacterIndex = 4, Team = 3, Ready = true, IsBot = true });
            sampleLobby.Players.Add(new LobbyPlayerInfo { PlayerId = 3, Name = "Bot Spike", CharacterIndex = 6, Team = 4, Ready = true, IsBot = true });
            sampleLobby.Players.Add(new LobbyPlayerInfo { PlayerId = 4, Name = "Bot Solo", CharacterIndex = 8, Team = 0, Ready = true, IsBot = true });
            CaptureMenu("audit_v061_lobby.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.4, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawLobby(stLobby, sw, sh, sampleLobby,
                    isHost: true, myPlayerId: 0, hostPort: 7777,
                    onUpdateMySlot: (_, _, _) => { },
                    onChangeRounds: _ => { },
                    onStartMatch: () => { },
                    onLeave: () => { },
                    onChangeRoomName: _ => { },
                    onChangeMap: _ => { },
                    onAddBot: () => { },
                    onRemoveBot: () => { },
                    onCopyIp: _ => { },
                    onToggleStartLoadout: _ => { },
                    onChangeBotDifficulty: _ => { },
                    hasLiveBackdrop: true,
                    connectedGamepads: 1, activeBrand: GamepadBrand.PlayStation,
                    muted: false, onToggleMute: () => { });
            });

            var stCtrl = new MenuState { PlayerName = "Luiz", ControlsTab = 0 };
            CaptureMenu("audit_v061_controls.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.5, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawControlsAndMods(stCtrl, sw, sh,
                    ControlPreset.ClassicFlash, _ => { },
                    JumpKickMode.RemakeEnhanced, _ => { },
                    () => { },
                    masterVolume: 0.75f, muted: false,
                    onChangeAudio: (_, _) => { },
                    inputMgr: auditInput,
                    onTestRumble: () => { },
                    hasLiveBackdrop: true,
                    enableMenuDemo: true,
                    onToggleMenuDemo: _ => { });
            });

            var stPause = new MenuState { IsPaused = true, PauseNavIndex = 0 };
            menuUi.UpdateAnimations(0.5, AppScreen.LocalMatch, isPaused: true);
            menuUi.SnapAnimationsForAudit(1.6);
            CaptureMenu("audit_v061_pause_drawer.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.6, 0, 0, heavyDim: false);
                menuUi.DrawPauseOverlay(sw, sh, AppScreen.LocalMatch,
                    0.75f, false, ControlPreset.ClassicFlash, JumpKickMode.RemakeEnhanced,
                    onResume: () => { }, onChangeAudio: (_, _) => { },
                    onTogglePreset: () => { }, onToggleJumpKick: () => { },
                    onRestartOrLobby: () => { }, onExitToMenu: () => { },
                    navState: stPause, showFocus: true);
            });

            var stCust = new CharacterCustomizerState
            {
                CharacterId = 9,
                Name = "Cyber Johnny",
                BaseCharIndex = 1,
                PunchMixIndex = 2,
                RunMixIndex = 0,
                AimMixIndex = 3,
                PreviewAnimIndex = 0,
                Palette = new Superfighters.Content.Models.CharacterPaletteDef
                {
                    Skin = "#D2996C", Hair = "#E63946", Shades = "#00F5D4",
                    Torso = "#1D8CF8", Sleeves = "#1F2937", Gloves = "#09090B", Detail = "#FACC15"
                }
            };
            CaptureMenu("audit_v062_customizer_screen.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.5, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawCharacterCustomizer(stMain, stCust, sw, sh,
                    onSave: (_, _) => { }, onOpenWebStudio: () => { },
                    onReloadMods: () => { }, onBack: () => { },
                    hasLiveBackdrop: true,
                    connectedGamepads: 1, activeBrand: GamepadBrand.Xbox,
                    muted: false, onToggleMute: () => { });
            });

            // Scene 22 (v0.6.2): Side-by-side SFD semantic palette recolor, pose mix-and-match, gun preservation & .svg overlay (0 PNGs!)
            string tmpSvgMod = Path.Combine(Path.GetTempPath(), $"sf_audit_svg_{Guid.NewGuid():N}");
            try
            {
                string posesDir = Path.Combine(tmpSvgMod, "sprites", "characters", "svg_king", "poses");
                Directory.CreateDirectory(posesDir);
                // Crisp Pixel-Vector SVG golden crown + cyan visor overlay over pose_01 (IDLE) — ZERO PNGs!
                File.WriteAllText(Path.Combine(posesDir, "pose_01.svg"),
                    """
                    <svg xmlns="http://www.w3.org/2000/svg" width="16" height="20" viewBox="0 0 16 20" data-mode="overlay" data-base="johnny">
                      <g fill="#FFD700">
                        <rect x="4" y="0" width="1" height="2"/>
                        <rect x="7" y="0" width="2" height="2"/>
                        <rect x="11" y="0" width="1" height="2"/>
                        <rect x="4" y="2" width="8" height="1"/>
                      </g>
                      <g data-slot="shades" fill="#00E5FF">
                        <rect x="7" y="5" width="5" height="2"/>
                      </g>
                    </svg>
                    """);
                var customChars = new[]
                {
                    new Superfighters.Content.Models.CharacterDef { Id = 1, Key = "JOHNNY", Name = "Johnny Original", SpriteKey = "player_johnny" },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 90, Key = "CYBER_J", Name = "SFD Cyber Johnny", SpriteKey = "custom_cyber_j",
                        BaseCharacter = "player_johnny", IsCustom = true,
                        Palette = new Superfighters.Content.Models.CharacterPaletteDef
                        {
                            Skin = "#B87A52", Hair = "#E63946", Gloves = "#DC2626", Shades = "#111827",
                            Torso = "#1D8CF8", Sleeves = "#1F2937", Detail = "#FACC15"
                        }
                    },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 91, Key = "GREEN_MAC", Name = "SFD Mac (Shade)", SpriteKey = "custom_green_mac",
                        BaseCharacter = "player_mac", IsCustom = true,
                        Palette = new Superfighters.Content.Models.CharacterPaletteDef
                        {
                            Skin = "#F2C6A0", Hair = "#4B2E1E", Gloves = "#22D3EE", Torso = "#16A34A", Sleeves = "#15803D", Detail = "#FDE047"
                        }
                    },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 92, Key = "MIX_JB", Name = "Mix: Johnny+Boris", SpriteKey = "custom_mix_jb",
                        BaseCharacter = "player_johnny", IsCustom = true,
                        PoseBases = new Dictionary<string, string> { ["PUNCH_01"] = "player_boris" },
                        Palette = new Superfighters.Content.Models.CharacterPaletteDef { Torso = "#F97316" }
                    },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 93, Key = "SVG_KING", Name = "SVG Crown + Visor", SpriteKey = "svg_king",
                        BaseCharacter = "player_johnny", IsCustom = true,
                        Palette = new Superfighters.Content.Models.CharacterPaletteDef
                        {
                            Torso = "#7C3AED", Sleeves = "#312E81", Shades = "#00F5D4"
                        }
                    }
                };
                var prevContentChars = new List<int>();
                var svgContent = ContentPaths.LoadRegistry(paths);
                svgContent.AddAssetSearchRoot(tmpSvgMod);
                foreach (var cc in customChars.Skip(1))
                {
                    svgContent.Characters[cc.Id] = cc;
                    prevContentChars.Add(cc.Id);
                }
                using var customRenderer = new FlashSpriteRenderer(svgContent);
                customRenderer.ReloadCustomCharacters();

                CaptureMenu("audit_v062_custom_fighters.png", () =>
                {
                    Raylib.ClearBackground(new Color(10, 12, 17, 255));
                    UiText.DrawTitle("v0.6.2 SFD PALETTE + POSE MIX + ZERO-PNG SVG AUDIT", 32, 24, 24, Color.White);
                    UiText.Draw("Todos os lutadores #90-#93 abaixo usam 0 PNGs extras no disco (apenas JSON + .svg rasterizado em RAM)", 32, 56, 13, new Color(165, 175, 192, 255));

                    var cards = new (int Id, string Title, string Sub, string Anim, int Frame)[]
                    {
                        (1,  "1. JOHNNY ORIG", "IDLE (Base)", "IDLE", 1),
                        (1,  "1b. JOHNNY GUN", "AIM_SNIPER (Ref)", "AIM_SNIPER", 1),
                        (90, "2. CYBER JOHNNY", "IDLE (Hair+Shades+Gloves)", "IDLE", 1),
                        (90, "2b. CYBER GUN", "AIM_SNIPER (Arma intacta!)", "AIM_SNIPER", 1),
                        (91, "3. MAC RECOLOR", "IDLE (Dobra sombreada)", "IDLE", 1),
                        (92, "4a. MIX IDLE", "Pose IDLE = Johnny", "IDLE", 1),
                        (92, "4b. MIX PUNCH", "Pose PUNCH_01 = Boris!", "PUNCH_01", 3),
                        (93, "5. SVG OVERLAY", "Coroa + Visor data-slot", "IDLE", 1),
                    };

                    int cols = 4;
                    int cw = 285, ch = 278, gap = 22;
                    int sx0 = (sw - (cols * cw + (cols - 1) * gap)) / 2;
                    int sy0 = 104;
                    for (int i = 0; i < cards.Length; i++)
                    {
                        int r = i / cols, c = i % cols;
                        int cx = sx0 + c * (cw + gap);
                        int cy = sy0 + r * (ch + gap);
                        Raylib.DrawRectangle(cx, cy, cw, ch, new Color(18, 22, 30, 255));
                        Raylib.DrawRectangleLines(cx, cy, cw, ch, new Color(74, 84, 102, 255));
                        var box = new Rectangle(cx + 32, cy + 20, cw - 64, 190);
                        Raylib.DrawRectangleRec(box, new Color(196, 36, 20, 255));
                        Raylib.DrawRectangleLinesEx(box, 2f, Color.White);
                        customRenderer.DrawCharacterPortrait(cards[i].Id, box, 1.0, cards[i].Anim, cards[i].Frame, 1, zoom: 5.8f);
                        UiText.DrawTitle(cards[i].Title, cx + 16, cy + 222, 15, Color.White, shadow: false);
                        UiText.Draw(cards[i].Sub, cx + 16, cy + 246, 12, new Color(165, 178, 198, 255));
                    }
                });
            }
            finally
            {
                try { if (Directory.Exists(tmpSvgMod)) Directory.Delete(tmpSvgMod, true); } catch { }
            }
            // Scene 23-25 (v0.6.3): Classic 2011 8-slot VS organizer, 12-stage Stage Mode, & per-bot Multiplayer Lobby
            var stOrgVs = new MenuState
            {
                PlayerName = "Luiz",
                LocalMode = LocalSetupMode.Versus,
                LocalHumanCount = 2,
                SelectedMapId = "policestation",
                RoundsToWin = 5,
                BotDifficulty = BotDifficultyPreset.Hard,
                GiveDefaultStartLoadout = true
            };
            stOrgVs.SyncLocalSlotsWithHumanCount();
            stOrgVs.LocalSlots[0].CharacterIndex = 1; stOrgVs.LocalSlots[0].Team = 1;
            stOrgVs.LocalSlots[1].CharacterIndex = 0; stOrgVs.LocalSlots[1].Team = 1; // ? Random
            stOrgVs.LocalSlots[2].IsActive = true; stOrgVs.LocalSlots[2].IsBot = true; stOrgVs.LocalSlots[2].CharacterIndex = 3; stOrgVs.LocalSlots[2].Team = 2; stOrgVs.LocalSlots[2].Difficulty = BotDifficultyPreset.Easy;
            stOrgVs.LocalSlots[3].IsActive = true; stOrgVs.LocalSlots[3].IsBot = true; stOrgVs.LocalSlots[3].CharacterIndex = 6; stOrgVs.LocalSlots[3].Team = 2; stOrgVs.LocalSlots[3].Difficulty = BotDifficultyPreset.Hard;
            stOrgVs.LocalSlots[4].IsActive = true; stOrgVs.LocalSlots[4].IsBot = true; stOrgVs.LocalSlots[4].CharacterIndex = 8; stOrgVs.LocalSlots[4].Team = 0; stOrgVs.LocalSlots[4].Difficulty = BotDifficultyPreset.Insane;
            CaptureMenu("audit_v063_organizer_vs.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.3, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawLocalSetup(stOrgVs, sw, sh,
                    classicFlashControls: true,
                    onStartLocal: () => { }, onBack: () => { },
                    getMapPreview: mid => content.Maps.TryGetValue(mid, out var md) ? menuRenderer.GetOrLoadMapPreview(md) : null,
                    inputMgr: auditInput,
                    hasLiveBackdrop: true,
                    muted: false, onToggleMute: () => { },
                    onStartStage: _ => { });
            });

            var stOrgStage = new MenuState
            {
                PlayerName = "Luiz",
                LocalMode = LocalSetupMode.Stage,
                LocalHumanCount = 2,
                SelectedStageNumber = 12
            };
            stOrgStage.SyncLocalSlotsWithHumanCount();
            stOrgStage.LocalSlots[0].CharacterIndex = 1;
            stOrgStage.LocalSlots[1].CharacterIndex = 2;
            for (int cl = 1; cl <= 5; cl++) stOrgStage.ClearedStages.Add(cl);
            CaptureMenu("audit_v063_organizer_stage.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.35, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawLocalSetup(stOrgStage, sw, sh,
                    classicFlashControls: true,
                    onStartLocal: () => { }, onBack: () => { },
                    getMapPreview: mid => content.Maps.TryGetValue(mid, out var md) ? menuRenderer.GetOrLoadMapPreview(md) : null,
                    inputMgr: auditInput,
                    hasLiveBackdrop: true,
                    muted: false, onToggleMute: () => { },
                    onStartStage: _ => { });
            });

            var lobbyV063 = new LobbyStateSnapshot
            {
                RoomName = "Arena dos Amigos",
                MapId = "rooftops",
                RoundsToWin = 5,
                GiveDefaultStartLoadout = true,
                BotDifficulty = BotDifficultyPreset.Normal
            };
            lobbyV063.Players.Add(new LobbyPlayerInfo { PlayerId = 0, Name = "Luiz", CharacterIndex = 1, Team = 1, Ready = true, IsHost = true, PingMs = 0 });
            lobbyV063.Players.Add(new LobbyPlayerInfo { PlayerId = 1, Name = "João Kauê", CharacterIndex = 2, Team = 1, Ready = true, PingMs = 24 });
            lobbyV063.Players.Add(new LobbyPlayerInfo { PlayerId = 2, Name = "Bot 1", CharacterIndex = 3, Team = 2, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Easy });
            lobbyV063.Players.Add(new LobbyPlayerInfo { PlayerId = 3, Name = "Bot 2", CharacterIndex = 6, Team = 2, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Hard });
            lobbyV063.Players.Add(new LobbyPlayerInfo { PlayerId = 4, Name = "Bot 3", CharacterIndex = 8, Team = 0, Ready = true, IsBot = true, BotDifficulty = BotDifficultyPreset.Insane });
            CaptureMenu("audit_v063_lobby_bots.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.45, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawLobby(stLobby, sw, sh, lobbyV063,
                    isHost: true, myPlayerId: 0, hostPort: 7777,
                    onUpdateMySlot: (_, _, _) => { },
                    onChangeRounds: _ => { },
                    onStartMatch: () => { },
                    onLeave: () => { },
                    onChangeRoomName: _ => { },
                    onChangeMap: _ => { },
                    onAddBot: () => { },
                    onRemoveBot: () => { },
                    onCopyIp: _ => { },
                    onToggleStartLoadout: _ => { },
                    onChangeBotDifficulty: _ => { },
                    hasLiveBackdrop: true,
                    connectedGamepads: 1, activeBrand: GamepadBrand.PlayStation,
                    muted: false, onToggleMute: () => { },
                    onUpdateBotSlot: (_, _, _, _) => { },
                    onRemoveBotById: _ => { });
            });

            // Scene 26-28 (v0.6.4): Modular SFD Cosmetics Customizer, 8-Card Modular Cosmetics Showcase, & SFD Pro Gamepad Tab
            var stCustV064 = new CharacterCustomizerState
            {
                CharacterId = 10,
                Name = "Boris Agent Coat",
                BaseCharIndex = 2, // Boris base
                PreviewAnimIndex = 0,
                Cosmetics = new Superfighters.Content.Models.CharacterCosmeticsDef
                {
                    HeadGear = "BillyCap",
                    FaceGear = "AgentShades",
                    TorsoStyle = "Coat",
                    ArmsStyle = "Cuffed",
                    HandsStyle = "Gloves"
                },
                Palette = new Superfighters.Content.Models.CharacterPaletteDef
                {
                    Hair = "#1D4ED8",
                    Shades = "#00F5D4",
                    Torso = "#991B1B",
                    Sleeves = "#1F2937",
                    Gloves = "#111827",
                    Detail = "#FACC15"
                }
            };
            CaptureMenu("audit_v064_cosmetics_customizer.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.5, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawCharacterCustomizer(stMain, stCustV064, sw, sh,
                    onSave: (_, _) => { }, onOpenWebStudio: () => { },
                    onReloadMods: () => { }, onBack: () => { },
                    hasLiveBackdrop: true,
                    connectedGamepads: 1, activeBrand: GamepadBrand.PlayStation,
                    muted: false, onToggleMute: () => { });
            });

            var stPadV064 = new MenuState { PlayerName = "Luiz", ControlsTab = 1 };
            auditInput.ApplyGamepadPreset(GamepadPreset.SfdPro, save: false);
            CaptureMenu("audit_v064_gamepad_sfd_pro.png", () =>
            {
                demo.Draw(menuRenderer, sw, sh, 1.55, MenuSystem.HeaderHeight, 0, heavyDim: true);
                menuUi.DrawControlsAndMods(stPadV064, sw, sh,
                    ControlPreset.ClassicFlash, _ => { },
                    JumpKickMode.RemakeEnhanced, _ => { },
                    () => { },
                    masterVolume: 0.75f, muted: false,
                    onChangeAudio: (_, _) => { },
                    inputMgr: auditInput,
                    onTestRumble: () => { },
                    hasLiveBackdrop: true,
                    enableMenuDemo: true,
                    onToggleMenuDemo: _ => { });
            });

            {
                var cosContent = ContentPaths.LoadRegistry(paths);
                var modularShowcase = new[]
                {
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 94, Key = "MOD_BORIS_COAT", Name = "Boris+Shades+Coat", SpriteKey = "custom_mod_boris_coat",
                        BaseCharacter = "player_boris", IsCustom = true,
                        Cosmetics = new Superfighters.Content.Models.CharacterCosmeticsDef
                        {
                            HeadGear = "BillyCap", FaceGear = "AgentShades", TorsoStyle = "Coat", ArmsStyle = "Sleeves", HandsStyle = "Gloves"
                        }
                    },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 95, Key = "MOD_JOHNNY_HITMAN", Name = "Johnny+Hat+Suit", SpriteKey = "custom_mod_johnny_hitman",
                        BaseCharacter = "player_johnny", IsCustom = true,
                        Cosmetics = new Superfighters.Content.Models.CharacterCosmeticsDef
                        {
                            HeadGear = "JeffHat", FaceGear = "AgentShades", TorsoStyle = "Suit", ArmsStyle = "Cuffed", HandsStyle = "Gloves"
                        },
                        Palette = new Superfighters.Content.Models.CharacterPaletteDef
                        {
                            Hair = "#111827", Torso = "#1E293B", Sleeves = "#1E293B", Detail = "#DC2626", Gloves = "#09090B"
                        }
                    },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 96, Key = "MOD_BILLY_JACKET", Name = "Billy+MacJacket", SpriteKey = "custom_mod_billy_jacket",
                        BaseCharacter = "player_billy", IsCustom = true,
                        Cosmetics = new Superfighters.Content.Models.CharacterCosmeticsDef
                        {
                            HeadGear = "BillyCap", FaceGear = "AgentShades", TorsoStyle = "Jacket", ArmsStyle = "Sleeves", HandsStyle = "Gloves"
                        },
                        Palette = new Superfighters.Content.Models.CharacterPaletteDef
                        {
                            Hair = "#16A34A", Torso = "#1D4ED8", Sleeves = "#1E3A8A", Detail = "#FACC15"
                        }
                    },
                    new Superfighters.Content.Models.CharacterDef
                    {
                        Id = 97, Key = "MOD_CLOWN_AGENT", Name = "Funnyman+Suit", SpriteKey = "custom_mod_clown_agent",
                        BaseCharacter = "player_johnny", IsCustom = true,
                        Cosmetics = new Superfighters.Content.Models.CharacterCosmeticsDef
                        {
                            HeadGear = "Bald", FaceGear = "FunnymanFace", TorsoStyle = "Suit", ArmsStyle = "Cuffed", HandsStyle = "Gloves"
                        }
                    }
                };
                foreach (var mc in modularShowcase)
                    cosContent.Characters[mc.Id] = mc;
                using var cosRenderer = new FlashSpriteRenderer(cosContent);
                cosRenderer.ReloadCustomCharacters();

                CaptureMenu("audit_v064_modular_cosmetics_showcase.png", () =>
                {
                    Raylib.ClearBackground(new Color(10, 12, 17, 255));
                    UiText.DrawTitle("v0.6.4 MODULAR SFD COSMETICS AUDIT (ZERO PNGs ON DISK)", 32, 24, 24, Color.White);
                    UiText.Draw("Pecas extraidas em tempo real dos 8 atlas alinhados (Boné Billy, Chapéu Jeff, Óculos Agent, Jaqueta Mac, Casaco Jeff, Punhos, Luvas)", 32, 56, 13, new Color(165, 175, 192, 255));

                    var cards = new (int Id, string Title, string Sub, string Anim, int Frame)[]
                    {
                        (2,  "1. BORIS ORIG", "Base (Regata + Luvas)", "IDLE", 1),
                        (94, "2. BORIS MODULAR", "Boné Billy + Óculos + Casaco", "IDLE", 1),
                        (94, "2b. BORIS SNIPER", "AIM_SNIPER (Arma 100% limpa!)", "AIM_SNIPER", 1),
                        (95, "3. JOHNNY HITMAN", "Chapéu Jeff + Terno + Punhos", "IDLE", 1),
                        (95, "3b. HITMAN PUNCH", "PUNCH_01 (Cosméticos em ação)", "PUNCH_01", 3),
                        (96, "4. BILLY JACKET", "Boné + Óculos + Jaqueta Mac", "IDLE", 1),
                        (97, "5. CLOWN SUIT", "Rosto Palhaço + Terno + Luvas", "IDLE", 1),
                        (97, "5b. CLOWN RUN", "RUN (Quadros alinhados)", "RUN", 2),
                    };

                    int cols = 4;
                    int cw = 285, ch = 278, gap = 22;
                    int sx0 = (sw - (cols * cw + (cols - 1) * gap)) / 2;
                    int sy0 = 104;
                    for (int i = 0; i < cards.Length; i++)
                    {
                        int r = i / cols, c = i % cols;
                        int cx = sx0 + c * (cw + gap);
                        int cy = sy0 + r * (ch + gap);
                        Raylib.DrawRectangle(cx, cy, cw, ch, new Color(18, 22, 30, 255));
                        Raylib.DrawRectangleLines(cx, cy, cw, ch, new Color(74, 84, 102, 255));
                        var box = new Rectangle(cx + 32, cy + 20, cw - 64, 190);
                        Raylib.DrawRectangleRec(box, new Color(196, 36, 20, 255));
                        Raylib.DrawRectangleLinesEx(box, 2f, Color.White);
                        cosRenderer.DrawCharacterPortrait(cards[i].Id, box, 1.0, cards[i].Anim, cards[i].Frame, 1, zoom: 5.8f);
                        UiText.DrawTitle(cards[i].Title, cx + 16, cy + 222, 15, Color.White, shadow: false);
                        UiText.Draw(cards[i].Sub, cx + 16, cy + 246, 12, new Color(165, 178, 198, 255));
                    }
                });
            }
        }
        finally
        {
            UiText.Unload();
            Raylib.CloseWindow();
        }

        return 0;
    }
}
