using System.Numerics;
using Raylib_cs;
using Superfighters.Client.Rendering;
using Superfighters.Content;
using Superfighters.Core.AI;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Faithfully recreates the iconic 2011 Flash main menu live background battle (MenuMain.as:682 StartMenuGame):
/// spawns 2-6 Hard PathGrid AI bots in FFA or team skirmishes across all loaded maps,
/// automatically rotates arenas between rounds with a smooth noir fade, and shifts framing right
/// so the left-docked menu rail never hides the action.
/// </summary>
public sealed class MenuDemoController
{
    private const int MaxTicksPerDemoRound = 24 * 42; // 42s cap before refreshing arena

    private readonly GameContentRegistry _content;
    private readonly string[] _mapIds;
    private readonly RenderWorldState _renderState = new();
    private readonly CameraController _camCtrl = new();

    private GameSimulation? _sim;
    private CombatBotDriver? _botDriver;
    private double _accumulator;
    private double _fadeAlpha = 1.0; // fades 1 -> 0 after arena switch
    private int _mapCursor;
    private int _roundEndHoldTicks;
    private ulong _seedCounter;
    private bool _preloadedOnce;

    public bool Enabled { get; set; } = true;
    public string CurrentMapId { get; private set; } = "storage";
    public string CurrentMapDisplayName { get; private set; } = "STORAGE";
    public string CurrentMatchSummary { get; private set; } = string.Empty;
    public bool IsActive => Enabled && _sim != null;

    public MenuDemoController(GameContentRegistry content, ulong initialSeed = 0)
    {
        _content = content;
        _mapIds = content.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        if (_mapIds.Length == 0) _mapIds = new[] { "storage" };
        _seedCounter = initialSeed != 0 ? initialSeed : (ulong)Environment.TickCount64;
        // Start on Rooftops if available (iconic midnight skyline over live bots!), else first map
        int roofIdx = Array.FindIndex(_mapIds, m => m.Equals("rooftops", StringComparison.OrdinalIgnoreCase));
        _mapCursor = roofIdx >= 0 ? roofIdx : 0;
    }

    public void Stop()
    {
        _sim = null;
        _botDriver = null;
        _renderState.ClearParticles();
        _accumulator = 0;
        _roundEndHoldTicks = 0;
    }

