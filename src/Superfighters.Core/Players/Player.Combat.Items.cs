using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>Weapon equipping, drops, pickups, throwables, and powerups.</summary>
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
                _cancelAimingAsap = false;
                _startAimAsap = false;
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
        if (!wpn.InfiniteAmmo)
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

        if (!wpn.InfiniteAmmo)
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
}
