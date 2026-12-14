using Superfighters.Core.Combat;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>
/// 1:1 port of Code/Data/Players/PlayerState.as (1,875 lines).
/// All movement constants, timers, combat flags, and property side-effects match AS3 verbatim.
/// </summary>
public sealed class PlayerState
{
    public const double KnockdownImmunityTime = 10.0; // PlayerState.as:10
    public const double DefaultPlayerGravity = 0.6;
    public const double DefaultPlayerEdgeDistance = 4.0;
    public const double DefaultPlayerFeetSize = 4.0;
    public const double DefaultPlayerJumpPower = -5.0;
    public const double DefaultPlayerWallJumpPower = -5.0; // PlayerState.as:34
    public const double DefaultPlayerJumpPushPower = -0.7;
    public const double DefaultPlayerJumpPushTime = 4.0;

    // Movement & Physics constants (PlayerState.as:12-55)
    public double PlayerGravity { get; set; } = DefaultPlayerGravity;
    public double PlayerEdgeDistance { get; set; } = DefaultPlayerEdgeDistance;
    public double PlayerFeetSize { get; set; } = DefaultPlayerFeetSize;
    public double PlayerJumpPower { get; set; } = DefaultPlayerJumpPower;
    public double PlayerWallJumpPower { get; set; } = DefaultPlayerWallJumpPower;
    public double PlayerJumpPushPower { get; set; } = DefaultPlayerJumpPushPower;
    public double PlayerJumpPushTime { get; set; } = DefaultPlayerJumpPushTime;
    public double JumpPushTimeLeft { get; set; }
    public bool PlayerJumpPushActivated { get; set; } = false; // PlayerState.as:22
    public bool PlayerJumpPushEnabled { get; set; }
    public bool PlayerJumpPushLevelOut { get; set; } = false; // PlayerState.as:26

    private double _runSpeed = 1.7;
    public double RollSpeed { get; set; } = 2.0;
    public double DiveSpeed { get; set; } = 3.5;
    public double FallTriggerSpeed { get; set; } = 8.5;
    public double PunchGlideSpeed { get; set; } = 2.0;
    public double ClimbSpeed { get; set; } = 1.5;
    public double SlideSpeed { get; set; } = 3.0;
    public double StaggerSpeed { get; set; } = 1.0; // PlayerState.as:38
    public double Mass { get; set; } = 0.7; // PlayerState.as:50
    public double KickPower { get; set; } = 1.6; // PlayerState.as:52
    public double StairBounceDamage { get; set; } = 4.0; // PlayerState.as:130
    public double KickDamage { get; set; } = 4.0; // PlayerState.as:132
    public double JumpKickDamage { get; set; } = 4.0; // PlayerState.as:134
    public double FireRankWorldExtraDamage { get; set; } = 0.2;
    public double FireRank1Damage { get; set; } = 0.2;
    public double FireRank2Damage { get; set; } = 0.4;
    public double FireRank1Minimum { get; set; } = 15.0;
    public double FireRank2Minimum { get; set; } = 100.0;
    public bool FireRank2Attached { get; set; }
    public double CurrentWeaponCooldown { get; set; }
    public double ThrowTimer { get; set; }

    // Identity & weapons
    public int CharNr { get; set; } = 1;
    public int Team { get; set; }
    public WeaponInstance? CurrentRangeWeapon { get; set; }
    public WeaponInstance? CurrentMeleeWeapon { get; set; }
    public WeaponInstance? DefaultMeleeWeapon { get; set; }
    public WeaponInstance? CurrentThrowableWeapon { get; set; }
    public WeaponInstance? CurrentPowerupWeapon { get; set; }

