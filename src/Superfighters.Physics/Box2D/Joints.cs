namespace Superfighters.Physics.Box2D;

public abstract class B2JointDef
{
    public B2Body Body1 { get; set; } = null!;
    public B2Body Body2 { get; set; } = null!;
    public bool CollideConnected { get; set; }
}

public abstract class B2Joint
{
    public B2Body Body1 { get; }
    public B2Body Body2 { get; }
    public bool CollideConnected { get; }
    public bool IsDestroyed { get; internal set; }

    protected B2Joint(B2JointDef def)
    {
        Body1 = def.Body1;
        Body2 = def.Body2;
        CollideConnected = def.CollideConnected;
    }

    public abstract void InitVelocityConstraints(in B2TimeStep step);
    public abstract void SolveVelocityConstraints(in B2TimeStep step);
    public abstract bool SolvePositionConstraints();
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/Joints/b2DistanceJoint.as (hanging lamps, hanging crates, elevator rod)
/// </summary>
public sealed class B2DistanceJointDef : B2JointDef
{
    public B2Vec2 LocalAnchor1 { get; set; }
    public B2Vec2 LocalAnchor2 { get; set; }
    public double Length { get; set; } = 1.0;
    public double FrequencyHz { get; set; }
    public double DampingRatio { get; set; }

    public void Initialize(B2Body b1, B2Body b2, B2Vec2 anchor1, B2Vec2 anchor2)
    {
        Body1 = b1;
        Body2 = b2;
        LocalAnchor1 = b1.GetLocalPoint(anchor1);
        LocalAnchor2 = b2.GetLocalPoint(anchor2);
        Length = (anchor2 - anchor1).Length();
    }
}

public sealed class B2DistanceJoint : B2Joint
{
    public B2Vec2 LocalAnchor1 { get; }
    public B2Vec2 LocalAnchor2 { get; }
    public double Length { get; }
    public double FrequencyHz { get; }
    public double DampingRatio { get; }

    private B2Vec2 _u;
    private double _mass;
    private double _impulse;
    private double _gamma;
    private double _bias;

    public B2DistanceJoint(B2DistanceJointDef def) : base(def)
    {
        LocalAnchor1 = def.LocalAnchor1;
        LocalAnchor2 = def.LocalAnchor2;
        Length = def.Length;
        FrequencyHz = def.FrequencyHz;
        DampingRatio = def.DampingRatio;
    }

    public override void InitVelocityConstraints(in B2TimeStep step)
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);
        _u = (Body2.Sweep.C + r2) - (Body1.Sweep.C + r1);
        double length = _u.Length();
        if (length > B2Settings.b2_linearSlop)
            _u *= 1.0 / length;
        else
            _u = B2Vec2.Zero;

        double cr1u = B2Math.CrossVV(r1, _u);
        double cr2u = B2Math.CrossVV(r2, _u);
        double invMass = Body1.InvMass + Body1.InvI * cr1u * cr1u + Body2.InvMass + Body2.InvI * cr2u * cr2u;
        _mass = invMass > 0 ? 1.0 / invMass : 0.0;

        if (FrequencyHz > 0.0)
        {
            double C = length - Length;
            double omega = 2.0 * Math.PI * FrequencyHz;
            double d = 2.0 * _mass * DampingRatio * omega;
            double k = _mass * omega * omega;
            _gamma = step.Dt * (d + step.Dt * k);
            _gamma = _gamma != 0 ? 1.0 / _gamma : 0.0;
            _bias = C * step.Dt * k * _gamma;
            _mass = invMass + _gamma != 0 ? 1.0 / (invMass + _gamma) : 0.0;
        }
        else
        {
            _gamma = 0.0;
            _bias = 0.0;
        }

