using Superfighters.Content.Models;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Combat;

/// <summary>
/// 1:1 port of Code/Handler/WeaponSpawn.as + Code/Data/WeaponSpawnData.as:
/// Spawns weapons/items at map spawn points every 72 ticks using exact Flash weighted probabilities.
/// Also supports mod-added weapons via SpawnTableIndex.
/// </summary>
public sealed class WeaponSpawnManager
{
    private const double SpawnIntervalTicks = 72.0; // AS3: WeaponSpawn.as:22
    public const double WeaponDespawnTicks = 20.0 * 24.0; // AS3: WeaponSpawnData.as:35 (480 ticks = 20s)
    public const double WeaponBlinkTicks = 8.0 * 24.0;    // AS3: WeaponSpawnData.as:42 (last 192 ticks = 8s)

    // Exact 17 weights from AS3 WeaponSpawn.as:33-49
    private static readonly int[] DefaultSpawnWeights =
    {
        11, // 0: PISTOL
        9,  // 1: RIFLE
        7,  // 2: SHOTGUN
        2,  // 3: SNIPER
        2,  // 4: BAZOOKA
        4,  // 5: MOLOTOV
        6,  // 6: GRENADE
        5,  // 7: FLAMETHROWER
        2,  // 8: SWORD
        3,  // 9: MACHETE
        3,  // 10: AXE
        4,  // 11: SLOMO05
        3,  // 12: SLOMO10
        2,  // 13: PILLS
        2,  // 14: MEDKIT
        2,  // 15: MAGNUM
        6   // 16: UZI
    };

    private sealed class SpawnSlot
    {
        public WeaponSpawnPointDef Def { get; init; } = null!;
        public B2Body? LinkedWeapon { get; set; }
        public bool SkipThisOnce { get; set; }
        public double DespawnTimer { get; set; }
        public double BlinkTimer { get; set; }
        public bool BlinkDim { get; set; }
    }

    private readonly GameSimulation _sim;
    private readonly List<SpawnSlot> _slots = new();
    private readonly List<SpawnSlot> _availableScratch = new(16);
    private readonly List<int> _weightedPoolScratch = new(128);
    private readonly Dictionary<int, WeaponDef> _weaponsByTableIndex = new();
    private double _spawnTimer = SpawnIntervalTicks;

    public bool Enabled { get; set; } = true;

    public WeaponSpawnManager(GameSimulation sim)
    {
        _sim = sim;
        RebuildTable();
        Reset();
    }

    public void RebuildTable()
    {
        _weaponsByTableIndex.Clear();
        foreach (var w in _sim.Content.Weapons.Values)
        {
            if (w.SpawnTableIndex >= 0)
            {
                _weaponsByTableIndex[w.SpawnTableIndex] = w;
            }
        }
    }

    public void Reset()
    {
        _slots.Clear();
        _spawnTimer = SpawnIntervalTicks;
        foreach (var sp in _sim.MapRuntime.Map.WeaponSpawns)
        {
            _slots.Add(new SpawnSlot { Def = sp });
        }
    }

    public void Update(double gameSpeed)
    {
        if (!Enabled || _slots.Count == 0 || gameSpeed <= 0) return;

        // Update linked weapon despawn & blink status (AS3: WeaponSpawnData.as:42-98)
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            if (slot.LinkedWeapon != null)
            {
                if (slot.LinkedWeapon.IsDestroyed ||
                    (slot.LinkedWeapon.UserData?.Payload is WeaponDropPayload wpDestroyed && wpDestroyed.BodyData.Destroyed))
                {
                    slot.LinkedWeapon = null;
                    slot.SkipThisOnce = true;
                }
                else
                {
                    slot.DespawnTimer -= gameSpeed;
                    if (slot.LinkedWeapon.UserData?.Payload is WeaponDropPayload wp)
                    {
                        wp.BodyData.ObjectTimer = slot.DespawnTimer;
                        if (slot.DespawnTimer <= 0)
                        {
                            wp.BodyData.ForceDestruction();
                            slot.LinkedWeapon = null;
                            slot.SkipThisOnce = true;
                        }
                        else if (slot.DespawnTimer <= WeaponBlinkTicks)
                        {
                            slot.BlinkTimer += gameSpeed;
                            if (slot.BlinkTimer >= 8.0)
                            {
                                slot.BlinkTimer -= 8.0;
                                slot.BlinkDim = !slot.BlinkDim;
                            }
                            wp.BodyData.VisualAlpha = slot.BlinkDim ? 0.25 : 1.0;
                        }
                    }
                }
            }
        }

        _spawnTimer -= gameSpeed;
        if (_spawnTimer > 0) return;
        _spawnTimer = SpawnIntervalTicks;

        // Gather available slots (AS3: WeaponSpawn.as:78-91 — SkipThisOnce skips exactly one 72-tick wave)
        var available = _availableScratch;
        available.Clear();
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].LinkedWeapon == null)
            {
                if (_slots[i].SkipThisOnce)
                {
                    _slots[i].SkipThisOnce = false;
                }
                else
                {
                    available.Add(_slots[i]);
                }
            }
        }
        if (available.Count == 0) return;

        var chosenSlot = available[_sim.Rng.NextInt(0, available.Count)];

        // Build weighted candidate table (WeaponSpawn.as:94-122)
        var weightedPool = _weightedPoolScratch;
        weightedPool.Clear();
        for (int idx = 0; idx < chosenSlot.Def.Chances.Count && idx < DefaultSpawnWeights.Length; idx++)
        {
            if (chosenSlot.Def.Chances[idx] == 1 && _weaponsByTableIndex.ContainsKey(idx))
            {
                int weight = DefaultSpawnWeights[idx];
                for (int k = 0; k < weight; k++)
                    weightedPool.Add(idx);
            }
        }

        if (weightedPool.Count == 0) return;

        int pickedIndex = weightedPool[_sim.Rng.NextInt(0, weightedPool.Count)];
        if (!_weaponsByTableIndex.TryGetValue(pickedIndex, out var wpnDef)) return;

        var wpnInst = new WeaponInstance(wpnDef);
        var body = _sim.MapRuntime.SpawnWeaponPickup(wpnInst, chosenSlot.Def.X, chosenSlot.Def.Y, 0, 0);
        body.PutToSleep();
        chosenSlot.LinkedWeapon = body;
        chosenSlot.DespawnTimer = WeaponDespawnTicks;
        chosenSlot.BlinkTimer = 0;
        chosenSlot.BlinkDim = false;

        if (_sim.Telemetry != null)
        {
            _sim.Telemetry.Log(_sim.Tick, "combat", "weapon_spawned", TelemetrySeverity.Info,
                x: chosenSlot.Def.X, y: chosenSlot.Def.Y,
                data: new Dictionary<string, object?> { ["weapon"] = wpnDef.Id, ["ammo"] = wpnInst.Ammo });
        }
    }

    /// <summary>
    /// Helper for tests or scripted spawns to drop a specific weapon directly into the world.
    /// </summary>
    public B2Body? SpawnWeaponDirect(string weaponId, double xPx, double yPx, int? ammoOverride = null)
    {
        if (!_sim.Content.Weapons.TryGetValue(weaponId, out var def)) return null;
        var body = _sim.MapRuntime.SpawnWeaponPickup(new WeaponInstance(def, ammoOverride), xPx, yPx, 0, -0.5);
        return body;
    }
}
