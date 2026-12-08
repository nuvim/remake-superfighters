using Superfighters.Content;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;
using Xunit;
using Xunit.Abstractions;

namespace Superfighters.Tests;

public sealed class Box2DTests
{
    [Fact]
    public void CrateFallsUnderGravityAndRestsOnStaticFloor()
    {
        var world = new B2World(new B2AABB(new B2Vec2(-100, -100), new B2Vec2(100, 100)), new B2Vec2(0, 10), doSleep: true);

        // Static floor at y=10m (300px), height=1m
        var floorDef = new B2BodyDef { Position = new B2Vec2(0, 10.0) };
        var floor = world.CreateBody(floorDef);
        var floorShape = new B2PolygonDef { Density = 0, Friction = 0.5, Restitution = 0.2 };
        floorShape.SetAsBox(20.0, 0.5);
        floor.CreateShape(floorShape);
        floor.SetMassFromShapes();

        // Dynamic crate at y=5m, 15x15 px (0.25m half-extents)
        var crateDef = new B2BodyDef { Position = new B2Vec2(0, 5.0) };
        var crate = world.CreateBody(crateDef);
        var crateShape = new B2PolygonDef { Density = 3.0, Friction = 0.6, Restitution = 0.3 };
        crateShape.SetAsBox(15.0 / 60.0, 15.0 / 60.0);
        crate.CreateShape(crateShape);
        crate.SetMassFromShapes();

        for (int t = 0; t < 180; t++)
        {
            world.Step(1.0 / 30.0, 20);
        }

        // Floor top is y=9.5m, crate half-height is 0.25m -> resting center y = 9.25m
        Assert.InRange(crate.GetPosition().Y, 9.20, 9.30);
        Assert.True(Math.Abs(crate.GetLinearVelocity().Y) < 0.05);
        Assert.True(crate.GetPosition().IsValid());
    }

    [Fact]
    public void TwoStackedCratesRemainStableWithoutNanOrTunneling()
    {
        var world = new B2World(new B2AABB(new B2Vec2(-100, -100), new B2Vec2(100, 100)), new B2Vec2(0, 10), doSleep: true);

        var floor = world.CreateBody(new B2BodyDef { Position = new B2Vec2(0, 10.0) });
        var floorShape = new B2PolygonDef { Density = 0, Friction = 0.5, Restitution = 0.1 };
        floorShape.SetAsBox(20.0, 0.5);
        floor.CreateShape(floorShape);
        floor.SetMassFromShapes();

        B2Body SpawnCrate(double y)
        {
            var b = world.CreateBody(new B2BodyDef { Position = new B2Vec2(0, y) });
            var s = new B2PolygonDef { Density = 3.0, Friction = 0.6, Restitution = 0.1 };
            s.SetAsBox(0.25, 0.25);
            b.CreateShape(s);
            b.SetMassFromShapes();
            return b;
        }

        var bottom = SpawnCrate(9.20);
        var top = SpawnCrate(8.60);

        for (int t = 0; t < 240; t++)
            world.Step(1.0 / 30.0, 20);

        Assert.InRange(bottom.GetPosition().Y, 9.20, 9.30);
        Assert.InRange(top.GetPosition().Y, 8.70, 8.80);
        Assert.True(top.GetPosition().Y < bottom.GetPosition().Y - 0.45);
    }

