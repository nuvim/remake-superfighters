namespace Superfighters.Physics.Box2D;

public readonly struct B2RaycastHit
{
    public B2Shape Shape { get; init; }
    public B2Body Body { get; init; }
    public B2Vec2 Point { get; init; }
    public B2Vec2 Normal { get; init; }
    public double Lambda { get; init; }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/b2World.as (including Superfighters body lists & solver pipeline)
/// </summary>
public sealed class B2World
{
    public static bool WarmStarting { get; set; } = true;
    public static bool PositionCorrection { get; set; } = true;

    public B2AABB WorldAABB { get; }
    public B2Vec2 Gravity { get; set; }
    public bool AllowSleep { get; set; }
    public B2Body GroundBody { get; }
    public B2ContactFilter ContactFilter { get; set; } = B2ContactFilter.Default;
    public IB2ContactListener? ContactListener { get; set; }

    private readonly List<B2Body> _bodies = new();
    private readonly List<B2Joint> _joints = new();
    private readonly Dictionary<(B2Shape, B2Shape), B2Contact> _activeContacts = new(128);
    private readonly List<B2Contact> _contactList = new(128);
    private readonly HashSet<(B2Shape, B2Shape)> _seenContacts = new(128);
    private readonly List<int> _awakeBodyIndices = new(64);
    private readonly B2ContactSolver _contactSolver = new();
    private readonly B2ContactResult _contactResult = new();
    private readonly B2ContactPoint _contactPoint = new();
    private double _invDt0;
    private int _nextBodyIndex = 1;

    // Superfighters categorized body lists (AS3: b2World.as:25-65, 448-710)
    public List<B2Body> DynamicObjectList { get; } = new();
    public List<B2Body> AllDynamicObjectList { get; } = new();
    public List<B2Body> DynamicHitBoxObjectList { get; } = new();
    public List<B2Body> StaticObjectList { get; } = new();
    public List<B2Body> StairObjectList { get; } = new();
    public List<B2Body> ConveyorList { get; } = new();
    public List<B2Body> WeaponList { get; } = new();
    public List<B2Body> ButtonList { get; } = new();
    public List<B2Body> LadderList { get; } = new();
    public List<B2Body> BurnObjectList { get; } = new();
    public List<B2Body> FireCarrierList { get; } = new();
    public List<B2Body> BulletSolidList { get; } = new();
    public List<B2Body> LaserSolidList { get; } = new();
    public List<B2Body> AimSolidList { get; } = new();
    public List<B2Body> MolotovList { get; } = new();
    public List<B2Body> CanTakeFireDamageList { get; } = new();
    public List<B2Body> StaticCovers { get; } = new();
    public List<B2Body> HazardsList { get; } = new();
    public List<B2Body> StaticRotatedCloudList { get; } = new();
    public List<B2Body> IsGlassList { get; } = new();
    public List<B2Body> PartOfStaticWorld { get; } = new();

    public IReadOnlyList<B2Body> Bodies => _bodies;
    public IReadOnlyList<B2Joint> Joints => _joints;

    public B2World(B2AABB worldAABB, B2Vec2 gravity, bool doSleep = true)
    {
        WorldAABB = worldAABB;
        Gravity = gravity;
        AllowSleep = doSleep;
        GroundBody = CreateBody(new B2BodyDef());
    }

    public B2Body CreateBody(B2BodyDef def)
    {
        var body = new B2Body(def, this, _nextBodyIndex++);
        _bodies.Add(body);
        return body;
    }

    public void DestroyBody(B2Body body)
    {
        if (body.IsDestroyed || body == GroundBody) return;
        body.IsDestroyed = true;
        RemoveObjectFromLists(body);

        for (int i = _joints.Count - 1; i >= 0; i--)
        {
            if (_joints[i].Body1 == body || _joints[i].Body2 == body)
            {
                _joints[i].IsDestroyed = true;
                _joints.RemoveAt(i);
            }
        }

        for (int i = _contactList.Count - 1; i >= 0; i--)
        {
            var c = _contactList[i];
            if (c.Shape1.Body == body || c.Shape2.Body == body)
            {
                _activeContacts.Remove((c.Shape1, c.Shape2));
                _contactList.RemoveAt(i);
            }
        }

        _bodies.Remove(body);
    }

    public B2Joint CreateJoint(B2JointDef def)
    {
        B2Joint joint = def switch
        {
            B2DistanceJointDef d => new B2DistanceJoint(d),
            B2RevoluteJointDef r => new B2RevoluteJoint(r),
            B2PrismaticJointDef p => new B2PrismaticJoint(p),
            _ => throw new NotSupportedException($"Unsupported joint def: {def.GetType().Name}")
        };
        _joints.Add(joint);
        def.Body1.WakeUp();
        def.Body2.WakeUp();
        return joint;
    }

    public void DestroyJoint(B2Joint joint)
    {
        if (joint.IsDestroyed) return;
        joint.IsDestroyed = true;
        joint.Body1.WakeUp();
        joint.Body2.WakeUp();
        _joints.Remove(joint);
    }

    /// <summary>
    /// 1:1 Step matching b2World.as + b2Island.as (GameMain.as:850 calls Step(1/(30/slowmo), 20))
    /// </summary>
    public void Step(double dt, int iterations)
    {
        if (dt <= 0.0) return;

        var step = new B2TimeStep
        {
            Dt = dt,
            InvDt = 1.0 / dt,
            DtRatio = _invDt0 * dt,
            MaxIterations = iterations,
            WarmStarting = WarmStarting,
            PositionCorrection = PositionCorrection
        };

        // 1. Update AABBs for non-static bodies and narrow-phase contacts deterministically
        _awakeBodyIndices.Clear();
        for (int i = 0; i < _bodies.Count; i++)
        {
            var b = _bodies[i];
            if (!b.IsStatic())
            {
                if (!b.IsSleepingFlag)
                {
                    b.UpdateShapeAABBs();
                    _awakeBodyIndices.Add(i);
                }
            }
        }
        UpdateContacts();

        // 2. Integrate velocities (b2Island.as:98-129)
        for (int i = 0; i < _bodies.Count; i++)
        {
            var b = _bodies[i];
            if (b.IsStatic() || b.IsKinematic || b.IsSleepingFlag) continue;

            b.LinearVelocity.X += dt * (Gravity.X + b.InvMass * b.Force.X);
            b.LinearVelocity.Y += dt * (Gravity.Y + b.InvMass * b.Force.Y);
            b.AngularVelocity += dt * b.InvI * b.Torque;
            b.Force.SetZero();
            b.Torque = 0.0;

            b.LinearVelocity *= B2Math.Clamp(1.0 - dt * b.LinearDamping, 0.0, 1.0);
            b.AngularVelocity *= B2Math.Clamp(1.0 - dt * b.AngularDamping, 0.0, 1.0);

            if (b.LinearVelocity.LengthSquared() > B2Settings.b2_maxLinearVelocitySquared)
            {
                b.LinearVelocity.Normalize();
                b.LinearVelocity *= B2Settings.b2_maxLinearVelocity;
            }
            if (b.AngularVelocity * b.AngularVelocity > B2Settings.b2_maxAngularVelocitySquared)
            {
                b.AngularVelocity = b.AngularVelocity < 0 ? -B2Settings.b2_maxAngularVelocity : B2Settings.b2_maxAngularVelocity;
            }
        }

        // 3. Solve velocity constraints (b2Island.as:130-152)
        var solver = _contactSolver;
        solver.Reset(in step, _contactList);
        solver.InitVelocityConstraints(step);
        for (int i = 0; i < _joints.Count; i++)
            _joints[i].InitVelocityConstraints(step);

        for (int iter = 0; iter < iterations; iter++)
        {
            solver.SolveVelocityConstraints();
            for (int j = 0; j < _joints.Count; j++)
                _joints[j].SolveVelocityConstraints(step);
        }
        solver.FinalizeVelocityConstraints();

        // 4. Integrate positions (b2Island.as:154-167)
        for (int i = 0; i < _bodies.Count; i++)
        {
            var b = _bodies[i];
            if (b.IsStatic() || b.IsKinematic || b.IsSleepingFlag) continue;

            b.Sweep.C0 = b.Sweep.C;
            b.Sweep.A0 = b.Sweep.A;
            b.Sweep.C.X += dt * b.LinearVelocity.X;
            b.Sweep.C.Y += dt * b.LinearVelocity.Y;
            b.Sweep.A += dt * b.AngularVelocity;
            b.SynchronizeTransform();
        }

        // 5. Solve position constraints (b2Island.as:168-196)
        if (PositionCorrection)
        {
            for (int iter = 0; iter < iterations; iter++)
            {
                bool contactsOkay = solver.SolvePositionConstraints(B2Settings.b2_contactBaumgarte);
                bool jointsOkay = true;
                for (int j = 0; j < _joints.Count; j++)
                {
                    if (!_joints[j].SolvePositionConstraints())
                        jointsOkay = false;
                }
                if (contactsOkay && jointsOkay) break;
            }
        }

        // 6. Report contact impulses to listener (b2Island.as:197)
        if (ContactListener != null)
        {
            var res = _contactResult;
            for (int i = 0; i < solver.Constraints.Count; i++)
            {
                var c = solver.Constraints[i];
                for (int j = 0; j < c.PointCount; j++)
                {
                    var p = c.Points[j];
                    res.Shape1 = c.Shape1;
                    res.Shape2 = c.Shape2;
                    res.Normal = c.Normal;
                    res.Position = c.Body1.GetWorldPoint(p.LocalAnchor1);
                    res.NormalImpulse = p.NormalImpulse;
                    res.TangentImpulse = p.TangentImpulse;
                    ContactListener.OnContactResult(res);
                }
            }
        }

        // 7. Sleeping check (b2Island.as:198-255)
        if (AllowSleep)
        {
            double linTolSqr = B2Settings.b2_linearSleepTolerance * B2Settings.b2_linearSleepTolerance;
            double angTolSqr = B2Settings.b2_angularSleepTolerance * B2Settings.b2_angularSleepTolerance;
            for (int i = 0; i < _bodies.Count; i++)
            {
                var b = _bodies[i];
                if (b.IsStatic() || b.IsKinematic || !b.AllowSleep) continue;
                if (b.AngularVelocity * b.AngularVelocity > angTolSqr || b.LinearVelocity.LengthSquared() > linTolSqr)
                {
                    b.SleepTime = 0.0;
                    b.IsSleepingFlag = false;
                }
                else
                {
                    b.SleepTime += dt;
                    if (b.SleepTime >= B2Settings.b2_timeToSleep)
                    {
                        b.PutToSleep();
                    }
                }
            }
        }

        _invDt0 = step.InvDt;
    }

    private void UpdateContacts()
    {
        var seen = _seenContacts;
        seen.Clear();
        int bodyCount = _bodies.Count;
        bool hasJoints = _joints.Count > 0;
        int awakeCursor = 0;

        for (int i = 0; i < bodyCount; i++)
        {
            var b1 = _bodies[i];
            while (awakeCursor < _awakeBodyIndices.Count && _awakeBodyIndices[awakeCursor] <= i)
                awakeCursor++;

            if (b1.IsStatic() || b1.IsSleepingFlag)
            {
                // Skip static-static and sleeping-sleeping pairs while preserving exact (i, j) lexicographical order
                for (int k = awakeCursor; k < _awakeBodyIndices.Count; k++)
                {
                    int j = _awakeBodyIndices[k];
                    var b2 = _bodies[j];
                    EvaluateBodyPair(b1, b2, j, hasJoints, seen);
                    // If a sleeping dynamic b1 woke up mid-row, finish remaining j > j_current identically to full scan
                    if (!b1.IsStatic() && !b1.IsSleepingFlag)
                    {
                        for (int j2 = j + 1; j2 < bodyCount; j2++)
                            EvaluateBodyPair(b1, _bodies[j2], j2, hasJoints, seen);
                        break;
                    }
                }
            }
            else
            {
                for (int j = i + 1; j < bodyCount; j++)
                {
                    EvaluateBodyPair(b1, _bodies[j], j, hasJoints, seen);
                }
            }
        }

        for (int i = _contactList.Count - 1; i >= 0; i--)
        {
            var c = _contactList[i];
            var key = (c.Shape1, c.Shape2);
            if (!seen.Contains(key))
            {
                _activeContacts.Remove(key);
                _contactList.RemoveAt(i);
            }
        }
    }

    private void InsertAwakeIndexSorted(int index)
    {
        int pos = _awakeBodyIndices.BinarySearch(index);
        if (pos < 0) _awakeBodyIndices.Insert(~pos, index);
    }

    private void EvaluateBodyPair(B2Body b1, B2Body b2, int b2Index, bool hasJoints, HashSet<(B2Shape, B2Shape)> seen)
    {
        if (b1.IsStatic() && b2.IsStatic()) return;
        if ((b1.IsStatic() || b1.IsSleepingFlag) && (b2.IsStatic() || b2.IsSleepingFlag)) return;
        if (hasJoints && AreJointConnectedNoCollide(b1, b2)) return;

        int s1Count = b1.Shapes.Count;
        int s2Count = b2.Shapes.Count;
        for (int si = 0; si < s1Count; si++)
        {
            var s1 = b1.Shapes[si];
            for (int sj = 0; sj < s2Count; sj++)
            {
                var s2 = b2.Shapes[sj];
                if (!s1.CachedAABB.Overlaps(s2.CachedAABB)) continue;
                if (!ContactFilter.ShouldCollide(s1, s2)) continue;

                var key = (s1, s2);
                seen.Add(key);
                if (!_activeContacts.TryGetValue(key, out var contact))
                {
                    contact = new B2Contact(s1, s2);
                    _activeContacts[key] = contact;
                    _contactList.Add(contact);
                }

                int prevPointCount = contact.Manifold.PointCount;
                contact.Evaluate();
                if (contact.Manifold.PointCount > 0)
                {
                    if (!b1.IsStatic() && b1.IsSleepingFlag && !b2.IsStatic() && !b2.IsSleepingFlag)
                    {
                        b1.WakeUp();
                        b1.UpdateShapeAABBs();
                    }
                    if (!b2.IsStatic() && b2.IsSleepingFlag && !b1.IsStatic() && !b1.IsSleepingFlag)
                    {
                        b2.WakeUp();
                        b2.UpdateShapeAABBs();
                        InsertAwakeIndexSorted(b2Index);
                    }

                    if (prevPointCount == 0 && ContactListener != null)
                    {
                        var pt = _contactPoint;
                        pt.Shape1 = s1;
                        pt.Shape2 = s2;
                        pt.Normal = contact.Manifold.Normal;
                        for (int mp = 0; mp < contact.Manifold.PointCount; mp++)
                        {
                            pt.Position = b1.GetWorldPoint(contact.Manifold.Points[mp].LocalPoint1);
                            ContactListener.OnContactAdded(pt);
                        }
                    }
                }
            }
        }
    }

    private bool AreJointConnectedNoCollide(B2Body b1, B2Body b2)
    {
        for (int i = 0; i < _joints.Count; i++)
        {
            var j = _joints[i];
            if (!j.CollideConnected && ((j.Body1 == b1 && j.Body2 == b2) || (j.Body1 == b2 && j.Body2 == b1)))
                return true;
        }
        return false;
    }

    public bool Raycast(B2Vec2 p1, B2Vec2 p2, out B2RaycastHit closestHit, Func<B2Body, bool>? filter = null)
    {
        closestHit = default;
        double bestLambda = 1.0;
        bool hitAny = false;
        var seg = new B2Segment(p1, p2);

        for (int i = 0; i < _bodies.Count; i++)
        {
            var b = _bodies[i];
            if (b == GroundBody || b.IsDestroyed) continue;
            if (filter != null && !filter(b)) continue;

            for (int s = 0; s < b.Shapes.Count; s++)
            {
                var shape = b.Shapes[s];
                if (shape.TestSegment(b.XForm, out double lambda, out var normal, seg, bestLambda))
                {
                    bestLambda = lambda;
                    hitAny = true;
                    closestHit = new B2RaycastHit
                    {
                        Shape = shape,
                        Body = b,
                        Lambda = lambda,
                        Normal = normal,
                        Point = new B2Vec2(p1.X + lambda * (p2.X - p1.X), p1.Y + lambda * (p2.Y - p1.Y))
                    };
                }
            }
        }

        return hitAny;
    }

    public List<B2Body> QueryAABB(B2AABB aabb)
    {
        var results = new List<B2Body>();
        QueryAABB(aabb, results);
        return results;
    }

    public void QueryAABB(B2AABB aabb, List<B2Body> results)
    {
        results.Clear();
        for (int i = 0; i < _bodies.Count; i++)
        {
            var b = _bodies[i];
            if (b == GroundBody || b.IsDestroyed) continue;
            b.UpdateShapeAABBs();
            for (int s = 0; s < b.Shapes.Count; s++)
            {
                if (b.Shapes[s].CachedAABB.Overlaps(aabb))
                {
                    results.Add(b);
                    break;
                }
            }
        }
    }

    // =========================================================================
    // Superfighters Body Lists (AS3: Code/Box2D/Dynamics/b2World.as:448-710)
    // =========================================================================
    public void ResetLists()
    {
        DynamicHitBoxObjectList.Clear();
        DynamicObjectList.Clear();
        AllDynamicObjectList.Clear();
        StaticObjectList.Clear();
        StairObjectList.Clear();
        ConveyorList.Clear();
        WeaponList.Clear();
        ButtonList.Clear();
        LadderList.Clear();
        BurnObjectList.Clear();
        FireCarrierList.Clear();
        BulletSolidList.Clear();
        AimSolidList.Clear();
        LaserSolidList.Clear();
        MolotovList.Clear();
        CanTakeFireDamageList.Clear();
        StaticCovers.Clear();
        HazardsList.Clear();
        StaticRotatedCloudList.Clear();
        IsGlassList.Clear();
        PartOfStaticWorld.Clear();
    }

    public void UpdateObjectLists()
    {
        ResetLists();
        for (int i = 0; i < _bodies.Count; i++)
            AddObjectToLists(_bodies[i]);
    }

    public void AddObjectToLists(B2Body body)
    {
        var ud = body.UserData;
        if (ud == null) return;

        if (body.IsDynamic())
        {
            if (!ud.DrawShapeMC) return;
            AllDynamicObjectList.Add(body);
            if (ud.IsWeapon) WeaponList.Add(body);
            else if (ud.IsButton) ButtonList.Add(body);
            else if (ud.IsLadder) LadderList.Add(body);
            else
            {
                DynamicObjectList.Add(body);
                if (!ud.BulletTransparent) BulletSolidList.Add(body);
                if (!ud.LaserTransparent || ud.LaserVisibleOnObject) LaserSolidList.Add(body);
                if (!ud.AimTransparent) AimSolidList.Add(body);
                if (ud.DrawHitBox || ud.DrawCloudBox) DynamicHitBoxObjectList.Add(body);
                if (ud.IsGlass) IsGlassList.Add(body);
                if (ud.CanBurn) BurnObjectList.Add(body);
                else if (ud.ResistanceFire > 0) CanTakeFireDamageList.Add(body);
                if (ud.CanBeHazard) HazardsList.Add(body);
                if (ud.PartOfStaticWorld) PartOfStaticWorld.Add(body);
                if (ud.CanCarryFire) FireCarrierList.Add(body);
                if (ud.TiltValue != 0) StairObjectList.Add(body);
                if (ud.IsMolotov) MolotovList.Add(body);
            }
        }
        else
        {
            StaticObjectList.Add(body);
            if (ud.TiltValue != 0) StairObjectList.Add(body);
            if (ud.IsConveyorBelt) ConveyorList.Add(body);
            if (ud.IsLadder) LadderList.Add(body);
            if (ud.AllowCover) StaticCovers.Add(body);
            if (ud.IsCloud && body.GetAngle() != 0) StaticRotatedCloudList.Add(body);
        }
    }

    public void RemoveObjectFromLists(B2Body body)
    {
        DynamicHitBoxObjectList.Remove(body);
        DynamicObjectList.Remove(body);
        AllDynamicObjectList.Remove(body);
        StaticObjectList.Remove(body);
        StairObjectList.Remove(body);
        ConveyorList.Remove(body);
        WeaponList.Remove(body);
        ButtonList.Remove(body);
        LadderList.Remove(body);
        BurnObjectList.Remove(body);
        FireCarrierList.Remove(body);
        BulletSolidList.Remove(body);
        AimSolidList.Remove(body);
        LaserSolidList.Remove(body);
        MolotovList.Remove(body);
        CanTakeFireDamageList.Remove(body);
        StaticCovers.Remove(body);
        HazardsList.Remove(body);
        StaticRotatedCloudList.Remove(body);
        IsGlassList.Remove(body);
        PartOfStaticWorld.Remove(body);
    }
}
