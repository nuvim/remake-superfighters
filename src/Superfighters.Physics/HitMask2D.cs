using Superfighters.Physics.Box2D;

namespace Superfighters.Physics;

public enum HitLayer
{
    World,
    Cloud,
    Ladder
}

public sealed class StaticHitBox
{
    public double CenterX { get; init; }
    public double CenterY { get; init; }
    public double HalfWidth { get; init; }
    public double HalfHeight { get; init; }
    public double CosNegAngle { get; init; }
    public double SinNegAngle { get; init; }
    public HitLayer Layer { get; init; }
    public int TiltValue { get; init; }
    public B2Body? Body { get; init; }
}

public sealed class StaticHitPolygon
{
    public double[] VertX { get; init; } = Array.Empty<double>();
    public double[] VertY { get; init; } = Array.Empty<double>();
    public double MinX { get; init; }
    public double MaxX { get; init; }
    public double MinY { get; init; }
    public double MaxY { get; init; }
    public HitLayer Layer { get; init; }
    public int TiltValue { get; init; }
    public B2Body? Body { get; init; }
}

public sealed class StaticHitCircle
{
    public double CenterX { get; init; }
    public double CenterY { get; init; }
    public double Radius { get; init; }
    public HitLayer Layer { get; init; }
    public B2Body? Body { get; init; }
}

/// <summary>
/// Analytical 1:1 equivalent of Flash MovieClip.hitTestPoint(x, y, true) for:
/// - _static_world_hitbox_mc (static ground + _static_objects_hitbox_mc dynamic boxes)
/// - _static_world_cloud_hitbox_mc (static clouds + _static_objects_cloud_hitbox_mc lifts)
/// - _static_ladder_hitbox_mc (ladders)
/// Calibrated directly against the 798,000-point golden hitmaps from superfighters.swf.
/// </summary>
public sealed class HitMask2D
{
    // Flash DrawBoxMC/DrawPolyMC uses lineStyle(0.5) around shapes already expanded by +0.5px.
    // Stroke adds 0.25px outward on each edge; exact pixel/twip rounding verified by OracleParityTests.
    public double StrokeHalfWidthPx { get; set; } = 0.25;

    private readonly List<StaticHitBox> _worldBoxes = new();
    private readonly List<StaticHitBox> _cloudBoxes = new();
    private readonly List<StaticHitBox> _ladderBoxes = new();
    private readonly List<StaticHitPolygon> _worldPolys = new();
    private readonly List<StaticHitPolygon> _cloudPolys = new();
    private readonly List<StaticHitPolygon> _ladderPolys = new();
    private readonly List<StaticHitCircle> _worldCircles = new();

    public IReadOnlyList<StaticHitBox> WorldBoxes => _worldBoxes;
    public IReadOnlyList<StaticHitBox> CloudBoxes => _cloudBoxes;
    public IReadOnlyList<StaticHitBox> LadderBoxes => _ladderBoxes;
    public IReadOnlyList<StaticHitPolygon> WorldPolys => _worldPolys;
    public IReadOnlyList<StaticHitCircle> WorldCircles => _worldCircles;

    public void AddStaticCircle(double centerXPx, double centerYPx, double radiusPx, HitLayer layer, B2Body? body = null)
    {
        if (layer == HitLayer.World)
        {
            _worldCircles.Add(new StaticHitCircle
            {
                CenterX = centerXPx,
                CenterY = centerYPx,
                Radius = radiusPx,
                Layer = layer,
                Body = body
            });
        }
    }

    public void AddStaticBox(double centerXPx, double centerYPx, double widthPx, double heightPx, double angleRad, HitLayer layer, int tiltValue = 0, B2Body? body = null)
    {
        var box = new StaticHitBox
        {
            CenterX = centerXPx,
            CenterY = centerYPx,
            HalfWidth = widthPx * 0.5,
            HalfHeight = heightPx * 0.5,
            CosNegAngle = Math.Cos(-angleRad),
            SinNegAngle = Math.Sin(-angleRad),
            Layer = layer,
            TiltValue = tiltValue,
            Body = body
        };

        switch (layer)
        {
            case HitLayer.World: _worldBoxes.Add(box); break;
            case HitLayer.Cloud: _cloudBoxes.Add(box); break;
            case HitLayer.Ladder: _ladderBoxes.Add(box); break;
        }
    }

