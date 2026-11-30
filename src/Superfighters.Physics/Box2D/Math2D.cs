namespace Superfighters.Physics.Box2D;

/// <summary>
/// 1:1 Port of Code/Box2D/Common/b2Settings.as
/// </summary>
public static class B2Settings
{
    public const int USHRT_MAX = 65535;
    public const double b2_pi = Math.PI;
    public const int b2_maxManifoldPoints = 2;
    public const int b2_maxPolygonVertices = 8;
    public const int b2_maxProxies = 2048;
    public const int b2_maxPairs = 8 * b2_maxProxies;
    public const double b2_linearSlop = 0.005;
    public const double b2_angularSlop = 2.0 / 180.0 * b2_pi;
    public const double b2_toiSlop = 8.0 * b2_linearSlop;
    public const int b2_maxTOIContactsPerIsland = 32;
    public const double b2_velocityThreshold = 1.0;
    public const double b2_maxLinearCorrection = 0.2;
    public const double b2_maxAngularCorrection = 8.0 / 180.0 * b2_pi;
    public const double b2_maxLinearVelocity = 200.0;
    public const double b2_maxLinearVelocitySquared = b2_maxLinearVelocity * b2_maxLinearVelocity;
    public const double b2_maxAngularVelocity = 250.0;
    public const double b2_maxAngularVelocitySquared = b2_maxAngularVelocity * b2_maxAngularVelocity;
    public const double b2_contactBaumgarte = 0.4;
    public const double b2_timeToSleep = 0.5;
    public const double b2_linearSleepTolerance = 0.01;
    public const double b2_angularSleepTolerance = 2.0 / 180.0;
    public const double PixelsPerMeter = 30.0;
}

/// <summary>
/// 1:1 Port of Code/Box2D/Common/Math/b2Vec2.as
/// </summary>
public struct B2Vec2
{
    public double X;
    public double Y;

    public B2Vec2(double x = 0, double y = 0)
    {
        X = x;
        Y = y;
    }

    public static B2Vec2 Zero => new(0, 0);
    public void SetZero() { X = 0; Y = 0; }
    public void Set(double x = 0, double y = 0) { X = x; Y = y; }
    public readonly B2Vec2 Negative() => new(-X, -Y);
    public readonly double Length() => Math.Sqrt(X * X + Y * Y);
    public readonly double LengthSquared() => X * X + Y * Y;
    public readonly bool IsValid() => B2Math.IsValid(X) && B2Math.IsValid(Y);

    public double Normalize()
    {
        double len = Math.Sqrt(X * X + Y * Y);
        if (len < double.Epsilon) return 0;
        double inv = 1.0 / len;
        X *= inv;
        Y *= inv;
        return len;
    }