    // Aim & Fire Sequence (AFS)
    public int AimMode { get; set; } // 0 = ranged, 1 = throwable
    public double CurrentAimPitch { get; set; }
    public double CurrentChangePitchSpeed { get; set; }
    public double CurrentFireFrame { get; set; }
    public int LastFireFrame { get; set; }
    public bool FastTrigger { get; set; }
    public int EmptyWeaponRecoilBack { get; set; }
    public bool FireDelayActivated { get; set; }
    public bool FireDelayUpdated { get; set; }
    public int FireDelayTicks { get; set; }

    // Timers & effects
    private bool _showFlashEffect;
    private int _flashEffectTimer;
    public int SlowmotionDelay { get; set; }
    public bool ImmunityDisabled { get; set; }
    public double ImmunityTimer { get; set; }
    public bool IsImmune => !ImmunityDisabled && ImmunityTimer > 0;
    public bool PunchReady { get; set; }
    public double CritSmokeTimer { get; set; }
    public bool FireRank1Attached { get; set; }
    public bool Burned { get; set; }
    public bool CantRise { get; set; }
    public bool IgnoreMe { get; set; }
    public bool Gone { get; set; }
    public bool DisableKneel { get; set; }
    public bool StuckToRocket { get; set; }
    public double RocketRideTimer { get; set; }
    public int RocketRideProjectileId { get; set; } = -1;
    public double RocketRideDirX { get; set; } = 1;
    public double RocketRideAngle { get; set; }
    public double RocketRideVelX { get; set; }

    public bool StairBounce { get; set; }
    public bool QueueJumpKick { get; set; }
    public double AirbornTimer { get; set; }
    public bool Throwing { get; set; }
    public int ThrowHoldTicks { get; set; }
    public B2Body? CurrentLadder { get; set; }

    private bool _aimTurningAround;
    private int _aimTurningAroundTimer;
    private int _drawDelay;
    private int _backToIdleTimer;
    private bool _aiming;
    private bool _climbing;
    private bool _diving;
    private bool _jumpKickPerformed;
    private bool _jumping;
    private bool _wallJumping;
    private bool _canRoll = true;
    private bool _canDive = true;
    private bool _actionAvailable = true;
    private double _actionCooldown;
    private bool _falling;
    private bool _kneeling;
    private bool _rolling;
    private double _sprintEnergy = 100.0;
    private B2Body? _box2DCover;
    private int _coverObjectId = -1;
    private bool _takingCover;
    private double _staggerTimer;
    private bool _staggering;
    private bool _deathKneel;
    private bool _knockdowned;
    private int _knockdownGrade;
    private double _decreaseKnockdownGradeTimer;
    private double _kickingCooldown;
    private double _kickingTimer;
    private bool _kicking;
    private bool _doPunchCombo;
    private int _punchComboNr = 1;
    private bool _punching;
    private bool _punchHitPerformed;
    private bool _sprinting;
    private bool _running;
    private bool _shortDiveAvailable;
    private int _shortDiveTimer;
    private int _sprintActivationDuration;
    private int _reSprintActivationDuration;
    private double _airVelocityY;
    private double _airVelocityX;
    private double _stairVelocityY;
    private double _stairVelocityX;
    private int _movingDirectionInversed;
    private int _lastDirX = 1;
    private double _inFireDelay;
    private double _burnState;
    private double _inWorldFire;
    private double _hp = 100.0;
    private double _hpDamageTimer;
    private double _showHealthTimer = -24.0;
    private double _healthBarSpeed = 4.0;
    private double _barHp = 100.0;
    private int _movingDirectionX = 1;
    private double _portalSpeedX;
    private int _portalDirectionX = 1;
    private bool _grabbedByPlayer;
    private bool _grabbedPlayer;
    private int _grabbedPlayerNr;
    private int _grabbedPlayerCharNr;
    private double _currentPushbackPower;
    private double _pushbackDecreaseDelay;
    private double _stunTimer;
    private int _stunAnimation = 1;
    private double _cameraIgnoreMeTimer;

    public Action? StopStaggerCallback { get; set; }

