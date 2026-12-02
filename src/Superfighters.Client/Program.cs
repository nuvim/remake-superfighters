using System.Diagnostics;
using Raylib_cs;
using Superfighters.Client;
using Superfighters.Client.Audio;
using Superfighters.Client.Input;
using Superfighters.Client.Rendering;
using Superfighters.Client.Telemetry;
using Superfighters.Client.UI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Telemetry;
using Superfighters.Net;

if (args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase)))
{
    return SmokeTestRunner.Run();
}
if (args.Any(a => a.Equals("--visual-audit", StringComparison.OrdinalIgnoreCase)))
{
    return SmokeTestRunner.RunVisualAudit();
}

var paths = ContentPaths.Discover();
var content = ContentPaths.LoadRegistry(paths);

string? customSessionDir = null;
string? recordVideoPath = null;
int recordVideoFps = 30;
bool recordWatermark = false;
double autoExitSeconds = 0;
for (int i = 0; i < args.Length; i++)
{
    if (args[i].Equals("--session-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        customSessionDir = Path.GetFullPath(args[++i]);
        recordWatermark = true;
    }
    else if (args[i].Equals("--record", StringComparison.OrdinalIgnoreCase))
    {
        recordWatermark = true;
    }
    else if (args[i].Equals("--record-video", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        recordVideoPath = Path.GetFullPath(args[++i]);
        recordWatermark = true;
    }
    else if (args[i].Equals("--video-fps", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        int.TryParse(args[++i], out recordVideoFps);
        recordVideoFps = Math.Clamp(recordVideoFps, 10, 60);
    }
    else if (args[i].Equals("--auto-exit-seconds", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
    {
        double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out autoExitSeconds);
    }
}

string activeLogsDir = customSessionDir ?? paths.LogsDir;
string sessionId = customSessionDir != null ? Path.GetFileName(customSessionDir) : $"remake_{DateTime.UtcNow:yyyyMMdd_HHmmss}";
string? videoMetaPath = recordVideoPath != null ? Path.Combine(Path.GetDirectoryName(recordVideoPath)!, "video_meta.json") : null;
using var videoRecorder = recordVideoPath != null ? new ClientVideoRecorder(recordVideoPath, recordVideoFps, videoMetaPath) : null;

using var telemetry = new TelemetryLogger(
    activeLogsDir,
    "session",
    exactFileName: customSessionDir != null ? "telemetry.jsonl" : null)
{
    ModeLabel = "menu",
    MapId = "storage",
    EnablePlayerTickStream = true,
    MirrorSummaryPath = customSessionDir != null ? Path.Combine(paths.LogsDir, "latest_summary.md") : null
};
AppDomain.CurrentDomain.ProcessExit += (_, _) =>
{
    if (customSessionDir != null) telemetry.WriteSessionManifest(sessionId);
    telemetry.Dispose();
};

// Avoid combining VSyncHint + SetTargetFPS(60) which causes double-pacing 30Hz stalls on Intel integrated GPUs
Raylib.SetConfigFlags(ConfigFlags.ResizableWindow);
Raylib.InitWindow(1280, 720, "Superfighters Remake v0.1.7 — C# (.NET 8)");
Raylib.SetTargetFPS(60);
Raylib.SetExitKey(KeyboardKey.Null); // ESC navigates back in menus instead of killing the window

using var renderer = new FlashSpriteRenderer(content, telemetry);
using var audio = new AudioManager(content, telemetry);
audio.Initialize();

var inputMgr = new InputManager();
inputMgr.LoadOrCreate(paths.ConfigPath);

var menuState = new MenuState();
var menuUi = new MenuSystem(content);
var renderState = new RenderWorldState();
var camCtrl = new CameraController();
var hud = new HudRenderer();
var debug = new DebugOverlay();
var bugMarker = new ClientBugMarker();

GameSimulation? localSim = null;
HostServer? hostServer = null;
GameClient? netClient = null;
LanRoomBrowser? lanBrowser = null;
int hostLocalPlayerId = 0;

string[] sandboxWeapons = content.Weapons.Keys.Where(k => !k.Equals("FISTS", StringComparison.OrdinalIgnoreCase)).ToArray();

var clock = Stopwatch.StartNew();
double lastTime = clock.Elapsed.TotalSeconds;
double simAccumulator = 0;
bool shouldExit = false;
AppScreen? lastLoggedScreen = null;
int prevGcGen0 = GC.CollectionCount(0);
double f9FlashTimer = 0;

void SetBanner(string msg)
{
    menuState.StatusBanner = msg;
    menuState.StatusBannerTimer = 4.0;
}

void CleanupSessions()
{
    localSim = null;
    hostServer?.Dispose();
    hostServer = null;
    netClient?.Dispose();
    netClient = null;
    lanBrowser?.Dispose();
    lanBrowser = null;
    simAccumulator = 0;
    inputMgr.ResetLatches();
    camCtrl.Reset();
}

void StartLocalMatch(bool sandbox)
{
    CleanupSessions();
    telemetry.ModeLabel = sandbox ? "sandbox" : "local-1v1";
    localSim = new GameSimulation(content, "storage", seed: (ulong)Environment.TickCount64, telemetry: telemetry)
    {
        Replay = new ReplayRecorder(),
        AutoManageRounds = !sandbox,
        RoundsToWin = menuState.RoundsToWin,
        JumpKickMode = inputMgr.JumpKickMode
    };

    if (sandbox)
    {
        localSim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = menuState.PlayerName, CharacterIndex = menuState.Player1Char, Team = 1, SpawnX = 185, SpawnY = 272 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Dummy", CharacterIndex = menuState.Player2Char, Team = 2, SpawnX = 255, SpawnY = 272 }
        }, startWithCountdown: false);
        localSim.GetPlayer(0)!.GiveWeapon("PISTOL");
        localSim.GetPlayer(0)!.GiveWeapon("SWORD");
        localSim.GetPlayer(0)!.GiveWeapon("GRENADE");
        menuState.Screen = AppScreen.SandboxMatch;
    }
    else
    {
        localSim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = menuState.PlayerName, CharacterIndex = menuState.Player1Char, Team = 1 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Player 2", CharacterIndex = menuState.Player2Char, Team = 2 }
        }, startWithCountdown: true);
        menuState.Screen = AppScreen.LocalMatch;
    }

    // Preload all match textures upfront to eliminate mid-match GPU upload frame spikes
    renderer.PreloadMatchAssets(localSim.MapRuntime.Map, allCharacterFrames: true);
    lastTime = clock.Elapsed.TotalSeconds;
}

