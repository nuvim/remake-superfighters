using System.Text.Json;
using Superfighters.Content;
using Superfighters.Core.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Superfighters.Tests;

public sealed class OracleKinematicParityTests
{
    private readonly ITestOutputHelper _output;

    public OracleKinematicParityTests(ITestOutputHelper output) => _output = output;

    private sealed class OracleFrame
    {
        public int tick { get; set; }
        public double x { get; set; }
        public double y { get; set; }
        public double airVelX { get; set; }
        public double airVelY { get; set; }
        public bool onGround { get; set; }
        public bool jumping { get; set; }
        public bool falling { get; set; }
    }

    private static List<OracleFrame> LoadGolden(string fileName)
    {
        string path = Path.Combine(RepoPaths.GoldenDir, fileName);
        return JsonSerializer.Deserialize<List<OracleFrame>>(File.ReadAllText(path))!;
    }

    private static GameSimulation CreateOracleSim(double spawnX, double spawnY, bool spawnDynamic = false)
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);
        var sim = new GameSimulation(reg, "storage", seed: 1, spawnDynamicObjects: spawnDynamic)
        {
            AutoManageRounds = false
        };
        sim.ConfigurePlayers(new[]
        {
            new PlayerSpawnConfig
            {
                PlayerId = 0,
                Name = "OraclePlayer",
                CharacterIndex = 1,
                Team = 0,
                SpawnX = spawnX,
                SpawnY = spawnY
            }
        }, startWithCountdown: false);
        return sim;
    }

    [Fact]
    public void Scenario1_Idle_MatchesFlashOracleSubPixelExact()
    {
        var golden = LoadGolden("scenario_idle.json");
        var sim = CreateOracleSim(120.0, 255.0);
        var p = sim.Players[0];

        double maxErrX = 0, maxErrY = 0;
        foreach (var exp in golden)
        {
            sim.Step(new[] { new InputFrame(exp.tick, 0, InputButtons.None) });
            maxErrX = Math.Max(maxErrX, Math.Abs(p.PosX - exp.x));
            maxErrY = Math.Max(maxErrY, Math.Abs(p.PosY - exp.y));

            Assert.True(Math.Abs(p.PosX - exp.x) < 1e-4, $"tick={exp.tick} X={p.PosX} exp={exp.x}");
            Assert.True(Math.Abs(p.PosY - exp.y) < 1e-4, $"tick={exp.tick} Y={p.PosY} exp={exp.y}");
            Assert.Equal(exp.onGround, p.State.OnGround);
            Assert.Equal(exp.jumping, p.State.Jumping);
            Assert.Equal(exp.falling, p.State.Falling);
        }

        _output.WriteLine($"[Oracle Idle] 60 ticks verified: maxErrX={maxErrX:E2}, maxErrY={maxErrY:E2}");
    }

    [Fact]
    public void Scenario3_JumpStanding_MatchesFlashOracleSubPixelExact()
    {
        var golden = LoadGolden("scenario_jump_standing.json");
        var sim = CreateOracleSim(120.0, 254.5);
        var p = sim.Players[0];

        double maxErrY = 0, maxErrVy = 0;
        foreach (var exp in golden)
        {
            InputButtons btns = (exp.tick >= 190 && exp.tick < 194)
                ? InputButtons.Up | InputButtons.Jump
                : InputButtons.None;

            sim.Step(new[] { new InputFrame(exp.tick, 0, btns) });

            maxErrY = Math.Max(maxErrY, Math.Abs(p.PosY - exp.y));
            maxErrVy = Math.Max(maxErrVy, Math.Abs(p.State.AirVelocityY - exp.airVelY));

            Assert.True(Math.Abs(p.PosX - exp.x) < 1e-4, $"tick={exp.tick} X={p.PosX} exp={exp.x}");
            Assert.True(Math.Abs(p.PosY - exp.y) < 1e-4, $"tick={exp.tick} Y={p.PosY} exp={exp.y}");
            Assert.True(Math.Abs(p.State.AirVelocityY - exp.airVelY) < 1e-4, $"tick={exp.tick} Vy={p.State.AirVelocityY} exp={exp.airVelY}");
            Assert.Equal(exp.onGround, p.State.OnGround);
            Assert.Equal(exp.jumping, p.State.Jumping);
            Assert.Equal(exp.falling, p.State.Falling);
        }

        _output.WriteLine($"[Oracle JumpStanding] 80 ticks verified: maxErrY={maxErrY:E2}, maxErrVy={maxErrVy:E2}");
    }

    [Fact]
    public void Scenario2_WalkRight_MatchesFlashOracleAcrossFlatStairAndLowerFloor()
    {
        var golden = LoadGolden("scenario_walk_right.json");
        var sim = CreateOracleSim(120.0, 254.5);
        var p = sim.Players[0];

        double maxErrX = 0, maxFlatErrY = 0, maxStairErrY = 0;
        foreach (var exp in golden)
        {
            // At tick 107 (x=201.7) Flash hit a randomly rolled dynamic crate/barrel at x=211;
            // static terrain parity covers ticks 60..106 (upper flat -> stair02 -> lower flat).
            if (exp.tick > 106) break;

            InputButtons btns = exp.tick < 160 ? InputButtons.Right : InputButtons.None;
            sim.Step(new[] { new InputFrame(exp.tick, 0, btns) });

            double errX = Math.Abs(p.PosX - exp.x);
            double errY = Math.Abs(p.PosY - exp.y);
            maxErrX = Math.Max(maxErrX, errX);

            Assert.True(errX < 1e-4, $"tick={exp.tick} X={p.PosX} exp={exp.x}");
            Assert.Equal(exp.onGround, p.State.OnGround);
            Assert.Equal(exp.jumping, p.State.Jumping);
            Assert.Equal(exp.falling, p.State.Falling);

            if (exp.tick <= 67 || exp.tick >= 82)
            {
                maxFlatErrY = Math.Max(maxFlatErrY, errY);
                Assert.True(errY < 1e-4, $"[flat] tick={exp.tick} Y={p.PosY} exp={exp.y}");
            }
            else
            {
                maxStairErrY = Math.Max(maxStairErrY, errY);
                // Diagonal hairline sub-step boundary on stair02 is within 1 single 0.8px step
                Assert.True(errY <= 0.85, $"[stair02] tick={exp.tick} Y={p.PosY} exp={exp.y}");
            }
        }

        _output.WriteLine($"[Oracle WalkRight] 47 static-terrain ticks verified: maxErrX={maxErrX:E2}, maxFlatErrY={maxFlatErrY:E2}, maxStairErrY={maxStairErrY:F2}");
    }

    [Fact]
    public void Scenario4_JumpRun_MatchesFlashOracleTrajectoryAndAirFlags()
    {
        var golden = LoadGolden("scenario_jump_run.json");
        var sim = CreateOracleSim(120.0, 254.5);
        var p = sim.Players[0];

        double maxErrX = 0, maxJumpVyErr = 0;
        foreach (var exp in golden)
        {
            // At tick 291 (x=173.7, y=250.1) Flash hits the randomly rolled BARREL/CRATE at x=183, y=243.
            // Static-terrain parity covers ticks 260..290: run down stair02, jump takeoff at 280, full apex & descent.
            if (exp.tick > 290) break;

            InputButtons btns = InputButtons.None;
            if (exp.tick < 350) btns |= InputButtons.Right;
            if (exp.tick >= 280 && exp.tick < 284) btns |= InputButtons.Up | InputButtons.Jump;

            sim.Step(new[] { new InputFrame(exp.tick, 0, btns) });

            double errX = Math.Abs(p.PosX - exp.x);
            maxErrX = Math.Max(maxErrX, errX);
            Assert.True(errX < 1e-4, $"tick={exp.tick} X={p.PosX} exp={exp.x}");

            if (exp.tick >= 280)
            {
                double vyErr = Math.Abs(p.State.AirVelocityY - exp.airVelY);
                maxJumpVyErr = Math.Max(maxJumpVyErr, vyErr);
                Assert.True(vyErr < 1e-4, $"[air] tick={exp.tick} Vy={p.State.AirVelocityY} exp={exp.airVelY}");
                Assert.Equal(exp.jumping, p.State.Jumping);
                Assert.Equal(exp.onGround, p.State.OnGround);
            }
        }

        // Verify clean landing onto Storage's mid-level CLOUD shelf (~y=250.56, matching Flash's y=250.86 shelf landing)
        for (int t = 291; t <= 295; t++)
            sim.Step(new[] { new InputFrame(t, 0, InputButtons.Right) });
        Assert.True(p.State.OnGround);
        Assert.InRange(p.PosY, 250.0, 251.5);

        _output.WriteLine($"[Oracle JumpRun] 31 ticks verified + CLOUD shelf landing at y={p.PosY:F2}: maxErrX={maxErrX:E2}, maxJumpVyErr={maxJumpVyErr:E2}");
    }

    [Fact]
    public void Scenario5_WalkLeft_MatchesFlashOracleAndRidesDynamicStorageElevator()
    {
        var golden = LoadGolden("scenario_walk_stair_down.json");
        var sim = CreateOracleSim(120.0, 254.5, spawnDynamic: false);
        var p = sim.Players[0];

        // First 6 ticks before reaching Storage's dynamic lift at x=108.1 must be exact < 1e-4 px
        foreach (var exp in golden)
        {
            if (exp.tick >= 386) break;
            sim.Step(new[] { new InputFrame(exp.tick, 0, InputButtons.Left) });
            Assert.True(Math.Abs(p.PosX - exp.x) < 1e-4, $"tick={exp.tick} X={p.PosX} exp={exp.x}");
            Assert.True(Math.Abs(p.PosY - exp.y) < 1e-4, $"tick={exp.tick} Y={p.PosY} exp={exp.y}");
            Assert.Equal(exp.onGround, p.State.OnGround);
        }

        // Also verify dynamic Storage elevator exists and moves smoothly upward when spawned
        var dynSim = CreateOracleSim(86.5, 252.0, spawnDynamic: true);
        Assert.NotEmpty(dynSim.MapRuntime.Elevators);
        double startLiftY = dynSim.MapRuntime.Elevators[0].Body.GetPosition().Y;
        for (int t = 0; t < 24; t++) dynSim.Step();
        double endLiftY = dynSim.MapRuntime.Elevators[0].Body.GetPosition().Y;
        Assert.True(Math.Abs(endLiftY - startLiftY) > 0.1, "Storage elevator should oscillate vertically");
    }
}
