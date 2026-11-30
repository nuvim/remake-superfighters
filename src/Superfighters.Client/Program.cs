using System.Diagnostics;
using Raylib_cs;
using Superfighters.Client;
using Superfighters.Client.Audio;
using Superfighters.Client.Input;
using Superfighters.Client.Rendering;
using Superfighters.Client.Telemetry;
using Superfighters.Client.UI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;

if (args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase)))
{
    return SmokeTestRunner.Run();
}

var paths = ContentPaths.Discover();
var content = ContentPaths.LoadRegistry(paths);

using var telemetry = new TelemetryLogger(paths.LogsDir, "session")
{
    ModeLabel = "local-1v1",
    MapId = "storage"
};

Raylib.SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.VSyncHint);
Raylib.InitWindow(1280, 720, "Superfighters Remake v0.1");
Raylib.SetTargetFPS(60);

using var renderer = new FlashSpriteRenderer(content, telemetry);
using var audio = new AudioManager(content, telemetry);
audio.Initialize();

var inputMgr = new InputManager();
inputMgr.LoadOrCreate(paths.ConfigPath);

var sim = new GameSimulation(content, "storage", seed: (ulong)Environment.TickCount64, telemetry: telemetry)
{
    Replay = new ReplayRecorder(),
    AutoManageRounds = true,
    RoundsToWin = 5
};
sim.ConfigurePlayers(new[]
{
    new PlayerSpawnConfig { PlayerId = 0, Name = "Player 1", CharacterIndex = 1, Team = 1 },
    new PlayerSpawnConfig { PlayerId = 1, Name = "Player 2", CharacterIndex = 2, Team = 2 }
}, startWithCountdown: true);

var renderState = new RenderWorldState();
var camCtrl = new CameraController();
var hud = new HudRenderer();
var debug = new DebugOverlay();
var bugMarker = new ClientBugMarker();

var clock = Stopwatch.StartNew();
double lastTime = clock.Elapsed.TotalSeconds;
double accumulator = 0;

while (!Raylib.WindowShouldClose())
{
    double now = clock.Elapsed.TotalSeconds;
    double dt = Math.Clamp(now - lastTime, 0.0, 0.1);
    lastTime = now;
    double frameMs = dt * 1000.0;

    if (Raylib.IsKeyPressed(KeyboardKey.F1)) debug.Enabled = !debug.Enabled;
    if (Raylib.IsKeyPressed(KeyboardKey.F2)) camCtrl.ShowAll = !camCtrl.ShowAll;
    if (Raylib.IsKeyPressed(KeyboardKey.F9)) bugMarker.Trigger(sim, telemetry, paths.LogsDir);

    if (sim.Phase == RoundPhase.MatchOver && Raylib.IsKeyPressed(KeyboardKey.Enter))
    {
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Player 1", CharacterIndex = 1, Team = 1 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Player 2", CharacterIndex = 2, Team = 2 }
        }, startWithCountdown: true);
        camCtrl.Reset();
    }

    accumulator += dt;
    while (accumulator >= GameSimulation.FixedTickSeconds)
    {
        renderState.CapturePreviousBodies(sim);
        var inputs = new[]
        {
            inputMgr.SamplePlayer1(sim.Tick, 0),
            inputMgr.SamplePlayer2(sim.Tick, 1)
        };
        sim.Step(inputs);
        renderState.IngestSimEvents(sim.LastTickEvents);
        audio.PlaySimEvents(sim.LastTickEvents, sim.Slowmo.Slowmotion);
        accumulator -= GameSimulation.FixedTickSeconds;
    }

    double alpha = accumulator / GameSimulation.FixedTickSeconds;
    renderState.SyncFromSimulation(sim, alpha);
    renderState.UpdateParticles(dt);
    bugMarker.Update(dt);

    int sw = Raylib.GetScreenWidth();
    int sh = Raylib.GetScreenHeight();
    var cam = camCtrl.ComputeCamera(renderState, sw, sh, dt);

    Raylib.BeginDrawing();
    Raylib.ClearBackground(new Color(18, 20, 26, 255));
    Raylib.BeginMode2D(cam);
    renderer.DrawWorld(renderState, now);
    hud.DrawWorldBars(renderState);
    if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
        debug.DrawWorldOverlay(renderState);
    Raylib.EndMode2D();

    hud.DrawScreenHud(renderState, sw, sh, bugMarker, "LOCAL 1v1");
    if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
        debug.DrawScreenPanel(renderState, sw, frameMs, 0, sim.Watchdog, telemetry);
    bugMarker.CapturePendingScreenshotBeforeEndDrawing();
    Raylib.EndDrawing();

    telemetry.RecordFrameTime(frameMs, sim.Tick);
}

Raylib.CloseWindow();
return 0;
