using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Client.Studio;
using Superfighters.Client.UI;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Net;

namespace Superfighters.Client.App;

public sealed partial class GameHost
{
    private void StartLocalMatch(bool sandbox, int? stageNumber = null)
    {
        CleanupSessions();
        ulong seed = (ulong)Environment.TickCount64;
        int humanCount = sandbox ? 1 : Math.Clamp(_menuState.LocalHumanCount, 1, InputManager.MaxLocalPlayers);

        if (!sandbox && stageNumber.HasValue)
        {
            var stageDef = StageCampaignCatalog.GetStage(stageNumber.Value);
            _activeStageNumber = stageDef.Number;
            _activeStageProgressRecorded = false;
            _menuState.SelectedStageNumber = stageDef.Number;
            _saveGame.LastSelectedStage = stageDef.Number;
            SaveGameManager.Save(_saveGamePath, _saveGame);

            string mapId = StageCampaignCatalog.ResolveMapId(stageDef, _content, out _);
            Telemetry.ModeLabel = $"stage-{stageDef.Number:00}-{humanCount}p";
            _localSim = new GameSimulation(_content, mapId, seed: seed, telemetry: Telemetry)
            {
                Replay = new ReplayRecorder(),
                AutoManageRounds = true,
                RoundsToWin = 1,
                GiveDefaultStartLoadout = true,
                JumpKickMode = _inputMgr.JumpKickMode
            };
            _localSim.Rules.BotDifficulty = BotDifficultyPreset.Normal;

            _menuState.SyncLocalSlotsWithHumanCount();
            var humanEntries = new List<(int PlayerId, string Name, int CharacterIndex)>(humanCount);
            for (int hi = 0; hi < humanCount; hi++)
            {
                humanEntries.Add((
                    PlayerId: hi,
                    Name: hi == 0 ? _menuState.PlayerName : $"Player {hi + 1}",
                    CharacterIndex: _menuState.LocalSlots[hi].CharacterIndex));
            }

            var spawns = StageCampaignCatalog.BuildSpawnConfigs(stageDef, humanEntries, _content, seed);
            _localBotDriver = new CombatBotDriver(seed ^ 0x517CC1B727220A95UL, BotDifficultyPreset.Normal);
            _localSim.ConfigurePlayers(spawns, startWithCountdown: true);
            _menuState.Screen = AppScreen.LocalMatch;
        }
        else
        {
            string mapId;
            if (string.Equals(_menuState.SelectedMapId, "random", StringComparison.OrdinalIgnoreCase) && _content.Maps.Count > 0)
            {
                var keys = _content.Maps.Keys
                    .Where(k => !k.Equals("tutorial", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                mapId = keys.Length > 0 ? keys[Random.Shared.Next(keys.Length)] : "storage";
            }
            else
            {
                mapId = _content.Maps.ContainsKey(_menuState.SelectedMapId) ? _menuState.SelectedMapId : _content.Maps.Keys.First();
            }

            _localSim = new GameSimulation(_content, mapId, seed: seed, telemetry: Telemetry)
            {
                Replay = new ReplayRecorder(),
                AutoManageRounds = !sandbox,
                RoundsToWin = _menuState.RoundsToWin,
                GiveDefaultStartLoadout = !sandbox && _menuState.GiveDefaultStartLoadout,
                JumpKickMode = _inputMgr.JumpKickMode
            };
            _localSim.Rules.BotDifficulty = _menuState.BotDifficulty;

            if (sandbox)
            {
                Telemetry.ModeLabel = "sandbox";
                int p1c = _menuState.LocalSlots[0].CharacterIndex > 0 ? _content.ClampCharacterId(_menuState.LocalSlots[0].CharacterIndex) : _content.ClampCharacterId(_menuState.Player1Char);
                int p2c = _menuState.LocalSlots[1].CharacterIndex > 0 ? _content.ClampCharacterId(_menuState.LocalSlots[1].CharacterIndex) : _content.ClampCharacterId(_menuState.Player2Char);
                _localSim.ConfigurePlayers(new[]
                {
                    new PlayerSpawnConfig { PlayerId = 0, Name = _menuState.PlayerName, CharacterIndex = p1c, Team = 1, SpawnX = 185, SpawnY = 272 },
                    new PlayerSpawnConfig { PlayerId = 1, Name = "Dummy", CharacterIndex = p2c, Team = 2, SpawnX = 255, SpawnY = 272 }
                }, startWithCountdown: false);
                _localSim.GetPlayer(0)!.GiveWeapon("PISTOL");
                _localSim.GetPlayer(0)!.GiveWeapon("SWORD");
                _localSim.GetPlayer(0)!.GiveWeapon("GRENADE");
                _menuState.Screen = AppScreen.SandboxMatch;
            }
            else
            {
                _menuState.SyncLocalSlotsWithHumanCount();
                int[] roster = _content.GetSortedCharacterIds();
                var usedRandomChars = new HashSet<int>();
                var spawns = new List<PlayerSpawnConfig>(8);
                int botCounter = 0;

                for (int i = 0; i < _menuState.LocalSlots.Length; i++)
                {
                    var slot = _menuState.LocalSlots[i];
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
                        resolvedChar = _content.ClampCharacterId(slot.CharacterIndex);
                    }
                    usedRandomChars.Add(resolvedChar);

                    string fighterName = !slot.IsBot
                        ? (i == 0 ? _menuState.PlayerName : $"Player {i + 1}")
                        : $"Bot {++botCounter}";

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

                Telemetry.ModeLabel = botCounter > 0 ? $"local-{humanCount}p-{botCounter}bots" : $"local-{humanCount}p";
                if (botCounter > 0)
                    _localBotDriver = new CombatBotDriver(seed ^ 0x517CC1B727220A95UL, _menuState.BotDifficulty);

                _localSim.ConfigurePlayers(spawns, startWithCountdown: true);
                _menuState.Screen = AppScreen.LocalMatch;
            }
        }

        _lastRenderRound = _localSim.RoundNumber;
        _renderer.PreloadMatchAssets(_localSim.MapRuntime.Map, allCharacterFrames: true);
        _lastTime = _clock.Elapsed.TotalSeconds;
    }

    private void StartSurvivalMatch()
    {
        CleanupSessions();
        ulong seed = (ulong)Environment.TickCount64;
        int humanCount = Math.Clamp(_menuState.LocalHumanCount, 1, 2);
        string mapId = _content.Maps.ContainsKey("survival01") ? "survival01" : "storage";

        _activeSurvivalMode = true;
        _activeSurvivalNewRecord = false;
        _activeMatchResultRecorded = false;
        Telemetry.ModeLabel = $"survival-{humanCount}p";

        var survivalCtrl = new SurvivalModeController(humanCount);
        _localSim = new GameSimulation(_content, mapId, seed: seed, telemetry: Telemetry)
        {
            Replay = new ReplayRecorder(),
            AutoManageRounds = false,
            RoundsToWin = 1,
            GiveDefaultStartLoadout = true,
            JumpKickMode = _inputMgr.JumpKickMode,
            SurvivalMode = survivalCtrl
        };
        _localSim.Rules.BotDifficulty = BotDifficultyPreset.Normal;

        _menuState.SyncLocalSlotsWithHumanCount();
        int[] roster = _content.GetSortedCharacterIds();
        var spawns = new List<PlayerSpawnConfig>(humanCount);
        for (int hi = 0; hi < humanCount; hi++)
        {
            int c = _menuState.LocalSlots[hi].CharacterIndex;
            int resolved = c <= 0 && roster.Length > 0 ? roster[Random.Shared.Next(roster.Length)] : _content.ClampCharacterId(c);
            spawns.Add(new PlayerSpawnConfig
            {
                PlayerId = hi,
                Name = hi == 0 ? _menuState.PlayerName : $"Player {hi + 1}",
                CharacterIndex = resolved,
                Team = 1,
                IsBot = false
            });
        }

        _localBotDriver = new CombatBotDriver(seed ^ 0x517CC1B727220A95UL, BotDifficultyPreset.Normal);
        _localSim.ConfigurePlayers(spawns, startWithCountdown: true);
        _menuState.Screen = AppScreen.LocalMatch;
        _lastRenderRound = _localSim.RoundNumber;
        _renderer.PreloadMatchAssets(_localSim.MapRuntime.Map, allCharacterFrames: true);
        _lastTime = _clock.Elapsed.TotalSeconds;
    }

    private void StartTutorialMatch()
    {
        CleanupSessions();
        ulong seed = (ulong)Environment.TickCount64;
        string mapId = _content.Maps.ContainsKey("tutorial") ? "tutorial" : "storage";

        _activeTutorialMode = true;
        _activeMatchResultRecorded = false;
        Telemetry.ModeLabel = "tutorial";

        var tutCtrl = new TutorialModeController();
        _localSim = new GameSimulation(_content, mapId, seed: seed, telemetry: Telemetry)
        {
            Replay = new ReplayRecorder(),
            AutoManageRounds = false,
            RoundsToWin = 1,
            GiveDefaultStartLoadout = false,
            JumpKickMode = _inputMgr.JumpKickMode,
            TutorialMode = tutCtrl
        };

        int p1c = _menuState.LocalSlots[0].CharacterIndex > 0
            ? _content.ClampCharacterId(_menuState.LocalSlots[0].CharacterIndex)
            : _content.ClampCharacterId(_menuState.Player1Char);
        _localSim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig
            {
                PlayerId = 0,
                Name = _menuState.PlayerName,
                CharacterIndex = p1c,
                Team = 1,
                IsBot = false
            }
        }, startWithCountdown: false);

        _localBotDriver = new CombatBotDriver(seed ^ 0x517CC1B727220A95UL, BotDifficultyPreset.Easy);
        _menuState.Screen = AppScreen.LocalMatch;
        _lastRenderRound = _localSim.RoundNumber;
        _renderer.PreloadMatchAssets(_localSim.MapRuntime.Map, allCharacterFrames: true);
        _lastTime = _clock.Elapsed.TotalSeconds;
    }