        if (step.WarmStarting)
        {
            _impulse *= step.DtRatio;
            var P = _u * _impulse;
            Body1.LinearVelocity -= P * Body1.InvMass;
            Body1.AngularVelocity -= Body1.InvI * B2Math.CrossVV(r1, P);
            Body2.LinearVelocity += P * Body2.InvMass;
            Body2.AngularVelocity += Body2.InvI * B2Math.CrossVV(r2, P);
        }
        else
        {
            _impulse = 0.0;
        }
    }

    public override void SolveVelocityConstraints(in B2TimeStep step)
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);

        var v1 = Body1.LinearVelocity + B2Math.CrossFV(Body1.AngularVelocity, r1);
        var v2 = Body2.LinearVelocity + B2Math.CrossFV(Body2.AngularVelocity, r2);
        double cdot = B2Math.Dot(_u, v2 - v1);

        double impulse = -_mass * (cdot + _bias + _gamma * _impulse);
        _impulse += impulse;

        var P = _u * impulse;
        Body1.LinearVelocity -= P * Body1.InvMass;
        Body1.AngularVelocity -= Body1.InvI * B2Math.CrossVV(r1, P);
        Body2.LinearVelocity += P * Body2.InvMass;
        Body2.AngularVelocity += Body2.InvI * B2Math.CrossVV(r2, P);
    }

    public override bool SolvePositionConstraints()
    {
        if (FrequencyHz > 0.0) return true;

        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);
        var d = (Body2.Sweep.C + r2) - (Body1.Sweep.C + r1);
        double length = d.Normalize();
        double C = B2Math.Clamp(length - Length, -B2Settings.b2_maxLinearCorrection, B2Settings.b2_maxLinearCorrection);
        double impulse = -_mass * C;
        _u = d;
        var P = _u * impulse;

        Body1.Sweep.C -= P * Body1.InvMass;
        Body1.Sweep.A -= Body1.InvI * B2Math.CrossVV(r1, P);
        Body2.Sweep.C += P * Body2.InvMass;
        Body2.Sweep.A += Body2.InvI * B2Math.CrossVV(r2, P);
        Body1.SynchronizeTransform();
        Body2.SynchronizeTransform();

        return Math.Abs(C) < B2Settings.b2_linearSlop;
    }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/Joints/b2RevoluteJoint.as (fixed lamps, glass hinges, elevator motor)
/// </summary>
public sealed class B2RevoluteJointDef : B2JointDef
{
    public B2Vec2 LocalAnchor1 { get; set; }
    public B2Vec2 LocalAnchor2 { get; set; }
    public double ReferenceAngle { get; set; }
    public bool EnableLimit { get; set; }
    public double LowerAngle { get; set; }
    public double UpperAngle { get; set; }
    public bool EnableMotor { get; set; }
    public double MotorSpeed { get; set; }
    public double MaxMotorTorque { get; set; }

    public void Initialize(B2Body b1, B2Body b2, B2Vec2 anchor)
    {
        Body1 = b1;
        Body2 = b2;
        LocalAnchor1 = b1.GetLocalPoint(anchor);
        LocalAnchor2 = b2.GetLocalPoint(anchor);
        ReferenceAngle = b2.GetAngle() - b1.GetAngle();
    }
}

public sealed class B2RevoluteJoint : B2Joint
{
    public B2Vec2 LocalAnchor1 { get; }
    public B2Vec2 LocalAnchor2 { get; }
    public double ReferenceAngle { get; }
    public bool EnableLimit { get; set; }
    public double LowerAngle { get; set; }
    public double UpperAngle { get; set; }
    public bool EnableMotor { get; set; }
    public double MotorSpeed { get; set; }
    public double MaxMotorTorque { get; set; }

    private B2Mat22 _pivotMass;
    private double _motorMass;
    private B2Vec2 _pivotImpulse;
    private double _motorImpulse;
    private double _limitImpulse;
    private int _limitState; // 0=inactive, 1=lower, 2=upper, 3=equal

    public B2RevoluteJoint(B2RevoluteJointDef def) : base(def)
    {
        LocalAnchor1 = def.LocalAnchor1;
        LocalAnchor2 = def.LocalAnchor2;
        ReferenceAngle = def.ReferenceAngle;
        EnableLimit = def.EnableLimit;
        LowerAngle = def.LowerAngle;
        UpperAngle = def.UpperAngle;
        EnableMotor = def.EnableMotor;
        MotorSpeed = def.MotorSpeed;
        MaxMotorTorque = def.MaxMotorTorque;
    }

