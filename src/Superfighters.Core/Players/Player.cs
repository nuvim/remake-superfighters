using Superfighters.Content.Models;
using Superfighters.Core.Combat;
using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>
/// 1:1 port of Code/Data/Players/Player.as (kinematics, collision, combat, weapons, damage).
/// Split into partial files: Player.cs, Player.Collision.cs, Player.Movement.cs, Player.Combat.cs.
/// </summary>
public sealed partial class Player
{
    public int PlayerNr { get; }
    public string Name { get; set; }
    public int CharacterIndex { get; set; }
    public string CharacterKey { get; }
    public bool IsBot { get; set; }
    public bool BotPaused { get; set; }
    public BotDifficultyPreset? BotDifficulty { get; set; }
    public bool Activated { get; set; } = true;
    public bool RemoveFromList { get; set; }
    public bool CanDespawn => State.IgnoreMe || State.Gone || (State.Hp <= 0 && _despawnTimer <= 0);
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int LastDamagerId { get; set; } = -1;

    public PlayerState State { get; }
    public PlayerAnimation Animation { get; }

    // Coordinates (AS3: _this_x, _this_y, _old_this_x, _old_this_y, scaleX)
    private double _thisX;
    private double _thisY;
    private double _oldThisX;
    private double _oldThisY;
    private int _scaleX = 1;

    public double PosX => _thisX;
    public double PosY => _thisY;
    public double PrevPosX => _oldThisX;
    public double PrevPosY => _oldThisY;
    public int Facing => _scaleX;
    public double MidPosX => _thisX;

    // AS3: Player.as:8435-8461
    public bool CanBeCatched =>
        !State.IsImmune &&
        !State.StuckToRocket &&
        !(State.Knockdowned && Animation.CurrentFrame < 10) &&
        !State.GrabbedPlayer &&
        !State.Gone &&
        !State.GrabbedByPlayer;

    // AS3: Player.as:8463-8485
    public bool CanBePunched =>
        !State.IsImmune &&
        !State.Gone &&
        !(State.KnockdownGrade >= 3 && State.Falling) &&
        !(State.Knockdowned && State.OnGround && Animation.CurrentFrame < 10) &&
        !State.GrabbedByPlayer;

    // AS3: Player.as:5767-5785
    public bool CanBeKnockedByFlyingPlayer =>
        !State.IgnoreMe &&
        !State.Gone &&
        !State.IsImmune &&
        !State.Falling &&
        (!State.Knockdowned || Animation.CurrentFrame >= 10);
    public double MidPosY
    {
        get
        {
            if (State.Diving) return _thisY;
            if (State.Knockdowned) return _thisY - 3;
            if (State.Kneeling || State.Falling) return _thisY - 6;
            return _thisY - 8;
        }
    }

    // Telemetry / Watchdog diagnostic flags reset each tick
    public bool TeleportedThisTick { get; internal set; }
    public bool BlockedHorizontallyThisTick { get; internal set; }
    public InputFrame CurrentInput { get; private set; }
    public InputButtons PrevButtons { get; private set; }

    // Laser sight points (SNIPER) and white aim square (_aim_mc, Player.as:6516-6528)
    public List<(double X, double Y)> LaserPoints { get; } = new();
    public bool LaserVisible { get; private set; }
    public bool AimSquareVisible { get; private set; }
    public double AimSquareX { get; private set; }
    public double AimSquareY { get; private set; }
    // Ground weapon body ID currently highlighted with Flash [ ] pickup reticle (Player.as:3530-3544)
    public int IndicationWeaponBodyId { get; private set; } = -1;

    // Internal AS3 movement / action fields
    private double _gameSpeed = 1.0;
    private double _bulletGameSpeed = 1.0;
    public double BulletGameSpeed => _bulletGameSpeed;
    public double GameSpeed => _gameSpeed;
    private int _slowmotionTimer;
    private double _slowmotionModifier = 1.0;
    private int _despawnTimer = 24 * 6;
    private bool _deathScreamDone;
    private double _smokeDelay;

