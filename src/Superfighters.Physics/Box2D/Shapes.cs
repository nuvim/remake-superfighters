namespace Superfighters.Physics.Box2D;

/// <summary>
/// 1:1 Port of Code/Box2D/Collision/Shapes/b2FilterData.as (including Superfighters custom flags)
/// </summary>
public sealed class B2FilterData
{
    public ushort CategoryBits { get; set; } = 1;
    public ushort MaskBits { get; set; } = 65535;
    public short GroupIndex { get; set; } = 0;
    public bool IsCloud { get; set; }
    public bool IsElevator { get; set; }
    public bool IsGhost { get; set; }

    public B2FilterData Copy() => new()
    {
        CategoryBits = CategoryBits,
        MaskBits = MaskBits,
        GroupIndex = GroupIndex,
        IsCloud = IsCloud,
        IsElevator = IsElevator,
        IsGhost = IsGhost
    };
}

public struct B2MassData
{
    public double Mass;
    public B2Vec2 Center;
    public double I;
}

public enum B2ShapeType
{
    Unknown = -1,
    Circle = 0,
    Polygon = 1
}

public abstract class B2ShapeDef
{
    public B2ShapeType Type { get; protected set; } = B2ShapeType.Unknown;
    public double Friction { get; set; } = 0.2;
    public double Restitution { get; set; } = 0.0;
    public double Density { get; set; } = 0.0;
    public bool IsSensor { get; set; }
    public B2FilterData Filter { get; set; } = new();
}

public sealed class B2CircleDef : B2ShapeDef
{
    public B2Vec2 LocalPosition { get; set; } = B2Vec2.Zero;
    public double Radius { get; set; } = 1.0;

    public B2CircleDef()
    {
        Type = B2ShapeType.Circle;
    }
}

public sealed class B2PolygonDef : B2ShapeDef
{
    public B2Vec2[] Vertices { get; } = new B2Vec2[B2Settings.b2_maxPolygonVertices];
    public int VertexCount { get; set; }

    public B2PolygonDef()
    {
        Type = B2ShapeType.Polygon;
    }

    public void SetAsBox(double hx, double hy)
    {
        VertexCount = 4;
        Vertices[0] = new B2Vec2(-hx, -hy);
        Vertices[1] = new B2Vec2(hx, -hy);
        Vertices[2] = new B2Vec2(hx, hy);
        Vertices[3] = new B2Vec2(-hx, hy);
    }

    public void SetAsOrientedBox(double hx, double hy, B2Vec2 center, double angle)
    {
        SetAsBox(hx, hy);
        var xf = new B2XForm(center, new B2Mat22(angle));
        for (int i = 0; i < VertexCount; i++)
        {
            Vertices[i] = B2Math.MulX(xf, Vertices[i]);
        }
    }

    public void SetVertices(IReadOnlyList<B2Vec2> verts)
    {
        int count = Math.Min(verts.Count, B2Settings.b2_maxPolygonVertices);
        VertexCount = count;
        for (int i = 0; i < count; i++)
            Vertices[i] = verts[i];
    }
}

public abstract class B2Shape
{
    public B2ShapeType Type { get; protected set; }
    public B2Body Body { get; internal set; } = null!;
    public double Friction { get; set; }
    public double Restitution { get; set; }
    public double Density { get; set; }
    public bool IsSensor { get; set; }
    public B2FilterData Filter { get; set; }
    public B2AABB CachedAABB;

    protected B2Shape(B2ShapeDef def)
    {
        Type = def.Type;
        Friction = def.Friction;
        Restitution = def.Restitution;
        Density = def.Density;
        IsSensor = def.IsSensor;
        Filter = def.Filter.Copy();
    }

    public abstract void ComputeMass(out B2MassData massData);
    public abstract void ComputeAABB(out B2AABB aabb, in B2XForm xf);
    public abstract bool TestPoint(in B2XForm xf, B2Vec2 p);
    public abstract bool TestSegment(in B2XForm xf, out double lambda, out B2Vec2 normal, in B2Segment segment, double maxLambda);
}