    public bool ShowFlashEffect
    {
        get => _showFlashEffect;
        set
        {
            _showFlashEffect = value;
            _flashEffectTimer = value ? 8 : 0;
        }
    }

    public int FlashEffectTimer => _flashEffectTimer;
    public int LowerAimPitch => AimMode is 0 or 1 ? 90 : 45;
    public int UpperAimPitch => 90;
    public bool AimTurningAroundDelay => _aimTurningAround || _aimTurningAroundTimer > 0;

    public bool AimTurningAround
    {
        get => _aimTurningAround;
        set
        {
            _aimTurningAround = value;
            if (!value) _aimTurningAroundTimer = 2;
            else _backToIdleTimer = 0;
        }
    }

    public bool AFSInProgress => CurrentFireFrame > 0;

    public void CancelAFS()
    {
        CurrentFireFrame = 0;
        LastFireFrame = 0;
        if (_backToIdleTimer < 6) _backToIdleTimer = 6;
    }

    public double CurrentAimAngleThrowable => LastDirX == 1 ? CurrentAimPitch - 25 : 180 - CurrentAimPitch + 25;
    public double CurrentAimAngle => LastDirX == 1 ? CurrentAimPitch : 180 - CurrentAimPitch;
    public double CurrentAimAngleRad => CurrentAimAngle * (Math.PI / 180.0);
    public void ResetChangePitchSpeed() => CurrentChangePitchSpeed = 0;

    public double MaxPlayerHeight => 18.0;

    public double PlayerHeight
    {
        get
        {
            if (_diving) return 8.0;
            if (_knockdowned) return 10.0;
            if (_falling) return 12.0;
            if (_rolling) return 14.0;
            if (_kneeling || TakingCover) return 12.0;
            return 18.0;
        }
    }

    public double RunSpeed => _sprinting ? _runSpeed * 2.0 : _runSpeed;
    public double BaseRunSpeed { get => _runSpeed; set => _runSpeed = value; }
    public double WallJumpSpeed => _runSpeed;

    public bool Aiming
    {
        get => _aiming;
        set
        {
            _aiming = value;
            if (value)
            {
                CurrentAimPitch = 0;
                ResetChangePitchSpeed();
                Kneeling = false;
            }
            else
            {
                _backToIdleTimer = 0;
            }
        }
    }

    public bool Climbing
    {
        get => _climbing;
        set
        {
            _climbing = value;
            if (!value)
            {
                CurrentLadder = null;
                QueueJumpKick = false;
                JumpKickPerformed = false;
                AirbornTimer = 0;
            }
        }
    }

    public bool ClimbingAround => AirVelocityX != 0 || AirVelocityY != 0;
    public int ClimbingDirection => AirVelocityY < 0 ? -1 : AirVelocityY > 0 ? 1 : 0;

    public bool CameraIgnoreMe => _hp <= 0 && _cameraIgnoreMeTimer <= 0 && !_staggering;

    public bool Diving
    {
        get => _diving;
        set => _diving = value;
    }

    public bool JumpKickPerformed
    {
        get => _jumpKickPerformed;
        set => _jumpKickPerformed = value;
    }

    public bool Jumping
    {
        get => _jumping;
        set
        {
            _jumping = value;
            if (!_jumping)
            {
                _jumpKickPerformed = false;
                _airVelocityY = 0;
                _wallJumping = false;
            }
            else
            {
                AirbornTimer = 0;
                _rolling = false;
                TakingCover = false;
                DeathKneel = false;
                if (_knockdowned) Falling = true;
            }
            QueueJumpKick = false;
        }
    }

    public bool WallJumping { get => _wallJumping; set => _wallJumping = value; }
    public bool CanRoll { get => _actionAvailable && _canRoll; set => _canRoll = value; }
    public bool CanDive { get => _actionAvailable && _canDive; set => _canDive = value; }
    public bool OnGround => !_falling && !_jumping && !_climbing;