void StartHostRoom()
{
    CleanupSessions();
    telemetry.ModeLabel = "multiplayer-host";
    hostServer = new HostServer(content, telemetry)
    {
        RoomName = $"{menuState.PlayerName}'s Room",
        MapId = "storage",
        RoundsToWin = menuState.RoundsToWin,
        JumpKickMode = inputMgr.JumpKickMode
    };
    if (!hostServer.Start(NetConfig.DefaultGamePort, enableLanBeacon: true))
    {
        // Fallback to ephemeral port if 7777 is already occupied on this PC
        if (!hostServer.Start(0, enableLanBeacon: true))
        {
            SetBanner("Nao foi possivel abrir porta UDP para hospedar a sala.");
            CleanupSessions();
            return;
        }
    }
    hostLocalPlayerId = hostServer.AddLocalHostPlayer(menuState.PlayerName, menuState.Player1Char, menuState.LocalTeam);
    menuState.Screen = AppScreen.HostLobby;
}

void OpenJoinBrowser()
{
    CleanupSessions();
    lanBrowser = new LanRoomBrowser();
    lanBrowser.Start(NetConfig.DefaultDiscoveryPort);
    menuState.Screen = AppScreen.JoinBrowser;
}

void ConnectToServer(string host, int port)
{
    lanBrowser?.Dispose();
    lanBrowser = null;
    netClient?.Dispose();
    telemetry.ModeLabel = "multiplayer-client";
    netClient = new GameClient(content, telemetry);
    if (!netClient.Connect(host, port, menuState.PlayerName, menuState.Player1Char))
    {
        SetBanner($"Falha ao conectar em {host}:{port}");
        netClient.Dispose();
        netClient = null;
        return;
    }
    menuState.Screen = AppScreen.ClientLobby;
}

