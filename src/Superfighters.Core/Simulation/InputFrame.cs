namespace Superfighters.Core.Simulation;

/// <summary>
/// Compact bitmask representing all Flash InputKeyboard keys for a single fighter.
/// Maps directly to AS3 Player._keyPressed indices:
/// 0=Up, 1=Down, 2=Left, 3=Right, 4=Melee, 5=Fire/Ranged, 6=Throw, 7=Powerup, 8=Jump, 9=Kneel/Roll/Dive, 10=Sprint, 11=Drop.
/// </summary>
[Flags]
public enum InputButtons : ushort
{
    None = 0,
    Up = 1 << 0,
    Down = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    Melee = 1 << 4,
    Fire = 1 << 5,
    Throw = 1 << 6,
    Powerup = 1 << 7,
    Jump = 1 << 8,
    Kneel = 1 << 9,
    Sprint = 1 << 10,
    Drop = 1 << 11,
    Pickup = 1 << 12,
    // Reserved v2.0 Deluxe & SFD Pro native gamepad action bits (zero extra bytes in ushort wire mask)
    Block = 1 << 13,
    Interact = 1 << 14,
    AltAction = 1 << 15,

    // Semantic aliases for SFD Pro native gamepad controls (L2 AimHold & RB 1-tap Dive)
    AimHold = Interact,
    DiveAction = AltAction
}

public struct InputFrame
{
    public int Tick;
    public int PlayerId;
    public InputButtons Buttons;

    public InputFrame(int tick, int playerId, InputButtons buttons)
    {
        Tick = tick;
        PlayerId = playerId;
        Buttons = buttons;
    }

    public readonly bool IsDown(InputButtons button) => (Buttons & button) != 0;
}
