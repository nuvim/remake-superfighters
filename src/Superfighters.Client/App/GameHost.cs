using System.Diagnostics;
using Raylib_cs;
using Superfighters.Client.Audio;
using Superfighters.Client.Input;
using Superfighters.Client.Rendering;
using Superfighters.Client.Studio;
using Superfighters.Client.Telemetry;
using Superfighters.Client.UI;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Snapshots;
using Superfighters.Core.Telemetry;
using Superfighters.Net;

namespace Superfighters.Client.App;

/// <summary>
/// Owns the desktop client window, game loop, local/online session lifecycle,
/// audio/haptics/video settings, and savegame synchronization.
/// </summary>
public sealed partial class GameHost : IDisposable
{
    private readonly RuntimePaths _paths;
    private readonly GameContentRegistry _content;
    private readonly SessionCliOptions _options;
    private readonly TelemetrySessionHelper _session;
    private TelemetryLogger Telemetry => _session.Telemetry;

    private readonly InputManager _inputMgr;
    private readonly FlashSpriteRenderer _renderer;
    private readonly AudioManager _audio;
    private readonly GamepadHaptics _haptics;
    private readonly MenuState _menuState;
    private readonly MenuSystem _menuUi;
    private readonly MenuDemoController _menuDemo;
    private readonly CharacterCustomizerState _customizerState;
    private readonly string _saveGamePath;
    private readonly SaveGameData _saveGame;
    private readonly RenderWorldState _renderState = new();
    private readonly CameraController _camCtrl = new();
    private readonly HudRenderer _hud = new();
    private readonly DebugOverlay _debug = new();
    private readonly ClientBugMarker _bugMarker = new();
    private readonly List<InputFrame> _localInputScratch = new(8);
    private readonly List<SimEvent> _eventScratch = new(64);
    private readonly List<DiscoveredRoom> _emptyRooms = new();
    private readonly LobbyStateSnapshot _fallbackLobby = new() { RoomName = "Conectando..." };
    private readonly string[] _sandboxWeapons;
    private readonly object _studioSyncLock = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private List<SavedCustomCharacterMod> _cachedCustomMods;
    private CharacterStudioServer? _studioServer;
    private string? _pendingStudioReloadMsg;

    private GameSimulation? _localSim;
    private CombatBotDriver? _localBotDriver;
    private HostServer? _hostServer;
    private GameClient? _netClient;
    private LanRoomBrowser? _lanBrowser;

    private int _hostLocalPlayerId;
    private int _lastRenderRound = -1;
    private int _activeStageNumber;
    private bool _activeStageProgressRecorded;
    private bool _activeSurvivalMode;
    private bool _activeSurvivalNewRecord;
    private bool _activeTutorialMode;
    private bool _activeMatchResultRecorded;
    private double _lastTime;
    private double _simAccumulator;
    private double _netStatsSampleTimer;
    private bool _shouldExit;
    private bool _recordWatermark;
    private AppScreen? _lastLoggedScreen;
    private int _prevGcGen0;
    private double _f9FlashTimer;
    private bool _disposed;

    public GameHost(RuntimePaths paths, GameContentRegistry content, SessionCliOptions options)
    {
        _paths = paths;
        _content = content;
        _options = options;
        _recordWatermark = options.RecordWatermark;
        _session = new TelemetrySessionHelper(paths, content, options);

        _inputMgr = new InputManager();
        _inputMgr.LoadOrCreate(paths.ConfigPath);

        // Avoid combining VSyncHint + SetTargetFPS(60) which causes double-pacing 30Hz stalls on Intel integrated GPUs
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow);
        Raylib.InitWindow(_inputMgr.WindowWidth, _inputMgr.WindowHeight, content.Brand.FormatWindowTitle(MenuSystem.DisplayVersion));
        if (_inputMgr.Fullscreen && !Raylib.IsWindowState(ConfigFlags.BorderlessWindowMode))
            Raylib.ToggleBorderlessWindowed();
        Raylib.SetTargetFPS(_inputMgr.TargetFps);
        Raylib.SetExitKey(KeyboardKey.Null); // ESC opens Pause overlay in match or navigates back in menus
        UiText.Initialize();

        _renderer = new FlashSpriteRenderer(content, Telemetry);
        _audio = new AudioManager(content, Telemetry);
        _audio.Initialize();

        _haptics = new GamepadHaptics
        {
            Enabled = _inputMgr.Pad.EnableRumble,
            Intensity = _inputMgr.Pad.RumbleIntensity
        };
        _audio.MasterVolume = _inputMgr.MasterVolume;
        _audio.Muted = _inputMgr.Muted;

