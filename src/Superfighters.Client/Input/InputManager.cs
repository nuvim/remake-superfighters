using System.Text.Json;
using Raylib_cs;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.Input;

public sealed class PlayerKeyBindings
{
    public KeyboardKey Left { get; set; }
    public KeyboardKey Right { get; set; }
    public KeyboardKey Up { get; set; }
    public KeyboardKey Down { get; set; }
    public KeyboardKey Jump { get; set; }
    public KeyboardKey Kneel { get; set; }
    public KeyboardKey Sprint { get; set; }
    public KeyboardKey Melee { get; set; }
    public KeyboardKey Fire { get; set; }
    public KeyboardKey Throw { get; set; }
    public KeyboardKey Pickup { get; set; }
    public KeyboardKey Drop { get; set; }
    public KeyboardKey Powerup { get; set; }

    public static PlayerKeyBindings DefaultPlayer1() => new()
    {
        Left = KeyboardKey.A,
        Right = KeyboardKey.D,
        Up = KeyboardKey.W,
        Down = KeyboardKey.S,
        Jump = KeyboardKey.Space,
        Kneel = KeyboardKey.S,
        Sprint = KeyboardKey.LeftShift,
        Melee = KeyboardKey.F,
        Fire = KeyboardKey.G,
        Throw = KeyboardKey.H,
        Pickup = KeyboardKey.E,
        Drop = KeyboardKey.Q,
        Powerup = KeyboardKey.R
    };

    public static PlayerKeyBindings DefaultPlayer2() => new()
    {
        Left = KeyboardKey.Left,
        Right = KeyboardKey.Right,
        Up = KeyboardKey.Up,
        Down = KeyboardKey.Down,
        Jump = KeyboardKey.RightShift,
        Kneel = KeyboardKey.Down,
        Sprint = KeyboardKey.RightControl,
        Melee = KeyboardKey.Kp1,
        Fire = KeyboardKey.Kp2,
        Throw = KeyboardKey.Kp3,
        Pickup = KeyboardKey.Kp5,
        Drop = KeyboardKey.Kp4,
        Powerup = KeyboardKey.Kp6
    };
}

public sealed class InputConfigFile
{
    public PlayerKeyBindings Player1 { get; set; } = PlayerKeyBindings.DefaultPlayer1();
    public PlayerKeyBindings Player2 { get; set; } = PlayerKeyBindings.DefaultPlayer2();
}

/// <summary>
/// Reads live keyboard & gamepad input for up to 2 local players and saves/loads keybindings.json.
/// </summary>
public sealed class InputManager
{
    public PlayerKeyBindings P1 { get; private set; } = PlayerKeyBindings.DefaultPlayer1();
    public PlayerKeyBindings P2 { get; private set; } = PlayerKeyBindings.DefaultPlayer2();

    public void LoadOrCreate(string configPath)
    {
        try
        {
            if (File.Exists(configPath))
            {
                var loaded = JsonSerializer.Deserialize<InputConfigFile>(File.ReadAllText(configPath));
                if (loaded != null)
                {
                    P1 = loaded.Player1;
                    P2 = loaded.Player2;
                    return;
                }
            }
            Save(configPath);
        }
        catch
        {
            P1 = PlayerKeyBindings.DefaultPlayer1();
            P2 = PlayerKeyBindings.DefaultPlayer2();
        }
    }

