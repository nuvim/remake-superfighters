using Superfighters.Core.Simulation;
using Superfighters.Core.Stage;
using Superfighters.Core.Telemetry;
using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Players;

/// <summary>
/// 1:1 port of Player movement, jumping, stairs, ladders, clouds, diving, rolling,
/// dynamic object riding, and object impacts from Code/Data/Players/Player.as.
/// </summary>
public sealed partial class Player
{
    private void UpdateInversedDirection()
    {
        if (State.MovingDirectionInversed != 0)
        {
            if (!IsKeyDown(InputButtons.Right) && State.MovingDirectionInversed == 1) State.MovingDirectionInversed = 0;
            if (!IsKeyDown(InputButtons.Left) && State.MovingDirectionInversed == -1) State.MovingDirectionInversed = 0;
        }
    }

    private bool PressingLeft(bool exclusive = false)
    {
        if (State.MovingDirectionInversed != 0)
        {
            if (State.MovingDirectionInversed == -1) return false;
            return IsKeyDown(InputButtons.Right);
        }
        return IsKeyDown(InputButtons.Left) && (!IsKeyDown(InputButtons.Right) || !exclusive);
    }

    private bool PressingRight(bool exclusive = false)
    {
        if (State.MovingDirectionInversed != 0)
        {
            if (State.MovingDirectionInversed == 1) return false;
            return IsKeyDown(InputButtons.Left);
        }
        return IsKeyDown(InputButtons.Right) && (!IsKeyDown(InputButtons.Left) || !exclusive);
    }

    private void TurnLeft()
    {
        if (State.LastDirX == 1)
        {
            _scaleX = -1;
            State.LastDirX = -1;
        }
    }

    private void TurnRight()
    {
        if (State.LastDirX == -1)
        {
            _scaleX = 1;
            State.LastDirX = 1;
        }
    }

    private void AimLeft()
    {
        if (State.LastDirX == 1)
        {
            State.FastTrigger = false;
            LaserVisible = false;
            AimSquareVisible = false;
            CancelAFS();
            State.AimTurningAround = true;
            _scaleX = -1;
            State.LastDirX = -1;
            State.CurrentAimPitch = 0;
            State.CurrentChangePitchSpeed = 0;
        }
    }

    private void AimRight()
    {
        if (State.LastDirX == -1)
        {
            State.FastTrigger = false;
            LaserVisible = false;
            AimSquareVisible = false;
            CancelAFS();
            State.AimTurningAround = true;
            _scaleX = 1;
            State.LastDirX = 1;
            State.CurrentAimPitch = 0;
            State.CurrentChangePitchSpeed = 0;
        }
    }

    private void CancelAFS()
    {
        State.CancelAFS();
        _cancelAimingAsap = false;
    }

    private void UpPressed()
    {
        if (State.ControllAble && State.Aiming && !State.AimTurningAroundDelay)
            AimUp(0.5);
    }

    private void DownPressed()
    {
        if (State.ControllAble && State.Aiming && !State.AimTurningAroundDelay)
            AimDown(0.5);
    }

    private void AimUp(double kick = 0)
    {
        if (State.CurrentAimPitch > -State.UpperAimPitch)
        {
            if (kick != 0) State.CurrentChangePitchSpeed = -kick;
            if (State.CurrentChangePitchSpeed > 0) State.CurrentChangePitchSpeed = 0;
            State.CurrentAimPitch += State.CurrentChangePitchSpeed * _gameSpeed;
            State.CurrentChangePitchSpeed -= 2;
            if (State.CurrentAimPitch < -State.UpperAimPitch) State.CurrentAimPitch = -State.UpperAimPitch;
        }
    }

    private void AimDown(double kick = 0)
    {
        if (State.CurrentAimPitch < State.LowerAimPitch)
        {
            if (kick != 0) State.CurrentChangePitchSpeed = kick;
            if (State.CurrentChangePitchSpeed < 0) State.CurrentChangePitchSpeed = 0;
            State.CurrentAimPitch += State.CurrentChangePitchSpeed * _gameSpeed;
            State.CurrentChangePitchSpeed += 2;
            if (State.CurrentAimPitch > State.LowerAimPitch) State.CurrentAimPitch = State.LowerAimPitch;
        }
    }

    private void AimIdle() => State.ResetChangePitchSpeed();

    // AS3: Player.as:3553-3579 (double-tap Down/Kneel drops through CLOUD platforms)
    private void KneelPressed()
    {
        if (!State.Jumping)
        {
            if (_enableJumpDownLevel)
            {
                _enableJumpDownLevel = false;
                _downDoubleTapTicks = 0;
                AbortAiming(false);
                _jumpDownPosYDisable = _thisY + 10;
                _performJumpDownLevel = true;
                State.AirVelocityX = 0;
                State.AirVelocityY = 0;
                State.Jumping = true;
            }
            else
            {
                if (!State.ControllAble || State.Aiming) return;
                _downDoubleTapTicks = 6; // 250ms at 24 Hz
                _enableJumpDownLevel = true;
            }
        }
    }

    private void KneelReleased() => State.DisableKneel = false;

    private void StopStaggerFunc()
    {
        if (State.Hp <= 0)
        {
            Fall(false);
            return;
        }
        var stair = HitMask.GetStairBodyAt(_thisX, _thisY + 2) ?? HitMask.GetStairBodyAt(_thisX, _thisY + 4);
        if (stair?.UserData != null && CanBounceAtDirection(ConvertToDirection(stair.UserData.TiltValue)))
        {
            Fall(false);
            State.StairBounce = true;
            State.StairVelocityY = Math.Clamp(State.StairVelocityY, -4, -1);
            State.StairVelocityX = stair.UserData.TiltValue;
        }
    }

