using System.Runtime.InteropServices;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.Input;

/// <summary>
/// Lightweight, zero-dependency Windows XInput rumble/vibration controller (xinput1_4.dll / xinput9_1_0.dll).
/// Fails silently on unsupported platforms or non-XInput pads, and stops motors cleanly on pause/exit.
/// </summary>
public sealed class GamepadHaptics : IDisposable
{
    private const int MaxXInputPads = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputVibration
    {
        public ushort LeftMotorSpeed;
        public ushort RightMotorSpeed;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState", ExactSpelling = true)]
    private static extern uint XInputSetState14(uint dwUserIndex, ref XInputVibration pVibration);

    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputSetState", ExactSpelling = true)]
    private static extern uint XInputSetState910(uint dwUserIndex, ref XInputVibration pVibration);

    private readonly float[] _low = new float[MaxXInputPads];
    private readonly float[] _high = new float[MaxXInputPads];
    private readonly double[] _timer = new double[MaxXInputPads];
    private readonly bool[] _active = new bool[MaxXInputPads];
    private int _dllMode; // 0 = untried, 1 = xinput1_4, 2 = xinput9_1_0, -1 = unavailable

    public bool Enabled { get; set; } = true;
    public float Intensity { get; set; } = 0.75f;

    public void Trigger(int padIndex, float lowFreq, float highFreq, double durationSeconds)
    {
        if (!Enabled || !OperatingSystem.IsWindows() || _dllMode < 0) return;
        if ((uint)padIndex >= MaxXInputPads || durationSeconds <= 0) return;

        float scale = Math.Clamp(Intensity, 0f, 1f);
        float nl = Math.Clamp(lowFreq * scale, 0f, 1f);
        float nh = Math.Clamp(highFreq * scale, 0f, 1f);

        // Blend stronger pulse without shortening an active bigger explosion rumble
        if (nl >= _low[padIndex]) _low[padIndex] = nl;
        if (nh >= _high[padIndex]) _high[padIndex] = nh;
        if (durationSeconds > _timer[padIndex]) _timer[padIndex] = durationSeconds;
        _active[padIndex] = true;
        ApplyMotor(padIndex, _low[padIndex], _high[padIndex]);
    }

    public void TriggerForSimEvents(IReadOnlyList<SimEvent> events, int connectedPadMask)
    {
        if (!Enabled || connectedPadMask == 0 || events.Count == 0 || !OperatingSystem.IsWindows() || _dllMode < 0)
            return;

        float peakLow = 0f, peakHigh = 0f;
        double peakDur = 0;

        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            switch (e.Kind)
            {
                case SimEventKind.Explosion:
                    if (0.85f > peakLow) { peakLow = 0.85f; peakHigh = MathF.Max(peakHigh, 0.55f); peakDur = Math.Max(peakDur, 0.22); }
                    break;
                case SimEventKind.PlayerKilled:
                    if (0.62f > peakLow) { peakLow = 0.62f; peakHigh = MathF.Max(peakHigh, 0.42f); peakDur = Math.Max(peakDur, 0.16); }
                    break;
                case SimEventKind.BulletDeflected:
                    peakLow = MathF.Max(peakLow, 0.28f); peakHigh = MathF.Max(peakHigh, 0.45f); peakDur = Math.Max(peakDur, 0.08);
                    break;
                case SimEventKind.Sound:
                    if (e.Name.EndsWith("_FIRE", StringComparison.OrdinalIgnoreCase))
                    {
                        bool heavy = e.Name.StartsWith("SHOTGUN", StringComparison.OrdinalIgnoreCase) ||
                                     e.Name.StartsWith("SNIPER", StringComparison.OrdinalIgnoreCase) ||
                                     e.Name.StartsWith("BAZOOKA", StringComparison.OrdinalIgnoreCase) ||
                                     e.Name.StartsWith("MAGNUM", StringComparison.OrdinalIgnoreCase);
                        peakLow = MathF.Max(peakLow, heavy ? 0.34f : 0.14f);
                        peakHigh = MathF.Max(peakHigh, heavy ? 0.38f : 0.20f);
                        peakDur = Math.Max(peakDur, heavy ? 0.085 : 0.048);
                    }
                    else if (e.Name.Equals("MELEE_HIT", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("KATANA_HIT", StringComparison.OrdinalIgnoreCase))
                    {
                        peakLow = MathF.Max(peakLow, 0.32f);
                        peakHigh = MathF.Max(peakHigh, 0.26f);
                        peakDur = Math.Max(peakDur, 0.08);
                    }
                    break;
            }
        }

        if (peakDur <= 0) return;
        for (int p = 0; p < MaxXInputPads; p++)
        {
            if ((connectedPadMask & (1 << p)) != 0)
                Trigger(p, peakLow, peakHigh, peakDur);
        }
    }

    public void Update(double dtSeconds)
    {
        if (!OperatingSystem.IsWindows() || _dllMode < 0) return;
        for (int i = 0; i < MaxXInputPads; i++)
        {
            if (!_active[i]) continue;
            _timer[i] -= dtSeconds;
            if (!Enabled || _timer[i] <= 0)
            {
                _low[i] = 0;
                _high[i] = 0;
                _timer[i] = 0;
                _active[i] = false;
                ApplyMotor(i, 0f, 0f);
            }
        }
    }

    public void StopAll()
    {
        if (!OperatingSystem.IsWindows() || _dllMode < 0) return;
        for (int i = 0; i < MaxXInputPads; i++)
        {
            if (_active[i])
            {
                _low[i] = 0;
                _high[i] = 0;
                _timer[i] = 0;
                _active[i] = false;
                ApplyMotor(i, 0f, 0f);
            }
        }
    }

    private void ApplyMotor(int padIndex, float low, float high)
    {
        var vib = new XInputVibration
        {
            LeftMotorSpeed = (ushort)Math.Clamp((int)MathF.Round(low * 65535f), 0, 65535),
            RightMotorSpeed = (ushort)Math.Clamp((int)MathF.Round(high * 65535f), 0, 65535)
        };

        if (_dllMode == 0 || _dllMode == 1)
        {
            try
            {
                XInputSetState14((uint)padIndex, ref vib);
                _dllMode = 1;
                return;
            }
            catch (DllNotFoundException) { _dllMode = 2; }
            catch (EntryPointNotFoundException) { _dllMode = 2; }
            catch { _dllMode = -1; return; }
        }

        if (_dllMode == 2)
        {
            try { XInputSetState910((uint)padIndex, ref vib); }
            catch { _dllMode = -1; }
        }
    }

    public void Dispose() => StopAll();
}