    public bool CanGrabWeapon =>
        !_falling && !_knockdowned && !_grabbedByPlayer && !_climbing &&
        !Throwing && !_kicking && !_punching && !IsStunned && !_staggering && !_deathKneel;

    public bool ControllAble =>
        _hp > 0 && !_falling && !_knockdowned && !_rolling && !_diving &&
        !_grabbedByPlayer && !_kicking && !_punching && !Throwing && !_staggering && !IsStunned && !_deathKneel;

    public bool AddSmokeEffect => (_burnState > 0 && !FireRank1Attached) || CritSmokeTimer > 0;

    public bool InWorldFire
    {
        get => _inWorldFire > 0;
        set => _inWorldFire = value ? 2.5 : 0;
    }

    public double StunTimer
    {
        get => _stunTimer;
        set
        {
            _stunTimer = value;
            if (_stunTimer > 0)
            {
                CancelAFS();
                Punching = false;
                DoPunchCombo = false;
            }
            _stunAnimation = _stunAnimation < 2 ? _stunAnimation + 1 : 1;
        }
    }

    public bool IsStunned => _stunTimer > 0;
    public int StunAnimation => _stunAnimation;

    public double CurrentPushbackPower
    {
        get => _currentPushbackPower;
        set
        {
            _currentPushbackPower = value;
            _pushbackDecreaseDelay = 3.0;
        }
    }

    public int DrawDelay { get => _drawDelay; set => _drawDelay = value; }
    public int BackToIdleTimer { get => _backToIdleTimer; set => _backToIdleTimer = value; }
    public double CameraIgnoreTimer { get => _cameraIgnoreMeTimer; set => _cameraIgnoreMeTimer = value; }

    public void UpdateCameraIgnoreTimer()
    {
        if (_cameraIgnoreMeTimer > 0) _cameraIgnoreMeTimer--;
    }

    public bool Falling
    {
        get => _falling;
        set
        {
            _falling = value;
            if (_falling)
            {
                _cameraIgnoreMeTimer = 24 * 3;
                CancelAFS();
                _stunTimer = 0;
                Throwing = false;
                _diving = false;
                _jumping = false;
                _jumpKickPerformed = false;
                _knockdowned = false;
                _staggering = false;
                Punching = false;
                _rolling = false;
                TakingCover = false;
                _kicking = false;
                _wallJumping = false;
                Aiming = false;
                _climbing = false;
                DeathKneel = false;
            }
            else
            {
                AirVelocityX = 0;
                AirVelocityY = 0;
            }
        }
    }

    public bool Kneeling
    {
        get => _kneeling;
        set
        {
            _kneeling = value;
            if (_kneeling)
            {
                _sprinting = false;
                if (TakingCover) _kneeling = false;
            }
        }
    }

    public bool Rolling
    {
        get => _rolling;
        set
        {
            _rolling = value;
            if (_rolling)
            {
                _diving = false;
                _sprinting = false;
            }
            else
            {
                _kneeling = false;
                _actionCooldown = 12;
                _actionAvailable = false;
            }
        }
    }

    public double SprintEnergy
    {
        get => _sprintEnergy;
        set => _sprintEnergy = Math.Max(0, value);
    }

    public B2Body? Box2DCover
    {
        get => _box2DCover;
        set
        {
            _box2DCover = value;
            if (_box2DCover?.UserData?.Payload is Simulation.BodyData bd)
                bd.PlayerCoverLevel++;
        }
    }

    public int CoverObjectId
    {
        get => TakingCover ? _coverObjectId : -1;
        set => _coverObjectId = value;
    }

    public bool TakingCover
    {
        get => _takingCover;
        set
        {
            _takingCover = value;
            if (!_takingCover && _box2DCover != null)
            {
                if (_box2DCover.UserData?.Payload is Simulation.BodyData bd)
                    bd.PlayerCoverLevel = Math.Max(0, bd.PlayerCoverLevel - 1);
                _box2DCover = null;
            }
        }
    }