    public void Save(string configPath)
    {
        try
        {
            var cfg = new InputConfigFile { Player1 = P1, Player2 = P2 };
            File.WriteAllText(configPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    public InputFrame SamplePlayer1(int tick, int playerId, bool allowArrowFallback = false)
    {
        var b = SampleKeyboard(P1);
        if (allowArrowFallback)
        {
            if (Raylib.IsKeyDown(KeyboardKey.Left)) b |= InputButtons.Left;
            if (Raylib.IsKeyDown(KeyboardKey.Right)) b |= InputButtons.Right;
            if (Raylib.IsKeyDown(KeyboardKey.Up)) b |= InputButtons.Up;
            if (Raylib.IsKeyDown(KeyboardKey.Down)) b |= InputButtons.Down | InputButtons.Kneel;
            if (Raylib.IsKeyDown(KeyboardKey.J)) b |= InputButtons.Melee;
            if (Raylib.IsKeyDown(KeyboardKey.K)) b |= InputButtons.Fire;
            if (Raylib.IsKeyDown(KeyboardKey.L)) b |= InputButtons.Throw;
        }
        b |= SampleGamepad(0);
        return new InputFrame(tick, playerId, b);
    }

    public InputFrame SamplePlayer2(int tick, int playerId)
    {
        var b = SampleKeyboard(P2);
        // Convenient secondary bindings for laptops without Numpad: I/O/P = Melee/Fire/Throw, U/Y/M = Pickup/Drop/Powerup
        if (Raylib.IsKeyDown(KeyboardKey.J)) b |= InputButtons.Melee;
        if (Raylib.IsKeyDown(KeyboardKey.K)) b |= InputButtons.Fire;
        if (Raylib.IsKeyDown(KeyboardKey.L)) b |= InputButtons.Throw;
        if (Raylib.IsKeyDown(KeyboardKey.Enter)) b |= InputButtons.Jump;
        if (Raylib.IsKeyDown(KeyboardKey.U)) b |= InputButtons.Pickup;
        if (Raylib.IsKeyDown(KeyboardKey.O)) b |= InputButtons.Drop;
        if (Raylib.IsKeyDown(KeyboardKey.P)) b |= InputButtons.Powerup;
        b |= SampleGamepad(1);
        return new InputFrame(tick, playerId, b);
    }

    private static InputButtons SampleKeyboard(PlayerKeyBindings k)
    {
        InputButtons b = InputButtons.None;
        if (Raylib.IsKeyDown(k.Left)) b |= InputButtons.Left;
        if (Raylib.IsKeyDown(k.Right)) b |= InputButtons.Right;
        if (Raylib.IsKeyDown(k.Up)) b |= InputButtons.Up;
        if (Raylib.IsKeyDown(k.Down)) b |= InputButtons.Down;
        if (Raylib.IsKeyDown(k.Jump)) b |= InputButtons.Jump;
        if (Raylib.IsKeyDown(k.Kneel)) b |= InputButtons.Kneel;
        if (Raylib.IsKeyDown(k.Sprint)) b |= InputButtons.Sprint;
        if (Raylib.IsKeyDown(k.Melee)) b |= InputButtons.Melee;
        if (Raylib.IsKeyDown(k.Fire)) b |= InputButtons.Fire;
        if (Raylib.IsKeyDown(k.Throw)) b |= InputButtons.Throw;
        if (Raylib.IsKeyDown(k.Pickup)) b |= InputButtons.Pickup;
        if (Raylib.IsKeyDown(k.Drop)) b |= InputButtons.Drop;
        if (Raylib.IsKeyDown(k.Powerup)) b |= InputButtons.Powerup;
        return b;
    }

    private static InputButtons SampleGamepad(int padIndex)
    {
        if (!Raylib.IsGamepadAvailable(padIndex)) return InputButtons.None;
        InputButtons b = InputButtons.None;
        float lx = Raylib.GetGamepadAxisMovement(padIndex, GamepadAxis.LeftX);
        float ly = Raylib.GetGamepadAxisMovement(padIndex, GamepadAxis.LeftY);
        if (lx < -0.35f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceLeft)) b |= InputButtons.Left;
        if (lx > 0.35f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceRight)) b |= InputButtons.Right;
        if (ly < -0.45f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceUp)) b |= InputButtons.Up;
        if (ly > 0.45f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceDown)) b |= InputButtons.Down | InputButtons.Kneel;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightFaceDown)) b |= InputButtons.Jump;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightFaceLeft)) b |= InputButtons.Melee;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightFaceRight) || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightTrigger2)) b |= InputButtons.Fire;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightFaceUp)) b |= InputButtons.Throw;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftTrigger1)) b |= InputButtons.Sprint;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightTrigger1)) b |= InputButtons.Pickup;
        return b;
    }
}