    public static B2Vec2 operator +(B2Vec2 a, B2Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static B2Vec2 operator -(B2Vec2 a, B2Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static B2Vec2 operator -(B2Vec2 a) => new(-a.X, -a.Y);
    public static B2Vec2 operator *(B2Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static B2Vec2 operator *(double s, B2Vec2 a) => new(a.X * s, a.Y * s);
}

/// <summary>
/// 1:1 Port of Code/Box2D/Common/Math/b2Mat22.as
/// </summary>
public struct B2Mat22
{
    public B2Vec2 Col1;
    public B2Vec2 Col2;

    public B2Mat22(double angle)
    {
        double c = Math.Cos(angle);
        double s = Math.Sin(angle);
        Col1 = new B2Vec2(c, s);
        Col2 = new B2Vec2(-s, c);
    }

    public B2Mat22(B2Vec2 col1, B2Vec2 col2)
    {
        Col1 = col1;
        Col2 = col2;
    }

    public static B2Mat22 Identity => new(new B2Vec2(1, 0), new B2Vec2(0, 1));

    public void Set(double angle)
    {
        double c = Math.Cos(angle);
        double s = Math.Sin(angle);
        Col1.X = c; Col2.X = -s;
        Col1.Y = s; Col2.Y = c;
    }

    public readonly B2Mat22 GetInverse()
    {
        double a = Col1.X, b = Col2.X, c = Col1.Y, d = Col2.Y;
        double det = a * d - b * c;
        if (det != 0.0) det = 1.0 / det;
        return new B2Mat22(
            new B2Vec2(det * d, -det * c),
            new B2Vec2(-det * b, det * a));
    }

    public readonly B2Vec2 Solve(double bX, double bY)
    {
        double a11 = Col1.X, a12 = Col2.X, a21 = Col1.Y, a22 = Col2.Y;
        double det = a11 * a22 - a12 * a21;
        if (det != 0.0) det = 1.0 / det;
        return new B2Vec2(det * (a22 * bX - a12 * bY), det * (a11 * bY - a21 * bX));
    }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Common/Math/b2XForm.as
/// </summary>
public struct B2XForm
{
    public B2Vec2 Position;
    public B2Mat22 R;

    public B2XForm(B2Vec2 position, B2Mat22 r)
    {
        Position = position;
        R = r;
    }

    public static B2XForm Identity => new(B2Vec2.Zero, B2Mat22.Identity);
}

/// <summary>
/// 1:1 Port of Code/Box2D/Common/Math/b2Sweep.as
/// </summary>
public struct B2Sweep
{
    public B2Vec2 LocalCenter;
    public B2Vec2 C0;
    public B2Vec2 C;
    public double A0;
    public double A;
    public double T0;
}

/// <summary>
/// 1:1 Port of Code/Box2D/Collision/b2AABB.as
/// </summary>
public struct B2AABB
{
    public B2Vec2 LowerBound;
    public B2Vec2 UpperBound;

    public B2AABB(B2Vec2 lower, B2Vec2 upper)
    {
        LowerBound = lower;
        UpperBound = upper;
    }

    public readonly bool Overlaps(in B2AABB other)
    {
        if (other.LowerBound.X > UpperBound.X || other.LowerBound.Y > UpperBound.Y) return false;
        if (LowerBound.X > other.UpperBound.X || LowerBound.Y > other.UpperBound.Y) return false;
        return true;
    }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Collision/b2Segment.as
/// </summary>
public struct B2Segment
{
    public B2Vec2 P1;
    public B2Vec2 P2;

    public B2Segment(B2Vec2 p1, B2Vec2 p2)
    {
        P1 = p1;
        P2 = p2;
    }
}

/// <summary>
/// 1:1 Port of Code/Box2D/Common/Math/b2Math.as
/// </summary>
public static class B2Math
{
    public static bool IsValid(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
    public static double Dot(B2Vec2 a, B2Vec2 b) => a.X * b.X + a.Y * b.Y;
    public static double CrossVV(B2Vec2 a, B2Vec2 b) => a.X * b.Y - a.Y * b.X;
    public static B2Vec2 CrossVF(B2Vec2 a, double s) => new(s * a.Y, -s * a.X);
    public static B2Vec2 CrossFV(double s, B2Vec2 a) => new(-s * a.Y, s * a.X);
    public static B2Vec2 MulMV(B2Mat22 a, B2Vec2 v) => new(a.Col1.X * v.X + a.Col2.X * v.Y, a.Col1.Y * v.X + a.Col2.Y * v.Y);
    public static B2Vec2 MulTMV(B2Mat22 a, B2Vec2 v) => new(Dot(v, a.Col1), Dot(v, a.Col2));
    public static B2Vec2 MulX(B2XForm t, B2Vec2 v) => new(t.Position.X + t.R.Col1.X * v.X + t.R.Col2.X * v.Y, t.Position.Y + t.R.Col1.Y * v.X + t.R.Col2.Y * v.Y);
    public static B2Vec2 MulXT(B2XForm t, B2Vec2 v)
    {
        double dx = v.X - t.Position.X;
        double dy = v.Y - t.Position.Y;
        return new B2Vec2(dx * t.R.Col1.X + dy * t.R.Col1.Y, dx * t.R.Col2.X + dy * t.R.Col2.Y);
    }
    public static double Min(double a, double b) => a < b ? a : b;
    public static double Max(double a, double b) => a > b ? a : b;
    public static double Clamp(double a, double low, double high) => a < low ? low : (a > high ? high : a);
    public static double MixFriction(double f1, double f2) => Math.Sqrt(f1 * f2);
    public static double MixRestitution(double r1, double r2) => r1 > r2 ? r1 : r2;
}