    public double StaggerTimer { get => _staggerTimer; set => _staggerTimer = value; }

    public bool Staggering
    {
        get => _staggering;
        set
        {
            _staggering = value;
            if (!value) _staggerTimer = 0;
            else
            {
                Punching = false;
                _knockdowned = false;
                _falling = false;
                _jumping = false;
            }
        }
    }

    public bool DeathKneel
    {
        get => _deathKneel;
        set
        {
            _deathKneel = value;
            if (value)
            {
                Staggering = false;
                Punching = false;
                CancelAFS();
            }
        }
    }

    public bool Knockdowned
    {
        get => _knockdowned;
        set
        {
            _knockdowned = value;
            if (_knockdowned)
            {
                _stunTimer = 0;
                _staggering = false;
                DeathKneel = false;
            }
        }
    }

    public void IncreaseKnockdownGrade()
    {
        if (_hp <= 0) return;
        if (_knockdownGrade < 3)
        {
            _knockdownGrade++;
            _decreaseKnockdownGradeTimer = 12;
        }
    }

    public int KnockdownGrade => _knockdownGrade;
    public double KnockdownRiseSpeed => 1.0;

    public double KickingCooldown { get => _kickingCooldown; set => _kickingCooldown = value; }
    public double KickingTimer { get => _kickingTimer; set => _kickingTimer = value; }

    public bool Kicking
    {
        get => _kicking;
        set
        {
            _kicking = value;
            if (_kicking)
            {
                _kickingTimer = 8;
                _kickingCooldown = 8;
                TakingCover = false;
            }
        }
    }

    public WeaponInstance? GetMeleeWeapon() => CurrentMeleeWeapon ?? DefaultMeleeWeapon;

    public string MeleeAnimation => GetMeleeWeapon()?.Properties.AnimType is { Length: > 0 } a ? a : "PUNCH";

    public double MeleeWeaponRange
    {
        get
        {
            var mw = GetMeleeWeapon();
            if (mw != null && _punchComboNr >= 1 && _punchComboNr <= mw.Properties.MeleeRange.Count)
                return mw.Properties.MeleeRange[_punchComboNr - 1];
            return 14.0;
        }
    }

    public double HitPunchDamage
    {
        get
        {
            var mw = GetMeleeWeapon();
            if (mw != null && _punchComboNr >= 1 && _punchComboNr <= mw.Properties.MeleeDamage.Count)
                return mw.Properties.MeleeDamage[_punchComboNr - 1];
            return _punchComboNr switch { 1 => 6, 2 => 8, 3 => 12, _ => 6 };
        }
    }

    public int MinPunchComboFrame => _punchComboNr switch { 1 => 6, 2 => 7, 3 => 8, _ => 0 };
    public int HitPunchComboFrame => _punchComboNr switch { 1 => 4, 2 => 5, 3 => 6, _ => 0 };

    public bool DoPunchCombo { get => _doPunchCombo; set => _doPunchCombo = value; }

    public int PunchComboNr
    {
        get => _punchComboNr;
        set
        {
            _punchHitPerformed = false;
            _punchComboNr = value;
        }
    }

    public bool Punching
    {
        get => _punching;
        set
        {
            if (!value) PunchComboNr = 1;
            _punching = value;
        }
    }

    public bool PunchHitPerformed { get => _punchHitPerformed; set => _punchHitPerformed = value; }
    public bool Sprinting { get => _sprinting; set => _sprinting = value; }

    public bool Running
    {
        get => _running;
        set
        {
            if (!value)
            {
                if (_sprinting)
                {
                    _sprinting = false;
                    _reSprintActivationDuration = 2;
                }
                else if (_running && !_jumping && !TakingCover)
                {
                    _sprintActivationDuration = 3;
                }
            }
            else if (_reSprintActivationDuration > 0)
            {
                _reSprintActivationDuration = 0;
                _sprintActivationDuration = 0;
                _sprinting = true;
            }
            else if (_sprintActivationDuration > 0)
            {
                _shortDiveAvailable = true;
                _shortDiveTimer = 3;
                _sprintActivationDuration = 0;
                _sprinting = true;
            }
            _running = value;
        }
    }