    private bool _enableJumpDownLevel;
    private int _downDoubleTapTicks;
    private bool _performJumpDownLevel;
    private double _jumpDownPosYDisable;
    private double _lastBounceY;
    private B2Body? _standingOnObject;
    private B2Body? _staggerFragileObject;
    private bool _startAimAsap;
    private bool _cancelAimingAsap;
    private bool _afsUpdated;
    private bool _prevOnGround = true;
    private int _dropPickupCooldownTicks;
    private readonly List<Player> _meleeTargetsScratch = new(8);
    private readonly Dictionary<string, WeaponSocketCacheEntry> _weaponSocketCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly struct WeaponSocketCacheEntry
    {
        public double AnimWpnX { get; init; }
        public double AnimWpnY { get; init; }
        public WeaponSocketsDef? Sockets { get; init; }
    }

    private readonly GameSimulation _sim;
    private B2World World => _sim.World;
    private HitMask2D HitMask => _sim.HitMask;
    private RectDef MapArea => _sim.MapRuntime.Map.MapArea;
    private TickRng Rng => _sim.Rng;

    public Player(
        GameSimulation sim,
        int playerNr,
        string name,
        int characterIndex,
        int team,
        double spawnX,
        double spawnY,
        SpriteDatabase? spriteDb = null)
    {
        _sim = sim;
        PlayerNr = playerNr;
        Name = name;
        CharacterIndex = sim.Content.Characters.ContainsKey(characterIndex)
            ? characterIndex
            : Math.Clamp(characterIndex, 1, 255);
        CharacterDef? charDef = sim.Content.Characters.TryGetValue(CharacterIndex, out var foundChar)
            ? foundChar
            : sim.Content.Characters.Values.FirstOrDefault(c => c.Id == CharacterIndex);
        CharacterKey = charDef?.SpriteKey
            ?? CharacterIndex switch
            {
                1 => "player_johnny",
                2 => "player_boris",
                3 => "player_agent",
                4 => "player_billy",
                5 => "player_scott",
                6 => "player_funnyman",
                7 => "player_mac",
                8 => "player_jeff",
                _ => "player_johnny"
            };
        string animSpriteKey = charDef != null ? charDef.ResolveBaseSpriteKey(spriteDb) : CharacterKey;

        State = new PlayerState
        {
            CharNr = CharacterIndex,
            Team = team,
            StopStaggerCallback = StopStaggerFunc
        };
        Animation = new PlayerAnimation(State, spriteDb, animSpriteKey);

        if (sim.Content.Weapons.TryGetValue("FISTS", out var fistDef) ||
            sim.Content.Weapons.TryGetValue("FIST", out fistDef))
        {
            State.DefaultMeleeWeapon = new WeaponInstance(fistDef, 999);
        }

        SetCoordinates(spawnX, spawnY, resetPrev: true);
    }

    public bool IsKeyDown(InputButtons btn) => CurrentInput.IsDown(btn);
    private bool WasKeyJustPressed(InputButtons btn) => CurrentInput.IsDown(btn) && (PrevButtons & btn) == 0;
    private bool WasKeyJustReleased(InputButtons btn) => !CurrentInput.IsDown(btn) && (PrevButtons & btn) != 0;

    public void SetInput(InputFrame input)
    {
        PrevButtons = CurrentInput.Buttons;
        CurrentInput = input;
    }