    public void AddStaticPolygon(double centerXPx, double centerYPx, double angleRad, IReadOnlyList<double[]> localVertsPx, HitLayer layer, int tiltValue = 0, B2Body? body = null)
    {
        int n = localVertsPx.Count;
        var vx = new double[n];
        var vy = new double[n];
        double cos = Math.Cos(angleRad);
        double sin = Math.Sin(angleRad);
        double minX = double.MaxValue, maxX = -double.MaxValue;
        double minY = double.MaxValue, maxY = -double.MaxValue;

        for (int i = 0; i < n; i++)
        {
            double lx = localVertsPx[i][0];
            double ly = localVertsPx[i][1];
            double wx = centerXPx + lx * cos - ly * sin;
            double wy = centerYPx + lx * sin + ly * cos;
            vx[i] = wx;
            vy[i] = wy;
            if (wx < minX) minX = wx;
            if (wx > maxX) maxX = wx;
            if (wy < minY) minY = wy;
            if (wy > maxY) maxY = wy;
        }

        var poly = new StaticHitPolygon
        {
            VertX = vx,
            VertY = vy,
            MinX = minX,
            MaxX = maxX,
            MinY = minY,
            MaxY = maxY,
            Layer = layer,
            TiltValue = tiltValue,
            Body = body
        };

        switch (layer)
        {
            case HitLayer.World: _worldPolys.Add(poly); break;
            case HitLayer.Cloud: _cloudPolys.Add(poly); break;
            case HitLayer.Ladder: _ladderPolys.Add(poly); break;
        }
    }

    /// <summary>
    /// Removes all static hitmask shapes associated with a destroyed static body
    /// (e.g. TestingFloor hatch_left / hatch_right trapdoors when opened by BUTTON_01).
    /// </summary>
    public int RemoveStaticBody(B2Body body)
    {
        int removed = 0;
        removed += _worldBoxes.RemoveAll(b => ReferenceEquals(b.Body, body));
        removed += _cloudBoxes.RemoveAll(b => ReferenceEquals(b.Body, body));
        removed += _ladderBoxes.RemoveAll(b => ReferenceEquals(b.Body, body));
        removed += _worldPolys.RemoveAll(p => ReferenceEquals(p.Body, body));
        removed += _cloudPolys.RemoveAll(p => ReferenceEquals(p.Body, body));
        removed += _ladderPolys.RemoveAll(p => ReferenceEquals(p.Body, body));
        removed += _worldCircles.RemoveAll(c => ReferenceEquals(c.Body, body));
        return removed;
    }