    // AS3 PlayerState.as:1576-1579 intentionally returns false
    public bool ShortDiveAvailable
    {
        get => false;
        set => _shortDiveAvailable = value;
    }

    public double AirVelocityY { get => _airVelocityY; set => _airVelocityY = value; }
    public double AirVelocityX { get => _airVelocityX; set => _airVelocityX = value; }
    public double TotalAirVelocity => Math.Sqrt(_airVelocityX * _airVelocityX + _airVelocityY * _airVelocityY);
    public double StairVelocityY { get => _stairVelocityY; set => _stairVelocityY = value; }
    public double StairVelocityX { get => _stairVelocityX; set => _stairVelocityX = value; }
    public int MovingDirectionInversed { get => _movingDirectionInversed; set => _movingDirectionInversed = value; }
    public int LastDirX { get => _lastDirX; set => _lastDirX = value; }

    public double BurnState
    {
        get => Gone ? 0 : _burnState;
        set
        {
            if (!Burned)
            {
                _burnState = Math.Clamp(value, 0, 100);
                _inFireDelay = 3.5;
            }
        }
    }

    public void DecreaseBurnState()
    {
        if (Burned) return;
        // Rolling out of fire clears lingering InWorldFire latch and reliably extinguishes Rank 1 (<100) or halves Rank 2 (100 -> 45)
        if (BurnState < 100 && (!InWorldFire || BurnState < 60))
        {
            BurnState = 0;
        }
        else
        {
            BurnState = Math.Max(0, BurnState - 55);
        }
        _inWorldFire = 0;
    }

    public bool BloodVisible => _hp <= 25 && !Burned;

    public void SetForceHp(double hp)
    {
        _barHp = hp;
        _hp = hp;
    }

    public double Hp
    {
        get => _hp;
        set
        {
            if (_hp <= 0) return;
            if (_hp > value) _hpDamageTimer = 24 * 3;
            _barHp = _hp;
            _hp = Math.Clamp(value, 0, 100);
            _healthBarSpeed = (_hp - _barHp) / 6.0;
            _showHealthTimer = 6.0;
        }
    }

    public bool ShowHealthBar => _showHealthTimer > -24;
    public double BarHp => _barHp;
    public int MovingDirectionX { get => _movingDirectionX; set => _movingDirectionX = value; }
    public double PortalSpeedX { get => StuckToRocket ? RocketRideVelX : _staggering ? -LastDirX * 10 : _portalSpeedX; set => _portalSpeedX = value; }
    public int PortalDirectionX { get => _portalDirectionX; set => _portalDirectionX = value; }
    public bool CanBeKicked => !IsImmune && _knockdownGrade < 2 && !_grabbedByPlayer && !IgnoreMe;
    public bool GrabbedByPlayer { get => _grabbedByPlayer; set => _grabbedByPlayer = value; }
    public bool GrabbedPlayer { get => _grabbedPlayer; set => _grabbedPlayer = value; }
    public int GrabbedPlayerNr { get => _grabbedPlayerNr; set { _grabbedPlayer = true; _grabbedPlayerNr = value; } }
    public int GrabbedPlayerCharNr { get => _grabbedPlayerCharNr; set => _grabbedPlayerCharNr = value; }