    public override void InitVelocityConstraints(in B2TimeStep step)
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);

        double m1 = Body1.InvMass, m2 = Body2.InvMass;
        double i1 = Body1.InvI, i2 = Body2.InvI;

        var K = new B2Mat22(
            new B2Vec2(m1 + m2 + i1 * r1.Y * r1.Y + i2 * r2.Y * r2.Y, -i1 * r1.X * r1.Y - i2 * r2.X * r2.Y),
            new B2Vec2(-i1 * r1.X * r1.Y - i2 * r2.X * r2.Y, m1 + m2 + i1 * r1.X * r1.X + i2 * r2.X * r2.X));
        _pivotMass = K.GetInverse();

        _motorMass = (i1 + i2) > 0 ? 1.0 / (i1 + i2) : 0.0;
        if (!EnableMotor) _motorImpulse = 0.0;

        if (EnableLimit)
        {
            double jointAngle = Body2.Sweep.A - Body1.Sweep.A - ReferenceAngle;
            if (Math.Abs(UpperAngle - LowerAngle) < 2.0 * B2Settings.b2_angularSlop)
                _limitState = 3;
            else if (jointAngle <= LowerAngle)
            {
                if (_limitState != 1) _limitImpulse = 0.0;
                _limitState = 1;
            }
            else if (jointAngle >= UpperAngle)
            {
                if (_limitState != 2) _limitImpulse = 0.0;
                _limitState = 2;
            }
            else
            {
                _limitState = 0;
                _limitImpulse = 0.0;
            }
        }
        else
        {
            _limitState = 0;
            _limitImpulse = 0.0;
        }

        if (step.WarmStarting)
        {
            _pivotImpulse *= step.DtRatio;
            _motorImpulse *= step.DtRatio;
            _limitImpulse *= step.DtRatio;

            Body1.LinearVelocity -= _pivotImpulse * m1;
            Body1.AngularVelocity -= i1 * (B2Math.CrossVV(r1, _pivotImpulse) + _motorImpulse + _limitImpulse);
            Body2.LinearVelocity += _pivotImpulse * m2;
            Body2.AngularVelocity += i2 * (B2Math.CrossVV(r2, _pivotImpulse) + _motorImpulse + _limitImpulse);
        }
        else
        {
            _pivotImpulse = B2Vec2.Zero;
            _motorImpulse = 0.0;
            _limitImpulse = 0.0;
        }
    }

    public override void SolveVelocityConstraints(in B2TimeStep step)
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);

        var p1v = Body1.LinearVelocity + B2Math.CrossFV(Body1.AngularVelocity, r1);
        var p2v = Body2.LinearVelocity + B2Math.CrossFV(Body2.AngularVelocity, r2);
        var impulse = B2Math.MulMV(_pivotMass, -(p2v - p1v));
        _pivotImpulse += impulse;

        Body1.LinearVelocity -= impulse * Body1.InvMass;
        Body1.AngularVelocity -= Body1.InvI * B2Math.CrossVV(r1, impulse);
        Body2.LinearVelocity += impulse * Body2.InvMass;
        Body2.AngularVelocity += Body2.InvI * B2Math.CrossVV(r2, impulse);

        if (EnableMotor && _limitState != 3)
        {
            double motorCdot = Body2.AngularVelocity - Body1.AngularVelocity - MotorSpeed;
            double motorImpulse = -_motorMass * motorCdot;
            double old = _motorImpulse;
            double maxImp = step.Dt * MaxMotorTorque;
            _motorImpulse = B2Math.Clamp(_motorImpulse + motorImpulse, -maxImp, maxImp);
            motorImpulse = _motorImpulse - old;
            Body1.AngularVelocity -= Body1.InvI * motorImpulse;
            Body2.AngularVelocity += Body2.InvI * motorImpulse;
        }

        if (EnableLimit && _limitState != 0)
        {
            double limitCdot = Body2.AngularVelocity - Body1.AngularVelocity;
            double limitImpulse = -_motorMass * limitCdot;
            if (_limitState == 3)
            {
                _limitImpulse += limitImpulse;
            }
            else if (_limitState == 1)
            {
                double old = _limitImpulse;
                _limitImpulse = B2Math.Max(_limitImpulse + limitImpulse, 0.0);
                limitImpulse = _limitImpulse - old;
            }
            else if (_limitState == 2)
            {
                double old = _limitImpulse;
                _limitImpulse = B2Math.Min(_limitImpulse + limitImpulse, 0.0);
                limitImpulse = _limitImpulse - old;
            }
            Body1.AngularVelocity -= Body1.InvI * limitImpulse;
            Body2.AngularVelocity += Body2.InvI * limitImpulse;
        }
    }

    public override bool SolvePositionConstraints()
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);
        var C = (Body2.Sweep.C + r2) - (Body1.Sweep.C + r1);
        double posErr = C.Length();

        double m1 = Body1.InvMass, m2 = Body2.InvMass;
        double i1 = Body1.InvI, i2 = Body2.InvI;
        var K = new B2Mat22(
            new B2Vec2(m1 + m2 + i1 * r1.Y * r1.Y + i2 * r2.Y * r2.Y, -i1 * r1.X * r1.Y - i2 * r2.X * r2.Y),
            new B2Vec2(-i1 * r1.X * r1.Y - i2 * r2.X * r2.Y, m1 + m2 + i1 * r1.X * r1.X + i2 * r2.X * r2.X));
        var impulse = K.Solve(-C.X, -C.Y);

        Body1.Sweep.C -= impulse * m1;
        Body1.Sweep.A -= i1 * B2Math.CrossVV(r1, impulse);
        Body2.Sweep.C += impulse * m2;
        Body2.Sweep.A += i2 * B2Math.CrossVV(r2, impulse);

        double angErr = 0.0;
        if (EnableLimit && _limitState != 0)
        {
            double angle = Body2.Sweep.A - Body1.Sweep.A - ReferenceAngle;
            double limitC = 0.0;
            if (_limitState == 3)
            {
                limitC = B2Math.Clamp(angle, -B2Settings.b2_maxAngularCorrection, B2Settings.b2_maxAngularCorrection);
                angErr = Math.Abs(angle);
            }
            else if (_limitState == 1)
            {
                limitC = B2Math.Clamp(angle - LowerAngle + B2Settings.b2_angularSlop, -B2Settings.b2_maxAngularCorrection, 0.0);
                angErr = LowerAngle - angle;
            }
            else if (_limitState == 2)
            {
                limitC = B2Math.Clamp(angle - UpperAngle - B2Settings.b2_angularSlop, 0.0, B2Settings.b2_maxAngularCorrection);
                angErr = angle - UpperAngle;
            }

            double limImp = -_motorMass * limitC;
            Body1.Sweep.A -= i1 * limImp;
            Body2.Sweep.A += i2 * limImp;
        }

        Body1.SynchronizeTransform();
        Body2.SynchronizeTransform();
        return posErr <= B2Settings.b2_linearSlop && angErr <= B2Settings.b2_angularSlop;
    }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/Joints/b2PrismaticJoint.as (elevator vertical rail)