        _menuState = new MenuState();
        if (!string.IsNullOrWhiteSpace(_inputMgr.DefaultPlayerName))
            _menuState.PlayerName = _inputMgr.DefaultPlayerName;
        if (!content.Maps.ContainsKey(_menuState.SelectedMapId) && content.Maps.Count > 0)
            _menuState.SelectedMapId = content.Maps.Keys.First();

        string userConfigDir = !string.IsNullOrWhiteSpace(paths.UserDataDir)
            ? paths.UserDataDir
            : Path.GetDirectoryName(paths.ConfigPath) ?? AppContext.BaseDirectory;
        string stageProgressPath = !string.IsNullOrWhiteSpace(paths.LegacyStageProgressPath)
            ? paths.LegacyStageProgressPath
            : Path.Combine(userConfigDir, "stage_progress.json");
        _saveGamePath = !string.IsNullOrWhiteSpace(paths.SaveGamePath)
            ? paths.SaveGamePath
            : Path.Combine(userConfigDir, "savegame.json");
        _saveGame = SaveGameManager.Load(_saveGamePath, legacyStageProgressPath: stageProgressPath);
        foreach (int clearedStage in _saveGame.ClearedStages)
            _menuState.ClearedStages.Add(clearedStage);
        _menuState.SelectedStageNumber = _saveGame.LastSelectedStage;
        _menuState.SyncLocalSlotsWithHumanCount();

        _menuUi = new MenuSystem(content, groupKey => _audio.PlayGroup(groupKey));
        _menuUi.AttachRenderer(_renderer);
        _menuDemo = new MenuDemoController(content) { Enabled = _inputMgr.EnableMenuDemo };
        _customizerState = new CharacterCustomizerState();
        _customizerState.ResetNew(content.AllocateNextCustomCharacterId());
        _cachedCustomMods = CharacterModWriter.ListCustomCharacters(paths.ModsDir);
        _sandboxWeapons = content.Weapons.Keys
            .Where(k => !k.Equals("FISTS", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        _lastTime = _clock.Elapsed.TotalSeconds;
        _prevGcGen0 = GC.CollectionCount(0);
    }

    public int Run()
    {
        while (!_shouldExit && !Raylib.WindowShouldClose())
        {
            if (_options.AutoExitSeconds > 0 && _clock.Elapsed.TotalSeconds >= _options.AutoExitSeconds)
            {
                _shouldExit = true;
                break;
            }

            double now = _clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _lastTime, 0.0, 0.1);
            _lastTime = now;
            double frameMs = dt * 1000.0;
            double simMs = 0, audioMs = 0, renderMs = 0, uiMs = 0, presentMs = 0;

            UpdateFramePrelude(dt);

            int sw = Raylib.GetScreenWidth();
            int sh = Raylib.GetScreenHeight();
            bool inMatch = _menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch or AppScreen.HostMatch or AppScreen.ClientMatch;

            UpdateAudioDemoAndInputs(dt, inMatch, out var menuNav, out bool editingText);
            HandleGlobalHotkeys(now, inMatch, editingText);

            if (!UpdateActiveSession(dt, now, menuNav, ref simMs, ref audioMs))
                continue;

            Action? pendingPostFrameAction = null;
            double tRenderStart = _clock.Elapsed.TotalMilliseconds;
            Raylib.BeginDrawing();

            RenderCurrentScreen(sw, sh, dt, now, frameMs, inMatch, menuNav, tRenderStart,
                ref renderMs, ref uiMs, ref pendingPostFrameAction);

            if (!inMatch)
            {
                uiMs = _clock.Elapsed.TotalMilliseconds - tRenderStart;
                _bugMarker.Update(dt);
            }

            RenderCornerOverlays(sw, inMatch);
            _bugMarker.CapturePendingScreenshotBeforeEndDrawing();
            _session.VideoRecorder?.CaptureFrameBeforeEndDrawing(_clock.Elapsed.TotalSeconds);

            double tPresent0 = _clock.Elapsed.TotalMilliseconds;
            Raylib.EndDrawing();
            presentMs = _clock.Elapsed.TotalMilliseconds - tPresent0;

            int gcNow = GC.CollectionCount(0);
            int gcDelta = gcNow - _prevGcGen0;
            _prevGcGen0 = gcNow;
            bool winPaused = Raylib.IsWindowMinimized() || Raylib.IsWindowHidden();
            Telemetry.RecordFrameProfile(_renderState.Tick, frameMs, simMs, renderMs, uiMs, presentMs, audioMs, gcDelta, isWindowPaused: winPaused);

            // Run heavy asset preloading / match transitions outside BeginDrawing..EndDrawing so frame profiling stays clean
            if (pendingPostFrameAction != null)
            {
                pendingPostFrameAction();
                _lastTime = _clock.Elapsed.TotalSeconds;
            }
        }

        return 0;
    }

