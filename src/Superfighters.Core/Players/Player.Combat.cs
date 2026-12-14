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
                // AS3 Player.as:3495, 6172 — throwable pickup replaces slot (Ammo = 3, no 2x stacking)
                if (dropExisting && State.CurrentThrowableWeapon != null && State.CurrentThrowableWeapon.Ammo > 0)
                    DropWeaponInstance(State.CurrentThrowableWeapon);
                State.CurrentThrowableWeapon = inst;
                break;

            case WeaponCategory.Powerup:
                // AS3 Player.as:3522-3529, 6196-6203 — PILLS/MEDKIT heal immediately (with flash) and NEVER occupy powerup slot
                if (inst.Properties.HealAmount > 0)
                {
                    if (State.Hp < 100)
                    {
                        ApplyPowerupEffect(inst);
                        State.ShowFlashEffect = true;
                    }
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

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "weapon_pickup", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
            new Dictionary<string, object?> { ["weapon"] = inst.Id, ["category"] = inst.Category.ToString(), ["ammo"] = inst.Ammo });
    }

    private void DropWeaponInstance(WeaponInstance inst)
    {
        _dropPickupCooldownTicks = 12;
        _sim.MapRuntime.SpawnWeaponPickup(inst, MidPosX, MidPosY - 4, State.LastDirX * 2.5, -2.5);
    }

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
        var list = new List<Player>();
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
                list.Add(target);
        }
        return list;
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

        CharacterSpriteDef? charSprite = null;
        if (!_sim.Content.SpriteDatabase.Characters.TryGetValue(CharacterKey, out charSprite))
        {
            string baseKey = _sim.Content.Characters.TryGetValue(CharacterIndex, out var cd)
                ? cd.ResolveBaseSpriteKey(_sim.Content.SpriteDatabase)
                : "player_johnny";
            _sim.Content.SpriteDatabase.Characters.TryGetValue(baseKey, out charSprite);
        }
        if (charSprite != null &&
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

    // SFD Pro native gamepad: hold L2/LT to aim cleanly without firing on release; press R2/RT to fire!
    partial void AimHoldDown()
    {
        if (_cancelAimingAsap || _gameSpeed == 0 || State.StuckToRocket || State.Staggering) return;
        if (State.Climbing || State.CurrentRangeWeapon == null) return;

        if (!State.ControllAble || State.Jumping)
        {
            _startAimAsap = true;
            return;
        }

        if (State.Aiming && State.AimMode == 1)
            AbortAiming(false);

        if (!State.Throwing && !State.Aiming)
        {
            State.FastTrigger = false;
            State.AimMode = 0;
            State.Aiming = true;
            State.AimTurningAround = true;
            State.DrawDelay = 1;
            State.BackToIdleTimer = 6;
            _cancelAimingAsap = false;
            if (!string.IsNullOrWhiteSpace(State.CurrentRangeWeapon.Properties.AimSound))
                _sim.EmitSound(State.CurrentRangeWeapon.Properties.AimSound, PosX, PosY);
        }
        else if (State.Aiming && State.AimMode == 0)
        {
            _cancelAimingAsap = false;
            if (State.BackToIdleTimer < 6)
                State.BackToIdleTimer = 6;
        }
    }

    partial void AimHoldUp()
    {
        if (State.StuckToRocket || State.Staggering) return;
        _startAimAsap = false;
        if (!IsKeyDown(InputButtons.Fire) && State.Aiming && State.AimMode == 0 && !State.AFSInProgress)
        {
            State.FastTrigger = false;
            AbortAiming(false);
        }
    }

    // SFD Pro native gamepad: 1-tap RB/R1 instant Dive (including Dive-Grab!)
    partial void QuickDive()
    {
        if (_gameSpeed == 0 || !State.ControllAble || !State.OnGround) return;
        if (State.Diving || State.Rolling || State.Falling || State.Climbing || State.Staggering || State.StuckToRocket) return;
        if (!State.CanDive || !CanDive()) return;

        if (State.Aiming)
            AbortAiming(false);

        State.ShortDiveAvailable = State.SprintEnergy < 12.0;
        Dive();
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
            State.AimTurningAround = true; // AS3 Player.as:6252 — plays START_<WPN> draw animation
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

            // SFD Pro L2 + R2: when already holding AimHold (L2), pressing Fire (R2) shoots immediately on press!
            if (IsKeyDown(InputButtons.AimHold))
            {
                if (!State.AimTurningAroundDelay && !State.AFSInProgress && State.CurrentWeaponCooldown <= 0 && State.DrawDelay <= 0)
                {
                    State.FastTrigger = false;
                    FireWeapon();
                }
                else
                {
                    State.FastTrigger = true;
                }
            }
        }

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "ranged_down", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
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

        // Under SFD Pro (holding AimHold / L2), shots fire on R2 press — releasing R2 keeps aiming cleanly without double-firing!
        if (IsKeyDown(InputButtons.AimHold))
        {
            State.BackToIdleTimer = 6;
            return;
        }

        bool willFire = !State.AimTurningAroundDelay && !State.AFSInProgress &&
                        State.CurrentWeaponCooldown <= 0 && State.DrawDelay <= 0;
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "ranged_up", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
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
            // Chain melee combo 1 -> 2 -> 3 at MinPunchComboFrame (sound plays on hit frame in MeleeStrike)
            if (State.Punching && !State.IsStunned && State.DoPunchCombo && State.PunchComboNr < 3 &&
                Animation.CurrentFrame >= State.MinPunchComboFrame)
            {
                State.DoPunchCombo = false;
                State.PunchComboNr++;
                State.PunchHitPerformed = false;
                State.PunchReady = EnemiesInMeleeRange().Count > 0;
                Animation.ShowAnimation(State.MeleeAnimation + "_0" + State.PunchComboNr, forceRestart: true);
            }

            // AS3 Player.as:6657-6681 — cook held grenade (ThrowTimer -> 0 drops LIVE at feet!) & Molotov idle hand fire
            if (State.Aiming && State.AimMode == 1 && State.CurrentThrowableWeapon != null)
            {
                State.BackToIdleTimer = 12;
                if (State.CurrentThrowableWeapon.Properties.ThrowTimer > 0)
                {
                    State.ThrowTimer -= _gameSpeed;
                    if (State.ThrowTimer <= 0)
                    {
                        State.ThrowTimer = 0;
                        DropThrowable();
                        return;
                    }
                }
                else if (string.Equals(State.CurrentThrowableWeapon.Properties.ThrowType, "MOLOTOV", StringComparison.OrdinalIgnoreCase))
                {
                    if (Rng.NextDouble() < 0.35)
                    {
                        _sim.EmitParticle("FIRE", MidPosX - State.LastDirX * 4.0, MidPosY - 8.0);
                    }
                }
            }

            // Continuous fire while holding Fire (Flamethrower always, plus UZI under SFD Pro L2+R2 hold)
            if (State.Aiming && State.AimMode == 0 && State.CurrentRangeWeapon != null &&
                (State.CurrentRangeWeapon.Id == "FLAMETHROWER" ||
                 (State.CurrentRangeWeapon.Id == "UZI" && IsKeyDown(InputButtons.AimHold))) &&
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
                    bool isFlamethrower = string.Equals(wpn.Id, "FLAMETHROWER", StringComparison.OrdinalIgnoreCase);
                    if (wpn.Ammo > 0 && (wpn.Properties.Projectile != null || isFlamethrower))
                    {
                        int toFire = Math.Min(part.Bullets, wpn.Ammo);
                        wpn.Ammo -= toFire;

                        if (isFlamethrower)
                        {
                            // AS3 Weapons.as:299-324, Player.as:6592-6621 — 10-frame burst spawns ~14 flames (1-2 per AFS step)
                            int flameCount = (realFrame % 2 == 1) ? 2 : 1;
                            for (int f = 0; f < flameCount; f++)
                            {
                                double spread = (Rng.NextDouble() * 2.0 - 1.0) * wpn.Properties.AccuracyDeflection;
                                _sim.Fires.AddFlame(fireX, fireY, aimDeg + spread, PlayerNr);
                            }
                        }
                        else
                        {
                            var projDef = wpn.Properties.Projectile!;
                            for (int b = 0; b < toFire; b++)
                            {
                                // AS3 Player.as:6750 — independent uniform random [-AccuracyDeflection, +AccuracyDeflection] per pellet
                                double spread = (Rng.NextDouble() * 2.0 - 1.0) * wpn.Properties.AccuracyDeflection;
                                double shotAngle = aimDeg + spread;
                                if (projDef.IsFlame)
                                {
                                    _sim.Fires.AddFlame(fireX, fireY, shotAngle, PlayerNr);
                                }
                                else if (projDef.IsRocket)
                                {
                                    _sim.Projectiles.SpawnRocket(projDef, fireX, fireY, shotAngle, this);
                                }
                                else
                                {
                                    _sim.Projectiles.SpawnBullet(projDef, fireX, fireY, shotAngle, this);
                                }
                            }
                        }

                        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "projectile", "shot_fired", TelemetrySeverity.Info, PlayerNr, fireX, fireY,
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
                bool holdingAim = IsKeyDown(InputButtons.AimHold);
                if (holdingAim && !_cancelAimingAsap)
                {
                    State.BackToIdleTimer = 6;
                    if (State.FastTrigger && !State.AimTurningAroundDelay && State.DrawDelay <= 0 && State.CurrentWeaponCooldown <= 0)
                    {
                        State.FastTrigger = false;
                        _afsUpdated = false;
                        FireWeapon();
                    }
                }
                else if (!IsKeyDown(InputButtons.Fire) || _cancelAimingAsap)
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
            // AS3 Player.as:6540-6542 — Sniper laser jitter sin(rnd * 2*PI) * LaserDeflection (+-0.5 deg)
            double jitter = Math.Sin(Rng.NextDouble() * Math.PI * 2.0) * State.CurrentRangeWeapon.Properties.LaserDeflection;
            var pts = _sim.Projectiles.CalculateLaser(startX, startY, State.CurrentAimAngle + jitter, State.CoverObjectId, this);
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

    // AS3: Player.as:6281-6322, 6402-6463 (Grenade & Molotov throwing + fuse cooking + live drop)
    partial void ThrowDown()
    {
        if (!State.ControllAble || State.Climbing || State.CurrentThrowableWeapon == null || State.CurrentThrowableWeapon.Ammo <= 0)
            return;

        if (State.Aiming && State.AimMode == 0)
            AbortAiming(false);

        State.AimMode = 1;
        State.Aiming = true;
        State.ThrowTimer = State.CurrentThrowableWeapon.Properties.ThrowTimer;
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

        // AS3 Player.as:6444-6463 (ReleaseThrowable):
        // Fixed speed (cos*5.5, sin*5.5 - 2.0) at CurrentAimAngle, spawned at (MidPosX - dir*4.5, MidPosY - 7.5),
        // angVel = dir*10, IgnoreCoverID = CoverObjectID.
        wpn.Ammo--;
        double deg = State.CurrentAimAngle;
        double rad = deg * (Math.PI / 180.0);
        double vx = Math.Cos(rad) * 5.5;
        double vy = Math.Sin(rad) * 5.5 - 2.0;

        double spawnX = MidPosX - State.LastDirX * 4.5;
        double spawnY = MidPosY - 7.5;
        double fuse = wpn.Properties.ThrowTimer > 0 ? Math.Max(0, State.ThrowTimer) : 0;

        _sim.MapRuntime.SpawnThrowableBody(
            wpn.Properties.ThrowType,
            spawnX,
            spawnY,
            vx,
            vy,
            PlayerNr,
            fuse,
            ignoreCoverId: State.CoverObjectId,
            angularVelocity: State.LastDirX * 10.0,
            onEmitParticle: (eff, px, py) => _sim.EmitParticle(eff, px, py));
        _sim.EmitSound("THROW", spawnX, spawnY);

        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "throwable_launched", TelemetrySeverity.Info, PlayerNr, spawnX, spawnY,
            new Dictionary<string, object?>
            {
                ["weapon"] = wpn.Id,
                ["angle"] = Math.Round(deg, 1),
                ["fuse"] = Math.Round(fuse, 1),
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

    // AS3: Player.as:6425-6442 — drops LIVE grenade/molotov at feet (overcook, fall, stagger, explosion, disarm)
    partial void DropThrowable()
    {
        var wpn = State.CurrentThrowableWeapon;
        if (wpn == null || wpn.Ammo <= 0)
        {
            State.Aiming = false;
            return;
        }

        wpn.Ammo--;
        double spawnX = MidPosX - State.LastDirX * 6.0;
        double spawnY = MidPosY - 6.0;
        double fuse = wpn.Properties.ThrowTimer > 0 ? Math.Max(0, State.ThrowTimer) : 0;

        _sim.MapRuntime.SpawnThrowableBody(
            wpn.Properties.ThrowType,
            spawnX,
            spawnY,
            velX: 0.0,
            velY: 0.0,
            PlayerNr,
            fuse,
            ignoreCoverId: State.CoverObjectId,
            angularVelocity: State.LastDirX * 10.0,
            onEmitParticle: (eff, px, py) => _sim.EmitParticle(eff, px, py));

        if (wpn.Ammo <= 0)
        {
            State.CurrentThrowableWeapon = null;
        }
        State.Aiming = false;
        State.ThrowHoldTicks = 0;
    }

    // AS3: Player.as:7208-7228 — works whenever HP > 0; modifier=1.2, world=0.2, timer=24*Ammo+48, visual+heartbeat+cancel
    partial void UsePowerup()
    {
        if (State.Hp <= 0 || State.IgnoreMe || State.Gone) return;

        if (State.CurrentPowerupWeapon == null)
        {
            if (State.SlowmotionDelay <= 0 && _sim.Slowmo.HasTag(PlayerNr))
            {
                _sim.Slowmo.RemoveSlowmotion(PlayerNr);
                _slowmotionTimer = 0;
            }
            return;
        }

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
            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "powerup_used", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
                new Dictionary<string, object?> { ["powerup"] = wpn.Id, ["hpBefore"] = before, ["hpAfter"] = State.Hp });
        }
        else if (wpn.Properties.SlowmoDuration > 0)
        {
            int durTicks = (int)Math.Round(wpn.Properties.SlowmoDuration * GameSimulation.TickRateHz);
            State.SlowmotionDelay = 24;
            _sim.Slowmo.AddSlowmotion(new SlowmoData(0, durTicks, 24, 0.2, showVisualEffect: true, tagId: PlayerNr));
            ActivatePlayerSlowmotion(durTicks + 48, 1.2);
            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "powerup_used", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
                new Dictionary<string, object?> { ["powerup"] = wpn.Id, ["durationTicks"] = durTicks });
        }
    }

    partial void DropCurrentWeapon()
    {
        if (State.Aiming) AbortAiming(false);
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
            DropWeaponInstance(State.CurrentThrowableWeapon);
            State.CurrentThrowableWeapon = null;
        }
        else if (State.CurrentPowerupWeapon != null)
        {
            DropWeaponInstance(State.CurrentPowerupWeapon);
            State.CurrentPowerupWeapon = null;
        }
    }

    // AS3: Player.as:6885-6888 — Disarm() ONLY calls CheckAimDrop(true) (never strips holstered gear!)
    partial void Disarm()
    {
        CheckAimDrop(true);
    }

    // AS3: Player.as:6848-6854
    partial void CheckAimDrop(bool force)
    {
        if (!State.Aiming) return;
        if (State.AimMode == 1)
        {
            DropThrowable();
        }
        else
        {
            AbortAiming(force);
        }
    }

    // AS3: Player.as:6815-6846 — tosses empty (Ammo <= 0) or disarmed (force == true) firearm into the world with Ammo = 0
    partial void AbortAiming(bool force)
    {
        if (State.Aiming)
        {
            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "combat", "aim_abort", TelemetrySeverity.Info, PlayerNr, PosX, PosY,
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
            if (State.Aiming && State.AimMode == 0 && State.CurrentRangeWeapon != null &&
                (State.CurrentRangeWeapon.Ammo <= 0 || force))
            {
                var tossed = new WeaponInstance(State.CurrentRangeWeapon.Properties, ammoOverride: 0);
                double vx = force ? State.LastDirX * -2.0 : State.LastDirX * 2.0;
                double vy = force ? -(2.0 + Rng.NextDouble() * 2.0) : -1.0;
                double angVel = Rng.NextDouble() * 30.0 - 15.0;
                _sim.MapRuntime.SpawnWeaponPickup(tossed, MidPosX + State.LastDirX * 5.0, MidPosY - 3.0, vx, vy, angVel);
                State.CurrentRangeWeapon = null;
            }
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

    // AS3: Player.as:4257-4271 — 90% bullet dodge while Rolling OR Diving (10% hit chance)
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
