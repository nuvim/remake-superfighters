using Superfighters.Core.Combat;
using Superfighters.Core.Stage;

namespace Superfighters.Core.Simulation;

/// <summary>
/// Connects Phase 4 subsystems (Projectiles, Fires, Explosions, Deconstructer, WeaponSpawns, Portals)
/// into GameSimulation's exact 14-step 24 Hz pipeline.
/// </summary>
public sealed partial class GameSimulation
{
    public ProjectilesUpdater Projectiles { get; private set; } = null!;
    public FireSystem Fires { get; private set; } = null!;
    public ExplosionSystem Explosions { get; private set; } = null!;
    public DeconstructerSystem Deconstructer { get; private set; } = null!;
    public WeaponSpawnManager WeaponSpawns { get; private set; } = null!;
    public PortalSystem Portals { get; private set; } = null!;

    partial void InitializeSubsystems()
    {
        Projectiles = new ProjectilesUpdater(this);
        Fires = new FireSystem(this);
        Explosions = new ExplosionSystem(this);
        Deconstructer = new DeconstructerSystem(this);
        WeaponSpawns = new WeaponSpawnManager(this);
        Portals = new PortalSystem(this);
    }

    partial void ResetSubsystems()
    {
        Projectiles.Reset();
        Fires.Reset();
        Explosions.Reset();
        Deconstructer.Reset();
        WeaponSpawns.Reset();
        Portals.Reset();
    }

    partial void UpdateWeaponSpawns(double gameSpeed) => WeaponSpawns.Update(gameSpeed);
    partial void UpdateProjectiles(double gameSpeed) => Projectiles.Update(gameSpeed);
    partial void UpdateFires(double gameSpeed) => Fires.Update(gameSpeed);
    partial void UpdateExplosions(double gameSpeed) => Explosions.Update(gameSpeed);
    partial void ProcessDeconstructer() => Deconstructer.ProcessQueue(_destroyQueue);
    partial void UpdatePortals() => Portals.Update();

    partial void HashSubsystemsHook(ref ulong h)
    {
        static ulong Mix(ulong hash, ulong val) => (hash ^ val) * 1099511628211UL;
        static ulong MixDouble(ulong hash, double d) => Mix(hash, (ulong)BitConverter.DoubleToInt64Bits(d == 0 ? 0.0 : d));

        var projs = Projectiles.Projectiles;
        h = Mix(h, (ulong)projs.Count);
        for (int i = 0; i < projs.Count; i++)
        {
            h = Mix(h, (ulong)projs[i].Id);
            h = MixDouble(h, projs[i].PosX);
            h = MixDouble(h, projs[i].PosY);
            h = MixDouble(h, projs[i].Angle);
        }

        var rockets = Projectiles.Rockets;
        h = Mix(h, (ulong)rockets.Count);
        for (int i = 0; i < rockets.Count; i++)
        {
            h = Mix(h, (ulong)rockets[i].Id);
            h = MixDouble(h, rockets[i].PosX);
            h = MixDouble(h, rockets[i].PosY);
            h = MixDouble(h, rockets[i].Angle);
        }

        var fires = Fires.Nodes;
        h = Mix(h, (ulong)fires.Count);
        for (int i = 0; i < fires.Count; i++)
        {
            h = Mix(h, (ulong)fires[i].Id);
            h = MixDouble(h, fires[i].PosX);
            h = MixDouble(h, fires[i].PosY);
            h = MixDouble(h, fires[i].BurnTimer);
        }
    }

    partial void GetActiveProjectileCountHook(ref int count)
    {
        count = Projectiles.Projectiles.Count + Projectiles.Rockets.Count;
    }

    partial void GetActiveFireCountHook(ref int count)
    {
        count = Fires.Nodes.Count;
    }
}
