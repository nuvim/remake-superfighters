namespace Superfighters.Physics.Box2D;

public struct B2TimeStep
{
    public double Dt;
    public double InvDt;
    public double DtRatio;
    public int MaxIterations;
    public bool WarmStarting;
    public bool PositionCorrection;
}

public sealed class B2ContactPoint
{
    public B2Shape Shape1 { get; set; } = null!;
    public B2Shape Shape2 { get; set; } = null!;
    public B2Vec2 Position;
    public B2Vec2 Normal;
}

public sealed class B2ContactResult
{
    public B2Shape Shape1 { get; set; } = null!;
    public B2Shape Shape2 { get; set; } = null!;
    public B2Vec2 Position;
    public B2Vec2 Normal;
    public double NormalImpulse;
    public double TangentImpulse;
}

public interface IB2ContactListener
{
    void OnContactAdded(B2ContactPoint point) { }
    void OnContactResult(B2ContactResult result);
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/b2ContactFilter.as (lines 19-106)
/// </summary>
public class B2ContactFilter
{
    public static readonly B2ContactFilter Default = new();

    public virtual bool ShouldCollide(B2Shape shape1, B2Shape shape2)
    {
        var f1 = shape1.Filter;
        var f2 = shape2.Filter;

        // Check both orderings for one-way cloud/elevator/ghost rules
        if (!CheckSpecialFilter(shape1, shape2, f1, f2)) return false;
        if (!CheckSpecialFilter(shape2, shape1, f2, f1)) return false;

        var b1 = shape1.Body;
        var b2 = shape2.Body;
        var ud1 = b1.UserData;
        var ud2 = b2.UserData;

        if (!b1.IsStatic() && !b2.IsStatic() && ud1 != null && ud2 != null)
        {
            if (ud1.IsThrowableFragile && ud2.IsThrowableObject)
            {
                ud1.OnForceDestruction?.Invoke();
                return false;
            }
            if (ud2.IsThrowableFragile && ud1.IsThrowableObject)
            {
                ud2.OnForceDestruction?.Invoke();
                return false;
            }
        }

        if (!b1.IsStatic() && ud1 != null && ud2 != null && ud1.IgnoreCoverId != -1)
        {
            if (ud2.IdNumber == ud1.IgnoreCoverId) return false;
        }
        if (!b2.IsStatic() && ud1 != null && ud2 != null && ud2.IgnoreCoverId != -1)
        {
            if (ud1.IdNumber == ud2.IgnoreCoverId) return false;
        }

        if (f1.GroupIndex == f2.GroupIndex && f1.GroupIndex != 0)
            return f1.GroupIndex > 0;

        return (f1.MaskBits & f2.CategoryBits) != 0 && (f1.CategoryBits & f2.MaskBits) != 0;
    }

    private static bool CheckSpecialFilter(B2Shape s1, B2Shape s2, B2FilterData f1, B2FilterData f2)
    {
        // AS3: b2ContactFilter.as:30-67
        if (f1.IsCloud)
        {
            if (s1.Body.GetAngle() != 0.0)
            {
                double dx = s1.Body.GetPosition().X - s2.Body.GetPosition().X;
                double dy = s1.Body.GetPosition().Y - s2.Body.GetPosition().Y;
                double cos = s1.Body.CosNegAngle;
                double sin = s1.Body.SinNegAngle;
                double rx = dx * cos + dy * -sin;
                double ry = dx * sin + dy * cos;
                double ang = Math.Atan2(ry, rx);
                if (ang < -0.35 && ang > -2.79)
                    return false;
            }
            else if (s2.Body.GetLinearVelocity().Y < 0.0)
            {
                if (s1.Body.GetPosition().Y < s2.Body.GetPosition().Y - s2.Body.GetLinearVelocity().Y)
                    return false;
            }
        }
        else if (f1.IsElevator)
        {
            if (s2.Body.GetPosition().Y >= s1.Body.GetPosition().Y)
                return false;
        }
        else if (f2.IsGhost)
        {
            if (s1.Body.IsStatic())
                return false;
        }

        return true;
    }
}

public sealed class B2Contact
{
    public B2Shape Shape1 { get; }
    public B2Shape Shape2 { get; }
    public B2Manifold Manifold { get; } = new();
    public double Friction { get; }
    public double Restitution { get; }

    public B2Contact(B2Shape s1, B2Shape s2)
    {
        Shape1 = s1;
        Shape2 = s2;
        Friction = B2Math.MixFriction(s1.Friction, s2.Friction);
        Restitution = B2Math.MixRestitution(s1.Restitution, s2.Restitution);
    }

