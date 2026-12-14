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
public sealed class MapRuntime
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

        if (!spawnDynamicObjects)
            return;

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

    public B2Body? SpawnPremadeObject(
        string typeName,
        double xMeters,
        double yMeters,
        double angle = 0,
        double angularVelocity = 0,
        bool isFixedLamp = false,
        B2Vec2? initialVelocity = null)
    {
        string upper = typeName.ToUpperInvariant();
        _content.PremadeObjects.TryGetValue(upper, out var def);

        double rawW = def?.Width ?? 14;
        double rawH = def?.Height ?? 14;
        // AS3 MapPremadeItems.as:1706-1708 adds +1px to width & height before SetAsBox(w/60, h/60)
        double widthPx = rawW + 1.0;
        double heightPx = rawH + 1.0;
        string matName = def?.Material ?? "WOOD";
        var mat = _content.GetMaterialOrDefault(matName);

        bool isExplosive = def?.IsExplosive == true || upper is "BARREL_EXPLOSIVE" or "BARREL_WRECK" or "GASCAN";
        bool isExplosiveBarrel = def?.IsExplosiveBarrel == true || upper is "BARREL_EXPLOSIVE" or "GASCAN";
        bool triggersExplosion = def?.TriggersExplosion == true || upper is "BARREL_EXPLOSIVE" or "BARREL_WRECK";
        bool isTable = upper is "TABLE" or "TABLE_SMALL";
        bool isLamp = upper.StartsWith("LAMP", StringComparison.Ordinal) || upper.StartsWith("HANGING_LAMP", StringComparison.Ordinal);
        bool isDebris = upper.Contains("DEBRIS", StringComparison.Ordinal) || upper.StartsWith("GLASS_SHARD", StringComparison.Ordinal);
        bool isPaper = upper.StartsWith("PAPER", StringComparison.Ordinal);
        bool isGlass = upper.Contains("GLASS", StringComparison.Ordinal) || string.Equals(matName, "GLASS", StringComparison.OrdinalIgnoreCase);
        bool isLift = upper.Contains("LIFT", StringComparison.Ordinal) || upper.Contains("ELEVATOR", StringComparison.Ordinal);
        bool drawHitBox = def != null
            ? (def.DrawHitBox && !isLift && !def.PlayerTransparent)
            : (!isLamp && !isPaper && !isDebris && !isLift);
        bool drawCloudBox = isLift || (def?.IsCloud ?? false);
        ushort catBits = def != null ? def.CategoryBits : (ushort)(isDebris ? 4 : 2);
        ushort maskBits = def != null ? def.MaskBits : (ushort)(isDebris ? 1 : 0xFFFF);
        bool isGhost = def?.IsGhost ?? false;

        var bodyDef = new B2BodyDef
        {
            Position = new B2Vec2(xMeters, yMeters),
            Angle = angle,
            FixedRotation = def?.FixedRotation == true || isLift,
            LinearDamping = def?.LinearDamping ?? 0.0,
            AngularDamping = def?.AngularDamping ?? 0.0
        };
        var body = World.CreateBody(bodyDef);

        double density = isFixedLamp ? 0.0 : mat.Density;
        bool isCircleShape = false;
        double circleRadiusPx = 0.0;
        double tagWidthPx = widthPx;
        double tagHeightPx = heightPx;

        if (def != null && string.Equals(def.ShapeKind, "Circle", StringComparison.OrdinalIgnoreCase))
        {
            // AS3 MapPremadeItems.as:1990 expands circle radius by +0.5 px
            isCircleShape = true;
            circleRadiusPx = Math.Max(2.0, def.Radius) + 0.5;
            tagWidthPx = circleRadiusPx * 2.0;
            tagHeightPx = circleRadiusPx * 2.0;
            var cDef = new B2CircleDef
            {
                Radius = circleRadiusPx / B2Settings.PixelsPerMeter,
                Density = density,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            cDef.Filter.CategoryBits = catBits;
            cDef.Filter.MaskBits = maskBits;
            cDef.Filter.IsGhost = isGhost;
            body.CreateShape(cDef);
        }
        else if (def != null && string.Equals(def.ShapeKind, "Polygon", StringComparison.OrdinalIgnoreCase) &&
                 def.PolygonVerticesPx.Count >= 3 && def.PolygonVerticesPx.Count <= 8)
        {
            var pDef = new B2PolygonDef
            {
                Density = density,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            // AS3 MapPremadeItems.as:2743, 2807-2832 IncreaseCorners expands polygon vertices +-0.5 px outward
            var verts = ExpandPolygonVerticesMeters(def.PolygonVerticesPx, 0.5);
            pDef.SetVertices(verts);
            pDef.Filter.CategoryBits = catBits;
            pDef.Filter.MaskBits = maskBits;
            pDef.Filter.IsCloud = drawCloudBox;
            pDef.Filter.IsGhost = isGhost;
            body.CreateShape(pDef);
        }
        else
        {
            // widthPx / heightPx already include the Flash AddBox +1px expansion (lines 463-464)
            var pDef = new B2PolygonDef
            {
                Density = density,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            pDef.SetAsBox(tagWidthPx / 60.0, tagHeightPx / 60.0);
            pDef.Filter.CategoryBits = catBits;
            pDef.Filter.MaskBits = maskBits;
            pDef.Filter.IsCloud = drawCloudBox;
            pDef.Filter.IsGhost = isGhost;
            body.CreateShape(pDef);
        }

        if (!isFixedLamp)
            body.SetMassFromShapes();

        if (initialVelocity.HasValue)
            body.SetLinearVelocity(initialVelocity.Value);
        if (Math.Abs(angularVelocity) > 1e-9)
            body.SetAngularVelocity(angularVelocity);

        double maxHp = def?.MaxHp ?? (isExplosive ? 50 : 40);
        if (maxHp <= 0) maxHp = 40;
        double resImpact = def?.ResistanceImpact ?? 1.0;
        double resFire = def?.ResistanceFire ?? 1.0;
        double resBullet = def?.ResistanceBullet ?? 1.0;
        double resExplosion = def?.ResistanceExplosion ?? 1.0;
        bool indestructible = isLift || (def != null && !def.Destructible);

        var data = new BodyData(maxHp, resImpact, resFire, resBullet, resExplosion, indestructible)
        {
            Body = body,
            QueueDestroyCallback = _queueDestroy,
            PremadeType = upper,
            MaterialType = mat.Type,
            SpriteFolder = def?.SpriteFolder ?? string.Empty,
            DestroySound = def?.DestroySound ?? string.Empty,
            DebrisTypes = def?.DebrisTypes != null ? new List<string>(def.DebrisTypes) : new List<string>(),
            DrawHitBox = drawHitBox,
            DrawCloudBox = drawCloudBox,
            DrawShapeMC = true,
            IsGlass = isGlass,
            IsExplosive = isExplosive,
            IsExplosiveBarrel = isExplosiveBarrel,
            TriggersExplosion = triggersExplosion,
            FireBurstType = def?.FireBurstType ?? string.Empty,
            WreckType = def?.WreckType ?? string.Empty,
            CanBurn = def != null ? def.Flammable : (isExplosive || upper is "CRATE" or "TABLE" or "TABLE_SMALL" or "CHAIR" or "PAPER" or "PAPER_BOX"),
            CanCarryFire = def != null ? def.CanCarryFire : (isExplosive || upper is "CRATE" or "TABLE" or "CHAIR"),
            CanSmoke = def != null ? def.CanSmoke : true,
            OnlyBurnWhileWake = def?.OnlyBurnWhileWake ?? false,
            AffectedByExplosions = def != null ? (def.AffectedByExplosions && !isFixedLamp) : !isFixedLamp,
            CanBlockExplosions = def != null ? def.CanBlockExplosions : (upper is "CRATE" or "BARREL" or "FILECAB" or "COMPUTER" or "DESK"),
            CanBlockFire = def?.CanBlockFire ?? false,
            CanGibb = def?.CanGibb ?? false,
            CrushDamage = def?.CrushDamage ?? 0,
            PlayerFragile = def != null ? def.PlayerFragile : (isTable || isGlass || upper is "CHAIR" or "PAPER_BOX"),
            PlayerBounce = def?.PlayerBounce ?? false,
            Kickable = def != null ? (def.Kickable && !isFixedLamp && !isLift) : (!isFixedLamp && !isLift),
            KickPower = def != null ? def.KickPower : (isTable ? 0.95 : 1.0),
            KickWeightCalculation = def?.KickWeightCalculation ?? false,
            CanKnockDownPlayer = def != null ? def.CanKnockDownPlayer : (!isPaper && !isLamp),
            BulletTransparent = def != null ? def.BulletTransparent : isPaper,
            AimTransparent = def?.AimTransparent ?? isPaper,
            LaserTransparent = def?.LaserTransparent ?? isPaper,
            LaserVisibleOnObject = def != null ? def.LaserVisibleOnObject : !isPaper,
            Strength = def?.Strength ?? 10,
            IsElevator = isLift,
            IsDebris = isDebris,
            FireLifeSpan = def != null ? def.FireLifeSpan : (isExplosive ? 6.0 : 0.0),
            VisualFrame = upper == "HANGING_LAMP_B" ? 2 : 1
        };

        // AS3 MapPremadeItems.as:1046-1064 — BARREL_WRECK 6-tick invulnerable flight then arms (100 impact/bullet/explosion; fire=1 when sleeping)
        if (upper == "BARREL_WRECK")
        {
            data.ObjectTimer = 6.0;
            data.UpdateFunction = (b, gameSpeed) =>
            {
                if (data.ObjectTimer > 0)
                    data.ObjectTimer -= gameSpeed;
                if (data.ObjectTimer <= 0)
                {
                    if (b.IsSleeping())
                        data.SetResistance(100, 1, 100, 100);
                    else
                        data.SetResistance(100, 0, 100, 100);
                }
            };
        }

        double collH = isTable ? 5.0 : tagHeightPx;
        double collOffY = upper == "TABLE" ? -2.5 : upper == "TABLE_SMALL" ? -2.0 : 0.0;

        body.UserData = new PhysicsBodyTag
        {
            IdNumber = AllocateBodyId(),
            AllowCover = def != null ? def.AllowCover : (upper is "CRATE" or "BARREL" or "FILECAB" or "TABLE" or "DESK"),
            IsCloud = drawCloudBox,
            DrawHitBox = drawHitBox,
            DrawCloudBox = drawCloudBox,
            DrawShapeMC = true,
            IsGlass = isGlass,
            CanBurn = data.CanBurn,
            ResistanceFire = data.ResistanceFire,
            CanBeHazard = isExplosive,
            CanCarryFire = data.CanCarryFire,
            BulletTransparent = data.BulletTransparent,
            AimTransparent = data.AimTransparent,
            LaserTransparent = data.LaserTransparent,
            LaserVisibleOnObject = data.LaserVisibleOnObject,
            IsThrowableFragile = def?.IsThrowableFragile ?? false,
            IsThrowableObject = def?.IsThrowableObject ?? false,
            MaterialType = mat.Type,
            WidthPx = tagWidthPx,
            HeightPx = tagHeightPx,
            IsCircle = isCircleShape,
            RadiusPx = circleRadiusPx,
            CollisionBoxHeightPx = collH,
            CollisionBoxOffsetYPx = collOffY,
            OnForceDestruction = data.ForceDestruction,
            Payload = data
        };

        World.AddObjectToLists(body);
        return body;
    }

    private static B2Vec2[] ExpandPolygonVerticesMeters(IReadOnlyList<double[]> rawVertsPx, double expandPx)
    {
        // AS3 MapPremadeItems.as:2807-2832 IncreaseCorners: expand each vertex outward by +-0.5 px around origin
        var deduped = new List<B2Vec2>(rawVertsPx.Count);
        for (int i = 0; i < rawVertsPx.Count; i++)
        {
            double x = rawVertsPx[i][0];
            double y = rawVertsPx[i][1];
            double ex = x > 0 ? x + expandPx : x < 0 ? x - expandPx : x;
            double ey = y > 0 ? y + expandPx : y < 0 ? y - expandPx : y;
            var v = new B2Vec2(ex / B2Settings.PixelsPerMeter, ey / B2Settings.PixelsPerMeter);
            if (deduped.Count == 0 || (deduped[^1] - v).LengthSquared() > 1e-8)
                deduped.Add(v);
        }
        if (deduped.Count >= 2 && (deduped[0] - deduped[^1]).LengthSquared() <= 1e-8)
            deduped.RemoveAt(deduped.Count - 1);
        return deduped.ToArray();
    }

    public B2Body? SpawnCustomBox(
        string premadeType,
        double xMeters,
        double yMeters,
        double widthPx,
        double heightPx,
        double angle,
        string materialName,
        double hp,
        bool isStatic,
        bool isGlass = false,
        bool drawHitBox = true,
        bool playerFragile = false,
        bool bulletTransparent = false,
        bool isDebris = false,
        B2Vec2? initialVelocity = null,
        double angularVelocity = 0)
    {
        var mat = _content.GetMaterialOrDefault(materialName);
        var bodyDef = new B2BodyDef { Position = new B2Vec2(xMeters, yMeters), Angle = angle };
        var body = World.CreateBody(bodyDef);

        var pDef = new B2PolygonDef
        {
            Density = isStatic ? 0.0 : mat.Density,
            Friction = mat.Friction,
            Restitution = mat.Restitution
        };
        pDef.SetAsBox(widthPx / 60.0, heightPx / 60.0);
        pDef.Filter.CategoryBits = (ushort)(isDebris ? 4 : 2);
        pDef.Filter.MaskBits = (ushort)(isDebris ? 1 : 0xFFFF);
        body.CreateShape(pDef);
        if (!isStatic)
            body.SetMassFromShapes();
        if (initialVelocity.HasValue)
            body.SetLinearVelocity(initialVelocity.Value);
        if (Math.Abs(angularVelocity) > 1e-9)
            body.SetAngularVelocity(angularVelocity);

        var data = new BodyData(hp)
        {
            Body = body,
            QueueDestroyCallback = _queueDestroy,
            PremadeType = premadeType,
            MaterialType = mat.Type,
            DrawHitBox = drawHitBox,
            DrawShapeMC = true,
            IsGlass = isGlass,
            PlayerFragile = playerFragile,
            BulletTransparent = bulletTransparent,
            CanKnockDownPlayer = !isDebris,
            AffectedByExplosions = true,
            CanBurn = string.Equals(mat.Type, "WOOD", StringComparison.OrdinalIgnoreCase),
            IsDebris = isDebris
        };

        body.UserData = new PhysicsBodyTag
        {
            IdNumber = AllocateBodyId(),
            DrawHitBox = drawHitBox,
            DrawShapeMC = true,
            IsGlass = isGlass,
            CanBurn = data.CanBurn,
            ResistanceFire = data.ResistanceFire,
            BulletTransparent = bulletTransparent,
            MaterialType = mat.Type,
            WidthPx = widthPx,
            HeightPx = heightPx,
            OnForceDestruction = data.ForceDestruction,
            Payload = data
        };

        World.AddObjectToLists(body);
        return body;
    }

    public B2Body SpawnWeaponPickup(WeaponInstance weapon, double xPx, double yPx, double velX = 0, double velY = -1.0, double angularVelocity = 0.0)
    {
        var bodyDef = new B2BodyDef
        {
            Position = new B2Vec2(xPx / B2Settings.PixelsPerMeter, yPx / B2Settings.PixelsPerMeter)
        };
        var body = World.CreateBody(bodyDef);

        // AS3 MapPremadeItems.as:2100-2260 — dropped weapons use Metal material (D=10, F=0.4, R=0.1), cat=2, mask=1,
        // per-weapon convex polygon when available, snap upright on sleep, and fade out if Ammo <= 0.
        string wpnPremadeKey = "WPN_" + weapon.Id.ToUpperInvariant();
        _content.PremadeObjects.TryGetValue(wpnPremadeKey, out var wpnDef);
        var mat = _content.GetMaterialOrDefault("METAL");

        var pDef = new B2PolygonDef
        {
            Density = mat.Density,
            Friction = mat.Friction,
            Restitution = mat.Restitution
        };
        if (wpnDef != null && wpnDef.PolygonVerticesPx.Count >= 3 && wpnDef.PolygonVerticesPx.Count <= 8)
        {
            pDef.SetVertices(ExpandPolygonVerticesMeters(wpnDef.PolygonVerticesPx, 0.5));
        }
        else
        {
            pDef.SetAsBox(8.0 / 60.0, 5.0 / 60.0);
        }
        pDef.Filter.CategoryBits = 2;
        pDef.Filter.MaskBits = 1; // Collides with static world & clouds only (MapPremadeItems.as:2105)
        body.CreateShape(pDef);
        body.SetMassFromShapes();
        body.SetLinearVelocity(new B2Vec2(velX, velY));
        if (Math.Abs(angularVelocity) > 1e-9)
            body.SetAngularVelocity(angularVelocity);

        var data = new BodyData(10, 0, 0, 0, 0, indestructible: true)
        {
            Body = body,
            QueueDestroyCallback = _queueDestroy,
            PremadeType = "WEAPON_" + weapon.Id,
            MaterialType = "METAL",
            SpriteFolder = weapon.Properties.SpriteFolder,
            DrawHitBox = false,
            DrawShapeMC = true,
            IsWeaponDrop = true,
            BulletTransparent = true,
            AimTransparent = true,
            LaserTransparent = true,
            CanKnockDownPlayer = false
        };

        // AS3 MapPremadeItems.as:2210-2259 — sleep-snap upright & empty-weapon (Ammo <= 0) fade/cleanup
        // Driven by ItemPolicy (defaults = exact Flash 1:1; configurable for v2.0 persistent disarms)
        var policy = ItemPolicy ?? DroppedItemPolicy.ClassicFlash();
        int state = 0; // 0 = flying, 1 = landed/snapped, 2 = empty fading
        double emptySettle = 0;
        double landedAge = 0;
        double initialVx = velX;
        bool vxChanged = false;
        double fadeTimer = 0;
        data.UpdateFunction = (b, gameSpeed) =>
        {
            if (state == 0)
            {
                if (b.IsSleeping())
                {
                    state = 1;
                }
                else if (weapon.Category == WeaponCategory.Firearm && weapon.Ammo <= 0 && policy.EmptyFirearmFadeDurationTicks > 0)
                {
                    if (!vxChanged)
                    {
                        if (Math.Abs(b.GetLinearVelocity().X - initialVx) > 1e-4)
                            vxChanged = true;
                    }
                    else
                    {
                        emptySettle += gameSpeed;
                        if (emptySettle > policy.EmptyFirearmFadeDelayTicks)
                        {
                            state = 2;
                            fadeTimer = 0;
                        }
                    }
                }
            }
            else if (state == 1)
            {
                if (weapon.Category == WeaponCategory.Firearm && weapon.Ammo <= 0 && policy.DestroyEmptyFirearmOnSleep)
                {
                    data.ForceDestruction();
                    return;
                }
                b.SetXForm(new B2Vec2(b.GetPosition().X, b.GetPosition().Y - 4.0 / B2Settings.PixelsPerMeter), 0);
                b.PutToSleep();
                if (weapon.Category == WeaponCategory.Firearm && weapon.Ammo <= 0 && policy.EmptyFirearmFadeDurationTicks > 0)
                {
                    state = 3; // Persistent empty weapon timer (v2.0)
                    emptySettle = 0;
                }
                else if (policy.LoadedWeaponDespawnTicks > 0)
                {
                    state = 4; // Optional loaded weapon despawn timer
                    landedAge = 0;
                }
                else
                {
                    data.UpdateFunction = null;
                }
            }
            else if (state == 2)
            {
                double fadeDur = Math.Max(1.0, policy.EmptyFirearmFadeDurationTicks);
                fadeTimer += gameSpeed;
                data.VisualAlpha = Math.Clamp(1.0 - fadeTimer / fadeDur, 0.0, 1.0);
                if (fadeTimer >= fadeDur)
                {
                    data.ForceDestruction();
                }
            }
            else if (state == 3)
            {
                emptySettle += gameSpeed;
                if (emptySettle >= policy.EmptyFirearmFadeDelayTicks)
                {
                    state = 2;
                    fadeTimer = 0;
                }
            }
            else if (state == 4)
            {
                landedAge += gameSpeed;
                if (landedAge >= policy.LoadedWeaponDespawnTicks)
                {
                    state = 2;
                    fadeTimer = 0;
                }
            }
        };

        body.UserData = new PhysicsBodyTag
        {
            IdNumber = AllocateBodyId(),
            IsWeapon = true,
            DrawHitBox = false,
            DrawShapeMC = true,
            BulletTransparent = true,
            AimTransparent = true,
            LaserTransparent = true,
            MaterialType = "METAL",
            WidthPx = wpnDef?.Width ?? 12,
            HeightPx = wpnDef?.Height ?? 8,
            OnForceDestruction = data.ForceDestruction,
            Payload = new WeaponDropPayload(weapon, data)
        };

        World.AddObjectToLists(body);
        return body;
    }

    public B2Body SpawnThrowableBody(
        string throwType,
        double xPx,
        double yPx,
        double velX,
        double velY,
        int ownerPlayerId,
        double fuseTicks,
        int ignoreCoverId = -1,
        double angularVelocity = 10.0,
        Action<string, double, double>? onEmitParticle = null)
    {
        bool isMolotov = string.Equals(throwType, "MOLOTOV", StringComparison.OrdinalIgnoreCase);
        bool isGrenade = string.Equals(throwType, "GRENADE", StringComparison.OrdinalIgnoreCase);
        string premadeKey = isMolotov ? "MOLOTOV_THROWN" : "GRENADE_THROWN";
        _content.PremadeObjects.TryGetValue(premadeKey, out var def);
        var mat = _content.GetMaterialOrDefault("METAL");

        var bodyDef = new B2BodyDef
        {
            Position = new B2Vec2(xPx / B2Settings.PixelsPerMeter, yPx / B2Settings.PixelsPerMeter),
            IsBullet = true
        };
        var body = World.CreateBody(bodyDef);

        // AS3 MapPremadeItems.as:2262-2336 — BOTH GRENADE_THROWN and MOLOTOV_THROWN are 8-vertex Metal octagons
        // (Density=10, Friction=0.4, Restitution=0.1) expanded +-0.5px via IncreaseCorners.
        var pDef = new B2PolygonDef
        {
            Density = mat.Density,
            Friction = mat.Friction,
            Restitution = mat.Restitution
        };
        var rawVerts = (def != null && def.PolygonVerticesPx.Count >= 3)
            ? def.PolygonVerticesPx
            : new List<double[]>
            {
                new[] { -2.0, -1.0 }, new[] { -1.0, -2.0 }, new[] { 1.0, -2.0 }, new[] { 2.0, -1.0 },
                new[] { 2.0, 1.0 }, new[] { 1.0, 2.0 }, new[] { -1.0, 2.0 }, new[] { -2.0, 1.0 }
            };
        pDef.SetVertices(ExpandPolygonVerticesMeters(rawVerts, 0.5));
        pDef.Filter.CategoryBits = 2;
        pDef.Filter.MaskBits = 0xFFFF;
        body.CreateShape(pDef);

        body.SetMassFromShapes();
        body.SetLinearVelocity(new B2Vec2(velX, velY));
        body.SetAngularVelocity(angularVelocity);

        // AS3 MapPremadeItems.as:2269 & 2301:
        // GRENADE_THROWN: HP=10, Res=(0, 0, 10, 10), KickPower=3.5
        // MOLOTOV_THROWN: HP=0,  Res=(10, 0, 10, 10), KickPower=0 (uses player KickPower=1.6), IsGlass=false
        var data = isMolotov
            ? new BodyData(0, 10.0, 0.0, 10.0, 10.0)
            : new BodyData(10, 0.0, 0.0, 10.0, 10.0);
        data.Body = body;
        data.QueueDestroyCallback = _queueDestroy;
        data.PremadeType = premadeKey;
        data.MaterialType = "METAL";
        data.SpriteFolder = def != null && !string.IsNullOrEmpty(def.SpriteFolder)
            ? def.SpriteFolder
            : (isMolotov ? "sprites/DefineSprite_203_wpn_molotov_thrown" : "sprites/DefineSprite_195_wpn_grenade_thrown");
        data.DestroySound = isMolotov ? "BUSTMOLOTOV" : "BARREL_EXPLOSION";
        data.DrawHitBox = false;
        data.DrawShapeMC = true;
        data.IsThrowable = true;
        data.IsMolotov = isMolotov;
        data.IsGrenade = isGrenade;
        data.IsGlass = false;
        data.Kickable = true;
        data.KickPower = isGrenade ? 3.5 : 0.0;
        data.KickWeightCalculation = true;
        data.AffectedByExplosions = true;
        data.LaserVisibleOnObject = true;
        data.CanKnockDownPlayer = false;
        data.BulletTransparent = false;
        data.ObjectTimer = fuseTicks;
        data.UserValues[0] = ownerPlayerId;
        data.UserValues[1] = 0; // molotov flame trail cooldown

        if (isGrenade)
        {
            double timer = fuseTicks;
            data.UpdateFunction = (b, gameSpeed) =>
            {
                timer -= gameSpeed;
                data.ObjectTimer = timer;
                if (timer <= 0)
                {
                    data.ForceDestruction();
                }
            };
        }
        else if (isMolotov)
        {
            data.UpdateFunction = (b, gameSpeed) =>
            {
                // AS3 MapPremadeItems.as:2310-2328 — emit FIRE particle every 1 tick at bottle neck (0, -5/30)
                data.UserValues[1] -= gameSpeed;
                if (data.UserValues[1] <= 0)
                {
                    var wp = b.GetWorldPoint(new B2Vec2(0, -5.0 / B2Settings.PixelsPerMeter));
                    onEmitParticle?.Invoke("FIRE", wp.X * B2Settings.PixelsPerMeter, wp.Y * B2Settings.PixelsPerMeter);
                    data.UserValues[1] = 1.0;
                }
            };
        }

        body.UserData = new PhysicsBodyTag
        {
            IdNumber = AllocateBodyId(),
            DrawHitBox = false,
            DrawShapeMC = true,
            IsGlass = false,
            IsMolotov = isMolotov,
            IsThrowableObject = true,
            IgnoreCoverId = ignoreCoverId,
            CanBeHazard = true,
            BulletTransparent = false, // Both GRENADE_THROWN and MOLOTOV_THROWN are shootable (BulletSolidList)
            LaserVisibleOnObject = true,
            MaterialType = "METAL",
            WidthPx = 5,
            HeightPx = 5,
            OnForceDestruction = data.ForceDestruction,
            Payload = data
        };

        World.AddObjectToLists(body);
        return body;
    }
}

public sealed record WeaponDropPayload(WeaponInstance Weapon, BodyData BodyData);
