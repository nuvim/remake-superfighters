using Superfighters.Content;
using Superfighters.Core.Simulation;
using Xunit;

namespace Superfighters.Tests;

/// <summary>
/// Layer 2 Verification: Bit-exact determinism over 2,000 ticks across two independent GameSimulation instances
/// running identical combat, movement, weapon, throwable, fire, and Box2D dynamic physics inputs on Storage.
/// </summary>
public sealed class DeterminismTests
{
    [Fact]
    public void TwoIndependentSimulationsStayBitIdenticalFor2000Ticks()
    {
        var reg = new ModLoader().Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);

        var simA = CreateTestSim(reg);
        var simB = CreateTestSim(reg);

        var inputRng = new TickRng(99887766UL);

        for (int tick = 0; tick < 2000; tick++)
        {
            var inputs = new InputFrame[2];
            for (int p = 0; p < 2; p++)
            {
                InputButtons btns = InputButtons.None;
                int pattern = inputRng.NextInt(0, 100);
                if (pattern < 35) btns |= InputButtons.Right;
                else if (pattern < 70) btns |= InputButtons.Left;
                if (inputRng.NextInt(0, 100) < 12) btns |= InputButtons.Jump;
                if (inputRng.NextInt(0, 100) < 10) btns |= InputButtons.Sprint;
                if (inputRng.NextInt(0, 100) < 8) btns |= InputButtons.Kneel;
                if (inputRng.NextInt(0, 100) < 15) btns |= InputButtons.Melee;
                if (inputRng.NextInt(0, 100) < 14) btns |= InputButtons.Fire;
                if (inputRng.NextInt(0, 100) < 5) btns |= InputButtons.Throw;
                if (inputRng.NextInt(0, 100) < 10) btns |= InputButtons.Pickup;
                if (inputRng.NextInt(0, 100) < 4) btns |= InputButtons.Powerup;

                inputs[p] = new InputFrame(tick, p, btns);
            }

            simA.Step(inputs);
            simB.Step(inputs);

            if (tick == 499 || tick == 999 || tick == 1499 || tick == 1999)
            {
                ulong hashA = simA.ComputeStateHash();
                ulong hashB = simB.ComputeStateHash();
                Assert.Equal(hashA, hashB);
            }
        }

        Assert.Equal(simA.ComputeStateHash(), simB.ComputeStateHash());
        Assert.Equal(simA.Rng.State, simB.Rng.State);
        Assert.Equal(simA.RoundNumber, simB.RoundNumber);
        Assert.Equal(simA.World.AllDynamicObjectList.Count, simB.World.AllDynamicObjectList.Count);
        for (int i = 0; i < simA.Players.Count; i++)
        {
            Assert.Equal(simA.Players[i].PosX, simB.Players[i].PosX);
            Assert.Equal(simA.Players[i].PosY, simB.Players[i].PosY);
            Assert.Equal(simA.Players[i].State.Hp, simB.Players[i].State.Hp);
        }
    }

    private static GameSimulation CreateTestSim(GameContentRegistry reg)
    {
        var sim = new GameSimulation(reg, "storage", seed: 424242UL, spawnDynamicObjects: true)
        {
            AutoManageRounds = true,
            RoundsToWin = 99
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig { PlayerId = 0, Name = "Alpha", CharacterIndex = 1, Team = 1 },
            new PlayerSpawnConfig { PlayerId = 1, Name = "Beta", CharacterIndex = 2, Team = 2 }
        });
        sim.GetPlayer(0)!.GiveWeapon("RIFLE");
        sim.GetPlayer(0)!.GiveWeapon("GRENADE");
        sim.GetPlayer(1)!.GiveWeapon("SHOTGUN");
        sim.GetPlayer(1)!.GiveWeapon("SWORD");
        return sim;
    }
}