    // AS3: Player.as:3812-3854
    private void MoveDirection(int dir)
    {
        if (State.TakingCover)
        {
            if (State.LastDirX == dir && !State.Sprinting)
            {
                State.Running = false;
                return;
            }
            State.TakingCover = false;
        }

        if (!State.Running && State.OnGround && CanTakeCover(dir))
        {
            State.TakingCover = true;
            double cx = _thisX + dir * State.PlayerEdgeDistance + dir * 4;
            var dyn = GetDynamicBodyAt(cx, MidPosY, false);
            if (dyn?.UserData != null)
            {
                State.Box2DCover = dyn;
                State.CoverObjectId = dyn.UserData.IdNumber;
            }
            else
            {
                var st = GetStaticCoverAt(cx, MidPosY);
                if (st?.UserData != null)
                {
                    State.Box2DCover = null;
                    State.CoverObjectId = st.UserData.IdNumber;
                }
            }
        }

        State.Running = true;
        if (State.WallJumping)
        {
            MovePlayer(dir, State.WallJumpSpeed * dir + State.LastDirX);
        }
        else
        {
            MovePlayer(dir, State.RunSpeed * dir);
        }
    }

    // AS3: Player.as:3856-3881
    private bool CanTakeCover(int dir)
    {
        double offset = dir * State.PlayerEdgeDistance + dir * 4;
        if (HitMask.HitTestWorld(_thisX + offset, MidPosY, World))
        {
            if (!State.TakingCover && HitMask.GetStairBodyAt(_thisX + offset, MidPosY) != null)
                return false;

            for (int dy = 0; dy <= 12; dy += 4)
            {
                if (!HitMask.HitTestWorld(_thisX + offset, _thisY - 22 + dy, World))
                    return true;
            }
        }
        return false;
    }

    // AS3: Player.as:3883-3932
    private void MovePlayer(int dir, double speed)
    {
        if (!State.Staggering)
        {
            if (!State.WallJumping && State.Jumping)
            {
                State.MovingDirectionX = dir;
            }
            else if (!State.WallJumping)
            {
                _scaleX = dir;
                State.LastDirX = _scaleX;
                State.MovingDirectionX = State.LastDirX;
            }
            else
            {
                State.LastDirX = _scaleX;
                State.MovingDirectionX = State.LastDirX;
            }
        }
        else
        {
            State.MovingDirectionX = -State.LastDirX;
        }

        if (State.Kneeling && !State.Rolling)
        {
            if (State.CanRoll) Roll();
            return;
        }

        int steps = (int)Math.Abs(speed * 10);
        double stepX = State.MovingDirectionX * 0.1;
        for (int i = 1; i <= steps; i++)
        {
            if (WalkCollision(State.MovingDirectionX, State.Jumping))
                return;

            _thisX += stepX * _gameSpeed;
            if (State.OnGround)
            {
                UpdateSimpleGroundMovement(false);
            }
        }
    }

    // AS3: Player.as:4497-4549
    private void UpdateGroundMovement()
    {
        if (CollisionFeetBothSides())
        {
            if (CollisionFeetMid())
            {
                _thisY -= 0.1;
            }
        }

        UpdateSides();

        if (!State.Knockdowned && !State.Falling)
        {
            if (CheckForceKnockdown())
            {
                Fall();
                State.Falling = false;
                State.Knockdowned = true;
                State.CantRise = true;
                Animation.ShowAnimation("knockdown", true);
                if (CheckGibPlayer()) return;
            }
            else if (CheckForceKneeling())
            {
                State.Kneeling = true;
            }
        }
        else if (State.CantRise)
        {
            if (!CheckForceKnockdown()) State.CantRise = false;
            else if (CheckGibPlayer()) return;
        }
        else if (CheckForceKnockdown())
        {
            State.CantRise = true;
            if (CheckGibPlayer()) return;
        }

        UpdateSimpleGroundMovement(true);
    }

    // AS3: Player.as:4551-4626
    private void UpdateSimpleGroundMovement(bool updateDynamic)
    {
        if (CollisionFeetMid(0, 1))
        {
            if (CollisionFeetMid(-1, 1))
            {
                double startY = _thisY;
                int maxStepUp = updateDynamic ? 100 : 12;
                int count = 0;
                while (CollisionFeetMid(-1, 1) && !WorldCollisionHead() && count < maxStepUp)
                {
                    _thisY -= 0.1;
                    count++;
                }
                if (!updateDynamic && count >= maxStepUp)
                {
                    // Guard against Spider-Man vertical wall climb when feet-side clips a sheer wall during a 0.1px step
                    _thisY = startY;
                }
                else if (count > 0)
                {
                    _thisY += 0.1;
                }
            }
            if (updateDynamic) UpdateDynamicMovement();
        }
        else if (CanLandInMid())
        {
            if (State.OnGround)
            {
                int guard = 0;
                while (!CollisionFeetMid() && guard < 100)
                {
                    _thisY += 0.1;
                    guard++;
                }
                if (updateDynamic) UpdateDynamicMovement();
            }
        }
        else if (CollisionFeetSides())
        {
            if (updateDynamic) UpdateDynamicMovement();
            if (!CollisionFeetSides())
            {
                if (State.Staggering) Fall(false);
                else State.Jumping = true;
            }
        }
        else
        {
            CheckAimDrop(false);
            if (State.Staggering)
            {
                Fall(false);
            }
            else
            {
                if (_standingOnObject?.UserData?.Payload is BodyData bd && bd.IsElevator)
                {
                    UpdateDynamicMovement();
                    return;
                }
                State.Jumping = true;
            }
        }
    }

