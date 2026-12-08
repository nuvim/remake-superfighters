using Superfighters.Content;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Layer 4 Verification: 5,000+ tick headless soak/fuzz stress test on Storage with 4 active fighters
/// running stairs, diving crates, climbing ladders, firing all weapon classes, throwing explosives,
/// coupled directly to AnomalyWatchdog.
/// Fails on any exception, NAN_GUARD, PROJECTILE_TUNNEL, TUNNELING_TELEPORT, or OUT_OF_BOUNDS error.
/// </summary>
public sealed class SimulationSoakTests
{
    [Fact]
    public void Storage5200TicksFourFightersStressSoakHasZeroWatchdogErrors()
    {
        var reg = new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);
        var sim = new GameSimulation(reg, "storage", seed: 20261130UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = true,
            RoundsToWin = 99
        };

        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Soak1", CharacterIndex = 1, Team = 0 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Soak2", CharacterIndex = 3, Team = 0 },
            new PlayerSpawnConfig { PlayerId = 2, Name = "Soak3", CharacterIndex = 5, Team = 0 },
            new PlayerSpawnConfig { PlayerId = 3, Name = "Soak4", CharacterIndex = 7, Team = 0 }
        });

        string[] arsenal =
        {
            "PISTOL", "RIFLE", "UZI", "SHOTGUN", "MAGNUM", "SNIPER", "BAZOOKA", "FLAMETHROWER",
            "SWORD", "MACHETE", "AXE", "GRENADE", "MOLOTOV", "PILLS", "MEDKIT", "SLOMO05"
        };

        var driverRng = new TickRng(31415926UL);
        var dirByPlayer = new int[] { 1, -1, 1, -1 };

        const int totalTicks = 5200;
        for (int t = 0; t < totalTicks; t++)
        {
            // Periodically resupply fighters with random weapons from the full 18-item arsenal
            if (t % 120 == 5)
            {
                foreach (var p in sim.Players)
                {
                    if (p.State.Hp > 0 && !p.State.IgnoreMe)
                    {
                        p.GiveWeapon(arsenal[driverRng.NextInt(0, arsenal.Length)]);
                    }
                }
            }

            var frames = new InputFrame[sim.Players.Count];
            for (int i = 0; i < sim.Players.Count; i++)
            {
                var p = sim.Players[i];
                if (driverRng.NextInt(0, 28) == 0) dirByPlayer[i] = -dirByPlayer[i];

                InputButtons btn = dirByPlayer[i] > 0 ? InputButtons.Right : InputButtons.Left;
                if (driverRng.NextInt(0, 16) == 0) btn |= InputButtons.Jump;
                if (driverRng.NextInt(0, 12) == 0) btn |= InputButtons.Sprint;
                if (driverRng.NextInt(0, 18) == 0) btn |= InputButtons.Kneel;
                if (driverRng.NextInt(0, 14) == 0) btn |= InputButtons.Up;
                if (driverRng.NextInt(0, 18) == 0) btn |= InputButtons.Down;
                if (driverRng.NextInt(0, 10) == 0) btn |= InputButtons.Melee;
                if (driverRng.NextInt(0, 12) == 0) btn |= InputButtons.Fire;
                if (driverRng.NextInt(0, 30) == 0) btn |= InputButtons.Throw;
                if (driverRng.NextInt(0, 15) == 0) btn |= InputButtons.Pickup;
                if (driverRng.NextInt(0, 25) == 0) btn |= InputButtons.Powerup;

                frames[i] = new InputFrame(t, p.PlayerNr, btn);
            }

            sim.Step(frames);
        }

        var errors = sim.Watchdog.Records
            .Where(a => a.Severity == TelemetrySeverity.Error)
            .ToList();

        Assert.True(errors.Count == 0,
            $"Watchdog detected {errors.Count} ERROR(s) during 5,200-tick soak: " +
            string.Join(" | ", errors.Take(5).Select(e => $"[t={e.Tick} {e.Code}] {e.Message}")));

        Assert.DoesNotContain(sim.Watchdog.Records, a => a.Code == "NAN_GUARD");
        Assert.DoesNotContain(sim.Watchdog.Records, a => a.Code == "PROJECTILE_TUNNEL");
        Assert.DoesNotContain(sim.Watchdog.Records, a => a.Code == "TUNNELING_TELEPORT");
        Assert.DoesNotContain(sim.Watchdog.Records, a => a.Code == "OUT_OF_BOUNDS");
    }
}