    private void StartHostRoom()
    {
        CleanupSessions();
        Telemetry.ModeLabel = "multiplayer-host";
        string defaultRoom = $"{_menuState.PlayerName}'s Room";
        if (string.IsNullOrWhiteSpace(_menuState.RoomName)
            || _menuState.RoomName == "Sala Superfighters"
            || _menuState.RoomName == _content.Brand.DefaultRoomName)
            _menuState.RoomName = defaultRoom;

        string mapId = _content.Maps.ContainsKey(_menuState.SelectedMapId) ? _menuState.SelectedMapId : _content.Maps.Keys.First();
        _hostServer = new HostServer(_content, Telemetry)
        {
            RoomName = _menuState.RoomName,
            MapId = mapId,
            RoundsToWin = _menuState.RoundsToWin,
            GiveDefaultStartLoadout = _menuState.GiveDefaultStartLoadout,
            JumpKickMode = _inputMgr.JumpKickMode,
            OnBeforeTick = sim => _renderState.CapturePreviousBodies(sim),
            LocalInputProvider = (tick, pid) =>
                _menuState.IsPaused
                    ? InputButtons.None
                    : _inputMgr.ConsumePlayer1(tick, pid, allowSinglePlayerFallback: true).Buttons
        };
        if (!_hostServer.Start(NetConfig.DefaultGamePort, enableLanBeacon: true))
        {
            if (!_hostServer.Start(0, enableLanBeacon: true))
            {
                SetBanner("Nao foi possivel abrir porta UDP para hospedar a sala.");
                CleanupSessions();
                return;
            }
            SetBanner($"Porta {NetConfig.DefaultGamePort} ocupada; sala aberta na porta {_hostServer.Port}.", isInfo: true);
        }
        _hostLocalPlayerId = _hostServer.AddLocalHostPlayer(_menuState.PlayerName, _menuState.Player1Char, _menuState.LocalTeam);
        _menuState.Screen = AppScreen.HostLobby;
    }