    private void UpdateFramePrelude(double dt)
    {
        if (_menuState.StatusBannerTimer > 0)
            _menuState.StatusBannerTimer = Math.Max(0, _menuState.StatusBannerTimer - dt);
        if (_f9FlashTimer > 0)
            _f9FlashTimer = Math.Max(0, _f9FlashTimer - dt);

        _session.LastPlayerName = _menuState.PlayerName;
        _session.LastControlsPreset = _inputMgr.ActivePreset.ToString();

        _netStatsSampleTimer += dt;
        if (_netStatsSampleTimer >= 5.0)
        {
            _netStatsSampleTimer = 0;
            SampleNetworkTelemetry();
        }

        if (_lastLoggedScreen != _menuState.Screen)
        {
            _lastLoggedScreen = _menuState.Screen;
            Telemetry.Log(_renderState.Tick, "client", "menu_state", TelemetrySeverity.Info,
                data: new Dictionary<string, object?> { ["screen"] = _menuState.Screen.ToString() });
        }
    }

    private void SampleNetworkTelemetry()
    {
        if (_hostServer != null)
        {
            _session.LastNetworkSummary = $"HOST porta={_hostServer.Port} clientes={_hostServer.ConnectedClientCount} bots={_hostServer.BotCount} snapBytes={_hostServer.LastSnapshotByteSize} avgSnapBytes={_hostServer.AverageSnapshotByteSize:F1} delta={_hostServer.LastSnapshotWasDelta} kfReplies={_hostServer.KeyframeRepliesSent} dropBig={_hostServer.DroppedOversizedSnapshots} emJogo={_hostServer.MatchRunning}";
            Telemetry.Log(_hostServer.Simulation?.Tick ?? 0, "network", "host_stats_sample", TelemetrySeverity.Info,
                data: new Dictionary<string, object?>
                {
                    ["port"] = _hostServer.Port,
                    ["clients"] = _hostServer.ConnectedClientCount,
                    ["bots"] = _hostServer.BotCount,
                    ["snapBytes"] = _hostServer.LastSnapshotByteSize,
                    ["avgSnapBytes"] = Math.Round(_hostServer.AverageSnapshotByteSize, 1),
                    ["delta"] = _hostServer.LastSnapshotWasDelta,
                    ["reliablePromoted"] = _hostServer.ReliablePromotedSnapshots,
                    ["droppedOversized"] = _hostServer.DroppedOversizedSnapshots,
                    ["kfReplies"] = _hostServer.KeyframeRepliesSent,
                    ["inMatch"] = _hostServer.MatchRunning
                });
        }
        else if (_netClient != null)
        {
            _session.LastNetworkSummary = $"CLIENT destino={_netClient.ConnectedEndpointLabel} estado={_netClient.ConnectionState} pingMs={_netClient.PingMs} snaps={_netClient.SnapshotsReceived} deltas={_netClient.DeltaSnapshotsReceived} kfReq={_netClient.KeyframesRequested} oooDrop={_netClient.OutOfOrderDropped} desyncs={_netClient.DesyncCount} spec={_netClient.IsSpectating}";
            Telemetry.Log(_netClient.LatestSnapshot?.Tick ?? 0, "network", "client_stats_sample", TelemetrySeverity.Info,
                playerId: _netClient.LocalPlayerId >= 0 ? _netClient.LocalPlayerId : null,
                data: new Dictionary<string, object?>
                {
                    ["endpoint"] = _netClient.ConnectedEndpointLabel,
                    ["state"] = _netClient.ConnectionState.ToString(),
                    ["pingMs"] = _netClient.PingMs,
                    ["snaps"] = _netClient.SnapshotsReceived,
                    ["deltas"] = _netClient.DeltaSnapshotsReceived,
                    ["kfReq"] = _netClient.KeyframesRequested,
                    ["oooDrop"] = _netClient.OutOfOrderDropped,
                    ["desyncs"] = _netClient.DesyncCount,
                    ["spectating"] = _netClient.IsSpectating
                });
        }
    }