    // AS3: Player.as:4628-4979
    private void UpdateAirMovement()
    {
        if (State.AirVelocityY == 0) State.AirVelocityY = 0.1;
        if (_thisY > _jumpDownPosYDisable) _performJumpDownLevel = false;

        if (State.Climbing)
        {
            if (IsKeyDown(InputButtons.Down) && !IsKeyDown(InputButtons.Up))
            {
                State.AirVelocityY = State.SlideSpeed;
                State.AirVelocityX = 0;
                State.CurrentLadder ??= HitMask.GetLadderBodyAt(MidPosX, MidPosY);
                if (State.CurrentLadder != null)
                {
                    State.DisableKneel = true;
                    _thisX = State.CurrentLadder.GetPosition().X * B2Settings.PixelsPerMeter;
                }
                LadderSliding();
            }
            else
            {
                State.AirVelocityY = IsKeyDown(InputButtons.Up) ? -State.ClimbSpeed : 0;
                if (PressingLeft())
                {
                    State.AirVelocityX = -State.ClimbSpeed;
                    _scaleX = -1;
                    State.LastDirX = -1;
                }
                else if (PressingRight())
                {
                    State.AirVelocityX = State.ClimbSpeed;
                    _scaleX = 1;
                    State.LastDirX = 1;
                }
                else
                {
                    State.AirVelocityX = 0;
                }
            }
        }
        else if (!State.Knockdowned && State.Hp <= 0)
        {
            Fall(false);
        }

        double subSteps = Math.Ceiling(State.TotalAirVelocity);
        if (subSteps <= 1) subSteps = 1;

        double velY = State.AirVelocityY * _gameSpeed;
        double velX = State.AirVelocityX * _gameSpeed;

        if (State.ControllAble)
        {
            if (PressingLeft()) TurnLeft();
            else if (PressingRight()) TurnRight();
        }

        for (int step = 1; step <= subSteps; step++)
        {
            double prevX = _thisX;
            double prevY = _thisY;
            _thisX += velX / subSteps;
            _thisY += velY / subSteps;

            if (PlayerOutsideLevel())
            {
                IgnorePlayer();
                return;
            }

            if (State.Climbing)
            {
                if (!HitMask.HitTestLadder(MidPosX, MidPosY))
                {
                    if (velY < 0)
                    {
                        _thisY = prevY;
                        if (!HitMask.HitTestLadder(MidPosX, MidPosY))
                        {
                            State.Climbing = false;
                            State.AirVelocityX = 0;
                        }
                        else
                        {
                            State.AirVelocityY = 0;
                        }
                    }
                    else
                    {
                        State.Climbing = false;
                        State.AirVelocityX = 0;
                    }
                }
            }

            if (State.Falling)
            {
                if (CollisionSide(velX))
                {
                    int dirX = ConvertToDirection(State.AirVelocityX);
                    var body = GetDynamicBodyAt(MidPosX + (State.PlayerEdgeDistance + 2) * dirX, MidPosY, false);
                    if (body?.UserData?.Payload is BodyData bd)
                    {
                        var imp = new B2Vec2(State.LastDirX, 0);
                        var pt = new B2Vec2((MidPosX + (State.PlayerEdgeDistance + 2) * dirX) / B2Settings.PixelsPerMeter, MidPosY / B2Settings.PixelsPerMeter);
                        body.ApplyImpulse(imp, pt);
                        if (bd.PlayerFragile)
                        {
                            bd.ForceDestruction();
                            State.AirVelocityX *= 0.6;
                            return;
                        }
                        bd.ApplyImpactDamage(2);
                    }

                    _sim.EmitSound("MELEE_HIT", _thisX, _thisY);
                    _thisX = prevX;
                    if (CanLandInMid())
                    {
                        State.AirVelocityX = 0;
                    }
                    else if (!CollisionHead())
                    {
                        State.AirVelocityX = -State.AirVelocityX * 0.5;
                        State.AirVelocityY = -Math.Abs(State.AirVelocityY) * 0.7;
                        if (Math.Abs(State.AirVelocityX) > 2) State.AirVelocityX = -dirX * 2;
                        if (State.AirVelocityY < -2.5) State.AirVelocityY = -2.5;
                        return;
                    }
                }
            }
            else
            {
                bool dropGrab = false;
                if (CollisionSide(velX))
                {
                    if (State.Diving)
                    {
                        var body = GetDynamicBodyAt(MidPosX + 6 * State.LastDirX, MidPosY, false);
                        if (body?.UserData?.Payload is BodyData bd)
                        {
                            var imp = new B2Vec2(State.LastDirX, 0);
                            var pt = new B2Vec2((MidPosX + 6 * State.LastDirX) / B2Settings.PixelsPerMeter, MidPosY / B2Settings.PixelsPerMeter);
                            body.ApplyImpulse(imp, pt);
                            bd.ApplyImpactDamage(2);
                            if (bd.Hp > 0)
                            {
                                dropGrab = true;
                                State.Diving = false;
                                State.Sprinting = false;
                                State.AirVelocityY = 0;
                                State.AirVelocityX = 0;
                                velX = 0;
                            }
                        }
                        else
                        {
                            dropGrab = true;
                            State.Diving = false;
                            State.Sprinting = false;
                            State.AirVelocityY = 0;
                            State.AirVelocityX = 0;
                            velX = 0;
                        }
                    }
                    else
                    {
                        State.AirVelocityX = 0;
                        velX = 0;
                    }
                }
                UpdateSides(false);
                if (dropGrab) DropGrabbedPlayer();
            }

            if (State.Diving) CheckDivePlayerImpact();

            if (velY > 0)
            {
                if (!State.Climbing && !State.Falling && !State.Diving && State.AirVelocityY >= State.FallTriggerSpeed)
                {
                    if (State.MovingDirectionInversed != 0)
                    {
                        if (IsKeyDown(InputButtons.Left) && !CollisionSide(1, State.PlayerEdgeDistance + 1)) State.AirVelocityX += State.RunSpeed * 0.8;
                        if (IsKeyDown(InputButtons.Right) && !CollisionSide(-1, State.PlayerEdgeDistance + 1)) State.AirVelocityX -= State.RunSpeed * 0.8;
                    }
                    else
                    {
                        if (IsKeyDown(InputButtons.Left) && !CollisionSide(-1, State.PlayerEdgeDistance + 1)) State.AirVelocityX -= State.RunSpeed * 0.8;
                        if (IsKeyDown(InputButtons.Right) && !CollisionSide(1, State.PlayerEdgeDistance + 1)) State.AirVelocityX += State.RunSpeed * 0.8;
                    }
                    State.Falling = true;
                }

                if (CollisionHead()) CheckObjectHeadImpactSpeeds();

                if (CollisionFeetSides())
                {
                    if (CanLandInMid())
                    {
                        if (CollisionFeetMid())
                        {
                            PlayerLands();
                            return;
                        }
                    }
                    else if (!CollisionFeetSides(-2))
                    {
                        if (CollisionFeetSides(1, State.PlayerEdgeDistance - 1))
                        {
                            PlayerLands();
                            return;
                        }
                    }
                    else
                    {
                        if (CollisionFeetBothSides())
                        {
                            PlayerLands();
                            return;
                        }
                        UpdateSides();
                    }
                }
            }
            else if (velY < 0)
            {
                if (CollisionHead() || WorldCollisionHead())
                {
                    double impactVy = State.AirVelocityY;
                    _thisY = prevY;
                    State.AirVelocityY = 0;
                    CheckObjectHeadImpactSpeeds();
                    CheckHeadToObjectImpacts(Math.Abs(impactVy) * 0.1);
                    return;
                }

                if (State.AirVelocityY != State.PlayerJumpPower && CollisionFeetSides() && CanLandInMid() && CollisionFeetMidUp(-2, 0))
                {
                    PlayerLands();
                    return;
                }
            }

            UpdateGrabbedPlayer();
            UpdatePlayerFallingOnPlayer();

            if (!State.Climbing)
            {
                State.AirVelocityY += State.PlayerGravity * _gameSpeed / subSteps;
                velX = State.AirVelocityX * _gameSpeed;
                velY = State.AirVelocityY * _gameSpeed;
            }
        }
    }

