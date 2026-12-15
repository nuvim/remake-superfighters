using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Stage;

public sealed class RopeVisual
{
    public B2Body Body1 { get; init; } = null!;
    public B2Body Body2 { get; init; } = null!;
    public B2Vec2 LocalAnchor1 { get; init; }
    public B2Vec2 LocalAnchor2 { get; init; }
    public B2Joint Joint { get; init; } = null!;
}

public sealed class ElevatorRuntime
{
    public B2Body Body { get; init; } = null!;
    public double OriginX { get; init; }
    public double OriginY { get; init; }
    public double TravelMeters { get; init; }
    public double Speed { get; init; }
    public bool IsHorizontal { get; init; }
    public double Phase { get; set; }
}

public sealed class ButtonRuntime
{
    public string Id { get; init; } = string.Empty;
    public ButtonTriggerDef Def { get; init; } = null!;
    public B2Body Body { get; init; } = null!;
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Runtime level loader: converts MapDef + PremadeObjectDef + MaterialDef into live
/// Box2DFlash 2.0 bodies, joints, HitMask2D layers, elevators, hanging ropes, and spawns.
/// Mirrors Code/Handler/Maps.as + Code/Handler/MapPremadeItems.as.
/// </summary>
public sealed partial class MapRuntime
{
    private int _nextBodyId = 1;
    private readonly GameContentRegistry _content;
    private readonly Action<B2Body> _queueDestroy;

    public MapDef Map { get; }
    public B2World World { get; }
    public HitMask2D HitMask { get; }
    public DroppedItemPolicy ItemPolicy { get; set; } = DroppedItemPolicy.ClassicFlash();
    public List<RopeVisual> Ropes { get; } = new();
    public List<ElevatorRuntime> Elevators { get; } = new();
    public List<ButtonRuntime> Buttons { get; } = new();
    public HashSet<string> RemovedPathTags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, B2Body> NamedBodies { get; } = new(StringComparer.OrdinalIgnoreCase);

    public MapRuntime(MapDef map, GameContentRegistry content, Action<B2Body> queueDestroy)
    {
        Map = map;
        _content = content;
        _queueDestroy = queueDestroy;

        // AS3 GameMain.as: world bounds generous around 800x600 stage, gravity = (0, 10), doSleep = true
        var aabb = new B2AABB(new B2Vec2(-100, -100), new B2Vec2(200, 200));
        World = new B2World(aabb, new B2Vec2(0.0, 10.0), doSleep: true);
        HitMask = new HitMask2D { StrokeHalfWidthPx = 0.25 };
    }

    public int AllocateBodyId() => _nextBodyId++;

    public void Build(TickRng rng, bool spawnDynamicObjects = true)
    {
        Ropes.Clear();
        Elevators.Clear();
        Buttons.Clear();
        RemovedPathTags.Clear();
        NamedBodies.Clear();

        BuildStaticGeometry();

        if (!spawnDynamicObjects)
            return;

        BuildDynamicObjects(rng);
        BuildInteractiveFixtures();
    }