    public void NextArena(FlashSpriteRenderer renderer, string? forceMapId = null)
    {
        if (!Enabled) return;

        string mapId;
        if (!string.IsNullOrWhiteSpace(forceMapId) && _content.Maps.ContainsKey(forceMapId))
        {
            mapId = forceMapId;
            int idx = Array.FindIndex(_mapIds, m => m.Equals(forceMapId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _mapCursor = (idx + 1) % _mapIds.Length;
        }
        else
        {
            mapId = _mapIds[_mapCursor % _mapIds.Length];
            _mapCursor = (_mapCursor + 1) % _mapIds.Length;
        }

        _seedCounter = _seedCounter * 6364136223846793005UL + 1442695040888963407UL;
        ulong seed = _seedCounter;
        var rng = new TickRng(seed ^ 0xDEADBEEF12345678UL);

        // Mirror MenuMain.as:688-711 randomized skirmish presets (2..6 fighters, FFA / 2v2 / 2v2v2)
        int preset = rng.NextInt(0, 5);
        int totalPlayers;
        int[] teams;
        string modeTag;
        switch (preset)
        {
            case 0:
                totalPlayers = 4;
                teams = new[] { 0, 0, 0, 0 };
                modeTag = "4 BOTS FFA";
                break;
            case 1:
                totalPlayers = 4;
                teams = new[] { 1, 1, 2, 2 };
                modeTag = "2v2 BOTS";
                break;
            case 2:
                totalPlayers = 5;
                teams = new[] { 0, 0, 0, 4, 4 };
                modeTag = "5 BOTS CAOS";
                break;
            case 3:
                totalPlayers = 6;
                teams = new[] { 1, 1, 2, 2, 3, 3 };
                modeTag = "2v2v2 BOTS";
                break;
            default:
                totalPlayers = 3;
                teams = new[] { 0, 0, 0 };
                modeTag = "3 BOTS FFA";
                break;
        }

        // Distinct randomized fighter skins (1..8)
        var skinPool = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 };
        var spawns = new List<PlayerSpawnConfig>(totalPlayers);
        for (int i = 0; i < totalPlayers; i++)
        {
            int pickIdx = rng.NextInt(0, skinPool.Count);
            int charIdx = skinPool[pickIdx];
            skinPool.RemoveAt(pickIdx);
            string name = _content.Characters.TryGetValue(charIdx, out var cd) ? cd.Name : $"Bot {i + 1}";
            spawns.Add(new PlayerSpawnConfig
            {
                PlayerId = i,
                Name = name,
                CharacterIndex = charIdx,
                Team = teams[i],
                IsBot = true
            });
        }

        var sim = new GameSimulation(_content, mapId, seed, telemetry: null, spawnDynamicObjects: true)
        {
            AutoManageRounds = false,
            GiveDefaultStartLoadout = true
        };
        sim.Rules.BotDifficulty = BotDifficultyPreset.Hard;
        sim.ConfigurePlayers(spawns, startWithCountdown: false);

        // Give 1-2 fighters an exciting bonus weapon so the menu background pops immediately
        string[] funGuns = { "SHOTGUN", "UZI", "RIFLE", "MAGNUM", "SNIPER", "FLAMETHROWER" };
        string[] funMelees = { "SWORD", "AXE", "MACHETE" };
        for (int i = 0; i < totalPlayers; i++)
        {
            var pl = sim.GetPlayer(i);
            if (pl == null) continue;
            if (rng.NextInt(0, 100) < 55) pl.GiveWeapon(funGuns[rng.NextInt(0, funGuns.Length)]);
            if (rng.NextInt(0, 100) < 45) pl.GiveWeapon(funMelees[rng.NextInt(0, funMelees.Length)]);
        }

        _sim = sim;
        _botDriver = new CombatBotDriver(seed ^ 0xA11CE55A551CUL, BotDifficultyPreset.Hard);
        CurrentMapId = mapId;
        CurrentMapDisplayName = _content.Maps.TryGetValue(mapId, out var md) && !string.IsNullOrWhiteSpace(md.MapName)
            ? md.MapName.ToUpperInvariant()
            : mapId.ToUpperInvariant();
        CurrentMatchSummary = modeTag;

        renderer.PreloadMatchAssets(sim.MapRuntime.Map, allCharacterFrames: !_preloadedOnce);
        _preloadedOnce = true;

        _renderState.ClearParticles();
        _camCtrl.Reset();
        _accumulator = 0;
        _roundEndHoldTicks = 0;
        _fadeAlpha = 0.85;

        // Warm up 10 ticks so props settle flush onto floors before first rendered frame
        for (int w = 0; w < 10; w++)
        {
            var inputs = _botDriver.ComputeInputs(_sim);
            _sim.Step(inputs);
        }
        _renderState.CapturePreviousBodies(_sim);
        _renderState.SyncFromSimulation(_sim, 1.0);
    }

    public void Update(double dt, FlashSpriteRenderer renderer)
    {
        if (!Enabled)
        {
            if (_sim != null) Stop();
            return;
        }

        if (_sim == null || _botDriver == null)
            NextArena(renderer);
        if (_sim == null || _botDriver == null) return;

        _fadeAlpha = Math.Max(0.0, _fadeAlpha - dt * 2.4);
        _accumulator = Math.Min(_accumulator + dt, GameSimulation.FixedTickSeconds * 3.0);

        int steps = 0;
        while (_accumulator >= GameSimulation.FixedTickSeconds && steps < 2)
        {
            _renderState.CapturePreviousBodies(_sim);
            var inputs = _botDriver.ComputeInputs(_sim);
            _sim.Step(inputs);
            _renderState.IngestSimEvents(_sim.LastTickEvents);
            _accumulator -= GameSimulation.FixedTickSeconds;
            steps++;

            if (CountLivingTeams(_sim) <= 1 || _sim.Tick >= MaxTicksPerDemoRound)
            {
                _roundEndHoldTicks++;
                if (_roundEndHoldTicks >= 42) // ~1.75s dramatic beat after KO before switching maps
                {
                    NextArena(renderer);
                    return;
                }
            }
        }

        _renderState.SyncFromSimulation(_sim, _accumulator / GameSimulation.FixedTickSeconds);
        _renderState.UpdateParticles(dt);
    }

    /// <summary>
    /// Advances a deterministic number of ticks immediately (used by --visual-audit).
    /// </summary>
    public void WarmupTicks(int ticks)
    {
        if (_sim == null || _botDriver == null) return;
        for (int i = 0; i < ticks; i++)
        {
            _renderState.CapturePreviousBodies(_sim);
            var inputs = _botDriver.ComputeInputs(_sim);
            _sim.Step(inputs);
            _renderState.IngestSimEvents(_sim.LastTickEvents);
            _renderState.UpdateParticles(GameSimulation.FixedTickSeconds);
        }
        _renderState.SyncFromSimulation(_sim, 1.0);
        _fadeAlpha = 0.0;
    }

    /// <summary>
    /// Draws the live background battle shifted toward the right viewport (when leftRailWidth > 0)
    /// and applies a crisp noir scrim + optional subtle scanlines so menu text stays razor legible.
    /// </summary>
    public void Draw(FlashSpriteRenderer renderer, int sw, int sh, double timeSec, int headerHeight, int leftRailWidth, bool heavyDim)
    {
        Raylib.ClearBackground(new Color(6, 7, 10, 255));

        if (!Enabled || _sim == null)
        {
            DrawStaticFallbackBackdrop(sw, sh, headerHeight, timeSec);
            return;
        }

        int viewW = Math.Max(320, sw - leftRailWidth);
        int viewH = Math.Max(220, sh - headerHeight);
        var cam = _camCtrl.ComputeCamera(_renderState, viewW, viewH, 1.0 / 60.0);
        cam.Offset = new Vector2(leftRailWidth + viewW * 0.5f, headerHeight + viewH * 0.5f);
        cam.Zoom = MathF.Max(cam.Zoom * 1.06f, 0.95f);

        Raylib.BeginMode2D(cam);
        renderer.DrawWorld(_renderState, timeSec);
        Raylib.EndMode2D();

        // Atmospheric dim layer (light on MainMenu so fight shines; deeper on submenus for clean contrast)
        byte baseDim = heavyDim ? (byte)155 : (byte)54;
        Raylib.DrawRectangle(0, headerHeight, sw, sh - headerHeight, new Color((byte)6, (byte)7, (byte)10, baseDim));

        if (leftRailWidth > 0)
        {
            // Smooth noir gradient scrim feathering outward from the left menu rail into the live fight
            Raylib.DrawRectangleGradientH(
                leftRailWidth - 4,
                headerHeight,
                Math.Min(210, sw - leftRailWidth),
                sh - headerHeight,
                new Color(6, 7, 10, 205),
                new Color(6, 7, 10, 0));
        }

        // Subtle bottom vignette for crisp footer readability
        Raylib.DrawRectangleGradientV(
            0, sh - 90, sw, 90,
            new Color(6, 7, 10, 0),
            new Color(6, 7, 10, 215));

        // Faint retro arcade scanlines over the background stage only (never on UI text!)
        for (int sy = headerHeight; sy < sh; sy += 4)
            Raylib.DrawLine(0, sy, sw, sy, new Color(0, 0, 0, heavyDim ? 28 : 22));

        // Arena switch fade
        if (_fadeAlpha > 0.01)
        {
            byte fa = (byte)Math.Clamp((int)(_fadeAlpha * 255.0), 0, 255);
            Raylib.DrawRectangle(0, headerHeight, sw, sh - headerHeight, new Color((byte)6, (byte)7, (byte)10, fa));
        }
    }

    private static void DrawStaticFallbackBackdrop(int sw, int sh, int headerHeight, double timeSec)
    {
        // Classic Flash midnight blue-to-ink gradient with minimal industrial grid lines
        Raylib.DrawRectangleGradientV(0, headerHeight, sw, sh - headerHeight,
            new Color(8, 12, 34, 255), new Color(5, 6, 9, 255));
        int offset = (int)(timeSec * 12.0) % 48;
        for (int x = -48 + offset; x < sw; x += 48)
            Raylib.DrawLine(x, headerHeight, x, sh, new Color(255, 255, 255, 7));
        for (int y = headerHeight; y < sh; y += 48)
            Raylib.DrawLine(0, y, sw, y, new Color(255, 255, 255, 7));
    }

    private static int CountLivingTeams(GameSimulation sim)
    {
        int soloAlive = 0;
        int teamMask = 0;
        for (int i = 0; i < sim.Players.Count; i++)
        {
            var p = sim.Players[i];
            if (p.State.Hp <= 0 || p.State.Gone || p.State.IgnoreMe) continue;
            if (p.State.Team <= 0) soloAlive++;
            else teamMask |= 1 << p.State.Team;
        }
        int teamsAlive = 0;
        while (teamMask != 0)
        {
            teamsAlive += teamMask & 1;
            teamMask >>= 1;
        }
        return soloAlive + teamsAlive;
    }
}