    public void Update(double gameSpeed)
    {
        if (_flashEffectTimer > 0) _flashEffectTimer--;
        if (SlowmotionDelay > 0) SlowmotionDelay--;
        if (ImmunityTimer > 0) ImmunityTimer -= gameSpeed;

        if (_hp > 0 && _hp < 100 && _hpDamageTimer <= 0)
        {
            Hp += gameSpeed * 0.1;
        }
        else if (_hpDamageTimer > 0)
        {
            _hpDamageTimer -= gameSpeed;
        }

        if (CritSmokeTimer > 0) CritSmokeTimer -= gameSpeed;
        if (_inFireDelay > 0) _inFireDelay -= gameSpeed;

        if (AddSmokeEffect)
        {
            if (_inFireDelay <= 0) _burnState -= gameSpeed;
            if (_burnState < 0) _burnState = 0;
        }

        if (_kickingTimer > 0) _kickingTimer -= gameSpeed;
        if (_kickingCooldown > 0) _kickingCooldown -= gameSpeed;
        if (_drawDelay > 0) _drawDelay--;

        if (_aimTurningAroundTimer > 0)
        {
            _aimTurningAroundTimer--;
            if (_aimTurningAroundTimer <= 0 && AimTurningAround)
                AimTurningAround = false;
        }

        if (_backToIdleTimer > 0) _backToIdleTimer--;
        if (_reSprintActivationDuration > 0) _reSprintActivationDuration--;

        if (_sprintActivationDuration > 0)
        {
            _sprintActivationDuration--;
            if (_sprintActivationDuration <= 0) _sprinting = false;
        }

        if (_shortDiveTimer > 0)
        {
            _shortDiveTimer--;
            if (_shortDiveTimer <= 0) _shortDiveAvailable = false;
        }

        if (_actionCooldown > 0)
        {
            _actionCooldown -= gameSpeed;
            if (_actionCooldown <= 0) _actionAvailable = true;
        }

        if (_showHealthTimer > -24)
        {
            _showHealthTimer--;
            if (_showHealthTimer >= 0) _barHp += _healthBarSpeed;
            if (_showHealthTimer <= -24) _showHealthTimer = -24;
        }

        if (OnGround && !Rolling)
        {
            if (_sprinting && _running)
            {
                _sprintEnergy -= gameSpeed * 1.2;
                if (_sprintEnergy <= 0)
                {
                    _sprintEnergy = 0;
                    _sprinting = false;
                }
            }
            else if (_sprintEnergy < 100)
            {
                _sprintEnergy += _running ? gameSpeed : gameSpeed + gameSpeed;
                if (_sprintEnergy > 100) _sprintEnergy = 100;
            }
        }
        else if (Climbing)
        {
            _sprintEnergy = Math.Min(100, _sprintEnergy + gameSpeed);
        }

        if (_pushbackDecreaseDelay > 0) _pushbackDecreaseDelay -= gameSpeed;
        else if (_currentPushbackPower > 0) _currentPushbackPower = Math.Max(0, _currentPushbackPower - 10 * gameSpeed);

        if (_stunTimer > 0) _stunTimer -= gameSpeed;
        if (_cameraIgnoreMeTimer > 0 && OnGround) _cameraIgnoreMeTimer--;
        if (Jumping) AirbornTimer += gameSpeed;

        if (Staggering)
        {
            StaggerTimer -= gameSpeed;
            if (StaggerTimer <= 0)
            {
                StopStaggerCallback?.Invoke();
                Staggering = false;
                StaggerTimer = 0;
            }
        }

        if (Burned && _burnState > 0 && OnGround)
        {
            _burnState -= gameSpeed * 1.5;
            if (_burnState <= 0) _burnState = 0;
            else if (_burnState >= 90) _burnState = 90;
        }

        if (_inWorldFire > 0) _inWorldFire -= gameSpeed;

        if (!Knockdowned || _hp <= 0)
        {
            if (_decreaseKnockdownGradeTimer > 0)
            {
                _decreaseKnockdownGradeTimer -= gameSpeed;
                if (_decreaseKnockdownGradeTimer <= 0)
                {
                    _knockdownGrade--;
                    if (_knockdownGrade > 0) _decreaseKnockdownGradeTimer = 12;
                }
            }
        }
    }
}
