using Superfighters.Core.Simulation;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>
/// 1:1 port of all Player collision probe methods from Code/Data/Players/Player.as:7887-8369.
/// </summary>
public sealed partial class Player
{
    private B2Body? GetStaticBodyAt(double x, double y)
    {
        return HitTestWorldOnly(x, y) ? HitMask.GetStaticBodyAt(x, y) : null;
    }

    private B2Body? GetStaticCoverAt(double x, double y)
    {
        return HitMask.HitTestWorld(x, y, World) ? HitMask.GetStaticCoverAt(x, y) : null;
    }

    private B2Body? GetDynamicBodyAt(double x, double y, bool includeCloud)
    {
        return HitMask.GetDynamicHitBodyAt(x, y, World, includeCloud);
    }

    // AS3: Player.as:7914-7924
    private bool HitTestWorldOnly(double x, double y)
    {
        return HitMask.HitTestWorldExcludingDynamic(x, y, World);
    }

    // AS3: Player.as:7926-7937
    private bool HitTestWorld(double x, double y)
    {
        return HitMask.HitTestWorld(x, y, World) || HitMask.HitTestCloud(x, y, World);
    }

    private bool Stuck()
    {
        return HitTestWorldOnly(_thisX, _thisY - 2) && HitTestWorldOnly(_thisX, _thisY + 2);
    }

    private bool CheckForceKnockdown() => CheckCollisionHeight(6, 12);
    private bool CheckForceKneeling() => CheckCollisionHeight(12, State.MaxPlayerHeight);

    // AS3: Player.as:7949-8013
    private bool CheckCollisionHeight(double minH, double maxH)
    {
        bool headColl = false;
        bool sideColl = false;

        for (int h = (int)maxH; h >= minH; h -= 2)
        {
            if (HitMask.HitTestWorld(_thisX, _thisY - h, World) &&
                (HitMask.HitTestWorld(_thisX - State.PlayerEdgeDistance, _thisY - h, World) ||
                 HitMask.HitTestWorld(_thisX + State.PlayerEdgeDistance, _thisY - h, World)))
            {
                headColl = true;
                break;
            }
        }

        if (!headColl)
        {
            int step = (int)(State.PlayerEdgeDistance * 2);
            for (int dx = -(int)State.PlayerEdgeDistance; dx <= State.PlayerEdgeDistance; dx += step)
            {
                var body = GetDynamicBodyAt(_thisX + dx, _thisY - maxH, false);
                if (body?.UserData?.Payload is BodyData bd && bd.CanGibb)
                {
                    var vel = body.GetLinearVelocity();
                    if (Math.Abs(vel.X) > 0.01 &&
                        CheckCollisionTowardsPlayer(_thisX + dx, _thisX, ConvertToDirection(vel.X)))
                    {
                        headColl = true;
                        sideColl = true;
                        break;
                    }
                }
            }
        }

        if (!sideColl)
        {
            double edgeL = _thisX - State.PlayerEdgeDistance;
            double edgeR = _thisX + State.PlayerEdgeDistance;
            for (int h = (int)maxH; h >= minH; h -= 2)
            {
                if (HitMask.HitTestWorld(edgeL, _thisY - h, World) ||
                    HitMask.HitTestWorld(edgeR, _thisY - h, World))
                {
                    sideColl = true;
                    break;
                }
            }
        }

        return headColl && sideColl;
    }

    // AS3: Player.as:8015-8032
    private bool WorldCollisionHead()
    {
        double ph = State.PlayerHeight;
        if (HitTestWorldOnly(_thisX, _thisY - ph) &&
            (HitTestWorldOnly(_thisX - State.PlayerEdgeDistance, _thisY - ph) ||
             HitTestWorldOnly(_thisX + State.PlayerEdgeDistance, _thisY - ph)))
        {
            return true;
        }
        for (int h = 4; h <= ph - 2; h += 2)
        {
            if (HitTestWorldOnly(_thisX - State.PlayerEdgeDistance, _thisY - h) &&
                HitTestWorldOnly(_thisX, _thisY - h) &&
                HitTestWorldOnly(_thisX + State.PlayerEdgeDistance, _thisY - h))
            {
                return true;
            }
        }
        return false;
    }

