namespace Superfighters.Core.Simulation;

/// <summary>
/// Deterministic 64-bit SplitMix/XorShift PRNG used throughout headless simulation
/// so two identical runs or replays always produce bit-identical outcomes.
/// </summary>
public sealed class TickRng
{
    private ulong _state;

    public TickRng(ulong seed = 0x5F3759DF12345678UL)
    {
        _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
    }

    public ulong State => _state;

    public void Reset(ulong seed)
    {
        _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
    }

    public ulong NextUInt64()
    {
        ulong x = _state;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        _state = x;
        return x * 0x2545F4914F6CDD1DUL;
    }

    /// <summary>Returns a deterministic double in [0.0, 1.0).</summary>
    public double NextDouble()
    {
        return (NextUInt64() >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>Returns a deterministic double in [min, max).</summary>
    public double Range(double min, double max)
    {
        return min + NextDouble() * (max - min);
    }

    /// <summary>Returns a deterministic int in [minInclusive, maxExclusive).</summary>
    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive) return minInclusive;
        ulong span = (ulong)(maxExclusive - minInclusive);
        return minInclusive + (int)(NextUInt64() % span);
    }
}
