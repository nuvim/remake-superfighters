using Superfighters.Content.Models;

namespace Superfighters.Core.Players;

/// <summary>
/// 1:1 port of Code/Data/Players/PlayerAnimation.as (645 lines).
/// Drives label selection, frame progression, rotation for DIVE/FALL, and AnimationDone() state resets.
/// Queries exact per-label frame counts from SpriteDatabase.
/// </summary>
public sealed class PlayerAnimation
{
    private readonly PlayerState _state;
    private readonly SpriteDatabase? _spriteDb;
    private readonly string _charKey;

    private double _currentFrame = 1;
    private bool _loopAnimation;
    private bool _animationDone;
    private bool _helpAnimation;
    private bool _aimAnimation;
    private bool _disableSlowmotionModifier;
    private bool _isRocketRide;
    private string _currentAnimation = "IDLE";

    private double _rotateSpeed;
    private double _rotateIncrease;
    private double _helpRotation;
    private double _grabRotation;
    private bool _grabbedPlayerUpdated;
    private int _frozenGrabFrame = 1;
    private int _delayFrame = -1;
    private double _delayTimer;
    private double _nextBlinkTimer;
    private double _blinkDurationTimer = 1;

    public string CurrentAnimation => _currentAnimation;
    public int CurrentFrame => _grabbedPlayerUpdated ? _frozenGrabFrame : Math.Max(1, (int)Math.Floor(_currentFrame));
    public int LastFrame => GetTotalFrames(_currentAnimation);
    public double Progress => LastFrame > 0 ? (double)CurrentFrame / LastFrame : 1.0;
    public double HelpRotation => _helpAnimation ? _helpRotation : 0.0;
    public double GrabRotation { get => _grabRotation; set => _grabRotation = value; }
    public double WeaponAimRotation => _aimAnimation ? _state.CurrentAimPitch : 0.0;
    public int WeaponFrameNr { get; private set; } = 1;
    public double Alpha { get; private set; } = 1.0;
    public bool IsAimAnimation => _aimAnimation;

    public PlayerAnimation(PlayerState state, SpriteDatabase? spriteDb, string charKey = "character_1")
    {
        _state = state;
        _spriteDb = spriteDb;
        _charKey = charKey;
    }

    public int NextFrame(double gameSpeed) => (int)Math.Floor(_currentFrame + gameSpeed);

    public void DelayAnimation(int frame, double ticks)
    {
        _delayFrame = frame;
        _delayTimer = ticks;
    }

    public void ShowAnimation(string name, bool forceRestart = false)
    {
        string upper = string.IsNullOrWhiteSpace(name) ? "IDLE" : name.ToUpperInvariant();
        if (_currentAnimation == upper && !forceRestart) return;

        _currentAnimation = upper;
        _currentFrame = 0;
        _aimAnimation = false;
        _animationDone = false;
        _loopAnimation = false;
        _helpAnimation = false;
        _disableSlowmotionModifier = false;
        _isRocketRide = false;
        _helpRotation = 0;
        _grabbedPlayerUpdated = false;
        _frozenGrabFrame = 1;

        switch (upper)
        {
            case "ROCKET_RIDE_L":
            case "ROCKET_RIDE_R":
                _isRocketRide = true;
                _loopAnimation = true;
                break;
            case "AIM_TURN":
                _disableSlowmotionModifier = true;
                break;
            case "CLIMB":
            case "IDLE":
            case "STAGGER":
            case "SPRINT":
            case "GRABBED":
            case "RUN":
                _loopAnimation = true;
                break;
            case "DIVE":
                _helpAnimation = true;
                _loopAnimation = true;
                _rotateSpeed = 1.5;
                _rotateIncrease = 0;
                // Verified across 11 live Flash dives (logs/flash_capture_20261201_155432.jsonl):
                // HELPMC inside DIVE starts tilted upward at -14.31 deg so frame 1 renders at -12.81 deg (+1.5/tick).
                _helpRotation = -14.31;
                break;
            case "FALL_B":
                _helpAnimation = true;
                _loopAnimation = true;
                _rotateSpeed = -10;
                _rotateIncrease = -2;
                break;
            case "FALL_F":
                _helpAnimation = true;
                _loopAnimation = true;
                _rotateSpeed = 10;
                _rotateIncrease = 2;
                break;
            default:
                if (upper.StartsWith("AIM", StringComparison.Ordinal))
                {
                    _aimAnimation = true;
                    _loopAnimation = true;
                }
                if (upper.StartsWith("START", StringComparison.Ordinal))
                {
                    _disableSlowmotionModifier = true;
                }
                break;
        }
    }