    [Fact]
    public void CloudPlatformAllowsUpwardPassAndBlocksDownwardFall()
    {
        var world = new B2World(new B2AABB(new B2Vec2(-100, -100), new B2Vec2(100, 100)), new B2Vec2(0, 10), doSleep: false);

        // Horizontal CLOUD platform at y=5.0m
        var cloud = world.CreateBody(new B2BodyDef { Position = new B2Vec2(0, 5.0) });
        var cloudShape = new B2PolygonDef { Density = 0, Friction = 0.4, Restitution = 0.1 };
        cloudShape.SetAsBox(5.0, 0.05);
        cloudShape.Filter.IsCloud = true;
        cloud.CreateShape(cloudShape);
        cloud.SetMassFromShapes();

        // Launch crate upward from below cloud (y=6.5, vy=-10)
        var crate = world.CreateBody(new B2BodyDef { Position = new B2Vec2(0, 6.5) });
        var cs = new B2PolygonDef { Density = 3.0, Friction = 0.6, Restitution = 0.1 };
        cs.SetAsBox(0.25, 0.25);
        crate.CreateShape(cs);
        crate.SetMassFromShapes();
        crate.SetLinearVelocity(new B2Vec2(0, -10.0));

        double minY = 100;
        for (int t = 0; t < 150; t++)
        {
            world.Step(1.0 / 30.0, 20);
            if (crate.GetPosition().Y < minY) minY = crate.GetPosition().Y;
        }

        // Must pass ABOVE y=5.0 during ascent, then land and stay ON TOP of cloud (~4.70m)
        Assert.True(minY < 4.0, $"Crate should have risen above cloud (minY={minY})");
        Assert.InRange(crate.GetPosition().Y, 4.65, 4.80);
    }

    [Fact]
    public void DistanceAndPrismaticAndRevoluteJointsOperateDeterministically()
    {
        static (double lampX, double liftY) RunJointWorld()
        {
            var world = new B2World(new B2AABB(new B2Vec2(-100, -100), new B2Vec2(100, 100)), new B2Vec2(0, 10), doSleep: false);

            // Hanging lamp on DistanceJoint
            var lamp = world.CreateBody(new B2BodyDef { Position = new B2Vec2(4.0, 3.0) });
            var ls = new B2PolygonDef { Density = 1.0, Friction = 0.4 };
            ls.SetAsBox(0.2, 0.1);
            lamp.CreateShape(ls);
            lamp.SetMassFromShapes();

            var distDef = new B2DistanceJointDef();
            distDef.Initialize(world.GroundBody, lamp, new B2Vec2(4.0, 1.5), new B2Vec2(4.0, 2.9));
            world.CreateJoint(distDef);
            lamp.ApplyImpulse(new B2Vec2(0.5, 0), lamp.GetWorldCenter());

            // Storage elevator: Prismatic rail + Revolute motor + Distance rod (Maps.as:3552-3561)
            var lift = world.CreateBody(new B2BodyDef { Position = new B2Vec2(8.0, 8.0) });
            var liftShape = new B2PolygonDef { Density = 2.0, Friction = 0.4 };
            liftShape.SetAsBox(0.6, 0.12);
            lift.CreateShape(liftShape);
            lift.SetMassFromShapes();

            var pris = new B2PrismaticJointDef();
            pris.Initialize(world.GroundBody, lift, lift.GetPosition(), new B2Vec2(0, 1));
            world.CreateJoint(pris);

            var motor = world.CreateBody(new B2BodyDef { Position = new B2Vec2(8.0, 4.0) });
            var ms = new B2CircleDef { Density = 1.0, Radius = 1.0 };
            ms.Filter.CategoryBits = 8;
            ms.Filter.MaskBits = 8;
            motor.CreateShape(ms);
            motor.SetMassFromShapes();

            var rev = new B2RevoluteJointDef { EnableMotor = true, MotorSpeed = 1.0, MaxMotorTorque = 9999 };
            rev.Initialize(world.GroundBody, motor, motor.GetPosition());
            world.CreateJoint(rev);

            var rod = new B2DistanceJointDef();
            rod.Initialize(lift, motor, lift.GetPosition(), new B2Vec2(8.0, 5.0));
            world.CreateJoint(rod);

            for (int t = 0; t < 120; t++)
                world.Step(1.0 / 30.0, 20);

            return (lamp.GetPosition().X, lift.GetPosition().Y);
        }

        var r1 = RunJointWorld();
        var r2 = RunJointWorld();

        // Bit-identical determinism
        Assert.Equal(r1.lampX, r2.lampX);
        Assert.Equal(r1.liftY, r2.liftY);
        Assert.True(B2Math.IsValid(r1.lampX));
        Assert.True(B2Math.IsValid(r1.liftY));
        // Elevator actually moved upward from initial y=8.0
        Assert.True(r1.liftY < 7.8, $"Expected elevator to move up, got y={r1.liftY}");
    }

