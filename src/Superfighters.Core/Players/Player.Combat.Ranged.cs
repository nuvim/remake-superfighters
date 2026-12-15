using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>Ranged aiming, weapon sockets, AFS firing sequence, sniper laser, and abort/disarm.</summary>
public sealed partial class Player
{
    // AS3: Player.as:6518-6542, 6716-6744 — exact SWF ANIM_WPN local-to-world socket transform (zero-alloc cached per animType)
    public (double X, double Y) GetWeaponSocketWorld(string animType, string socketName, double fallbackDist = 10.0, double fallbackPerp = -2.0)
    {
        if (!_weaponSocketCache.TryGetValue(animType, out var cached))
        {
            cached = ResolveWeaponSocketCache(animType);
            _weaponSocketCache[animType] = cached;
        }

        double sockX = fallbackDist;
        double sockY = fallbackPerp;
        var sockets = cached.Sockets;
        if (sockets != null)
        {
            var sock = socketName.Equals("FIRE_CENTER", StringComparison.OrdinalIgnoreCase) ? sockets.FireCenter
                : socketName.Equals("LAZER_CENTER", StringComparison.OrdinalIgnoreCase) ? sockets.LazerCenter
                : socketName.Equals("AIM_POSITION", StringComparison.OrdinalIgnoreCase) ? sockets.AimPosition
                : socketName.Equals("MUZZLE_CENTER", StringComparison.OrdinalIgnoreCase) ? sockets.MuzzleCenter
                : socketName.Equals("SHELL_CENTER", StringComparison.OrdinalIgnoreCase) ? sockets.ShellCenter
                : null;

            if (sock != null)
            {
                sockX = sock.X;
                sockY = sock.Y;
            }
        }

        double baseX = cached.AnimWpnX * State.LastDirX + PosX;
        double baseY = cached.AnimWpnY + PosY;
        double rad = State.CurrentAimAngle * (Math.PI / 180.0);
        double perpRad = (State.CurrentAimAngle + 90.0) * (Math.PI / 180.0);
        double worldX = baseX + Math.Cos(rad) * sockX + Math.Cos(perpRad) * sockY * State.LastDirX;
        double worldY = baseY + Math.Sin(rad) * sockX + Math.Sin(perpRad) * sockY * State.LastDirX;
        return (worldX, worldY);
    }

    private WeaponSocketCacheEntry ResolveWeaponSocketCache(string animType)
    {
        double animWpnX = -3.0;
        double animWpnY = -12.0;
        WeaponSocketsDef? sockets = null;

        if (!_sim.Content.SpriteDatabase.Characters.TryGetValue(CharacterKey, out var charSprite))
        {
            string baseKey = _sim.Content.Characters.TryGetValue(CharacterIndex, out var cd)
                ? cd.ResolveBaseSpriteKey(_sim.Content.SpriteDatabase)
                : "player_johnny";
            _sim.Content.SpriteDatabase.Characters.TryGetValue(baseKey, out charSprite);
        }

        if (charSprite != null && charSprite.Labels.TryGetValue("AIM_" + animType, out var label))
        {
            for (int i = 0; i < label.Layers.Count; i++)
            {
                var layer = label.Layers[i];
                if (!string.Equals(layer.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (layer.Matrix != null)
                {
                    animWpnX = layer.Matrix.X;
                    animWpnY = layer.Matrix.Y;
                }
                if (_sim.Content.SpriteDatabase.SubSprites.TryGetValue(layer.ChildId.ToString(), out var sub))
                    sockets = sub.Sockets;
                break;
            }
        }

        return new WeaponSocketCacheEntry { AnimWpnX = animWpnX, AnimWpnY = animWpnY, Sockets = sockets };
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
                        if (!wpn.InfiniteAmmo)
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
        if (!State.Aiming && _cancelAimingAsap)
            _cancelAimingAsap = false;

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
            _sim.Projectiles.CalculateLaserInto(startX, startY, State.CurrentAimAngle + jitter, State.CoverObjectId, this, LaserPoints, includeStartPoint: true);
            LaserVisible = true;
        }
        else
        {
            LaserVisible = false;
            LaserPoints.Clear();
        }
    }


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

    // AS3: Player.as:6815-6846 — ALWAYS cancel aiming immediately (prevents _cancelAimingAsap lockout).
    // Empty firearms (Ammo <= 0) toss as empty scrap; disarmed firearms (force == true) preserve remaining ammo and stay collectable.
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

        if (State.Aiming && State.AimMode == 0 && State.CurrentRangeWeapon != null &&
            (State.CurrentRangeWeapon.Ammo <= 0 || force))
        {
            int droppedAmmo = force ? Math.Max(0, State.CurrentRangeWeapon.Ammo) : 0;
            var tossed = new WeaponInstance(State.CurrentRangeWeapon.Properties, ammoOverride: droppedAmmo);
            if (droppedAmmo > 0)
                _dropPickupCooldownTicks = 12;
            double vx = force ? State.LastDirX * -2.0 : State.LastDirX * 2.0;
            double vy = force ? -(2.0 + Rng.NextDouble() * 2.0) : -1.0;
            double angVel = Rng.NextDouble() * 30.0 - 15.0;
            _sim.MapRuntime.SpawnWeaponPickup(tossed, MidPosX + State.LastDirX * 5.0, MidPosY - 3.0, vx, vy, angVel);
            State.CurrentRangeWeapon = null;
        }

        CancelAFS();
        State.Aiming = false;
        State.FastTrigger = false;
        _cancelAimingAsap = false;
        _startAimAsap = false;
        LaserVisible = false;
        AimSquareVisible = false;
    }

}