    private void OpenJoinBrowser()
    {
        CleanupSessions();
        _menuState.RoomBrowserPage = 0;
        _lanBrowser = new LanRoomBrowser();
        _lanBrowser.Start(NetConfig.DefaultDiscoveryPort);
        _menuState.Screen = AppScreen.JoinBrowser;
    }

    private void ConnectToServer(string host, int port)
    {
        _lanBrowser?.Dispose();
        _lanBrowser = null;
        _netClient?.Dispose();
        Telemetry.ModeLabel = "multiplayer-client";
        _session.LastNetworkSummary = $"CLIENT conectando em {host}:{port}";
        Telemetry.Log(0, "network", "client_connect_attempt", TelemetrySeverity.Info,
            data: new Dictionary<string, object?> { ["host"] = host, ["port"] = port, ["player"] = _menuState.PlayerName, ["hash"] = _content.ContentHash });
        _netClient = new GameClient(_content, Telemetry)
        {
            InputProvider = (tick, pid) =>
                _menuState.IsPaused
                    ? InputButtons.None
                    : _inputMgr.ConsumePlayer1(tick, pid, allowSinglePlayerFallback: true).Buttons
        };
        if (!_netClient.Connect(host, port, _menuState.PlayerName, _menuState.Player1Char))
        {
            Telemetry.Log(0, "network", "client_connect_failed", TelemetrySeverity.Warn,
                data: new Dictionary<string, object?> { ["host"] = host, ["port"] = port });
            SetBanner($"Falha ao iniciar conexao com {host}:{port}.");
            _netClient.Dispose();
            _netClient = null;
            return;
        }
        _menuState.Screen = AppScreen.ClientLobby;
    }