    // AS3: Player.as:5153-5296
    private void PlayerLands()
    {
        State.Climbing = false;
        _performJumpDownLevel = false;

        if (State.Falling)
        {
            double fallDmg = (Math.Abs(State.AirVelocityY) - 3) * 1.5;
            if (fallDmg < 3) fallDmg = 0;

            bool worldFloor = false;
            for (int dy = 0; dy <= 2; dy++)
            {
                if (HitTestWorldOnly(_thisX, _thisY + dy))
                {
                    worldFloor = true;
                    break;
                }
            }

            for (int dy = 0; dy <= 6; dy++)
            {
                var stair = HitMask.GetStairBodyAt(_thisX, _thisY + dy);
                if (stair?.UserData != null && CanBounceAtDirection(ConvertToDirection(stair.UserData.TiltValue)))
                {
                    State.StairBounce = true;
                    State.LastDirX *= -1;
                    State.StairVelocityY = Math.Clamp(State.StairVelocityY * -0.7, -4, -1);
                    State.StairVelocityX = stair.UserData.TiltValue;
                    _sim.EmitSound("BODYFALL", _thisX, _thisY);
                    BodyDust();
                    State.IncreaseKnockdownGrade();
                    _lastBounceY = _thisY;
                    return;
                }
            }

            bool brokeFragile = false;
            bool sideBounce = false;
            if (!worldFloor)
            {
                for (int dx = -4; dx <= State.PlayerEdgeDistance; dx += 2)
                {
                    var body = GetDynamicBodyAt(_thisX + dx, _thisY + 2, false);
                    if (body?.UserData?.Payload is BodyData bd && bd.PlayerFragile)
                    {
                        bd.ForceDestruction();
                        State.AirVelocityY *= 0.6;
                        State.LastDirX *= -1;
                        brokeFragile = true;
                    }
                }
            }

            if (!brokeFragile) sideBounce = SidewayBounce();

            if (fallDmg > 0)
            {
                bool wasAlive = State.Hp > 0;
                State.Hp -= fallDmg;
                if (wasAlive && State.Hp <= 0)
                {
                    OnKilled(LastDamagerId, "FALL");
                }
            }

            if (sideBounce)
            {
                State.DecreaseBurnState();
                _lastBounceY = _thisY;
                return;
            }
            if (brokeFragile)
            {
                _lastBounceY = _thisY;
                return;
            }

            _sim.EmitSound("BODYFALL", _thisX, _thisY);
            BodyDust();
            State.IncreaseKnockdownGrade();
            State.Falling = false;
            State.Knockdowned = true;
            _scaleX = State.LastDirX;
            State.DecreaseBurnState();
            if (State.Hp <= 0)
            {
                CheckDeathBounce();
                _lastBounceY = _thisY;
            }
        }
        else if (State.Diving)
        {
            var glass = HitMask.GetGlassAt(_thisX, _thisY, World) ?? HitMask.GetGlassAt(_thisX, _thisY + 2, World);
            if (glass?.UserData?.Payload is BodyData gbd)
            {
                gbd.ForceDestruction();
                return;
            }
            DropGrabbedPlayer();
            State.Jumping = false;
            Roll();
            return;
        }

        if (State.Jumping)
        {
            State.Jumping = false;
            if (IsKeyDown(InputButtons.Jump)) Jump();
        }
        else
        {
            UpdateDynamicMovement();
        }
    }

    private bool SidewayBounce()
    {
        if (Math.Abs(State.AirVelocityX) >= 4 && Math.Abs(State.AirVelocityX) > Math.Abs(State.AirVelocityY))
        {
            _sim.EmitSound("BODYFALL", _thisX, _thisY);
            BodyDust();
            double total = State.TotalAirVelocity;
            State.AirVelocityY = Math.Min(-2, -total * 0.3);
            State.AirVelocityX = total * 0.5 * ConvertToDirection(State.AirVelocityX);
            State.LastDirX *= -1;
            return true;
        }
        return false;
    }

    private void BodyDust()
    {
        for (int i = -2; i < 3; i++)
            _sim.EmitEffect("BODYFALL", _thisX + i * 3, _thisY);
    }

