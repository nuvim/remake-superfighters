using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>Melee combos, kick/air-kick, bullet deflection, button hits, and stagger.</summary>
public sealed partial class Player
{
    // AS3: Player.as:7240-7306
    partial void MeleePressed()
    {
        if (_gameSpeed == 0 || State.Hp <= 0 || State.IgnoreMe || State.Gone || State.GrabbedByPlayer) return;

        if (State.AFSInProgress)
        {
            _cancelAimingAsap = true;
            return;
        }

        if (State.Aiming)
        {
            // AS3 Player.as:7252 — calls AbortAiming(false) (only tosses gun if empty)
            AbortAiming(false);
            return;
        }

        // AS3: Player.as:7255-7265 — holding Down/Kneel (or crouching) + Melee picks up / swaps ground weapon
        if (State.CanGrabWeapon &&
            (IsKeyDown(InputButtons.Kneel) || IsKeyDown(InputButtons.Down) || State.Kneeling) &&
            GrabWeaponInternal(extraRadius: 3.0))
        {
            _enableJumpDownLevel = false;
            _downDoubleTapTicks = 0;
            return;
        }

        if (State.ControllAble && !State.Jumping && !State.Climbing)
        {
            // AS3 Player.as:7266-7281 — Priority: (1) enemies in melee range -> Punch(true), (2) button -> Punch(), (3) !Kick() -> Punch()
            if (EnemiesInMeleeRange().Count > 0)
            {
                Punch(punchReady: true);
            }
            else if (ButtonInMeleeRange())
            {
                Punch(punchReady: false);
            }
            else if (!PerformKick(fromStanding: true, isJumpKick: false))
            {
                Punch(punchReady: false);
            }
            return;
        }

        if (State.ControllAble && State.Jumping && !State.Climbing && !State.Diving)
        {
            if (!State.JumpKickPerformed)
            {
                if (State.AirbornTimer >= 2.5)
                {
                    _sim.EmitSound("KICK_SWING", PosX, PosY);
                    PerformKick(fromStanding: false, isJumpKick: true);
                    State.JumpKickPerformed = true;
                }
                else
                {
                    State.QueueJumpKick = true;
                }
            }
            return;
        }

        // Continue punch/melee combo (1 -> 2 -> 3) (AS3 Player.as:7286-7299)
        if (State.Punching && !State.IsStunned && State.PunchComboNr < 3)
        {
            if (Animation.CurrentFrame >= State.MinPunchComboFrame)
            {
                State.DoPunchCombo = false;
                State.PunchComboNr++;
                State.PunchHitPerformed = false;
                State.PunchReady = EnemiesInMeleeRange().Count > 0;
                Animation.ShowAnimation(State.MeleeAnimation + "_0" + State.PunchComboNr, forceRestart: true);
            }
            else if (Animation.CurrentFrame >= State.HitPunchComboFrame)
            {
                State.DoPunchCombo = true;
            }
        }
    }