    // AS3: Player.as:8034-8051
    private bool CollisionHead(double yOffset = 0)
    {
        double ph = State.PlayerHeight;
        if (HitMask.HitTestWorld(_thisX, _thisY - ph + yOffset, World) &&
            (HitMask.HitTestWorld(_thisX - State.PlayerEdgeDistance, _thisY - ph + yOffset, World) ||
             HitMask.HitTestWorld(_thisX + State.PlayerEdgeDistance, _thisY - ph + yOffset, World)))
        {
            return true;
        }
        for (int h = 4; h <= ph - 2; h += 2)
        {
            if (HitMask.HitTestWorld(_thisX - State.PlayerEdgeDistance, _thisY - h + yOffset, World) &&
                HitMask.HitTestWorld(_thisX, _thisY - h, World) &&
                HitMask.HitTestWorld(_thisX + State.PlayerEdgeDistance, _thisY - h + yOffset, World))
            {
                return true;
            }
        }
        return false;
    }

    // AS3: Player.as:8053-8080
    private bool CanStagger()
    {
        if (State.Hp <= 0 && State.Knockdowned) return false;
        return !StaggerCollision(-State.LastDirX);
    }

    private bool StaggerCollision(int dir)
    {
        for (int i = 2; i <= 6; i += 2)
        {
            double px = _thisX + (i - 1) * dir;
            double py = _thisY - 3 - i;
            if (HitMask.HitTestWorld(px, py, World))
            {
                _staggerFragileObject = HitMask.GetGlassAt(px, py, World);
                return _staggerFragileObject == null;
            }
        }
        return false;
    }

    // AS3: Player.as:8082-8095
    private bool WalkCollision(int dir, bool jumping)
    {
        for (int i = 2; i <= 4; i += 2)
        {
            if (HitMask.HitTestWorld(_thisX + (i - 1) * dir, _thisY - 2 - i, World))
            {
                BlockedHorizontallyThisTick = true;
                return true;
            }
        }
        return false;
    }

    // AS3: Player.as:8097-8115
    private bool WorldCollisionSide(double dir, double edgeDist = -1)
    {
        if (edgeDist < 0) edgeDist = State.PlayerEdgeDistance;
        double edgePos = _thisX + edgeDist * ConvertToDirection(dir);
        for (int h = 4; h <= State.PlayerHeight - 2; h += 2)
        {
            if (HitTestWorldOnly(edgePos, _thisY - h))
                return true;
        }
        return false;
    }

    // AS3: Player.as:8117-8143
    private bool CanBounceAtDirection(double dir)
    {
        for (int dx = 2; dx <= 12; dx += 2)
        {
            double edgePos = _thisX + dir * dx;
            for (int dy = 2; dy <= 20; dy += 4)
            {
                if (HitMask.HitTestWorld(edgePos, _thisY - dy, World))
                    return false;
            }
        }
        return true;
    }

    // AS3: Player.as:8145-8158
    private bool StandingOnCloud()
    {
        for (int dy = 0; dy <= 4; dy++)
        {
            if (HitMask.HitTestCloud(_thisX, _thisY + dy, World))
                return true;
        }
        return false;
    }

    // AS3: Player.as:8160-8182
    private bool CollisionSide(double dir, double edgeDist = -1)
    {
        if (dir == 0) return false;
        if (edgeDist <= 0) edgeDist = State.PlayerEdgeDistance;
        double edgePos = _thisX + edgeDist * ConvertToDirection(dir);
        for (int h = 6; h <= State.PlayerHeight - 2; h += 2)
        {
            if (HitMask.HitTestWorld(edgePos, _thisY - h, World))
            {
                BlockedHorizontallyThisTick = true;
                return true;
            }
        }
        return false;
    }

    // AS3: Player.as:8184-8204
    private bool CanLandInMid()
    {
        for (int dy = 0; dy <= State.PlayerEdgeDistance; dy += 2)
        {
            if (!_performJumpDownLevel && HitMask.HitTestCloud(_thisX, _thisY + dy, World))
                return true;
            if (HitMask.HitTestWorld(_thisX, _thisY + dy, World))
                return true;
        }
        return false;
    }