    // AS3: Player.as:5442-5526
    private void UpdateSides(bool adjustVel = true)
    {
        if (CanLandInMid())
        {
            int step = (int)(State.PlayerEdgeDistance + 1);
            for (int dx = -step; dx <= step; dx += step)
            {
                var body = GetDynamicBodyAt(_thisX + dx, _thisY - State.PlayerHeight, false);
                if (body?.UserData?.Payload is BodyData bd && bd.CanGibb)
                {
                    var vel = body.GetLinearVelocity();
                    if (Math.Abs(vel.X) > 0.1 &&
                        CheckCollisionTowardsPlayer(body.GetPosition().X * B2Settings.PixelsPerMeter, _thisX, ConvertToDirection(vel.X)))
                        return;
                }
            }
        }

        bool rightHit = CollisionSide(1);
        bool leftHit = CollisionSide(-1);
        if (rightHit || leftHit)
        {
            int maxIter = (int)(State.PlayerEdgeDistance * 10);
            for (int i = 1; i <= maxIter; i++)
            {
                rightHit = CollisionSide(1, i / 10.0);
                leftHit = CollisionSide(-1, i / 10.0);
                if (!(leftHit && rightHit))
                {
                    if (rightHit)
                    {
                        if (!WorldCollisionSide(-1, State.PlayerEdgeDistance))
                        {
                            _thisX -= 0.1;
                            if (adjustVel) State.AirVelocityX -= 0.02;
                        }
                        else
                        {
                            _thisX += 0.1;
                            if (adjustVel) State.AirVelocityX += 0.02;
                        }
                    }
                    else if (leftHit)
                    {
                        if (!WorldCollisionSide(1, State.PlayerEdgeDistance))
                        {
                            _thisX += 0.1;
                            if (adjustVel) State.AirVelocityX += 0.02;
                        }
                        else
                        {
                            _thisX -= 0.1;
                            if (adjustVel) State.AirVelocityX -= 0.02;
                        }
                    }
                }
            }
            State.AirVelocityX *= 0.9;
        }
    }

