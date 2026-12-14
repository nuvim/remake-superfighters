using System.Diagnostics;
using Raylib_cs;
using Superfighters.Client;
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

ClientConsoleHelper.AttachIfCliMode(args);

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

if (args.Any(a => a.Equals("--export-sprites", StringComparison.OrdinalIgnoreCase)))
{
    string outDir = Path.Combine(paths.BaseRoot, "sprite_kit");
    string format = "png";
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (args[i].Equals("--out", StringComparison.OrdinalIgnoreCase))
            outDir = Path.GetFullPath(args[i + 1]);
        else if (args[i].Equals("--format", StringComparison.OrdinalIgnoreCase))
            format = args[i + 1].Trim().ToLowerInvariant();
    }
    return format == "svg"
        ? SpriteKitExporter.ExportSvgPoses(content, outDir)
        : SpriteKitExporter.Export(content, outDir);
}

if (args.Any(a => a.Equals("--studio", StringComparison.OrdinalIgnoreCase)))
{
    int studioPort = 5179;
    bool openBrowser = !args.Any(a => a.Equals("--no-browser", StringComparison.OrdinalIgnoreCase));
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out int sp))
            studioPort = Math.Clamp(sp, 1024, 65535);
    }
    return CharacterStudioServer.RunStandalone(paths, content, studioPort, openBrowser);
}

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

bool manifestWritten = false;
int telemetryFinalized = 0;
string? lastNetworkSummary = "nenhuma";
string? lastPlayerName = Environment.UserName;
string? lastControlsPreset = "ClassicFlash";
string? lastFatalError = null;
double netStatsSampleTimer = 0;

string SanitizeFileToken(string raw)
{
    var chars = raw.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(18).ToArray();
    return chars.Length > 0 ? new string(chars) : "player";
}

string FormatLocalIpsSummary()
{
    try
    {
        var ips = NetConfig.GetLocalIpv4Addresses();
        if (ips.Count == 0) return "127.0.0.1";
        return string.Join(" | ", ips.Select(a => $"{(a.IsRadminVpn ? "[RADMIN]" : "[LAN]")} {a.IpAddress} ({a.AdapterName})"));
    }
    catch
    {
        return "(indisponivel)";
    }
}

void FinalizeSessionTelemetry(bool includeVideoManifest, string? fatalError = null)
{
    if (fatalError != null) lastFatalError = fatalError;
    if (Interlocked.Exchange(ref telemetryFinalized, 1) != 0) return;

    try
    {
        if (fatalError != null)
        {
            telemetry.Log(0, "client", "unhandled_exception", TelemetrySeverity.Error,
                data: new Dictionary<string, object?> { ["error"] = fatalError });
        }
        telemetry.Log(0, "session", "session_end", TelemetrySeverity.Info,
            data: new Dictionary<string, object?>
            {
                ["mode"] = telemetry.ModeLabel,
                ["player"] = lastPlayerName,
                ["netSummary"] = lastNetworkSummary,
                ["fatal"] = fatalError != null
            });

        telemetry.Flush();
        if (customSessionDir != null && !manifestWritten)
        {
            manifestWritten = true;
            if (includeVideoManifest)
            {
                telemetry.WriteSessionManifest(
                    sessionId,
                    videoFile: recordVideoPath != null && File.Exists(recordVideoPath) ? Path.GetFileName(recordVideoPath) : null,
                    videoFps: recordVideoPath != null ? recordVideoFps : 0,
                    videoStartUtc: videoRecorder?.VideoStartUtc);
            }
            else
            {
                telemetry.WriteSessionManifest(sessionId);
            }
        }

        telemetry.Dispose();

        string safeName = SanitizeFileToken(lastPlayerName ?? Environment.MachineName);
        string stampLocal = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string txtPath = customSessionDir != null
            ? Path.Combine(customSessionDir, $"telemetria_{safeName}_{stampLocal}.txt")
            : Path.Combine(activeLogsDir, $"telemetria_{safeName}_{stampLocal}.txt");
        string mirrorTxtPath = Path.Combine(paths.BaseRoot, "telemetria_ultima_sessao.txt");

        var meta = new Dictionary<string, string>
        {
            ["Versao"] = MenuSystem.DisplayVersion,
            ["Jogador"] = lastPlayerName ?? "Fighter",
            ["Maquina"] = Environment.MachineName,
            ["Sistema"] = Environment.OSVersion.ToString(),
            ["CPUs"] = Environment.ProcessorCount.ToString(),
            ["ContentHash"] = content.ContentHash,
            ["Mods"] = content.LoadedMods.Count == 0 ? "nenhum (base)" : string.Join(", ", content.LoadedMods.Select(m => $"{m.Id}@{m.Version}")),
            ["Controles"] = lastControlsPreset ?? "ClassicFlash",
            ["IPsLocais"] = FormatLocalIpsSummary(),
            ["ResumoRede"] = lastNetworkSummary ?? "nenhuma",
            ["CrashFatal"] = lastFatalError ?? "nao"
        };

        telemetry.WriteFullTextReport(outputPath: txtPath, mirrorPath: mirrorTxtPath, metadata: meta);
    }
    catch
    {
    }
}

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    FinalizeSessionTelemetry(includeVideoManifest: false, fatalError: e.ExceptionObject?.ToString() ?? "Unknown unhandled exception");
};
AppDomain.CurrentDomain.ProcessExit += (_, _) =>
{
    FinalizeSessionTelemetry(includeVideoManifest: false);
};

var inputMgr = new InputManager();
inputMgr.LoadOrCreate(paths.ConfigPath);

// Avoid combining VSyncHint + SetTargetFPS(60) which causes double-pacing 30Hz stalls on Intel integrated GPUs
Raylib.SetConfigFlags(ConfigFlags.ResizableWindow);
Raylib.InitWindow(inputMgr.WindowWidth, inputMgr.WindowHeight, content.Brand.FormatWindowTitle(MenuSystem.DisplayVersion));
if (inputMgr.Fullscreen && !Raylib.IsWindowState(ConfigFlags.BorderlessWindowMode))
    Raylib.ToggleBorderlessWindowed();
Raylib.SetTargetFPS(inputMgr.TargetFps);
Raylib.SetExitKey(KeyboardKey.Null); // ESC opens Pause overlay in match or navigates back in menus
UiText.Initialize();

using var renderer = new FlashSpriteRenderer(content, telemetry);
using var audio = new AudioManager(content, telemetry);
audio.Initialize();

using var haptics = new GamepadHaptics
{
    Enabled = inputMgr.Pad.EnableRumble,
    Intensity = inputMgr.Pad.RumbleIntensity
};
audio.MasterVolume = inputMgr.MasterVolume;
audio.Muted = inputMgr.Muted;

var menuState = new MenuState();
if (!string.IsNullOrWhiteSpace(inputMgr.DefaultPlayerName))
    menuState.PlayerName = inputMgr.DefaultPlayerName;
if (!content.Maps.ContainsKey(menuState.SelectedMapId) && content.Maps.Count > 0)
    menuState.SelectedMapId = content.Maps.Keys.First();

string stageProgressPath = Path.Combine(
    Path.GetDirectoryName(paths.ConfigPath) ?? AppContext.BaseDirectory,
    "stage_progress.json");
var loadedStageProgress = StageProgressStore.Load(stageProgressPath);
foreach (int clearedStage in loadedStageProgress.ClearedStages)
    menuState.ClearedStages.Add(clearedStage);
menuState.SelectedStageNumber = loadedStageProgress.LastSelectedStage;
menuState.SyncLocalSlotsWithHumanCount();

