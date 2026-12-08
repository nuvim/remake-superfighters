namespace Superfighters.Physics.Box2D;

public sealed class B2BodyDef
{
    public B2Vec2 Position { get; set; } = B2Vec2.Zero;
    public double Angle { get; set; }
    public double LinearDamping { get; set; }
    public double AngularDamping { get; set; }
    public bool AllowSleep { get; set; } = true;
    public bool IsSleeping { get; set; }
    public bool FixedRotation { get; set; }
    public bool IsBullet { get; set; }
    public PhysicsBodyTag? UserData { get; set; }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/b2Body.as
/// </summary>
public sealed class B2Body
{
    public int BodyIndex { get; internal set; }
    public B2World World { get; }
    public List<B2Shape> Shapes { get; } = new();
    public PhysicsBodyTag? UserData { get; set; }

    public B2XForm XForm;
    public B2Sweep Sweep;
    public B2Vec2 LinearVelocity;
    public double AngularVelocity;
    public B2Vec2 Force;
    public double Torque;

    public double Mass;
    public double InvMass;
    public double I;
    public double InvI;

    public double LinearDamping;
    public double AngularDamping;
    public double SleepTime;
    public bool AllowSleep;
    public bool IsSleepingFlag;
    public bool FixedRotation;
    public bool IsBullet;
    public bool IsKinematic;
    public bool IsDestroyed { get; internal set; }
    public double CosNegAngle { get; private set; } = 1.0;
    public double SinNegAngle { get; private set; }

    internal B2Body(B2BodyDef def, B2World world, int index)
    {
        World = world;
        BodyIndex = index;
        UserData = def.UserData;
        LinearDamping = def.LinearDamping;
        AngularDamping = def.AngularDamping;
        AllowSleep = def.AllowSleep;
        IsSleepingFlag = def.IsSleeping;
        FixedRotation = def.FixedRotation;
        IsBullet = def.IsBullet;

        XForm = new B2XForm(def.Position, new B2Mat22(def.Angle));
        CosNegAngle = XForm.R.Col1.X;
        SinNegAngle = -XForm.R.Col1.Y;
        Sweep = new B2Sweep
        {
            LocalCenter = B2Vec2.Zero,
            C0 = def.Position,
            C = def.Position,
            A0 = def.Angle,
            A = def.Angle,
            T0 = 0
        };
    }

    public bool IsStatic() => Mass == 0.0 && !IsKinematic;
    public bool IsDynamic() => Mass > 0.0 && !IsKinematic;
    public bool IsSleeping() => IsSleepingFlag;
    public B2Vec2 GetPosition() => XForm.Position;
    public B2Vec2 GetWorldCenter() => Sweep.C;
    public B2Vec2 GetLocalCenter() => Sweep.LocalCenter;
    public double GetAngle() => Sweep.A;
    public double GetMass() => Mass;
    public double GetInertia() => I;
    public B2Vec2 GetLinearVelocity() => LinearVelocity;
    public double GetAngularVelocity() => AngularVelocity;
    public PhysicsBodyTag? GetUserData() => UserData;
    public void SetUserData(PhysicsBodyTag? data) => UserData = data;

    public void WakeUp()
    {
        IsSleepingFlag = false;
        SleepTime = 0.0;
    }

    public void PutToSleep()
    {
        IsSleepingFlag = true;
        SleepTime = 0.0;
        LinearVelocity = B2Vec2.Zero;
        AngularVelocity = 0.0;
        Force = B2Vec2.Zero;
        Torque = 0.0;
    }

    public void SetLinearVelocity(B2Vec2 v)
    {
        if (IsStatic()) return;
        LinearVelocity = v;
        if (v.LengthSquared() > 0) WakeUp();
    }

    public void SetAngularVelocity(double w)
    {
        if (IsStatic()) return;
        AngularVelocity = w;
        if (w != 0) WakeUp();
    }

    public void SetXForm(B2Vec2 position, double angle)
    {
        XForm = new B2XForm(position, new B2Mat22(angle));
        CosNegAngle = XForm.R.Col1.X;
        SinNegAngle = -XForm.R.Col1.Y;
        Sweep.C = B2Math.MulX(XForm, Sweep.LocalCenter);
        Sweep.C0 = Sweep.C;
        Sweep.A = angle;
        Sweep.A0 = angle;
        UpdateShapeAABBs();
    }