    public void ProgressAnimation(double gameSpeed)
    {
        UpdateAnimationSelection();

        if (_animationDone)
        {
            AnimationDone();
            return;
        }

        if (_delayFrame == CurrentFrame && _delayTimer > 0)
        {
            _delayTimer -= gameSpeed;
            if (_delayTimer <= 0) _delayFrame = -1;
            return;
        }

        if (_currentFrame == 0)
        {
            _currentFrame = 1;
            if (_helpAnimation)
            {
                _helpRotation += _rotateSpeed * gameSpeed;
                if (Math.Abs(_rotateSpeed) < 36)
                {
                    _rotateSpeed += _rotateIncrease * gameSpeed;
                }
            }
            return;
        }

        if (_isRocketRide)
        {
            _state.LastDirX = 1;
            _helpRotation = _state.RocketRideAngle;
            _currentFrame += 1;
        }
        else if (_helpAnimation)
        {
            _currentFrame += 1;
        }
        else if (_aimAnimation)
        {
            if (_state.AFSInProgress && _state.CurrentRangeWeapon != null)
            {
                var seq = _state.CurrentRangeWeapon.Properties.FireSequence;
                int idx = Math.Clamp(_state.LastFireFrame - 1, 0, Math.Max(0, seq.Count - 1));
                WeaponFrameNr = seq.Count > 0 ? seq[idx].FrameNr : 1;
            }
            else
            {
                WeaponFrameNr = 1;
            }
            return;
        }
        else if (_currentAnimation == "CLIMB" && !_state.ClimbingAround)
        {
            return;
        }
        else if (_currentFrame >= 4 && _currentAnimation == "KNOCKDOWN" && (_state.CantRise || _state.Hp <= 0))
        {
            _currentFrame = 4;
        }
        else if (!_disableSlowmotionModifier)
        {
            if (_currentAnimation == "KNOCKDOWN")
            {
                bool wasBeforeNine = _currentFrame < 9;
                _currentFrame += gameSpeed * _state.KnockdownRiseSpeed;
                if (wasBeforeNine && _currentFrame >= 9)
                {
                    _state.ImmunityTimer = PlayerState.KnockdownImmunityTime;
                }
            }
            else
            {
                _currentFrame += gameSpeed;
            }
        }
        else
        {
            _currentFrame += 1;
        }

        if (_helpAnimation)
        {
            _helpRotation += _rotateSpeed * gameSpeed;
            if (Math.Abs(_rotateSpeed) < 36)
            {
                _rotateSpeed += _rotateIncrease * gameSpeed;
            }
            // AS3 PlayerAnimation.as:509-555: freeze DIVE limb frame when holding a grabbed player
            if (_currentAnimation == "DIVE" && _state.GrabbedPlayer && !_grabbedPlayerUpdated)
            {
                _frozenGrabFrame = 1;
                _grabbedPlayerUpdated = true;
            }
        }

        int frameInt = (int)Math.Floor(_currentFrame);
        int totalFrames = GetTotalFrames(_currentAnimation);
        if (frameInt > totalFrames)
        {
            AnimationDone();
            if (_loopAnimation)
            {
                _currentFrame = 1;
            }
            else
            {
                _animationDone = true;
                _currentFrame = totalFrames;
            }
        }
    }

