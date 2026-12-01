namespace Superfighters.Core.Simulation;

/// <summary>
/// Accumulates high-rate client input samples (e.g. 60+ FPS) between fixed 24 Hz simulation ticks
/// so rapid single-frame key taps (Jump, Melee, Dive) and sub-tick double-taps (Left/Right -> Sprint)
/// are never dropped across tick boundaries.
/// </summary>
public sealed class InputEdgeLatch
{
    public const double DefaultDoubleTapWindowSeconds = 0.24;

    private InputButtons _prevLive;
    private InputButtons _latchedPressed;
    private double _lastLeftReleaseTime = -10.0;
    private double _lastRightReleaseTime = -10.0;
    private bool _sprintPulsePending;

    public void Reset()
    {
        _prevLive = InputButtons.None;
        _latchedPressed = InputButtons.None;
        _lastLeftReleaseTime = -10.0;
        _lastRightReleaseTime = -10.0;
        _sprintPulsePending = false;
    }

    public void Poll(InputButtons liveButtons, double nowSeconds, double doubleTapWindowSeconds = DefaultDoubleTapWindowSeconds)
    {
        InputButtons justPressed = liveButtons & ~_prevLive;
        InputButtons justReleased = _prevLive & ~liveButtons;

        // Latch edge-triggered action buttons so 1-frame taps at 60 FPS always reach the 24 Hz tick.
        // Do NOT latch Left/Right release suppression — instead detect sub-tick double-tap directly.
        _latchedPressed |= justPressed;

        if ((justReleased & InputButtons.Left) != 0)
            _lastLeftReleaseTime = nowSeconds;
        if ((justReleased & InputButtons.Right) != 0)
            _lastRightReleaseTime = nowSeconds;

        if ((justPressed & InputButtons.Left) != 0 && (nowSeconds - _lastLeftReleaseTime) <= doubleTapWindowSeconds)
            _sprintPulsePending = true;
        if ((justPressed & InputButtons.Right) != 0 && (nowSeconds - _lastRightReleaseTime) <= doubleTapWindowSeconds)
            _sprintPulsePending = true;

        _prevLive = liveButtons;
    }

    public InputButtons Consume(InputButtons liveButtons)
    {
        // Combine current held state with any edge-latched action taps since the previous sim tick.
        // Movement keys (Left/Right) stay faithful to live state unless pressed & released within the tick.
        InputButtons actionMask = InputButtons.Up | InputButtons.Down | InputButtons.Jump | InputButtons.Kneel |
                                  InputButtons.Melee | InputButtons.Fire | InputButtons.Throw | InputButtons.Pickup |
                                  InputButtons.Drop | InputButtons.Powerup | InputButtons.Sprint;

        InputButtons result = liveButtons | (_latchedPressed & actionMask);
        if (_sprintPulsePending && ((result & (InputButtons.Left | InputButtons.Right)) != 0))
        {
            result |= InputButtons.Sprint;
        }

        _latchedPressed = InputButtons.None;
        _sprintPulsePending = false;
        return result;
    }
}
