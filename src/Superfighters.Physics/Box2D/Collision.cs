namespace Superfighters.Physics.Box2D;

public struct B2ContactFeature
{
    public byte ReferenceEdge;
    public byte IncidentEdge;
    public byte IncidentVertex;
    public byte Flip;

    public readonly uint Key => (uint)(ReferenceEdge | (IncidentEdge << 8) | (IncidentVertex << 16) | (Flip << 24));
}

public sealed class B2ManifoldPoint
{
    public B2Vec2 LocalPoint1;
    public B2Vec2 LocalPoint2;
    public double Separation;
    public double NormalImpulse;
    public double TangentImpulse;
    public B2ContactFeature Id;
}

public sealed class B2Manifold
{
    public B2ManifoldPoint[] Points { get; } = { new(), new() };
    public B2Vec2 Normal;
    public int PointCount;
}

public struct B2ClipVertex
{
    public B2Vec2 V;
    public B2ContactFeature Id;
}

/// <summary>
/// 1:1 Port of Code/Box2D/Collision/b2Collision.as (SAT + Sutherland-Hodgman edge clipping)
/// </summary>
public static class B2Collision
{
    public const byte NullFeature = 255;

    public static int ClipSegmentToLine(B2ClipVertex[] vOut, B2ClipVertex[] vIn, B2Vec2 normal, double offset)
    {
        int numOut = 0;
        double d0 = B2Math.Dot(normal, vIn[0].V) - offset;
        double d1 = B2Math.Dot(normal, vIn[1].V) - offset;

        if (d0 <= 0.0) vOut[numOut++] = vIn[0];
        if (d1 <= 0.0) vOut[numOut++] = vIn[1];

        if (d0 * d1 < 0.0)
        {
            double interp = d0 / (d0 - d1);
            var v = new B2Vec2(
                vIn[0].V.X + interp * (vIn[1].V.X - vIn[0].V.X),
                vIn[0].V.Y + interp * (vIn[1].V.Y - vIn[0].V.Y));
            var id = d0 > 0.0 ? vIn[0].Id : vIn[1].Id;
            vOut[numOut++] = new B2ClipVertex { V = v, Id = id };
        }
        return numOut;
    }

    public static double EdgeSeparation(B2PolygonShape poly1, in B2XForm xf1, int edge1, B2PolygonShape poly2, in B2XForm xf2)
    {
        var normal1World = B2Math.MulMV(xf1.R, poly1.Normals[edge1]);
        var normal1 = B2Math.MulTMV(xf2.R, normal1World);

        int index = 0;
        double minDot = double.MaxValue;
        for (int i = 0; i < poly2.VertexCount; i++)
        {
            double dot = B2Math.Dot(poly2.Vertices[i], normal1);
            if (dot < minDot)
            {
                minDot = dot;
                index = i;
            }
        }

        var v1 = B2Math.MulX(xf1, poly1.Vertices[edge1]);
        var v2 = B2Math.MulX(xf2, poly2.Vertices[index]);
        return (v2.X - v1.X) * normal1World.X + (v2.Y - v1.Y) * normal1World.Y;
    }

    public static double FindMaxSeparation(out int edgeIndex, B2PolygonShape poly1, in B2XForm xf1, B2PolygonShape poly2, in B2XForm xf2)
    {
        int count1 = poly1.VertexCount;
        var d = B2Math.MulX(xf2, poly2.Centroid) - B2Math.MulX(xf1, poly1.Centroid);
        var dLocal1 = B2Math.MulTMV(xf1.R, d);

        int edge = 0;
        double maxDot = -double.MaxValue;
        for (int i = 0; i < count1; i++)
        {
            double dot = B2Math.Dot(poly1.Normals[i], dLocal1);
            if (dot > maxDot)
            {
                maxDot = dot;
                edge = i;
            }
        }

        double s = EdgeSeparation(poly1, xf1, edge, poly2, xf2);
        if (s > 0.0) { edgeIndex = edge; return s; }

        int prevEdge = edge - 1 >= 0 ? edge - 1 : count1 - 1;
        double sPrev = EdgeSeparation(poly1, xf1, prevEdge, poly2, xf2);
        if (sPrev > 0.0) { edgeIndex = prevEdge; return sPrev; }

        int nextEdge = edge + 1 < count1 ? edge + 1 : 0;
        double sNext = EdgeSeparation(poly1, xf1, nextEdge, poly2, xf2);
        if (sNext > 0.0) { edgeIndex = nextEdge; return sNext; }

        int bestEdge, increment;
        double bestSeparation;
        if (sPrev > s && sPrev > sNext)
        {
            increment = -1;
            bestEdge = prevEdge;
            bestSeparation = sPrev;
        }
        else if (sNext > s)
        {
            increment = 1;
            bestEdge = nextEdge;
            bestSeparation = sNext;
        }
        else
        {
            edgeIndex = edge;
            return s;
        }

        while (true)
        {
            edge = increment == -1
                ? (bestEdge - 1 >= 0 ? bestEdge - 1 : count1 - 1)
                : (bestEdge + 1 < count1 ? bestEdge + 1 : 0);

            s = EdgeSeparation(poly1, xf1, edge, poly2, xf2);
            if (s > 0.0) { edgeIndex = edge; return s; }
            if (s > bestSeparation)
            {
                bestEdge = edge;
                bestSeparation = s;
            }
            else break;
        }

        edgeIndex = bestEdge;
        return bestSeparation;
    }