/// </summary>
public sealed class B2PrismaticJointDef : B2JointDef
{
    public B2Vec2 LocalAnchor1 { get; set; }
    public B2Vec2 LocalAnchor2 { get; set; }
    public B2Vec2 LocalAxis1 { get; set; } = new(1, 0);
    public double ReferenceAngle { get; set; }

    public void Initialize(B2Body b1, B2Body b2, B2Vec2 anchor, B2Vec2 axis)
    {
        Body1 = b1;
        Body2 = b2;
        LocalAnchor1 = b1.GetLocalPoint(anchor);
        LocalAnchor2 = b2.GetLocalPoint(anchor);
        var localAxis = B2Math.MulTMV(b1.XForm.R, axis);
        localAxis.Normalize();
        LocalAxis1 = localAxis;
        ReferenceAngle = b2.GetAngle() - b1.GetAngle();
    }
}

public sealed class B2PrismaticJoint : B2Joint
{
    public B2Vec2 LocalAnchor1 { get; }
    public B2Vec2 LocalAnchor2 { get; }
    public B2Vec2 LocalAxis1 { get; }
    public double ReferenceAngle { get; }

    private B2Vec2 _perp;
    private double _s1, _s2;
    private double _linearMass;
    private double _angularMass;
    private double _linearImpulse;
    private double _angularImpulse;