var menuUi = new MenuSystem(content, groupKey => audio.PlayGroup(groupKey));
menuUi.AttachRenderer(renderer);
var menuDemo = new MenuDemoController(content) { Enabled = inputMgr.EnableMenuDemo };
var customizerState = new CharacterCustomizerState();
customizerState.ResetNew(content.AllocateNextCustomCharacterId());
var cachedCustomMods = CharacterModWriter.ListCustomCharacters(paths.ModsDir);
CharacterStudioServer? studioServer = null;
string? pendingStudioReloadMsg = null;
var studioSyncLock = new object();

void ReloadCustomCharactersInPlace(string? bannerMsg = null, int? selectAsPlayer1Id = null)
{
    ContentPaths.ReloadCharactersFast(paths, content);
    cachedCustomMods = CharacterModWriter.ListCustomCharacters(paths.ModsDir);
    renderer.ReloadCustomCharacters();
    menuState.Player1Char = selectAsPlayer1Id.HasValue && content.Characters.ContainsKey(selectAsPlayer1Id.Value)
        ? selectAsPlayer1Id.Value
        : content.ClampCharacterId(menuState.Player1Char);
    menuState.Player2Char = content.ClampCharacterId(menuState.Player2Char);
    menuState.Player3Char = content.ClampCharacterId(menuState.Player3Char);
    menuState.Player4Char = content.ClampCharacterId(menuState.Player4Char);
    if (selectAsPlayer1Id.HasValue && content.Characters.ContainsKey(selectAsPlayer1Id.Value))
        menuState.LocalSlots[0].CharacterIndex = selectAsPlayer1Id.Value;
    for (int i = 0; i < menuState.LocalSlots.Length; i++)
    {
        if (menuState.LocalSlots[i].CharacterIndex > 0)
            menuState.LocalSlots[i].CharacterIndex = content.ClampCharacterId(menuState.LocalSlots[i].CharacterIndex);
    }
    if (!string.IsNullOrWhiteSpace(bannerMsg))
        SetBanner(bannerMsg, isInfo: true, seconds: 4.0);
}

var renderState = new RenderWorldState();
var camCtrl = new CameraController();
var hud = new HudRenderer();
var debug = new DebugOverlay();
var bugMarker = new ClientBugMarker();

GameSimulation? localSim = null;
CombatBotDriver? localBotDriver = null;
HostServer? hostServer = null;
GameClient? netClient = null;
LanRoomBrowser? lanBrowser = null;
int hostLocalPlayerId = 0;
int lastRenderRound = -1;
int activeStageNumber = 0;
bool activeStageProgressRecorded = false;

var localInputScratch = new List<InputFrame>(8);
var eventScratch = new List<SimEvent>(64);
var emptyRooms = new List<DiscoveredRoom>();
var fallbackLobby = new LobbyStateSnapshot { RoomName = "Conectando..." };

string[] sandboxWeapons = content.Weapons.Keys.Where(k => !k.Equals("FISTS", StringComparison.OrdinalIgnoreCase)).ToArray();

var clock = Stopwatch.StartNew();
double lastTime = clock.Elapsed.TotalSeconds;
double simAccumulator = 0;
bool shouldExit = false;
AppScreen? lastLoggedScreen = null;
int prevGcGen0 = GC.CollectionCount(0);
double f9FlashTimer = 0;

void SetBanner(string msg, bool isInfo = false, double seconds = 4.0)
{
    menuState.StatusBanner = msg;
    menuState.StatusBannerIsInfo = isInfo;
    menuState.StatusBannerTimer = seconds;
}

void ApplyAudioSettings(float volume, bool muted)
{
    inputMgr.SetAudioSettings(volume, muted, save: true);
    audio.MasterVolume = inputMgr.MasterVolume;
    audio.Muted = inputMgr.Muted;
}

void ApplyVideoSettings(bool fullscreen, int width, int height, int targetFps, bool save = true)
{
    bool currentlyFs = Raylib.IsWindowState(ConfigFlags.BorderlessWindowMode);
    if (fullscreen != currentlyFs)
    {
        Raylib.ToggleBorderlessWindowed();
    }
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
    inputMgr.SetVideoSettings(fullscreen, width, height, targetFps, save);
}

void CleanupSessions()
{
    localSim = null;
    localBotDriver = null;
    hostServer?.Dispose();
    hostServer = null;
    netClient?.Dispose();
    netClient = null;
    lanBrowser?.Dispose();
    lanBrowser = null;
    simAccumulator = 0;
    lastRenderRound = -1;
    activeStageNumber = 0;
    activeStageProgressRecorded = false;
    menuState.IsPaused = false;
    renderState.ClearParticles();
    inputMgr.ResetLatches();
    camCtrl.Reset();
}