    public static void FindIncidentEdge(B2ClipVertex[] c, B2PolygonShape poly1, in B2XForm xf1, int edge1, B2PolygonShape poly2, in B2XForm xf2)
    {
        var normal1 = B2Math.MulTMV(xf2.R, B2Math.MulMV(xf1.R, poly1.Normals[edge1]));
        int index = 0;
        double minDot = double.MaxValue;
        for (int i = 0; i < poly2.VertexCount; i++)
        {
            double dot = B2Math.Dot(normal1, poly2.Normals[i]);
            if (dot < minDot)
            {
                minDot = dot;
                index = i;
            }
        }

        int i1 = index;
        int i2 = i1 + 1 < poly2.VertexCount ? i1 + 1 : 0;
        c[0] = new B2ClipVertex
        {
            V = B2Math.MulX(xf2, poly2.Vertices[i1]),
            Id = new B2ContactFeature { ReferenceEdge = (byte)edge1, IncidentEdge = (byte)i1, IncidentVertex = 0 }
        };
        c[1] = new B2ClipVertex
        {
            V = B2Math.MulX(xf2, poly2.Vertices[i2]),
            Id = new B2ContactFeature { ReferenceEdge = (byte)edge1, IncidentEdge = (byte)i2, IncidentVertex = 1 }
        };
    }

    public static void CollidePolygons(B2Manifold manifold, B2PolygonShape polyA, in B2XForm xfA, B2PolygonShape polyB, in B2XForm xfB)
    {
        manifold.PointCount = 0;

        double separationA = FindMaxSeparation(out int edgeA, polyA, xfA, polyB, xfB);
        if (separationA > 0.0) return;

        double separationB = FindMaxSeparation(out int edgeB, polyB, xfB, polyA, xfA);
        if (separationB > 0.0) return;

        B2PolygonShape poly1, poly2;
        B2XForm xf1, xf2;
        int edge1;
        byte flip;

        const double kRelativeTol = 0.98;
        const double kAbsoluteTol = 0.001;

        if (separationB > kRelativeTol * separationA + kAbsoluteTol)
        {
            poly1 = polyB; poly2 = polyA;
            xf1 = xfB; xf2 = xfA;
            edge1 = edgeB;
            flip = 1;
        }
        else
        {
            poly1 = polyA; poly2 = polyB;
            xf1 = xfA; xf2 = xfB;
            edge1 = edgeA;
            flip = 0;
        }

        var incidentEdge = new B2ClipVertex[2];
        FindIncidentEdge(incidentEdge, poly1, xf1, edge1, poly2, xf2);

        int count1 = poly1.VertexCount;
        var v11 = B2Math.MulX(xf1, poly1.Vertices[edge1]);
        var v12 = B2Math.MulX(xf1, poly1.Vertices[edge1 + 1 < count1 ? edge1 + 1 : 0]);

        var sideNormal = v12 - v11;
        sideNormal.Normalize();
        var frontNormal = new B2Vec2(sideNormal.Y, -sideNormal.X);

        double frontOffset = B2Math.Dot(frontNormal, v11);
        double sideOffset1 = -B2Math.Dot(sideNormal, v11);
        double sideOffset2 = B2Math.Dot(sideNormal, v12);

        var clipPoints1 = new B2ClipVertex[2];
        var clipPoints2 = new B2ClipVertex[2];

        int np = ClipSegmentToLine(clipPoints1, incidentEdge, -sideNormal, sideOffset1);
        if (np < 2) return;

        np = ClipSegmentToLine(clipPoints2, clipPoints1, sideNormal, sideOffset2);
        if (np < 2) return;

        manifold.Normal = flip != 0 ? -frontNormal : frontNormal;

        int pointCount = 0;
        for (int i = 0; i < B2Settings.b2_maxManifoldPoints; i++)
        {
            double sep = B2Math.Dot(frontNormal, clipPoints2[i].V) - frontOffset;
            if (sep <= 0.0)
            {
                var cp = manifold.Points[pointCount];
                cp.Separation = sep;
                cp.LocalPoint1 = B2Math.MulXT(xfA, clipPoints2[i].V);
                cp.LocalPoint2 = B2Math.MulXT(xfB, clipPoints2[i].V);
                var id = clipPoints2[i].Id;
                id.Flip = flip;
                cp.Id = id;
                pointCount++;
            }
        }
        manifold.PointCount = pointCount;
    }

