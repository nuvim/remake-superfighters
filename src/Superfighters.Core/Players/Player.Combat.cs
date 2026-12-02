using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>
/// 1:1 port of Code/Data/Players/Player.as combat, weapons, AFS firing sequence,
/// melee combos, bullet deflection, kick/air-kick, throwables, powerups, and damage reactions.
/// </summary>
public sealed partial class Player
{
    /// <summary>
    /// Directly equips any of the 18 weapons/items by ID (for game rules, sandbox, and unit tests).
    /// </summary>
    public bool GiveWeapon(string weaponId, int? ammoOverride = null)
    {
        if (!_sim.Content.Weapons.TryGetValue(weaponId, out var def))
            return false;

        var inst = new WeaponInstance(def, ammoOverride);
        EquipWeaponInstance(inst, dropExisting: false);
        return true;
    }

    private void EquipWeaponInstance(WeaponInstance inst, bool dropExisting)
    {
        switch (inst.Category)
        {
            case WeaponCategory.Firearm:
                if (dropExisting && State.CurrentRangeWeapon != null)
                    DropWeaponInstance(State.CurrentRangeWeapon);
                State.CurrentRangeWeapon = inst;
                break;

            case WeaponCategory.Melee:
                if (dropExisting && State.CurrentMeleeWeapon != null)
                    DropWeaponInstance(State.CurrentMeleeWeapon);
                State.CurrentMeleeWeapon = inst;
                break;

            case WeaponCategory.Throwable:
                if (dropExisting && State.CurrentThrowableWeapon != null && State.CurrentThrowableWeapon.Id != inst.Id)
                    DropWeaponInstance(State.CurrentThrowableWeapon);
                if (State.CurrentThrowableWeapon != null && State.CurrentThrowableWeapon.Id == inst.Id)
                    State.CurrentThrowableWeapon.Ammo = Math.Min(inst.Properties.MaxAmmo * 2, State.CurrentThrowableWeapon.Ammo + inst.Ammo);
                else
                    State.CurrentThrowableWeapon = inst;
                break;

            case WeaponCategory.Powerup:
                // AS3: Pills & Medkit heal immediately on pickup if damaged; otherwise stored in powerup slot
                if (inst.Properties.HealAmount > 0 && State.Hp < 100)
                {
                    ApplyPowerupEffect(inst);
                }
                else
                {
                    if (dropExisting && State.CurrentPowerupWeapon != null)
                        DropWeaponInstance(State.CurrentPowerupWeapon);
                    State.CurrentPowerupWeapon = inst;
                }
                break;
        }

        if (!string.IsNullOrWhiteSpace(inst.Properties.PickupSound))
            _sim.EmitSound(inst.Properties.PickupSound, PosX, PosY);

        _sim.Telemetry?.Log(_sim.Tick, "combat", "weapon_pickup", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?> { ["weapon"] = inst.Id, ["category"] = inst.Category.ToString(), ["ammo"] = inst.Ammo });
    }

    private void DropWeaponInstance(WeaponInstance inst)
    {
        _dropPickupCooldownTicks = 12;
        _sim.MapRuntime.SpawnWeaponPickup(inst, MidPosX, MidPosY - 4, State.LastDirX * 2.5, -2.5);
    }

    // AS3: Player.as:7239-7290
    partial void MeleePressed()
    {
        if (State.Hp <= 0 || State.IgnoreMe || State.Gone || State.GrabbedByPlayer) return;

        if (State.AFSInProgress)
        {
            _cancelAimingAsap = true;
            return;
        }

        if (State.Aiming)
        {
            AbortAiming(true);
            return;
        }

        // AS3: Player.as:7255-7265 — holding Down/Kneel + Melee swaps weapon when over a ground weapon
        if (State.CanGrabWeapon && IsKeyDown(InputButtons.Kneel) && GrabWeaponInternal())
        {
            return;
        }

        if (State.Jumping && !State.Climbing && !State.Diving)
        {
            if (!State.JumpKickPerformed)
            {
                if (State.AirbornTimer >= 2.5)
                {
                    _sim.EmitSound("KICK_SWING", PosX, PosY);
                    Kick(false, true);
                    State.JumpKickPerformed = true;
                }
                else
                {
                    State.QueueJumpKick = true;
                }
            }
            return;
        }

        // Continue punch/melee combo (1 -> 2 -> 3)
        if (State.Punching && !State.IsStunned)
        {
            if (State.PunchComboNr < 3 && Animation.CurrentFrame >= State.HitPunchComboFrame)
            {
                State.DoPunchCombo = true;
            }
            return;
        }

        if (!State.ControllAble || State.Climbing) return;

        // Standing kick if holding Down/Kneel or pressing melee while crouching near object/enemy
        if (State.Kneeling && State.KickingCooldown <= 0)
        {
            Kick(true, false);
            return;
        }

        State.TakingCover = false;
        State.Running = false;
        State.Sprinting = false;
        State.Punching = true;
        State.PunchComboNr = 1;
        State.DoPunchCombo = false;
        State.PunchHitPerformed = false;

        var mw = State.GetMeleeWeapon();
        string swingSnd = mw != null && mw.Properties.SwingComboSounds.Count > 0 ? mw.Properties.SwingComboSounds[0] : "MELEE_SWING";
        _sim.EmitSound(swingSnd, PosX, PosY);

        _sim.Telemetry?.Log(_sim.Tick, "combat", "melee_swing", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?> { ["weapon"] = mw?.Id ?? "FISTS", ["combo"] = State.PunchComboNr });
    }

