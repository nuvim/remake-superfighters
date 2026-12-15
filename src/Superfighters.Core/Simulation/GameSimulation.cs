using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Players;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Simulation;

public sealed class PlayerSpawnConfig
{
    public int PlayerId { get; set; }
    public string Name { get; set; } = "Fighter";
    public int CharacterIndex { get; set; } = 1;
    public int Team { get; set; }
    public bool IsBot { get; set; }
    public BotDifficultyPreset? BotDifficulty { get; set; }
    public double? SpawnX { get; set; }
    public double? SpawnY { get; set; }
}

public enum RoundPhase : byte
{
    Countdown = 0,
    Playing = 1,
    RoundOver = 2,
    MatchOver = 3
}

/// <summary>
/// Headless deterministic 24 Hz simulation implementing the exact 14-step update order
/// from Code/Handler/GameMain.as:846-912, coupled with Telemetry, Watchdog, RingBuffer, and ReplayRecorder.
/// </summary>
public sealed partial class GameSimulation
{
    public const int TickRateHz = 24;
    public const double FixedTickSeconds = 1.0 / TickRateHz;
    public const int Box2DIterations = 20;

    public GameContentRegistry Content { get; }
    public MapRuntime MapRuntime { get; private set; }
    public B2World World => MapRuntime.World;
    public HitMask2D HitMask => MapRuntime.HitMask;
    public SlowmoSystem Slowmo { get; } = new();
    public ShakeSystem Shake { get; } = new();
    public TickRng Rng { get; }

    public TelemetryLogger? Telemetry { get; set; }
    public AnomalyWatchdog Watchdog { get; } = new();
    public TickRingBuffer RingBuffer { get; } = new(TickRingBuffer.DefaultCapacity);
    public ReplayRecorder? Replay { get; set; }

    public int Tick { get; private set; }
    public int RoundNumber { get; private set; } = 1;
    public int RoundsToWin { get; set; } = 5;
    public RoundPhase Phase { get; private set; } = RoundPhase.Playing;
    public int CountdownTicks { get; private set; }
    public int RoundEndTimer { get; private set; }
    public int LastWinnerPlayerId { get; private set; } = -1;
    public int LastWinnerTeam { get; private set; } = -1;
    public bool AutoManageRounds { get; set; } = true;
    public SurvivalModeController? SurvivalMode { get; set; }
    public TutorialModeController? TutorialMode { get; set; }
    /// <summary>
    /// Unified ruleset container enabling future v2.0 Deluxe rules without affecting ClassicFlash 1:1 parity.
    /// </summary>
    public MatchRulesConfig Rules { get; set; } = new();

    /// <summary>
    /// Flash 1:1 default start loadout (GameMain.as:343-344, Weapons.as:142, PlayersKeeper.as:135):
    /// every fighter spawns with PISTOL (12) + GRENADE (3) each round.
    /// </summary>
    public bool GiveDefaultStartLoadout
    {
        get => Rules.GiveDefaultStartLoadout;
        set => Rules.GiveDefaultStartLoadout = value;
    }

    public JumpKickMode JumpKickMode
    {
        get => Rules.JumpKickMode;
        set => Rules.JumpKickMode = value;
    }
    public ulong InitialSeed { get; private set; }

    private readonly List<Player> _players = new();
    private readonly List<SimEvent> _tickEvents = new();
    private readonly List<B2Body> _destroyQueue = new();
    private readonly Dictionary<int, int> _winsByPlayer = new();
    private readonly Dictionary<int, int> _winsByTeam = new();
    private readonly List<PlayerSpawnConfig> _spawnConfigs = new();
    private InputButtons[] _inputButtonsScratch = Array.Empty<InputButtons>();
    private bool _spawnDynamicObjects = true;
    private int _hazardBubbleTimer = 2;

    public IReadOnlyList<Player> Players => _players;
    public IReadOnlyList<SimEvent> LastTickEvents => _tickEvents;
    public IReadOnlyDictionary<int, int> WinsByPlayer => _winsByPlayer;
    public IReadOnlyDictionary<int, int> WinsByTeam => _winsByTeam;

    public GameSimulation(
        GameContentRegistry content,
        string mapId = "storage",
        ulong seed = 1337,
        TelemetryLogger? telemetry = null,
        bool spawnDynamicObjects = true)
    {
        Content = content;
        InitialSeed = seed;
        Rng = new TickRng(seed);
        Telemetry = telemetry;
        _spawnDynamicObjects = spawnDynamicObjects;

        if (!content.Maps.TryGetValue(mapId, out var mapDef))
            throw new KeyNotFoundException($"Map '{mapId}' not found in content registry.");

        if (telemetry != null) telemetry.MapId = mapId;

        MapRuntime = new MapRuntime(mapDef, content, QueueBodyDestruction)
        {
            ItemPolicy = Rules.DroppedItems
        };
        MapRuntime.World.ContactListener = new SimulationContactListener(this);
        InitializeSubsystems();
        MapRuntime.Build(Rng, spawnDynamicObjects);
    }