/// <summary>
/// 1:1 Port of Code/Box2D/Collision/Shapes/b2CircleShape.as
/// </summary>
public sealed class B2CircleShape : B2Shape
{
    public B2Vec2 LocalPosition { get; }
    public double Radius { get; }

    public B2CircleShape(B2CircleDef def) : base(def)
    {
        LocalPosition = def.LocalPosition;
        Radius = def.Radius;
    }

    public override void ComputeMass(out B2MassData massData)
    {
        massData.Mass = Density * B2Settings.b2_pi * Radius * Radius;
        massData.Center = LocalPosition;
        massData.I = massData.Mass * (0.5 * Radius * Radius + B2Math.Dot(LocalPosition, LocalPosition));
    }

    public override void ComputeAABB(out B2AABB aabb, in B2XForm xf)
    {
        var p = B2Math.MulX(xf, LocalPosition);
        aabb = new B2AABB(new B2Vec2(p.X - Radius, p.Y - Radius), new B2Vec2(p.X + Radius, p.Y + Radius));
    }

    public override bool TestPoint(in B2XForm xf, B2Vec2 p)
    {
        var center = B2Math.MulX(xf, LocalPosition);
        double dx = p.X - center.X;
        double dy = p.Y - center.Y;
        return dx * dx + dy * dy <= Radius * Radius;
    }

    public override bool TestSegment(in B2XForm xf, out double lambda, out B2Vec2 normal, in B2Segment segment, double maxLambda)
    {
        lambda = 0;
        normal = B2Vec2.Zero;
        var pos = B2Math.MulX(xf, LocalPosition);
        double sx = segment.P1.X - pos.X;
        double sy = segment.P1.Y - pos.Y;
        double b = sx * sx + sy * sy - Radius * Radius;
        if (b < 0.0) return false;

        double rx = segment.P2.X - segment.P1.X;
        double ry = segment.P2.Y - segment.P1.Y;
        double c = sx * rx + sy * ry;
        double rr = rx * rx + ry * ry;
        double sigma = c * c - rr * b;
        if (sigma < 0.0 || rr < double.Epsilon) return false;

        double a = -(c + Math.Sqrt(sigma));
        if (a >= 0.0 && a <= maxLambda * rr)
        {
            a /= rr;
            lambda = a;
            normal = new B2Vec2(sx + a * rx, sy + a * ry);
            normal.Normalize();
            return true;
        }
        return false;
    }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Collision/Shapes/b2PolygonShape.as
/// </summary>
public sealed class B2PolygonShape : B2Shape
{
    public B2Vec2 Centroid { get; }
    public B2Vec2[] Vertices { get; }
    public B2Vec2[] Normals { get; }
    public int VertexCount { get; }

    public B2PolygonShape(B2PolygonDef def) : base(def)
    {
        VertexCount = def.VertexCount;
        Vertices = new B2Vec2[VertexCount];
        Normals = new B2Vec2[VertexCount];

        for (int i = 0; i < VertexCount; i++)
            Vertices[i] = def.Vertices[i];

        // Ensure positive signed area (same orientation as Box2DFlash 2.0)
        double area2 = 0;
        for (int i = 0; i < VertexCount; i++)
        {
            var p1 = Vertices[i];
            var p2 = Vertices[(i + 1) % VertexCount];
            area2 += p1.X * p2.Y - p1.Y * p2.X;
        }
        if (area2 < 0)
        {
            Array.Reverse(Vertices);
        }

        // AS3: b2PolygonShape.as:59-68
        for (int i = 0; i < VertexCount; i++)
        {
            int i1 = i;
            int i2 = i + 1 < VertexCount ? i + 1 : 0;
            double ex = Vertices[i2].X - Vertices[i1].X;
            double ey = Vertices[i2].Y - Vertices[i1].Y;
            double len = Math.Sqrt(ex * ex + ey * ey);
            Normals[i] = len > 1e-12 ? new B2Vec2(ey / len, -ex / len) : new B2Vec2(0, -1);
        }

        Centroid = ComputeCentroid(Vertices, VertexCount);
    }

