using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>Bullet/rocket/explosion/fire damage, edge stagger detection, death bounce, and kill attribution.</summary>
public sealed partial class Player
{
    public bool BulletWillHit()
    {
        if (State.IgnoreMe || State.Gone || State.IsImmune) return false;
        if (State.Rolling || State.Diving)
            return Rng.NextDouble() >= 0.9;
        return true;
    }

    // AS3: Player.as:4273-4411
    public void BulletDamage(Projectile proj)
    {
        if (State.IgnoreMe || State.Gone || State.IsImmune || State.DeathKneel) return;

        bool wasDead = State.Hp <= 0;
        bool isCrit = proj.Properties.CriticalChance > 0 && Rng.NextDouble() * 100.0 <= proj.Properties.CriticalChance;
        double dmg = isCrit && proj.Properties.CriticalDamage > 0 ? proj.Properties.CriticalDamage : proj.Properties.Damage;

        if (State.StuckToRocket)
        {
            if (isCrit)
            {
                var rocket = _sim.Projectiles.GetRocketById(State.RocketRideProjectileId);
                if (rocket != null) rocket.DoExplode = true;
                if (_sim.CanActivateDeathSlowmo(PlayerNr))
                    _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 48, 24, 0.2));
            }
            return;
        }

        LastDamagerId = proj.OwnerId;
        State.Hp -= dmg;
        State.CurrentPushbackPower += proj.Properties.PushbackPower;

        if (State.GrabbedByPlayer)
        {
            if (!wasDead && State.Hp <= 0) OnKilled(proj.OwnerId, proj.Properties.BulletType);
            return;
        }

        int pushDir = proj.DirectionX >= 0 ? 1 : -1;
        bool killedNow = !wasDead && State.Hp <= 0;

        if (isCrit || killedNow || State.CurrentPushbackPower >= 100.0)
        {
            State.CritSmokeTimer = 36;
            _sim.EmitEffect("HITDEFAULT_01", MidPosX, MidPosY);
            if (State.OnGround) _thisY -= 1.0;
            State.AirVelocityX += proj.DirectionX * 2.0;
            State.AirVelocityY = -2.0;
            State.CurrentPushbackPower = 0;
            State.LastDirX = -pushDir;
            _scaleX = -pushDir;

            if (State.Hp > 0)
            {
                // AS3 Player.as:4325-4345 — 25% Fall (100% if already Knockdowned) + Shake(2,2); 75% StartStagger
                if (State.Knockdowned || Rng.NextDouble() < 0.25)
                {
                    Fall(false);
                    _sim.Shake.Add(2, 2);
                }
                else
                {
                    StartStagger(pushDir, 8.0);
                }
            }
            else if (killedNow)
            {
                Disarm();
                double edgeDist = EdgeStaggerDistance(-State.LastDirX);
                if (edgeDist > 6.0 && State.OnGround)
                {
                    StartStagger(pushDir, Math.Max(4.0, edgeDist - 4.0));
                }
                else if (State.OnGround && DetectEdge(State.LastDirX, 14, checkDeep: true))
                {
                    State.DeathKneel = true;
                }
                else
                {
                    double r = Rng.NextDouble();
                    if (r < 0.50 || !State.OnGround)
                        Fall(false);
                    else if (r < 0.75)
                        StartStagger(pushDir, 8.0);
                    else
                        State.DeathKneel = true;
                }
                _sim.Shake.Add(2, 2);
            }
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "player_damage", TelemetrySeverity.Info, PlayerNr, MidPosX, MidPosY,
            new Dictionary<string, object?>
            {
                ["source"] = proj.Properties.BulletType,
                ["attackerId"] = proj.OwnerId,
                ["damage"] = dmg,
                ["crit"] = isCrit,
                ["hpAfter"] = Math.Round(State.Hp, 1)
            });

        if (killedNow)
        {
            OnKilled(proj.OwnerId, proj.Properties.BulletType);
        }
    }

    // AS3: Player.as:4241-4255 — 50% rocket dodge while Rolling OR Diving
    public bool RocketWillHit()
    {
        if (State.IgnoreMe || State.Gone || State.IsImmune) return false;
        if (State.Rolling || State.Diving)
            return Rng.NextDouble() >= 0.5;
        return true;
    }

    // AS3: Player.as:4211-4239 — freeze-frame slowmo (0,12,6,0.01), Disarm, BurnState=0, LastDirX=1 (no WILHELM)
    public void StuckToRocket(Projectile rocket)
    {
        LastDamagerId = rocket.OwnerId;
        Disarm();
        CancelAFS();
        DropGrabbedPlayer();
        State.BurnState = 0;
        State.LastDirX = 1;
        _scaleX = 1;
        State.Climbing = false;
        State.Jumping = false;
        State.Falling = false;
        State.StuckToRocket = true;
        State.RocketRideProjectileId = rocket.Id;
        State.RocketRideAngle = rocket.Angle;
        State.RocketRideDirX = rocket.DirectionX;
        State.RocketRideVelX = rocket.VelocityX;
        State.RocketRideTimer = 0;
        _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 12, 6, 0.01));
    }

    // AS3: Player.as:5605-5688 — self-burn escalates +1*mult*gs toward Rank 2 (100), exact damage * mult, player_burnt swap
    public void FireContact(bool inWorldFire = false, double mult = 1.0)
    {
        if (State.IgnoreMe || State.Gone || State.IsImmune || State.StuckToRocket) return;

        bool wasAlive = State.Hp > 0;
        State.BurnState += 1.0 * mult * _gameSpeed;
        if (inWorldFire && State.BurnState < 100.0)
        {
            State.InWorldFire = true;
        }

        if (State.BurnState < State.FireRank1Minimum) return;

        if (State.Hp > 0)
        {
            double fireDmg = (State.BurnState >= State.FireRank2Minimum ? State.FireRank2Damage : State.FireRank1Damage) * _gameSpeed * mult;
            if (inWorldFire)
                fireDmg += State.FireRankWorldExtraDamage * _gameSpeed * mult;

            State.Hp -= fireDmg;
            if (State.Hp <= 0)
            {
                State.AirVelocityY -= 1.0;
                Disarm();
                Fall(true);
                if (wasAlive) OnKilled(LastDamagerId, "FIRE");
            }
        }

        if (State.Hp <= 0 && !State.Burned)
        {
            State.Burned = true;
            State.BurnState = 100.0;
            _sim.EmitEffect("PLAYER_BURNED", MidPosX, MidPosY);
            _sim.Shake.Add(2, 2);
            if (State.OnGround && !State.Knockdowned && !State.Falling)
                State.DeathKneel = true;
            else
                Fall(false);
        }
    }

    // AS3: Player.as:5690-5759 — IsImmune guard, 1.0x knockback, corpse gibbing (dmg>=20), dmg<=10 stagger
    public void ExplosionHit(double angleRad, double power, double damage)
    {
        if (State.IgnoreMe || State.Gone || State.IsImmune) return;

        bool wasAlive = State.Hp > 0;
        State.CritSmokeTimer = 48;
        DropGrabbedPlayer();

        State.AirVelocityX += Math.Cos(angleRad) * power;
        State.AirVelocityY += Math.Sin(angleRad) * power;
        if (State.AirVelocityY > -2.0 && !State.Falling)
            State.AirVelocityY = -2.0;

        // Dead corpse within inner half-radius (damage >= 20) gets gibbed into 5 Box2D pieces!
        if (!wasAlive && damage >= 20.0)
        {
            GibPlayer();
            return;
        }

        State.Hp -= damage;
        int pushDir = Math.Cos(angleRad) >= 0 ? 1 : -1;

        if (damage <= 10.0)
        {
            if (State.Hp > 0)
            {
                StartStagger(pushDir, 8.0);
            }
            else
            {
                double edgeDist = EdgeStaggerDistance(pushDir);
                if (edgeDist > 6.0)
                    StartStagger(pushDir, Math.Max(4.0, edgeDist - 4.0));
                else
                    Fall(false);
            }
        }
        else
        {
            CheckAimDrop(false);
            if (!State.CantRise)
                Fall(false);
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "player_damage", TelemetrySeverity.Info, PlayerNr, MidPosX, MidPosY,
            new Dictionary<string, object?>
            {
                ["source"] = "EXPLOSION",
                ["damage"] = Math.Round(damage, 2),
                ["hpAfter"] = Math.Round(State.Hp, 1)
            });

        if (wasAlive && State.Hp <= 0)
        {
            Disarm();
            OnKilled(LastDamagerId, "EXPLOSION");
        }
    }

    // AS3: Player.as:5298-5356
    private bool DetectEdge(int dir, int maxDist = 14, bool checkDeep = false)
    {
        for (int dx = 4; dx <= maxDist; dx += 2)
        {
            double px = _thisX + dir * dx;
            for (int hy = 4; hy < 12; hy += 2)
            {
                if (HitMask.HitTestWorld(px, _thisY - hy, World) || HitMask.HitTestCloud(px, _thisY - hy, World))
                    return false;
            }

            bool edge = true;
            for (int fy = -2; fy <= 10; fy++)
            {
                if (HitMask.HitTestWorld(px, _thisY + fy, World) || HitMask.HitTestCloud(px, _thisY + fy, World))
                {
                    edge = false;
                    break;
                }
            }

            if (edge)
            {
                if (checkDeep)
                {
                    for (int dy = 12; dy <= 40; dy += 4)
                    {
                        if (HitMask.HitTestWorld(px, _thisY + dy, World) || HitMask.HitTestCloud(px, _thisY + dy, World))
                            return false;
                    }
                }
                return true;
            }
        }
        return false;
    }

    private double EdgeStaggerDistance(int dir)
    {
        for (int dx = 4; dx <= 24; dx += 2)
        {
            double px = _thisX + dir * dx;
            bool hasFloor = false;
            for (int fy = -2; fy <= 10; fy++)
            {
                if (HitMask.HitTestWorld(px, _thisY + fy, World) || HitMask.HitTestCloud(px, _thisY + fy, World))
                {
                    hasFloor = true;
                    break;
                }
            }
            if (!hasFloor) return dx;
        }
        return 0.0;
    }

    // AS3: Player.as:5358-5440 — corpses bounce dramatically off platform edges or fall through cloud floors
    partial void CheckDeathBounce()
    {
        if (_lastBounceY + 5.0 > _thisY) return;

        bool rightEdge = DetectEdge(1);
        bool leftEdge = DetectEdge(-1);

        if (!rightEdge && !leftEdge)
        {
            bool solidUnder = false;
            for (int dy = 0; dy < 6; dy += 2)
            {
                if (HitTestWorldOnly(_thisX, _thisY + dy))
                {
                    solidUnder = true;
                    break;
                }
            }
            if (!solidUnder)
            {
                for (int dy = 0; dy < 4; dy += 2)
                {
                    if (HitMask.HitTestCloud(_thisX, _thisY + dy, World))
                    {
                        _jumpDownPosYDisable = _thisY + 10.0;
                        _performJumpDownLevel = true;
                        Fall(false);
                        _scaleX *= -1;
                        State.LastDirX *= -1;
                        State.AirVelocityX = Rng.NextDouble() * 3.0 - 1.5;
                        State.AirVelocityY = -1.5;
                        return;
                    }
                }
            }
            return;
        }

        if (rightEdge && leftEdge)
        {
            if (Rng.NextDouble() < 0.5) rightEdge = false;
            else leftEdge = false;
        }
        int bounceDir = rightEdge ? 1 : -1;
        Fall(false);
        _scaleX *= -1;
        State.LastDirX *= -1;
        State.AirVelocityX = bounceDir * 1.5;
        State.AirVelocityY = -1.5;
    }

    private void OnKilled(int killerId, string cause)
    {
        Deaths++;
        if (killerId >= 0 && killerId != PlayerNr)
        {
            var killer = _sim.GetPlayer(killerId);
            if (killer != null) killer.Kills++;
        }

        _sim.EmitEvent(SimEventKind.PlayerKilled, cause, MidPosX, MidPosY, actorId: killerId, targetId: PlayerNr);
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "player_killed", TelemetrySeverity.Info, PlayerNr, MidPosX, MidPosY,
            new Dictionary<string, object?> { ["killerId"] = killerId, ["cause"] = cause });

        if (_sim.CanActivateDeathSlowmo(PlayerNr))
        {
            _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 48, 24, 0.2));
        }
    }
}
