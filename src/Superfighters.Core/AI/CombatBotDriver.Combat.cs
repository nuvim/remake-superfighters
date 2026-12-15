using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Players;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.AI;

/// <summary>Bot dodging, deflection, ranged aiming/shooting, and melee combat.</summary>
public sealed partial class CombatBotDriver
{
    private static InputButtons TryDodgeOrDeflectIncoming(
        GameSimulation sim, Player p, BotBrainState b, BotDifficultyPreset diff)
    {
        // Flash Player.as:1031 & 1065 — Easy bots NEVER dodge bullets or rockets!
        if (diff == BotDifficultyPreset.Easy)
            return InputButtons.None;

        if (!p.State.OnGround || p.State.Punching || p.State.Knockdowned)
            return InputButtons.None;

        if (b.DodgeDecisions.Count > 48)
            b.DodgeDecisions.Clear();

        double rocketChance = diff switch
        {
            BotDifficultyPreset.Normal => 0.40,
            BotDifficultyPreset.Hard => 0.80,
            _ => 0.96
        };
        double bulletChance = diff switch
        {
            BotDifficultyPreset.Normal => 0.24,
            BotDifficultyPreset.Hard => 0.62,
            _ => 0.88
        };

        // Check rockets first (highest lethality!) — roll ONCE per projectile ID (never compound every tick!)
        var rockets = sim.Projectiles.Rockets;
        for (int i = 0; i < rockets.Count; i++)
        {
            var r = rockets[i];
            if (r.OwnerId == p.PlayerNr) continue;
            if (!WillHitPlayerSoon(r, p, maxTicks: 15.0, padX: 14.0, padY: 16.0)) continue;
            int rKey = r.Id ^ 0x40000000;
            if (!b.DodgeDecisions.TryGetValue(rKey, out bool willDodgeRocket))
            {
                willDodgeRocket = b.Rng.NextDouble() < rocketChance;
                b.DodgeDecisions[rKey] = willDodgeRocket;
            }
            if (!willDodgeRocket) continue;
            return PerformEvadeAction(sim, p, b, r.VelocityX >= 0 ? 1 : -1, allowDeflect: false, diff);
        }

        if (p.State.Aiming && b.IgnoreDodgeWhileAiming)
            return InputButtons.None;

        // Check bullets — roll ONCE per bullet ID so Normal=24%, Hard=62%, Insane=88% truly match!
        var bullets = sim.Projectiles.Projectiles;
        for (int i = 0; i < bullets.Count; i++)
        {
            var bl = bullets[i];
            if (bl.OwnerId == p.PlayerNr || bl.IsPlayerAvoided(p.PlayerNr)) continue;
            if (!WillHitPlayerSoon(bl, p, maxTicks: 7.0, padX: 10.0, padY: 10.0)) continue;
            if (!b.DodgeDecisions.TryGetValue(bl.Id, out bool willDodgeBullet))
            {
                willDodgeBullet = b.Rng.NextDouble() < bulletChance;
                b.DodgeDecisions[bl.Id] = willDodgeBullet;
            }
            if (!willDodgeBullet) continue;

            bool hasBlade = p.State.CurrentMeleeWeapon != null &&
                            p.State.CurrentMeleeWeapon.Id is "SWORD" or "AXE" or "MACHETE";
            bool allowDeflect = hasBlade && !p.State.Aiming && diff >= BotDifficultyPreset.Hard &&
                                b.Rng.NextDouble() < (diff == BotDifficultyPreset.Insane ? 0.55 : 0.28);
            return PerformEvadeAction(sim, p, b, bl.VelocityX >= 0 ? -1 : 1, allowDeflect, diff);
        }

        return InputButtons.None;
    }