    public bool HitTestWorldOnly(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _worldBoxes.Count; i++)
        {
            if (PointInBox(_worldBoxes[i], xPx, yPx, pad)) return true;
        }
        for (int i = 0; i < _worldPolys.Count; i++)
        {
            if (PointInPolygon(_worldPolys[i], xPx, yPx, pad)) return true;
        }
        for (int i = 0; i < _worldCircles.Count; i++)
        {
            var c = _worldCircles[i];
            double dx = xPx - c.CenterX;
            double dy = yPx - c.CenterY;
            double r = c.Radius + pad;
            if (dx * dx + dy * dy <= r * r) return true;
        }
        return false;
    }

    /// <summary>
    /// Exact AS3 Player.HitTestWorldOnly semantics (Player.as:7914-7924):
    /// static world hit AND NOT covered by a dynamic hitbox object.
    /// </summary>
    public bool HitTestWorldExcludingDynamic(double xPx, double yPx, B2World? dynamicWorld)
    {
        if (!HitTestWorldOnly(xPx, yPx)) return false;
        if (dynamicWorld != null && HitTestDynamicObjects(xPx, yPx, dynamicWorld, cloudOnly: false) != null) return false;
        return true;
    }

    public bool HitTestDynamicObjectsOnly(double xPx, double yPx, B2World? dynamicWorld)
    {
        return dynamicWorld != null && HitTestDynamicObjects(xPx, yPx, dynamicWorld, cloudOnly: false) != null;
    }

    public bool HitTestWorld(double xPx, double yPx, B2World? dynamicWorld = null)
    {
        if (HitTestWorldOnly(xPx, yPx)) return true;
        if (dynamicWorld != null && HitTestDynamicObjects(xPx, yPx, dynamicWorld, cloudOnly: false) != null) return true;
        return false;
    }

    public bool HitTestCloud(double xPx, double yPx, B2World? dynamicWorld = null)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _cloudBoxes.Count; i++)
        {
            if (PointInBox(_cloudBoxes[i], xPx, yPx, pad)) return true;
        }
        for (int i = 0; i < _cloudPolys.Count; i++)
        {
            if (PointInPolygon(_cloudPolys[i], xPx, yPx, pad)) return true;
        }
        if (dynamicWorld != null && HitTestDynamicObjects(xPx, yPx, dynamicWorld, cloudOnly: true) != null) return true;
        return false;
    }

    public bool HitTestLadder(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _ladderBoxes.Count; i++)
        {
            if (PointInBox(_ladderBoxes[i], xPx, yPx, pad)) return true;
        }
        for (int i = 0; i < _ladderPolys.Count; i++)
        {
            if (PointInPolygon(_ladderPolys[i], xPx, yPx, pad)) return true;
        }
        return false;
    }

    public B2Body? GetDynamicHitBodyAt(double xPx, double yPx, B2World dynamicWorld, bool includeCloud = true)
    {
        var hit = HitTestDynamicObjects(xPx, yPx, dynamicWorld, cloudOnly: false);
        if (hit != null) return hit;
        return includeCloud ? HitTestDynamicObjects(xPx, yPx, dynamicWorld, cloudOnly: true) : null;
    }

    public int GetStairTiltAt(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _worldPolys.Count; i++)
        {
            if (_worldPolys[i].TiltValue != 0 && PointInPolygon(_worldPolys[i], xPx, yPx, pad))
                return _worldPolys[i].TiltValue;
        }
        for (int i = 0; i < _cloudBoxes.Count; i++)
        {
            if (_cloudBoxes[i].TiltValue != 0 && PointInBox(_cloudBoxes[i], xPx, yPx, pad))
                return _cloudBoxes[i].TiltValue;
        }
        for (int i = 0; i < _worldBoxes.Count; i++)
        {
            if (_worldBoxes[i].TiltValue != 0 && PointInBox(_worldBoxes[i], xPx, yPx, pad))
                return _worldBoxes[i].TiltValue;
        }
        return 0;
    }

    public B2Body? GetStairBodyAt(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _worldPolys.Count; i++)
        {
            if (_worldPolys[i].TiltValue != 0 && _worldPolys[i].Body != null && PointInPolygon(_worldPolys[i], xPx, yPx, pad))
                return _worldPolys[i].Body;
        }
        for (int i = 0; i < _cloudBoxes.Count; i++)
        {
            if (_cloudBoxes[i].TiltValue != 0 && _cloudBoxes[i].Body != null && PointInBox(_cloudBoxes[i], xPx, yPx, pad))
                return _cloudBoxes[i].Body;
        }
        for (int i = 0; i < _worldBoxes.Count; i++)
        {
            if (_worldBoxes[i].TiltValue != 0 && _worldBoxes[i].Body != null && PointInBox(_worldBoxes[i], xPx, yPx, pad))
                return _worldBoxes[i].Body;
        }
        return null;
    }

    public B2Body? GetLadderBodyAt(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _ladderBoxes.Count; i++)
        {
            if (_ladderBoxes[i].Body != null && PointInBox(_ladderBoxes[i], xPx, yPx, pad))
                return _ladderBoxes[i].Body;
        }
        return null;
    }

    public B2Body? GetStaticBodyAt(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _worldBoxes.Count; i++)
        {
            if (_worldBoxes[i].Body != null && PointInBox(_worldBoxes[i], xPx, yPx, pad))
                return _worldBoxes[i].Body;
        }
        for (int i = 0; i < _worldPolys.Count; i++)
        {
            if (_worldPolys[i].Body != null && PointInPolygon(_worldPolys[i], xPx, yPx, pad))
                return _worldPolys[i].Body;
        }
        return null;
    }

    public B2Body? GetStaticCoverAt(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _worldBoxes.Count; i++)
        {
            var b = _worldBoxes[i].Body;
            if (b?.UserData?.AllowCover == true && PointInBox(_worldBoxes[i], xPx, yPx, pad))
                return b;
        }
        return null;
    }

    public B2Body? GetRotatedCloudAt(double xPx, double yPx)
    {
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < _cloudBoxes.Count; i++)
        {
            var b = _cloudBoxes[i].Body;
            if (b != null && Math.Abs(b.GetAngle()) > 1e-6 && PointInBox(_cloudBoxes[i], xPx, yPx, pad))
                return b;
        }
        return null;
    }

    public B2Body? GetGlassAt(double xPx, double yPx, B2World world)
    {
        double pad = StrokeHalfWidthPx;
        var list = world.IsGlassList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.IsDestroyed) continue;
            if (PointInDynamicBody(b, xPx, yPx, pad))
                return b;
        }
        return null;
    }

    public B2Body? GetLaserSolidAt(double xPx, double yPx, B2World world)
    {
        double pad = StrokeHalfWidthPx;
        var list = world.LaserSolidList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.IsDestroyed) continue;
            if (PointInDynamicBody(b, xPx, yPx, pad))
                return b;
        }
        return null;
    }

    public B2Body? GetFireCarrierAt(double xPx, double yPx, B2World world)
    {
        double pad = StrokeHalfWidthPx;
        var list = world.FireCarrierList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (b.IsDestroyed) continue;
            if (PointInDynamicBody(b, xPx, yPx, pad))
                return b;
        }
        return null;
    }

    public bool PointInDynamicBody(B2Body body, double xPx, double yPx, double pad = 0.25)
    {
        var tag = body.UserData;
        if (tag == null) return false;
        double hx = tag.WidthPx * 0.5 + pad;
        double hy = (tag.CollisionBoxHeightPx > 0 ? tag.CollisionBoxHeightPx : tag.HeightPx) * 0.5 + pad;
        double offY = tag.CollisionBoxOffsetYPx;
        double maxExtent = hx + hy + Math.Abs(offY);

        var pos = body.GetPosition();
        double dx = xPx - pos.X * B2Settings.PixelsPerMeter;
        if (Math.Abs(dx) > maxExtent) return false;
        double dy = yPx - pos.Y * B2Settings.PixelsPerMeter;
        if (Math.Abs(dy) > maxExtent) return false;

        double cos = body.CosNegAngle;
        double sin = body.SinNegAngle;
        double lx = dx * cos - dy * sin;
        double ly = dx * sin + dy * cos;
        return Math.Abs(lx) <= hx && Math.Abs(ly - offY) <= hy;
    }

    private B2Body? HitTestDynamicObjects(double xPx, double yPx, B2World world, bool cloudOnly)
    {
        var list = world.DynamicHitBoxObjectList;
        double pad = StrokeHalfWidthPx;
        for (int i = 0; i < list.Count; i++)
        {
            var body = list[i];
            if (body.IsDestroyed) continue;
            var tag = body.UserData;
            if (tag == null || tag.InPortal) continue;
            if (cloudOnly && !tag.DrawCloudBox) continue;
            if (!cloudOnly && !tag.DrawHitBox) continue;

            if (tag.IsCircle && tag.RadiusPx > 0)
            {
                double r = tag.RadiusPx + pad;
                var cpos = body.GetPosition();
                double cdx = xPx - cpos.X * B2Settings.PixelsPerMeter;
                if (Math.Abs(cdx) > r) continue;
                double cdy = yPx - cpos.Y * B2Settings.PixelsPerMeter;
                if (Math.Abs(cdy) > r) continue;
                if (cdx * cdx + cdy * cdy <= r * r)
                    return body;
                continue;
            }

            // TABLE uses top collision strip (MapPremadeItems.as:1714-1721)
            double hx = tag.WidthPx * 0.5 + pad;
            double hy = (tag.CollisionBoxHeightPx > 0 ? tag.CollisionBoxHeightPx : tag.HeightPx) * 0.5 + pad;
            double offY = tag.CollisionBoxOffsetYPx;
            double maxExtent = hx + hy + Math.Abs(offY);

            var pos = body.GetPosition();
            double dx = xPx - pos.X * B2Settings.PixelsPerMeter;
            if (Math.Abs(dx) > maxExtent) continue;
            double dy = yPx - pos.Y * B2Settings.PixelsPerMeter;
            if (Math.Abs(dy) > maxExtent) continue;

            double cos = body.CosNegAngle;
            double sin = body.SinNegAngle;
            double lx = dx * cos - dy * sin;
            double ly = dx * sin + dy * cos;

            if (Math.Abs(lx) <= hx && Math.Abs(ly - offY) <= hy)
                return body;
        }
        return null;
    }

    private static bool PointInBox(StaticHitBox b, double x, double y, double pad)
    {
        double dx = x - b.CenterX;
        double dy = y - b.CenterY;
        double lx = dx * b.CosNegAngle - dy * b.SinNegAngle;
        double ly = dx * b.SinNegAngle + dy * b.CosNegAngle;
        return Math.Abs(lx) <= b.HalfWidth + pad && Math.Abs(ly) <= b.HalfHeight + pad;
    }

    private static bool PointInPolygon(StaticHitPolygon poly, double x, double y, double pad)
    {
        if (x < poly.MinX - pad || x > poly.MaxX + pad || y < poly.MinY - pad || y > poly.MaxY + pad)
            return false;

        int n = poly.VertX.Length;
        bool inside = false;
        double padSq = pad * pad;

        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = poly.VertX[i], yi = poly.VertY[i];
            double xj = poly.VertX[j], yj = poly.VertY[j];

            // Ray-casting point-in-polygon
            if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi))
                inside = !inside;

            // Stroke thickness tolerance around edges:
            // Flash/Ruffle lineStyle(0.5) renders axis-aligned edges at +-0.25px and diagonal hairline edges at +-0.50px.
            if (pad > 0)
            {
                bool isDiagonal = Math.Abs(xi - xj) > 1e-6 && Math.Abs(yi - yj) > 1e-6;
                double edgePadSq = isDiagonal ? (pad * 2.0) * (pad * 2.0) : padSq;
                if (PointToSegmentDistSq(x, y, xi, yi, xj, yj) <= edgePadSq)
                    return true;
            }
        }

        return inside;
    }

    private static double PointToSegmentDistSq(double px, double py, double ax, double ay, double bx, double by)
    {
        double abx = bx - ax;
        double aby = by - ay;
        double lenSq = abx * abx + aby * aby;
        if (lenSq < 1e-12)
            return (px - ax) * (px - ax) + (py - ay) * (py - ay);
        double t = B2Math.Clamp(((px - ax) * abx + (py - ay) * aby) / lenSq, 0.0, 1.0);
        double cx = ax + t * abx;
        double cy = ay + t * aby;
        return (px - cx) * (px - cx) + (py - cy) * (py - cy);
    }
}
