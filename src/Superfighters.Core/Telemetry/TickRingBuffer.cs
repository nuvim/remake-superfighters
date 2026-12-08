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

    public TickPlayerSample Clone() => new()
    {
        Id = Id,
        X = X,
        Y = Y,
        AirVelX = AirVelX,
        AirVelY = AirVelY,
        Hp = Hp,
        OnGround = OnGround,
        Jumping = Jumping,
        Falling = Falling,
        Climbing = Climbing,
        Animation = Animation,
        Buttons = Buttons
    };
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

    public TickBodySample Clone() => new()
    {
        Id = Id,
        Type = Type,
        X = X,
        Y = Y,
        Angle = Angle,
        Hp = Hp,
        OnFire = OnFire
    };
}

public sealed class TickCapture
{
    public int Tick { get; set; }
    public double Slowmo { get; set; }
    public ulong StateHash { get; set; }
    public List<TickPlayerSample> Players { get; set; } = new(8);
    public List<TickBodySample> DynamicBodies { get; set; } = new(32);
    public int ActiveProjectiles { get; set; }
    public int ActiveFires { get; set; }

    private readonly List<TickPlayerSample> _playerPool = new(8);
    private readonly List<TickBodySample> _bodyPool = new(32);

    public TickPlayerSample RentPlayer(int index)
    {
        while (_playerPool.Count <= index)
            _playerPool.Add(new TickPlayerSample());
        return _playerPool[index];
    }

    public TickBodySample RentBody(int index)
    {
        while (_bodyPool.Count <= index)
            _bodyPool.Add(new TickBodySample());
        return _bodyPool[index];
    }

    public TickCapture Clone()
    {
        var copy = new TickCapture
        {
            Tick = Tick,
            Slowmo = Slowmo,
            StateHash = StateHash,
            ActiveProjectiles = ActiveProjectiles,
            ActiveFires = ActiveFires,
            Players = new List<TickPlayerSample>(Players.Count),
            DynamicBodies = new List<TickBodySample>(DynamicBodies.Count)
        };
        for (int i = 0; i < Players.Count; i++) copy.Players.Add(Players[i].Clone());
        for (int i = 0; i < DynamicBodies.Count; i++) copy.DynamicBodies.Add(DynamicBodies[i].Clone());
        return copy;
    }
}

/// <summary>
/// Fixed circular buffer storing the last 120 simulation ticks (5 seconds at 24 Hz)
/// so pressing F9 dumps exact forensic state into telemetry JSONL with zero steady-state allocations.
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

    /// <summary>
    /// Acquires and reuses the next circular slot (zero heap allocations after warmup).
    /// </summary>
    public TickCapture AcquireNextSlot()
    {
        var slot = _buffer[_writeIndex];
        if (slot == null)
        {
            slot = new TickCapture();
            _buffer[_writeIndex] = slot;
        }
        slot.Players.Clear();
        slot.DynamicBodies.Clear();
        _writeIndex = (_writeIndex + 1) % _buffer.Length;
        if (_count < _buffer.Length) _count++;
        return slot;
    }

    public void Push(TickCapture capture)
    {
        _buffer[_writeIndex] = capture;
        _writeIndex = (_writeIndex + 1) % _buffer.Length;
        if (_count < _buffer.Length) _count++;
    }

    /// <summary>
    /// Returns detached chronological clones safe for asynchronous JSON serialization.
    /// </summary>
    public List<TickCapture> SnapshotChronological()
    {
        var result = new List<TickCapture>(_count);
        int start = _count < _buffer.Length ? 0 : _writeIndex;
        for (int i = 0; i < _count; i++)
        {
            result.Add(_buffer[(start + i) % _buffer.Length].Clone());
        }
        return result;
    }

    public void Clear()
    {
        _writeIndex = 0;
        _count = 0;
    }
}