    // AS3: Player.as:6320-6465
    partial void MeleeStrike()
    {
        State.PunchHitPerformed = true;
        var mw = State.GetMeleeWeapon();
        int comboIdx = Math.Clamp(State.PunchComboNr - 1, 0, 2);
        double range = State.MeleeWeaponRange;
        double damage = State.HitPunchDamage;
        int dir = State.LastDirX;

        // Emit melee trace effect (Sword/Machete/Axe arcs)
        if (mw != null && comboIdx < mw.Properties.SwingComboEffects.Count && !string.IsNullOrWhiteSpace(mw.Properties.SwingComboEffects[comboIdx]))
        {
            _sim.EmitEffect(mw.Properties.SwingComboEffects[comboIdx], MidPosX + dir * 8, MidPosY);
        }

        // Bullet deflection with bladed melee weapons (AS3: ProjectilesUpdater.DeflectBullets)
        if (State.CurrentMeleeWeapon != null &&
            State.CurrentMeleeWeapon.Id is "SWORD" or "MACHETE" or "AXE")
        {
            _sim.Projectiles.DeflectBullets(this);
        }

        // 1. Hit enemy players in front within range
        bool hitEnemy = false;
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var target = _sim.Players[i];
            if (target.PlayerNr == PlayerNr || target.State.IgnoreMe || target.State.Gone || target.State.IsImmune) continue;
            if (State.Team > 0 && target.State.Team == State.Team) continue;

            double dx = target.MidPosX - MidPosX;
            double dy = Math.Abs(target.MidPosY - MidPosY);
            bool inFront = (dir == 1 && dx >= -3 && dx <= range + 6) ||
                           (dir == -1 && dx <= 3 && dx >= -(range + 6));
            if (!inFront || dy > 16) continue;

            hitEnemy = true;
            string hitSnd = mw?.Properties.HitSound is { Length: > 0 } hs ? hs : "MELEE_HIT";
            _sim.EmitSound(hitSnd, target.MidPosX, target.MidPosY);
            _sim.EmitEffect("BLOOD", target.MidPosX, target.MidPosY);

            bool wasAlive = target.State.Hp > 0;
            target.LastDamagerId = PlayerNr;
            target.State.Hp -= damage;
            target.State.LastDirX = -dir;
            target._scaleX = -dir;

            if (State.PunchComboNr >= 3 || target.State.Hp <= 0)
            {
                target.State.AirVelocityX = dir * 3.2;
                target.State.AirVelocityY = -2.5;
                target.Fall(false);
            }
            else
            {
                target.State.StunTimer = 8.0;
                target.StartStagger(dir, 5.0);
            }

            _sim.Telemetry?.Log(_sim.Tick, "combat", "melee_hit", TelemetrySeverity.Info, PlayerNr, target.MidPosX, target.MidPosY,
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

        // 2. Hit dynamic Box2D objects (crates, barrels, tables, glass)
        double hitX = MidPosX + dir * (range * 0.7);
        double hitY = MidPosY;
        var dynList = World.DynamicHitBoxObjectList;
        for (int i = 0; i < dynList.Count; i++)
        {
            var body = dynList[i];
            if (body.IsDestroyed) continue;
            var bPos = body.GetPosition() * B2Settings.PixelsPerMeter;
            double bdx = bPos.X - MidPosX;
            double bdy = Math.Abs(bPos.Y - MidPosY);
            bool inFront = (dir == 1 && bdx >= -2 && bdx <= range + 10) ||
                           (dir == -1 && bdx <= 2 && bdx >= -(range + 10));
            if (!inFront || bdy > 18) continue;

            var bd = body.UserData?.Payload as BodyData;
            var mat = _sim.Content.GetMaterialOrDefault(bd?.MaterialType);

            double impulseMag = (State.PunchComboNr == 3 ? 2.2 : 1.3) * Math.Max(0.5, body.GetMass());
            body.WakeUp();
            body.ApplyImpulse(
                new B2Vec2(dir * impulseMag, -0.6 * Math.Max(0.4, body.GetMass())),
                new B2Vec2(hitX / B2Settings.PixelsPerMeter, hitY / B2Settings.PixelsPerMeter));

            bd?.ApplyImpactDamage(damage * 1.4);

            if (!hitEnemy)
            {
                string matSnd = mw != null && mw.Properties.HitMaterialSounds.TryGetValue(mat.Type, out var ms) ? ms : mat.BulletHitSound;
                _sim.EmitSound(matSnd, bPos.X, bPos.Y);
                string matEff = mw != null && mw.Properties.HitMaterialEffects.TryGetValue(mat.Type, out var me) ? me : mat.BulletHitEffect;
                _sim.EmitEffect(matEff, bPos.X, bPos.Y);
            }
            break;
        }
    }

    // AS3: Player.as:6500-6615
    partial void Kick(bool fromStanding, bool isJumpKick)
    {
        int dir = State.LastDirX;
        double dmg = isJumpKick ? State.JumpKickDamage : State.KickDamage;

        if (fromStanding)
        {
            State.Kneeling = false;
            State.Kicking = true;
            _sim.EmitSound("KICK_SWING", PosX, PosY);
        }

        _sim.Telemetry?.Log(_sim.Tick, "combat", "kick", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?>
            {
                ["fromStanding"] = fromStanding,
                ["isJumpKick"] = isJumpKick,
                ["vx"] = Math.Round(State.AirVelocityX, 3),
                ["vy"] = Math.Round(State.AirVelocityY, 3)
            });

        // Kick nearby enemies
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var target = _sim.Players[i];
            if (target.PlayerNr == PlayerNr || !target.State.CanBeKicked || target.State.Gone) continue;
            if (State.Team > 0 && target.State.Team == State.Team) continue;

            double dx = target.MidPosX - MidPosX;
            double dy = Math.Abs(target.MidPosY - MidPosY);
            bool inFront = (dir == 1 && dx >= -2 && dx <= 18) ||
                           (dir == -1 && dx <= 2 && dx >= -18);
            if (!inFront || dy > 16) continue;

            target.BeingKicked(dir, dmg, isJumpKick, PlayerNr);
            if (isJumpKick && _sim.JumpKickMode == JumpKickMode.RemakeEnhanced)
            {
                // Remake enhanced recoil off target on air kick (toggleable to ClassicFlash in Options)
                State.AirVelocityX = -dir * 1.5;
                State.AirVelocityY = -2.2;
            }
        }

        // Kick dynamic objects
        var dynList = World.DynamicHitBoxObjectList;
        for (int i = 0; i < dynList.Count; i++)
        {
            var body = dynList[i];
            if (body.IsDestroyed || body.UserData?.Payload is not BodyData bd || !bd.Kickable) continue;

            var bPos = body.GetPosition() * B2Settings.PixelsPerMeter;
            double dx = bPos.X - MidPosX;
            double dy = Math.Abs(bPos.Y - MidPosY);
            bool inFront = (dir == 1 && dx >= -2 && dx <= 20) ||
                           (dir == -1 && dx <= 2 && dx >= -20);
            if (!inFront || dy > 16) continue;

            body.WakeUp();
            double power = State.KickPower * Math.Max(0.8, bd.KickPower) * Math.Max(0.7, body.GetMass());
            body.ApplyImpulse(new B2Vec2(dir * power * 2.5, -power * 0.9), body.GetWorldCenter());
            bd.ApplyImpactDamage(dmg * 1.5);
            _sim.EmitSound("MELEE_HIT", bPos.X, bPos.Y);
            break;
        }
    }