    private void UpdateAudioDemoAndInputs(double dt, bool inMatch, out MenuNavInput menuNav, out bool editingText)
    {
        _audio.UpdateMusic(inMatch, inMatch ? _renderState.Slowmo : 1.0);
        _menuUi.UpdateAnimations(dt, _menuState.Screen, _menuState.IsPaused);
        if (!inMatch)
        {
            _menuDemo.Enabled = _inputMgr.EnableMenuDemo;
            _menuDemo.Update(dt, _renderer);
        }
        else if (_menuDemo.IsActive)
        {
            _menuDemo.Stop();
        }

        string? padToast = _inputMgr.PollHotPlug();
        if (padToast != null)
            SetBanner(padToast, isInfo: true, seconds: 3.5);
        _haptics.Enabled = _inputMgr.Pad.EnableRumble;
        _haptics.Intensity = _inputMgr.Pad.RumbleIntensity;
        _haptics.Update(dt);

        string? studioNotice = null;
        lock (_studioSyncLock)
        {
            if (_pendingStudioReloadMsg != null)
            {
                studioNotice = _pendingStudioReloadMsg;
                _pendingStudioReloadMsg = null;
            }
        }
        if (studioNotice != null)
            ReloadCustomCharactersInPlace(studioNotice);

        editingText = _menuState.EditingName || _menuState.EditingRoomName || _menuState.EditingIp || _customizerState.EditingName ||
                      !string.IsNullOrEmpty(_menuState.RemappingGamepadAction) || !string.IsNullOrEmpty(_menuState.RemappingKeyboardAction);
        if (!_menuState.EditingName && !string.IsNullOrWhiteSpace(_menuState.PlayerName))
            _inputMgr.SetDefaultPlayerName(_menuState.PlayerName, save: true);
        _camCtrl.EnableScreenShake = _inputMgr.EnableScreenShake;

        menuNav = (!inMatch || _menuState.IsPaused)
            ? _inputMgr.PollMenuNavigation(dt, blockTextEditing: editingText)
            : default;
    }