    private void RenderCurrentScreen(
        int sw,
        int sh,
        double dt,
        double now,
        double frameMs,
        bool inMatch,
        MenuNavInput menuNav,
        double tRenderStart,
        ref double renderMs,
        ref double uiMs,
        ref Action? pendingPostFrameAction)
    {
        Action toggleMuteAction = () => ApplyAudioSettings(_inputMgr.MasterVolume, !_inputMgr.Muted);
        if (!inMatch)
        {
            bool isMainMenu = _menuState.Screen == AppScreen.MainMenu;
            int railW = isMainMenu ? _menuUi.ComputeMainRailWidth(sw) : 0;
            _menuDemo.Draw(_renderer, sw, sh, now, MenuSystem.HeaderHeight, railW, heavyDim: !isMainMenu);
        }

        Action? deferredAction = null;
        switch (_menuState.Screen)
        {
            case AppScreen.MainMenu:
                _menuUi.DrawMainMenu(_menuState, sw, sh,
                    onLocal: () => { _menuState.LocalMode = LocalSetupMode.Versus; _menuState.Screen = AppScreen.LocalSetup; },
                    onSandbox: () => deferredAction = () => StartLocalMatch(sandbox: true),
                    onHost: StartHostRoom,
                    onJoin: OpenJoinBrowser,
                    onControls: () => _menuState.Screen = AppScreen.ControlsAndMods,
                    onExit: () => _shouldExit = true,
                    nav: menuNav,
                    connectedGamepads: _inputMgr.ConnectedGamepads.Count,
                    activeBrand: _inputMgr.LastActiveBrand,
                    showFocus: _inputMgr.LastInputWasGamepad || menuNav.Up || menuNav.Down,
                    hasLiveBackdrop: true,
                    demoMapLabel: _menuDemo.IsActive ? _menuDemo.CurrentMapDisplayName : null,
                    demoModeLabel: _menuDemo.IsActive ? _menuDemo.CurrentMatchSummary : null,
                    onNextDemoArena: _menuDemo.Enabled ? () => _menuDemo.NextArena(_renderer) : null,
                    muted: _inputMgr.Muted,
                    onToggleMute: toggleMuteAction,
                    onCustomizer: () =>
                    {
                        _cachedCustomMods = CharacterModWriter.ListCustomCharacters(_paths.ModsDir);
                        if (_customizerState.EditingModFolder == null)
                            _customizerState.CharacterId = _content.AllocateNextCustomCharacterId();
                        _menuState.Screen = AppScreen.CharacterCustomizer;
                    },
                    onStage: () => { _menuState.LocalMode = LocalSetupMode.Stage; _menuState.Screen = AppScreen.LocalSetup; },
                    onSurvival: () => { _menuState.LocalMode = LocalSetupMode.Survival; _menuState.Screen = AppScreen.LocalSetup; },
                    onTutorial: () => deferredAction = StartTutorialMatch,
                    onRecords: () => _menuState.Screen = AppScreen.Records);
                break;

            case AppScreen.Records:
                _menuUi.DrawRecordsScreen(_menuState, _saveGame, sw, sh,
                    onBack: () => _menuState.Screen = AppScreen.MainMenu,
                    nav: menuNav,
                    connectedGamepads: _inputMgr.ConnectedGamepads.Count,
                    activeBrand: _inputMgr.LastActiveBrand,
                    hasLiveBackdrop: true,
                    muted: _inputMgr.Muted,
                    onToggleMute: toggleMuteAction);
                break;

            case AppScreen.CharacterCustomizer:
                RenderCharacterCustomizerScreen(sw, sh, menuNav, toggleMuteAction);
                break;

            case AppScreen.LocalSetup:
                _menuUi.DrawLocalSetup(_menuState, sw, sh,
                    classicFlashControls: _inputMgr.ActivePreset == ControlPreset.ClassicFlash,
                    onStartLocal: () => deferredAction = () => StartLocalMatch(sandbox: false),
                    onBack: () => _menuState.Screen = AppScreen.MainMenu,
                    nav: menuNav,
                    getMapPreview: mid => _content.Maps.TryGetValue(mid, out var md) ? _renderer.GetOrLoadMapPreview(md) : null,
                    inputMgr: _inputMgr,
                    hasLiveBackdrop: true,
                    muted: _inputMgr.Muted,
                    onToggleMute: toggleMuteAction,
                    onStartStage: stageNum => deferredAction = () => StartLocalMatch(sandbox: false, stageNumber: stageNum),
                    onStartSurvival: () => deferredAction = StartSurvivalMatch,
                    onStartSandbox: () => deferredAction = () => StartLocalMatch(sandbox: true),
                    saveGame: _saveGame);
                break;

            case AppScreen.JoinBrowser:
                _menuUi.DrawJoinBrowser(_menuState, sw, sh,
                    _lanBrowser?.GetActiveRooms() ?? _emptyRooms,
                    onConnect: ConnectToServer,
                    onBack: () => { CleanupSessions(); _menuState.Screen = AppScreen.MainMenu; },
                    onError: msg => SetBanner(msg, isInfo: false),
                    nav: menuNav,
                    showFocus: _inputMgr.LastInputWasGamepad || menuNav.Up || menuNav.Down,
                    hasLiveBackdrop: true,
                    connectedGamepads: _inputMgr.ConnectedGamepads.Count,
                    activeBrand: _inputMgr.LastActiveBrand,
                    muted: _inputMgr.Muted,
                    onToggleMute: toggleMuteAction,
                    onHostRoom: StartHostRoom);
                break;

            case AppScreen.HostLobby:
                RenderHostLobbyScreen(sw, sh, menuNav, toggleMuteAction, ref deferredAction);
                break;

            case AppScreen.ClientLobby:
                if (_netClient != null)
                {
                    bool connecting = _netClient.ConnectionState == ClientConnectionState.Connecting;
                    var lobby = _netClient.Lobby ?? _fallbackLobby;
                    _menuUi.DrawLobby(_menuState, sw, sh,
                        lobby,
                        isHost: false,
                        myPlayerId: _netClient.LocalPlayerId,
                        hostPort: 0,
                        onUpdateMySlot: (c, t, r) =>
                        {
                            _menuState.Player1Char = c;
                            _menuState.LocalTeam = t;
                            _netClient.SendLobbyAction(c, t, r, _menuState.PlayerName);
                        },
                        onChangeRounds: null,
                        onStartMatch: null,
                        onLeave: () => { CleanupSessions(); _menuState.Screen = AppScreen.MainMenu; },
                        nav: menuNav,
                        isConnecting: connecting,
                        connectingEndpoint: _netClient.ConnectedEndpointLabel,
                        connectingElapsedSec: _netClient.ConnectingElapsedSeconds,
                        hasLiveBackdrop: true,
                        connectedGamepads: _inputMgr.ConnectedGamepads.Count,
                        activeBrand: _inputMgr.LastActiveBrand,
                        muted: _inputMgr.Muted,
                        onToggleMute: toggleMuteAction);
                }
                break;

            case AppScreen.ControlsAndMods:
                RenderControlsAndModsScreen(sw, sh, menuNav);
                break;

            case AppScreen.LocalMatch:
            case AppScreen.SandboxMatch:
            case AppScreen.HostMatch:
            case AppScreen.ClientMatch:
                RenderMatchScreen(sw, sh, dt, now, frameMs, menuNav, tRenderStart, ref renderMs, ref uiMs, ref deferredAction);
                break;
        }

        if (deferredAction != null)
            pendingPostFrameAction = deferredAction;
    }

