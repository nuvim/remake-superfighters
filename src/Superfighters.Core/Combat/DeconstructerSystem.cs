using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Combat;

/// <summary>
/// 1:1 port of Code/Handler/Deconstructer.as + MapPremadeItems.as onDestruction callbacks:
/// Handles queued Box2D body destruction, debris spawning, explosive barrel/gascan/grenade
/// detonation, and molotov fire spread.
/// </summary>
public sealed class DeconstructerSystem
{
    private const int MaxActiveDebris = 48;
    private readonly GameSimulation _sim;
    private readonly List<B2Body> _activeDebris = new();

    public DeconstructerSystem(GameSimulation sim) => _sim = sim;

    public void Reset() => _activeDebris.Clear();

    public void ProcessQueue(List<B2Body> queue)
    {
        // Clean references to already-destroyed debris
        for (int i = _activeDebris.Count - 1; i >= 0; i--)
        {
            if (_activeDebris[i].IsDestroyed) _activeDebris.RemoveAt(i);
        }

        if (queue.Count == 0) return;

        // Copy current batch because destruction callbacks (e.g. explosions) may enqueue more bodies for next tick
        var batch = new List<B2Body>(queue);
        queue.Clear();

        for (int i = 0; i < batch.Count; i++)
        {
            var body = batch[i];
            if (body.IsDestroyed) continue;

            var posPx = body.GetPosition() * B2Settings.PixelsPerMeter;
            var vel = body.GetLinearVelocity();
            var bd = body.UserData?.Payload as BodyData;

            if (bd != null)
            {
                if (bd.Destroyed) continue;

                // Remove from Box2D lists first so shockwave / fire rays don't self-occlude on destroyed body
                _sim.World.RemoveObjectFromLists(body);
                bd.Destroyed = true;

                // Sound & visual effects
                if (!string.IsNullOrWhiteSpace(bd.DestroySound))
                {
                    _sim.EmitSound(bd.DestroySound, posPx.X, posPx.Y);
                }
                else if (bd.IsGlass)
                {
                    _sim.EmitSound("GLASS_SHATTER", posPx.X, posPx.Y);
                }
                else if (bd.MaterialType == "WOOD")
                {
                    _sim.EmitSound("CRATE_BREAK", posPx.X, posPx.Y);
                }

                // Custom callback if registered
                bd.OnDestruction?.Invoke(body);

                // Special destruction behaviors (AS3: MapPremadeItems.as)
                if (bd.IsGrenade)
                {
                    _sim.Explosions.TriggerExplosionAt("GRENADE", posPx.X, posPx.Y);
                }
                else if (bd.IsMolotov)
                {
                    int ownerId = (int)bd.UserValues[0];
                    _sim.EmitSound("GLASS_SHATTER", posPx.X, posPx.Y);
                    _sim.Fires.TriggerFireAt("MOLOTOV", posPx.X, posPx.Y, ownerId);
                }
                else if (bd.IsExplosive || bd.PremadeType is "BARREL_EXPLOSIVE" or "GASCAN")
                {
                    string src = bd.PremadeType is "GASCAN" ? "GASCAN" : "BARREL_EXPLOSIVE";
                    _sim.Explosions.TriggerExplosionAt(src, posPx.X, posPx.Y);
                    _sim.Fires.TriggerFireAt(src, posPx.X, posPx.Y);
                }
                else if (!bd.IsDebris && !bd.IsWeaponDrop)
                {
                    SpawnDebrisFor(body, bd, posPx.X, posPx.Y, vel);
                }

                _sim.Telemetry?.Log(_sim.Tick, "physics", "object_destroyed", TelemetrySeverity.Info,
                    x: posPx.X, y: posPx.Y,
                    data: new Dictionary<string, object?>
                    {
                        ["type"] = bd.PremadeType,
                        ["material"] = bd.MaterialType,
                        ["lastDamageType"] = bd.LastDamageType
                    });
            }

            _sim.RemoveBodyImmediately(body);
        }
    }

    private void SpawnDebrisFor(B2Body source, BodyData bd, double xPx, double yPx, B2Vec2 vel)
    {
        if (_activeDebris.Count >= MaxActiveDebris) return;

        int pieceCount = bd.DebrisTypes.Count > 0 ? Math.Min(bd.DebrisTypes.Count, 4) : (bd.IsGlass ? 3 : 2);
        for (int k = 0; k < pieceCount; k++)
        {
            if (_activeDebris.Count >= MaxActiveDebris) break;

            string debrisName = k < bd.DebrisTypes.Count ? bd.DebrisTypes[k] : $"DEBRIS_{bd.MaterialType}_{k + 1}";
            double ox = _sim.Rng.Range(-4.0, 4.0);
            double oy = _sim.Rng.Range(-4.0, 4.0);
            double vx = vel.X * 0.5 + _sim.Rng.Range(-2.5, 2.5);
            double vy = vel.Y * 0.5 + _sim.Rng.Range(-3.0, -0.5);
            double angVel = _sim.Rng.Range(-8.0, 8.0);

            var debris = _sim.MapRuntime.SpawnCustomBox(
                debrisName,
                (xPx + ox) / B2Settings.PixelsPerMeter,
                (yPx + oy) / B2Settings.PixelsPerMeter,
                widthPx: bd.IsGlass ? 4.0 : 6.0,
                heightPx: 3.0,
                angle: _sim.Rng.Range(0, Math.PI * 2),
                materialName: bd.MaterialType,
                hp: 8,
                isStatic: false,
                isGlass: bd.IsGlass,
                drawHitBox: false,
                playerFragile: false,
                bulletTransparent: true,
                isDebris: true,
                initialVelocity: new B2Vec2(vx, vy),
                angularVelocity: angVel);

            if (debris?.UserData?.Payload is BodyData dbd)
            {
                double life = 96.0; // 4 seconds at 24 Hz
                dbd.UpdateFunction = (b, gameSpeed) =>
                {
                    life -= gameSpeed;
                    if (life <= 0)
                    {
                        _sim.QueueBodyDestruction(b);
                    }
                };
                if (bd.ObjectOnFire && dbd.CanBurn)
                {
                    _sim.Fires.AddFireToObject(debris);
                }
                _activeDebris.Add(debris);
            }
        }
    }
}