    public void ConfigurePlayers(IEnumerable<PlayerSpawnConfig> configs, bool startWithCountdown = false)
    {
        _spawnConfigs.Clear();
        _spawnConfigs.AddRange(configs);
        _winsByPlayer.Clear();
        _winsByTeam.Clear();
        RoundNumber = 1;
        ResetRound(startWithCountdown);

        if (Replay != null)
        {
            Replay.BeginSession(
                MapRuntime.Map.Id,
                InitialSeed,
                Content.ContentHash,
                _players.Select(p => new ReplayPlayerInit
                {
                    PlayerId = p.PlayerNr,
                    Name = p.Name,
                    CharacterIndex = p.CharacterIndex,
                    Team = p.State.Team,
                    SpawnX = p.PosX,
                    SpawnY = p.PosY
                }));
        }
    }

    public void ResetRound(bool startWithCountdown = false)
    {
        Slowmo.Reset();
        Shake.Reset();
        _destroyQueue.Clear();
        _tickEvents.Clear();
        Watchdog.Reset();

        // Rebuild map cleanly for the new round
        MapRuntime = new MapRuntime(MapRuntime.Map, Content, QueueBodyDestruction)
        {
            ItemPolicy = Rules.DroppedItems
        };
        MapRuntime.World.ContactListener = new SimulationContactListener(this);
        ResetSubsystems();
        MapRuntime.Build(Rng, _spawnDynamicObjects);

        _players.Clear();
        var spawns = MapRuntime.Map.PlayerSpawns;
        for (int i = 0; i < _spawnConfigs.Count; i++)
        {
            var cfg = _spawnConfigs[i];
            double sx = cfg.SpawnX ?? (spawns.Count > 0 ? spawns[i % spawns.Count].X : 120 + i * 40);
            double sy = cfg.SpawnY ?? (spawns.Count > 0 ? spawns[i % spawns.Count].Y : 240);
            var player = new Player(this, cfg.PlayerId, cfg.Name, cfg.CharacterIndex, cfg.Team, sx, sy, Content.SpriteDatabase)
            {
                Activated = !startWithCountdown,
                IsBot = cfg.IsBot,
                BotDifficulty = cfg.BotDifficulty
            };
            if (GiveDefaultStartLoadout)
            {
                player.GiveWeapon("PISTOL");
                player.GiveWeapon("GRENADE", 3);
            }
            _players.Add(player);
        }

        Phase = startWithCountdown ? RoundPhase.Countdown : RoundPhase.Playing;
        CountdownTicks = startWithCountdown ? 48 : 0;
        RoundEndTimer = 0;
        LastWinnerPlayerId = -1;
        LastWinnerTeam = -1;
        _hazardBubbleTimer = 2;
        SurvivalMode?.Reset();
        TutorialMode?.Reset();

        EmitEvent(SimEventKind.RoundStarted, MapRuntime.Map.Id, 0, 0, param1: RoundNumber);
    }