    public void Evaluate()
    {
        // Save previous impulses for warm starting
        int oldCount = Manifold.PointCount;
        Span<uint> oldIds = stackalloc uint[2];
        Span<double> oldNormal = stackalloc double[2];
        Span<double> oldTangent = stackalloc double[2];
        for (int i = 0; i < oldCount; i++)
        {
            oldIds[i] = Manifold.Points[i].Id.Key;
            oldNormal[i] = Manifold.Points[i].NormalImpulse;
            oldTangent[i] = Manifold.Points[i].TangentImpulse;
        }

        var xf1 = Shape1.Body.XForm;
        var xf2 = Shape2.Body.XForm;

        if (Shape1 is B2PolygonShape p1 && Shape2 is B2PolygonShape p2)
        {
            B2Collision.CollidePolygons(Manifold, p1, xf1, p2, xf2);
        }
        else if (Shape1 is B2CircleShape c1 && Shape2 is B2CircleShape c2)
        {
            B2Collision.CollideCircles(Manifold, c1, xf1, c2, xf2);
        }
        else if (Shape1 is B2PolygonShape poly && Shape2 is B2CircleShape circ)
        {
            B2Collision.CollidePolygonAndCircle(Manifold, poly, xf1, circ, xf2);
        }
        else if (Shape1 is B2CircleShape circA && Shape2 is B2PolygonShape polyB)
        {
            B2Collision.CollidePolygonAndCircle(Manifold, polyB, xf2, circA, xf1);
            // Flip normal and swap local points so normal points from Shape1 to Shape2
            Manifold.Normal = -Manifold.Normal;
            for (int i = 0; i < Manifold.PointCount; i++)
            {
                var pt = Manifold.Points[i];
                (pt.LocalPoint1, pt.LocalPoint2) = (pt.LocalPoint2, pt.LocalPoint1);
            }
        }

        // Restore warm-started impulses by contact ID
        for (int i = 0; i < Manifold.PointCount; i++)
        {
            var pt = Manifold.Points[i];
            pt.NormalImpulse = 0;
            pt.TangentImpulse = 0;
            uint key = pt.Id.Key;
            for (int j = 0; j < oldCount; j++)
            {
                if (oldIds[j] == key)
                {
                    pt.NormalImpulse = oldNormal[j];
                    pt.TangentImpulse = oldTangent[j];
                    break;
                }
            }
        }
    }
}

public sealed class B2ContactConstraintPoint
{
    public B2Vec2 LocalAnchor1;
    public B2Vec2 LocalAnchor2;
    public B2Vec2 R1;
    public B2Vec2 R2;
    public double NormalImpulse;
    public double TangentImpulse;
    public double PositionImpulse;
    public double NormalMass;
    public double TangentMass;
    public double EqualizedMass;
    public double Separation;
    public double VelocityBias;
}

public sealed class B2ContactConstraint
{
    public B2ContactConstraintPoint[] Points { get; } = { new(), new() };
    public B2Vec2 Normal;
    public B2Manifold Manifold { get; set; } = null!;
    public B2Shape Shape1 { get; set; } = null!;
    public B2Shape Shape2 { get; set; } = null!;
    public B2Body Body1 { get; set; } = null!;
    public B2Body Body2 { get; set; } = null!;
    public double Friction;
    public double Restitution;
    public int PointCount;
}

/// <summary>
/// 1:1 Port of Code/Box2D/Dynamics/Contacts/b2ContactSolver.as (lines 19-468)
/// </summary>
public sealed class B2ContactSolver
{
    public List<B2ContactConstraint> Constraints { get; } = new(64);
    private readonly List<B2ContactConstraint> _pool = new(64);

    public B2ContactSolver()
    {
    }

    public B2ContactSolver(B2TimeStep step, List<B2Contact> contacts)
    {
        Reset(in step, contacts);
    }