    // AS3: Player.as:5953-6044
    private void UpdateDynamicMovement(bool onJump = false)
    {
        if (State.KickingTimer > 0) return;

        if (State.OnGround)
        {
            var dynList = World.DynamicHitBoxObjectList;
            for (int dx = 0; dx <= State.PlayerEdgeDistance + 2; dx += 2)
            {
                for (int i = 0; i < dynList.Count; i++)
                {
                    var body = dynList[i];
                    if (body.IsDestroyed) continue;
                    if (HitMask.PointInDynamicBody(body, _thisX + dx, _thisY + 2) ||
                        HitMask.PointInDynamicBody(body, _thisX - dx, _thisY + 2))
                    {
                        var worldPt = new B2Vec2(_thisX / B2Settings.PixelsPerMeter, _thisY / B2Settings.PixelsPerMeter);
                        var bd = body.UserData?.Payload as BodyData;
                        var ptVel = bd?.IsElevator == true ? body.GetLinearVelocity() : body.GetLinearVelocityFromWorldPoint(worldPt);

                        if (onJump)
                        {
                            if (body.UserData?.IsConveyorBelt == true)
                            {
                                State.AirVelocityX = body.GetLinearVelocity().X + body.UserData.ConveyorBeltSpeedX;
                                State.AirVelocityY = body.GetLinearVelocity().Y + body.UserData.ConveyorBeltSpeedY;
                            }
                            else
                            {
                                State.AirVelocityX = body.GetLinearVelocity().X;
                                State.AirVelocityY = body.GetLinearVelocity().Y;
                            }
                        }
                        else
                        {
                            State.AirVelocityX = ptVel.X;
                            State.AirVelocityY = ptVel.Y;
                            bool midHit = HitMask.PointInDynamicBody(body, _thisX, _thisY + 2);
                            _thisX += ptVel.X * _gameSpeed;
                            _thisY += ptVel.Y * _gameSpeed * (midHit ? 0.66 : 1.01);
                            if (_gameSpeed >= 0.01 && body.IsDynamic())
                            {
                                body.ApplyImpulse(new B2Vec2(0, body.GetMass() / 10.0 * _gameSpeed), worldPt);
                            }
                        }
                        _standingOnObject = body;
                        if (bd?.IsElevator == true && _sim.Tick % 4 == 0)
                        {
                            var ep = body.GetPosition() * B2Settings.PixelsPerMeter;
                            var ev = body.GetLinearVelocity();
                            if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "collision", "elevator_stand", TelemetrySeverity.Info, PlayerNr, _thisX, _thisY,
                                new Dictionary<string, object?>
                                {
                                    ["elevId"] = body.UserData?.IdNumber ?? -1,
                                    ["elevX"] = Math.Round(ep.X, 2),
                                    ["elevY"] = Math.Round(ep.Y, 2),
                                    ["elevVy"] = Math.Round(ev.Y, 3)
                                });
                        }
                        return;
                    }
                }
            }
            State.AirVelocityX = 0;
            State.AirVelocityY = 0;
        }
        _standingOnObject = null;
    }

    private void UpdateStairBounce()
    {
        if (!State.StairBounce) return;
        State.AirVelocityX = State.StairVelocityX;
        State.AirVelocityY = State.StairVelocityY;
        _sim.EmitSound("STAIRBOUNCE", _thisX, _thisY);
        State.Knockdowned = false;
        State.Jumping = true;
        State.Falling = true;
        State.StairBounce = false;
        State.DecreaseBurnState();
        if (State.Hp > 0)
        {
            State.Hp -= State.StairBounceDamage;
            if (State.Hp <= 0 && _sim.CanActivateDeathSlowmo(PlayerNr))
            {
                _sim.Slowmo.AddSlowmotion(new SlowmoData(0, 48, 24, 0.2));
            }
        }
    }

    private void UpdateObjectImpacts()
    {
        if (State.Knockdowned)
        {
            if (State.Hp > 0 && State.OnGround)
            {
                var b = GetDynamicBodyAt(MidPosX, MidPosY - 4, false)
                     ?? GetDynamicBodyAt(MidPosX, MidPosY - 8, false)
                     ?? GetDynamicBodyAt(MidPosX, MidPosY - 12, false);
                if (b?.UserData?.Payload is BodyData bd && b.GetLinearVelocity().Length() < 0.5)
                {
                    if (!bd.CanGibb || b.IsSleeping())
                    {
                        b.ApplyImpulse(new B2Vec2(State.LastDirX * b.GetMass(), -b.GetMass()),
                            new B2Vec2(MidPosX / B2Settings.PixelsPerMeter, (MidPosY - 8) / B2Settings.PixelsPerMeter));
                        bd.ApplyImpactDamage(1);
                    }
                }
            }
            return;
        }

        if (State.IsImmune) return;

        var dynList = World.DynamicHitBoxObjectList;
        for (int i = 0; i < dynList.Count; i++)
        {
            var body = dynList[i];
            if (body.IsDestroyed || body == _standingOnObject) continue;
            if (body.UserData?.Payload is not BodyData bd || !bd.CanKnockDownPlayer) continue;
            double minKnockdownSpeed = bd.CrushDamage > 0 ? 2.0 : 2.8;
            if (body.GetLinearVelocity().Length() < minKnockdownSpeed) continue;

            double hitX = 0, hitY = 0;
            bool hit = false;
            for (int h = 0; h <= State.PlayerHeight; h += 2)
            {
                if (HitMask.PointInDynamicBody(body, _thisX - 5, _thisY - h))
                {
                    hit = true; hitX = _thisX - 4; hitY = _thisY - h; break;
                }
                if (HitMask.PointInDynamicBody(body, _thisX + 5, _thisY - h))
                {
                    hit = true; hitX = _thisX + 4; hitY = _thisY - h; break;
                }
            }
            if (!hit)
            {
                if (HitMask.PointInDynamicBody(body, _thisX, _thisY))
                {
                    hit = true; hitX = _thisX; hitY = _thisY;
                }
                else if (HitMask.PointInDynamicBody(body, _thisX, _thisY - State.PlayerHeight))
                {
                    hit = true; hitX = _thisX; hitY = _thisY - State.PlayerHeight;
                }
            }

            if (hit) ResolveDynamicBodyImpact(body, bd, hitX, hitY);
        }
    }

    private void ResolveDynamicBodyImpact(B2Body body, BodyData bd, double hitX, double hitY)
    {
        double origSpeed = body.GetLinearVelocity().Length();
        var worldPt = new B2Vec2(hitX / B2Settings.PixelsPerMeter, hitY / B2Settings.PixelsPerMeter);
        var bVel = body.GetLinearVelocityFromWorldPoint(worldPt);
        double mBody = body.GetMass();
        double mPlayer = State.Mass;

        bool towardsX = CheckCollisionTowardsPlayer(hitX, MidPosX, ConvertToDirection(bVel.X));
        bool towardsY = CheckCollisionTowardsPlayer(hitY, MidPosY, ConvertToDirection(bVel.Y));
        if (!(hitY < _thisY - 1 && towardsX && towardsY)) return;

        double newPlayerVy = (State.AirVelocityY * (mPlayer - mBody) + 2 * mBody * bVel.Y) / (mBody + mPlayer);
        double newBodyVy = (bVel.Y * (mBody - mPlayer) + 2 * mPlayer * State.AirVelocityY) / (mBody + mPlayer);

        if (State.OnGround && !State.Knockdowned && bd.CrushDamage > 0)
        {
            bool wasAlive = State.Hp > 0;
            State.Hp -= bd.CrushDamage;
            newBodyVy = -2;
            if (wasAlive && State.Hp <= 0)
            {
                OnKilled(LastDamagerId, "CRUSH");
            }
        }

        UpdateSides();
        body.SetLinearVelocity(new B2Vec2(bVel.X, newBodyVy));
        double angle = Math.Atan2(hitY - MidPosY, hitX - MidPosX);
        body.ApplyImpulse(new B2Vec2(Math.Cos(angle) * (bd.CanGibb ? 0.5 : 2.0), Math.Sin(angle) * (bd.CanGibb ? 1.0 : 4.0)), worldPt);
        _sim.EmitSound("MELEE_HIT", _thisX, _thisY);

        State.AirVelocityX = hitX < MidPosX ? Math.Max(State.AirVelocityX, body.GetLinearVelocity().X + 1) : Math.Min(State.AirVelocityX, body.GetLinearVelocity().X - 1);
        State.AirVelocityY = Math.Min(-2, newPlayerVy);
        _thisY -= 0.5;
        Fall();
        bd.ApplyImpactDamage(5);

        // AS3 Player.as:4194-4201 — clamp player launch speed to 0.8x original object speed
        double maxLaunchSpeed = origSpeed * 0.8;
        if (State.TotalAirVelocity > maxLaunchSpeed && State.TotalAirVelocity > 1e-6)
        {
            double s = maxLaunchSpeed / State.TotalAirVelocity;
            State.AirVelocityX *= s;
            State.AirVelocityY *= s;
        }
    }

    private void CheckHeadToObjectImpacts(double impulse)
    {
        int step = (int)State.PlayerEdgeDistance;
        for (int dx = -step; dx <= step; dx += step)
        {
            var body = GetDynamicBodyAt(_thisX + dx, _thisY - State.PlayerHeight - 2, false);
            if (body != null)
            {
                body.ApplyImpulse(new B2Vec2(0, -impulse),
                    new B2Vec2((_thisX + dx) / B2Settings.PixelsPerMeter, (_thisY - State.PlayerHeight - 2) / B2Settings.PixelsPerMeter));
            }
        }
    }

    private void CheckObjectHeadImpactSpeeds()
    {
        int step = (int)State.PlayerEdgeDistance;
        for (int dx = -step; dx <= step; dx += step)
        {
            var body = GetDynamicBodyAt(_thisX + dx, _thisY - State.PlayerHeight, false);
            if (body?.UserData?.Payload is BodyData bd && bd.CanKnockDownPlayer)
            {
                if (body.GetLinearVelocity().Y + 1 > State.AirVelocityY)
                {
                    State.AirVelocityY = body.GetLinearVelocity().Y + 1;
                    break;
                }
            }
        }
    }

    private bool CheckGibPlayer()
    {
        if (State.OnGround && State.Knockdowned)
        {
            var body = GetDynamicBodyAt(_thisX, _thisY - 6, false);
            if (body?.UserData?.Payload is BodyData bd && bd.CanGibb)
            {
                for (int dy = 4; dy >= 1; dy--)
                {
                    if ((HitMask.HitTestWorld(_thisX, _thisY + dy, World) || HitMask.HitTestCloud(_thisX, _thisY + dy, World)) &&
                        !HitMask.PointInDynamicBody(body, _thisX, _thisY + dy))
                    {
                        GibPlayer();
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public void Jump()
    {
        if (State.Aiming) return;
        if (State.Climbing) LadderJump();
        else if (!State.Jumping) BeginJump();
        else if (AbleToWalljump()) Walljump();
    }

    private void LadderJump()
    {
        if (!HitMask.HitTestLadder(MidPosX, MidPosY - 1))
        {
            State.Climbing = false;
            _thisY -= 1;
            BeginJump();
        }
    }

    private void LadderSliding()
    {
        foreach (var other in _sim.Players)
        {
            if (other.PlayerNr != PlayerNr && other.State.Climbing && other.PosY > PosY && IntersectsPlayer(other))
            {
                other.LadderKnockdown(ConvertToDirection(other.PosX - PosX));
            }
        }
    }

    public void LadderKnockdown(int dir)
    {
        if (dir == 0) dir = Rng.NextDouble() < 0.5 ? 1 : -1;
        State.AirVelocityX = dir;
        State.AirVelocityY = -1;
        Fall();
    }

    private bool AbleToWalljump()
    {
        if (State.WallJumping || Math.Abs(State.AirVelocityY) > 3) return false;
        double edgePos = _thisX + (State.PlayerEdgeDistance + 1) * State.LastDirX;
        for (int dy = 0; dy <= 8; dy += 2)
        {
            if (HitMask.HitTestWorld(edgePos, _thisY - dy, World))
                return true;
        }
        return false;
    }

    // AS3: Player.as:5840-5872 — push off overlapping dynamic objects during walljump
    private void Walljump()
    {
        double edgePos = _thisX + State.PlayerEdgeDistance * State.LastDirX;
        var dynList = World.DynamicHitBoxObjectList;
        for (int i = 0; i < dynList.Count; i++)
        {
            var body = dynList[i];
            if (body.IsDestroyed) continue;
            for (int dy = 0; dy <= 8; dy += 2)
            {
                if (HitMask.PointInDynamicBody(body, edgePos, _thisY - dy))
                {
                    body.WakeUp();
                    body.ApplyImpulse(
                        new B2Vec2(State.LastDirX, 0),
                        new B2Vec2(edgePos / B2Settings.PixelsPerMeter, _thisY / B2Settings.PixelsPerMeter));
                    break;
                }
            }
        }

        _scaleX *= -1;
        State.LastDirX *= -1;
        State.MovingDirectionX = State.LastDirX;
        State.Sprinting = false;
        State.WallJumping = true;
        State.AirVelocityY = State.PlayerWallJumpPower;
        Animation.ShowAnimation("jump", true);
        _sim.EmitParticle("DUST", _thisX - State.LastDirX * 5, _thisY, State.LastDirX, 1);
    }

    // AS3: Player.as:7732-7767
    public void BeginJump()
    {
        if (CheckForceKneeling() || !State.ControllAble || CollisionHead(-2)) return;

        if (PressingLeft(true)) _scaleX = -1;
        if (PressingRight(true)) _scaleX = 1;
        State.LastDirX = _scaleX;

        if (State.SprintEnergy <= 0) State.Sprinting = false;

        _sim.EmitSound("JUMP", PosX, PosY);
        Animation.ShowAnimation("jump", true);
        UpdateDynamicMovement(true);
        State.AirVelocityY += State.PlayerJumpPower;
        State.Jumping = true;
        State.JumpPushTimeLeft = State.PlayerJumpPushTime;
        State.PlayerJumpPushEnabled = true;

        DrainEnergy(State.Sprinting ? "SPRINT_JUMP" : "JUMP");
    }

    private bool CanDive() => !CollisionHead();

    private void KeyTurnPlayer()
    {
        if (PressingLeft()) { State.LastDirX = -1; _scaleX = -1; }
        else if (PressingRight()) { State.LastDirX = 1; _scaleX = 1; }
    }

    public void Dive()
    {
        if (!CanDive()) return;
        KeyTurnPlayer();
        State.DiveSpeed = State.ShortDiveAvailable ? 1.0 : 3.5;
        _sim.EmitSound("JUMP", PosX, PosY);
        State.Diving = true;
        State.Jumping = true;
        State.AirVelocityX += State.LastDirX * State.DiveSpeed;
        State.AirVelocityY -= 3;
        _thisY -= 6;
        _thisX += State.MovingDirectionX;
        DrainEnergy("SPRINT_DIVE");
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "movement", "dive_start", Telemetry.TelemetrySeverity.Info, PlayerNr, _thisX, _thisY,
            new Dictionary<string, object?>
            {
                ["vx"] = Math.Round(State.AirVelocityX, 3),
                ["vy"] = Math.Round(State.AirVelocityY, 3),
                ["diveSpeed"] = State.DiveSpeed,
                ["sprinting"] = State.Sprinting,
                ["energy"] = Math.Round(State.SprintEnergy, 1)
            });
    }

    public void Roll()
    {
        _sim.EmitSound("ROLL", PosX, PosY);
        DrainEnergy("ROLL");
        State.DecreaseBurnState();
        State.Rolling = true;
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "movement", "roll_start", Telemetry.TelemetrySeverity.Info, PlayerNr, _thisX, _thisY,
            new Dictionary<string, object?>
            {
                ["sprinting"] = State.Sprinting,
                ["energy"] = Math.Round(State.SprintEnergy, 1)
            });
    }

    public void Fall(bool addInputVel = true)
    {
        if (State.Falling) return;
        _lastBounceY = _thisY;
        DropGrabbedPlayer();
        CheckAimDrop(false);
        _cancelAimingAsap = false;
        _startAimAsap = false;
        if (State.Knockdowned && State.AirVelocityY > -0.1) State.AirVelocityY = -0.1;
        if (addInputVel)
        {
            if (PressingRight()) State.AirVelocityX += State.RunSpeed - 1;
            if (PressingLeft()) State.AirVelocityX -= State.RunSpeed - 1;
        }
        else if (State.Staggering)
        {
            State.AirVelocityX = -State.LastDirX * State.StaggerSpeed;
            State.AirVelocityY = -2;
        }
        State.Falling = true;
    }

    private void DrainEnergy(string action)
    {
        State.SprintEnergy -= action switch
        {
            "SPRINT_JUMP" => 12,
            "JUMP" => 5,
            "SPRINT_DIVE" => 12,
            "ROLL" => 5,
            _ => 0
        };
    }

    private void CheckDivePlayerImpact()
    {
        if (State.GrabbedPlayer) return;
        foreach (var other in _sim.Players)
        {
            if (other.PlayerNr == PlayerNr || other.State.IsImmune || other.State.IgnoreMe) continue;
            if (!IntersectsPlayer(other)) continue;
            if (!CheckCollisionTowardsPlayer(PosX, other.PosX, State.LastDirX)) continue;
            if (Math.Abs(_thisX - other.MidPosX) <= 8 && Math.Abs(MidPosY - other.MidPosY) <= 10)
            {
                if (other.State.Diving)
                {
                    _sim.EmitSound("DIVE_CATCH", PosX, PosY);
                    _sim.EmitEffect("DIVE_IMPACT", MidPosX + State.LastDirX * 12, MidPosY - 4);
                    other.DiveCollision();
                    DiveCollision();
                }
                else if (other.CanBeCatched && !State.GrabbedPlayer)
                {
                    _sim.EmitSound("DIVE_CATCH", PosX, PosY);
                    _sim.EmitEffect("DIVE_IMPACT", MidPosX + State.LastDirX * 12, MidPosY - 4);
                    State.GrabbedPlayerNr = other.PlayerNr;
                    State.GrabbedPlayerCharNr = other.State.CharNr;
                    other.GrabbedByOtherPlayer(true, State.LastDirX);
                    UpdateGrabbedPlayer(dropPos: false, snapPrev: true);
                    if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "movement", "dive_grab", TelemetrySeverity.Info, PlayerNr, _thisX, _thisY,
                        new Dictionary<string, object?>
                        {
                            ["victimId"] = other.PlayerNr,
                            ["victimX"] = Math.Round(other.PosX, 2),
                            ["victimY"] = Math.Round(other.PosY, 2),
                            ["helpRot"] = Math.Round(Animation.HelpRotation, 2)
                        });
                }
            }
        }
    }

    public void DiveCollision()
    {
        State.AirVelocityX = -State.LastDirX * 2;
        State.AirVelocityY = -2;
        Fall(false);
    }

    private void UpdateGrabbedPlayer(bool dropPos = false, bool snapPrev = false)
    {
        if (!State.GrabbedPlayer) return;
        var grabbed = _sim.GetPlayer(State.GrabbedPlayerNr);
        if (grabbed == null) { State.GrabbedPlayer = false; return; }
        if (dropPos) grabbed.SyncGrabbedCoordinates(_thisX, _thisY, snapPrev: true);
        else grabbed.SyncGrabbedCoordinates(_thisX + State.LastDirX * 6, _thisY - 2, snapPrev);
        grabbed.Animation.GrabRotation = -Animation.HelpRotation;
    }

    private void DropGrabbedPlayer()
    {
        if (!State.GrabbedPlayer) return;
        int victimId = State.GrabbedPlayerNr;
        UpdateGrabbedPlayer(true);
        var grabbed = _sim.GetPlayer(victimId);
        grabbed?.GrabbedByOtherPlayer(false, State.LastDirX);
        State.GrabbedPlayer = false;
        if (_sim.Telemetry != null) _sim.Telemetry.Log(_sim.Tick, "movement", "grab_drop", TelemetrySeverity.Info, PlayerNr, _thisX, _thisY,
            new Dictionary<string, object?>
            {
                ["victimId"] = victimId,
                ["helpRot"] = Math.Round(Animation.HelpRotation, 2)
            });
    }

    public void GrabbedByOtherPlayer(bool grabbed, int dir = 0)
    {
        if (dir != 0)
        {
            State.LastDirX = -dir;
            _scaleX = State.LastDirX;
        }
        State.GrabbedByPlayer = grabbed;
        if (!grabbed)
        {
            State.AirVelocityY = 0;
            State.AirVelocityX = 0;
            State.Knockdowned = true;
            State.Jumping = true;
        }
        else
        {
            CheckAimDrop(false);
            CancelAFS();
            Animation.ShowAnimation("GRABBED");
        }
    }

    // AS3: Player.as:5788-5823 — only high-speed falls (TotalAirVelocity >= 6) knock down other players
    private void UpdatePlayerFallingOnPlayer()
    {
        if (!State.Falling || State.TotalAirVelocity < 6.0) return;
        for (int i = 0; i < _sim.Players.Count; i++)
        {
            var other = _sim.Players[i];
            if (other.PlayerNr == PlayerNr || !other.CanBeKnockedByFlyingPlayer) continue;
            if (!IntersectsPlayer(other)) continue;
            double dx = other.MidPosX - MidPosX;
            double dy = other.MidPosY - MidPosY;
            if (dx * dx + dy * dy <= 144.0)
            {
                double tmpY = other.State.AirVelocityY;
                other.State.AirVelocityY = State.AirVelocityY * 0.9;
                State.AirVelocityY = tmpY * 0.9;
                double tmpX = other.State.AirVelocityX;
                other.State.AirVelocityX = State.AirVelocityX * 0.9;
                State.AirVelocityX = tmpX * 0.9;
                other.Fall(false);
            }
        }
    }
}