    public Player SpawnRuntimePlayer(PlayerSpawnConfig cfg, bool giveDefaultLoadout = false)
    {
        int nextId = cfg.PlayerId;
        if (nextId < 0 || GetPlayer(nextId) != null)
        {
            int maxId = -1;
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].PlayerNr > maxId) maxId = _players[i].PlayerNr;
            nextId = maxId + 1;
        }
        var spawns = MapRuntime.Map.PlayerSpawns;
        double sx = cfg.SpawnX ?? (spawns.Count > 0 ? spawns[nextId % spawns.Count].X : 170);
        double sy = cfg.SpawnY ?? (spawns.Count > 0 ? spawns[nextId % spawns.Count].Y : 200);
        var player = new Player(this, nextId, cfg.Name, cfg.CharacterIndex, cfg.Team, sx, sy, Content.SpriteDatabase)
        {
            Activated = Phase != RoundPhase.Countdown,
            IsBot = cfg.IsBot,
            BotDifficulty = cfg.BotDifficulty
        };
        if (giveDefaultLoadout)
        {
            player.GiveWeapon("PISTOL");
            player.GiveWeapon("GRENADE", 3);
        }
        _players.Add(player);
        return player;
    }

    public void DespawnPlayer(Player player)
    {
        player.RemoveFromList = true;
        player.State.Gone = true;
        _players.Remove(player);
    }

    public void SetMatchOver(int winnerPlayerId = -1, int winnerTeam = -1)
    {
        if (Phase == RoundPhase.MatchOver) return;
        LastWinnerPlayerId = winnerPlayerId;
        LastWinnerTeam = winnerTeam;
        Phase = RoundPhase.MatchOver;
        RoundEndTimer = 72;
        EmitEvent(SimEventKind.RoundEnded, "MATCH_OVER", 0, 0,
            actorId: winnerPlayerId, param1: RoundNumber, param2: winnerTeam);
    }

    public void AddSpawnConfigForNextRound(PlayerSpawnConfig cfg)
    {
        for (int i = 0; i < _spawnConfigs.Count; i++)
        {
            if (_spawnConfigs[i].PlayerId == cfg.PlayerId)
            {
                _spawnConfigs[i] = cfg;
                return;
            }
        }
        _spawnConfigs.Add(cfg);
    }

    public void RemoveDisconnectedPlayer(int playerId)
    {
        _spawnConfigs.RemoveAll(c => c.PlayerId == playerId);
        var p = GetPlayer(playerId);
        if (p == null) return;
        p.SetInput(new InputFrame(Tick, playerId, InputButtons.None));
        if (p.State.GrabbedPlayer)
        {
            var victim = GetPlayer(p.State.GrabbedPlayerNr);
            if (victim != null) victim.GrabbedByOtherPlayer(false);
            p.State.GrabbedPlayer = false;
        }
        p.State.SetForceHp(0);
        p.State.IgnoreMe = true;
        p.State.Gone = true;
    }

    public Player? GetPlayer(int playerId)
    {
        for (int i = 0; i < _players.Count; i++)
            if (_players[i].PlayerNr == playerId) return _players[i];
        return null;
    }

    public void QueueBodyDestruction(B2Body body)
    {
        if (!_destroyQueue.Contains(body))
            _destroyQueue.Add(body);
    }

    public void Step(IReadOnlyList<InputFrame>? inputs = null)
    {
        _tickEvents.Clear();

        // Apply inputs for this tick (reuse scratch buffer to avoid per-tick array allocation)
        if (_inputButtonsScratch.Length != _players.Count)
            _inputButtonsScratch = new InputButtons[_players.Count];
        var inputButtonsRow = _inputButtonsScratch;
        for (int i = 0; i < _players.Count; i++)
        {
            var p = _players[i];
            InputFrame frame = new(Tick, p.PlayerNr, InputButtons.None);
            if (p.Activated && inputs != null)
            {
                for (int j = 0; j < inputs.Count; j++)
                {
                    if (inputs[j].PlayerId == p.PlayerNr)
                    {
                        frame = inputs[j];
                        break;
                    }
                }
            }
            p.SetInput(frame);
            inputButtonsRow[i] = frame.Buttons;
        }
        Replay?.RecordTick(Tick, inputButtonsRow);

        // Round countdown handling (GameMain.as:819-840, PlayersKeeper.as:153 — 48 ticks immunity at countdown == 15)
        if (Phase == RoundPhase.Countdown)
        {
            CountdownTicks--;
            if (CountdownTicks == 15)
            {
                for (int i = 0; i < _players.Count; i++)
                {
                    _players[i].Activated = true;
                    if (!_players[i].State.ImmunityDisabled)
                        _players[i].State.ImmunityTimer = 48; // 2s start immunity
                }
            }
            if (CountdownTicks <= 0)
            {
                Phase = RoundPhase.Playing;
                for (int i = 0; i < _players.Count; i++)
                    _players[i].Activated = true;
            }
        }

        // === EXACT 14-STEP FLASH PIPELINE (GameMain.as:846-912) ===
        // 1. Slowmo.Update()
        Slowmo.Update();
        double gameSpeed = Slowmo.Slowmotion;
        if (Slowmo.HeartbeatTriggeredThisTick)
            EmitSound("HEARTBEAT", 0, 0);

        // 1b. Update kinematic elevators right before Box2D Step & Players.Update so feet sit flush with 0 lag/gap
        MapRuntime.UpdateElevators(gameSpeed);

        // 2. Box2D World.Step(1 / (30 / slowmo), 20)
        double timeStep = 1.0 / (30.0 / Math.Max(0.01, gameSpeed));
        World.Step(timeStep, Box2DIterations);

        // Dynamic body post-step sync & out-of-bounds cleanup (GameMain.as:852-896)
        var dynAll = World.AllDynamicObjectList;
        for (int i = dynAll.Count - 1; i >= 0; i--)
        {
            var body = dynAll[i];
            if (body.IsDestroyed) continue;
            var posPx = body.GetPosition() * B2Settings.PixelsPerMeter;
            var area = MapRuntime.Map.MapArea;
            bool outOfBounds = posPx.X < area.X - 300 || posPx.X > area.X + area.Width + 300 || posPx.Y > area.Y + area.Height + 300;
            if (outOfBounds)
            {
                RemoveBodyImmediately(body);
                continue;
            }
            BodyData? bd = body.UserData?.Payload as BodyData;
            if (bd == null && body.UserData?.Payload is WeaponDropPayload wdp)
                bd = wdp.BodyData;
            if (bd != null)
            {
                bd.UpdateFunction?.Invoke(body, gameSpeed);
            }
        }

        // 3. Shake.Update(slowmo)
        Shake.Update(gameSpeed, Rng);

        // 4. WeaponSpawn.Update(slowmo)
        if (Phase == RoundPhase.Playing)
            UpdateWeaponSpawns(gameSpeed);

        // 5. PlayersKeeper.Update(slowmo)
        for (int i = 0; i < _players.Count; i++)
        {
            _players[i].Update(gameSpeed);
        }

        // 6. ProjectilesUpdater.Update(slowmo)
        UpdateProjectiles(gameSpeed);

        // 7. Fires.Update(slowmo)
        UpdateFires(gameSpeed);

        // 8. Explosions.Update(slowmo)
        UpdateExplosions(gameSpeed);

        // 9. Deconstructer.Update()
        ProcessDeconstructer();

        // 10. Portals.Update()
        UpdatePortals();

        // 11. Cam (client-side in Superfighters.Client)
        // 12. Maps.Update(slowmo) — clean up ropes, environmental hazards, & active solo/co-op mode controllers
        MapRuntime.CleanupBrokenRopes();
        UpdateMapHazards();
        if (Phase == RoundPhase.Playing)
        {
            SurvivalMode?.Update(this, gameSpeed);
            TutorialMode?.Update(this, gameSpeed);
        }

        // 13 & 14. Match round rules & overlays
        if (AutoManageRounds && SurvivalMode == null && TutorialMode == null)
            UpdateMatchRules();

        // Telemetry Watchdog, optional v2 player tick stream, & RingBuffer capture
        Watchdog.InspectTick(Tick, _players, World, MapRuntime.Map.MapArea, Telemetry);
        if (Telemetry?.EnablePlayerTickStream == true)
        {
            int interval = Math.Max(1, Telemetry.PlayerTickSampleInterval);
            if (Tick % interval == 0)
                EmitPlayerTickSamples();
        }
        CaptureRingBufferTick(inputButtonsRow);

        Tick++;
    }

    private void EmitPlayerTickSamples()
    {
        if (Telemetry == null) return;
        for (int i = 0; i < _players.Count; i++)
        {
            var p = _players[i];
            if (p.State.Gone) continue;
            Telemetry.Log(Tick, "simulation", "player_tick", TelemetrySeverity.Info, p.PlayerNr, Math.Round(p.PosX, 2), Math.Round(p.PosY, 2),
                new Dictionary<string, object?>
                {
                    ["isBot"] = p.IsBot ? 1 : 0,
                    ["vx"] = Math.Round(p.State.AirVelocityX, 3),
                    ["vy"] = Math.Round(p.State.AirVelocityY, 3),
                    ["facing"] = p.Facing,
                    ["anim"] = p.Animation.CurrentAnimation,
                    ["frame"] = p.Animation.CurrentFrame,
                    ["helpRot"] = Math.Round(p.Animation.HelpRotation, 2),
                    ["grabRot"] = Math.Round(p.Animation.GrabRotation, 2),
                    ["aiming"] = p.State.Aiming ? 1 : 0,
                    ["aimAngle"] = Math.Round(p.State.CurrentAimAngle, 2),
                    ["backToIdle"] = p.State.BackToIdleTimer,
                    ["hp"] = Math.Round(p.State.Hp, 1),
                    ["energy"] = Math.Round(p.State.SprintEnergy, 1),
                    ["onGround"] = p.State.OnGround ? 1 : 0,
                    ["weapon"] = p.State.CurrentRangeWeapon?.Id ?? "-",
                    ["btn"] = (int)p.CurrentInput.Buttons
                });
        }
    }

    // AS3: Player.as:8598-8643 — final-kill slowmo fires when <= 1 surviving team remains (works in 2v2!)
    public bool CanActivateDeathSlowmo(int victimId)
    {
        if (TutorialMode != null)
            return false;

        if (SurvivalMode != null)
        {
            var victim = GetPlayer(victimId);
            if (victim == null || victim.State.Team != 1)
                return false;
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                if (p.PlayerNr != victimId && p.State.Team == 1 && p.State.Hp > 0 && !p.State.IgnoreMe && !p.State.Gone)
                    return false;
            }
            return true;
        }

        int soloAlive = 0;
        int firstTeam = -1;
        int distinctTeams = 0;
        for (int i = 0; i < _players.Count; i++)
        {
            var p = _players[i];
            if (p.PlayerNr == victimId || p.State.Hp <= 0 || p.State.IgnoreMe || p.State.Gone)
                continue;
            int team = p.State.Team;
            if (team > 0)
            {
                if (firstTeam < 0)
                {
                    firstTeam = team;
                    distinctTeams = 1;
                }
                else if (team != firstTeam)
                {
                    return false;
                }
            }
            else
            {
                soloAlive++;
            }
            if (soloAlive + distinctTeams > 1)
                return false;
        }
        return true;
    }

    private void UpdateMapHazards()
    {
        var hazards = MapRuntime.Map.Hazards;
        if (hazards.Count == 0) return;

        for (int h = 0; h < hazards.Count; h++)
        {
            var hz = hazards[h];

            // 1. Deterministic acid bubble particle stream (Maps.as:1738-1749)
            if (hz.BubbleRangesX.Count > 0 && hz.BubbleIntervalTicks > 0)
            {
                _hazardBubbleTimer--;
                if (_hazardBubbleTimer <= 0)
                {
                    _hazardBubbleTimer = hz.BubbleIntervalTicks;
                    double totalSpan = 0;
                    for (int r = 0; r < hz.BubbleRangesX.Count; r++)
                    {
                        var seg = hz.BubbleRangesX[r];
                        if (seg.Length >= 2 && seg[1] > seg[0])
                            totalSpan += seg[1] - seg[0];
                    }
                    if (totalSpan > 0)
                    {
                        double pick = Rng.NextDouble() * totalSpan;
                        double bx = hz.BubbleRangesX[0][0];
                        for (int r = 0; r < hz.BubbleRangesX.Count; r++)
                        {
                            var seg = hz.BubbleRangesX[r];
                            if (seg.Length < 2 || seg[1] <= seg[0]) continue;
                            double w = seg[1] - seg[0];
                            if (pick <= w)
                            {
                                bx = seg[0] + pick;
                                break;
                            }
                            pick -= w;
                        }
                        EmitEffect("BUBBLE", bx, hz.BubbleY);
                    }
                }
            }

            // 2. Instant lethal acid pit elimination (Maps.as:1750-1762: MidPosY > 325 -> IgnorePlayer + GIB sound)
            if (hz.InstantKill && hz.KillYThreshold > 0)
            {
                for (int i = 0; i < _players.Count; i++)
                {
                    var p = _players[i];
                    if (p.State.IgnoreMe || p.State.Gone) continue;
                    if (p.MidPosY > hz.KillYThreshold)
                    {
                        p.KillByHazard(hz.Kind, hz.KillSound);
                    }
                }
            }

            // 3. Clean up dynamic objects that sink deeply into the acid pit
            if (hz.ObjectDestroyY > 0)
            {
                var dynAll = World.AllDynamicObjectList;
                for (int i = dynAll.Count - 1; i >= 0; i--)
                {
                    var body = dynAll[i];
                    if (body.IsDestroyed) continue;
                    if (body.UserData?.Payload is BodyData bd && bd.IsElevator) continue;
                    double py = body.GetPosition().Y * B2Settings.PixelsPerMeter;
                    if (py > hz.ObjectDestroyY)
                        RemoveBodyImmediately(body);
                }
            }
        }
    }

    private void UpdateMatchRules()
    {
        if (_players.Count < 2) return;

        if (Phase == RoundPhase.Playing)
        {
            int aliveCount = 0;
            Player? firstAlive = null;
            bool allSameTeam = true;
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                if (p.State.Hp > 0 && !p.State.IgnoreMe && !p.State.Gone)
                {
                    aliveCount++;
                    if (firstAlive == null)
                    {
                        firstAlive = p;
                        if (p.State.Team <= 0) allSameTeam = false;
                    }
                    else if (allSameTeam && p.State.Team != firstAlive.State.Team)
                    {
                        allSameTeam = false;
                    }
                }
            }

            bool ended = false;
            if (aliveCount == 0)
            {
                ended = true;
                LastWinnerPlayerId = -1;
                LastWinnerTeam = -1;
            }
            else if (aliveCount == 1)
            {
                ended = true;
                LastWinnerPlayerId = firstAlive!.PlayerNr;
                LastWinnerTeam = firstAlive.State.Team;
            }
            else if (allSameTeam && firstAlive != null)
            {
                ended = true;
                LastWinnerPlayerId = firstAlive.PlayerNr;
                LastWinnerTeam = firstAlive.State.Team;
            }

            if (ended)
            {
                if (LastWinnerPlayerId >= 0)
                {
                    _winsByPlayer[LastWinnerPlayerId] = _winsByPlayer.GetValueOrDefault(LastWinnerPlayerId) + 1;
                }
                if (LastWinnerTeam > 0)
                {
                    _winsByTeam[LastWinnerTeam] = _winsByTeam.GetValueOrDefault(LastWinnerTeam) + 1;
                }

                bool matchDone = (LastWinnerPlayerId >= 0 && _winsByPlayer[LastWinnerPlayerId] >= RoundsToWin) ||
                                 (LastWinnerTeam > 0 && _winsByTeam[LastWinnerTeam] >= RoundsToWin);

                Phase = matchDone ? RoundPhase.MatchOver : RoundPhase.RoundOver;
                RoundEndTimer = 72; // 3 seconds at 24 Hz
                EmitEvent(SimEventKind.RoundEnded, matchDone ? "MATCH_OVER" : "ROUND_OVER", 0, 0,
                    actorId: LastWinnerPlayerId, param1: RoundNumber, param2: LastWinnerTeam);
            }
        }
        else if (Phase == RoundPhase.RoundOver)
        {
            RoundEndTimer--;
            if (RoundEndTimer <= 0)
            {
                RoundNumber++;
                ResetRound(startWithCountdown: true);
            }
        }
    }

    public void RemoveBodyImmediately(B2Body body)
    {
        if (body.IsDestroyed) return;
        World.RemoveObjectFromLists(body);
        if (body.UserData?.Payload is BodyData bd)
        {
            bd.Destroyed = true;
            bd.Hp = 0;
        }
        else if (body.UserData?.Payload is WeaponDropPayload wp)
        {
            wp.BodyData.Destroyed = true;
            wp.BodyData.Hp = 0;
        }
        World.DestroyBody(body);
    }

    public void EmitSound(string soundName, double x, double y)
    {
        if (string.IsNullOrWhiteSpace(soundName) || string.Equals(soundName, "NONE", StringComparison.OrdinalIgnoreCase))
            return;
        EmitEvent(SimEventKind.Sound, soundName, x, y);
    }

    public void EmitParticle(string name, double x, double y, double vx = 0, double vy = 0)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        EmitEvent(SimEventKind.Particle, name, x, y, vx, vy);
    }

    public void EmitEffect(string name, double x, double y)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        EmitEvent(SimEventKind.Effect, name, x, y);
    }

    public void EmitEvent(SimEventKind kind, string name, double x, double y, double vx = 0, double vy = 0, int actorId = -1, int targetId = -1, double param1 = 0, double param2 = 0)
    {
        _tickEvents.Add(new SimEvent
        {
            Tick = Tick,
            Kind = kind,
            Name = name,
            X = x,
            Y = y,
            VelX = vx,
            VelY = vy,
            ActorId = actorId,
            TargetId = targetId,
            Param1 = param1,
            Param2 = param2
        });
    }

    /// <summary>
    /// FNV-1a 64-bit hash over the complete deterministic simulation state for bit-exact parity tests.
    /// </summary>
    public ulong ComputeStateHash()
    {
        ulong h = 14695981039346656037UL;
        static ulong Mix(ulong hash, ulong val) => (hash ^ val) * 1099511628211UL;
        static ulong MixDouble(ulong hash, double d) => Mix(hash, (ulong)BitConverter.DoubleToInt64Bits(d == 0 ? 0.0 : d));

        h = Mix(h, (ulong)Tick);
        h = Mix(h, Rng.State);
        h = MixDouble(h, Slowmo.Slowmotion);

        for (int i = 0; i < _players.Count; i++)
        {
            var p = _players[i];
            h = Mix(h, (ulong)p.PlayerNr);
            h = MixDouble(h, p.PosX);
            h = MixDouble(h, p.PosY);
            h = MixDouble(h, p.State.AirVelocityX);
            h = MixDouble(h, p.State.AirVelocityY);
            h = MixDouble(h, p.State.Hp);
            h = Mix(h, (ulong)(p.State.OnGround ? 1U : 0U) | ((ulong)(p.State.Jumping ? 1U : 0U) << 1) | ((ulong)(p.State.Falling ? 1U : 0U) << 2));
            h = Mix(h, (ulong)(uint)(p.State.CurrentRangeWeapon?.Ammo ?? 0));
        }

        var dyn = World.AllDynamicObjectList;
        h = Mix(h, (ulong)dyn.Count);
        for (int i = 0; i < dyn.Count; i++)
        {
            var b = dyn[i];
            h = Mix(h, (ulong)(b.UserData?.IdNumber ?? 0));
            h = MixDouble(h, b.GetPosition().X);
            h = MixDouble(h, b.GetPosition().Y);
            h = MixDouble(h, b.GetAngle());
            if (b.UserData?.Payload is BodyData bd) h = MixDouble(h, bd.Hp);
        }

        h = HashSubsystems(h);
        return h;
    }

    /// <summary>
    /// Triggers an F9 user bug marker: dumps the last 120 ticks to JSONL and exports a .sfrep deterministic replay.
    /// </summary>
    public string? TriggerUserBugMarker(string logsDirectory, string? note = null)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        Directory.CreateDirectory(logsDirectory);
        string replayPath = Path.Combine(logsDirectory, $"repro_{stamp}.sfrep");
        Replay?.Save(replayPath, ComputeStateHash());

        if (Telemetry != null)
        {
            var ring = RingBuffer.SnapshotChronological();
            Telemetry.Log(Tick, "client", "USER_BUG_MARKER", TelemetrySeverity.Warn,
                data: new Dictionary<string, object?>
                {
                    ["note"] = note ?? "F9 user marker",
                    ["replayFile"] = Path.GetFileName(replayPath),
                    ["ringTicks"] = ring.Count,
                    ["stateHash"] = ComputeStateHash().ToString("X16"),
                    ["recentFrames"] = ring
                });
            Telemetry.Flush();
        }
        return replayPath;
    }

    private void CaptureRingBufferTick(InputButtons[] inputs)
    {
        var cap = RingBuffer.AcquireNextSlot();
        cap.Tick = Tick;
        cap.Slowmo = Slowmo.Slowmotion;
        cap.StateHash = (Telemetry != null || Replay != null) ? ComputeStateHash() : 0UL;
        cap.ActiveProjectiles = GetActiveProjectileCount();
        cap.ActiveFires = GetActiveFireCount();

        for (int i = 0; i < _players.Count; i++)
        {
            var p = _players[i];
            var ps = cap.RentPlayer(i);
            ps.Id = p.PlayerNr;
            ps.X = Math.Round(p.PosX, 4);
            ps.Y = Math.Round(p.PosY, 4);
            ps.AirVelX = Math.Round(p.State.AirVelocityX, 4);
            ps.AirVelY = Math.Round(p.State.AirVelocityY, 4);
            ps.Hp = Math.Round(p.State.Hp, 2);
            ps.OnGround = p.State.OnGround;
            ps.Jumping = p.State.Jumping;
            ps.Falling = p.State.Falling;
            ps.Climbing = p.State.Climbing;
            ps.Animation = p.Animation.CurrentAnimation;
            ps.Buttons = i < inputs.Length ? (ushort)inputs[i] : (ushort)0;
            cap.Players.Add(ps);
        }

        var dyn = World.DynamicObjectList;
        int dynLimit = Math.Min(dyn.Count, 32);
        for (int i = 0; i < dynLimit; i++)
        {
            var b = dyn[i];
            var bd = b.UserData?.Payload as BodyData;
            var bs = cap.RentBody(i);
            bs.Id = b.UserData?.IdNumber ?? 0;
            bs.Type = bd?.PremadeType ?? "OBJ";
            bs.X = Math.Round(b.GetPosition().X * B2Settings.PixelsPerMeter, 2);
            bs.Y = Math.Round(b.GetPosition().Y * B2Settings.PixelsPerMeter, 2);
            bs.Angle = Math.Round(b.GetAngle(), 3);
            bs.Hp = Math.Round(bd?.Hp ?? 0, 1);
            bs.OnFire = bd?.ObjectOnFire ?? false;
            cap.DynamicBodies.Add(bs);
        }
    }

    // Combat / Hazard subsystem hooks implemented in GameSimulation.Subsystems.cs (Phase 4)
    partial void InitializeSubsystems();
    partial void ResetSubsystems();
    partial void UpdateWeaponSpawns(double gameSpeed);
    partial void UpdateProjectiles(double gameSpeed);
    partial void UpdateFires(double gameSpeed);
    partial void UpdateExplosions(double gameSpeed);
    partial void ProcessDeconstructer();
    partial void UpdatePortals();
    private ulong HashSubsystems(ulong h) => HashSubsystemsCore(h);
    partial void HashSubsystemsHook(ref ulong h);
    private ulong HashSubsystemsCore(ulong h) { HashSubsystemsHook(ref h); return h; }
    private int GetActiveProjectileCount() { int c = 0; GetActiveProjectileCountHook(ref c); return c; }
    partial void GetActiveProjectileCountHook(ref int count);
    private int GetActiveFireCount() { int c = 0; GetActiveFireCountHook(ref c); return c; }
    partial void GetActiveFireCountHook(ref int count);

    /// <summary>
    /// 1:1 port of Code/Box2D/Dynamics/b2ContactListener.as:29-98:
    /// Applies Box2D collision impact damage (relSpeed >= 2.0) and shatters glass on dynamic impact.
    /// </summary>
    private sealed class SimulationContactListener : IB2ContactListener
    {
        private readonly GameSimulation _sim;
        private int _lastImpactLogTick = -1;
        private int _impactsLoggedThisTick;

        public SimulationContactListener(GameSimulation sim) => _sim = sim;

        public void OnContactAdded(B2ContactPoint point)
        {
            var b1 = point.Shape1.Body;
            var b2 = point.Shape2.Body;
            if (b1.IsDestroyed || b2.IsDestroyed) return;

            var v1 = b1.GetLinearVelocityFromWorldPoint(point.Position);
            var v2 = b2.GetLinearVelocityFromWorldPoint(point.Position);
            double dvx = v1.X - v2.X;
            double dvy = v1.Y - v2.Y;
            double relSpeed = Math.Sqrt(dvx * dvx + dvy * dvy);

            if (relSpeed >= 2.0)
            {
                if (_sim.Telemetry is { EnableVerboseContactLogging: true })
                {
                    if (_lastImpactLogTick != _sim.Tick)
                    {
                        _lastImpactLogTick = _sim.Tick;
                        _impactsLoggedThisTick = 0;
                    }
                    if (_impactsLoggedThisTick < 12)
                    {
                        _impactsLoggedThisTick++;
                        var b1Bd = b1.UserData?.Payload as BodyData;
                        var b2Bd = b2.UserData?.Payload as BodyData;
                        _sim.Telemetry.Log(_sim.Tick, "physics", "contact_impact", TelemetrySeverity.Info,
                            x: Math.Round(point.Position.X * B2Settings.PixelsPerMeter, 2),
                            y: Math.Round(point.Position.Y * B2Settings.PixelsPerMeter, 2),
                            data: new Dictionary<string, object?>
                            {
                                ["idA"] = b1.UserData?.IdNumber ?? -1,
                                ["typeA"] = b1Bd?.PremadeType ?? (b1.IsStatic() ? "STATIC" : "OBJ"),
                                ["idB"] = b2.UserData?.IdNumber ?? -1,
                                ["typeB"] = b2Bd?.PremadeType ?? (b2.IsStatic() ? "STATIC" : "OBJ"),
                                ["relSpeed"] = Math.Round(relSpeed, 2)
                            });
                    }
                }
                ApplyBodyImpact(b1, relSpeed);
                ApplyBodyImpact(b2, relSpeed);
            }

            if (!b1.IsStatic() && !b2.IsStatic())
            {
                if (b1.UserData?.Payload is BodyData bd1 && bd1.IsGlass)
                    bd1.ForceDestruction();
                if (b2.UserData?.Payload is BodyData bd2 && bd2.IsGlass)
                    bd2.ForceDestruction();
            }
        }

        public void OnContactResult(B2ContactResult result) { }

        private void ApplyBodyImpact(B2Body body, double relSpeed)
        {
            if (body.IsStatic() || body.IsDestroyed) return;
            body.WakeUp();
            if (body.UserData?.Payload is BodyData bd)
            {
                var mat = _sim.Content.GetMaterialOrDefault(bd.MaterialType);
                var posPx = body.GetPosition() * B2Settings.PixelsPerMeter;
                if (!string.IsNullOrWhiteSpace(mat.BounceImpactSound))
                {
                    _sim.EmitSound(mat.BounceImpactSound, posPx.X, posPx.Y);
                }
                if (relSpeed >= 2.0 && !string.IsNullOrWhiteSpace(mat.ImpactEffect))
                {
                    _sim.EmitParticle(mat.ImpactEffect, posPx.X, posPx.Y, 0, -0.4);
                }
                bd.ApplyImpactDamage(relSpeed);
            }
        }
    }
}