    public void Reset(in B2TimeStep step, List<B2Contact> contacts)
    {
        _ = step;
        Constraints.Clear();
        int used = 0;

        for (int i = 0; i < contacts.Count; i++)
        {
            var c = contacts[i];
            if (c.Manifold.PointCount == 0) continue;
            if (c.Shape1.IsSensor || c.Shape2.IsSensor) continue;

            var b1 = c.Shape1.Body;
            var b2 = c.Shape2.Body;
            var m = c.Manifold;
            double nx = m.Normal.X;
            double ny = m.Normal.Y;

            B2ContactConstraint cc;
            if (used < _pool.Count)
            {
                cc = _pool[used];
            }
            else
            {
                cc = new B2ContactConstraint();
                _pool.Add(cc);
            }
            used++;

            cc.Body1 = b1;
            cc.Body2 = b2;
            cc.Shape1 = c.Shape1;
            cc.Shape2 = c.Shape2;
            cc.Manifold = m;
            cc.Normal = m.Normal;
            cc.PointCount = m.PointCount;
            cc.Friction = c.Friction;
            cc.Restitution = c.Restitution;

            for (int j = 0; j < cc.PointCount; j++)
            {
                var cp = m.Points[j];
                var ccp = cc.Points[j];
                ccp.NormalImpulse = cp.NormalImpulse;
                ccp.TangentImpulse = cp.TangentImpulse;
                ccp.Separation = cp.Separation;
                ccp.PositionImpulse = 0;
                ccp.LocalAnchor1 = cp.LocalPoint1;
                ccp.LocalAnchor2 = cp.LocalPoint2;

                var r1 = B2Math.MulMV(b1.XForm.R, cp.LocalPoint1 - b1.Sweep.LocalCenter);
                var r2 = B2Math.MulMV(b2.XForm.R, cp.LocalPoint2 - b2.Sweep.LocalCenter);
                ccp.R1 = r1;
                ccp.R2 = r2;

                double r1Sqr = r1.X * r1.X + r1.Y * r1.Y;
                double r2Sqr = r2.X * r2.X + r2.Y * r2.Y;
                double rn1 = r1.X * nx + r1.Y * ny;
                double rn2 = r2.X * nx + r2.Y * ny;
                double kNormal = b1.InvMass + b2.InvMass +
                    b1.InvI * (r1Sqr - rn1 * rn1) + b2.InvI * (r2Sqr - rn2 * rn2);
                ccp.NormalMass = kNormal > 0 ? 1.0 / kNormal : 0.0;

                double kEqualized = b1.Mass * b1.InvMass + b2.Mass * b2.InvMass +
                    b1.Mass * b1.InvI * (r1Sqr - rn1 * rn1) + b2.Mass * b2.InvI * (r2Sqr - rn2 * rn2);
                ccp.EqualizedMass = kEqualized > 0 ? 1.0 / kEqualized : 0.0;

                double tx = ny;
                double ty = -nx;
                double rt1 = r1.X * tx + r1.Y * ty;
                double rt2 = r2.X * tx + r2.Y * ty;
                double kTangent = b1.InvMass + b2.InvMass +
                    b1.InvI * (r1Sqr - rt1 * rt1) + b2.InvI * (r2Sqr - rt2 * rt2);
                ccp.TangentMass = kTangent > 0 ? 1.0 / kTangent : 0.0;

                ccp.VelocityBias = 0.0;
                if (ccp.Separation > 0.0)
                    ccp.VelocityBias = -60.0 * ccp.Separation;

                double dvx = b2.LinearVelocity.X + -b2.AngularVelocity * r2.Y - b1.LinearVelocity.X - -b1.AngularVelocity * r1.Y;
                double dvy = b2.LinearVelocity.Y + b2.AngularVelocity * r2.X - b1.LinearVelocity.Y - b1.AngularVelocity * r1.X;
                double vRel = nx * dvx + ny * dvy;
                if (vRel < -B2Settings.b2_velocityThreshold)
                    ccp.VelocityBias += -cc.Restitution * vRel;
            }

            Constraints.Add(cc);
        }
    }

    public void InitVelocityConstraints(in B2TimeStep step)
    {
        for (int i = 0; i < Constraints.Count; i++)
        {
            var c = Constraints[i];
            var b1 = c.Body1;
            var b2 = c.Body2;
            double nx = c.Normal.X, ny = c.Normal.Y;
            double tx = ny, ty = -nx;

            if (step.WarmStarting)
            {
                for (int j = 0; j < c.PointCount; j++)
                {
                    var ccp = c.Points[j];
                    ccp.NormalImpulse *= step.DtRatio;
                    ccp.TangentImpulse *= step.DtRatio;
                    double px = ccp.NormalImpulse * nx + ccp.TangentImpulse * tx;
                    double py = ccp.NormalImpulse * ny + ccp.TangentImpulse * ty;
                    b1.AngularVelocity -= b1.InvI * (ccp.R1.X * py - ccp.R1.Y * px);
                    b1.LinearVelocity.X -= b1.InvMass * px;
                    b1.LinearVelocity.Y -= b1.InvMass * py;
                    b2.AngularVelocity += b2.InvI * (ccp.R2.X * py - ccp.R2.Y * px);
                    b2.LinearVelocity.X += b2.InvMass * px;
                    b2.LinearVelocity.Y += b2.InvMass * py;
                }
            }
            else
            {
                for (int j = 0; j < c.PointCount; j++)
                {
                    c.Points[j].NormalImpulse = 0;
                    c.Points[j].TangentImpulse = 0;
                }
            }
        }
    }