    private void UpdateAnimationSelection()
    {
        if (_state.IsImmune)
        {
            _nextBlinkTimer--;
            if (_nextBlinkTimer <= 0)
            {
                Alpha = 0.2;
                _blinkDurationTimer--;
                if (_blinkDurationTimer <= 0)
                {
                    _blinkDurationTimer = 1;
                    _nextBlinkTimer = 3;
                }
            }
            else
            {
                Alpha = 1.0;
            }
        }
        else
        {
            Alpha = 1.0;
            _nextBlinkTimer = 0;
            _blinkDurationTimer = 1;
        }

        if (_state.IgnoreMe) ShowAnimation("EMPTY");
        else if (_state.StuckToRocket) ShowAnimation(_state.RocketRideDirX > 0 ? "ROCKET_RIDE_R" : "ROCKET_RIDE_L");
        else if (_state.DeathKneel) ShowAnimation("DEATH_KNEEL");
        else if (_state.GrabbedByPlayer) ShowAnimation("GRABBED");
        else if (_state.Staggering) ShowAnimation("STAGGER");
        else if (_state.Climbing) ShowAnimation(_state.ClimbingDirection == 1 ? "SLIDE" : "CLIMB");
        else if (_state.Knockdowned) ShowAnimation("KNOCKDOWN");
        else if (_state.Falling) ShowAnimation(FallingForward() ? "FALL_F" : "FALL_B");
        else if (_state.IsStunned) ShowAnimation("STUN_0" + _state.StunAnimation);
        else if (_state.Aiming)
        {
            if (_state.AimMode == 0 && _state.CurrentRangeWeapon != null)
            {
                string animType = _state.CurrentRangeWeapon.Properties.AnimType;
                ShowAnimation(_state.AimTurningAround ? "START_" + animType : "AIM_" + animType);
            }
            else if (_state.AimMode == 1 && _state.CurrentThrowableWeapon != null)
            {
                string animType = _state.CurrentThrowableWeapon.Properties.AnimType;
                ShowAnimation(_state.AimTurningAround ? "AIM_TURN" : "AIM_" + animType);
            }
        }
        else if (_state.Throwing) ShowAnimation("THROW");
        else if (_state.Diving) ShowAnimation("DIVE");
        else if (_state.Jumping) ShowAnimation(_state.JumpKickPerformed ? "JUMPKICK" : "JUMP");
        else if (_state.Rolling) ShowAnimation("ROLL", _animationDone);
        else if (_state.Kicking) ShowAnimation("KICK");
        else if (_state.Punching) ShowAnimation(_state.MeleeAnimation + "_0" + _state.PunchComboNr);
        else if (_state.Kneeling) ShowAnimation("KNEEL");
        else if (_state.TakingCover) ShowAnimation("COVER");
        else if (_state.MovingDirectionX == 0) ShowAnimation("IDLE");
        else if (_state.Sprinting) ShowAnimation("SPRINT");
        else ShowAnimation("RUN");
    }

    private bool FallingForward()
    {
        return (_state.LastDirX == 1 && _state.AirVelocityX >= 0) || (_state.LastDirX == -1 && _state.AirVelocityX < 0);
    }

    private void AnimationDone()
    {
        if (_state.Knockdowned) _state.Knockdowned = false;
        if (_state.Rolling) _state.Rolling = false;
        if (_state.Kicking) _state.Kicking = false;
        if (_state.Throwing) _state.Throwing = false;
        if (_state.Punching) _state.Punching = false;
        if (_state.AimTurningAround) _state.AimTurningAround = false;
        if (_state.DeathKneel)
        {
            _state.Falling = true;
            _state.AirVelocityX = _state.LastDirX * 1.7;
            _state.AirVelocityY = -1.5;
        }
    }

    private int GetTotalFrames(string label)
    {
        if (_spriteDb != null &&
            _spriteDb.Characters.TryGetValue(_charKey, out var charEntry) &&
            charEntry.Labels.TryGetValue(label, out var labelEntry) &&
            labelEntry.ChildId.HasValue &&
            _spriteDb.SubSprites.TryGetValue(labelEntry.ChildId.Value.ToString(), out var sub) &&
            sub.FrameCount > 0)
        {
            return sub.FrameCount;
        }

        // Exact fallback frame counts from superfighters.swf if SpriteDatabase not attached
        return label switch
        {
            "ROLL" => 8,
            "KNOCKDOWN" => 15,
            "KICK" => 8,
            "THROW" => 7,
            "PUNCH_01" or "SWORD_01" or "AXE_01" or "MACHETE_01" => 7,
            "PUNCH_02" or "SWORD_02" or "AXE_02" or "MACHETE_02" => 8,
            "PUNCH_03" or "SWORD_03" or "AXE_03" or "MACHETE_03" => 10,
            "AIM_TURN" => 3,
            "DEATH_KNEEL" => 12,
            _ when label.StartsWith("START_", StringComparison.Ordinal) => 4,
            "RUN" => 8,
            "SPRINT" => 6,
            "JUMP" => 5,
            "IDLE" => 4,
            _ => 6
        };
    }
}