while (!shouldExit && !Raylib.WindowShouldClose())
{
    if (autoExitSeconds > 0 && clock.Elapsed.TotalSeconds >= autoExitSeconds)
    {
        shouldExit = true;
        break;
    }

    double now = clock.Elapsed.TotalSeconds;
    double dt = Math.Clamp(now - lastTime, 0.0, 0.1);
    lastTime = now;
    double frameMs = dt * 1000.0;
    double simMs = 0, audioMs = 0, renderMs = 0, uiMs = 0, presentMs = 0;

    if (menuState.StatusBannerTimer > 0)
        menuState.StatusBannerTimer = Math.Max(0, menuState.StatusBannerTimer - dt);
    if (f9FlashTimer > 0)
        f9FlashTimer = Math.Max(0, f9FlashTimer - dt);

    if (lastLoggedScreen != menuState.Screen)
    {
        lastLoggedScreen = menuState.Screen;
        telemetry.Log(renderState.Tick, "client", "menu_state", TelemetrySeverity.Info,
            data: new Dictionary<string, object?> { ["screen"] = menuState.Screen.ToString() });
    }

    int sw = Raylib.GetScreenWidth();
    int sh = Raylib.GetScreenHeight();

    bool inMatch = menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch or AppScreen.HostMatch or AppScreen.ClientMatch;
    audio.UpdateMusic(inMatch, inMatch ? renderState.Slowmo : 1.0);

    if (Raylib.IsKeyPressed(KeyboardKey.F8))
        recordWatermark = !recordWatermark;

    if (Raylib.IsKeyPressed(KeyboardKey.F9))
    {
        var simForMarker = menuState.Screen == AppScreen.HostMatch ? hostServer?.Simulation : localSim;
        bugMarker.Trigger(simForMarker, telemetry, activeLogsDir, videoOffsetSeconds: now);
        f9FlashTimer = 1.5;
    }

    if (inMatch)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.F1)) debug.Enabled = !debug.Enabled;
        if (Raylib.IsKeyPressed(KeyboardKey.F2)) camCtrl.ShowAll = !camCtrl.ShowAll;
        if (Raylib.IsKeyPressed(KeyboardKey.Escape))
        {
            if (menuState.Screen == AppScreen.HostMatch && hostServer != null)
            {
                hostServer.ReturnToLobby();
                menuState.Screen = AppScreen.HostLobby;
                continue;
            }
            else if (menuState.Screen == AppScreen.ClientMatch && netClient != null)
            {
                CleanupSessions();
                menuState.Screen = AppScreen.MainMenu;
                continue;
            }
            else
            {
                CleanupSessions();
                menuState.Screen = AppScreen.MainMenu;
                continue;
            }
        }
    }

    // Update active network / simulation state
    if (menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch && localSim != null)
    {
        if (menuState.Screen == AppScreen.SandboxMatch)
        {
            // Sandbox hotkeys: Tab cycles weapon, B spawns explosive barrel, C spawns crate
            if (Raylib.IsKeyPressed(KeyboardKey.Tab) && sandboxWeapons.Length > 0)
            {
                menuState.SandboxWeaponIndex = (menuState.SandboxWeaponIndex + 1) % sandboxWeapons.Length;
                string wid = sandboxWeapons[menuState.SandboxWeaponIndex];
                localSim.GetPlayer(0)?.GiveWeapon(wid);
                SetBanner($"Sandbox equipado: {wid}");
            }
            if (Raylib.IsKeyPressed(KeyboardKey.B))
            {
                var p0 = localSim.GetPlayer(0);
                if (p0 != null) localSim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", (p0.PosX + p0.Facing * 28) / 30.0, (p0.PosY - 12) / 30.0);
            }
            if (Raylib.IsKeyPressed(KeyboardKey.C))
            {
                var p0 = localSim.GetPlayer(0);
                if (p0 != null) localSim.MapRuntime.SpawnPremadeObject("CRATE", (p0.PosX + p0.Facing * 28) / 30.0, (p0.PosY - 12) / 30.0);
            }
        }
        else if (localSim.Phase == RoundPhase.MatchOver && Raylib.IsKeyPressed(KeyboardKey.Enter))
        {
            StartLocalMatch(sandbox: false);
            continue;
        }

        bool isSandbox = menuState.Screen == AppScreen.SandboxMatch;
        inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: isSandbox);

        simAccumulator += dt;
        while (simAccumulator >= GameSimulation.FixedTickSeconds)
        {
            double tSim0 = clock.Elapsed.TotalMilliseconds;
            renderState.CapturePreviousBodies(localSim);
            var inputs = isSandbox
                ? new[] { inputMgr.ConsumePlayer1(localSim.Tick, 0, allowSinglePlayerFallback: true) }
                : new[] { inputMgr.ConsumePlayer1(localSim.Tick, 0), inputMgr.ConsumePlayer2(localSim.Tick, 1) };
            localSim.Step(inputs);
            renderState.IngestSimEvents(localSim.LastTickEvents);
            double tAud0 = clock.Elapsed.TotalMilliseconds;
            simMs += tAud0 - tSim0;
            audio.PlaySimEvents(localSim.LastTickEvents, localSim.Slowmo.Slowmotion);
            audioMs += clock.Elapsed.TotalMilliseconds - tAud0;
            simAccumulator -= GameSimulation.FixedTickSeconds;
        }

        renderState.SyncFromSimulation(localSim, simAccumulator / GameSimulation.FixedTickSeconds);
        renderState.UpdateParticles(dt);
        bugMarker.Update(dt);
    }
    else if (menuState.Screen is AppScreen.HostLobby or AppScreen.HostMatch && hostServer != null)
    {
        if (menuState.Screen == AppScreen.HostMatch && hostServer.Simulation != null)
        {
            inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: true);
            int prevTick = hostServer.Simulation.Tick;
            var localFrame = inputMgr.ConsumePlayer1(prevTick, hostLocalPlayerId, allowSinglePlayerFallback: true);
            hostServer.SetLocalInput(hostLocalPlayerId, localFrame.Buttons);

            renderState.CapturePreviousBodies(hostServer.Simulation);
            hostServer.Update(dt);

            if (hostServer.Simulation != null)
            {
                if (hostServer.Simulation.Tick != prevTick)
                {
                    renderState.IngestSimEvents(hostServer.Simulation.LastTickEvents);
                    audio.PlaySimEvents(hostServer.Simulation.LastTickEvents, hostServer.Simulation.Slowmo.Slowmotion);
                }
                if (hostServer.Simulation.Phase == RoundPhase.MatchOver && Raylib.IsKeyPressed(KeyboardKey.Enter))
                {
                    hostServer.StartMatch(startWithCountdown: true);
                    camCtrl.Reset();
                }
                renderState.SyncFromSimulation(hostServer.Simulation, 1.0);
                renderState.UpdateParticles(dt);
                bugMarker.Update(dt);
            }
        }
        else
        {
            hostServer.Update(dt);
        }
    }
    else if (menuState.Screen is AppScreen.ClientLobby or AppScreen.ClientMatch && netClient != null)
    {
        InputButtons? liveBtns = null;
        if (menuState.Screen == AppScreen.ClientMatch)
        {
            inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: true);
            liveBtns = inputMgr.ConsumePlayer1(netClient.LatestSnapshot?.Tick ?? 0, netClient.LocalPlayerId, allowSinglePlayerFallback: true).Buttons;
        }
        netClient.Update(dt, now, liveBtns);

        if (netClient.ConnectionState is ClientConnectionState.Rejected or ClientConnectionState.Disconnected)
        {
            SetBanner(string.IsNullOrEmpty(netClient.RejectOrDisconnectReason) ? "Desconectado do servidor." : netClient.RejectOrDisconnectReason);
            CleanupSessions();
            menuState.Screen = AppScreen.MainMenu;
            continue;
        }
        else if (netClient.ConnectionState == ClientConnectionState.InMatch && menuState.Screen == AppScreen.ClientLobby)
        {
            camCtrl.Reset();
            var preloadMap = content.Maps.TryGetValue(netClient.MapId, out var pmd) ? pmd : content.Maps.Values.First();
            renderer.PreloadMatchAssets(preloadMap, allCharacterFrames: true);
            lastTime = clock.Elapsed.TotalSeconds;
            menuState.Screen = AppScreen.ClientMatch;
        }
        else if (netClient.ConnectionState == ClientConnectionState.InLobby && menuState.Screen == AppScreen.ClientMatch)
        {
            menuState.Screen = AppScreen.ClientLobby;
        }

        if (menuState.Screen == AppScreen.ClientMatch && netClient.LatestSnapshot != null)
        {
            var evs = netClient.DrainPendingEvents();
            if (evs.Count > 0)
            {
                renderState.IngestSimEvents(evs);
                audio.PlaySimEvents(evs, netClient.LatestSnapshot.Slowmo);
            }
            var mapDef = content.Maps.TryGetValue(netClient.MapId, out var md) ? md : content.Maps.Values.First();
            renderState.SyncFromSnapshot(mapDef, netClient.PreviousSnapshot, netClient.LatestSnapshot, netClient.InterpolationAlpha, content);
            renderState.UpdateParticles(dt);
            bugMarker.Update(dt);
        }
    }

    // === RENDER ===
    Action? pendingPostFrameAction = null;
    double tRenderStart = clock.Elapsed.TotalMilliseconds;
    Raylib.BeginDrawing();

    switch (menuState.Screen)
    {
        case AppScreen.MainMenu:
            menuUi.DrawMainMenu(menuState, sw, sh,
                onLocal: () => menuState.Screen = AppScreen.LocalSetup,
                onSandbox: () => pendingPostFrameAction = () => StartLocalMatch(sandbox: true),
                onHost: StartHostRoom,
                onJoin: OpenJoinBrowser,
                onControls: () => menuState.Screen = AppScreen.ControlsAndMods,
                onExit: () => shouldExit = true);
            break;

        case AppScreen.LocalSetup:
            menuUi.DrawLocalSetup(menuState, sw, sh,
                classicFlashControls: inputMgr.ActivePreset == ControlPreset.ClassicFlash,
                onStartLocal: () => pendingPostFrameAction = () => StartLocalMatch(sandbox: false),
                onBack: () => menuState.Screen = AppScreen.MainMenu);
            break;

        case AppScreen.JoinBrowser:
            menuUi.DrawJoinBrowser(menuState, sw, sh,
                lanBrowser?.GetActiveRooms() ?? new List<DiscoveredRoom>(),
                onConnect: ConnectToServer,
                onBack: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; });
            break;

        case AppScreen.HostLobby:
            if (hostServer != null)
            {
                menuUi.DrawLobby(menuState, sw, sh,
                    hostServer.GetLobbySnapshot(),
                    isHost: true,
                    myPlayerId: hostLocalPlayerId,
                    hostPort: hostServer.Port,
                    onUpdateMySlot: (c, t, _) =>
                    {
                        menuState.Player1Char = c;
                        menuState.LocalTeam = t;
                        hostServer.UpdateLocalHostPlayer(hostLocalPlayerId, c, t, menuState.PlayerName);
                    },
                    onChangeRounds: r =>
                    {
                        menuState.RoundsToWin = r;
                        hostServer.RoundsToWin = r;
                        hostServer.BroadcastLobby();
                    },
                    onStartMatch: () => pendingPostFrameAction = () =>
                    {
                        hostServer.JumpKickMode = inputMgr.JumpKickMode;
                        hostServer.StartMatch(startWithCountdown: true);
                        if (hostServer.Simulation != null)
                            renderer.PreloadMatchAssets(hostServer.Simulation.MapRuntime.Map, allCharacterFrames: true);
                        lastTime = clock.Elapsed.TotalSeconds;
                        camCtrl.Reset();
                        menuState.Screen = AppScreen.HostMatch;
                    },
                    onLeave: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; });
            }
            break;

        case AppScreen.ClientLobby:
            if (netClient != null)
            {
                var lobby = netClient.Lobby ?? new LobbyStateSnapshot { RoomName = "Conectando...", MapId = netClient.MapId, RoundsToWin = netClient.RoundsToWin };
                menuUi.DrawLobby(menuState, sw, sh,
                    lobby,
                    isHost: false,
                    myPlayerId: netClient.LocalPlayerId,
                    hostPort: 0,
                    onUpdateMySlot: (c, t, r) =>
                    {
                        menuState.Player1Char = c;
                        menuState.LocalTeam = t;
                        netClient.SendLobbyAction(c, t, r, menuState.PlayerName);
                    },
                    onChangeRounds: null,
                    onStartMatch: null,
                    onLeave: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; });
            }
            break;

        case AppScreen.ControlsAndMods:
            menuUi.DrawControlsAndMods(
                menuState, sw, sh,
                inputMgr.ActivePreset,
                preset =>
                {
                    inputMgr.ApplyPreset(preset, save: true);
                    SetBanner(preset == ControlPreset.ClassicFlash
                        ? "Controles: CLASSICO FLASH (Setas + N/M/,/.)"
                        : "Controles: MODERNO WASD (WASD + F/G/H)");
                },
                inputMgr.JumpKickMode,
                mode =>
                {
                    inputMgr.SetJumpKickMode(mode, save: true);
                    SetBanner(mode == JumpKickMode.RemakeEnhanced
                        ? "Voadora: REMAKE (com recuo apos acerto)"
                        : "Voadora: FLASH CLASSICO (sem recuo)");
                },
                () => menuState.Screen = AppScreen.MainMenu);
            break;

        case AppScreen.LocalMatch:
        case AppScreen.SandboxMatch:
        case AppScreen.HostMatch:
        case AppScreen.ClientMatch:
        {
            Raylib.ClearBackground(new Color(18, 20, 26, 255));
            var cam = camCtrl.ComputeCamera(renderState, sw, sh, dt);
            Raylib.BeginMode2D(cam);
            renderer.DrawWorld(renderState, now);
            hud.DrawWorldBars(renderState);
            if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
                debug.DrawWorldOverlay(renderState);
            Raylib.EndMode2D();
            double tWorldDone = clock.Elapsed.TotalMilliseconds;
            renderMs = tWorldDone - tRenderStart;

            string netTag = menuState.Screen switch
            {
                AppScreen.SandboxMatch => "SANDBOX (TAB: Arma | B: Barril | C: Caixa)",
                AppScreen.HostMatch => $"HOST (UDP :{hostServer?.Port} | {hostServer?.ConnectedClientCount ?? 0} clientes)",
                AppScreen.ClientMatch => "ONLINE CLIENT",
                _ => "LOCAL 1v1"
            };
            double ping = menuState.Screen == AppScreen.ClientMatch ? (netClient?.PingMs ?? 0) : 0;
            hud.DrawScreenHud(renderState, sw, sh, bugMarker, netTag, ping,
                classicFlashControls: inputMgr.ActivePreset == ControlPreset.ClassicFlash);

            if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
            {
                var wd = menuState.Screen == AppScreen.HostMatch ? hostServer?.Simulation?.Watchdog : localSim?.Watchdog;
                debug.DrawScreenPanel(renderState, sw, frameMs, ping, wd, telemetry);
            }

            uiMs = clock.Elapsed.TotalMilliseconds - tWorldDone;
            break;
        }
    }

    if (!inMatch)
    {
        uiMs = clock.Elapsed.TotalMilliseconds - tRenderStart;
        bugMarker.Update(dt);
    }

    if (recordWatermark)
    {
        string wm = $"T:{renderState.Tick:D5} | FPS:{Raylib.GetFPS():D2} | {menuState.Screen.ToString().ToUpperInvariant()}";
        if (f9FlashTimer > 0) wm += " | [F9 BOOKMARK]";
        int wmW = Raylib.MeasureText(wm, 12);
        int wy = inMatch ? 66 : 4;
        Raylib.DrawRectangle(4, wy, wmW + 10, 18, new Color(10, 14, 20, 220));
        Raylib.DrawRectangleLines(4, wy, wmW + 10, 18, new Color(0, 255, 136, 255));
        Raylib.DrawText(wm, 9, wy + 3, 12, new Color(0, 255, 136, 255));
    }

    bugMarker.CapturePendingScreenshotBeforeEndDrawing();
    videoRecorder?.CaptureFrameBeforeEndDrawing(clock.Elapsed.TotalSeconds);

    double tPresent0 = clock.Elapsed.TotalMilliseconds;
    Raylib.EndDrawing();
    presentMs = clock.Elapsed.TotalMilliseconds - tPresent0;

    int gcNow = GC.CollectionCount(0);
    int gcDelta = gcNow - prevGcGen0;
    prevGcGen0 = gcNow;
    telemetry.RecordFrameProfile(renderState.Tick, frameMs, simMs, renderMs, uiMs, presentMs, audioMs, gcDelta);

    // Run heavy asset preloading / match transitions outside BeginDrawing..EndDrawing so frame profiling stays clean
    if (pendingPostFrameAction != null)
    {
        pendingPostFrameAction();
        lastTime = clock.Elapsed.TotalSeconds;
    }
}

CleanupSessions();
videoRecorder?.Dispose();
telemetry.Flush();
if (customSessionDir != null)
{
    telemetry.WriteSessionManifest(
        sessionId,
        videoFile: recordVideoPath != null && File.Exists(recordVideoPath) ? Path.GetFileName(recordVideoPath) : null,
        videoFps: recordVideoPath != null ? recordVideoFps : 0,
        videoStartUtc: videoRecorder?.VideoStartUtc);
}
telemetry.Dispose();
Raylib.CloseWindow();
return 0;