    public void BeingKicked(int dir, double damage, bool isJumpKick, int attackerId)
    {
        bool wasAlive = State.Hp > 0;
        LastDamagerId = attackerId;
        State.Hp -= damage;
        _sim.EmitSound("MELEE_HIT", MidPosX, MidPosY);
        _sim.EmitEffect("DIVE_IMPACT", MidPosX, MidPosY);

        if (isJumpKick || State.Hp <= 0 || !State.OnGround)
        {
            State.AirVelocityX = dir * 3.5;
            State.AirVelocityY = -2.5;
            Fall(false);
        }
        else
        {
            StartStagger(dir, 10.0);
        }

        _sim.Telemetry?.Log(_sim.Tick, "combat", "kick_hit", TelemetrySeverity.Info, attackerId, MidPosX, MidPosY,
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
        State.LastDirX = -pushDir;
        _scaleX = -pushDir;
        State.Staggering = true;
        State.StaggerTimer = ticks;
    }

    // AS3: Player.as:6518-6542, 6716-6744 — exact SWF ANIM_WPN local-to-world socket transform
    public (double X, double Y) GetWeaponSocketWorld(string animType, string socketName, double fallbackDist = 10.0, double fallbackPerp = -2.0)
    {
        double animWpnX = -3.0;
        double animWpnY = -12.0;
        double sockX = fallbackDist;
        double sockY = fallbackPerp;

        if (_sim.Content.SpriteDatabase.Characters.TryGetValue(CharacterKey, out var charSprite) &&
            charSprite.Labels.TryGetValue("AIM_" + animType, out var label))
        {
            var wpnLayer = label.Layers.FirstOrDefault(l =>
                string.Equals(l.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase));
            if (wpnLayer != null)
            {
                if (wpnLayer.Matrix != null)
                {
                    animWpnX = wpnLayer.Matrix.X;
                    animWpnY = wpnLayer.Matrix.Y;
                }
                if (_sim.Content.SpriteDatabase.SubSprites.TryGetValue(wpnLayer.ChildId.ToString(), out var sub) &&
                    sub.Sockets != null)
                {
                    var sock = socketName.ToUpperInvariant() switch
                    {
                        "FIRE_CENTER" => sub.Sockets.FireCenter,
                        "LAZER_CENTER" => sub.Sockets.LazerCenter,
                        "AIM_POSITION" => sub.Sockets.AimPosition,
                        "MUZZLE_CENTER" => sub.Sockets.MuzzleCenter,
                        "SHELL_CENTER" => sub.Sockets.ShellCenter,
                        _ => null
                    };
                    if (sock != null)
                    {
                        sockX = sock.X;
                        sockY = sock.Y;
                    }
                }
            }
        }

        double baseX = animWpnX * State.LastDirX + PosX;
        double baseY = animWpnY + PosY;
        double rad = State.CurrentAimAngle * (Math.PI / 180.0);
        double perpRad = (State.CurrentAimAngle + 90.0) * (Math.PI / 180.0);
        double worldX = baseX + Math.Cos(rad) * sockX + Math.Cos(perpRad) * sockY * State.LastDirX;
        double worldY = baseY + Math.Sin(rad) * sockX + Math.Sin(perpRad) * sockY * State.LastDirX;
        return (worldX, worldY);
    }

    // AS3: Player.as:6236-6279, 6465-6808 (Aiming & Fire Sequence - AFS)
    partial void RangedDown()
    {
        if (_cancelAimingAsap || _gameSpeed == 0 || State.StuckToRocket || State.Staggering) return;
        if (State.Climbing || State.CurrentRangeWeapon == null) return;

        if (!State.ControllAble || State.Jumping)
        {
            _startAimAsap = true;
            return;
        }

        if (State.Aiming && State.AimMode == 1)
        {
            AbortAiming(false);
        }

        if (!State.Throwing && !State.Aiming)
        {
            State.FastTrigger = true;
            State.AimMode = 0;
            State.Aiming = true;
            State.DrawDelay = 1;
            State.BackToIdleTimer = 6;
            _cancelAimingAsap = false;
            if (!string.IsNullOrWhiteSpace(State.CurrentRangeWeapon.Properties.AimSound))
                _sim.EmitSound(State.CurrentRangeWeapon.Properties.AimSound, PosX, PosY);
        }
        else if (State.Aiming && State.AimMode == 0)
        {
            // Re-holding Fire during post-shot BackToIdleTimer keeps the exact CurrentAimPitch without resetting!
            _cancelAimingAsap = false;
            if (State.BackToIdleTimer < 6)
                State.BackToIdleTimer = 6;
        }

        _sim.Telemetry?.Log(_sim.Tick, "combat", "ranged_down", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?>
            {
                ["weapon"] = State.CurrentRangeWeapon.Id,
                ["aimAngle"] = Math.Round(State.CurrentAimAngle, 2),
                ["ammo"] = State.CurrentRangeWeapon.Ammo,
                ["backToIdle"] = State.BackToIdleTimer,
                ["cooldown"] = Math.Round(State.CurrentWeaponCooldown, 2)
            });
    }

    partial void RangedUp()
    {
        if (State.StuckToRocket || State.Staggering) return;
        _startAimAsap = false;
        if (State.Throwing || !State.Aiming || State.AimMode != 0 || State.CurrentRangeWeapon == null) return;

        bool willFire = !State.AimTurningAroundDelay && !State.AFSInProgress &&
                        State.CurrentWeaponCooldown <= 0 && State.DrawDelay <= 0;
        _sim.Telemetry?.Log(_sim.Tick, "combat", "ranged_up", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?>
            {
                ["weapon"] = State.CurrentRangeWeapon.Id,
                ["aimAngle"] = Math.Round(State.CurrentAimAngle, 2),
                ["ammo"] = State.CurrentRangeWeapon.Ammo,
                ["backToIdle"] = State.BackToIdleTimer,
                ["drawDelay"] = State.DrawDelay,
                ["cooldown"] = Math.Round(State.CurrentWeaponCooldown, 2),
                ["willFire"] = willFire
            });

        if (!State.AimTurningAroundDelay)
        {
            // Exact Flash Player.as:6275-6276: set BackToIdleTimer=6 and FireWeapon() WITHOUT cancelling aim!
            State.BackToIdleTimer = 6;
            if (willFire)
            {
                State.FastTrigger = false;
                FireWeapon();
            }
        }
    }

    // AS3: Player.as:6465-6481
    private void FireWeapon()
    {
        var wpn = State.CurrentRangeWeapon;
        if (wpn == null || State.CurrentWeaponCooldown > 0 || State.DrawDelay > 0 || State.AFSInProgress)
            return;

        if (wpn.Ammo > 0)
        {
            State.CurrentWeaponCooldown = wpn.Properties.WeaponCooldown;
            State.CurrentFireFrame = 1;
            State.LastFireFrame = 0;
            ExecuteAFS(firstUpdate: true);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(wpn.Properties.EmptySound))
                _sim.EmitSound(wpn.Properties.EmptySound, PosX, PosY);
            State.EmptyWeaponRecoilBack = 2;
            State.BackToIdleTimer = 6;
        }
    }

