using Superfighters.Core.Simulation;

namespace Superfighters.Core.Stage;

/// <summary>
/// 1:1 port of Code/Handler/Shake.as.
/// </summary>
public sealed class ShakeSystem
{
    private double _shakeTimer;
    private double _shakeMagnitude;
    private double _lastRnd;
    private double _tarX;
    private double _tarY;
    private double _speedX;
    private double _speedY;

    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }

    public void Reset()
    {
        _shakeTimer = 0;
        _shakeMagnitude = 0;
        _lastRnd = 0;
        _tarX = _tarY = _speedX = _speedY = 0;
        OffsetX = OffsetY = 0;
    }

    public void Add(double duration, double magnitude)
    {
        _shakeTimer = Math.Min(20.0, _shakeTimer + duration);
        _shakeMagnitude = Math.Min(30.0, _shakeMagnitude + magnitude);
    }

    public void Update(double gameSpeed, TickRng rng)
    {
        if (_shakeTimer > 0)
        {
            double floored = Math.Floor(_shakeTimer);
            if (Math.Abs(_lastRnd - floored) > 1e-9)
            {
                _tarX = rng.NextDouble() * _shakeMagnitude - _shakeMagnitude * 0.5;
                _tarY = rng.NextDouble() * _shakeMagnitude - _shakeMagnitude * 0.5;
                _speedX = _tarX - OffsetX;
                _speedY = _tarY - OffsetY;
                _lastRnd = floored;
            }

            OffsetX += _speedX * gameSpeed;
            OffsetY += _speedY * gameSpeed;
            _shakeTimer -= gameSpeed;

            if (_shakeTimer <= 0)
            {
                Reset();
            }
        }
    }
}