    [Fact]
    public void RaycastHitsClosestPolygonShape()
    {
        var world = new B2World(new B2AABB(new B2Vec2(-100, -100), new B2Vec2(100, 100)), new B2Vec2(0, 10));

        var wall = world.CreateBody(new B2BodyDef { Position = new B2Vec2(5.0, 5.0) });
        var ws = new B2PolygonDef { Density = 0 };
        ws.SetAsBox(0.5, 2.0);
        wall.CreateShape(ws);
        wall.SetMassFromShapes();

        bool hit = world.Raycast(new B2Vec2(0, 5.0), new B2Vec2(10.0, 5.0), out var res);
        Assert.True(hit);
        Assert.Equal(wall, res.Body);
        Assert.InRange(res.Point.X, 4.49, 4.51);
        Assert.InRange(res.Normal.X, -1.01, -0.99);
    }
}

public sealed class OracleHitmapParityTests
{
    private readonly ITestOutputHelper _output;

    public OracleHitmapParityTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void StorageHitMaskMatchesFlashOracleGoldenHitmaps()
    {
        var loader = new ModLoader();
        var reg = loader.Load(RepoPaths.ContentBase, null, RepoPaths.DecompiledAssets);
        var map = reg.Maps["storage"];

        var mask = new HitMask2D { StrokeHalfWidthPx = 0.25 };
        foreach (var b in map.GroundBoxes)
        {
            var layer = b.Tags.Contains("CLOUD") ? HitLayer.Cloud
                : b.Tags.Contains("LADDER") ? HitLayer.Ladder
                : HitLayer.World;
            mask.AddStaticBox(b.X * 30.0, b.Y * 30.0, b.WidthExpanded * 30.0, b.HeightExpanded * 30.0, b.Angle, layer, b.TiltValue);
        }
        foreach (var p in map.GroundPolygons)
        {
            var layer = p.Tags.Contains("CLOUD") ? HitLayer.Cloud
                : p.Tags.Contains("LADDER") ? HitLayer.Ladder
                : HitLayer.World;
            var vertsPx = p.ExpandedVertices.Select(v => new[] { v[0] * 30.0, v[1] * 30.0 }).ToList();
            mask.AddStaticPolygon(p.X * 30.0, p.Y * 30.0, p.Angle, vertsPx, layer, p.TiltValue);
        }

        double ladderAcc = CompareHitmap(Path.Combine(RepoPaths.GoldenDir, "hitmap_ladder.txt"), (x, y) => mask.HitTestLadder(x, y));
        double cloudAcc = CompareHitmap(Path.Combine(RepoPaths.GoldenDir, "hitmap_cloud.txt"), (x, y) => mask.HitTestCloud(x, y));
        double worldAcc = CompareHitmap(Path.Combine(RepoPaths.GoldenDir, "hitmap_world.txt"), (x, y) => mask.HitTestWorldOnly(x, y));

        _output.WriteLine($"[Oracle Hitmap Parity] Ladder={ladderAcc:F4}%, Cloud={cloudAcc:F4}%, World(static-only vs world+dyn)={worldAcc:F4}%");

        Assert.True(ladderAcc >= 99.90, $"Ladder hitmap parity too low: {ladderAcc:F4}%");
        Assert.True(cloudAcc >= 99.30, $"Cloud hitmap parity too low: {cloudAcc:F4}%");
        Assert.True(worldAcc >= 95.00, $"World hitmap parity too low: {worldAcc:F4}%");
    }

    private static double CompareHitmap(string goldenPath, Func<double, double, bool> tester)
    {
        long total = 0;
        long matched = 0;
        foreach (string line in File.ReadLines(goldenPath))
        {
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            int yy = int.Parse(line.AsSpan(0, colon));
            double py = yy * 0.5;
            ReadOnlySpan<char> row = line.AsSpan(colon + 1);
            for (int xx = 0; xx < row.Length; xx++)
            {
                bool expected = row[xx] == '1';
                bool actual = tester(xx * 0.5, py);
                if (actual == expected) matched++;
                total++;
            }
        }
        return total > 0 ? (matched * 100.0) / total : 0.0;
    }
}
