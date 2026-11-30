using Superfighters.Core.Simulation;

namespace Superfighters.Core.Telemetry;

public sealed class TickPlayerSample
{
    public int Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double AirVelX { get; set; }
    public double AirVelY { get; set; }
    public double Hp { get; set; }
    public bool OnGround { get; set; }
    public bool Jumping { get; set; }
    public bool Falling { get; set; }
    public bool Climbing { get; set; }
    public string Animation { get; set; } = string.Empty;
    public ushort Buttons { get; set; }
}

public sealed class TickBodySample
{
    public int Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double Angle { get; set; }
    public double Hp { get; set; }
    public bool OnFire { get; set; }
}

public sealed class TickCapture
{
    public int Tick { get; set; }
    public double Slowmo { get; set; }
    public ulong StateHash { get; set; }
    public List<TickPlayerSample> Players { get; set; } = new();
    public List<TickBodySample> DynamicBodies { get; set; } = new();
    public int ActiveProjectiles { get; set; }
    public int ActiveFires { get; set; }
}

/// <summary>
/// Fixed circular buffer storing the last 120 simulation ticks (5 seconds at 24 Hz)
/// so pressing F9 dumps exact forensic state into telemetry JSONL.
/// </summary>
public sealed class TickRingBuffer
{
    public const int DefaultCapacity = 120;

    private readonly TickCapture[] _buffer;
    private int _writeIndex;
    private int _count;

    public int Capacity => _buffer.Length;
    public int Count => _count;

    public TickRingBuffer(int capacity = DefaultCapacity)
    {
        _buffer = new TickCapture[Math.Max(1, capacity)];
    }

    public void Push(TickCapture capture)
    {
        _buffer[_writeIndex] = capture;
        _writeIndex = (_writeIndex + 1) % _buffer.Length;
        if (_count < _buffer.Length) _count++;
    }

    public List<TickCapture> SnapshotChronological()
    {
        var result = new List<TickCapture>(_count);
        int start = _count < _buffer.Length ? 0 : _writeIndex;
        for (int i = 0; i < _count; i++)
        {
            result.Add(_buffer[(start + i) % _buffer.Length]);
        }
        return result;
    }

    public void Clear()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        _writeIndex = 0;
        _count = 0;
    }
}