    partial void ProgressAFS()
    {
        ExecuteAFS(firstUpdate: false);
    }

    private void ExecuteAFS(bool firstUpdate)
    {
        if (!firstUpdate)
        {
            // Chain melee combo 1 -> 2 -> 3 at MinPunchComboFrame
            if (State.Punching && !State.IsStunned && State.DoPunchCombo && State.PunchComboNr < 3 &&
                Animation.CurrentFrame >= State.MinPunchComboFrame)
            {
                State.DoPunchCombo = false;
                State.PunchComboNr++;
                State.PunchHitPerformed = false;
                Animation.ShowAnimation(State.MeleeAnimation + "_0" + State.PunchComboNr, forceRestart: true);

                var mw = State.GetMeleeWeapon();
                int cIdx = Math.Clamp(State.PunchComboNr - 1, 0, 2);
                string snd = mw != null && cIdx < mw.Properties.SwingComboSounds.Count ? mw.Properties.SwingComboSounds[cIdx] : "MELEE_SWING";
                _sim.EmitSound(snd, PosX, PosY);
            }

            // Track throw hold power
            if (State.Aiming && State.AimMode == 1 && IsKeyDown(InputButtons.Throw))
            {
                State.ThrowHoldTicks = Math.Min(36, State.ThrowHoldTicks + 1);
                State.BackToIdleTimer = 12;
            }

            // Continuous flame streaming while holding Fire on FLAMETHROWER
            if (State.Aiming && State.AimMode == 0 && State.CurrentRangeWeapon != null &&
                State.CurrentRangeWeapon.Id == "FLAMETHROWER" &&
                IsKeyDown(InputButtons.Fire) && !State.AFSInProgress &&
                State.DrawDelay <= 0 && State.CurrentWeaponCooldown <= 0 && !State.AimTurningAroundDelay)
            {
                State.FastTrigger = false;
                FireWeapon();
                return;
            }
        }

        if (_afsUpdated) return;
        _afsUpdated = true;

        // Execute current AFS sequence step (AS3: Player.as:6687-6781)
        if (State.CurrentFireFrame > 0 && State.CurrentRangeWeapon != null)
        {
            if (!firstUpdate)
            {
                State.CurrentFireFrame += _gameSpeed;
            }

            var wpn = State.CurrentRangeWeapon;
            var seq = wpn.Properties.FireSequence;
            if (seq.Count == 0)
            {
                State.CurrentFireFrame = 0;
                State.LastFireFrame = 0;
                return;
            }

            int realFrame = Math.Clamp((int)Math.Floor(State.CurrentFireFrame), 1, seq.Count);
            if (State.LastFireFrame != realFrame)
            {
                State.LastFireFrame = realFrame;
                var part = seq[realFrame - 1];

                if (part.End || realFrame >= seq.Count)
                {
                    State.CurrentFireFrame = 0;
                    State.LastFireFrame = 0;
                }
                else if (State.BackToIdleTimer < 6)
                {
                    State.BackToIdleTimer = 6;
                }

                string animType = wpn.Properties.AnimType;
                double aimDeg = State.CurrentAimAngle;
                var (fireX, fireY) = GetWeaponSocketWorld(animType, "FIRE_CENTER", fallbackDist: 10.0, fallbackPerp: -2.0);
                var (muzzleX, muzzleY) = GetWeaponSocketWorld(animType, "MUZZLE_CENTER", fallbackDist: 12.0, fallbackPerp: -2.0);
                var (shellX, shellY) = GetWeaponSocketWorld(animType, "SHELL_CENTER", fallbackDist: 6.5, fallbackPerp: -2.0);

                if (!string.IsNullOrWhiteSpace(part.FrameSound) && part.FrameSound != "NONE")
                    _sim.EmitSound(part.FrameSound, fireX, fireY);
                if (part.UseShellEffect && !string.IsNullOrWhiteSpace(wpn.Properties.ShellEffect))
                    _sim.EmitParticle(wpn.Properties.ShellEffect, shellX, shellY, -State.LastDirX * (1.0 + Rng.NextDouble()), -1.0 - Rng.NextDouble());
                if (part.UseMuzzleEffect && !string.IsNullOrWhiteSpace(wpn.Properties.MuzzleFlashEffect))
                    _sim.EmitEffect(wpn.Properties.MuzzleFlashEffect, muzzleX, muzzleY);

                if (part.Bullets > 0)
                {
                    if (wpn.Ammo > 0 && wpn.Properties.Projectile != null)
                    {
                        int toFire = Math.Min(part.Bullets, wpn.Ammo);
                        wpn.Ammo -= toFire;

                        var projDef = wpn.Properties.Projectile;
                        for (int b = 0; b < toFire; b++)
                        {
                            double spread;
                            if (toFire > 1)
                            {
                                double t = (double)b / (toFire - 1) * 2.0 - 1.0;
                                spread = t * wpn.Properties.AccuracyDeflection + (Rng.NextDouble() * 2.0 - 1.0) * 1.0;
                            }
                            else
                            {
                                spread = (Rng.NextDouble() * 2.0 - 1.0) * wpn.Properties.AccuracyDeflection;
                            }

                            double shotAngle = aimDeg + spread;
                            if (projDef.IsFlame)
                            {
                                _sim.Fires.AddFlame(fireX, fireY, shotAngle, PlayerNr);
                            }
                            else if (projDef.IsRocket)
                            {
                                _sim.Projectiles.SpawnRocket(projDef, fireX, fireY, shotAngle, this);
                                _sim.Shake.Add(2, 2);
                            }
                            else
                            {
                                _sim.Projectiles.SpawnBullet(projDef, fireX, fireY, shotAngle, this);
                            }
                        }

                        _sim.Telemetry?.Log(_sim.Tick, "projectile", "shot_fired", TelemetrySeverity.Info, PlayerNr, fireX, fireY,
                            new Dictionary<string, object?>
                            {
                                ["weapon"] = wpn.Id,
                                ["angle"] = Math.Round(aimDeg, 1),
                                ["bullets"] = toFire,
                                ["ammoAfter"] = wpn.Ammo,
                                ["playerX"] = Math.Round(PosX, 2),
                                ["playerY"] = Math.Round(PosY, 2),
                                ["dir"] = State.LastDirX,
                                ["backToIdle"] = State.BackToIdleTimer,
                                ["cancelAimQueued"] = _cancelAimingAsap
                            });
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(wpn.Properties.EmptySound))
                            _sim.EmitSound(wpn.Properties.EmptySound, PosX, PosY);
                        State.EmptyWeaponRecoilBack = 2;
                        State.CurrentFireFrame = 0;
                        State.LastFireFrame = 0;
                    }
                }
            }
        }