    /// <summary>
    /// Exact teleport/reset matching AS3 Player.as:8371-8418 (oracle resets and Portal teleports).
    /// </summary>
    public void SetCoordinates(double x, double y, bool resetPrev = false, bool keepGrab = true, bool inverseX = false)
    {
        if (!keepGrab && State.GrabbedPlayer)
        {
            var victim = _sim.GetPlayer(State.GrabbedPlayerNr);
            if (victim == null || !victim.IsBot)
                DropGrabbedPlayer();
        }

        _thisX = x;
        _thisY = y;
        State.PortalDirectionX = 0;

        if (inverseX)
        {
            State.AirVelocityX *= -1;
            State.MovingDirectionInversed = State.MovingDirectionX != 0 ? State.MovingDirectionX : State.LastDirX;
            State.MovingDirectionX *= -1;
            State.LastDirX *= -1;
            if (!State.StuckToRocket)
            {
                _scaleX *= -1;
                if (State.GrabbedPlayer)
                {
                    _sim.GetPlayer(State.GrabbedPlayerNr)?.SetCoordinates(_thisX, _thisY, resetPrev: resetPrev, keepGrab: true, inverseX: true);
                }
            }
            else
            {
                var rocket = _sim.Projectiles.GetRocketById(State.RocketRideProjectileId);
                if (rocket != null)
                {
                    rocket.Angle = 180.0 - rocket.Angle;
                    State.RocketRideAngle = rocket.Angle;
                    State.RocketRideDirX = rocket.DirectionX;
                }
            }
        }

        if (State.StuckToRocket)
        {
            var rocket = _sim.Projectiles.GetRocketById(State.RocketRideProjectileId);
            if (rocket != null)
            {
                rocket.PosX = _thisX;
                rocket.PosY = _thisY;
            }
        }

        if (resetPrev)
        {
            _oldThisX = x;
            _oldThisY = y;
            TeleportedThisTick = true;
        }
    }

    /// <summary>
    /// Smoothly updates a grabbed victim's coordinates while preserving previous-tick position
    /// for 60 FPS interpolation (since MainUpdate returns early while GrabbedByPlayer is true).
    /// </summary>
    internal void SyncGrabbedCoordinates(double x, double y, bool snapPrev = false)
    {
        if (snapPrev)
        {
            _oldThisX = x;
            _oldThisY = y;
            TeleportedThisTick = true;
        }
        else
        {
            _oldThisX = _thisX;
            _oldThisY = _thisY;
        }
        _thisX = x;
        _thisY = y;
    }

    public void SetFacing(int dir)
    {
        if (dir == 0) return;
        _scaleX = dir > 0 ? 1 : -1;
        State.LastDirX = _scaleX;
    }

    public void ActivatePlayerSlowmotion(int ticks, double modifier = 2.0)
    {
        _slowmotionTimer = ticks;
        _slowmotionModifier = modifier;
    }

    // AS3: Player.as Revive(x, y) — used in Tutorial auto-revive
    public void Revive(double x, double y)
    {
        State.SetForceHp(100);
        State.IgnoreMe = false;
        State.Gone = false;
        State.Falling = false;
        State.Knockdowned = false;
        State.Staggering = false;
        State.Diving = false;
        State.Rolling = false;
        State.Climbing = false;
        State.TakingCover = false;
        State.Aiming = false;
        State.BurnState = 0;
        State.AirVelocityX = 0;
        State.AirVelocityY = 0;
        State.ImmunityTimer = 48;
        _despawnTimer = 24 * 6;
        _deathScreamDone = false;
        _cancelAimingAsap = false;
        _startAimAsap = false;
        RemoveFromList = false;
        SetCoordinates(x, y, resetPrev: true, keepGrab: false);
        Animation.ShowAnimation("IDLE", forceRestart: true);
    }