    private void HandleGlobalHotkeys(double now, bool inMatch, bool editingText)
    {
        if (!editingText && Raylib.IsKeyPressed(KeyboardKey.F11))
        {
            ApplyVideoSettings(!_inputMgr.Fullscreen, _inputMgr.WindowWidth, _inputMgr.WindowHeight, _inputMgr.TargetFps, save: true);
            SetBanner(_inputMgr.Fullscreen ? "Modo: TELA CHEIA (F11)" : $"Modo: JANELA {_inputMgr.WindowWidth}x{_inputMgr.WindowHeight}", isInfo: true, seconds: 2.0);
        }

        if (Raylib.IsKeyPressed(KeyboardKey.F8))
            _recordWatermark = !_recordWatermark;

        if (Raylib.IsKeyPressed(KeyboardKey.F9))
        {
            var simForMarker = _menuState.Screen == AppScreen.HostMatch ? _hostServer?.Simulation : _localSim;
            _bugMarker.Trigger(simForMarker, Telemetry, _session.ActiveLogsDir, videoOffsetSeconds: now);
            _f9FlashTimer = 1.5;
        }

        if (inMatch)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.F1)) _debug.Enabled = !_debug.Enabled;
            if (Raylib.IsKeyPressed(KeyboardKey.F2)) _camCtrl.ShowAll = !_camCtrl.ShowAll;
            if (Raylib.IsKeyPressed(KeyboardKey.F3)) _debug.ShowPathGrid = !_debug.ShowPathGrid;
            if (Raylib.IsKeyPressed(KeyboardKey.Escape) || _inputMgr.IsAnyGamepadPausePressed())
            {
                _menuState.IsPaused = !_menuState.IsPaused;
                _menuState.PauseNavIndex = 0;
                _inputMgr.ResetLatches();
                if (_menuState.IsPaused) _haptics.StopAll();
                _audio.PlayGroup(_menuState.IsPaused ? "CANCEL" : "ACCEPT");
            }
        }
    }

    private bool UpdateActiveSession(double dt, double now, MenuNavInput menuNav, ref double simMs, ref double audioMs)
    {
        if (_menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch && _localSim != null)
            return UpdateLocalOrSandboxSession(dt, now, ref simMs, ref audioMs);

        if (_menuState.Screen is AppScreen.HostLobby or AppScreen.HostMatch && _hostServer != null)
        {
            UpdateHostSession(dt, now, menuNav, ref simMs, ref audioMs);
            return true;
        }

        if (_menuState.Screen is AppScreen.ClientLobby or AppScreen.ClientMatch && _netClient != null)
            return UpdateClientSession(dt, now, ref simMs, ref audioMs);

        return true;
    }

    private bool UpdateLocalOrSandboxSession(double dt, double now, ref double simMs, ref double audioMs)
    {
        if (!_menuState.IsPaused && _localSim != null)
        {
            bool isSandbox = _menuState.Screen == AppScreen.SandboxMatch;
            if (isSandbox)
            {
                HandleSandboxHotkeys();
            }
            else if (_localSim.Phase == RoundPhase.MatchOver)
            {
                RecordLocalMatchOutcome();
                if (TryHandleLocalMatchOverRestart())
                    return false;
            }

            int activeHumans = (isSandbox || _activeTutorialMode) ? 1
                : _activeSurvivalMode ? Math.Clamp(_menuState.LocalHumanCount, 1, 2)
                : Math.Clamp(_menuState.LocalHumanCount, 1, InputManager.MaxLocalPlayers);
            bool singleHuman = isSandbox || activeHumans == 1;
            _inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: singleHuman, localHumanCount: activeHumans);

            _simAccumulator = Math.Min(_simAccumulator + dt, GameSimulation.FixedTickSeconds * 3.0);
            int steps = 0;
            while (_simAccumulator >= GameSimulation.FixedTickSeconds && steps < 3)
            {
                double tSim0 = _clock.Elapsed.TotalMilliseconds;
                _renderState.CapturePreviousBodies(_localSim);
                _localInputScratch.Clear();

                if (isSandbox)
                {
                    _localInputScratch.Add(_inputMgr.ConsumePlayer1(_localSim.Tick, 0, allowSinglePlayerFallback: true));
                }
                else
                {
                    for (int hi = 0; hi < activeHumans; hi++)
                        _localInputScratch.Add(_inputMgr.ConsumeLocalPlayer(hi, _localSim.Tick, hi, allowP1SinglePlayerFallback: singleHuman && hi == 0));

                    if (_localBotDriver != null)
                    {
                        var botFrames = _localBotDriver.ComputeInputs(_localSim);
                        for (int bi = 0; bi < botFrames.Length; bi++)
                        {
                            var bf = botFrames[bi];
                            var pl = _localSim.GetPlayer(bf.PlayerId);
                            if (pl != null && pl.IsBot)
                                _localInputScratch.Add(bf);
                        }
                    }
                }

                _localSim.Step(_localInputScratch);
                _renderState.IngestSimEvents(_localSim.LastTickEvents);
                _haptics.TriggerForSimEvents(_localSim.LastTickEvents, _inputMgr.ConnectedGamepadMask);
                double tAud0 = _clock.Elapsed.TotalMilliseconds;
                simMs += tAud0 - tSim0;
                _audio.PlaySimEvents(_localSim.LastTickEvents, _localSim.Slowmo.Slowmotion);
                audioMs += _clock.Elapsed.TotalMilliseconds - tAud0;
                _simAccumulator -= GameSimulation.FixedTickSeconds;
                steps++;
            }

            _renderState.SyncFromSimulation(_localSim, _simAccumulator / GameSimulation.FixedTickSeconds);
            if (_renderState.RoundNumber != _lastRenderRound)
            {
                _lastRenderRound = _renderState.RoundNumber;
                _camCtrl.Reset();
            }
            _renderState.UpdateParticles(dt);
        }

        _bugMarker.Update(dt);
        return true;
    }

    private void HandleSandboxHotkeys()
    {
        if (_localSim == null) return;
        if (Raylib.IsKeyPressed(KeyboardKey.Tab) && _sandboxWeapons.Length > 0)
        {
            _menuState.SandboxWeaponIndex = (_menuState.SandboxWeaponIndex + 1) % _sandboxWeapons.Length;
            string wid = _sandboxWeapons[_menuState.SandboxWeaponIndex];
            _localSim.GetPlayer(0)?.GiveWeapon(wid);
            SetBanner($"Sandbox equipado: {wid}", isInfo: true, seconds: 2.5);
        }
        if (Raylib.IsKeyPressed(KeyboardKey.B))
        {
            var p0 = _localSim.GetPlayer(0);
            if (p0 != null) _localSim.MapRuntime.SpawnPremadeObject("BARREL_EXPLOSIVE", (p0.PosX + p0.Facing * 28) / 30.0, (p0.PosY - 12) / 30.0);
        }
        if (Raylib.IsKeyPressed(KeyboardKey.C))
        {
            var p0 = _localSim.GetPlayer(0);
            if (p0 != null) _localSim.MapRuntime.SpawnPremadeObject("CRATE", (p0.PosX + p0.Facing * 28) / 30.0, (p0.PosY - 12) / 30.0);
        }
    }

    private void RecordLocalMatchOutcome()
    {
        if (_localSim == null) return;
        if (_activeSurvivalMode && _localSim.SurvivalMode != null && !_activeMatchResultRecorded)
        {
            _activeMatchResultRecorded = true;
            _activeSurvivalNewRecord = _saveGame.RecordSurvivalRun(_localSim.SurvivalMode.Stats);
            SaveGameManager.Save(_saveGamePath, _saveGame);
        }
        else if (_activeTutorialMode && _localSim.TutorialMode is { Completed: true } && !_activeMatchResultRecorded)
        {
            _activeMatchResultRecorded = true;
            _saveGame.RecordTutorialCompleted();
            SaveGameManager.Save(_saveGamePath, _saveGame);
        }
        else if (_activeStageNumber > 0 && !_activeStageProgressRecorded)
        {
            _activeStageProgressRecorded = true;
            if (_localSim.LastWinnerTeam == 1)
            {
                _menuState.ClearedStages.Add(_activeStageNumber);
                _saveGame.RecordStageCleared(_activeStageNumber);
                int nextSelect = Math.Min(StageCampaignCatalog.TotalStages, _activeStageNumber + 1);
                _menuState.SelectedStageNumber = nextSelect;
                _saveGame.LastSelectedStage = nextSelect;
                SaveGameManager.Save(_saveGamePath, _saveGame);
            }
        }
        else if (!_activeStageProgressRecorded && !_activeMatchResultRecorded)
        {
            _activeMatchResultRecorded = true;
            int humanKills = 0;
            for (int pi = 0; pi < _localSim.Players.Count; pi++)
                if (!_localSim.Players[pi].IsBot) humanKills += _localSim.Players[pi].Kills;
            _saveGame.RecordMatchCompleted(humanKills);
            SaveGameManager.Save(_saveGamePath, _saveGame);
        }
    }

    private bool TryHandleLocalMatchOverRestart()
    {
        if (_localSim == null) return false;
        bool confirmPressed = Raylib.IsKeyPressed(KeyboardKey.Enter) ||
            (_inputMgr.ConnectedGamepads.Count > 0 && Raylib.IsGamepadButtonPressed(_inputMgr.ConnectedGamepads[0].Index, GamepadButton.RightFaceDown));
        if (!confirmPressed) return false;

        if (_activeSurvivalMode)
        {
            StartSurvivalMatch();
            return true;
        }
        if (_activeTutorialMode)
        {
            StartTutorialMatch();
            return true;
        }
        if (_activeStageNumber > 0)
        {
            bool stageWon = _localSim.LastWinnerTeam == 1;
            if (stageWon && _activeStageNumber < StageCampaignCatalog.TotalStages)
            {
                StartLocalMatch(sandbox: false, stageNumber: _activeStageNumber + 1);
                return true;
            }
            if (stageWon && _activeStageNumber >= StageCampaignCatalog.TotalStages)
            {
                CleanupSessions();
                _menuState.LocalMode = LocalSetupMode.Stage;
                _menuState.Screen = AppScreen.LocalSetup;
                SetBanner("PARABÉNS! CAMPANHA STAGE MODE 12/12 CONCLUÍDA!", isInfo: true, seconds: 5.5);
                return true;
            }
            StartLocalMatch(sandbox: false, stageNumber: _activeStageNumber);
            return true;
        }

        StartLocalMatch(sandbox: false);
        return true;
    }

    private void UpdateHostSession(double dt, double now, MenuNavInput menuNav, ref double simMs, ref double audioMs)
    {
        if (_hostServer == null) return;
        if (_menuState.Screen == AppScreen.HostMatch && _hostServer.Simulation != null)
        {
            if (!_menuState.IsPaused)
                _inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: true);

            double tSim0 = _clock.Elapsed.TotalMilliseconds;
            _hostServer.Update(dt);

            if (_hostServer.Simulation != null)
            {
                _eventScratch.Clear();
                _hostServer.DrainHostEvents(_eventScratch);
                if (_eventScratch.Count > 0)
                {
                    _renderState.IngestSimEvents(_eventScratch);
                    _haptics.TriggerForSimEvents(_eventScratch, _inputMgr.ConnectedGamepadMask);
                    double tAud0 = _clock.Elapsed.TotalMilliseconds;
                    simMs += tAud0 - tSim0;
                    _audio.PlaySimEvents(_eventScratch, _hostServer.Simulation.Slowmo.Slowmotion);
                    audioMs += _clock.Elapsed.TotalMilliseconds - tAud0;
                }
                else
                {
                    simMs += _clock.Elapsed.TotalMilliseconds - tSim0;
                }

                if (!_menuState.IsPaused && _hostServer.Simulation.Phase == RoundPhase.MatchOver && (Raylib.IsKeyPressed(KeyboardKey.Enter) || menuNav.Confirm))
                {
                    _hostServer.JumpKickMode = _inputMgr.JumpKickMode;
                    _hostServer.StartMatch(startWithCountdown: true);
                    _renderState.ClearParticles();
                    _camCtrl.Reset();
                    _lastRenderRound = _hostServer.Simulation?.RoundNumber ?? 1;
                }

                if (_hostServer.Simulation != null)
                {
                    _renderState.SyncFromSimulation(_hostServer.Simulation, _hostServer.TickAlpha);
                    if (_renderState.RoundNumber != _lastRenderRound)
                    {
                        _lastRenderRound = _renderState.RoundNumber;
                        _camCtrl.Reset();
                    }
                }
                _renderState.UpdateParticles(dt);
                _bugMarker.Update(dt);
            }
        }
        else
        {
            _hostServer.Update(dt);
        }
    }

    private bool UpdateClientSession(double dt, double now, ref double simMs, ref double audioMs)
    {
        if (_netClient == null) return true;
        if (_menuState.Screen == AppScreen.ClientMatch && !_menuState.IsPaused)
            _inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: true);

        double tSim0 = _clock.Elapsed.TotalMilliseconds;
        _netClient.Update(dt, now);
        simMs += _clock.Elapsed.TotalMilliseconds - tSim0;

        string? notice = _netClient.ConsumeNotice();
        while (notice != null)
        {
            SetBanner(notice, isInfo: true, seconds: 4.5);
            notice = _netClient.ConsumeNotice();
        }

        if (_netClient.ConnectionState is ClientConnectionState.Rejected or ClientConnectionState.Disconnected)
        {
            string reason = string.IsNullOrEmpty(_netClient.RejectOrDisconnectReason) ? "Desconectado do servidor." : _netClient.RejectOrDisconnectReason;
            _session.LastNetworkSummary = $"CLIENT encerrado ({_netClient.ConnectionState}): {reason} | snaps={_netClient.SnapshotsReceived} oooDrop={_netClient.OutOfOrderDropped} desyncs={_netClient.DesyncCount}";
            Telemetry.Log(_netClient.LatestSnapshot?.Tick ?? 0, "network", "client_session_closed", TelemetrySeverity.Warn,
                data: new Dictionary<string, object?>
                {
                    ["endpoint"] = _netClient.ConnectedEndpointLabel,
                    ["state"] = _netClient.ConnectionState.ToString(),
                    ["reason"] = reason,
                    ["snaps"] = _netClient.SnapshotsReceived,
                    ["oooDrop"] = _netClient.OutOfOrderDropped,
                    ["desyncs"] = _netClient.DesyncCount
                });
            SetBanner(reason);
            CleanupSessions();
            _menuState.Screen = AppScreen.MainMenu;
            return false;
        }
        if (_netClient.ConnectionState == ClientConnectionState.InMatch && _menuState.Screen == AppScreen.ClientLobby)
        {
            _menuState.IsPaused = false;
            _lastRenderRound = -1;
            _renderState.ClearParticles();
            _camCtrl.Reset();
            var preloadMap = _content.Maps.TryGetValue(_netClient.MapId, out var pmd) ? pmd : _content.Maps.Values.First();
            _renderer.PreloadMatchAssets(preloadMap, allCharacterFrames: true);
            _lastTime = _clock.Elapsed.TotalSeconds;
            _menuState.Screen = AppScreen.ClientMatch;
        }
        else if (_netClient.ConnectionState == ClientConnectionState.InLobby && _menuState.Screen == AppScreen.ClientMatch)
        {
            _menuState.IsPaused = false;
            _renderState.ClearParticles();
            _menuState.Screen = AppScreen.ClientLobby;
            SetBanner("Host retornou ao lobby.", isInfo: true, seconds: 3.0);
        }

        if (_menuState.Screen == AppScreen.ClientMatch && _netClient.LatestSnapshot != null)
        {
            _eventScratch.Clear();
            _netClient.DrainPendingEvents(_eventScratch);
            if (_eventScratch.Count > 0)
            {
                Telemetry.RecordRemoteSimEvents(_eventScratch);
                _renderState.IngestSimEvents(_eventScratch);
                _haptics.TriggerForSimEvents(_eventScratch, _inputMgr.ConnectedGamepadMask);
                double tAud0 = _clock.Elapsed.TotalMilliseconds;
                _audio.PlaySimEvents(_eventScratch, _netClient.LatestSnapshot.Slowmo);
                audioMs += _clock.Elapsed.TotalMilliseconds - tAud0;
            }
            var mapDef = _content.Maps.TryGetValue(_netClient.MapId, out var md) ? md : _content.Maps.Values.First();
            _renderState.SyncFromSnapshot(mapDef, _netClient.PreviousSnapshot, _netClient.LatestSnapshot, _netClient.InterpolationAlpha, _content);
            if (_renderState.RoundNumber != _lastRenderRound)
            {
                _lastRenderRound = _renderState.RoundNumber;
                _camCtrl.Reset();
            }
            _renderState.UpdateParticles(dt);
            _bugMarker.Update(dt);
        }

        return true;
    }

    private void ReloadCustomCharactersInPlace(string? bannerMsg = null, int? selectAsPlayer1Id = null)
    {
        ContentPaths.ReloadCharactersFast(_paths, _content);
        _cachedCustomMods = CharacterModWriter.ListCustomCharacters(_paths.ModsDir);
        _renderer.ReloadCustomCharacters();
        _menuState.Player1Char = selectAsPlayer1Id.HasValue && _content.Characters.ContainsKey(selectAsPlayer1Id.Value)
            ? selectAsPlayer1Id.Value
            : _content.ClampCharacterId(_menuState.Player1Char);
        _menuState.Player2Char = _content.ClampCharacterId(_menuState.Player2Char);
        _menuState.Player3Char = _content.ClampCharacterId(_menuState.Player3Char);
        _menuState.Player4Char = _content.ClampCharacterId(_menuState.Player4Char);
        if (selectAsPlayer1Id.HasValue && _content.Characters.ContainsKey(selectAsPlayer1Id.Value))
            _menuState.LocalSlots[0].CharacterIndex = selectAsPlayer1Id.Value;
        for (int i = 0; i < _menuState.LocalSlots.Length; i++)
        {
            if (_menuState.LocalSlots[i].CharacterIndex > 0)
                _menuState.LocalSlots[i].CharacterIndex = _content.ClampCharacterId(_menuState.LocalSlots[i].CharacterIndex);
        }
        if (!string.IsNullOrWhiteSpace(bannerMsg))
            SetBanner(bannerMsg, isInfo: true, seconds: 4.0);
    }

    private void SetBanner(string msg, bool isInfo = false, double seconds = 4.0)
    {
        _menuState.StatusBanner = msg;
        _menuState.StatusBannerIsInfo = isInfo;
        _menuState.StatusBannerTimer = seconds;
    }

    private void ApplyAudioSettings(float volume, bool muted)
    {
        _inputMgr.SetAudioSettings(volume, muted, save: true);
        _audio.MasterVolume = _inputMgr.MasterVolume;
        _audio.Muted = _inputMgr.Muted;
    }

    private void ApplyVideoSettings(bool fullscreen, int width, int height, int targetFps, bool save = true)
    {
        bool currentlyFs = Raylib.IsWindowState(ConfigFlags.BorderlessWindowMode);
        if (fullscreen != currentlyFs)
            Raylib.ToggleBorderlessWindowed();
        if (!fullscreen)
        {
            int mon = Raylib.GetCurrentMonitor();
            int mw = Math.Max(800, Raylib.GetMonitorWidth(mon));
            int mh = Math.Max(480, Raylib.GetMonitorHeight(mon));
            int clampedW = Math.Clamp(width, 800, mw);
            int clampedH = Math.Clamp(height, 480, mh);
            Raylib.SetWindowSize(clampedW, clampedH);
            Raylib.SetWindowPosition(Math.Max(0, (mw - clampedW) / 2), Math.Max(24, (mh - clampedH) / 2));
        }
        Raylib.SetTargetFPS(targetFps);
        _inputMgr.SetVideoSettings(fullscreen, width, height, targetFps, save);
    }

    private void CleanupSessions()
    {
        _localSim = null;
        _localBotDriver = null;
        _hostServer?.Dispose();
        _hostServer = null;
        _netClient?.Dispose();
        _netClient = null;
        _lanBrowser?.Dispose();
        _lanBrowser = null;
        _simAccumulator = 0;
        _lastRenderRound = -1;
        _activeStageNumber = 0;
        _activeStageProgressRecorded = false;
        _activeSurvivalMode = false;
        _activeSurvivalNewRecord = false;
        _activeTutorialMode = false;
        _activeMatchResultRecorded = false;
        _menuState.IsPaused = false;
        _renderState.ClearParticles();
        _inputMgr.ResetLatches();
        _camCtrl.Reset();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hostServer != null)
        {
            _session.LastNetworkSummary = $"HOST porta={_hostServer.Port} clientes={_hostServer.ConnectedClientCount} bots={_hostServer.BotCount} snapBytes={_hostServer.LastSnapshotByteSize} emJogo={_hostServer.MatchRunning}";
        }
        else if (_netClient != null)
        {
            _session.LastNetworkSummary = $"CLIENT destino={_netClient.ConnectedEndpointLabel} estado={_netClient.ConnectionState} pingMs={_netClient.PingMs} snaps={_netClient.SnapshotsReceived} oooDrop={_netClient.OutOfOrderDropped} desyncs={_netClient.DesyncCount}";
        }

        CleanupSessions();
        _studioServer?.Dispose();
        _session.Dispose();
        _haptics.Dispose();
        _audio.Dispose();
        _renderer.Dispose();
        UiText.Unload();
        Raylib.CloseWindow();
    }
}