    private void Punch(bool punchReady)
    {
        State.TakingCover = false;
        State.Running = false;
        State.Sprinting = false;
        State.Kneeling = false;
        State.Punching = true;
        State.PunchComboNr = 1;
        State.DoPunchCombo = false;
        State.PunchHitPerformed = false;
        State.PunchReady = punchReady;
        Animation.ShowAnimation(State.MeleeAnimation + "_01", forceRestart: true);

        var mw = State.GetMeleeWeapon();
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "melee_swing", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?> { ["weapon"] = mw?.Id ?? "FISTS", ["combo"] = State.PunchComboNr });
    }

    private List<Player> EnemiesInMeleeRange()
    {
        _meleeTargetsScratch.Clear();
        double range = State.MeleeWeaponRange;
        int dir = State.LastDirX;
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var target = _sim.Players[i];
            if (target.PlayerNr == PlayerNr || !target.CanBePunched) continue;
            if (State.Team > 0 && target.State.Team == State.Team) continue;
            if (!CheckCollisionTowardsPlayer(MidPosX, target.MidPosX, dir)) continue;
            double absDx = Math.Abs(target.MidPosX - MidPosX);
            double dy = MidPosY - target.MidPosY;
            if (absDx <= range + 4.0 && dy >= -7.0 && dy <= 12.5)
                _meleeTargetsScratch.Add(target);
        }
        return _meleeTargetsScratch;
    }

    private bool ButtonInMeleeRange()
    {
        var buttons = _sim.MapRuntime.Buttons;
        double range = Math.Max(14.0, State.MeleeWeaponRange + 2.0);
        int dir = State.LastDirX;
        for (int i = 0; i < buttons.Count; i++)
        {
            var br = buttons[i];
            if (!br.Enabled || br.Body.IsDestroyed) continue;
            double bx = br.Body.GetPosition().X * B2Settings.PixelsPerMeter;
            double by = br.Body.GetPosition().Y * B2Settings.PixelsPerMeter;
            double dxSigned = (bx - MidPosX) * dir;
            if (dxSigned >= -6.0 && dxSigned <= range + 6.0 && Math.Abs(by - MidPosY) <= 16.0)
                return true;
        }
        return false;
    }

    // AS3: Player.as:6940-7206
    partial void MeleeStrike()
    {
        State.PunchHitPerformed = true;
        var mw = State.GetMeleeWeapon();
        int comboIdx = Math.Clamp(State.PunchComboNr - 1, 0, 2);
        double range = State.MeleeWeaponRange;
        double damage = State.HitPunchDamage;
        int dir = State.LastDirX;
        bool isBladed = State.CurrentMeleeWeapon != null && State.CurrentMeleeWeapon.Id is "SWORD" or "MACHETE" or "AXE";

        // AS3 Player.as:6955 — swing sound plays on hit frame (MeleeStrike)
        string swingSnd = mw != null && comboIdx < mw.Properties.SwingComboSounds.Count
            ? mw.Properties.SwingComboSounds[comboIdx]
            : "MELEE_SWING";
        _sim.EmitSound(swingSnd, PosX, PosY);

        // Emit melee trace effect (Sword/Machete/Axe arcs)
        if (mw != null && comboIdx < mw.Properties.SwingComboEffects.Count && !string.IsNullOrWhiteSpace(mw.Properties.SwingComboEffects[comboIdx]))
        {
            _sim.EmitEffect(mw.Properties.SwingComboEffects[comboIdx], MidPosX + dir * 8, MidPosY);
        }

        // Bullet deflection with bladed melee weapons (AS3: ProjectilesUpdater.DeflectBullets)
        if (isBladed)
        {
            _sim.Projectiles.DeflectBullets(this);
        }

        // 1. Hit enemy players in front within exact AS3 melee window (Player.as:6980-7130)
        bool hitEnemy = false;
        var candidates = EnemiesInMeleeRange();
        for (int i = 0; i < candidates.Count; i++)
        {
            var target = candidates[i];

            // AS3 Player.as:6990-7028 — simultaneous melee clash coin flip
            if (target.State.Punching && !target.State.PunchHitPerformed && target.State.PunchReady && target.State.LastDirX == -dir)
            {
                if (Rng.NextDouble() < 0.5)
                {
                    State.StunTimer = 2.0;
                    State.PunchReady = false;
                    return;
                }
                target.State.StunTimer = 2.0;
                target.State.PunchReady = false;
            }

            hitEnemy = true;
            Animation.DelayAnimation(State.HitPunchComboFrame, 1.0); // AS3 Player.as:7032 hit-stop
            string hitSnd = mw?.Properties.HitSound is { Length: > 0 } hs ? hs : "MELEE_HIT";
            _sim.EmitSound(hitSnd, target.MidPosX, target.MidPosY);

            if (target.State.Burned)
            {
                _sim.EmitEffect("PLAYER_BURNED_HITDEFAULT", target.MidPosX, target.MidPosY);
            }
            else if (isBladed)
            {
                _sim.EmitEffect("BLOOD", target.MidPosX, target.MidPosY);
                for (int b = 0; b < 3; b++)
                    _sim.EmitParticle("PARTICLE_BLOOD", target.MidPosX, target.MidPosY, dir * (0.8 + Rng.NextDouble()), Rng.Range(-1.0, 0.2));
            }
            else
            {
                _sim.EmitEffect("FIST_IMPACT", target.MidPosX, target.MidPosY);
                if (State.PunchComboNr >= 2)
                {
                    for (int b = 0; b < State.PunchComboNr; b++)
                        _sim.EmitParticle("PARTICLE_BLOOD", target.MidPosX, target.MidPosY, dir * (0.6 + Rng.NextDouble()), Rng.Range(-0.8, 0.2));
                }
            }

            bool wasAlive = target.State.Hp > 0;
            target.LastDamagerId = PlayerNr;
            target.Disarm(); // AS3 Player.as:7053
            target.State.Hp -= damage;
            target.State.LastDirX = -dir;
            target._scaleX = -dir;

            if (State.PunchComboNr >= 3 || target.State.Hp <= 0)
            {
                // AS3 Player.as:7117-7121 — Combo 3 or kill: AirVel=(dir*3, -2.5), Fall(true)
                target.State.AirVelocityX = dir * 3.0;
                target.State.AirVelocityY = -2.5;
                target.Fall(true);
            }
            else if (target.State.Jumping)
            {
                target.State.AirVelocityX += dir * 2.0;
                target.Fall(true);
            }
            else
            {
                // AS3 Player.as:7061 — StunTimer = (3/4/5) + rnd*5 with NO stagger!
                target.State.StunTimer = (3 + comboIdx) + Rng.NextDouble() * 5.0;
            }

            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "melee_hit", TelemetrySeverity.Info, PlayerNr, target.MidPosX, target.MidPosY,
                new Dictionary<string, object?>
                {
                    ["weapon"] = mw?.Id ?? "FISTS",
                    ["combo"] = State.PunchComboNr,
                    ["victimId"] = target.PlayerNr,
                    ["damage"] = damage,
                    ["victimHpAfter"] = Math.Round(target.State.Hp, 1)
                });

            if (wasAlive && target.State.Hp <= 0)
            {
                target.OnKilled(PlayerNr, mw?.Id ?? "FISTS");
            }
        }

        // 2. Activate any enabled map buttons in melee range (AS3 Player.as:7034-7039, 7131-7161)
        bool hitButton = false;
        if (!hitEnemy)
        {
            var mapButtons = _sim.MapRuntime.Buttons;
            for (int i = 0; i < mapButtons.Count; i++)
            {
                var br = mapButtons[i];
                if (!br.Enabled || br.Body.IsDestroyed) continue;
                double bx = br.Body.GetPosition().X * B2Settings.PixelsPerMeter;
                double by = br.Body.GetPosition().Y * B2Settings.PixelsPerMeter;
                double dxSigned = (bx - MidPosX) * dir;
                if (dxSigned >= -6.0 && dxSigned <= range + 8.0 && Math.Abs(by - MidPosY) <= 16.0)
                {
                    if (_sim.MapRuntime.TryActivateButton(br.Body, out var activated) && activated != null)
                    {
                        hitButton = true;
                        string btnSnd = string.IsNullOrWhiteSpace(activated.Def.ActivationSound)
                            ? "NOAMMO_LIGHT"
                            : activated.Def.ActivationSound;
                        _sim.EmitSound(btnSnd, bx, by);
                        _sim.EmitEvent(SimEventKind.MapButtonActivated, activated.Id, bx, by, actorId: PlayerNr);
                        _sim.Telemetry?.Log(_sim.Tick, "map", "button_activated", TelemetrySeverity.Info, PlayerNr, bx, by,
                            new Dictionary<string, object?> { ["buttonId"] = activated.Id, ["target"] = activated.Def.TargetVarName });
                        break;
                    }
                }
            }
        }

        // 3. Hit dynamic Box2D objects via exact Flash Kick(true) delegation (Player.as:6978)
        bool hitObject = KickObjects(dir, damage, isMelee: true, isJumpKick: false, meleeWeapon: mw, suppressSound: hitEnemy);

        // 4. Wall punch impact dust/spark (Player.as:7192-7206)
        if (!hitEnemy && !hitObject && !hitButton && HitMask.HitTestWorldOnly(MidPosX + dir * (range * 0.6), MidPosY))
        {
            _sim.EmitParticle("DUST", MidPosX + dir * (range * 0.6), MidPosY, -dir * 0.5, -0.5);
            _sim.EmitEffect("FIST_IMPACT", MidPosX + dir * (range * 0.6), MidPosY);
            _sim.EmitSound("MELEE_HIT", MidPosX + dir * (range * 0.6), MidPosY);
        }
        State.PunchReady = false;
    }

    partial void Kick(bool fromStanding, bool isJumpKick) => PerformKick(fromStanding, isJumpKick);

    // AS3: Player.as:7530-7632
    private bool PerformKick(bool fromStanding, bool isJumpKick)
    {
        if (fromStanding && State.KickingCooldown > 0) return false;

        int dir = State.LastDirX;
        double dmg = isJumpKick ? State.JumpKickDamage : State.KickDamage;
        bool kickedAnything = false;

        // 1. Kick nearby enemies matching exact AS3 CanKickPlayer vertical windows (Player.as:7592-7632)
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var target = _sim.Players[i];
            if (!CanKickPlayer(target, isJumpKick)) continue;

            kickedAnything = true;
            target.BeingKicked(dir, dmg, isJumpKick, PlayerNr);
            if (isJumpKick && _sim.JumpKickMode == JumpKickMode.RemakeEnhanced)
            {
                // Remake enhanced recoil off target on air kick (toggleable to ClassicFlash in Options)
                State.AirVelocityX = -dir * 1.5;
                State.AirVelocityY = -2.2;
            }
        }

        // 2. Kick dynamic objects (ALL kickables in World.DynamicObjectList — crates, grenades, molotovs, chairs, gascans, debris)
        if (KickObjects(dir, dmg, isMelee: false, isJumpKick: isJumpKick))
            kickedAnything = true;

        if (fromStanding)
        {
            if (!kickedAnything) return false;
            State.Kneeling = false;
            State.Kicking = true;
            _sim.EmitSound("KICK_SWING", PosX, PosY);
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "kick", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?>
            {
                ["fromStanding"] = fromStanding,
                ["isJumpKick"] = isJumpKick,
                ["hit"] = kickedAnything,
                ["vx"] = Math.Round(State.AirVelocityX, 3),
                ["vy"] = Math.Round(State.AirVelocityY, 3)
            });

        return kickedAnything;
    }

    // AS3: Player.as:7592-7632
    private bool CanKickPlayer(Player target, bool isJumpKick)
    {
        if (target.PlayerNr == PlayerNr || !target.State.CanBeKicked || target.State.Gone) return false;
        if (State.Team > 0 && target.State.Team == State.Team) return false;
        if (!CheckCollisionTowardsPlayer(PosX, target.PosX, State.LastDirX)) return false;
        if (Math.Abs(PosX - target.PosX) > 16.0) return false;

        double dy = PosY - target.PosY;
        double minY, maxY;
        if (target.State.Knockdowned)
        {
            minY = -8.0;
            maxY = isJumpKick ? 8.0 : 2.0;
        }
        else if (isJumpKick)
        {
            minY = -16.0;
            maxY = 16.0;
        }
        else
        {
            minY = -16.0;
            maxY = -4.0;
        }
        return dy >= minY && dy <= maxY;
    }

    // AS3: Player.as:7308-7485 — exact 2px grid probe + exact impulse & secondary -0.4 torque on World.DynamicObjectList
    private bool KickObjects(int dir, double dmg, bool isMelee, bool isJumpKick, WeaponInstance? meleeWeapon = null, bool suppressSound = false)
    {
        bool hitAny = false;
        double maxX = isMelee ? State.MeleeWeaponRange : isJumpKick ? 16.0 : 8.0;
        double minYOff = isMelee || isJumpKick ? -16.0 : -8.0;
        double maxYOff = isMelee || isJumpKick ? 0.0 : 4.0;

        var dynList = World.DynamicObjectList;
        for (int i = 0; i < dynList.Count; i++)
        {
            var body = dynList[i];
            if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd || !bd.Kickable) continue;
            if (isMelee && body == _standingOnObject) continue;

            // Quick broadphase before 2px grid probe
            var bPos = body.GetPosition() * B2Settings.PixelsPerMeter;
            double maxDim = Math.Max(body.UserData.WidthPx, body.UserData.HeightPx) * 0.5 + maxX + 4.0;
            if (Math.Abs(bPos.X - _thisX) > maxDim || Math.Abs(bPos.Y - (_thisY - 8.0)) > maxDim + 12.0)
                continue;

            bool hit = false;
            for (double gx = 0; gx <= maxX && !hit; gx += 2.0)
            {
                for (double gy = minYOff; gy <= maxYOff; gy += 2.0)
                {
                    if (HitMask.PointInDynamicBody(body, _thisX + dir * gx, _thisY + gy))
                    {
                        hit = true;
                        break;
                    }
                }
            }
            if (!hit) continue;

            hitAny = true;
            body.WakeUp();

            // Exact AS3 Player.as:7422-7453 formula:
            // power = (obj.KickPower == 0 ? State.KickPower : obj.KickPower) * (KickWeightCalculation ? mass : 1)
            double mass = body.GetMass();
            double basePower = bd.KickPower == 0 ? State.KickPower : bd.KickPower;
            double power = bd.KickWeightCalculation ? basePower * mass : basePower;
            body.ApplyImpulse(new B2Vec2(dir * power, -power), body.GetPosition());

            // Secondary vertical torque impulse at kick point ((_this_x + dir * 4)/30, (_this_y - 4)/30)
            double fy = mass < 1.0 ? -0.4 * mass : -0.4;
            body.ApplyImpulse(
                new B2Vec2(0, fy),
                new B2Vec2((_thisX + dir * 4.0) / B2Settings.PixelsPerMeter, (_thisY - 4.0) / B2Settings.PixelsPerMeter));

            bd.ApplyImpactDamage(dmg);

            if (!suppressSound)
            {
                var mat = _sim.Content.GetMaterialOrDefault(bd.MaterialType);
                if (isMelee && meleeWeapon != null)
                {
                    string matSnd = meleeWeapon.Properties.HitMaterialSounds.TryGetValue(mat.Type, out var ms) ? ms : mat.BulletHitSound;
                    _sim.EmitSound(matSnd, bPos.X, bPos.Y);
                    string matEff = meleeWeapon.Properties.HitMaterialEffects.TryGetValue(mat.Type, out var me) ? me : mat.BulletHitEffect;
                    _sim.EmitEffect(matEff, bPos.X, bPos.Y);
                }
                else
                {
                    _sim.EmitSound("MELEE_HIT", bPos.X, bPos.Y);
                }
            }
        }
        return hitAny;
    }

    // AS3: Player.as:6856-6883
    public void BeingKicked(int dir, double damage, bool isJumpKick, int attackerId)
    {
        bool wasAlive = State.Hp > 0;
        LastDamagerId = attackerId;
        DropGrabbedPlayer();
        CheckAimDrop(true);
        State.Hp -= damage;
        _sim.EmitSound("MELEE_HIT", MidPosX, MidPosY);
        _sim.EmitEffect("KICK_IMPACT", MidPosX, MidPosY);

        State.AirVelocityX = dir * 4.0;
        State.AirVelocityY = -2.0;

        // AS3 Player.as:6866-6879 — JumpKick on living target: 50% Fall / 50% Stagger; Ground kick or lethal: 100% Fall
        if (State.Hp <= 0 || !isJumpKick || !State.OnGround || Rng.NextDouble() < 0.5)
        {
            Fall(false);
        }
        else
        {
            StartStagger(dir, 10.0);
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "kick_hit", TelemetrySeverity.Info, attackerId, MidPosX, MidPosY,
            new Dictionary<string, object?>
            {
                ["victimId"] = PlayerNr,
                ["isJumpKick"] = isJumpKick,
                ["damage"] = damage,
                ["victimHpAfter"] = Math.Round(State.Hp, 1)
            });

        if (wasAlive && State.Hp <= 0)
        {
            OnKilled(attackerId, isJumpKick ? "JUMPKICK" : "KICK");
        }
    }

    public void StartStagger(int pushDir, double ticks)
    {
        CheckAimDrop(false);
        _cancelAimingAsap = false;
        _startAimAsap = false;
        State.LastDirX = -pushDir;
        _scaleX = -pushDir;
        State.Staggering = true;
        State.StaggerTimer = ticks;
    }

}
