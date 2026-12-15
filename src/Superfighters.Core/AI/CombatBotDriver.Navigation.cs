using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

/// <summary>Bot path following, obstacle jumping/kicking, cliff safety, and throw lanes.</summary>
public sealed partial class CombatBotDriver
{
    private static InputButtons ExecuteFollowPath(
        GameSimulation sim, PathGrid grid, Player p, BotBrainState b, Player? enemy, BotDifficultyPreset diff)
    {
        // Advance cursor when close enough to current waypoint (Flash BotCheckPathProgress)
        while (b.HasActiveStep)
        {
            var step = b.CurrentStep;
            double dx = p.MidPosX - step.Node.PosX;
            double dy = p.MidPosY - step.Node.PosY;
            if (Math.Abs(dx) <= BotBrainState.NodeToleranceX &&
                dy >= BotBrainState.NodeToleranceYAbove && dy <= BotBrainState.NodeToleranceYBelow)
            {
                b.PathCursor++;
                b.StuckTicks = 0;
            }
            else if (p.State.MovingDirectionInversed != 0 && step.IncomingBind?.Kind == PathBindKind.Portal)
            {
                // Just warped through portal!
                b.PathCursor++;
                p.State.MovingDirectionInversed = 0;
                b.StuckTicks = 0;
            }
            else
            {
                break;
            }
        }

        if (!b.HasActiveStep)
            return InputButtons.None;

        var curr = b.CurrentStep;
        var node = curr.Node;
        var bind = curr.IncomingBind;

        // Recover if stuck on dynamic prop / corner
        if (b.StuckTicks >= 16)
        {
            if (b.StuckTicks >= 34)
            {
                b.StuckTicks = 0;
                if (b.TargetWeapon != null)
                {
                    int wid = b.TargetWeapon.UserData?.IdNumber ?? -1;
                    if (wid >= 0) b.UnavailableWeapons[wid] = sim.Tick + 96;
                    b.TargetWeapon = null;
                }
                else if (b.TargetPlayerId >= 0)
                {
                    b.UnavailablePlayers[b.TargetPlayerId] = sim.Tick + 60;
                }
                b.ClearPath();
                b.ReplanTimer = 0;
                return InputButtons.Jump | InputButtons.Up;
            }

            // Kick obstacle or hop over it
            int sDir = node.PosX >= p.PosX ? 1 : -1;
            var dirBtn = sDir > 0 ? InputButtons.Right : InputButtons.Left;
            if (b.StuckTicks % 6 == 0)
                return dirBtn | InputButtons.Melee;
            if (b.StuckTicks % 8 == 3 && p.State.OnGround)
                return dirBtn | InputButtons.Jump | InputButtons.Up;
        }

        // Exit cover if pinned while trying to move — UNLESS glass is directly in front, in which case punch through it!
        if (p.State.TakingCover)
        {
            int coverDir = node.PosX >= p.PosX ? 1 : -1;
            if (TryBreakBlockingGlass(sim, p, b, coverDir, node, bind, out var coverGlassBtns))
                return coverGlassBtns;
            return InputButtons.Up | InputButtons.Jump;
        }

        // Wait calmly for moving elevator alignment (Flash PathBind.TargetNodeCloseEnough)
        // Still break any blocking glass (e.g. Rooftops lift window) while approaching/waiting!
        if (bind != null && bind.IsDynamic && !bind.IsTargetCloseEnough())
        {
            b.StuckTicks = 0; // Waiting on elevator is NOT being stuck!
            double sdx = bind.Source.PosX - p.PosX;
            int waitDir = Math.Abs(sdx) > BotBrainState.WalkToleranceX
                ? (sdx > 0 ? 1 : -1)
                : (node.PosX >= p.PosX ? 1 : -1);
            if (TryBreakBlockingGlass(sim, p, b, waitDir, node, bind, out var waitGlassBtns))
                return waitGlassBtns;
            if (Math.Abs(sdx) > BotBrainState.WalkToleranceX)
                return sdx > 0 ? InputButtons.Right : InputButtons.Left;
            return InputButtons.None;
        }

        int moveDir = 0;
        if (p.PosX > node.PosX + BotBrainState.WalkToleranceX) moveDir = -1;
        else if (p.PosX < node.PosX - BotBrainState.WalkToleranceX) moveDir = 1;

        int aimDir = moveDir != 0
            ? moveDir
            : (bind != null && Math.Abs(node.PosX - bind.Source.PosX) > 2.0
                ? (node.PosX > bind.Source.PosX ? 1 : -1)
                : p.Facing);

        // Break any glass wall / skylight blocking the active path regardless of bind type
        if (TryBreakBlockingGlass(sim, p, b, aimDir, node, bind, out var glassBtns))
            return glassBtns;

        InputButtons btns = InputButtons.None;

        if (bind != null)
        {
            switch (bind.Kind)
            {
                case PathBindKind.CloudDown:
                    if (p.State.OnGround && !p.State.Jumping)
                    {
                        b.CloudDropStage = 2;
                        return InputButtons.Down | InputButtons.Kneel;
                    }
                    break;

                case PathBindKind.Ladder:
                    bool goingUp = node.PosY < bind.Source.PosY;
                    if (goingUp)
                    {
                        // Align tightly to source ladder X first, then target X near top
                        double lx = Math.Abs(node.PosY - p.MidPosY) < 16.0 ? node.PosX : bind.Source.PosX;
                        if (p.PosX > lx + BotBrainState.LadderToleranceX) btns |= InputButtons.Left;
                        else if (p.PosX < lx - BotBrainState.LadderToleranceX) btns |= InputButtons.Right;
                        btns |= InputButtons.Up;
                        // Pop off the top when ladder ends right above us
                        if (p.State.Climbing && !sim.HitMask.HitTestLadder(p.MidPosX, p.MidPosY - 4.0))
                            btns |= InputButtons.Jump;
                        return btns;
                    }
                    else
                    {
                        double lx = node.PosX;
                        if (p.PosX > lx + BotBrainState.LadderToleranceX) btns |= InputButtons.Left;
                        else if (p.PosX < lx - BotBrainState.LadderToleranceX) btns |= InputButtons.Right;
                        btns |= InputButtons.Down;
                        return btns;
                    }

                case PathBindKind.Jump:
                    if (moveDir != 0) btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
                    if (p.State.OnGround && !p.State.Jumping && b.JumpPulseCooldown <= 0)
                    {
                        btns |= InputButtons.Jump | InputButtons.Up;
                        b.JumpPulseCooldown = 6;
                    }
                    return btns;

                case PathBindKind.SprintJump:
                    int sjDir = moveDir != 0 ? moveDir : (node.PosX >= bind.Source.PosX ? 1 : -1);
                    btns |= (sjDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint;
                    if (p.State.OnGround && !p.State.Jumping && b.JumpPulseCooldown <= 0)
                    {
                        btns |= InputButtons.Jump | InputButtons.Up;
                        b.JumpPulseCooldown = 6;
                    }
                    else if (!p.State.OnGround && HasObstacleAhead(sim, p, sjDir))
                    {
                        btns |= InputButtons.Melee;
                    }
                    return btns;

                case PathBindKind.Dive:
                    int dvDir = moveDir != 0 ? moveDir : (node.PosX >= bind.Source.PosX ? 1 : -1);
                    btns |= (dvDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint;
                    if (b.DiveCooldown <= 0 && p.State.OnGround && !p.State.Diving)
                    {
                        double dFromSrc = Math.Abs(p.PosX - bind.Source.PosX);
                        if (dFromSrc <= 16.0 || IsDeepEdge(sim, p, dvDir, 12))
                        {
                            if (p.State.Sprinting)
                            {
                                b.DiveCooldown = 24;
                                btns |= InputButtons.Down | InputButtons.Kneel;
                            }
                        }
                    }
                    return btns;

                case PathBindKind.Roll:
                    if (moveDir != 0) btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
                    if (p.State.OnGround && p.State.CanRoll)
                        btns |= InputButtons.Down | InputButtons.Kneel;
                    return btns;

                case PathBindKind.Portal:
                    int pDir = node.PosX >= p.PosX ? 1 : -1;
                    return (pDir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Sprint;
            }
        }

        // Standard ROAD traversal
        if (p.State.Climbing)
            return InputButtons.Down | (moveDir > 0 ? InputButtons.Right : moveDir < 0 ? InputButtons.Left : InputButtons.None);

        if (moveDir != 0)
        {
            btns |= moveDir > 0 ? InputButtons.Right : InputButtons.Left;
            if ((b.RunOften || b.RunAwayFromHazards) && p.State.SprintEnergy > 24.0 &&
                (b.Path.Count - b.PathCursor >= 2 || Math.Abs(node.PosX - p.PosX) > 36.0))
            {
                btns |= InputButtons.Sprint;
            }
            btns |= CheckObstacleResponse(sim, p, b, moveDir);
        }
        else if (p.MidPosY - node.PosY >= 8.0 && p.State.OnGround && b.JumpPulseCooldown <= 0)
        {
            btns |= InputButtons.Jump | InputButtons.Up;
            b.JumpPulseCooldown = 7;
        }

        // Grab enemy mid-air if flying past them
        if (!p.State.OnGround && enemy != null && Math.Abs(enemy.MidPosX - p.MidPosX) < 26.0 && Math.Abs(enemy.MidPosY - p.MidPosY) < 20.0)
            btns |= InputButtons.Melee;

        return btns;
    }


    private static InputButtons CheckObstacleResponse(GameSimulation sim, Player p, BotBrainState b, int dir)
    {
        var obstacle = GetObstacleAhead(sim, p, dir);
        if (obstacle == null) return InputButtons.None;

        bool isGlass = obstacle.IsGlass;
        bool lowCeiling = sim.HitMask.HitTestWorld(p.PosX, p.PosY - 22.0, sim.World)
                       || sim.HitMask.HitTestWorld(p.PosX + dir * 8.0, p.PosY - 22.0, sim.World);

        if (p.State.OnGround && !p.State.Jumping)
        {
            // Prefer jumping over crates/barrels; only kick glass or when ceiling blocks jumping
            if ((isGlass || (lowCeiling && b.StuckTicks >= 8)) && b.MeleeCooldown <= 0)
            {
                b.MeleeCooldown = 18;
                return InputButtons.Melee;
            }
            if (b.JumpPulseCooldown <= 0)
            {
                b.JumpPulseCooldown = 8;
                return InputButtons.Jump | InputButtons.Up;
            }
        }
        else if (!p.State.OnGround && isGlass && b.MeleeCooldown <= 0)
        {
            b.MeleeCooldown = 18;
            return InputButtons.Melee;
        }
        return InputButtons.None;
    }

    private static bool HasObstacleAhead(GameSimulation sim, Player p, int dir)
        => GetObstacleAhead(sim, p, dir) != null;

    private static bool TryBreakBlockingGlass(
        GameSimulation sim,
        Player p,
        BotBrainState b,
        int dir,
        PathGridNode targetNode,
        PathGridBind? bind,
        out InputButtons btns)
    {
        btns = InputButtons.None;
        if (sim.World.IsGlassList.Count == 0)
            return false;

        int lookDir = dir != 0 ? dir : p.Facing;
        InputButtons dirBtn = lookDir > 0 ? InputButtons.Right : InputButtons.Left;

        // 1. Vertical/angled glass window directly ahead along our movement direction
        if (HasGlassAhead(sim, p, lookDir))
        {
            if (p.Facing != lookDir)
            {
                // Turn into the glass first so the melee strike lands directly on it
                btns = dirBtn;
                return true;
            }
            if (b.MeleeCooldown <= 0)
            {
                b.MeleeCooldown = 6;
                btns = dirBtn | InputButtons.Melee;
                return true;
            }
            // Hold direction between melee pulses so Melee edge-triggers cleanly on next swing
            btns = dirBtn;
            return true;
        }

        // 2. Horizontal overhead skylight when jumping/climbing upward (e.g. Rooftops)
        bool wantsUp = targetNode.PosY < p.PosY - 12.0
                    || bind?.Kind is PathBindKind.Jump or PathBindKind.SprintJump or PathBindKind.Ladder;
        if (wantsUp && HasGlassOverhead(sim, p, lookDir))
        {
            if (p.State.OnGround && !p.State.Jumping && b.JumpPulseCooldown <= 0)
            {
                b.JumpPulseCooldown = 6;
                btns = dirBtn | InputButtons.Jump | InputButtons.Up;
                return true;
            }
            if (!p.State.OnGround && b.MeleeCooldown <= 0)
            {
                b.MeleeCooldown = 6;
                btns = dirBtn | InputButtons.Melee;
                return true;
            }
        }

        // 3. Standing directly on top of a horizontal skylight while trying to drop down through it
        bool wantsDown = targetNode.PosY > p.PosY + 14.0
                      || bind?.Kind is PathBindKind.CloudDown or PathBindKind.Dive;
        if (wantsDown && p.State.OnGround && HasGlassBelow(sim, p))
        {
            if (b.MeleeCooldown <= 0)
            {
                b.MeleeCooldown = 6;
                // Standing kick (Down+Kneel+Melee) hits _standingOnObject unlike standing punch!
                btns = dirBtn | InputButtons.Down | InputButtons.Kneel | InputButtons.Melee;
                return true;
            }
            btns = dirBtn;
            return true;
        }

        return false;
    }

    private static bool HasGlassAhead(GameSimulation sim, Player p, int dir)
    {
        // Tight 2px sweep guarantees hitting 3px-thick SOLID_GLASS_01 windows even when flush against them
        for (int dx = 4; dx <= 12; dx += 2)
        {
            double px = p.PosX + dir * dx;
            if (sim.HitMask.GetGlassAt(px, p.PosY - 3.0, sim.World) != null ||
                sim.HitMask.GetGlassAt(px, p.PosY - 9.0, sim.World) != null ||
                sim.HitMask.GetGlassAt(px, p.PosY - 15.0, sim.World) != null)
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasGlassOverhead(GameSimulation sim, Player p, int dir)
    {
        for (int oy = -16; oy >= -28; oy -= 4)
        {
            double py = p.PosY + oy;
            if (sim.HitMask.GetGlassAt(p.PosX, py, sim.World) != null ||
                sim.HitMask.GetGlassAt(p.PosX + dir * 6.0, py, sim.World) != null)
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasGlassBelow(GameSimulation sim, Player p)
    {
        return sim.HitMask.GetGlassAt(p.PosX, p.PosY + 1.0, sim.World) != null
            || sim.HitMask.GetGlassAt(p.PosX, p.PosY + 3.0, sim.World) != null
            || sim.HitMask.GetGlassAt(p.PosX - 3.0, p.PosY + 2.0, sim.World) != null
            || sim.HitMask.GetGlassAt(p.PosX + 3.0, p.PosY + 2.0, sim.World) != null;
    }

    private static BodyData? GetObstacleAhead(GameSimulation sim, Player p, int dir)
    {
        double probeY = p.PosY - 6.0;
        for (int dx = 6; dx <= 12; dx += 3)
        {
            double probeX = p.PosX + dir * dx;
            var dyn = sim.HitMask.GetDynamicHitBodyAt(probeX, probeY, sim.World, includeCloud: false);
            if (dyn != null && dyn.UserData?.Payload is BodyData bd && (bd.Kickable || bd.IsGlass))
                return bd;
        }
        return null;
    }

    private static bool IsDeepEdge(GameSimulation sim, Player p, int dir, int lookAheadPx)
    {
        for (int dx = 6; dx <= lookAheadPx; dx += 4)
        {
            double px = p.PosX + dir * dx;
            if (sim.HitMask.HitTestWorld(px, p.PosY - 6.0, sim.World))
                return false; // wall blocks us, not an edge
            bool floorFound = false;
            for (int dy = -2; dy <= 42; dy += 6)
            {
                if (sim.HitMask.HitTestWorld(px, p.PosY + dy, sim.World) ||
                    sim.HitMask.HitTestCloud(px, p.PosY + dy, sim.World))
                {
                    floorFound = true;
                    break;
                }
            }
            if (!floorFound) return true;
        }
        return false;
    }

    private static int ChooseSafeHorizontalDir(GameSimulation sim, Player p, int preferredDir)
    {
        int d = preferredDir >= 0 ? 1 : -1;
        if (!IsDeepEdge(sim, p, d, 30)) return d;
        if (!IsDeepEdge(sim, p, -d, 30)) return -d;
        return 0;
    }

    private static bool HasClearThrowLane(GameSimulation sim, Player p, int dir)
    {
        for (int d = 8; d <= 36; d += 6)
        {
            if (sim.HitMask.HitTestWorldOnly(p.MidPosX + dir * d, p.MidPosY - 6.0))
                return false;
        }
        return true;
    }

}