    public void SolveVelocityConstraints()
    {
        for (int i = 0; i < Constraints.Count; i++)
        {
            var c = Constraints[i];
            var b1 = c.Body1;
            var b2 = c.Body2;
            double w1 = b1.AngularVelocity, w2 = b2.AngularVelocity;
            double invMass1 = b1.InvMass, invI1 = b1.InvI;
            double invMass2 = b2.InvMass, invI2 = b2.InvI;
            double nx = c.Normal.X, ny = c.Normal.Y;
            double tx = ny, ty = -nx;
            double friction = c.Friction;

            for (int j = 0; j < c.PointCount; j++)
            {
                var ccp = c.Points[j];
                double dvx = b2.LinearVelocity.X - w2 * ccp.R2.Y - b1.LinearVelocity.X + w1 * ccp.R1.Y;
                double dvy = b2.LinearVelocity.Y + w2 * ccp.R2.X - b1.LinearVelocity.Y - w1 * ccp.R1.X;

                double vn = dvx * nx + dvy * ny;
                double lambdaN = -ccp.NormalMass * (vn - ccp.VelocityBias);
                double vt = dvx * tx + dvy * ty;
                double lambdaT = ccp.TangentMass * -vt;

                double newImpulseN = B2Math.Max(ccp.NormalImpulse + lambdaN, 0.0);
                lambdaN = newImpulseN - ccp.NormalImpulse;

                double maxFriction = friction * ccp.NormalImpulse;
                double newImpulseT = B2Math.Clamp(ccp.TangentImpulse + lambdaT, -maxFriction, maxFriction);
                lambdaT = newImpulseT - ccp.TangentImpulse;

                double px = lambdaN * nx + lambdaT * tx;
                double py = lambdaN * ny + lambdaT * ty;

                b1.LinearVelocity.X -= invMass1 * px;
                b1.LinearVelocity.Y -= invMass1 * py;
                w1 -= invI1 * (ccp.R1.X * py - ccp.R1.Y * px);

                b2.LinearVelocity.X += invMass2 * px;
                b2.LinearVelocity.Y += invMass2 * py;
                w2 += invI2 * (ccp.R2.X * py - ccp.R2.Y * px);

                ccp.NormalImpulse = newImpulseN;
                ccp.TangentImpulse = newImpulseT;
            }

            b1.AngularVelocity = w1;
            b2.AngularVelocity = w2;
        }
    }

    public void FinalizeVelocityConstraints()
    {
        for (int i = 0; i < Constraints.Count; i++)
        {
            var c = Constraints[i];
            for (int j = 0; j < c.PointCount; j++)
            {
                c.Manifold.Points[j].NormalImpulse = c.Points[j].NormalImpulse;
                c.Manifold.Points[j].TangentImpulse = c.Points[j].TangentImpulse;
            }
        }
    }

    public bool SolvePositionConstraints(double baumgarte)
    {
        double minSeparation = 0.0;
        for (int i = 0; i < Constraints.Count; i++)
        {
            var c = Constraints[i];
            var b1 = c.Body1;
            var b2 = c.Body2;
            double invMass1 = b1.Mass * b1.InvMass;
            double invI1 = b1.Mass * b1.InvI;
            double invMass2 = b2.Mass * b2.InvMass;
            double invI2 = b2.Mass * b2.InvI;
            double nx = c.Normal.X, ny = c.Normal.Y;

            for (int j = 0; j < c.PointCount; j++)
            {
                var ccp = c.Points[j];
                var r1 = B2Math.MulMV(b1.XForm.R, ccp.LocalAnchor1 - b1.Sweep.LocalCenter);
                var r2 = B2Math.MulMV(b2.XForm.R, ccp.LocalAnchor2 - b2.Sweep.LocalCenter);

                var p1 = b1.Sweep.C + r1;
                var p2 = b2.Sweep.C + r2;
                double dpx = p2.X - p1.X;
                double dpy = p2.Y - p1.Y;
                double separation = dpx * nx + dpy * ny + ccp.Separation;
                minSeparation = B2Math.Min(minSeparation, separation);

                double C = baumgarte * B2Math.Clamp(separation + B2Settings.b2_linearSlop, -B2Settings.b2_maxLinearCorrection, 0.0);
                double dImpulse = -ccp.EqualizedMass * C;
                double impulse0 = ccp.PositionImpulse;
                ccp.PositionImpulse = B2Math.Max(impulse0 + dImpulse, 0.0);
                dImpulse = ccp.PositionImpulse - impulse0;

                double px = dImpulse * nx;
                double py = dImpulse * ny;

                b1.Sweep.C.X -= invMass1 * px;
                b1.Sweep.C.Y -= invMass1 * py;
                b1.Sweep.A -= invI1 * (r1.X * py - r1.Y * px);
                b1.SynchronizeTransform();

                b2.Sweep.C.X += invMass2 * px;
                b2.Sweep.C.Y += invMass2 * py;
                b2.Sweep.A += invI2 * (r2.X * py - r2.Y * px);
                b2.SynchronizeTransform();
            }
        }
        return minSeparation >= -1.5 * B2Settings.b2_linearSlop;
    }
}