    private void BuildStaticGeometry()
    {
        // 1. Static GroundBoxes (Maps.as / MapPremadeItems.as:AddGroundBox)
        foreach (var gb in Map.GroundBoxes)
        {
            bool isCloud = gb.Tags.Contains("CLOUD");
            bool isLadder = gb.Tags.Contains("LADDER");
            bool allowCover = gb.Tags.Contains("COVER");
            var layer = isCloud ? HitLayer.Cloud : isLadder ? HitLayer.Ladder : HitLayer.World;

            var bDef = new B2BodyDef
            {
                Position = new B2Vec2(gb.X, gb.Y),
                Angle = gb.Angle
            };
            var body = World.CreateBody(bDef);

            var mat = _content.GetMaterialOrDefault(gb.Material);
            var sDef = new B2PolygonDef
            {
                Density = 0.0,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            sDef.SetAsBox(gb.RawWidth * 0.5, gb.RawHeight * 0.5);
            sDef.Filter.IsCloud = isCloud;
            if (isLadder)
            {
                sDef.Filter.CategoryBits = 0x0000;
                sDef.Filter.MaskBits = 0x0000;
            }
            else
            {
                sDef.Filter.CategoryBits = 1;
                sDef.Filter.MaskBits = 0xFFFF;
            }

            body.CreateShape(sDef);
            body.SetMassFromShapes();

            var data = new BodyData(99999, indestructible: true)
            {
                Body = body,
                PremadeType = "GROUND",
                MaterialType = mat.Type,
                CanBlockExplosions = !isCloud && !isLadder,
                CanBlockFire = !isCloud && !isLadder,
                BulletTransparent = isCloud || isLadder,
                LaserTransparent = isCloud || isLadder,
                AimTransparent = isCloud || isLadder,
                DrawShapeMC = false
            };

            body.UserData = new PhysicsBodyTag
            {
                IdNumber = AllocateBodyId(),
                TiltValue = gb.TiltValue,
                AllowCover = allowCover,
                IsCloud = isCloud,
                IsLadder = isLadder,
                DrawShapeMC = false,
                BulletTransparent = data.BulletTransparent,
                LaserTransparent = data.LaserTransparent,
                AimTransparent = data.AimTransparent,
                MaterialType = mat.Type,
                WidthPx = gb.WidthExpanded * B2Settings.PixelsPerMeter,
                HeightPx = gb.HeightExpanded * B2Settings.PixelsPerMeter,
                Payload = data
            };

            World.AddObjectToLists(body);
            HitMask.AddStaticBox(
                gb.X * B2Settings.PixelsPerMeter,
                gb.Y * B2Settings.PixelsPerMeter,
                gb.WidthExpanded * B2Settings.PixelsPerMeter,
                gb.HeightExpanded * B2Settings.PixelsPerMeter,
                gb.Angle,
                layer,
                gb.TiltValue,
                body);

            if (!string.IsNullOrWhiteSpace(gb.VarName))
                NamedBodies[gb.VarName] = body;
        }

        // 2. Static GroundPolygons (stairs / ramps with IncreaseCorners)
        foreach (var gp in Map.GroundPolygons)
        {
            bool isCloud = gp.Tags.Contains("CLOUD");
            bool isLadder = gp.Tags.Contains("LADDER");
            var layer = isCloud ? HitLayer.Cloud : isLadder ? HitLayer.Ladder : HitLayer.World;

            var bDef = new B2BodyDef
            {
                Position = new B2Vec2(gp.X, gp.Y),
                Angle = gp.Angle
            };
            var body = World.CreateBody(bDef);
            var mat = _content.GetMaterialOrDefault(gp.Material);

            var sDef = new B2PolygonDef
            {
                Density = 0.0,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            var rawVerts = gp.RawVertices.Select(v => new B2Vec2(v[0], v[1])).ToArray();
            if (rawVerts.Length >= 3)
            {
                sDef.SetVertices(rawVerts);
                sDef.Filter.IsCloud = isCloud;
                sDef.Filter.CategoryBits = 1;
                sDef.Filter.MaskBits = 0xFFFF;
                body.CreateShape(sDef);
                body.SetMassFromShapes();
            }

            var data = new BodyData(99999, indestructible: true)
            {
                Body = body,
                PremadeType = "STAIR",
                MaterialType = mat.Type,
                CanBlockExplosions = !isCloud,
                CanBlockFire = !isCloud,
                BulletTransparent = isCloud,
                DrawShapeMC = false
            };

            body.UserData = new PhysicsBodyTag
            {
                IdNumber = AllocateBodyId(),
                TiltValue = gp.TiltValue,
                IsCloud = isCloud,
                IsLadder = isLadder,
                DrawShapeMC = false,
                BulletTransparent = isCloud,
                MaterialType = mat.Type,
                Payload = data
            };

            World.AddObjectToLists(body);
            var expandedPx = gp.ExpandedVertices
                .Select(v => new[] { v[0] * B2Settings.PixelsPerMeter, v[1] * B2Settings.PixelsPerMeter })
                .ToList();
            HitMask.AddStaticPolygon(
                gp.X * B2Settings.PixelsPerMeter,
                gp.Y * B2Settings.PixelsPerMeter,
                gp.Angle,
                expandedPx,
                layer,
                gp.TiltValue,
                body);

            if (!string.IsNullOrWhiteSpace(gp.VarName))
                NamedBodies[gp.VarName] = body;
        }

        // 2b. Static GroundCircles (e.g. PoliceStation steel post cap, Maps.as:948)
        foreach (var gc in Map.GroundCircles)
        {
            var bDef = new B2BodyDef { Position = new B2Vec2(gc.X, gc.Y) };
            var body = World.CreateBody(bDef);
            var mat = _content.GetMaterialOrDefault(gc.Material);
            double radExp = gc.RadiusExpanded > 0 ? gc.RadiusExpanded : gc.RawRadius + 0.5 / 30.0;
            var cDef = new B2CircleDef
            {
                Radius = radExp,
                Density = 0.0,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            cDef.Filter.CategoryBits = 1;
            cDef.Filter.MaskBits = 0xFFFF;
            body.CreateShape(cDef);
            body.SetMassFromShapes();

            var data = new BodyData(99999, indestructible: true)
            {
                Body = body,
                PremadeType = "GROUND",
                MaterialType = mat.Type,
                CanBlockExplosions = true,
                CanBlockFire = true,
                DrawShapeMC = false
            };

            body.UserData = new PhysicsBodyTag
            {
                IdNumber = AllocateBodyId(),
                AllowCover = gc.Tags.Contains("COVER"),
                IsCircle = true,
                RadiusPx = radExp * B2Settings.PixelsPerMeter,
                WidthPx = radExp * 2.0 * B2Settings.PixelsPerMeter,
                HeightPx = radExp * 2.0 * B2Settings.PixelsPerMeter,
                MaterialType = mat.Type,
                Payload = data
            };

            World.AddObjectToLists(body);
            HitMask.AddStaticCircle(
                gc.X * B2Settings.PixelsPerMeter,
                gc.Y * B2Settings.PixelsPerMeter,
                radExp * B2Settings.PixelsPerMeter,
                HitLayer.World,
                body);

            if (!string.IsNullOrWhiteSpace(gc.VarName))
                NamedBodies[gc.VarName] = body;
        }
    }

    private void BuildDynamicObjects(TickRng rng)
    {
        // 3. Dynamic & Fixed Objects (MapPremadeItems.as)
        // Evaluate mutually-exclusive ConditionalGroup families.
        // Supports compound conditions separated by '|' (e.g. "lower_office|sub_left") for nested if/else branches in Rooftops/Backstreets.
        var chosenGroups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var groupFamilies = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Map.Objects.Count; i++)
        {
            string? cg = Map.Objects[i].ConditionalGroup;
            if (string.IsNullOrWhiteSpace(cg)) continue;
            foreach (string clause in cg.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int sep = clause.IndexOf('_');
                string family = sep > 0 ? clause[..sep] : clause;
                if (!groupFamilies.TryGetValue(family, out var list))
                {
                    list = new List<string>();
                    groupFamilies[family] = list;
                }
                if (!list.Contains(clause, StringComparer.OrdinalIgnoreCase))
                    list.Add(clause);
            }
        }
        foreach (var kv in groupFamilies)
        {
            chosenGroups[kv.Key] = kv.Value.Count == 1
                ? kv.Value[0]
                : kv.Value[rng.NextInt(0, kv.Value.Count)];
        }

        // Storage office_desk contains nested 50/50 COMP+COMP_SCREEN vs 2x PAPER (Maps.as:2389-2400)
        bool officeDeskUseComputer = rng.NextInt(0, 2) == 0;

        foreach (var obj in Map.Objects)
        {
            if (!string.IsNullOrWhiteSpace(obj.ConditionalGroup))
            {
                bool allowed = true;
                foreach (string clause in obj.ConditionalGroup.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    int sep = clause.IndexOf('_');
                    string family = sep > 0 ? clause[..sep] : clause;
                    if (chosenGroups.TryGetValue(family, out var selected) &&
                        !string.Equals(clause, selected, StringComparison.OrdinalIgnoreCase))
                    {
                        allowed = false;
                        break;
                    }
                }
                if (!allowed)
                    continue;

                if (string.Equals(obj.ConditionalGroup, "office_desk", StringComparison.OrdinalIgnoreCase))
                {
                    if (officeDeskUseComputer && string.Equals(obj.PrimaryType, "PAPER", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!officeDeskUseComputer &&
                        (string.Equals(obj.PrimaryType, "COMP", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(obj.PrimaryType, "COMP_SCREEN", StringComparison.OrdinalIgnoreCase)))
                        continue;
                }
            }

            string chosenType = obj.PrimaryType;
            if (obj.TypeOptions.Count > 1)
            {
                chosenType = obj.TypeOptions[rng.NextInt(0, obj.TypeOptions.Count)];
            }
            if (string.IsNullOrWhiteSpace(chosenType) || string.Equals(chosenType, "NONE", StringComparison.OrdinalIgnoreCase))
                continue;

            var body = SpawnPremadeObject(chosenType, obj.X, obj.Y, obj.Angle, obj.AngularVelocity, isFixedLamp: obj.IsFixedLamp);
            if (body != null && !string.IsNullOrWhiteSpace(obj.VarName))
            {
                NamedBodies[obj.VarName] = body;
            }
        }
    }

    private void BuildInteractiveFixtures()
    {
        // 4. Hanging Lamps (Maps.as: AddHangingLamp -> HANGING_LAMP)
        foreach (var hl in Map.HangingLamps)
        {
            double cx = hl.CeilX / B2Settings.PixelsPerMeter;
            double cy = hl.CeilY / B2Settings.PixelsPerMeter;
            double lenM = hl.LineLength / B2Settings.PixelsPerMeter;

            var pin = World.CreateBody(new B2BodyDef { Position = new B2Vec2(cx, cy) });
            var lamp = SpawnPremadeObject("HANGING_LAMP", cx, cy + lenM + (4.0 / B2Settings.PixelsPerMeter), 0, 0, isFixedLamp: false);
            if (lamp != null)
            {
                var dj = new B2DistanceJointDef();
                dj.Initialize(pin, lamp, new B2Vec2(cx, cy), new B2Vec2(cx, lamp.GetPosition().Y - (4.0 / B2Settings.PixelsPerMeter)));
                var joint = World.CreateJoint(dj);
                Ropes.Add(new RopeVisual { Body1 = pin, Body2 = lamp, LocalAnchor1 = dj.LocalAnchor1, LocalAnchor2 = dj.LocalAnchor2, Joint = joint });
            }
        }

        // 5. Hanging Crates (Maps.as: AddHangingCrate + CRATE_1..3 PathGrid removal on destruction)
        foreach (var hc in Map.HangingCrates)
        {
            if (!NamedBodies.TryGetValue(hc.CrateVarName, out var crate)) continue;
            var pos = crate.GetPosition();
            var pin = World.CreateBody(new B2BodyDef { Position = new B2Vec2(pos.X, hc.CeilY) });
            var dj = new B2DistanceJointDef();
            dj.Initialize(pin, crate, new B2Vec2(pos.X, hc.CeilY), new B2Vec2(pos.X, pos.Y - 0.25));
            var joint = World.CreateJoint(dj);
            Ropes.Add(new RopeVisual { Body1 = pin, Body2 = crate, LocalAnchor1 = dj.LocalAnchor1, LocalAnchor2 = dj.LocalAnchor2, Joint = joint });
            if (!string.IsNullOrWhiteSpace(hc.PathTag) && crate.UserData?.Payload is BodyData cbd)
            {
                string tagToRemove = hc.PathTag;
                var prevCb = cbd.OnDestruction;
                cbd.OnDestruction = b =>
                {
                    RemovedPathTags.Add(tagToRemove);
                    prevCb?.Invoke(b);
                };
            }
        }

        // 6. Glass Walls (Maps.as / MapPremadeItems.as:579-685 — SOLID_GLASS_01: h=3, HP=5, Res=(10,0.05,10,10), 2 revolute joints, IsThrowableFragile=true)
        foreach (var gw in Map.GlassWalls)
        {
            double midX = (gw.X1 + gw.X2) * 0.5;
            double midY = (gw.Y1 + gw.Y2) * 0.5;
            double dx = (gw.X2 - gw.X1) * B2Settings.PixelsPerMeter;
            double dy = (gw.Y2 - gw.Y1) * B2Settings.PixelsPerMeter;
            double lenPx = Math.Max(6.0, Math.Sqrt(dx * dx + dy * dy));
            double angle = Math.Atan2(dy, dx);

            var glass = SpawnCustomBox(
                "GLASS_WALL",
                midX, midY,
                lenPx, 3.0,
                angle,
                "GLASS",
                hp: 5,
                isStatic: false,
                isGlass: true,
                drawHitBox: true,
                playerFragile: true,
                bulletTransparent: false);

            if (glass != null)
            {
                if (glass.UserData?.Payload is BodyData gbd)
                {
                    gbd.SetResistance(10.0, 0.05, 10.0, 10.0);
                    gbd.Strength = 0;
                    gbd.Kickable = true;
                    gbd.KickPower = 1.4;
                    gbd.LaserTransparent = true;
                    gbd.LaserVisibleOnObject = true;
                    gbd.DestroySound = "GLASS_BREAK";
                }
                if (glass.UserData != null)
                {
                    glass.UserData.IsThrowableFragile = true;
                    glass.UserData.LaserTransparent = true;
                    glass.UserData.LaserVisibleOnObject = true;
                    glass.UserData.AllowCover = true;
                }
                // Pin both endpoints to ground (AS3 MapPremadeItems.as:650-685)
                var pin1 = World.CreateBody(new B2BodyDef { Position = new B2Vec2(gw.X1, gw.Y1) });
                var rj1 = new B2RevoluteJointDef();
                rj1.Initialize(pin1, glass, new B2Vec2(gw.X1, gw.Y1));
                World.CreateJoint(rj1);

                var pin2 = World.CreateBody(new B2BodyDef { Position = new B2Vec2(gw.X2, gw.Y2) });
                var rj2 = new B2RevoluteJointDef();
                rj2.Initialize(pin2, glass, new B2Vec2(gw.X2, gw.Y2));
                World.CreateJoint(rj2);
            }
        }

        // 7. Elevators (Storage lift: smooth kinematic oscillation with DrawCloudBox + IsElevator,
        //    zero gravity sag and zero post-player teleport gap so feet match Flash 2.75..3.80 px)
        foreach (var el in Map.Elevators)
        {
            if (!NamedBodies.TryGetValue(el.ObjectVarName, out var liftBody)) continue;
            liftBody.FixedRotation = true;
            liftBody.IsKinematic = true;
            liftBody.Mass = 0.0;
            liftBody.InvMass = 0.0;
            liftBody.I = 0.0;
            liftBody.InvI = 0.0;
            liftBody.LinearVelocity = B2Vec2.Zero;
            liftBody.AngularVelocity = 0.0;
            if (liftBody.UserData?.Payload is BodyData bd)
            {
                bd.IsElevator = true;
                bd.Indestructible = true;
                bd.DrawHitBox = false;
                bd.DrawCloudBox = true;
            }
            if (liftBody.UserData != null)
            {
                liftBody.UserData.DrawHitBox = false;
                liftBody.UserData.DrawCloudBox = true;
                liftBody.UserData.IsCloud = true;
            }
            for (int i = 0; i < liftBody.Shapes.Count; i++)
            {
                liftBody.Shapes[i].Filter.IsElevator = true;
                liftBody.Shapes[i].Filter.IsCloud = true;
            }

            Elevators.Add(new ElevatorRuntime
            {
                Body = liftBody,
                OriginX = liftBody.GetPosition().X,
                OriginY = liftBody.GetPosition().Y,
                TravelMeters = el.TravelPixels / B2Settings.PixelsPerMeter,
                Speed = el.Speed,
                IsHorizontal = el.IsHorizontal,
                Phase = 0
            });
        }

        // 8. Revolute Props (e.g. PoliceStation WINDMILL_PROPELLER, Maps.as:1271 AddRevoluteJoint)
        foreach (var rp in Map.RevoluteProps)
        {
            if (!NamedBodies.TryGetValue(rp.ObjectVarName, out var propBody)) continue;
            var pos = propBody.GetPosition();
            double ax = Math.Abs(rp.AnchorX) > 1e-6 || Math.Abs(rp.AnchorY) > 1e-6 ? rp.AnchorX : pos.X;
            double ay = Math.Abs(rp.AnchorX) > 1e-6 || Math.Abs(rp.AnchorY) > 1e-6 ? rp.AnchorY : pos.Y;
            var pin = World.CreateBody(new B2BodyDef { Position = new B2Vec2(ax, ay) });
            var rj = new B2RevoluteJointDef();
            rj.Initialize(pin, propBody, new B2Vec2(ax, ay));
            if (rp.EnableMotor)
            {
                rj.EnableMotor = true;
                rj.MotorSpeed = rp.MotorSpeed;
                rj.MaxMotorTorque = rp.MaxMotorTorque;
            }
            World.CreateJoint(rj);
            if (Math.Abs(rp.AngularVelocity) > 1e-6)
                propBody.SetAngularVelocity(rp.AngularVelocity);
        }

        // 9. Interactive Map Buttons (Maps.as:3241-3258, MapPremadeItems.as:630-646 — TestingFloor hatch triggers)
        foreach (var btnDef in Map.Buttons)
        {
            var bDef = new B2BodyDef
            {
                Position = new B2Vec2(btnDef.X, btnDef.Y),
                FixedRotation = true
            };
            var btnBody = World.CreateBody(bDef);
            var sDef = new B2PolygonDef
            {
                Density = 0.0,
                Friction = 0.5,
                Restitution = 0.1
            };
            sDef.SetAsBox(4.0 / (2.0 * B2Settings.PixelsPerMeter), 4.0 / (2.0 * B2Settings.PixelsPerMeter));
            sDef.Filter.CategoryBits = 2;
            sDef.Filter.MaskBits = 1;
            btnBody.CreateShape(sDef);
            btnBody.SetMassFromShapes();

            var data = new BodyData(40, indestructible: true)
            {
                Body = btnBody,
                PremadeType = "BUTTON_01",
                MaterialType = "METAL",
                BulletTransparent = true,
                LaserTransparent = true,
                AimTransparent = true,
                DrawHitBox = false,
                DrawShapeMC = false
            };

            btnBody.UserData = new PhysicsBodyTag
            {
                IdNumber = AllocateBodyId(),
                IsButton = true,
                WidthPx = 8,
                HeightPx = 8,
                MaterialType = "METAL",
                Payload = data
            };
            World.AddObjectToLists(btnBody);

            var runtimeBtn = new ButtonRuntime
            {
                Id = btnDef.Id,
                Def = btnDef,
                Body = btnBody,
                Enabled = true
            };
            Buttons.Add(runtimeBtn);
            if (!string.IsNullOrWhiteSpace(btnDef.Id))
                NamedBodies[btnDef.Id] = btnBody;
        }
    }

    /// <summary>
    /// Activates an enabled map button (e.g. TestingFloor btn_left / btn_right -> destroys hatch_left / hatch_right
    /// in both Box2D and HitMask2D, then wakes all stacked barrels/crates above the hatch so they drop immediately).
    /// </summary>
    public bool TryActivateButton(B2Body buttonBody, out ButtonRuntime? activated)
    {
        activated = null;
        ButtonRuntime? match = null;
        for (int i = 0; i < Buttons.Count; i++)
        {
            if (ReferenceEquals(Buttons[i].Body, buttonBody))
            {
                match = Buttons[i];
                break;
            }
        }
        if (match == null || !match.Enabled)
            return false;

        match.Enabled = false;
        activated = match;

        if (string.Equals(match.Def.Action, "DESTROY_BODY", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(match.Def.TargetVarName) &&
            NamedBodies.TryGetValue(match.Def.TargetVarName, out var target) &&
            !target.IsDestroyed)
        {
            var tPos = target.GetPosition();
            double halfW = ((target.UserData?.WidthPx ?? 68.0) * 0.5) / B2Settings.PixelsPerMeter;
            double halfH = ((target.UserData?.HeightPx ?? 14.0) * 0.5) / B2Settings.PixelsPerMeter;

            HitMask.RemoveStaticBody(target);
            World.DestroyBody(target);

            // Wake all sleeping dynamic props sitting on or stacked above the opened hatch
            var dynList = World.AllDynamicObjectList;
            for (int i = 0; i < dynList.Count; i++)
            {
                var db = dynList[i];
                if (db.IsDestroyed || !db.IsDynamic()) continue;
                var dp = db.GetPosition();
                if (Math.Abs(dp.X - tPos.X) <= halfW + 1.4 &&
                    dp.Y <= tPos.Y + halfH + 0.5 &&
                    dp.Y >= tPos.Y - 4.5)
                {
                    db.WakeUp();
                    if (Math.Abs(db.GetLinearVelocity().Y) < 0.05)
                        db.SetLinearVelocity(new B2Vec2(db.GetLinearVelocity().X, 0.15));
                }
            }
        }

        return true;
    }

    public void UpdateElevators(double gameSpeed)
    {
        double dt = 1.0 / (30.0 / Math.Max(0.01, gameSpeed));
        for (int i = 0; i < Elevators.Count; i++)
        {
            var el = Elevators[i];
            if (el.Body.IsDestroyed) continue;
            el.Phase += 0.025 * el.Speed * gameSpeed;
            double offset = (1.0 - Math.Cos(el.Phase)) * (el.TravelMeters * 0.5);
            el.Body.WakeUp();
            el.Body.SetAngularVelocity(0);
            if (el.IsHorizontal)
            {
                double targetX = el.OriginX - offset;
                double dx = targetX - el.Body.GetPosition().X;
                el.Body.SetLinearVelocity(new B2Vec2(dx / Math.Max(0.001, dt), 0));
                el.Body.SetXForm(new B2Vec2(targetX, el.OriginY), 0);
            }
            else
            {
                // Smooth crank curve starting flush at OriginY (0 tick-1 jump) and rising TravelMeters upward
                double targetY = el.OriginY - offset;
                double dy = targetY - el.Body.GetPosition().Y;
                el.Body.SetLinearVelocity(new B2Vec2(0, dy / Math.Max(0.001, dt)));
                el.Body.SetXForm(new B2Vec2(el.OriginX, targetY), 0);
            }
        }
    }

    public void CleanupBrokenRopes()
    {
        // Remove ropes whose attached body was destroyed
        for (int i = Ropes.Count - 1; i >= 0; i--)
        {
            if (Ropes[i].Body1.IsDestroyed || Ropes[i].Body2.IsDestroyed)
            {
                World.DestroyJoint(Ropes[i].Joint);
                Ropes.RemoveAt(i);
            }
        }
    }

}
