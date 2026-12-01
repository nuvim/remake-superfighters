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
                else if (bd.PremadeType == "BARREL_EXPLOSIVE" || (bd.TriggersExplosion && !string.IsNullOrEmpty(bd.WreckType)))
                {
                    // AS3 MapPremadeItems.as:1015-1022 — BARREL_EXPLOSIVE -> BARREL_WRECK (burning, launched) + fire + explosion
                    _sim.EmitSound("FIREBURST", posPx.X, posPx.Y);
                    string wreckType = !string.IsNullOrEmpty(bd.WreckType) ? bd.WreckType : "BARREL_WRECK";
                    var wreckVel = new B2Vec2(vel.X + _sim.Rng.Range(-6.0, 6.0), vel.Y - 1.0);
                    double wreckAngVel = body.GetAngularVelocity() + _sim.Rng.Range(-2.0, 2.0);
                    var wreck = _sim.MapRuntime.SpawnPremadeObject(
                        wreckType,
                        body.GetPosition().X,
                        body.GetPosition().Y,
                        body.GetAngle(),
                        wreckAngVel,
                        isFixedLamp: false,
                        initialVelocity: wreckVel);
                    if (wreck != null)
                    {
                        _sim.Fires.AddFireToObject(wreck);
                    }
                    string fireType = !string.IsNullOrEmpty(bd.FireBurstType) ? bd.FireBurstType : "BARREL";
                    _sim.Fires.TriggerFireAt(fireType, posPx.X, posPx.Y);
                    _sim.Explosions.TriggerExplosionAt("BARREL_EXPLOSIVE", posPx.X, posPx.Y);
                }
                else if (bd.PremadeType == "BARREL_WRECK" || bd.TriggersExplosion)
                {
                    // AS3 MapPremadeItems.as:1065-1096 — BARREL_WRECK 2nd explosion -> BARREL_DEBRIS_01..03 + explosion
                    SpawnDebrisFor(body, bd, posPx.X, posPx.Y, vel);
                    _sim.Explosions.TriggerExplosionAt("BARREL_WRECK", posPx.X, posPx.Y);
                }
                else if (bd.PremadeType == "GASCAN" || (!bd.TriggersExplosion && !string.IsNullOrEmpty(bd.FireBurstType)))
                {
                    // AS3 MapPremadeItems.as:988-992 — GASCAN fireburst only, NO explosion shockwave!
                    string fireType = !string.IsNullOrEmpty(bd.FireBurstType) ? bd.FireBurstType : "GASCAN";
                    _sim.Fires.TriggerFireAt(fireType, posPx.X, posPx.Y);
                }
                else if (bd.PremadeType == "LAMP_1")
                {
                    // AS3 MapPremadeItems.as:932-951 — bustglass + ELECTRIC_SPARK + glass shards + sparks + LAMP_1_B
                    _sim.EmitSound("ELECTRIC_SPARK", posPx.X, posPx.Y);
                    _sim.EmitParticle("electric_spark", posPx.X, posPx.Y + 5.0);
                    for (int ox = -10; ox <= 10; ox += 5)
                    {
                        var wp = body.GetWorldPoint(new B2Vec2(ox / B2Settings.PixelsPerMeter, 0));
                        SpawnPremadeDebris("GLASS_SHARD_1", wp.X * B2Settings.PixelsPerMeter, wp.Y * B2Settings.PixelsPerMeter,
                            new B2Vec2(_sim.Rng.Range(-1.0, 1.0), _sim.Rng.Range(0.0, 1.0)), _sim.Rng.Range(0, Math.PI), bd.ObjectOnFire);
                        _sim.EmitParticle("spark", wp.X * B2Settings.PixelsPerMeter, wp.Y * B2Settings.PixelsPerMeter + 3.0);
                    }
                    _sim.MapRuntime.SpawnPremadeObject("LAMP_1_B", body.GetPosition().X, body.GetPosition().Y, 0, 0, isFixedLamp: true);
                }
                else if (bd.PremadeType == "HANGING_LAMP")
                {
                    _sim.EmitSound("BUSTGLASS", posPx.X, posPx.Y);
                    _sim.EmitSound("ELECTRIC_SPARK", posPx.X, posPx.Y);
                    _sim.EmitParticle("electric_spark", posPx.X, posPx.Y + 4.0);
                    _sim.MapRuntime.SpawnPremadeObject("HANGING_LAMP_B", body.GetPosition().X, body.GetPosition().Y, body.GetAngle(), body.GetAngularVelocity(), isFixedLamp: false, initialVelocity: vel);
                }
                else if (bd.PremadeType is "COMP" or "COMP_SCREEN")
                {
                    _sim.EmitParticle("explosion_circle", posPx.X, posPx.Y);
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

            if (!SpawnPremadeDebris(debrisName, xPx + ox, yPx + oy, new B2Vec2(vx, vy), angVel, bd.ObjectOnFire))
            {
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

                AttachDebrisLifecycle(debris, bd.ObjectOnFire);
            }
        }
    }

    private bool SpawnPremadeDebris(string premadeType, double xPx, double yPx, B2Vec2 vel, double angVel, bool carryFire)
    {
        if (_activeDebris.Count >= MaxActiveDebris) return false;
        string upper = premadeType.ToUpperInvariant();
        if (!_sim.Content.PremadeObjects.ContainsKey(upper)) return false;

        var debris = _sim.MapRuntime.SpawnPremadeObject(
            upper,
            xPx / B2Settings.PixelsPerMeter,
            yPx / B2Settings.PixelsPerMeter,
            angle: _sim.Rng.Range(0, Math.PI * 2),
            angularVelocity: angVel,
            isFixedLamp: false,
            initialVelocity: vel);

        AttachDebrisLifecycle(debris, carryFire);
        return debris != null;
    }

    private void AttachDebrisLifecycle(B2Body? debris, bool carryFire)
    {
        if (debris?.UserData?.Payload is not BodyData dbd) return;
        dbd.IsDebris = true;
        double life = 144.0; // ~6 seconds at 24 Hz (Flash fades debris after 240 ticks)
        dbd.UpdateFunction = (b, gameSpeed) =>
        {
            life -= gameSpeed;
            if (life <= 0)
            {
                _sim.QueueBodyDestruction(b);
            }
        };
        if (carryFire && dbd.CanBurn)
        {
            _sim.Fires.AddFireToObject(debris);
        }
        _activeDebris.Add(debris);
    }
}
