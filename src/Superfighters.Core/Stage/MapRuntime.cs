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
    public double OriginY { get; init; }
    public double TravelMeters { get; init; }
    public double Speed { get; init; }
    public double Phase { get; set; }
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
    public List<RopeVisual> Ropes { get; } = new();
    public List<ElevatorRuntime> Elevators { get; } = new();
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

        if (!spawnDynamicObjects)
            return;

        // 3. Dynamic & Fixed Objects (MapPremadeItems.as)
        foreach (var obj in Map.Objects)
        {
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

        // 5. Hanging Crates (Maps.as: AddHangingCrate)
        foreach (var hc in Map.HangingCrates)
        {
            if (!NamedBodies.TryGetValue(hc.CrateVarName, out var crate)) continue;
            var pos = crate.GetPosition();
            var pin = World.CreateBody(new B2BodyDef { Position = new B2Vec2(pos.X, hc.CeilY) });
            var dj = new B2DistanceJointDef();
            dj.Initialize(pin, crate, new B2Vec2(pos.X, hc.CeilY), new B2Vec2(pos.X, pos.Y - 0.25));
            var joint = World.CreateJoint(dj);
            Ropes.Add(new RopeVisual { Body1 = pin, Body2 = crate, LocalAnchor1 = dj.LocalAnchor1, LocalAnchor2 = dj.LocalAnchor2, Joint = joint });
        }

        // 6. Glass Walls (Maps.as: AddGlass)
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
                lenPx, 4.0,
                angle,
                "GLASS",
                hp: 10,
                isStatic: false,
                isGlass: true,
                drawHitBox: true,
                playerFragile: true,
                bulletTransparent: false);

            if (glass != null)
            {
                glass.FixedRotation = true;
                // Pin top and bottom to ground so glass stays upright until shattered
                var pinTop = World.CreateBody(new B2BodyDef { Position = new B2Vec2(gw.X1, gw.Y1) });
                var rj = new B2RevoluteJointDef();
                rj.Initialize(pinTop, glass, new B2Vec2(gw.X1, gw.Y1));
                World.CreateJoint(rj);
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
                OriginY = liftBody.GetPosition().Y,
                TravelMeters = el.TravelPixels / B2Settings.PixelsPerMeter,
                Speed = el.Speed,
                Phase = 0
            });
        }
    }

    public void UpdateElevators(double gameSpeed)
    {
        double dt = 1.0 / (30.0 / Math.Max(0.01, gameSpeed));
        for (int i = 0; i < Elevators.Count; i++)
        {
            var el = Elevators[i];
            if (el.Body.IsDestroyed) continue;
            el.Phase += 0.025 * el.Speed * gameSpeed;
            // Smooth crank curve starting flush at OriginY (0 tick-1 jump) and rising TravelMeters upward
            double targetY = el.OriginY - (1.0 - Math.Cos(el.Phase)) * (el.TravelMeters * 0.5);
            double dy = targetY - el.Body.GetPosition().Y;
            el.Body.WakeUp();
            el.Body.SetLinearVelocity(new B2Vec2(0, dy / Math.Max(0.001, dt)));
            el.Body.SetAngularVelocity(0);
            el.Body.SetXForm(new B2Vec2(el.Body.GetPosition().X, targetY), 0);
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
        bool isPaper = upper.StartsWith("PAPER", StringComparison.Ordinal) || isDebris;
        bool isGlass = upper.Contains("GLASS", StringComparison.Ordinal) || string.Equals(matName, "GLASS", StringComparison.OrdinalIgnoreCase);
        bool isLift = upper.Contains("LIFT", StringComparison.Ordinal) || upper.Contains("ELEVATOR", StringComparison.Ordinal);
        bool drawHitBox = def != null
            ? (def.DrawHitBox && !isLift && !def.PlayerTransparent)
            : (!isLamp && !isPaper && !isLift);
        bool drawCloudBox = isLift || (def?.IsCloud ?? false);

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
        if (def != null && string.Equals(def.ShapeKind, "Circle", StringComparison.OrdinalIgnoreCase))
        {
            var cDef = new B2CircleDef
            {
                Radius = Math.Max(2.0, def.Radius) / B2Settings.PixelsPerMeter,
                Density = density,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            cDef.Filter.CategoryBits = 2;
            cDef.Filter.MaskBits = 0xFFFF;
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
            var verts = new B2Vec2[def.PolygonVerticesPx.Count];
            for (int v = 0; v < verts.Length; v++)
            {
                verts[v] = new B2Vec2(
                    def.PolygonVerticesPx[v][0] / B2Settings.PixelsPerMeter,
                    def.PolygonVerticesPx[v][1] / B2Settings.PixelsPerMeter);
            }
            pDef.SetVertices(verts);
            pDef.Filter.CategoryBits = (ushort)(isPaper ? 4 : 2);
            pDef.Filter.MaskBits = (ushort)(isPaper || upper is "CHAIR" or "CHAIR_R" ? 1 : 0xFFFF);
            pDef.Filter.IsCloud = drawCloudBox;
            body.CreateShape(pDef);
        }
        else
        {
            var pDef = new B2PolygonDef
            {
                Density = density,
                Friction = mat.Friction,
                Restitution = mat.Restitution
            };
            pDef.SetAsBox(widthPx / 60.0, heightPx / 60.0);
            pDef.Filter.CategoryBits = (ushort)(isPaper ? 4 : 2);
            pDef.Filter.MaskBits = (ushort)(isPaper ? 1 : 0xFFFF);
            pDef.Filter.IsCloud = drawCloudBox;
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

        double collH = isTable ? 5.0 : heightPx;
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
            MaterialType = mat.Type,
            WidthPx = widthPx,
            HeightPx = heightPx,
            CollisionBoxHeightPx = collH,
            CollisionBoxOffsetYPx = collOffY,
            OnForceDestruction = data.ForceDestruction,
            Payload = data
        };

        World.AddObjectToLists(body);
        return body;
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

    public B2Body SpawnWeaponPickup(WeaponInstance weapon, double xPx, double yPx, double velX = 0, double velY = -1.0)
    {
        var bodyDef = new B2BodyDef
        {
            Position = new B2Vec2(xPx / B2Settings.PixelsPerMeter, yPx / B2Settings.PixelsPerMeter)
        };
        var body = World.CreateBody(bodyDef);

        var pDef = new B2PolygonDef
        {
            Density = 0.8,
            Friction = 0.6,
            Restitution = 0.25
        };
        pDef.SetAsBox(8.0 / 60.0, 5.0 / 60.0);
        pDef.Filter.CategoryBits = 8;
        pDef.Filter.MaskBits = 1; // Collides with static world & clouds only (like Flash WeaponSpawn)
        body.CreateShape(pDef);
        body.SetMassFromShapes();
        body.SetLinearVelocity(new B2Vec2(velX, velY));

        var data = new BodyData(999, indestructible: true)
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
            WidthPx = 12,
            HeightPx = 8,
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
        double fuseTicks)
    {
        bool isMolotov = string.Equals(throwType, "MOLOTOV", StringComparison.OrdinalIgnoreCase);
        bool isGrenade = string.Equals(throwType, "GRENADE", StringComparison.OrdinalIgnoreCase);

        var bodyDef = new B2BodyDef
        {
            Position = new B2Vec2(xPx / B2Settings.PixelsPerMeter, yPx / B2Settings.PixelsPerMeter),
            IsBullet = true
        };
        var body = World.CreateBody(bodyDef);

        if (isGrenade)
        {
            var cDef = new B2CircleDef
            {
                Radius = 3.0 / B2Settings.PixelsPerMeter,
                Density = 2.0,
                Friction = 0.5,
                Restitution = 0.45
            };
            cDef.Filter.CategoryBits = 2;
            cDef.Filter.MaskBits = 0xFFFF;
            body.CreateShape(cDef);
        }
        else
        {
            var pDef = new B2PolygonDef
            {
                Density = 1.5,
                Friction = 0.4,
                Restitution = 0.1
            };
            pDef.SetAsBox(3.5 / B2Settings.PixelsPerMeter, 5.0 / B2Settings.PixelsPerMeter);
            pDef.Filter.CategoryBits = 2;
            pDef.Filter.MaskBits = 0xFFFF;
            body.CreateShape(pDef);
        }

        body.SetMassFromShapes();
        body.SetLinearVelocity(new B2Vec2(velX, velY));
        body.SetAngularVelocity(velX >= 0 ? 10.0 : -10.0);

        // AS3 MapPremadeItems.as:2262 — GRENADE_THROWN: HP=10, Res=(0, 0, 10, 10)
        var data = isMolotov
            ? new BodyData(1, 1.0, 1.0, 1.0, 1.0)
            : new BodyData(10, 0.0, 0.0, 10.0, 10.0);
        data.Body = body;
        data.QueueDestroyCallback = _queueDestroy;
        data.PremadeType = isMolotov ? "MOLOTOV" : "GRENADE";
        data.MaterialType = isMolotov ? "GLASS" : "METAL";
        data.SpriteFolder = isMolotov ? "sprites/DefineSprite_208_wpn_molotovs" : "sprites/DefineSprite_200_wpn_grenades";
        data.DestroySound = isMolotov ? "GLASS_SHATTER" : "EXPLOSION";
        data.DrawHitBox = false;
        data.DrawShapeMC = true;
        data.IsThrowable = true;
        data.IsMolotov = isMolotov;
        data.IsGrenade = isGrenade;
        data.IsGlass = isMolotov;
        data.AffectedByExplosions = true;
        data.CanKnockDownPlayer = false;
        data.BulletTransparent = false;
        data.ObjectTimer = fuseTicks;
        data.UserValues[0] = ownerPlayerId;
        data.UserValues[1] = velX;
        data.UserValues[2] = velY;
        data.UserValues[3] = 0; // flight ticks

        if (isGrenade)
        {
            double timer = fuseTicks > 0 ? fuseTicks : 72.0;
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
                data.UserValues[3] += gameSpeed;
                var v = b.GetLinearVelocity();
                double dvx = v.X - data.UserValues[1];
                double dvy = v.Y - data.UserValues[2];
                double impulseDelta = Math.Sqrt(dvx * dvx + dvy * dvy);
                var pPx = b.GetPosition() * B2Settings.PixelsPerMeter;

                // Shatter on hard contact / bounce / floor hit after launching
                bool hitWorld = HitMask.HitTestWorld(pPx.X, pPx.Y + 4, World) ||
                                HitMask.HitTestWorld(pPx.X + Math.Sign(v.X) * 4, pPx.Y, World) ||
                                HitMask.HitTestCloud(pPx.X, pPx.Y + 4, World);

                if (data.UserValues[3] >= 2.0 && (impulseDelta > 2.2 || (hitWorld && v.Length() < 4.0)))
                {
                    data.ForceDestruction();
                    return;
                }
                data.UserValues[1] = v.X;
                data.UserValues[2] = v.Y;
            };
        }

        body.UserData = new PhysicsBodyTag
        {
            IdNumber = AllocateBodyId(),
            DrawHitBox = false,
            DrawShapeMC = true,
            IsGlass = isMolotov,
            IsMolotov = isMolotov,
            BulletTransparent = !isMolotov,
            MaterialType = data.MaterialType,
            WidthPx = 7,
            HeightPx = isMolotov ? 10 : 6,
            OnForceDestruction = data.ForceDestruction,
            Payload = data
        };

        World.AddObjectToLists(body);
        return body;
    }
}

public sealed record WeaponDropPayload(WeaponInstance Weapon, BodyData BodyData);