    public static void CollideCircles(B2Manifold manifold, B2CircleShape circle1, in B2XForm xf1, B2CircleShape circle2, in B2XForm xf2)
    {
        manifold.PointCount = 0;
        var p1 = B2Math.MulX(xf1, circle1.LocalPosition);
        var p2 = B2Math.MulX(xf2, circle2.LocalPosition);
        double dx = p2.X - p1.X;
        double dy = p2.Y - p1.Y;
        double distSqr = dx * dx + dy * dy;
        double rSum = circle1.Radius + circle2.Radius;
        if (distSqr > rSum * rSum) return;

        double sep;
        if (distSqr < double.Epsilon)
        {
            sep = -rSum;
            manifold.Normal = new B2Vec2(0, 1);
        }
        else
        {
            double dist = Math.Sqrt(distSqr);
            sep = dist - rSum;
            manifold.Normal = new B2Vec2(dx / dist, dy / dist);
        }

        manifold.PointCount = 1;
        var cp = manifold.Points[0];
        cp.Id = default;
        cp.Separation = sep;
        var worldPos = new B2Vec2(
            p1.X + (circle1.Radius + 0.5 * sep) * manifold.Normal.X,
            p1.Y + (circle1.Radius + 0.5 * sep) * manifold.Normal.Y);
        cp.LocalPoint1 = B2Math.MulXT(xf1, worldPos);
        cp.LocalPoint2 = B2Math.MulXT(xf2, worldPos);
    }

    public static void CollidePolygonAndCircle(B2Manifold manifold, B2PolygonShape polygon, in B2XForm xf1, B2CircleShape circle, in B2XForm xf2)
    {
        manifold.PointCount = 0;
        var c = B2Math.MulX(xf2, circle.LocalPosition);
        var cLocal = B2Math.MulXT(xf1, c);

        int normalIndex = 0;
        double separation = -double.MaxValue;
        double radius = circle.Radius;
        int vertexCount = polygon.VertexCount;

        for (int i = 0; i < vertexCount; i++)
        {
            double s = B2Math.Dot(polygon.Normals[i], cLocal - polygon.Vertices[i]);
            if (s > radius) return;
            if (s > separation)
            {
                separation = s;
                normalIndex = i;
            }
        }

        if (separation < double.Epsilon)
        {
            manifold.PointCount = 1;
            manifold.Normal = B2Math.MulMV(xf1.R, polygon.Normals[normalIndex]);
            var cp = manifold.Points[0];
            cp.Id = new B2ContactFeature { IncidentEdge = (byte)normalIndex, IncidentVertex = NullFeature };
            var pos = new B2Vec2(c.X - radius * manifold.Normal.X, c.Y - radius * manifold.Normal.Y);
            cp.LocalPoint1 = B2Math.MulXT(xf1, pos);
            cp.LocalPoint2 = B2Math.MulXT(xf2, pos);
            cp.Separation = separation - radius;
            return;
        }

        int vertIndex1 = normalIndex;
        int vertIndex2 = vertIndex1 + 1 < vertexCount ? vertIndex1 + 1 : 0;
        var e = polygon.Vertices[vertIndex2] - polygon.Vertices[vertIndex1];
        double length = e.Normalize();
        double u = B2Math.Dot(cLocal - polygon.Vertices[vertIndex1], e);

        B2Vec2 p;
        var id = new B2ContactFeature();
        if (u <= 0.0)
        {
            p = polygon.Vertices[vertIndex1];
            id.IncidentEdge = NullFeature;
            id.IncidentVertex = (byte)vertIndex1;
        }
        else if (u >= length)
        {
            p = polygon.Vertices[vertIndex2];
            id.IncidentEdge = NullFeature;
            id.IncidentVertex = (byte)vertIndex2;
        }
        else
        {
            p = polygon.Vertices[vertIndex1] + e * u;
            id.IncidentEdge = (byte)normalIndex;
            id.IncidentVertex = NullFeature;
        }

        var d = cLocal - p;
        double dist = d.Normalize();
        if (dist > radius) return;

        manifold.PointCount = 1;
        manifold.Normal = B2Math.MulMV(xf1.R, d);
        var pWorld = B2Math.MulX(xf1, p);
        var pt = manifold.Points[0];
        pt.Id = id;
        pt.LocalPoint1 = B2Math.MulXT(xf1, pWorld);
        pt.LocalPoint2 = B2Math.MulXT(xf2, pWorld);
        pt.Separation = dist - radius;
    }
}