        // AS3: Player.as:6782-6808 — cooldown & post-shot aim persistence
        if (!State.AFSInProgress)
        {
            if (State.CurrentWeaponCooldown > 0)
            {
                State.CurrentWeaponCooldown = Math.Max(0, State.CurrentWeaponCooldown - (1.0 - (1.0 - _gameSpeed) * 0.5));
            }
            if (State.Aiming && State.AimMode == 0)
            {
                if (!IsKeyDown(InputButtons.Fire) || _cancelAimingAsap)
                {
                    if (State.FastTrigger && !_cancelAimingAsap)
                    {
                        if (!State.AimTurningAroundDelay && State.DrawDelay <= 0)
                        {
                            State.FastTrigger = false;
                            State.BackToIdleTimer = 6;
                            _afsUpdated = false;
                            FireWeapon();
                        }
                    }
                    else if (State.BackToIdleTimer <= 0 || _cancelAimingAsap)
                    {
                        _cancelAimingAsap = false;
                        AbortAiming(false);
                    }
                }
            }
        }
    }

    // AS3: Player.as:6502-6550 — white aim square (_aim_mc) + exact LAZER_CENTER sniper sight
    partial void AimLaser()
    {
        string? animType = State.AimMode == 0
            ? State.CurrentRangeWeapon?.Properties.AnimType
            : State.CurrentThrowableWeapon?.Properties.AnimType;

        if (!State.Aiming || string.IsNullOrEmpty(animType))
        {
            AimSquareVisible = false;
            LaserVisible = false;
            LaserPoints.Clear();
            return;
        }

        if (!IsBot)
        {
            var (aimStartX, aimStartY) = GetWeaponSocketWorld(animType, "AIM_POSITION", fallbackDist: 12.0, fallbackPerp: -2.0);
            var (sqX, sqY) = _sim.Projectiles.CalculateAimSquare(aimStartX, aimStartY, State.CurrentAimAngle, State.CoverObjectId, 8, this);
            AimSquareX = sqX;
            AimSquareY = sqY;
            AimSquareVisible = true;
        }
        else
        {
            AimSquareVisible = false;
        }

        if (State.AimMode == 0 && State.CurrentRangeWeapon?.Properties.LaserSight == true)
        {
            var (startX, startY) = GetWeaponSocketWorld(animType, "LAZER_CENTER", fallbackDist: 10.0, fallbackPerp: -3.5);
            var pts = _sim.Projectiles.CalculateLaser(startX, startY, State.CurrentAimAngle, State.CoverObjectId, this);
            LaserPoints.Clear();
            LaserPoints.Add((startX, startY));
            LaserPoints.AddRange(pts);
            LaserVisible = true;
        }
        else
        {
            LaserVisible = false;
            LaserPoints.Clear();
        }
    }

    // AS3: Player.as:7050-7160 (Grenade & Molotov throwing)
    partial void ThrowDown()
    {
        if (!State.ControllAble || State.Climbing || State.CurrentThrowableWeapon == null || State.CurrentThrowableWeapon.Ammo <= 0)
            return;

        if (State.Aiming && State.AimMode == 0)
            AbortAiming(true);

        State.AimMode = 1;
        State.Aiming = true;
        State.ThrowHoldTicks = 0;
        State.BackToIdleTimer = 24;
        if (!string.IsNullOrWhiteSpace(State.CurrentThrowableWeapon.Properties.AimSound))
            _sim.EmitSound(State.CurrentThrowableWeapon.Properties.AimSound, PosX, PosY);
    }

    partial void ThrowUp()
    {
        if (!State.Aiming || State.AimMode != 1 || State.CurrentThrowableWeapon == null)
            return;

        var wpn = State.CurrentThrowableWeapon;
        if (wpn.Ammo <= 0)
        {
            State.Aiming = false;
            return;
        }

        wpn.Ammo--;
        double deg = State.CurrentAimAngleThrowable;
        double rad = deg * (Math.PI / 180.0);
        double throwPower = 7.5 + Math.Min(5.0, State.ThrowHoldTicks * 0.25);
        double vx = Math.Cos(rad) * throwPower;
        double vy = Math.Sin(rad) * throwPower - 1.5;

        double spawnX = MidPosX + State.LastDirX * 6.0;
        double spawnY = MidPosY - 4.0;
        double fuse = wpn.Properties.ThrowTimer > 0 ? Math.Max(12, wpn.Properties.ThrowTimer - State.ThrowHoldTicks) : 0;

        _sim.MapRuntime.SpawnThrowableBody(wpn.Properties.ThrowType, spawnX, spawnY, vx, vy, PlayerNr, fuse);
        _sim.EmitSound("THROW", spawnX, spawnY);

        _sim.Telemetry?.Log(_sim.Tick, "combat", "throwable_launched", TelemetrySeverity.Info, PlayerNr, spawnX, spawnY,
            new Dictionary<string, object?>
            {
                ["weapon"] = wpn.Id,
                ["angle"] = Math.Round(deg, 1),
                ["fuse"] = fuse,
                ["ammoAfter"] = wpn.Ammo
            });

        if (wpn.Ammo <= 0)
        {
            State.CurrentThrowableWeapon = null;
        }

        State.Aiming = false;
        State.Throwing = true;
        State.ThrowHoldTicks = 0;
    }

    partial void DropThrowable()
    {
        if (State.CurrentThrowableWeapon == null) return;
        DropWeaponInstance(State.CurrentThrowableWeapon);
        State.CurrentThrowableWeapon = null;
    }

    partial void UsePowerup()
    {
        if (!State.ControllAble || State.CurrentPowerupWeapon == null) return;
        var wpn = State.CurrentPowerupWeapon;
        State.CurrentPowerupWeapon = null;
        ApplyPowerupEffect(wpn);
    }

    private void ApplyPowerupEffect(WeaponInstance wpn)
    {
        if (wpn.Properties.HealAmount > 0)
        {
            double before = State.Hp;
            State.Hp += wpn.Properties.HealAmount;
            _sim.EmitSound("GET_HEALTH", PosX, PosY);
            _sim.Telemetry?.Log(_sim.Tick, "combat", "powerup_used", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
                new Dictionary<string, object?> { ["powerup"] = wpn.Id, ["hpBefore"] = before, ["hpAfter"] = State.Hp });
        }
        else if (wpn.Properties.SlowmoDuration > 0)
        {
            int durTicks = (int)Math.Round(wpn.Properties.SlowmoDuration * GameSimulation.TickRateHz);
            _sim.Slowmo.AddSlowmotion(new SlowmoData(0, durTicks, 24, 0.25));
            ActivatePlayerSlowmotion(durTicks, 2.0);
            _sim.EmitSound("SLOWMO_START", PosX, PosY);
            _sim.Telemetry?.Log(_sim.Tick, "combat", "powerup_used", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
                new Dictionary<string, object?> { ["powerup"] = wpn.Id, ["durationTicks"] = durTicks });
        }
    }

    partial void DropCurrentWeapon()
    {
        if (State.Aiming) AbortAiming(true);
        if (State.CurrentRangeWeapon != null)
        {
            DropWeaponInstance(State.CurrentRangeWeapon);
            State.CurrentRangeWeapon = null;
        }
        else if (State.CurrentMeleeWeapon != null)
        {
            DropWeaponInstance(State.CurrentMeleeWeapon);
            State.CurrentMeleeWeapon = null;
        }
        else if (State.CurrentThrowableWeapon != null)
        {
            DropThrowable();
        }
        else if (State.CurrentPowerupWeapon != null)
        {
            DropWeaponInstance(State.CurrentPowerupWeapon);
            State.CurrentPowerupWeapon = null;
        }
    }

    partial void Disarm()
    {
        if (State.CurrentRangeWeapon != null)
        {
            DropWeaponInstance(State.CurrentRangeWeapon);
            State.CurrentRangeWeapon = null;
        }
        if (State.CurrentMeleeWeapon != null)
        {
            DropWeaponInstance(State.CurrentMeleeWeapon);
            State.CurrentMeleeWeapon = null;
        }
    }

    partial void CheckAimDrop(bool force)
    {
        if (State.Aiming || force)
        {
            AbortAiming(force);
        }
    }

    partial void AbortAiming(bool force)
    {
        if (State.Aiming)
        {
            _sim.Telemetry?.Log(_sim.Tick, "combat", "aim_abort", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
                new Dictionary<string, object?>
                {
                    ["force"] = force,
                    ["weapon"] = State.CurrentRangeWeapon?.Id ?? "-",
                    ["aimAngle"] = Math.Round(State.CurrentAimAngle, 2),
                    ["backToIdle"] = State.BackToIdleTimer
                });
        }
        if (force || !State.AFSInProgress)
        {
            CancelAFS();
            State.Aiming = false;
            State.FastTrigger = false;
            LaserVisible = false;
            AimSquareVisible = false;
        }
        else
        {
            _cancelAimingAsap = true;
        }
    }

    // AS3: Player.as:6117-6156
    private (B2Body Body, WeaponDropPayload Payload)? GetClosestReachableWeapon(double extraRadius = 0)
    {
        B2Body? bestBody = null;
        WeaponDropPayload? bestPayload = null;
        double bestDistSq = double.MaxValue;

        var weapons = World.WeaponList;
        for (int i = 0; i < weapons.Count; i++)
        {
            var body = weapons[i];
            if (body.IsDestroyed || body.UserData?.Payload is not WeaponDropPayload wp) continue;
            if (wp.Weapon.Ammo <= 0) continue;

            var posPx = body.GetPosition() * B2Settings.PixelsPerMeter;
            double dx = MidPosX - posPx.X;
            double dy = MidPosY + 4.0 - posPx.Y;
            double pickupRad = (wp.Weapon.Properties.PickupRadius > 0 ? wp.Weapon.Properties.PickupRadius : 14.0) + extraRadius;

            if (Math.Abs(dx) <= pickupRad && Math.Abs(dy) <= 10.0 + extraRadius * 0.5)
            {
                double dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestBody = body;
                    bestPayload = wp;
                }
            }
        }

        return bestBody != null && bestPayload != null ? (bestBody, bestPayload) : null;
    }

    // AS3: Player.as:3481-3545 — auto-pickup empty slots + highlight closest occupied-slot weapon with [ ]
    partial void UpdateWeaponGrab()
    {
        if (!State.CanGrabWeapon)
        {
            IndicationWeaponBodyId = -1;
            return;
        }

        var found = GetClosestReachableWeapon();
        if (!found.HasValue)
        {
            IndicationWeaponBodyId = -1;
            return;
        }

        var (body, wp) = found.Value;
        bool autoPick = wp.Weapon.Category switch
        {
            WeaponCategory.Firearm => State.CurrentRangeWeapon == null,
            WeaponCategory.Throwable => State.CurrentThrowableWeapon == null || State.CurrentThrowableWeapon.Ammo <= 0,
            WeaponCategory.Melee => State.CurrentMeleeWeapon == null,
            WeaponCategory.Powerup => wp.Weapon.Properties.HealAmount > 0
                ? State.Hp < 100
                : State.CurrentPowerupWeapon == null,
            _ => false
        };

        if (autoPick && _dropPickupCooldownTicks <= 0)
        {
            EquipWeaponInstance(wp.Weapon, dropExisting: false);
            _sim.EmitEffect("PICKUP_" + wp.Weapon.Id, MidPosX, MidPosY - 10);
            _sim.RemoveBodyImmediately(body);
            IndicationWeaponBodyId = -1;
            return;
        }

        IndicationWeaponBodyId = body.UserData?.IdNumber ?? -1;
    }

    partial void TryGrabWeapon() => GrabWeaponInternal(extraRadius: 6.0);

    // AS3: Player.as:6158-6210 — swap weapon via DOWN + Melee (Classic) or Pickup key (Modern)
    private bool GrabWeaponInternal(double extraRadius = 0)
    {
        if (!State.CanGrabWeapon) return false;

        var found = GetClosestReachableWeapon(extraRadius);
        if (!found.HasValue) return false;

        var (bestBody, bestPayload) = found.Value;
        if (bestPayload.Weapon.Category == WeaponCategory.Powerup &&
            bestPayload.Weapon.Properties.HealAmount > 0 &&
            State.Hp >= 100)
        {
            return false;
        }

        EquipWeaponInstance(bestPayload.Weapon, dropExisting: true);
        _sim.EmitEffect("PICKUP_" + bestPayload.Weapon.Id, MidPosX, MidPosY - 10);
        _sim.RemoveBodyImmediately(bestBody);
        IndicationWeaponBodyId = -1;
        return true;
    }

    // === Projectile / Fire / Explosion callbacks (called by ProjectilesUpdater, FireSystem, ExplosionSystem) ===

    public bool BulletWillHit()
    {
        return !State.IgnoreMe && !State.Gone && !State.Rolling && !State.IsImmune;
    }

    public void BulletDamage(Projectile proj)
    {
        bool wasAlive = State.Hp > 0;
        bool isCrit = proj.Properties.CriticalChance > 0 && Rng.NextDouble() * 100.0 < proj.Properties.CriticalChance;
        double dmg = isCrit && proj.Properties.CriticalDamage > 0 ? proj.Properties.CriticalDamage : proj.Properties.Damage;

        LastDamagerId = proj.OwnerId;
        State.Hp -= dmg;
        State.CurrentPushbackPower += proj.Properties.PushbackPower;

        int pushDir = proj.DirectionX >= 0 ? 1 : -1;

        if (isCrit)
        {
            State.CritSmokeTimer = 24;
            _sim.EmitEffect("CRIT_HIT", MidPosX, MidPosY);
        }

        if (State.Hp <= 0)
        {
            State.AirVelocityX = pushDir * Math.Max(2.0, proj.Properties.PushbackPower * 0.08);
            State.AirVelocityY = -2.2;
            Fall(false);
            if (wasAlive) OnKilled(proj.OwnerId, proj.Properties.BulletType);
        }
        else if (State.CurrentPushbackPower >= 50.0)
        {
            State.CurrentPushbackPower = 0;
            State.AirVelocityX = pushDir * 3.0;
            State.AirVelocityY = -2.0;
            Fall(false);
        }
        else if (proj.Properties.PushbackPower >= 20.0 && State.OnGround && !State.Knockdowned)
        {
            StartStagger(pushDir, 4.0);
        }

        _sim.Telemetry?.Log(_sim.Tick, "combat", "player_damage", TelemetrySeverity.Info, PlayerNr, MidPosX, MidPosY,
            new Dictionary<string, object?>
            {
                ["source"] = proj.Properties.BulletType,
                ["attackerId"] = proj.OwnerId,
                ["damage"] = dmg,
                ["crit"] = isCrit,
                ["hpAfter"] = Math.Round(State.Hp, 1)
            });
    }

    public bool RocketWillHit()
    {
        return !State.IgnoreMe && !State.Gone && !State.Rolling && !State.IsImmune;
    }

    public void StuckToRocket(Projectile rocket)
    {
        LastDamagerId = rocket.OwnerId;
        AbortAiming(true);
        DropGrabbedPlayer();
        State.Climbing = false;
        State.Jumping = false;
        State.Falling = false;
        State.StuckToRocket = true;
        State.RocketRideProjectileId = rocket.Id;
        State.RocketRideAngle = rocket.Angle;
        State.RocketRideDirX = rocket.DirectionX;
        State.RocketRideVelX = rocket.VelocityX;
        State.RocketRideTimer = 0;
        _sim.EmitSound("WILHELM", MidPosX, MidPosY);
    }

    // AS3: Player.as:7580-7660
    public void FireContact(bool inWorldFire = false, double mult = 1.0)
    {
        if (State.IgnoreMe || State.Gone) return;

        bool wasAlive = State.Hp > 0;
        if (inWorldFire)
        {
            State.InWorldFire = true;
            State.BurnState += 6.0 * mult * _gameSpeed;
        }

        double fireDmg = 0;
        if (State.BurnState >= State.FireRank2Minimum)
            fireDmg = State.FireRank2Damage * _gameSpeed;
        else if (State.BurnState >= State.FireRank1Minimum)
            fireDmg = State.FireRank1Damage * _gameSpeed;

        if (inWorldFire)
            fireDmg += State.FireRankWorldExtraDamage * mult * _gameSpeed;

        if (fireDmg > 0)
        {
            State.Hp -= fireDmg;
            if (State.Hp <= 0)
            {
                State.Burned = true;
                Fall(false);
                if (wasAlive) OnKilled(LastDamagerId, "FIRE");
            }
        }
    }

    // AS3: Player.as:7665-7730
    public void ExplosionHit(double angleRad, double power, double damage)
    {
        if (State.IgnoreMe || State.Gone) return;

        bool wasAlive = State.Hp > 0;
        State.Hp -= damage;
        State.AirVelocityX += Math.Cos(angleRad) * power * 1.4;
        State.AirVelocityY += Math.Sin(angleRad) * power * 1.4 - 2.2;
        Fall(false);

        _sim.Telemetry?.Log(_sim.Tick, "combat", "player_damage", TelemetrySeverity.Info, PlayerNr, MidPosX, MidPosY,
            new Dictionary<string, object?>
            {
                ["source"] = "EXPLOSION",
                ["damage"] = Math.Round(damage, 2),
                ["hpAfter"] = Math.Round(State.Hp, 1)
            });

        if (wasAlive && State.Hp <= 0)
        {
            OnKilled(LastDamagerId, "EXPLOSION");
        }
    }

    partial void CheckDeathBounce()
    {
        if (_thisY - _lastBounceY > 24)
        {
            State.AirVelocityY = -1.8;
            State.AirVelocityX *= 0.4;
            State.Falling = true;
            State.Knockdowned = false;
        }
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
        _sim.Telemetry?.Log(_sim.Tick, "combat", "player_killed", TelemetrySeverity.Info, PlayerNr, MidPosX, MidPosY,
            new Dictionary<string, object?> { ["killerId"] = killerId, ["cause"] = cause });

        if (_sim.CanActivateDeathSlowmo(PlayerNr))
        {
            _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 48, 24, 0.2));
        }
    }
}