    public void Update(double worldGameSpeed)
    {
        TeleportedThisTick = false;
        BlockedHorizontallyThisTick = false;

        // AS3: Player.as:520-542
        if (_slowmotionTimer > 0)
        {
            _slowmotionTimer--;
            _gameSpeed = Math.Min(1.0, worldGameSpeed * _slowmotionModifier);
            _bulletGameSpeed = Math.Min(1.0, worldGameSpeed * _slowmotionModifier * 0.75);
        }
        else
        {
            _gameSpeed = worldGameSpeed;
            _bulletGameSpeed = worldGameSpeed < 1.0 ? worldGameSpeed * 0.5 : worldGameSpeed;
        }

        if (State.Hp <= 0)
        {
            if (_despawnTimer > 0) _despawnTimer--;
            if (!_deathScreamDone)
            {
                if (Rng.NextDouble() < 0.02)
                {
                    _sim.EmitSound("WILHELM", PosX, PosY);
                }
                _deathScreamDone = true;
            }
        }

        if (State.IgnoreMe)
        {
            State.UpdateCameraIgnoreTimer();
            return;
        }
        if (RemoveFromList) return;

        // Edge-triggered key events (AS3 InputKeyboard listeners)
        if (Activated)
        {
            ProcessInputEdgeEvents();
        }

        if (_gameSpeed != 0 && !State.Gone)
        {
            MainUpdate();
            State.Update(_gameSpeed);
        }

        Animation.ProgressAnimation(_gameSpeed);

        // Emit telemetry on ground state transition
        if (State.OnGround != _prevOnGround)
        {
            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "collision", State.OnGround ? "landed" : "left_ground",
                TelemetrySeverity.Info, PlayerNr, _thisX, _thisY,
                new Dictionary<string, object?>
                {
                    ["airVelX"] = Math.Round(State.AirVelocityX, 3),
                    ["airVelY"] = Math.Round(State.AirVelocityY, 3),
                    ["jumping"] = State.Jumping,
                    ["falling"] = State.Falling
                });
            _prevOnGround = State.OnGround;
        }
    }

    private void ProcessInputEdgeEvents()
    {
        if (_downDoubleTapTicks > 0)
        {
            _downDoubleTapTicks--;
            if (_downDoubleTapTicks <= 0)
                _enableJumpDownLevel = false;
        }
        if (_dropPickupCooldownTicks > 0) _dropPickupCooldownTicks--;

        if (WasKeyJustPressed(InputButtons.Up)) UpPressed();
        if (WasKeyJustPressed(InputButtons.Down)) DownPressed();
        if (WasKeyJustPressed(InputButtons.Jump)) Jump();
        if (WasKeyJustPressed(InputButtons.Kneel)) KneelPressed();
        if (WasKeyJustReleased(InputButtons.Kneel)) KneelReleased();
        if (WasKeyJustPressed(InputButtons.Melee)) MeleePressed();
        if (WasKeyJustPressed(InputButtons.AimHold)) AimHoldDown();
        if (WasKeyJustReleased(InputButtons.AimHold)) AimHoldUp();
        if (WasKeyJustPressed(InputButtons.Fire)) RangedDown();
        if (WasKeyJustReleased(InputButtons.Fire)) RangedUp();
        if (WasKeyJustPressed(InputButtons.Throw)) ThrowDown();
        if (WasKeyJustReleased(InputButtons.Throw)) ThrowUp();
        if (WasKeyJustPressed(InputButtons.Powerup)) UsePowerup();
        if (WasKeyJustPressed(InputButtons.Drop)) DropCurrentWeapon();
        if (WasKeyJustPressed(InputButtons.Pickup)) TryGrabWeapon();
        if (WasKeyJustPressed(InputButtons.DiveAction)) QuickDive();
    }

    private void MainUpdate()
    {
        // AS3: Player.as:3129-3151
        if (State.GrabbedByPlayer) return;

        if (State.StuckToRocket)
        {
            AddSmokeTrace(1);
            State.RocketRideTimer += _gameSpeed;
            var rocket = _sim.Projectiles.GetRocketById(State.RocketRideProjectileId);
            if (State.RocketRideTimer > 150)
            {
                if (rocket != null) rocket.DoExplode = true;
                return;
            }
            // AS3 Player.as:3142-3149 — steering adds directly to rocket.Angle (preserving random wobble!)
            if (IsKeyDown(InputButtons.Right))
            {
                State.RocketRideAngle += 20 * _gameSpeed;
                if (rocket != null) rocket.Angle += 20 * _gameSpeed;
            }
            if (IsKeyDown(InputButtons.Left))
            {
                State.RocketRideAngle -= 20 * _gameSpeed;
                if (rocket != null) rocket.Angle -= 20 * _gameSpeed;
            }
            return;
        }

        _oldThisX = _thisX;
        _oldThisY = _thisY;
        State.MovingDirectionX = 0;
        UpdateInversedDirection();

        if (State.TakingCover && !CanTakeCover(State.LastDirX))
        {
            State.TakingCover = false;
        }

        if (Activated && State.ControllAble)
        {
            if (_startAimAsap && (IsKeyDown(InputButtons.Fire) || IsKeyDown(InputButtons.AimHold)) && !State.Aiming && !State.Jumping)
            {
                _startAimAsap = false;
                if (IsKeyDown(InputButtons.AimHold) && !IsKeyDown(InputButtons.Fire))
                    AimHoldDown();
                else
                    RangedDown();
            }

            if (State.Aiming)
            {
                if (!State.AimTurningAroundDelay)
                {
                    if (IsKeyDown(InputButtons.Down)) AimDown();
                    else if (IsKeyDown(InputButtons.Up)) AimUp();
                    else AimIdle();

                    AimLaser();

                    if (PressingLeft()) AimLeft();
                    else if (PressingRight()) AimRight();
                }
                else
                {
                    LaserVisible = false;
                    AimSquareVisible = false;
                    if (IsKeyDown(InputButtons.Down)) AimDown();
                    else if (IsKeyDown(InputButtons.Up)) AimUp();
                    else AimIdle();
                }
            }
            else
            {
                LaserVisible = false;
                AimSquareVisible = false;

                if (!State.Sprinting && IsKeyDown(InputButtons.Sprint) && State.SprintEnergy > 10)
                {
                    State.Sprinting = true;
                }

                // Variable jump height push (AS3: Player.as:3216-3242)
                if (State.PlayerJumpPushActivated && State.Jumping && State.PlayerJumpPushEnabled)
                {
                    if (IsKeyDown(InputButtons.Jump))
                    {
                        State.JumpPushTimeLeft -= _gameSpeed;
                        if (State.JumpPushTimeLeft <= 0)
                        {
                            State.PlayerJumpPushEnabled = false;
                        }
                        else if (State.PlayerJumpPushLevelOut)
                        {
                            double ratio = State.JumpPushTimeLeft / State.PlayerJumpPushTime;
                            State.AirVelocityY += State.PlayerJumpPushPower * ratio * _gameSpeed;
                        }
                        else
                        {
                            State.AirVelocityY += State.PlayerJumpPushPower * _gameSpeed;
                        }
                    }
                    else
                    {
                        State.PlayerJumpPushEnabled = false;
                    }
                }

                // Ladder entry (AS3: Player.as:3243-3259)
                if (IsKeyDown(InputButtons.Up))
                {
                    if (HitMask.HitTestLadder(MidPosX, MidPosY))
                    {
                        State.Climbing = true;
                    }
                }
                else if (IsKeyDown(InputButtons.Down) && !State.OnGround)
                {
                    if (HitMask.HitTestLadder(MidPosX, MidPosY))
                    {
                        State.Climbing = true;
                    }
                }

                // Kneel / Dive / Roll (AS3: Player.as:3260-3298; allow Roll/Dive escape out of TakingCover)
                if (IsKeyDown(InputButtons.Kneel))
                {
                    if (State.OnGround)
                    {
                        if (!IsKeyDown(InputButtons.Left) && !IsKeyDown(InputButtons.Right))
                        {
                            if (!State.TakingCover && !State.DisableKneel) State.Kneeling = true;
                        }
                        else
                        {
                            if (State.TakingCover) State.TakingCover = false;
                            if (!CheckForceKneeling()) State.Kneeling = false;
                            if (State.Sprinting)
                            {
                                if (State.CanDive || State.ShortDiveAvailable) Dive();
                            }
                            else if (State.ShortDiveAvailable)
                            {
                                Dive();
                            }
                            else if (State.CanRoll)
                            {
                                Roll();
                            }
                        }
                    }
                }
                else if (!CheckForceKneeling())
                {
                    State.Kneeling = false;
                }

                // Horizontal movement (AS3: Player.as:3299-3313)
                if (!State.Climbing)
                {
                    if (PressingLeft(true)) MoveDirection(-1);
                    else if (PressingRight(true)) MoveDirection(1);
                    else if (State.WallJumping) MovePlayer(1, State.WallJumpSpeed);
                }
            }

            UpdateWeaponGrab();

            // Queued JumpKick (AS3: Player.as:3316-3327)
            if (State.QueueJumpKick && State.Jumping && !State.JumpKickPerformed && State.AirbornTimer >= 2.5 && !State.Climbing)
            {
                _sim.EmitSound("KICK_SWING", PosX, PosY);
                Kick(false, true);
                State.JumpKickPerformed = true;
            }
        }
        else
        {
            LaserVisible = false;
            AimSquareVisible = false;
            if (State.Staggering)
            {
                if (CanStagger())
                {
                    if (_staggerFragileObject != null)
                    {
                        _staggerFragileObject.ApplyImpulse(new B2Vec2(-State.LastDirX * 0.5, 0), B2Vec2.Zero);
                        (_staggerFragileObject.UserData?.Payload as BodyData)?.ForceDestruction();
                        _staggerFragileObject = null;
                    }
                    MovePlayer(State.LastDirX, State.LastDirX * State.StaggerSpeed);
                }
                else
                {
                    if (State.Hp <= 0) Fall(false);
                    State.Staggering = false;
                }
            }
            else if (State.Rolling)
            {
                MovePlayer(State.LastDirX, State.LastDirX * State.RollSpeed);
                UpdateWeaponGrab();
            }
            else if (!State.IsStunned && State.Punching)
            {
                if (!State.PunchHitPerformed)
                {
                    int nextFrame = Animation.NextFrame(_gameSpeed);
                    if (nextFrame < State.HitPunchComboFrame)
                    {
                        if (PressingLeft()) TurnLeft();
                        else if (PressingRight()) TurnRight();
                    }
                    else if (nextFrame == State.HitPunchComboFrame)
                    {
                        MeleeStrike();
                    }
                }
                else if (State.PunchComboNr == 3)
                {
                    MovePlayer(State.LastDirX, State.PunchGlideSpeed * State.LastDirX * (1.0 - Animation.Progress));
                }
            }
        }

        // Running flag reset (AS3: Player.as:3388-3391)
        if (!State.ControllAble || State.Aiming ||
            (!IsKeyDown(InputButtons.Left) && !IsKeyDown(InputButtons.Right)) ||
            (IsKeyDown(InputButtons.Left) && IsKeyDown(InputButtons.Right)))
        {
            State.Running = false;
        }

        UpdateObjectImpacts();
        UpdateStairBounce();

        if (!State.OnGround) UpdateAirMovement();
        else UpdateGroundMovement();

        if (Stuck())
        {
            _thisX = _oldThisX;
            _thisY = _oldThisY;
        }

        State.PortalSpeedX = _gameSpeed > 1e-6 ? Math.Abs(_thisX - _oldThisX) / _gameSpeed : 0;
        int moveDir = ConvertToDirection(_thisX - _oldThisX);
        if (moveDir != 0) State.PortalDirectionX = moveDir;

        ProgressAFS();
        _afsUpdated = false;

        // Molotov collision with player (AS3: Player.as:3421-3436)
        var molotovs = World.MolotovList;
        for (int i = molotovs.Count - 1; i >= 0; i--)
        {
            var mb = molotovs[i];
            if (mb.IsDestroyed) continue;
            if (mb.UserData?.Payload is BodyData mbd && (int)mbd.UserValues[0] != PlayerNr)
            {
                double mx = mb.GetPosition().X * B2Settings.PixelsPerMeter;
                double my = mb.GetPosition().Y * B2Settings.PixelsPerMeter;
                if (ContainsPoint(mx, my))
                {
                    mbd.ForceDestruction();
                }
            }
        }

        if (State.EmptyWeaponRecoilBack > 0) State.EmptyWeaponRecoilBack--;
        if (State.AddSmokeEffect) AddSmokeTrace(2);
    }

    // Pose-aware hitbox approximating Flash player_hitarea (SWF symbol 409) across KNOCKDOWN/DIVE/FALL/GRABBED/ROCKET_RIDE
    public bool ContainsPoint(double xPx, double yPx)
    {
        if (State.Knockdowned && Animation.CurrentFrame <= 8)
        {
            // Flat prone body lying on the ground during KNOCKDOWN frames 1-8
            return Math.Abs(xPx - _thisX) <= 9.0 &&
                   yPx <= _thisY + 1.0 &&
                   yPx >= _thisY - 6.0;
        }

        if (State.Diving || State.Falling || State.GrabbedByPlayer || State.StuckToRocket)
        {
            double rotDeg = State.GrabbedByPlayer ? Animation.GrabRotation : Animation.HelpRotation;
            double rad = -rotDeg * (Math.PI / 180.0);
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double cx = MidPosX;
            double cy = MidPosY;
            double dx = xPx - cx;
            double dy = yPx - cy;
            double lx = dx * cos - dy * sin;
            double ly = dx * sin + dy * cos;
            if (State.Diving || State.StuckToRocket)
                return Math.Abs(lx) <= 8.5 && Math.Abs(ly) <= 4.5;
            return Math.Abs(lx) <= 6.5 && Math.Abs(ly) <= 7.5;
        }

        return Math.Abs(xPx - _thisX) <= State.PlayerEdgeDistance + 2.0 &&
               yPx <= _thisY + 1.0 &&
               yPx >= _thisY - State.PlayerHeight - 1.0;
    }

    public bool IntersectsPlayer(Player other)
    {
        double hw1 = State.PlayerEdgeDistance + 2;
        double hw2 = other.State.PlayerEdgeDistance + 2;
        if (Math.Abs(_thisX - other._thisX) > hw1 + hw2) return false;
        double top1 = _thisY - State.PlayerHeight;
        double top2 = other._thisY - other.State.PlayerHeight;
        return _thisY >= top2 && other._thisY >= top1;
    }

    private void AddSmokeTrace(double delay = 0)
    {
        _smokeDelay -= _gameSpeed;
        if (_smokeDelay <= 0 || delay == 0)
        {
            double ox = Rng.NextDouble() * 10 - 5;
            double oy = Rng.NextDouble() * 14 - 8;
            _sim.EmitParticle("SMOKE_TRACE_EFFECT", MidPosX + ox * 0.7, MidPosY + oy * 0.7, 0, -0.4);
            _smokeDelay = delay;
        }
    }

    public void IgnorePlayer()
    {
        State.IgnoreMe = true;
        State.Hp = 0;
        State.Falling = false;
        State.Jumping = false;
        State.Climbing = false;
        DropGrabbedPlayer();
    }

    /// <summary>
    /// Exact 1:1 port of Hazardous acid pit elimination (Maps.as:1750-1762 + Player.as:7835-7860):
    /// drops any grabbed victim, triggers last-man slowmo, plays GIB sound, and marks IgnoreMe.
    /// </summary>
    public void KillByHazard(string hazardKind, string soundName)
    {
        if (State.IgnoreMe || State.Gone) return;
        bool wasAlive = State.Hp > 0;
        double sx = MidPosX;
        double sy = MidPosY;
        if (wasAlive && _sim.CanActivateDeathSlowmo(PlayerNr))
        {
            _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 48, 24, 0.2));
        }
        IgnorePlayer();
        if (!string.IsNullOrWhiteSpace(soundName))
            _sim.EmitSound(soundName, sx, sy);
        if (wasAlive)
            OnKilled(LastDamagerId, string.IsNullOrWhiteSpace(hazardKind) ? "HAZARD" : hazardKind);
    }

    // AS3: Player.as:7807-7833 + MapPremadeItems.as:1166-1261 — spawns 5 Box2D CHAR_GIB_01..05 bodies with blood trails
    public void GibPlayer()
    {
        if (State.Gone) return;
        if (_sim.CanActivateDeathSlowmo(PlayerNr))
        {
            _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 48, 24, 0.2));
        }
        _sim.EmitSound("GIB", MidPosX, MidPosY);
        _sim.EmitEffect("GIB", MidPosX, MidPosY);

        for (int g = 1; g <= 5; g++)
        {
            string gibType = $"CHAR_GIB_0{g}";
            double vx = State.AirVelocityX + Rng.Range(-3.0, 3.0);
            double vy = State.AirVelocityY - 1.0 + Rng.Range(-2.5, 1.0);
            double angVel = Rng.Range(-15.0, 15.0);
            var gib = _sim.MapRuntime.SpawnPremadeObject(
                gibType,
                MidPosX / B2Settings.PixelsPerMeter,
                MidPosY / B2Settings.PixelsPerMeter,
                angle: Rng.Range(0, Math.PI * 2),
                angularVelocity: angVel,
                isFixedLamp: false,
                initialVelocity: new B2Vec2(vx, vy));
            if (gib?.UserData?.Payload is BodyData gbd)
            {
                gbd.IsDebris = true;
                gbd.UserValues[0] = 40.0; // blood trail ticks
                gbd.UserValues[1] = gib.GetPosition().X;
                gbd.UserValues[2] = gib.GetPosition().Y;
                double fadeElapsed = 0;
                gbd.UpdateFunction = (b, gs) =>
                {
                    if (gbd.UserValues[0] > 0)
                    {
                        gbd.UserValues[0] -= gs;
                        if (!b.IsSleeping())
                        {
                            if (!gbd.ThroughPortal)
                            {
                                double ddx = b.GetPosition().X - gbd.UserValues[1];
                                double ddy = b.GetPosition().Y - gbd.UserValues[2];
                                double d = Math.Sqrt(ddx * ddx + ddy * ddy);
                                if (d >= 0.2)
                                {
                                    _sim.EmitParticle("BLOOD_GIB_TRACE",
                                        b.GetPosition().X * B2Settings.PixelsPerMeter,
                                        b.GetPosition().Y * B2Settings.PixelsPerMeter);
                                    gbd.UserValues[1] = b.GetPosition().X;
                                    gbd.UserValues[2] = b.GetPosition().Y;
                                }
                            }
                            else
                            {
                                gbd.UserValues[1] = b.GetPosition().X;
                                gbd.UserValues[2] = b.GetPosition().Y;
                                gbd.ThroughPortal = false;
                            }
                        }
                    }
                    else
                    {
                        fadeElapsed += gs;
                        if (fadeElapsed >= 240.0)
                        {
                            gbd.VisualAlpha = Math.Clamp(1.0 - (fadeElapsed - 240.0) / 50.0, 0.0, 1.0);
                            if (fadeElapsed >= 290.0) _sim.QueueBodyDestruction(b);
                        }
                    }
                };
            }
        }

        State.Gone = true;
        State.BurnState = 0;
        IgnorePlayer();
    }

    // Combat methods implemented in Player.Combat.cs (Phase 4)
    partial void MeleePressed();
    partial void MeleeStrike();
    partial void Kick(bool fromStanding, bool isJumpKick);
    partial void RangedDown();
    partial void RangedUp();
    partial void AimHoldDown();
    partial void AimHoldUp();
    partial void QuickDive();
    partial void ThrowDown();
    partial void ThrowUp();
    partial void DropThrowable();
    partial void ProgressAFS();
    partial void AimLaser();
    partial void UsePowerup();
    partial void DropCurrentWeapon();
    partial void Disarm();
    partial void CheckAimDrop(bool force);
    partial void AbortAiming(bool force);
    partial void UpdateWeaponGrab();
    partial void TryGrabWeapon();
    partial void CheckDeathBounce();
}