void StartLocalMatch(bool sandbox, int? stageNumber = null)
{
    CleanupSessions();
    ulong seed = (ulong)Environment.TickCount64;
    int humanCount = sandbox ? 1 : Math.Clamp(menuState.LocalHumanCount, 1, InputManager.MaxLocalPlayers);

    string mapId;
    if (!sandbox && stageNumber.HasValue)
    {
        var stageDef = StageCampaignCatalog.GetStage(stageNumber.Value);
        activeStageNumber = stageDef.Number;
        activeStageProgressRecorded = false;
        menuState.SelectedStageNumber = stageDef.Number;
        StageProgressStore.Save(stageProgressPath, menuState.ClearedStages, menuState.SelectedStageNumber);

        mapId = StageCampaignCatalog.ResolveMapId(stageDef, content, out _);
        telemetry.ModeLabel = $"stage-{stageDef.Number:00}-{humanCount}p";
        localSim = new GameSimulation(content, mapId, seed: seed, telemetry: telemetry)
        {
            Replay = new ReplayRecorder(),
            AutoManageRounds = true,
            RoundsToWin = 1,
            GiveDefaultStartLoadout = true,
            JumpKickMode = inputMgr.JumpKickMode
        };
        localSim.Rules.BotDifficulty = BotDifficultyPreset.Normal;

        menuState.SyncLocalSlotsWithHumanCount();
        var humanEntries = new List<(int PlayerId, string Name, int CharacterIndex)>(humanCount);
        for (int hi = 0; hi < humanCount; hi++)
        {
            humanEntries.Add((
                PlayerId: hi,
                Name: hi == 0 ? menuState.PlayerName : $"Player {hi + 1}",
                CharacterIndex: menuState.LocalSlots[hi].CharacterIndex));
        }

        var spawns = StageCampaignCatalog.BuildSpawnConfigs(stageDef, humanEntries, content, seed);
        localBotDriver = new CombatBotDriver(seed ^ 0x517CC1B727220A95UL, BotDifficultyPreset.Normal);
        localSim.ConfigurePlayers(spawns, startWithCountdown: true);
        menuState.Screen = AppScreen.LocalMatch;
    }
    else
    {
        if (string.Equals(menuState.SelectedMapId, "random", StringComparison.OrdinalIgnoreCase) && content.Maps.Count > 0)
        {
            var keys = content.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
            mapId = keys[Random.Shared.Next(keys.Length)];
        }
        else
        {
            mapId = content.Maps.ContainsKey(menuState.SelectedMapId) ? menuState.SelectedMapId : content.Maps.Keys.First();
        }

        localSim = new GameSimulation(content, mapId, seed: seed, telemetry: telemetry)
        {
            Replay = new ReplayRecorder(),
            AutoManageRounds = !sandbox,
            RoundsToWin = menuState.RoundsToWin,
            GiveDefaultStartLoadout = !sandbox && menuState.GiveDefaultStartLoadout,
            JumpKickMode = inputMgr.JumpKickMode
        };
        localSim.Rules.BotDifficulty = menuState.BotDifficulty;

        if (sandbox)
        {
            telemetry.ModeLabel = "sandbox";
            int p1c = menuState.LocalSlots[0].CharacterIndex > 0 ? content.ClampCharacterId(menuState.LocalSlots[0].CharacterIndex) : content.ClampCharacterId(menuState.Player1Char);
            int p2c = menuState.LocalSlots[1].CharacterIndex > 0 ? content.ClampCharacterId(menuState.LocalSlots[1].CharacterIndex) : content.ClampCharacterId(menuState.Player2Char);
            localSim.ConfigurePlayers(new[]
            {
                new PlayerSpawnConfig { PlayerId = 0, Name = menuState.PlayerName, CharacterIndex = p1c, Team = 1, SpawnX = 185, SpawnY = 272 },
                new PlayerSpawnConfig { PlayerId = 1, Name = "Dummy", CharacterIndex = p2c, Team = 2, SpawnX = 255, SpawnY = 272 }
            }, startWithCountdown: false);
            localSim.GetPlayer(0)!.GiveWeapon("PISTOL");
            localSim.GetPlayer(0)!.GiveWeapon("SWORD");
            localSim.GetPlayer(0)!.GiveWeapon("GRENADE");
            menuState.Screen = AppScreen.SandboxMatch;
        }
        else
        {
            menuState.SyncLocalSlotsWithHumanCount();
            int[] roster = content.GetSortedCharacterIds();
            var usedRandomChars = new HashSet<int>();
            var spawns = new List<PlayerSpawnConfig>(8);
            int botCounter = 0;

            for (int i = 0; i < menuState.LocalSlots.Length; i++)
            {
                var slot = menuState.LocalSlots[i];
                if (!slot.IsActive) continue;

                int resolvedChar;
                if (slot.CharacterIndex <= 0)
                {
                    int pick = roster[Random.Shared.Next(roster.Length)];
                    for (int attempt = 0; attempt < roster.Length && usedRandomChars.Contains(pick); attempt++)
                        pick = roster[(Array.IndexOf(roster, pick) + 1) % roster.Length];
                    resolvedChar = pick;
                }
                else
                {
                    resolvedChar = content.ClampCharacterId(slot.CharacterIndex);
                }
                usedRandomChars.Add(resolvedChar);

                string fighterName;
                if (!slot.IsBot)
                {
                    fighterName = i == 0 ? menuState.PlayerName : $"Player {i + 1}";
                }
                else
                {
                    botCounter++;
                    fighterName = $"Bot {botCounter}";
                }

                spawns.Add(new PlayerSpawnConfig
                {
                    PlayerId = i,
                    Name = fighterName,
                    CharacterIndex = resolvedChar,
                    Team = Math.Clamp(slot.Team, 0, 4),
                    IsBot = slot.IsBot,
                    BotDifficulty = slot.IsBot ? slot.Difficulty : null
                });
            }

            telemetry.ModeLabel = botCounter > 0 ? $"local-{humanCount}p-{botCounter}bots" : $"local-{humanCount}p";
            if (botCounter > 0)
                localBotDriver = new CombatBotDriver(seed ^ 0x517CC1B727220A95UL, menuState.BotDifficulty);

            localSim.ConfigurePlayers(spawns, startWithCountdown: true);
            menuState.Screen = AppScreen.LocalMatch;
        }
    }

    lastRenderRound = localSim.RoundNumber;
    // Preload all match textures upfront to eliminate mid-match GPU upload frame spikes
    renderer.PreloadMatchAssets(localSim.MapRuntime.Map, allCharacterFrames: true);
    lastTime = clock.Elapsed.TotalSeconds;
}

void StartHostRoom()
{
    CleanupSessions();
    telemetry.ModeLabel = "multiplayer-host";
    string defaultRoom = $"{menuState.PlayerName}'s Room";
    if (string.IsNullOrWhiteSpace(menuState.RoomName)
        || menuState.RoomName == "Sala Superfighters"
        || menuState.RoomName == content.Brand.DefaultRoomName)
        menuState.RoomName = defaultRoom;

    string mapId = content.Maps.ContainsKey(menuState.SelectedMapId) ? menuState.SelectedMapId : content.Maps.Keys.First();
    hostServer = new HostServer(content, telemetry)
    {
        RoomName = menuState.RoomName,
        MapId = mapId,
        RoundsToWin = menuState.RoundsToWin,
        GiveDefaultStartLoadout = menuState.GiveDefaultStartLoadout,
        JumpKickMode = inputMgr.JumpKickMode,
        OnBeforeTick = sim => renderState.CapturePreviousBodies(sim),
        LocalInputProvider = (tick, pid) =>
            menuState.IsPaused
                ? InputButtons.None
                : inputMgr.ConsumePlayer1(tick, pid, allowSinglePlayerFallback: true).Buttons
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
        SetBanner($"Porta {NetConfig.DefaultGamePort} ocupada; sala aberta na porta {hostServer.Port}.", isInfo: true);
    }
    hostLocalPlayerId = hostServer.AddLocalHostPlayer(menuState.PlayerName, menuState.Player1Char, menuState.LocalTeam);
    menuState.Screen = AppScreen.HostLobby;
}