    public B2Shape CreateShape(B2ShapeDef def)
    {
        B2Shape shape = def switch
        {
            B2CircleDef cd => new B2CircleShape(cd),
            B2PolygonDef pd => new B2PolygonShape(pd),
            _ => throw new NotSupportedException($"Unsupported shape def: {def.GetType().Name}")
        };
        shape.Body = this;
        shape.ComputeAABB(out shape.CachedAABB, XForm);
        Shapes.Add(shape);
        return shape;
    }

    public void SetMassFromShapes()
    {
        Mass = 0.0;
        InvMass = 0.0;
        I = 0.0;
        InvI = 0.0;

        var center = B2Vec2.Zero;
        foreach (var s in Shapes)
        {
            s.ComputeMass(out var md);
            Mass += md.Mass;
            center.X += md.Mass * md.Center.X;
            center.Y += md.Mass * md.Center.Y;
            I += md.I;
        }

        if (Mass > 0.0)
        {
            InvMass = 1.0 / Mass;
            center.X *= InvMass;
            center.Y *= InvMass;
        }

        if (I > 0.0 && !FixedRotation)
        {
            I -= Mass * B2Math.Dot(center, center);
            if (I > 0.0) InvI = 1.0 / I;
        }
        else
        {
            I = 0.0;
            InvI = 0.0;
        }

        Sweep.LocalCenter = center;
        Sweep.C = B2Math.MulX(XForm, center);
        Sweep.C0 = Sweep.C;
    }

    public void ApplyForce(B2Vec2 force, B2Vec2 point)
    {
        if (IsStatic()) return;
        if (IsSleepingFlag) WakeUp();
        Force.X += force.X;
        Force.Y += force.Y;
        Torque += (point.X - Sweep.C.X) * force.Y - (point.Y - Sweep.C.Y) * force.X;
    }

    public void ApplyTorque(double torque)
    {
        if (IsStatic()) return;
        if (IsSleepingFlag) WakeUp();
        Torque += torque;
    }

    public void ApplyImpulse(B2Vec2 impulse, B2Vec2 point)
    {
        if (IsStatic()) return;
        if (IsSleepingFlag) WakeUp();
        LinearVelocity.X += InvMass * impulse.X;
        LinearVelocity.Y += InvMass * impulse.Y;
        AngularVelocity += InvI * ((point.X - Sweep.C.X) * impulse.Y - (point.Y - Sweep.C.Y) * impulse.X);
    }

    public B2Vec2 GetWorldPoint(B2Vec2 localPoint) => B2Math.MulX(XForm, localPoint);
    public B2Vec2 GetLocalPoint(B2Vec2 worldPoint) => B2Math.MulXT(XForm, worldPoint);
    public B2Vec2 GetWorldVector(B2Vec2 localVector) => B2Math.MulMV(XForm.R, localVector);

    // AS3: Code/Box2D/Dynamics/b2Body.as:GetLinearVelocityFromWorldPoint
    public B2Vec2 GetLinearVelocityFromWorldPoint(B2Vec2 worldPoint)
    {
        return new B2Vec2(
            LinearVelocity.X - AngularVelocity * (worldPoint.Y - Sweep.C.Y),
            LinearVelocity.Y + AngularVelocity * (worldPoint.X - Sweep.C.X));
    }

    public void SynchronizeTransform()
    {
        XForm.R.Set(Sweep.A);
        CosNegAngle = XForm.R.Col1.X;
        SinNegAngle = -XForm.R.Col1.Y;
        XForm.Position.X = Sweep.C.X - (XForm.R.Col1.X * Sweep.LocalCenter.X + XForm.R.Col2.X * Sweep.LocalCenter.Y);
        XForm.Position.Y = Sweep.C.Y - (XForm.R.Col1.Y * Sweep.LocalCenter.X + XForm.R.Col2.Y * Sweep.LocalCenter.Y);
    }

    internal void UpdateShapeAABBs()
    {
        for (int i = 0; i < Shapes.Count; i++)
        {
            Shapes[i].ComputeAABB(out Shapes[i].CachedAABB, XForm);
        }
    }
}