    private static InputButtons PerformEvadeAction(
        GameSimulation sim, Player p, BotBrainState b, int faceIncomingDir, bool allowDeflect, BotDifficultyPreset diff)
    {
        if (allowDeflect)
        {
            b.MeleeCooldown = 6;
            var face = faceIncomingDir > 0 ? InputButtons.Right : InputButtons.Left;
            return face | InputButtons.Melee;
        }

        if (p.State.Aiming)
        {
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        if (p.State.CanRoll)
        {
            int dir = ChooseSafeHorizontalDir(sim, p, b.Rng.NextDouble() < 0.5 ? faceIncomingDir : -faceIncomingDir);
            if (dir != 0)
            {
                b.EvadeDir = dir;
                b.EvadeTicks = 4;
                return (dir > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Down | InputButtons.Kneel;
            }
        }

        // Duck / take cover if near cover or rolling on cooldown
        return InputButtons.Down | InputButtons.Kneel;
    }

    private static bool WillHitPlayerSoon(Projectile proj, Player p, double maxTicks, double padX, double padY)
    {
        double vx = proj.VelocityX;
        double vy = proj.VelocityY;
        double speedSq = vx * vx + vy * vy;
        if (speedSq < 0.25) return false;

        double rx = p.MidPosX - proj.PosX;
        double ry = p.MidPosY - proj.PosY;
        double t = (rx * vx + ry * vy) / speedSq;
        if (t < 0.0 || t > maxTicks) return false;

        double closestX = proj.PosX + vx * t;
        double closestY = proj.PosY + vy * t;
        return Math.Abs(closestX - p.MidPosX) <= padX && Math.Abs(closestY - p.MidPosY) <= padY;
    }


    private static void StartAim(BotBrainState b, WeaponInstance gun, BotDifficultyPreset diff)
    {
        b.SetPhase(BotPhase.Aim, diff);
        b.RollNextAimOffset(diff);
        b.AimTicks = 0;
        b.BurstHoldTicks = gun.Id is "UZI" or "FLAMETHROWER" ? 5 + b.Rng.NextInt(0, 5) : 0;
        b.MaxAimTicks = diff switch
        {
            BotDifficultyPreset.Easy => 28 + b.Rng.NextInt(0, 10),
            BotDifficultyPreset.Normal => 17 + b.Rng.NextInt(0, 7),
            BotDifficultyPreset.Hard => 9 + b.Rng.NextInt(0, 4),
            _ => 6 + b.Rng.NextInt(0, 3)
        };
    }

    private static InputButtons ExecuteAimAndShoot(
        GameSimulation sim, Player p, BotBrainState b, Player? enemy, BotDifficultyPreset diff)
    {
        var gun = p.State.CurrentRangeWeapon;
        if (gun == null || gun.Ammo <= 0 || !p.State.OnGround || b.RunAwayFromHazards)
        {
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        // Determine aim point (explosive barrel trick shot or enemy center mass)
        double tx, ty;
        bool hasTarget;
        if (b.TargetHazardBarrel != null && !b.TargetHazardBarrel.IsDestroyed)
        {
            var bp = b.TargetHazardBarrel.GetPosition() * B2Settings.PixelsPerMeter;
            tx = bp.X;
            ty = bp.Y;
            hasTarget = HasLineOfSight(sim, p, tx, ty, -1, b.TargetHazardBarrel);
        }
        else if (enemy != null)
        {
            tx = enemy.MidPosX;
            ty = enemy.State.Kneeling || enemy.State.Knockdowned ? enemy.PosY - 4.0 : enemy.MidPosY;
            double dist = Math.Sqrt(Math.Pow(tx - p.MidPosX, 2) + Math.Pow(ty - p.MidPosY, 2));
            if ((dist < 22.0 && !enemy.State.Knockdowned) || (gun.Id == "BAZOOKA" && dist < 72.0))
            {
                b.SetPhase(BotPhase.CancelAim, diff);
                return InputButtons.Melee;
            }
            hasTarget = HasLineOfSight(sim, p, tx, ty, enemy.PlayerNr, null);
        }
        else
        {
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        if (!hasTarget && b.AimTicks >= 3)
        {
            b.TargetHazardBarrel = null;
            b.SetPhase(BotPhase.CancelAim, diff);
            return InputButtons.Melee;
        }

        b.AimTicks++;
        double dx = tx - p.MidPosX;
        double dy = ty - (p.MidPosY - 2.0);
        int desiredDir = dx >= 0 ? 1 : -1;

        InputButtons btns = InputButtons.Fire;
        if (p.Facing != desiredDir)
        {
            btns |= desiredDir > 0 ? InputButtons.Right : InputButtons.Left;
            return btns;
        }

        // Compute desired vertical pitch in degrees matching Player.Combat.cs (-90 up .. +90 down)
        // Add real per-shot AimOffsetDeg (Flash Player.as:2653-2685) so Easy/Normal bots aren't flat-ground aimbots!
        double horiz = Math.Max(4.0, Math.Abs(dx));
        double desiredPitchDeg = Math.Atan2(dy, horiz) * (180.0 / Math.PI) + b.AimOffsetDeg;
        if (!gun.CanShootDown && desiredPitchDeg > 0) desiredPitchDeg = 0;
        desiredPitchDeg = Math.Clamp(desiredPitchDeg, -p.State.UpperAimPitch, p.State.LowerAimPitch);

        double pitchErr = desiredPitchDeg - p.State.CurrentAimPitch;
        const double steerTol = 3.2;
        if (pitchErr < -steerTol) btns |= InputButtons.Up;
        else if (pitchErr > steerTol) btns |= InputButtons.Down;

        // Enforce PhaseDelay (Flash BotState.SetDelay) before pulling trigger
        if (b.PhaseDelay > 0)
            return btns;

        int minDraw = diff switch
        {
            BotDifficultyPreset.Easy => 12,
            BotDifficultyPreset.Normal => 7,
            BotDifficultyPreset.Hard => 4,
            _ => 2
        };

        // Flash Player.as:2010-2030 trigger hesitation per tick once aligned
        double fireChance = diff switch
        {
            BotDifficultyPreset.Easy => 0.16,
            BotDifficultyPreset.Normal => 0.28,
            BotDifficultyPreset.Hard => 0.55,
            _ => 0.85
        };

        bool aligned = Math.Abs(pitchErr) <= steerTol + 2.5;
        bool readyToShoot = (aligned && b.AimTicks >= minDraw && b.Rng.NextDouble() < fireChance) ||
                            b.AimTicks >= b.MaxAimTicks;
        if (readyToShoot)
        {
            // Automatic weapons (UZI / FLAMETHROWER) hold Fire briefly, semi-auto releases to fire!
            if (b.BurstHoldTicks > 0)
            {
                b.BurstHoldTicks--;
                return btns;
            }

            b.TargetHazardBarrel = null;
            b.AimTicks = 0;
            b.RollNextAimOffset(diff);
            b.FireReleaseCooldown = diff switch
            {
                BotDifficultyPreset.Easy => 22,
                BotDifficultyPreset.Normal => 12,
                BotDifficultyPreset.Hard => 5,
                _ => 2
            };
            b.SetPhase(BotPhase.Idle, diff);
            return InputButtons.None; // Release Fire triggers shot!
        }

        return btns;
    }

    private static InputButtons ExecuteMelee(
        GameSimulation sim, Player p, BotBrainState b, Player enemy, BotDifficultyPreset diff)
    {
        double edx = enemy.MidPosX - p.MidPosX;
        int eDir = edx >= 0 ? 1 : -1;
        InputButtons btns = InputButtons.None;

        if (p.Facing != eDir)
            btns |= eDir > 0 ? InputButtons.Right : InputButtons.Left;
        else if (Math.Abs(edx) > 13.0 && !IsDeepEdge(sim, p, eDir, 18))
            btns |= eDir > 0 ? InputButtons.Right : InputButtons.Left;

        if (!p.State.OnGround)
        {
            if (diff == BotDifficultyPreset.Easy) return btns;
            b.MeleeCooldown = 6;
            return btns | InputButtons.Melee; // Air Jump-Kick (Normal+ only!)
        }

        if (b.PhaseDelay > 0 || b.MeleeCooldown > 0)
            return btns;

        // Flash Player.as:1338-1358 — Easy hesitates strongly in melee, Normal moderately, Hard/Insane crisp
        double skipChance = diff switch
        {
            BotDifficultyPreset.Easy => 0.62,
            BotDifficultyPreset.Normal => 0.38,
            BotDifficultyPreset.Hard => 0.14,
            _ => 0.0
        };
        if (skipChance > 0 && b.Rng.NextDouble() < skipChance)
            return btns;

        int swingCooldown = diff switch
        {
            BotDifficultyPreset.Easy => 10,
            BotDifficultyPreset.Normal => 6,
            BotDifficultyPreset.Hard => 3,
            _ => 2
        };

        double roll = b.Rng.NextDouble();
        if (roll < 0.70 || diff == BotDifficultyPreset.Easy)
        {
            b.MeleePulseToggle ^= 1;
            b.MeleeCooldown = swingCooldown;
            return btns | InputButtons.Melee;
        }
        if (roll < 0.86)
        {
            b.MeleeCooldown = swingCooldown + 4;
            return btns | InputButtons.Down | InputButtons.Kneel | InputButtons.Melee; // Standing kick
        }
        // Tactical evade roll behind/away if safe from cliff (Normal+ only)
        int away = ChooseSafeHorizontalDir(sim, p, -eDir);
        if (away != 0 && p.State.CanRoll)
        {
            b.EvadeDir = away;
            b.EvadeTicks = 4;
            b.MeleeCooldown = swingCooldown + 5;
            return (away > 0 ? InputButtons.Right : InputButtons.Left) | InputButtons.Down | InputButtons.Kneel;
        }
        b.MeleeCooldown = swingCooldown;
        return btns | InputButtons.Melee;
    }

}