void OpenJoinBrowser()
{
    CleanupSessions();
    menuState.RoomBrowserPage = 0;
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
    lastNetworkSummary = $"CLIENT conectando em {host}:{port}";
    telemetry.Log(0, "network", "client_connect_attempt", TelemetrySeverity.Info,
        data: new Dictionary<string, object?> { ["host"] = host, ["port"] = port, ["player"] = menuState.PlayerName, ["hash"] = content.ContentHash });
    netClient = new GameClient(content, telemetry)
    {
        InputProvider = (tick, pid) =>
            menuState.IsPaused
                ? InputButtons.None
                : inputMgr.ConsumePlayer1(tick, pid, allowSinglePlayerFallback: true).Buttons
    };
    if (!netClient.Connect(host, port, menuState.PlayerName, menuState.Player1Char))
    {
        telemetry.Log(0, "network", "client_connect_failed", TelemetrySeverity.Warn,
            data: new Dictionary<string, object?> { ["host"] = host, ["port"] = port });
        SetBanner($"Falha ao iniciar conexao com {host}:{port}.");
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

    lastPlayerName = menuState.PlayerName;
    lastControlsPreset = inputMgr.ActivePreset.ToString();
    netStatsSampleTimer += dt;
    if (netStatsSampleTimer >= 5.0)
    {
        netStatsSampleTimer = 0;
        if (hostServer != null)
        {
            lastNetworkSummary = $"HOST porta={hostServer.Port} clientes={hostServer.ConnectedClientCount} bots={hostServer.BotCount} snapBytes={hostServer.LastSnapshotByteSize} avgSnapBytes={hostServer.AverageSnapshotByteSize:F1} delta={hostServer.LastSnapshotWasDelta} kfReplies={hostServer.KeyframeRepliesSent} dropBig={hostServer.DroppedOversizedSnapshots} emJogo={hostServer.MatchRunning}";
            telemetry.Log(hostServer.Simulation?.Tick ?? 0, "network", "host_stats_sample", TelemetrySeverity.Info,
                data: new Dictionary<string, object?>
                {
                    ["port"] = hostServer.Port,
                    ["clients"] = hostServer.ConnectedClientCount,
                    ["bots"] = hostServer.BotCount,
                    ["snapBytes"] = hostServer.LastSnapshotByteSize,
                    ["avgSnapBytes"] = Math.Round(hostServer.AverageSnapshotByteSize, 1),
                    ["delta"] = hostServer.LastSnapshotWasDelta,
                    ["reliablePromoted"] = hostServer.ReliablePromotedSnapshots,
                    ["droppedOversized"] = hostServer.DroppedOversizedSnapshots,
                    ["kfReplies"] = hostServer.KeyframeRepliesSent,
                    ["inMatch"] = hostServer.MatchRunning
                });
        }
        else if (netClient != null)
        {
            lastNetworkSummary = $"CLIENT destino={netClient.ConnectedEndpointLabel} estado={netClient.ConnectionState} pingMs={netClient.PingMs} snaps={netClient.SnapshotsReceived} deltas={netClient.DeltaSnapshotsReceived} kfReq={netClient.KeyframesRequested} oooDrop={netClient.OutOfOrderDropped} desyncs={netClient.DesyncCount} spec={netClient.IsSpectating}";
            telemetry.Log(netClient.LatestSnapshot?.Tick ?? 0, "network", "client_stats_sample", TelemetrySeverity.Info,
                playerId: netClient.LocalPlayerId >= 0 ? netClient.LocalPlayerId : null,
                data: new Dictionary<string, object?>
                {
                    ["endpoint"] = netClient.ConnectedEndpointLabel,
                    ["state"] = netClient.ConnectionState.ToString(),
                    ["pingMs"] = netClient.PingMs,
                    ["snaps"] = netClient.SnapshotsReceived,
                    ["deltas"] = netClient.DeltaSnapshotsReceived,
                    ["kfReq"] = netClient.KeyframesRequested,
                    ["oooDrop"] = netClient.OutOfOrderDropped,
                    ["desyncs"] = netClient.DesyncCount,
                    ["spectating"] = netClient.IsSpectating
                });
        }
    }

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
    menuUi.UpdateAnimations(dt, menuState.Screen, menuState.IsPaused);
    if (!inMatch)
    {
        menuDemo.Enabled = inputMgr.EnableMenuDemo;
        menuDemo.Update(dt, renderer);
    }
    else if (menuDemo.IsActive)
    {
        menuDemo.Stop();
    }

    // Hot-plug detection for Xbox / PlayStation / Switch / USB controllers + XInput rumble fade
    string? padToast = inputMgr.PollHotPlug();
    if (padToast != null)
        SetBanner(padToast, isInfo: true, seconds: 3.5);
    haptics.Enabled = inputMgr.Pad.EnableRumble;
    haptics.Intensity = inputMgr.Pad.RumbleIntensity;
    haptics.Update(dt);

    string? studioNotice = null;
    lock (studioSyncLock)
    {
        if (pendingStudioReloadMsg != null)
        {
            studioNotice = pendingStudioReloadMsg;
            pendingStudioReloadMsg = null;
        }
    }
    if (studioNotice != null)
        ReloadCustomCharactersInPlace(studioNotice);

    bool editingText = menuState.EditingName || menuState.EditingRoomName || menuState.EditingIp || customizerState.EditingName ||
                       !string.IsNullOrEmpty(menuState.RemappingGamepadAction) || !string.IsNullOrEmpty(menuState.RemappingKeyboardAction);
    if (!menuState.EditingName && !string.IsNullOrWhiteSpace(menuState.PlayerName))
        inputMgr.SetDefaultPlayerName(menuState.PlayerName, save: true);
    camCtrl.EnableScreenShake = inputMgr.EnableScreenShake;

    MenuNavInput menuNav = (!inMatch || menuState.IsPaused)
        ? inputMgr.PollMenuNavigation(dt, blockTextEditing: editingText)
        : default;

    if (!editingText && Raylib.IsKeyPressed(KeyboardKey.F11))
    {
        ApplyVideoSettings(!inputMgr.Fullscreen, inputMgr.WindowWidth, inputMgr.WindowHeight, inputMgr.TargetFps, save: true);
        SetBanner(inputMgr.Fullscreen ? "Modo: TELA CHEIA (F11)" : $"Modo: JANELA {inputMgr.WindowWidth}x{inputMgr.WindowHeight}", isInfo: true, seconds: 2.0);
    }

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
        if (Raylib.IsKeyPressed(KeyboardKey.F3)) debug.ShowPathGrid = !debug.ShowPathGrid;
        if (Raylib.IsKeyPressed(KeyboardKey.Escape) || inputMgr.IsAnyGamepadPausePressed())
        {
            menuState.IsPaused = !menuState.IsPaused;
            menuState.PauseNavIndex = 0;
            inputMgr.ResetLatches();
            if (menuState.IsPaused) haptics.StopAll();
            audio.PlayGroup(menuState.IsPaused ? "CANCEL" : "ACCEPT");
        }
    }

    // Update active network / simulation state
    if (menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch && localSim != null)
    {
        if (!menuState.IsPaused)
        {
            bool isSandbox = menuState.Screen == AppScreen.SandboxMatch;
            if (isSandbox)
            {
                // Sandbox hotkeys: Tab cycles weapon, B spawns explosive barrel, C spawns crate
                if (Raylib.IsKeyPressed(KeyboardKey.Tab) && sandboxWeapons.Length > 0)
                {
                    menuState.SandboxWeaponIndex = (menuState.SandboxWeaponIndex + 1) % sandboxWeapons.Length;
                    string wid = sandboxWeapons[menuState.SandboxWeaponIndex];
                    localSim.GetPlayer(0)?.GiveWeapon(wid);
                    SetBanner($"Sandbox equipado: {wid}", isInfo: true, seconds: 2.5);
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
            else if (localSim.Phase == RoundPhase.MatchOver)
            {
                if (activeStageNumber > 0 && !activeStageProgressRecorded)
                {
                    activeStageProgressRecorded = true;
                    if (localSim.LastWinnerTeam == 1)
                    {
                        menuState.ClearedStages.Add(activeStageNumber);
                        int nextSelect = Math.Min(StageCampaignCatalog.TotalStages, activeStageNumber + 1);
                        menuState.SelectedStageNumber = nextSelect;
                        StageProgressStore.Save(stageProgressPath, menuState.ClearedStages, nextSelect);
                    }
                }

                if (Raylib.IsKeyPressed(KeyboardKey.Enter) || (inputMgr.ConnectedGamepads.Count > 0 && Raylib.IsGamepadButtonPressed(inputMgr.ConnectedGamepads[0].Index, GamepadButton.RightFaceDown)))
                {
                    if (activeStageNumber > 0)
                    {
                        bool stageWon = localSim.LastWinnerTeam == 1;
                        if (stageWon && activeStageNumber < StageCampaignCatalog.TotalStages)
                        {
                            StartLocalMatch(sandbox: false, stageNumber: activeStageNumber + 1);
                            continue;
                        }
                        if (stageWon && activeStageNumber >= StageCampaignCatalog.TotalStages)
                        {
                            CleanupSessions();
                            menuState.LocalMode = LocalSetupMode.Stage;
                            menuState.Screen = AppScreen.LocalSetup;
                            SetBanner("PARABÉNS! CAMPANHA STAGE MODE 12/12 CONCLUÍDA!", isInfo: true, seconds: 5.5);
                            continue;
                        }
                        StartLocalMatch(sandbox: false, stageNumber: activeStageNumber);
                        continue;
                    }
                    StartLocalMatch(sandbox: false);
                    continue;
                }
            }

            int activeHumans = isSandbox ? 1 : Math.Clamp(menuState.LocalHumanCount, 1, InputManager.MaxLocalPlayers);
            bool singleHuman = isSandbox || activeHumans == 1;
            inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: singleHuman, localHumanCount: activeHumans);

            simAccumulator = Math.Min(simAccumulator + dt, GameSimulation.FixedTickSeconds * 3.0);
            int steps = 0;
            while (simAccumulator >= GameSimulation.FixedTickSeconds && steps < 3)
            {
                double tSim0 = clock.Elapsed.TotalMilliseconds;
                renderState.CapturePreviousBodies(localSim);
                localInputScratch.Clear();

                if (isSandbox)
                {
                    localInputScratch.Add(inputMgr.ConsumePlayer1(localSim.Tick, 0, allowSinglePlayerFallback: true));
                }
                else
                {
                    for (int hi = 0; hi < activeHumans; hi++)
                        localInputScratch.Add(inputMgr.ConsumeLocalPlayer(hi, localSim.Tick, hi, allowP1SinglePlayerFallback: singleHuman && hi == 0));

                    if (localBotDriver != null)
                    {
                        var botFrames = localBotDriver.ComputeInputs(localSim);
                        for (int bi = 0; bi < botFrames.Length; bi++)
                        {
                            var bf = botFrames[bi];
                            var pl = localSim.GetPlayer(bf.PlayerId);
                            if (pl != null && pl.IsBot)
                                localInputScratch.Add(bf);
                        }
                    }
                }

                localSim.Step(localInputScratch);
                renderState.IngestSimEvents(localSim.LastTickEvents);
                haptics.TriggerForSimEvents(localSim.LastTickEvents, inputMgr.ConnectedGamepadMask);
                double tAud0 = clock.Elapsed.TotalMilliseconds;
                simMs += tAud0 - tSim0;
                audio.PlaySimEvents(localSim.LastTickEvents, localSim.Slowmo.Slowmotion);
                audioMs += clock.Elapsed.TotalMilliseconds - tAud0;
                simAccumulator -= GameSimulation.FixedTickSeconds;
                steps++;
            }

            renderState.SyncFromSimulation(localSim, simAccumulator / GameSimulation.FixedTickSeconds);
            if (renderState.RoundNumber != lastRenderRound)
            {
                lastRenderRound = renderState.RoundNumber;
                camCtrl.Reset();
            }
            renderState.UpdateParticles(dt);
        }
        bugMarker.Update(dt);
    }
    else if (menuState.Screen is AppScreen.HostLobby or AppScreen.HostMatch && hostServer != null)
    {
        if (menuState.Screen == AppScreen.HostMatch && hostServer.Simulation != null)
        {
            if (!menuState.IsPaused)
                inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: true);

            double tSim0 = clock.Elapsed.TotalMilliseconds;
            hostServer.Update(dt);

            if (hostServer.Simulation != null)
            {
                eventScratch.Clear();
                hostServer.DrainHostEvents(eventScratch);
                if (eventScratch.Count > 0)
                {
                    renderState.IngestSimEvents(eventScratch);
                    haptics.TriggerForSimEvents(eventScratch, inputMgr.ConnectedGamepadMask);
                    double tAud0 = clock.Elapsed.TotalMilliseconds;
                    simMs += tAud0 - tSim0;
                    audio.PlaySimEvents(eventScratch, hostServer.Simulation.Slowmo.Slowmotion);
                    audioMs += clock.Elapsed.TotalMilliseconds - tAud0;
                }
                else
                {
                    simMs += clock.Elapsed.TotalMilliseconds - tSim0;
                }

                if (!menuState.IsPaused && hostServer.Simulation.Phase == RoundPhase.MatchOver && (Raylib.IsKeyPressed(KeyboardKey.Enter) || menuNav.Confirm))
                {
                    hostServer.JumpKickMode = inputMgr.JumpKickMode;
                    hostServer.StartMatch(startWithCountdown: true);
                    renderState.ClearParticles();
                    camCtrl.Reset();
                    lastRenderRound = hostServer.Simulation?.RoundNumber ?? 1;
                }

                if (hostServer.Simulation != null)
                {
                    renderState.SyncFromSimulation(hostServer.Simulation, hostServer.TickAlpha);
                    if (renderState.RoundNumber != lastRenderRound)
                    {
                        lastRenderRound = renderState.RoundNumber;
                        camCtrl.Reset();
                    }
                }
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
        if (menuState.Screen == AppScreen.ClientMatch && !menuState.IsPaused)
            inputMgr.PollRenderFrame(now, allowP1SinglePlayerFallback: true);

        double tSim0 = clock.Elapsed.TotalMilliseconds;
        netClient.Update(dt, now);
        simMs += clock.Elapsed.TotalMilliseconds - tSim0;

        string? notice = netClient.ConsumeNotice();
        while (notice != null)
        {
            SetBanner(notice, isInfo: true, seconds: 4.5);
            notice = netClient.ConsumeNotice();
        }

        if (netClient.ConnectionState is ClientConnectionState.Rejected or ClientConnectionState.Disconnected)
        {
            string reason = string.IsNullOrEmpty(netClient.RejectOrDisconnectReason) ? "Desconectado do servidor." : netClient.RejectOrDisconnectReason;
            lastNetworkSummary = $"CLIENT encerrado ({netClient.ConnectionState}): {reason} | snaps={netClient.SnapshotsReceived} oooDrop={netClient.OutOfOrderDropped} desyncs={netClient.DesyncCount}";
            telemetry.Log(netClient.LatestSnapshot?.Tick ?? 0, "network", "client_session_closed", TelemetrySeverity.Warn,
                data: new Dictionary<string, object?>
                {
                    ["endpoint"] = netClient.ConnectedEndpointLabel,
                    ["state"] = netClient.ConnectionState.ToString(),
                    ["reason"] = reason,
                    ["snaps"] = netClient.SnapshotsReceived,
                    ["oooDrop"] = netClient.OutOfOrderDropped,
                    ["desyncs"] = netClient.DesyncCount
                });
            SetBanner(reason);
            CleanupSessions();
            menuState.Screen = AppScreen.MainMenu;
            continue;
        }
        else if (netClient.ConnectionState == ClientConnectionState.InMatch && menuState.Screen == AppScreen.ClientLobby)
        {
            menuState.IsPaused = false;
            lastRenderRound = -1;
            renderState.ClearParticles();
            camCtrl.Reset();
            var preloadMap = content.Maps.TryGetValue(netClient.MapId, out var pmd) ? pmd : content.Maps.Values.First();
            renderer.PreloadMatchAssets(preloadMap, allCharacterFrames: true);
            lastTime = clock.Elapsed.TotalSeconds;
            menuState.Screen = AppScreen.ClientMatch;
        }
        else if (netClient.ConnectionState == ClientConnectionState.InLobby && menuState.Screen == AppScreen.ClientMatch)
        {
            menuState.IsPaused = false;
            renderState.ClearParticles();
            menuState.Screen = AppScreen.ClientLobby;
            SetBanner("Host retornou ao lobby.", isInfo: true, seconds: 3.0);
        }

        if (menuState.Screen == AppScreen.ClientMatch && netClient.LatestSnapshot != null)
        {
            eventScratch.Clear();
            netClient.DrainPendingEvents(eventScratch);
            if (eventScratch.Count > 0)
            {
                telemetry.RecordRemoteSimEvents(eventScratch);
                renderState.IngestSimEvents(eventScratch);
                haptics.TriggerForSimEvents(eventScratch, inputMgr.ConnectedGamepadMask);
                double tAud0 = clock.Elapsed.TotalMilliseconds;
                audio.PlaySimEvents(eventScratch, netClient.LatestSnapshot.Slowmo);
                audioMs += clock.Elapsed.TotalMilliseconds - tAud0;
            }
            var mapDef = content.Maps.TryGetValue(netClient.MapId, out var md) ? md : content.Maps.Values.First();
            renderState.SyncFromSnapshot(mapDef, netClient.PreviousSnapshot, netClient.LatestSnapshot, netClient.InterpolationAlpha, content);
            if (renderState.RoundNumber != lastRenderRound)
            {
                lastRenderRound = renderState.RoundNumber;
                camCtrl.Reset();
            }
            renderState.UpdateParticles(dt);
            bugMarker.Update(dt);
        }
    }

    // === RENDER ===
    Action? pendingPostFrameAction = null;
    double tRenderStart = clock.Elapsed.TotalMilliseconds;
    Raylib.BeginDrawing();

    Action toggleMuteAction = () => ApplyAudioSettings(inputMgr.MasterVolume, !inputMgr.Muted);
    if (!inMatch)
    {
        bool isMainMenu = menuState.Screen == AppScreen.MainMenu;
        int railW = isMainMenu ? menuUi.ComputeMainRailWidth(sw) : 0;
        menuDemo.Draw(renderer, sw, sh, now, MenuSystem.HeaderHeight, railW, heavyDim: !isMainMenu);
    }

    switch (menuState.Screen)
    {
        case AppScreen.MainMenu:
            menuUi.DrawMainMenu(menuState, sw, sh,
                onLocal: () => menuState.Screen = AppScreen.LocalSetup,
                onSandbox: () => pendingPostFrameAction = () => StartLocalMatch(sandbox: true),
                onHost: StartHostRoom,
                onJoin: OpenJoinBrowser,
                onControls: () => menuState.Screen = AppScreen.ControlsAndMods,
                onExit: () => shouldExit = true,
                nav: menuNav,
                connectedGamepads: inputMgr.ConnectedGamepads.Count,
                activeBrand: inputMgr.LastActiveBrand,
                showFocus: inputMgr.LastInputWasGamepad || menuNav.Up || menuNav.Down,
                hasLiveBackdrop: true,
                demoMapLabel: menuDemo.IsActive ? menuDemo.CurrentMapDisplayName : null,
                demoModeLabel: menuDemo.IsActive ? menuDemo.CurrentMatchSummary : null,
                onNextDemoArena: menuDemo.Enabled ? () => menuDemo.NextArena(renderer) : null,
                muted: inputMgr.Muted,
                onToggleMute: toggleMuteAction,
                onCustomizer: () =>
                {
                    cachedCustomMods = CharacterModWriter.ListCustomCharacters(paths.ModsDir);
                    if (customizerState.EditingModFolder == null)
                        customizerState.CharacterId = content.AllocateNextCustomCharacterId();
                    menuState.Screen = AppScreen.CharacterCustomizer;
                });
            break;

        case AppScreen.CharacterCustomizer:
            menuUi.DrawCharacterCustomizer(menuState, customizerState, sw, sh,
                onSave: (draftDef, existingFolder) =>
                {
                    try
                    {
                        // Preserve any existing .svg pose overlays when updating colors/mix inside the in-game customizer!
                        Dictionary<string, string>? keepSvgs = null;
                        if (!string.IsNullOrWhiteSpace(existingFolder))
                            keepSvgs = cachedCustomMods.FirstOrDefault(m => m.ModFolderName == existingFolder)?.PoseSvgs;

                        var saved = CharacterModWriter.SaveCustomCharacter(paths.ModsDir, draftDef, keepSvgs, existingFolder);
                        customizerState.EditingModFolder = saved.ModFolderName;
                        customizerState.CharacterId = saved.Character.Id;
                        ReloadCustomCharactersInPlace(
                            $"Lutador '{saved.Character.Name}' (#{saved.Character.Id}) salvo em mods/{saved.ModFolderName}/ (0 PNGs)!",
                            selectAsPlayer1Id: saved.Character.Id);
                    }
                    catch (Exception ex)
                    {
                        SetBanner($"Erro ao salvar lutador: {ex.Message}", isInfo: false, seconds: 4.0);
                    }
                },
                onOpenWebStudio: () =>
                {
                    studioServer ??= new CharacterStudioServer(paths, content, msg =>
                    {
                        lock (studioSyncLock) { pendingStudioReloadMsg = msg; }
                    });
                    if (studioServer.Start(5179))
                    {
                        studioServer.OpenInBrowser();
                        SetBanner($"Character Studio .SVG aberto em {studioServer.Url}", isInfo: true, seconds: 4.5);
                    }
                    else
                    {
                        SetBanner("Não foi possível abrir porta local do Character Studio.", isInfo: false, seconds: 4.0);
                    }
                },
                onReloadMods: () => ReloadCustomCharactersInPlace($"Mods recarregados ({content.Characters.Count} lutadores no elenco)."),
                onBack: () => { customizerState.EditingName = false; menuState.Screen = AppScreen.MainMenu; },
                onDeleteExisting: folder =>
                {
                    if (CharacterModWriter.DeleteCustomCharacterMod(paths.ModsDir, folder))
                        ReloadCustomCharactersInPlace($"Lutador removido: mods/{folder}/");
                },
                existingMods: cachedCustomMods,
                activeStudioUrl: studioServer is { IsRunning: true } ? studioServer.Url : null,
                nav: menuNav,
                connectedGamepads: inputMgr.ConnectedGamepads.Count,
                activeBrand: inputMgr.LastActiveBrand,
                hasLiveBackdrop: true,
                muted: inputMgr.Muted,
                onToggleMute: toggleMuteAction);
            break;

        case AppScreen.LocalSetup:
            menuUi.DrawLocalSetup(menuState, sw, sh,
                classicFlashControls: inputMgr.ActivePreset == ControlPreset.ClassicFlash,
                onStartLocal: () => pendingPostFrameAction = () => StartLocalMatch(sandbox: false),
                onBack: () => menuState.Screen = AppScreen.MainMenu,
                nav: menuNav,
                getMapPreview: mid => content.Maps.TryGetValue(mid, out var md) ? renderer.GetOrLoadMapPreview(md) : null,
                inputMgr: inputMgr,
                hasLiveBackdrop: true,
                muted: inputMgr.Muted,
                onToggleMute: toggleMuteAction,
                onStartStage: stageNum => pendingPostFrameAction = () => StartLocalMatch(sandbox: false, stageNumber: stageNum));
            break;

        case AppScreen.JoinBrowser:
            menuUi.DrawJoinBrowser(menuState, sw, sh,
                lanBrowser?.GetActiveRooms() ?? emptyRooms,
                onConnect: ConnectToServer,
                onBack: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; },
                onError: msg => SetBanner(msg, isInfo: false),
                nav: menuNav,
                showFocus: inputMgr.LastInputWasGamepad || menuNav.Up || menuNav.Down,
                hasLiveBackdrop: true,
                connectedGamepads: inputMgr.ConnectedGamepads.Count,
                activeBrand: inputMgr.LastActiveBrand,
                muted: inputMgr.Muted,
                onToggleMute: toggleMuteAction);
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
                    onStartMatch: () =>
                    {
                        if (hostServer.TotalPlayerCount < 2)
                        {
                            SetBanner("Adicione pelo menos 1 amigo ou clique em [+ BOT] para iniciar!", isInfo: false, seconds: 3.5);
                            return;
                        }
                        pendingPostFrameAction = () =>
                        {
                            hostServer.JumpKickMode = inputMgr.JumpKickMode;
                            hostServer.StartMatch(startWithCountdown: true);
                            renderState.ClearParticles();
                            if (hostServer.Simulation != null)
                            {
                                renderer.PreloadMatchAssets(hostServer.Simulation.MapRuntime.Map, allCharacterFrames: true);
                                lastRenderRound = hostServer.Simulation.RoundNumber;
                            }
                            lastTime = clock.Elapsed.TotalSeconds;
                            camCtrl.Reset();
                            menuState.IsPaused = false;
                            menuState.Screen = AppScreen.HostMatch;
                        };
                    },
                    onLeave: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; },
                    onChangeRoomName: name =>
                    {
                        hostServer.RoomName = name;
                        hostServer.BroadcastLobby();
                    },
                    onChangeMap: mapId =>
                    {
                        menuState.SelectedMapId = mapId;
                        hostServer.MapId = mapId;
                        hostServer.BroadcastLobby();
                    },
                    onAddBot: () =>
                    {
                        if (hostServer.AddBot() < 0)
                            SetBanner("Sala cheia (maximo 8 lutadores).", isInfo: false);
                    },
                    onRemoveBot: () => hostServer.RemoveLastBot(),
                    onCopyIp: copied => SetBanner($"IP copiado: {copied}", isInfo: true, seconds: 3.0),
                    onToggleStartLoadout: enabled =>
                    {
                        menuState.GiveDefaultStartLoadout = enabled;
                        hostServer.GiveDefaultStartLoadout = enabled;
                        hostServer.BroadcastLobby();
                        SetBanner(enabled ? "Equip. inicial: Pistola + 3 Granadas" : "Equip. inicial: Sem Armas", isInfo: true, seconds: 2.5);
                    },
                    onChangeBotDifficulty: diff =>
                    {
                        menuState.BotDifficulty = diff;
                        hostServer.BotDifficulty = diff;
                        hostServer.BroadcastLobby();
                        SetBanner($"Dificuldade dos Bots: {diff.ToDisplayLabel()}", isInfo: true, seconds: 2.5);
                    },
                    nav: menuNav,
                    hasLiveBackdrop: true,
                    connectedGamepads: inputMgr.ConnectedGamepads.Count,
                    activeBrand: inputMgr.LastActiveBrand,
                    muted: inputMgr.Muted,
                    onToggleMute: toggleMuteAction,
                    onUpdateBotSlot: (pid, charIdx, team, diff) =>
                    {
                        hostServer.UpdateBotSlot(pid, charIdx, team, diff);
                    },
                    onRemoveBotById: pid => hostServer.RemoveBot(pid));
            }
            break;

        case AppScreen.ClientLobby:
            if (netClient != null)
            {
                bool connecting = netClient.ConnectionState == ClientConnectionState.Connecting;
                var lobby = netClient.Lobby ?? fallbackLobby;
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
                    onLeave: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; },
                    nav: menuNav,
                    isConnecting: connecting,
                    connectingEndpoint: netClient.ConnectedEndpointLabel,
                    connectingElapsedSec: netClient.ConnectingElapsedSeconds,
                    hasLiveBackdrop: true,
                    connectedGamepads: inputMgr.ConnectedGamepads.Count,
                    activeBrand: inputMgr.LastActiveBrand,
                    muted: inputMgr.Muted,
                    onToggleMute: toggleMuteAction);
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
                        : "Controles: MODERNO WASD (WASD + F/G/H)", isInfo: true);
                },
                inputMgr.JumpKickMode,
                mode =>
                {
                    inputMgr.SetJumpKickMode(mode, save: true);
                    SetBanner(mode == JumpKickMode.RemakeEnhanced
                        ? "Voadora: REMAKE (com recuo apos acerto)"
                        : "Voadora: FLASH CLASSICO (sem recuo)", isInfo: true);
                },
                () => menuState.Screen = AppScreen.MainMenu,
                masterVolume: inputMgr.MasterVolume,
                muted: inputMgr.Muted,
                onChangeAudio: ApplyAudioSettings,
                inputMgr: inputMgr,
                onTestRumble: () =>
                {
                    if (inputMgr.ConnectedGamepads.Count == 0)
                        SetBanner("Conecte um controle Xbox/XInput para testar a vibração!", isInfo: false, seconds: 2.5);
                    else
                    {
                        haptics.Enabled = true;
                        haptics.Trigger(inputMgr.ConnectedGamepads[0].Index, 0.7f, 0.6f, 0.28);
                        SetBanner("Pulso de vibração enviado ao Controle #1!", isInfo: true, seconds: 2.0);
                    }
                },
                nav: menuNav,
                hasLiveBackdrop: true,
                enableMenuDemo: inputMgr.EnableMenuDemo,
                onToggleMenuDemo: on =>
                {
                    inputMgr.SetEnableMenuDemo(on, save: true);
                    menuDemo.Enabled = on;
                    if (on)
                        menuDemo.NextArena(renderer);
                    else
                        menuDemo.Stop();
                    SetBanner(on ? "Demo ao vivo no menu: ATIVADA" : "Demo ao vivo no menu: DESATIVADA", isInfo: true, seconds: 2.5);
                },
                onApplyVideo: (fs, vw, vh, fps) =>
                {
                    ApplyVideoSettings(fs, vw, vh, fps, save: true);
                    string fpsTxt = fps == 0 ? "LIVRE" : $"{fps} FPS";
                    SetBanner(fs ? $"Vídeo: TELA CHEIA • {fpsTxt}" : $"Vídeo: {vw}x{vh} • {fpsTxt}", isInfo: true, seconds: 2.5);
                },
                onResetAllSettings: () =>
                {
                    inputMgr.ResetAllSettingsToDefaults(save: true);
                    ApplyAudioSettings(inputMgr.MasterVolume, inputMgr.Muted);
                    ApplyVideoSettings(inputMgr.Fullscreen, inputMgr.WindowWidth, inputMgr.WindowHeight, inputMgr.TargetFps, save: false);
                    menuDemo.Enabled = inputMgr.EnableMenuDemo;
                    if (menuDemo.Enabled) menuDemo.NextArena(renderer);
                    SetBanner("Todas as configurações e controles restaurados ao padrão!", isInfo: true, seconds: 3.0);
                });
            break;

        case AppScreen.LocalMatch:
        case AppScreen.SandboxMatch:
        case AppScreen.HostMatch:
        case AppScreen.ClientMatch:
        {
            Raylib.ClearBackground(new Color(18, 20, 26, 255));
            var cam = camCtrl.ComputeCamera(renderState, sw, sh, menuState.IsPaused && menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch ? 0 : dt);
            Raylib.BeginMode2D(cam);
            renderer.DrawWorld(renderState, now);
            hud.DrawWorldBars(renderState);
            if (debug.ShowPathGrid)
                debug.DrawPathGridOverlay(renderState);
            if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
                debug.DrawWorldOverlay(renderState);
            Raylib.EndMode2D();
            double tWorldDone = clock.Elapsed.TotalMilliseconds;
            renderMs = tWorldDone - tRenderStart;

            string netTag = menuState.Screen switch
            {
                AppScreen.SandboxMatch => "SANDBOX (TAB: Arma | B: Barril | C: Caixa)",
                AppScreen.HostMatch => $"HOST :{hostServer?.Port} ({hostServer?.ConnectedClientCount ?? 0}cli/{hostServer?.BotCount ?? 0}bot)",
                AppScreen.ClientMatch => netClient?.IsSpectating == true ? "ESPECTADOR" : "ONLINE",
                _ => activeStageNumber > 0
                    ? (activeStageNumber == StageCampaignCatalog.TotalStages ? "BOSS 12/12 - FUNNYMAN" : $"STAGE {activeStageNumber:00}/12")
                    : (localBotDriver != null ? "LOCAL VS + BOTS" : "LOCAL VS")
            };
            double ping = menuState.Screen == AppScreen.ClientMatch ? (netClient?.PingMs ?? 0) : 0;
            bool canRematch = menuState.Screen != AppScreen.ClientMatch;
            bool isSpec = menuState.Screen == AppScreen.ClientMatch && (netClient?.IsSpectating ?? false);
            string? noticeTxt = menuState.StatusBannerTimer > 0 ? menuState.StatusBanner : null;

            string? stageOverHeader = null;
            string? stageOverHint = null;
            if (menuState.Screen == AppScreen.LocalMatch && activeStageNumber > 0 && renderState.Phase == RoundPhase.MatchOver)
            {
                bool stageWon = renderState.LastWinnerTeam == 1;
                if (stageWon)
                {
                    stageOverHeader = activeStageNumber >= StageCampaignCatalog.TotalStages
                        ? "CAMPANHA 12/12 CONCLUÍDA! (BOSS DERROTADO)"
                        : $"FASE {activeStageNumber:00}/12 CONCLUÍDA!";
                    stageOverHint = activeStageNumber >= StageCampaignCatalog.TotalStages
                        ? "ENTER: Voltar ao Seletor de Fases  |  ESC: Pausa / Menu"
                        : $"ENTER: Avançar para Fase {activeStageNumber + 1:00}/12  |  ESC: Pausa / Menu";
                }
                else
                {
                    stageOverHeader = $"DERROTA NA FASE {activeStageNumber:00}/12";
                    stageOverHint = "ENTER: Tentar Fase Novamente  |  ESC: Pausa / Menu";
                }
            }

            string? padPrompt = inputMgr.LastInputWasGamepad && inputMgr.ConnectedGamepads.Count > 0
                ? GamepadMath.BuildHudPrompt(inputMgr.LastActiveBrand, inputMgr.Pad.Preset)
                : null;
            hud.DrawScreenHud(renderState, sw, sh, bugMarker, netTag, ping,
                classicFlashControls: inputMgr.ActivePreset == ControlPreset.ClassicFlash,
                canRematch: canRematch,
                isSpectating: isSpec,
                noticeBanner: noticeTxt,
                gamepadFooterPrompt: padPrompt,
                customMatchOverHeader: stageOverHeader,
                customMatchOverHint: stageOverHint);

            if (debug.Enabled || bugMarker.ForceDebugOverlayForCapture)
            {
                var wd = menuState.Screen == AppScreen.HostMatch ? hostServer?.Simulation?.Watchdog : localSim?.Watchdog;
                debug.DrawScreenPanel(renderState, sw, frameMs, ping, wd, telemetry);
            }

            if (menuState.IsPaused)
            {
                Action? midAction = menuState.Screen switch
                {
                    AppScreen.HostMatch => () =>
                    {
                        menuState.IsPaused = false;
                        hostServer?.ReturnToLobby();
                        renderState.ClearParticles();
                        menuState.Screen = AppScreen.HostLobby;
                    },
                    AppScreen.LocalMatch => () => pendingPostFrameAction = () => StartLocalMatch(sandbox: false, stageNumber: activeStageNumber > 0 ? activeStageNumber : null),
                    AppScreen.SandboxMatch => () => pendingPostFrameAction = () => StartLocalMatch(sandbox: true),
                    _ => null
                };

                menuUi.DrawPauseOverlay(
                    sw, sh, menuState.Screen,
                    inputMgr.MasterVolume, inputMgr.Muted,
                    inputMgr.ActivePreset, inputMgr.JumpKickMode,
                    onResume: () => { menuState.IsPaused = false; inputMgr.ResetLatches(); },
                    onChangeAudio: ApplyAudioSettings,
                    onTogglePreset: () =>
                    {
                        var next = inputMgr.ActivePreset == ControlPreset.ClassicFlash ? ControlPreset.ModernWasd : ControlPreset.ClassicFlash;
                        inputMgr.ApplyPreset(next, save: true);
                    },
                    onToggleJumpKick: () =>
                    {
                        var next = inputMgr.JumpKickMode == JumpKickMode.RemakeEnhanced ? JumpKickMode.ClassicFlash : JumpKickMode.RemakeEnhanced;
                        inputMgr.SetJumpKickMode(next, save: true);
                        if (localSim != null) localSim.JumpKickMode = next;
                        if (hostServer != null)
                        {
                            hostServer.JumpKickMode = next;
                            if (hostServer.Simulation != null) hostServer.Simulation.JumpKickMode = next;
                        }
                    },
                    onRestartOrLobby: midAction,
                    onExitToMenu: () => { CleanupSessions(); menuState.Screen = AppScreen.MainMenu; },
                    navState: menuState,
                    nav: menuNav,
                    showFocus: inputMgr.LastInputWasGamepad,
                    isFullscreen: inputMgr.Fullscreen,
                    onToggleFullscreen: () => ApplyVideoSettings(!inputMgr.Fullscreen, inputMgr.WindowWidth, inputMgr.WindowHeight, inputMgr.TargetFps, save: true));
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
        int wy = inMatch ? hud.GetTopBarHeight(renderState.Players.Count) + 2 : 4;
        Raylib.DrawRectangle(4, wy, wmW + 10, 18, new Color(10, 14, 20, 220));
        Raylib.DrawRectangleLines(4, wy, wmW + 10, 18, new Color(0, 255, 136, 255));
        Raylib.DrawText(wm, 9, wy + 3, 12, new Color(0, 255, 136, 255));
    }
    else if (inputMgr.ShowFpsCounter)
    {
        string fpsTag = $"{Raylib.GetFPS():D2} FPS";
        int fw = UiText.Measure(fpsTag, 11) + 12;
        int fx = sw - fw - 8;
        int fy = inMatch ? hud.GetTopBarHeight(renderState.Players.Count) + 4 : MenuSystem.HeaderHeight + 6;
        Raylib.DrawRectangle(fx, fy, fw, 18, new Color(8, 10, 14, 205));
        Raylib.DrawRectangleLines(fx, fy, fw, 18, new Color(78, 86, 100, 200));
        UiText.Draw(fpsTag, fx + 6, fy + 3, 11, new Color(54, 201, 100, 255));
    }

    bugMarker.CapturePendingScreenshotBeforeEndDrawing();
    videoRecorder?.CaptureFrameBeforeEndDrawing(clock.Elapsed.TotalSeconds);

    double tPresent0 = clock.Elapsed.TotalMilliseconds;
    Raylib.EndDrawing();
    presentMs = clock.Elapsed.TotalMilliseconds - tPresent0;

    int gcNow = GC.CollectionCount(0);
    int gcDelta = gcNow - prevGcGen0;
    prevGcGen0 = gcNow;
    bool winPaused = Raylib.IsWindowMinimized() || (Raylib.IsWindowHidden());
    telemetry.RecordFrameProfile(renderState.Tick, frameMs, simMs, renderMs, uiMs, presentMs, audioMs, gcDelta, isWindowPaused: winPaused);

    // Run heavy asset preloading / match transitions outside BeginDrawing..EndDrawing so frame profiling stays clean
    if (pendingPostFrameAction != null)
    {
        pendingPostFrameAction();
        lastTime = clock.Elapsed.TotalSeconds;
    }
}

if (hostServer != null)
{
    lastNetworkSummary = $"HOST porta={hostServer.Port} clientes={hostServer.ConnectedClientCount} bots={hostServer.BotCount} snapBytes={hostServer.LastSnapshotByteSize} emJogo={hostServer.MatchRunning}";
}
else if (netClient != null)
{
    lastNetworkSummary = $"CLIENT destino={netClient.ConnectedEndpointLabel} estado={netClient.ConnectionState} pingMs={netClient.PingMs} snaps={netClient.SnapshotsReceived} oooDrop={netClient.OutOfOrderDropped} desyncs={netClient.DesyncCount}";
}

CleanupSessions();
studioServer?.Dispose();
videoRecorder?.Dispose();
FinalizeSessionTelemetry(includeVideoManifest: true);
UiText.Unload();
Raylib.CloseWindow();
return 0;