    public static B2Vec2 ComputeCentroid(B2Vec2[] vs, int count)
    {
        var c = B2Vec2.Zero;
        double area = 0.0;
        const double inv3 = 1.0 / 3.0;
        for (int i = 0; i < count; i++)
        {
            var p2 = vs[i];
            var p3 = i + 1 < count ? vs[i + 1] : vs[0];
            double d = p2.X * p3.Y - p2.Y * p3.X;
            double triArea = 0.5 * d;
            area += triArea;
            c.X += triArea * inv3 * (p2.X + p3.X);
            c.Y += triArea * inv3 * (p2.Y + p3.Y);
        }
        if (Math.Abs(area) > 1e-12)
        {
            c.X /= area;
            c.Y /= area;
        }
        return c;
    }

    public override void ComputeMass(out B2MassData massData)
    {
        var center = B2Vec2.Zero;
        double area = 0.0;
        double I = 0.0;
        const double inv3 = 1.0 / 3.0;

        for (int i = 0; i < VertexCount; i++)
        {
            var e1 = Vertices[i];
            var e2 = i + 1 < VertexCount ? Vertices[i + 1] : Vertices[0];
            double D = e1.X * e2.Y - e1.Y * e2.X;
            double triArea = 0.5 * D;
            area += triArea;
            center.X += triArea * inv3 * (e1.X + e2.X);
            center.Y += triArea * inv3 * (e1.Y + e2.Y);

            double intx2 = inv3 * (0.25 * (e1.X * e1.X + e2.X * e1.X + e2.X * e2.X));
            double inty2 = inv3 * (0.25 * (e1.Y * e1.Y + e2.Y * e1.Y + e2.Y * e2.Y));
            I += D * (intx2 + inty2);
        }

        massData.Mass = Density * area;
        if (Math.Abs(area) > 1e-12)
        {
            center.X /= area;
            center.Y /= area;
        }
        massData.Center = center;
        massData.I = Density * I;
    }

    public override void ComputeAABB(out B2AABB aabb, in B2XForm xf)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = -double.MaxValue, maxY = -double.MaxValue;
        for (int i = 0; i < VertexCount; i++)
        {
            var v = B2Math.MulX(xf, Vertices[i]);
            if (v.X < minX) minX = v.X;
            if (v.Y < minY) minY = v.Y;
            if (v.X > maxX) maxX = v.X;
            if (v.Y > maxY) maxY = v.Y;
        }
        aabb = new B2AABB(new B2Vec2(minX, minY), new B2Vec2(maxX, maxY));
    }

    public override bool TestPoint(in B2XForm xf, B2Vec2 p)
    {
        // AS3: b2PolygonShape.as:219-243
        var pLocal = B2Math.MulXT(xf, p);
        for (int i = 0; i < VertexCount; i++)
        {
            double dot = Normals[i].X * (pLocal.X - Vertices[i].X) + Normals[i].Y * (pLocal.Y - Vertices[i].Y);
            if (dot > 0.0) return false;
        }
        return true;
    }

    public override bool TestSegment(in B2XForm xf, out double lambda, out B2Vec2 normal, in B2Segment segment, double maxLambda)
    {
        // AS3: b2PolygonShape.as:245-315
        lambda = 0;
        normal = B2Vec2.Zero;
        double lower = 0.0;
        double upper = maxLambda;

        var p1 = B2Math.MulXT(xf, segment.P1);
        var p2 = B2Math.MulXT(xf, segment.P2);
        double dx = p2.X - p1.X;
        double dy = p2.Y - p1.Y;
        int index = -1;

        for (int i = 0; i < VertexCount; i++)
        {
            double numerator = Normals[i].X * (Vertices[i].X - p1.X) + Normals[i].Y * (Vertices[i].Y - p1.Y);
            double denominator = Normals[i].X * dx + Normals[i].Y * dy;
            if (denominator == 0.0)
            {
                if (numerator < 0.0) return false;
            }
            else
            {
                if (denominator < 0.0 && numerator < lower * denominator)
                {
                    lower = numerator / denominator;
                    index = i;
                }
                else if (denominator > 0.0 && numerator < upper * denominator)
                {
                    upper = numerator / denominator;
                }
            }
            if (upper < lower) return false;
        }

        if (index >= 0)
        {
            lambda = lower;
            normal = B2Math.MulMV(xf.R, Normals[index]);
            return true;
        }
        return false;
    }
}
