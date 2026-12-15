using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

/// <summary>Bot target evaluation, path planning, line-of-sight, and weapon pickup prioritization.</summary>
public sealed partial class CombatBotDriver
{
    private static void ChooseTargetAndPlan(
        GameSimulation sim, PathGrid grid, Player p, BotBrainState b, BotDifficultyPreset diff)
    {
        b.TargetHazardBarrel = null;
        int myNode = grid.FindNearestNode(p.MidPosX, p.MidPosY);

        // 1. If standing inside active fire/hazard, immediately escape to nearest safe node!
        if (myNode >= 0 && grid.Nodes[myNode].Avoid)
        {
            if (grid.FindPath(myNode, myNode == 0 ? Math.Min(1, grid.Nodes.Count - 1) : 0, b.Path, allowHazardNodes: false))
            {
                b.PathCursor = 0;
                b.RunAwayFromHazards = true;
                return;
            }
        }
        b.RunAwayFromHazards = false;

        // 2. Threat-score living enemy players (Flash Player.as:2303-2342)
        int bestEnemyId = -1;
        double bestScore = double.MaxValue;
        Player? bestEnemy = null;
        double gunRange = p.State.CurrentRangeWeapon != null ? GetEffectiveWeaponRange(p.State.CurrentRangeWeapon) : 0.0;

        for (int i = 0; i < sim.Players.Count; i++)
        {
            var other = sim.Players[i];
            if (other.PlayerNr == p.PlayerNr || other.State.Hp <= 0 || other.State.IgnoreMe || other.State.Gone)
                continue;
            if (p.State.Team > 0 && other.State.Team == p.State.Team)
                continue;
            if (b.UnavailablePlayers.ContainsKey(other.PlayerNr))
                continue;

            double dx = other.MidPosX - p.MidPosX;
            double dy = other.MidPosY - p.MidPosY;
            double dist = Math.Sqrt(dx * dx + dy * dy);

            double aimThreat = other.State.Aiming ? ((other.Facing > 0) == (dx < 0) ? 1.0 : 0.4) : 0.0;
            double wpnThreat = other.State.CurrentRangeWeapon is { Ammo: > 0 } rw
                ? Math.Clamp(rw.TotalDamage / 120.0, 0.2, 1.0)
                : (other.State.CurrentMeleeWeapon != null ? 0.3 : 0.0);
            double weaknessThreat = Math.Clamp((100.0 - other.State.Hp) / 100.0, 0.0, 1.0);

            double score = dist * (1.0 - 0.33 * aimThreat) * (1.0 - 0.25 * wpnThreat) * (1.0 - 0.40 * weaknessThreat);
            if (dist < 52.0 && Math.Abs(dy) < 22.0)
                score *= 0.35;
            else if (gunRange > dist && score * 0.38 < bestScore &&
                     HasLineOfSight(sim, p, other.MidPosX, other.MidPosY, other.PlayerNr, null))
                score *= 0.38;

            if (score < bestScore)
            {
                bestScore = score;
                bestEnemyId = other.PlayerNr;
                bestEnemy = other;
            }
        }

        // If every enemy was temporarily blacklisted, clear blacklist and pick nearest enemy
        if (bestEnemy == null && b.UnavailablePlayers.Count > 0)
        {
            b.UnavailablePlayers.Clear();
            for (int i = 0; i < sim.Players.Count; i++)
            {
                var other = sim.Players[i];
                if (other.PlayerNr == p.PlayerNr || other.State.Hp <= 0 || other.State.IgnoreMe || other.State.Gone) continue;
                if (p.State.Team > 0 && other.State.Team == p.State.Team) continue;
                double d = Math.Sqrt(Math.Pow(other.MidPosX - p.MidPosX, 2) + Math.Pow(other.MidPosY - p.MidPosY, 2));
                if (d < bestScore)
                {
                    bestScore = d;
                    bestEnemy = other;
                    bestEnemyId = other.PlayerNr;
                }
            }
        }

        // 3. Explosive barrel trick shot (Flash Player.as:2349-2381)
        if (diff >= BotDifficultyPreset.Normal && p.State.OnGround && bestEnemy != null &&
            p.State.CurrentRangeWeapon is { Ammo: > 0 } myGun && myGun.Id is not ("FLAMETHROWER" or "BAZOOKA"))
        {
            var bodies = sim.World.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd || !bd.IsExplosiveBarrel)
                    continue;
                var bp = body.GetPosition() * B2Settings.PixelsPerMeter;
                double dEnemy = Math.Sqrt(Math.Pow(bp.X - bestEnemy.MidPosX, 2) + Math.Pow(bp.Y - bestEnemy.MidPosY, 2));
                if (dEnemy > 54.0) continue;
                double dSelf = Math.Sqrt(Math.Pow(bp.X - p.MidPosX, 2) + Math.Pow(bp.Y - p.MidPosY, 2));
                if (dSelf < 72.0 || dSelf > GetEffectiveWeaponRange(myGun)) continue;
                if (HasLineOfSight(sim, p, bp.X, bp.Y, ignorePlayerId: -1, ignoreBody: body))
                {
                    b.TargetHazardBarrel = body;
                    b.TargetPlayerId = bestEnemyId;
                    return;
                }
            }
        }

        // 4. Smart weapon scavenging / upgrade search (Flash Player.as:2385-2472)
        B2Body? bestWpn = null;
        double myRangeDmg = p.State.CurrentRangeWeapon is { Ammo: > 0 } curR ? curR.TotalDamage : 0.0;
        double myMeleeDmg = p.State.CurrentMeleeWeapon != null ? p.State.CurrentMeleeWeapon.TotalDamage : 0.0;
        bool wantWeapon = myRangeDmg <= 0 || !b.TargetInSight;

        if (wantWeapon)
        {
            double bestWpnScore = myRangeDmg <= 0 ? bestScore * 1.45 : bestScore * 0.85;
            var wList = sim.World.WeaponList;
            for (int i = 0; i < wList.Count; i++)
            {
                var wb = wList[i];
                if (wb.IsDestroyed || wb.UserData?.Payload is not WeaponDropPayload wp || wp.Weapon.Ammo <= 0)
                    continue;
                int wid = wb.UserData.IdNumber;
                if (b.UnavailableWeapons.ContainsKey(wid)) continue;

                var pos = wb.GetPosition() * B2Settings.PixelsPerMeter;
                int wn = grid.FindNearestNode(pos.X, pos.Y, 160.0);
                if (wn < 0 || grid.Nodes[wn].Avoid) continue;

                double d = Math.Sqrt(Math.Pow(pos.X - p.MidPosX, 2) + Math.Pow(pos.Y - p.MidPosY, 2));
                double wScore = double.MaxValue;
                if (wp.Weapon.Category == WeaponCategory.Firearm && wp.Weapon.TotalDamage > myRangeDmg * 1.25)
                    wScore = d - 0.25 * (wp.Weapon.TotalDamage - myRangeDmg);
                else if (wp.Weapon.Category == WeaponCategory.Melee && wp.Weapon.TotalDamage > myMeleeDmg)
                    wScore = d - 0.22 * (wp.Weapon.TotalDamage - myMeleeDmg);
                else if (wp.Weapon.Category == WeaponCategory.Throwable && p.State.CurrentThrowableWeapon == null)
                    wScore = d + 15.0;
                else if (wp.Weapon.Category == WeaponCategory.Powerup && p.State.CurrentPowerupWeapon == null && diff >= BotDifficultyPreset.Normal)
                    wScore = d - 18.0;

                if (wb == b.TargetWeapon) wScore *= 0.80;
                if (wScore < bestWpnScore)
                {
                    bestWpnScore = wScore;
                    bestWpn = wb;
                }
            }
        }

        b.TargetPlayerId = bestEnemyId;
        b.TargetWeapon = bestWpn;

        // Avoid discarding an active mid-air jump / dive / ladder climb mid-transition
        if (b.HasActiveStep && b.CurrentStep.IncomingBind is { } activeBind)
        {
            if (p.State.Climbing && activeBind.Kind == PathBindKind.Ladder) return;
            if (!p.State.OnGround && activeBind.Kind is PathBindKind.SprintJump or PathBindKind.Dive) return;
        }

        if (myNode < 0) return;

        // Plan path to weapon first if chosen
        if (bestWpn != null)
        {
            var wp = bestWpn.GetPosition() * B2Settings.PixelsPerMeter;
            int wNode = grid.FindNearestNode(wp.X, wp.Y);
            if (wNode >= 0 && grid.FindPath(myNode, wNode, b.Path))
            {
                b.PathCursor = 0;
                return;
            }
            if (wNode != myNode)
            {
                int wid = bestWpn.UserData?.IdNumber ?? -1;
                if (wid >= 0) b.UnavailableWeapons[wid] = sim.Tick + 120;
                b.TargetWeapon = null;
            }
        }

        // Plan path to best enemy
        if (bestEnemy != null)
        {
            int eNode = grid.FindNearestNode(bestEnemy.MidPosX, bestEnemy.MidPosY);
            if (eNode >= 0 && grid.FindPath(myNode, eNode, b.Path))
            {
                b.PathCursor = 0;
                return;
            }

            // If enemy is on a disconnected island, move to a reachable shootable vantage node!
            if (p.State.CurrentRangeWeapon is { Ammo: > 0 })
            {
                var reach = grid.LastReachableNodes;
                for (int i = 0; i < reach.Count; i++)
                {
                    var rn = grid.Nodes[reach[i]];
                    if (!rn.IsEndNode || rn.Avoid) continue;
                    if (HasLineOfSightFrom(sim, rn.PosX, rn.PosY - 8.0, bestEnemy.MidPosX, bestEnemy.MidPosY, p.PlayerNr, bestEnemy.PlayerNr, null))
                    {
                        if (grid.FindPath(myNode, rn.Index, b.Path))
                        {
                            b.PathCursor = 0;
                            return;
                        }
                    }
                }
            }
        }
    }


    private static bool IsFriendlyNear(GameSimulation sim, Player self, double x, double y, double radius)
    {
        if (self.State.Team <= 0) return false;
        double rSq = radius * radius;
        for (int i = 0; i < sim.Players.Count; i++)
        {
            var o = sim.Players[i];
            if (o.PlayerNr == self.PlayerNr || o.State.Hp <= 0 || o.State.Team != self.State.Team) continue;
            double dx = o.MidPosX - x;
            double dy = o.MidPosY - y;
            if (dx * dx + dy * dy <= rSq) return true;
        }
        return false;
    }

    private static bool HasLineOfSight(
        GameSimulation sim, Player self, double tx, double ty, int ignorePlayerId, B2Body? ignoreBody)
    {
        return HasLineOfSightFrom(sim, self.MidPosX, self.MidPosY - 2.0, tx, ty, self.PlayerNr, ignorePlayerId, ignoreBody);
    }

    private static bool HasLineOfSightFrom(
        GameSimulation sim, double sx, double sy, double tx, double ty, int selfId, int targetPlayerId, B2Body? ignoreBody)
    {
        double dx = tx - sx;
        double dy = ty - sy;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 4.0) return true;
        int steps = Math.Clamp((int)(dist / 5.0), 1, 90);
        double inv = 1.0 / steps;

        for (int s = 1; s < steps; s++)
        {
            double px = sx + dx * (s * inv);
            double py = sy + dy * (s * inv);
            if (sim.HitMask.HitTestWorldOnly(px, py))
                return false;

            var dyn = sim.HitMask.GetDynamicHitBodyAt(px, py, sim.World, includeCloud: false);
            if (dyn != null && dyn != ignoreBody && dyn.UserData != null)
            {
                if (!dyn.UserData.BulletTransparent &&
                    dyn.UserData.Payload is BodyData bd && !bd.IsGlass)
                {
                    // Allow shooting slightly over very close low cover
                    if (s * 5.0 > 18.0) return false;
                }
            }

            // Don't shoot through a teammate standing in the lane
            if (selfId >= 0)
            {
                var self = ResolvePlayer(sim, selfId);
                if (self != null && self.State.Team > 0)
                {
                    for (int i = 0; i < sim.Players.Count; i++)
                    {
                        var o = sim.Players[i];
                        if (o.PlayerNr == selfId || o.PlayerNr == targetPlayerId || o.State.Hp <= 0 || o.State.Team != self.State.Team)
                            continue;
                        if (Math.Abs(o.MidPosX - px) <= 6.0 && Math.Abs(o.MidPosY - py) <= 9.0)
                            return false;
                    }
                }
            }
        }
        return true;
    }

    private static double GetEffectiveWeaponRange(WeaponInstance wpn) => wpn.Id switch
    {
        "FLAMETHROWER" => 115.0,
        "SHOTGUN" => 175.0,
        "UZI" => 235.0,
        "SNIPER" => 480.0,
        "BAZOOKA" => 360.0,
        _ => 300.0
    };

    private static bool ShouldSwapWithBody(Player p, B2Body body)
    {
        if (body.IsDestroyed || body.UserData?.Payload is not WeaponDropPayload wp || wp.Weapon.Ammo <= 0)
            return false;
        return wp.Weapon.Category switch
        {
            WeaponCategory.Firearm => p.State.CurrentRangeWeapon == null ||
                                     p.State.CurrentRangeWeapon.Ammo <= 0 ||
                                     wp.Weapon.TotalDamage > p.State.CurrentRangeWeapon.TotalDamage * 1.25,
            WeaponCategory.Melee => p.State.CurrentMeleeWeapon == null ||
                                    wp.Weapon.TotalDamage > p.State.CurrentMeleeWeapon.TotalDamage,
            WeaponCategory.Throwable => p.State.CurrentThrowableWeapon == null || p.State.CurrentThrowableWeapon.Ammo <= 0,
            WeaponCategory.Powerup => p.State.CurrentPowerupWeapon == null,
            _ => false
        };
    }

    private static B2Body? FindWeaponById(GameSimulation sim, int bodyId)
    {
        var list = sim.World.WeaponList;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            if (!b.IsDestroyed && b.UserData?.IdNumber == bodyId)
                return b;
        }
        return null;
    }

    private static Player? ResolvePlayer(GameSimulation sim, int playerId)
    {
        if (playerId < 0) return null;
        for (int i = 0; i < sim.Players.Count; i++)
        {
            if (sim.Players[i].PlayerNr == playerId)
                return sim.Players[i];
        }
        return null;
    }
}