    public B2PrismaticJoint(B2PrismaticJointDef def) : base(def)
    {
        LocalAnchor1 = def.LocalAnchor1;
        LocalAnchor2 = def.LocalAnchor2;
        LocalAxis1 = def.LocalAxis1;
        ReferenceAngle = def.ReferenceAngle;
    }

    public override void InitVelocityConstraints(in B2TimeStep step)
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);
        var d = (Body2.Sweep.C + r2) - (Body1.Sweep.C + r1);

        var axis = B2Math.MulMV(Body1.XForm.R, LocalAxis1);
        _perp = new B2Vec2(-axis.Y, axis.X);
        _s1 = B2Math.CrossVV(d + r1, _perp);
        _s2 = B2Math.CrossVV(r2, _perp);

        double kLin = Body1.InvMass + Body2.InvMass + Body1.InvI * _s1 * _s1 + Body2.InvI * _s2 * _s2;
        _linearMass = kLin > 0 ? 1.0 / kLin : 0.0;

        double kAng = Body1.InvI + Body2.InvI;
        _angularMass = kAng > 0 ? 1.0 / kAng : 0.0;

        if (step.WarmStarting)
        {
            _linearImpulse *= step.DtRatio;
            _angularImpulse *= step.DtRatio;
            var P = _perp * _linearImpulse;
            Body1.LinearVelocity -= P * Body1.InvMass;
            Body1.AngularVelocity -= Body1.InvI * (_s1 * _linearImpulse + _angularImpulse);
            Body2.LinearVelocity += P * Body2.InvMass;
            Body2.AngularVelocity += Body2.InvI * (_s2 * _linearImpulse + _angularImpulse);
        }
        else
        {
            _linearImpulse = 0;
            _angularImpulse = 0;
        }
    }

    public override void SolveVelocityConstraints(in B2TimeStep step)
    {
        double cdotLin = B2Math.Dot(_perp, Body2.LinearVelocity - Body1.LinearVelocity) + _s2 * Body2.AngularVelocity - _s1 * Body1.AngularVelocity;
        double dLin = -_linearMass * cdotLin;
        _linearImpulse += dLin;

        var P = _perp * dLin;
        Body1.LinearVelocity -= P * Body1.InvMass;
        Body1.AngularVelocity -= Body1.InvI * _s1 * dLin;
        Body2.LinearVelocity += P * Body2.InvMass;
        Body2.AngularVelocity += Body2.InvI * _s2 * dLin;

        double cdotAng = Body2.AngularVelocity - Body1.AngularVelocity;
        double dAng = -_angularMass * cdotAng;
        _angularImpulse += dAng;
        Body1.AngularVelocity -= Body1.InvI * dAng;
        Body2.AngularVelocity += Body2.InvI * dAng;
    }

    public override bool SolvePositionConstraints()
    {
        var r1 = B2Math.MulMV(Body1.XForm.R, LocalAnchor1 - Body1.Sweep.LocalCenter);
        var r2 = B2Math.MulMV(Body2.XForm.R, LocalAnchor2 - Body2.Sweep.LocalCenter);
        var d = (Body2.Sweep.C + r2) - (Body1.Sweep.C + r1);
        var axis = B2Math.MulMV(Body1.XForm.R, LocalAxis1);
        var perp = new B2Vec2(-axis.Y, axis.X);

        double c1 = B2Math.Dot(perp, d);
        double c2 = Body2.Sweep.A - Body1.Sweep.A - ReferenceAngle;

        double impLin = -_linearMass * B2Math.Clamp(c1, -B2Settings.b2_maxLinearCorrection, B2Settings.b2_maxLinearCorrection);
        var P = perp * impLin;
        Body1.Sweep.C -= P * Body1.InvMass;
        Body2.Sweep.C += P * Body2.InvMass;

        double impAng = -_angularMass * B2Math.Clamp(c2, -B2Settings.b2_maxAngularCorrection, B2Settings.b2_maxAngularCorrection);
        Body1.Sweep.A -= Body1.InvI * impAng;
        Body2.Sweep.A += Body2.InvI * impAng;

        Body1.SynchronizeTransform();
        Body2.SynchronizeTransform();
        return Math.Abs(c1) <= B2Settings.b2_linearSlop && Math.Abs(c2) <= B2Settings.b2_angularSlop;
    }
}