    private void RenderCharacterCustomizerScreen(int sw, int sh, MenuNavInput menuNav, Action toggleMuteAction)
    {
        _menuUi.DrawCharacterCustomizer(_menuState, _customizerState, sw, sh,
            onSave: (draftDef, existingFolder) =>
            {
                try
                {
                    Dictionary<string, string>? keepSvgs = null;
                    if (!string.IsNullOrWhiteSpace(existingFolder))
                        keepSvgs = _cachedCustomMods.FirstOrDefault(m => m.ModFolderName == existingFolder)?.PoseSvgs;

                    var saved = CharacterModWriter.SaveCustomCharacter(_paths.ModsDir, draftDef, keepSvgs, existingFolder);
                    _customizerState.EditingModFolder = saved.ModFolderName;
                    _customizerState.CharacterId = saved.Character.Id;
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
                _studioServer ??= new CharacterStudioServer(_paths, _content, msg =>
                {
                    lock (_studioSyncLock) { _pendingStudioReloadMsg = msg; }
                });
                if (_studioServer.Start(5179))
                {
                    _studioServer.OpenInBrowser();
                    SetBanner($"Character Studio .SVG aberto em {_studioServer.Url}", isInfo: true, seconds: 4.5);
                }
                else
                {
                    SetBanner("Não foi possível abrir porta local do Character Studio.", isInfo: false, seconds: 4.0);
                }
            },
            onReloadMods: () => ReloadCustomCharactersInPlace($"Mods recarregados ({_content.Characters.Count} lutadores no elenco)."),
            onBack: () => { _customizerState.EditingName = false; _menuState.Screen = AppScreen.MainMenu; },
            onDeleteExisting: folder =>
            {
                if (CharacterModWriter.DeleteCustomCharacterMod(_paths.ModsDir, folder))
                    ReloadCustomCharactersInPlace($"Lutador removido: mods/{folder}/");
            },
            existingMods: _cachedCustomMods,
            activeStudioUrl: _studioServer is { IsRunning: true } ? _studioServer.Url : null,
            nav: menuNav,
            connectedGamepads: _inputMgr.ConnectedGamepads.Count,
            activeBrand: _inputMgr.LastActiveBrand,
            hasLiveBackdrop: true,
            muted: _inputMgr.Muted,
            onToggleMute: toggleMuteAction);
    }

    private void RenderHostLobbyScreen(int sw, int sh, MenuNavInput menuNav, Action toggleMuteAction, ref Action? deferredAction)
    {
        if (_hostServer == null) return;
        Action? startAction = null;
        _menuUi.DrawLobby(_menuState, sw, sh,
            _hostServer.GetLobbySnapshot(),
            isHost: true,
            myPlayerId: _hostLocalPlayerId,
            hostPort: _hostServer.Port,
            onUpdateMySlot: (c, t, _) =>
            {
                _menuState.Player1Char = c;
                _menuState.LocalTeam = t;
                _hostServer.UpdateLocalHostPlayer(_hostLocalPlayerId, c, t, _menuState.PlayerName);
            },
            onChangeRounds: r =>
            {
                _menuState.RoundsToWin = r;
                _hostServer.RoundsToWin = r;
                _hostServer.BroadcastLobby();
            },
            onStartMatch: () =>
            {
                if (_hostServer.TotalPlayerCount < 2)
                {
                    SetBanner("Adicione pelo menos 1 amigo ou clique em [+ BOT] para iniciar!", isInfo: false, seconds: 3.5);
                    return;
                }
                startAction = () =>
                {
                    _hostServer.JumpKickMode = _inputMgr.JumpKickMode;
                    _hostServer.StartMatch(startWithCountdown: true);
                    _renderState.ClearParticles();
                    if (_hostServer.Simulation != null)
                    {
                        _renderer.PreloadMatchAssets(_hostServer.Simulation.MapRuntime.Map, allCharacterFrames: true);
                        _lastRenderRound = _hostServer.Simulation.RoundNumber;
                    }
                    _lastTime = _clock.Elapsed.TotalSeconds;
                    _camCtrl.Reset();
                    _menuState.IsPaused = false;
                    _menuState.Screen = AppScreen.HostMatch;
                };
            },
            onLeave: () => { CleanupSessions(); _menuState.Screen = AppScreen.MainMenu; },
            onChangeRoomName: name =>
            {
                _hostServer.RoomName = name;
                _hostServer.BroadcastLobby();
            },
            onChangeMap: mapId =>
            {
                _menuState.SelectedMapId = mapId;
                _hostServer.MapId = mapId;
                _hostServer.BroadcastLobby();
            },
            onAddBot: () =>
            {
                if (_hostServer.AddBot() < 0)
                    SetBanner("Sala cheia (maximo 8 lutadores).", isInfo: false);
            },
            onRemoveBot: () => _hostServer.RemoveLastBot(),
            onCopyIp: copied => SetBanner($"IP copiado: {copied}", isInfo: true, seconds: 3.0),
            onToggleStartLoadout: enabled =>
            {
                _menuState.GiveDefaultStartLoadout = enabled;
                _hostServer.GiveDefaultStartLoadout = enabled;
                _hostServer.BroadcastLobby();
                SetBanner(enabled ? "Equip. inicial: Pistola + 3 Granadas" : "Equip. inicial: Sem Armas", isInfo: true, seconds: 2.5);
            },
            onChangeBotDifficulty: diff =>
            {
                _menuState.BotDifficulty = diff;
                _hostServer.BotDifficulty = diff;
                _hostServer.BroadcastLobby();
                SetBanner($"Dificuldade dos Bots: {diff.ToDisplayLabel()}", isInfo: true, seconds: 2.5);
            },
            nav: menuNav,
            hasLiveBackdrop: true,
            connectedGamepads: _inputMgr.ConnectedGamepads.Count,
            activeBrand: _inputMgr.LastActiveBrand,
            muted: _inputMgr.Muted,
            onToggleMute: toggleMuteAction,
            onUpdateBotSlot: (pid, charIdx, team, diff) => _hostServer.UpdateBotSlot(pid, charIdx, team, diff),
            onRemoveBotById: pid => _hostServer.RemoveBot(pid));

        if (startAction != null)
            deferredAction = startAction;
    }

    private void RenderControlsAndModsScreen(int sw, int sh, MenuNavInput menuNav)
    {
        _menuUi.DrawControlsAndMods(
            _menuState, sw, sh,
            _inputMgr.ActivePreset,
            preset =>
            {
                _inputMgr.ApplyPreset(preset, save: true);
                SetBanner(preset == ControlPreset.ClassicFlash
                    ? "Controles: CLASSICO FLASH (Setas + N/M/,/.)"
                    : "Controles: MODERNO WASD (WASD + F/G/H)", isInfo: true);
            },
            _inputMgr.JumpKickMode,
            mode =>
            {
                _inputMgr.SetJumpKickMode(mode, save: true);
                SetBanner(mode == JumpKickMode.RemakeEnhanced
                    ? "Voadora: REMAKE (com recuo apos acerto)"
                    : "Voadora: FLASH CLASSICO (sem recuo)", isInfo: true);
            },
            () => _menuState.Screen = AppScreen.MainMenu,
            masterVolume: _inputMgr.MasterVolume,
            muted: _inputMgr.Muted,
            onChangeAudio: ApplyAudioSettings,
            inputMgr: _inputMgr,
            onTestRumble: () =>
            {
                if (_inputMgr.ConnectedGamepads.Count == 0)
                    SetBanner("Conecte um controle Xbox/XInput para testar a vibração!", isInfo: false, seconds: 2.5);
                else
                {
                    _haptics.Enabled = true;
                    _haptics.Trigger(_inputMgr.ConnectedGamepads[0].Index, 0.7f, 0.6f, 0.28);
                    SetBanner("Pulso de vibração enviado ao Controle #1!", isInfo: true, seconds: 2.0);
                }
            },
            nav: menuNav,
            hasLiveBackdrop: true,
            enableMenuDemo: _inputMgr.EnableMenuDemo,
            onToggleMenuDemo: on =>
            {
                _inputMgr.SetEnableMenuDemo(on, save: true);
                _menuDemo.Enabled = on;
                if (on) _menuDemo.NextArena(_renderer);
                else _menuDemo.Stop();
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
                _inputMgr.ResetAllSettingsToDefaults(save: true);
                ApplyAudioSettings(_inputMgr.MasterVolume, _inputMgr.Muted);
                ApplyVideoSettings(_inputMgr.Fullscreen, _inputMgr.WindowWidth, _inputMgr.WindowHeight, _inputMgr.TargetFps, save: false);
                _menuDemo.Enabled = _inputMgr.EnableMenuDemo;
                if (_menuDemo.Enabled) _menuDemo.NextArena(_renderer);
                SetBanner("Todas as configurações e controles restaurados ao padrão!", isInfo: true, seconds: 3.0);
            });
    }

    private void RenderMatchScreen(
        int sw,
        int sh,
        double dt,
        double now,
        double frameMs,
        MenuNavInput menuNav,
        double tRenderStart,
        ref double renderMs,
        ref double uiMs,
        ref Action? deferredAction)
    {
        Raylib.ClearBackground(new Color(18, 20, 26, 255));
        double camDt = _menuState.IsPaused && _menuState.Screen is AppScreen.LocalMatch or AppScreen.SandboxMatch ? 0 : dt;
        var cam = _camCtrl.ComputeCamera(_renderState, sw, sh, camDt);
        Raylib.BeginMode2D(cam);
        _renderer.DrawWorld(_renderState, now);
        _hud.DrawWorldBars(_renderState, cam.Zoom);
        if (_debug.ShowPathGrid)
            _debug.DrawPathGridOverlay(_renderState);
        if (_debug.Enabled || _bugMarker.ForceDebugOverlayForCapture)
            _debug.DrawWorldOverlay(_renderState);
        Raylib.EndMode2D();

        double tWorldDone = _clock.Elapsed.TotalMilliseconds;
        renderMs = tWorldDone - tRenderStart;

        string netTag = _menuState.Screen switch
        {
            AppScreen.SandboxMatch => "SANDBOX (TAB: Arma | B: Barril | C: Caixa)",
            AppScreen.HostMatch => $"HOST :{_hostServer?.Port} ({_hostServer?.ConnectedClientCount ?? 0}cli/{_hostServer?.BotCount ?? 0}bot)",
            AppScreen.ClientMatch => _netClient?.IsSpectating == true ? "ESPECTADOR" : "ONLINE",
            _ => _activeSurvivalMode
                ? "SURVIVAL — ONDAS INFINITAS"
                : _activeTutorialMode
                    ? "TUTORIAL (15 LIÇÕES)"
                    : _activeStageNumber > 0
                        ? (_activeStageNumber == StageCampaignCatalog.TotalStages ? "BOSS 12/12 - FUNNYMAN" : $"STAGE {_activeStageNumber:00}/12")
                        : (_localBotDriver != null ? "LOCAL VS + BOTS" : "LOCAL VS")
        };

        double ping = _menuState.Screen == AppScreen.ClientMatch ? (_netClient?.PingMs ?? 0) : 0;
        bool canRematch = _menuState.Screen != AppScreen.ClientMatch;
        bool isSpec = _menuState.Screen == AppScreen.ClientMatch && (_netClient?.IsSpectating ?? false);
        string? noticeTxt = _menuState.StatusBannerTimer > 0 ? _menuState.StatusBanner : null;

        string? stageOverHeader = null;
        string? stageOverHint = null;
        if (_menuState.Screen == AppScreen.LocalMatch && _activeStageNumber > 0 && _renderState.Phase == RoundPhase.MatchOver)
        {
            bool stageWon = _renderState.LastWinnerTeam == 1;
            if (stageWon)
            {
                stageOverHeader = _activeStageNumber >= StageCampaignCatalog.TotalStages
                    ? "CAMPANHA 12/12 CONCLUÍDA! (BOSS DERROTADO)"
                    : $"FASE {_activeStageNumber:00}/12 CONCLUÍDA!";
                stageOverHint = _activeStageNumber >= StageCampaignCatalog.TotalStages
                    ? "ENTER: Voltar ao Seletor de Fases  |  ESC: Pausa / Menu"
                    : $"ENTER: Avançar para Fase {_activeStageNumber + 1:00}/12  |  ESC: Pausa / Menu";
            }
            else
            {
                stageOverHeader = $"DERROTA NA FASE {_activeStageNumber:00}/12";
                stageOverHint = "ENTER: Tentar Fase Novamente  |  ESC: Pausa / Menu";
            }
        }

        string? padPrompt = _inputMgr.LastInputWasGamepad && _inputMgr.ConnectedGamepads.Count > 0
            ? GamepadMath.BuildHudPrompt(_inputMgr.LastActiveBrand, _inputMgr.Pad.Preset)
            : null;
        bool suppressDefaultOver = (_activeSurvivalMode && _localSim?.SurvivalMode != null)
                                || (_activeTutorialMode && _localSim?.TutorialMode != null);
        _hud.DrawScreenHud(_renderState, sw, sh, _bugMarker, netTag, ping,
            classicFlashControls: _inputMgr.ActivePreset == ControlPreset.ClassicFlash,
            canRematch: canRematch,
            isSpectating: isSpec,
            noticeBanner: noticeTxt,
            gamepadFooterPrompt: padPrompt,
            customMatchOverHeader: stageOverHeader,
            customMatchOverHint: stageOverHint,
            suppressDefaultMatchOver: suppressDefaultOver);

        if (_menuState.Screen == AppScreen.LocalMatch && _activeSurvivalMode && _localSim?.SurvivalMode != null)
        {
            var bestRec = _localSim.SurvivalMode.Stats.PlayerCount >= 2 ? _saveGame.BestSurvivalCoop : _saveGame.BestSurvivalSolo;
            _hud.DrawSurvivalHud(_localSim.SurvivalMode.Stats, bestRec, sw, sh,
                _hud.GetTopBarHeight(_renderState.Players.Count),
                isGameOver: _localSim.Phase == RoundPhase.MatchOver,
                isNewRecord: _activeSurvivalNewRecord);
        }
        else if (_menuState.Screen == AppScreen.LocalMatch && _activeTutorialMode && _localSim?.TutorialMode != null)
        {
            _hud.DrawTutorialHud(_localSim.TutorialMode, _inputMgr, sw, sh, _hud.GetTopBarHeight(_renderState.Players.Count));
        }

        if (_debug.Enabled || _bugMarker.ForceDebugOverlayForCapture)
        {
            var wd = _menuState.Screen == AppScreen.HostMatch ? _hostServer?.Simulation?.Watchdog : _localSim?.Watchdog;
            _debug.DrawScreenPanel(_renderState, sw, frameMs, ping, wd, Telemetry);
        }

        if (_menuState.IsPaused)
        {
            Action? postAction = null;
            Action? midAction = _menuState.Screen switch
            {
                AppScreen.HostMatch => () =>
                {
                    _menuState.IsPaused = false;
                    _hostServer?.ReturnToLobby();
                    _renderState.ClearParticles();
                    _menuState.Screen = AppScreen.HostLobby;
                },
                AppScreen.LocalMatch => () => postAction = () =>
                {
                    if (_activeSurvivalMode) StartSurvivalMatch();
                    else if (_activeTutorialMode) StartTutorialMatch();
                    else StartLocalMatch(sandbox: false, stageNumber: _activeStageNumber > 0 ? _activeStageNumber : null);
                },
                AppScreen.SandboxMatch => () => postAction = () => StartLocalMatch(sandbox: true),
                _ => null
            };

            _menuUi.DrawPauseOverlay(
                sw, sh, _menuState.Screen,
                _inputMgr.MasterVolume, _inputMgr.Muted,
                _inputMgr.ActivePreset, _inputMgr.JumpKickMode,
                onResume: () => { _menuState.IsPaused = false; _inputMgr.ResetLatches(); },
                onChangeAudio: ApplyAudioSettings,
                onTogglePreset: () =>
                {
                    var next = _inputMgr.ActivePreset == ControlPreset.ClassicFlash ? ControlPreset.ModernWasd : ControlPreset.ClassicFlash;
                    _inputMgr.ApplyPreset(next, save: true);
                },
                onToggleJumpKick: () =>
                {
                    var next = _inputMgr.JumpKickMode == JumpKickMode.RemakeEnhanced ? JumpKickMode.ClassicFlash : JumpKickMode.RemakeEnhanced;
                    _inputMgr.SetJumpKickMode(next, save: true);
                    if (_localSim != null) _localSim.JumpKickMode = next;
                    if (_hostServer != null)
                    {
                        _hostServer.JumpKickMode = next;
                        if (_hostServer.Simulation != null) _hostServer.Simulation.JumpKickMode = next;
                    }
                },
                onRestartOrLobby: midAction,
                onExitToMenu: () => { CleanupSessions(); _menuState.Screen = AppScreen.MainMenu; },
                navState: _menuState,
                nav: menuNav,
                showFocus: _inputMgr.LastInputWasGamepad,
                isFullscreen: _inputMgr.Fullscreen,
                onToggleFullscreen: () => ApplyVideoSettings(!_inputMgr.Fullscreen, _inputMgr.WindowWidth, _inputMgr.WindowHeight, _inputMgr.TargetFps, save: true));

            if (postAction != null)
                deferredAction = postAction;
        }

        uiMs = _clock.Elapsed.TotalMilliseconds - tWorldDone;
    }

    private void RenderCornerOverlays(int sw, bool inMatch)
    {
        if (_recordWatermark)
        {
            string wm = $"T:{_renderState.Tick:D5} | FPS:{Raylib.GetFPS():D2} | {_menuState.Screen.ToString().ToUpperInvariant()}";
            if (_f9FlashTimer > 0) wm += " | [F9 BOOKMARK]";
            int wmW = Raylib.MeasureText(wm, 12);
            int wy = inMatch ? _hud.GetTopBarHeight(_renderState.Players.Count) + 2 : 4;
            Raylib.DrawRectangle(4, wy, wmW + 10, 18, new Color(10, 14, 20, 220));
            Raylib.DrawRectangleLines(4, wy, wmW + 10, 18, new Color(0, 255, 136, 255));
            Raylib.DrawText(wm, 9, wy + 3, 12, new Color(0, 255, 136, 255));
        }
        else if (_inputMgr.ShowFpsCounter)
        {
            string fpsTag = $"{Raylib.GetFPS():D2} FPS";
            int fw = UiText.Measure(fpsTag, 11) + 12;
            int fx = sw - fw - 8;
            int fy = inMatch ? _hud.GetTopBarHeight(_renderState.Players.Count) + 4 : MenuSystem.HeaderHeight + 6;
            Raylib.DrawRectangle(fx, fy, fw, 18, new Color(8, 10, 14, 205));
            Raylib.DrawRectangleLines(fx, fy, fw, 18, new Color(78, 86, 100, 200));
            UiText.Draw(fpsTag, fx + 6, fy + 3, 11, new Color(54, 201, 100, 255));
        }
    }
}