    // AS3: Player.as:8206-8236
    private bool CollisionFeetMidUp(double yOff = 0, double xOff = 0)
    {
        if (CloudCollisionUp(_thisX, _thisY + yOff) && !_performJumpDownLevel) return true;
        if (HitMask.HitTestWorld(_thisX, _thisY + yOff, World)) return true;
        if (xOff != 0)
        {
            if (CloudCollisionUp(_thisX + xOff, _thisY + yOff) && !_performJumpDownLevel) return true;
            if (HitMask.HitTestWorld(_thisX + xOff, _thisY + yOff, World)) return true;
            if (CloudCollisionUp(_thisX - xOff, _thisY + yOff) && !_performJumpDownLevel) return true;
            if (HitMask.HitTestWorld(_thisX - xOff, _thisY + yOff, World)) return true;
        }
        return false;
    }

    // AS3: Player.as:8238-8268
    private bool CollisionFeetMid(double yOff = 0, double xOff = 0)
    {
        if (HitMask.HitTestCloud(_thisX, _thisY + yOff, World) && !_performJumpDownLevel) return true;
        if (HitMask.HitTestWorld(_thisX, _thisY + yOff, World)) return true;
        if (xOff != 0)
        {
            if (HitMask.HitTestCloud(_thisX + xOff, _thisY + yOff, World) && !_performJumpDownLevel) return true;
            if (HitMask.HitTestWorld(_thisX + xOff, _thisY + yOff, World)) return true;
            if (HitMask.HitTestCloud(_thisX - xOff, _thisY + yOff, World) && !_performJumpDownLevel) return true;
            if (HitMask.HitTestWorld(_thisX - xOff, _thisY + yOff, World)) return true;
        }
        return false;
    }

    // AS3: Player.as:8270-8287
    private bool CollisionFeetBothSides()
    {
        for (int dx = 2; dx <= State.PlayerEdgeDistance; dx += 2)
        {
            if (!_performJumpDownLevel &&
                HitMask.HitTestCloud(_thisX - dx, _thisY, World) &&
                HitMask.HitTestCloud(_thisX + dx, _thisY, World))
                return true;
            if (HitMask.HitTestWorld(_thisX - dx, _thisY, World) &&
                HitMask.HitTestWorld(_thisX + dx, _thisY, World))
                return true;
        }
        return false;
    }

    // AS3: Player.as:8289-8313
    private bool CollisionFeetSides(double yOff = 0, double maxEdge = 0)
    {
        if (maxEdge == 0) maxEdge = State.PlayerEdgeDistance;
        for (int dx = 2; dx <= maxEdge; dx += 2)
        {
            if (HitMask.HitTestWorld(_thisX - dx, _thisY + yOff, World) ||
                HitMask.HitTestWorld(_thisX + dx, _thisY + yOff, World))
                return true;
            if (!_performJumpDownLevel)
            {
                if (HitMask.HitTestCloud(_thisX - dx, _thisY + yOff, World) ||
                    HitMask.HitTestCloud(_thisX + dx, _thisY + yOff, World))
                    return true;
            }
        }
        return false;
    }

    // AS3: Player.as:8315-8351
    private bool CloudCollisionUp(double x, double y)
    {
        if (HitMask.HitTestCloud(x, y, World))
        {
            var body = HitMask.GetRotatedCloudAt(x, y);
            if (body != null && Math.Abs(body.GetAngle()) > 1e-9)
            {
                double vx = State.AirVelocityX;
                double vy = State.AirVelocityY;
                if (!State.Falling && !State.Knockdowned)
                {
                    vx = State.MovingDirectionX * State.RunSpeed;
                }
                double cos = Math.Cos(-body.GetAngle());
                double sin = Math.Sin(-body.GetAngle());
                double rx = vx * cos + vy * -sin;
                double ry = vx * sin + vy * cos;
                if (Math.Atan2(ry, rx) > 0) return true;
            }
        }
        return false;
    }

    // AS3: Player.as:8353-8360
    private bool PlayerOutsideLevel()
    {
        double left = MapArea.X;
        double right = MapArea.X + MapArea.Width;
        double bottom = MapArea.Y + MapArea.Height;
        return _thisX < left || _thisX > right || _thisY > bottom;
    }

    private static int ConvertToDirection(double value)
    {
        if (value == 0) return 0;
        return value > 0 ? 1 : -1;
    }

    private static bool CheckCollisionTowardsPlayer(double a, double b, int dir)
    {
        if (dir == 1 && a < b + 4) return true;
        if (dir == -1 && a > b - 4) return true;
        return false;
    }
}
