namespace Superfighters.Core.Stage;

/// <summary>
/// 1:1 port of Code/Data/SlowmoData.as.
/// </summary>
public sealed class SlowmoData
{
    private readonly int _timeFadeIn;
    private readonly int _timeStay;
    private readonly int _timeFadeOut;
    private readonly int _timeTotalDuration;
    private readonly double _slowmotion;
    private int _elapsedTime;

    public double CurrentSlowmotion { get; private set; } = 1.0;
    public bool Completed => _elapsedTime >= _timeTotalDuration;
    public bool ShowVisualEffect { get; }
    public int TagId { get; }

    public SlowmoData(int timeFadeIn, int timeStay, int timeFadeOut, double slowmotion, bool showVisualEffect = false, int tagId = -1)
    {
        _timeFadeIn = timeFadeIn;
        _timeStay = timeStay;
        _timeFadeOut = timeFadeOut;
        _timeTotalDuration = timeFadeIn + timeStay + timeFadeOut;
        _slowmotion = Math.Clamp(slowmotion, 0.01, 1.0);
        ShowVisualEffect = showVisualEffect;
        TagId = tagId;
        _elapsedTime = 0;
        CurrentSlowmotion = timeFadeIn > 0 ? 1.0 : _slowmotion;
    }

    public void ProgressTime(int step = 1)
    {
        _elapsedTime += step;
        if (_timeFadeIn > 0 && _elapsedTime < _timeFadeIn)
        {
            CurrentSlowmotion = 1.0 - (double)_elapsedTime / _timeFadeIn * (1.0 - _slowmotion);
        }
        else if (_elapsedTime <= _timeFadeIn + _timeStay)
        {
            CurrentSlowmotion = _slowmotion;
        }
        else if (_timeFadeOut > 0)
        {
            CurrentSlowmotion = _slowmotion + (double)(_elapsedTime - (_timeFadeIn + _timeStay)) / _timeFadeOut * (1.0 - _slowmotion);
        }
        else
        {
            CurrentSlowmotion = 1.0;
        }
        CurrentSlowmotion = Math.Clamp(CurrentSlowmotion, 0.01, 1.0);
    }
}

/// <summary>
/// 1:1 port of Code/Handler/Slowmo.as.
/// </summary>
public sealed class SlowmoSystem
{
    private readonly List<SlowmoData> _active = new();
    private int _heartbeatTimer;
    private double _brightnessCurve;

    public double Slowmotion { get; private set; } = 1.0;
    public double Brightness { get; private set; }
    public bool GamePaused { get; set; }
    public bool HeartbeatTriggeredThisTick { get; private set; }

    public void Reset()
    {
        _active.Clear();
        Slowmotion = 1.0;
        Brightness = 0.0;
        _heartbeatTimer = 0;
        _brightnessCurve = 0.0;
        HeartbeatTriggeredThisTick = false;
    }

    public bool HasTag(int tagId)
    {
        for (int i = 0; i < _active.Count; i++)
            if (_active[i].TagId == tagId) return true;
        return false;
    }

    public void AddSlowmotion(SlowmoData data)
    {
        _active.Add(data);
        if (data.ShowVisualEffect)
        {
            Brightness = 1.0;
        }
    }

    public void RemoveSlowmotion(int tagId)
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i].TagId == tagId)
                _active.RemoveAt(i);
        }
    }

    public void Update()
    {
        HeartbeatTriggeredThisTick = false;
        if (GamePaused) return;

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            _active[i].ProgressTime();
            if (_active[i].Completed)
            {
                _active.RemoveAt(i);
            }
        }

        bool visualActive = false;
        Slowmotion = 1.0;
        for (int i = 0; i < _active.Count; i++)
        {
            if (_active[i].CurrentSlowmotion < Slowmotion)
                Slowmotion = _active[i].CurrentSlowmotion;
            if (_active[i].ShowVisualEffect)
                visualActive = true;
        }

        if (visualActive)
        {
            _heartbeatTimer--;
            if (_heartbeatTimer <= 0)
            {
                _heartbeatTimer = 28;
                HeartbeatTriggeredThisTick = true;
            }
            // AS3 Slowmo.as:148-187 — sine pulse 0.12 + sin(curve)*0.06 after initial activation flash
            _brightnessCurve += 0.13;
            if (_brightnessCurve > Math.PI) _brightnessCurve -= Math.PI;
            double pulse = 0.12 + Math.Sin(_brightnessCurve) * 0.06;
            if (Brightness > pulse + 0.04)
            {
                Brightness = Math.Max(pulse, Brightness - 0.08);
            }
            else
            {
                Brightness = pulse;
            }
        }
        else if (Brightness > 0)
        {
            _brightnessCurve = 0.0;
            Brightness = Math.Max(0.0, Brightness - 0.02);
        }
    }
}
