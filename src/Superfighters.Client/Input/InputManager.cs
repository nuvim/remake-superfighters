using System.Text.Json;
using System.Text.Json.Serialization;
using Raylib_cs;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.Input;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ControlPreset
{
    ClassicFlash,
    ModernWasd
}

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

    /// <summary>
    /// Exact original Flash Superfighters Player 1 layout (Options.as:101-114):
    /// Arrows (UP=Jump, DOWN=Kneel/Roll/Dive), N=Melee, M=Aim/Fire, Comma=Throw, Period=Powerup,
    /// double-tap Left/Right=Sprint (RightShift optional hold-sprint), auto-pickup + DOWN+N=Swap.
    /// </summary>
    public static PlayerKeyBindings ClassicFlashPlayer1() => new()
    {
        Left = KeyboardKey.Left,
        Right = KeyboardKey.Right,
        Up = KeyboardKey.Up,
        Down = KeyboardKey.Down,
        Jump = KeyboardKey.Up,
        Kneel = KeyboardKey.Down,
        Sprint = KeyboardKey.RightShift,
        Melee = KeyboardKey.N,
        Fire = KeyboardKey.M,
        Throw = KeyboardKey.Comma,
        Pickup = KeyboardKey.Null,
        Drop = KeyboardKey.Null,
        Powerup = KeyboardKey.Period
    };

    /// <summary>
    /// Exact original Flash Superfighters Player 2 layout (Options.as:116-129):
    /// WASD (W=Jump, S=Kneel/Roll/Dive), 1=Melee, 2=Aim/Fire, 3=Throw, 4=Powerup,
    /// double-tap A/D=Sprint (LeftShift optional hold-sprint), auto-pickup + S+1=Swap.
    /// </summary>
    public static PlayerKeyBindings ClassicFlashPlayer2() => new()
    {
        Left = KeyboardKey.A,
        Right = KeyboardKey.D,
        Up = KeyboardKey.W,
        Down = KeyboardKey.S,
        Jump = KeyboardKey.W,
        Kneel = KeyboardKey.S,
        Sprint = KeyboardKey.LeftShift,
        Melee = KeyboardKey.One,
        Fire = KeyboardKey.Two,
        Throw = KeyboardKey.Three,
        Pickup = KeyboardKey.Null,
        Drop = KeyboardKey.Null,
        Powerup = KeyboardKey.Four
    };

    public static PlayerKeyBindings ModernWasdPlayer1() => new()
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

    public static PlayerKeyBindings ModernWasdPlayer2() => new()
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

    public static PlayerKeyBindings DefaultPlayer1() => ClassicFlashPlayer1();
    public static PlayerKeyBindings DefaultPlayer2() => ClassicFlashPlayer2();
}

public sealed class InputConfigFile
{
    public const int CurrentSchemaVersion = 3;

    // Must default to 0 (NOT CurrentSchemaVersion) so legacy schema-less keybindings.json files
    // do not silently bypass migration while claiming ActivePreset = ClassicFlash.
    public int SchemaVersion { get; set; }
    public ControlPreset Preset { get; set; } = ControlPreset.ClassicFlash;
    public JumpKickMode JumpKickMode { get; set; } = JumpKickMode.RemakeEnhanced;
    public float MasterVolume { get; set; } = 0.7f;
    public bool Muted { get; set; }
    public PlayerKeyBindings? Player1 { get; set; } = PlayerKeyBindings.ClassicFlashPlayer1();
    public PlayerKeyBindings? Player2 { get; set; } = PlayerKeyBindings.ClassicFlashPlayer2();
}

/// <summary>
/// Reads live keyboard & gamepad input for up to 2 local players with 60Hz->24Hz edge-latching
/// and saves/loads keybindings.json (defaulting to authentic Classic Flash controls).
/// </summary>
public sealed class InputManager
{
    private readonly InputEdgeLatch _p1Latch = new();
    private readonly InputEdgeLatch _p2Latch = new();
    private string? _configPath;

    public ControlPreset ActivePreset { get; private set; } = ControlPreset.ClassicFlash;
    public JumpKickMode JumpKickMode { get; private set; } = JumpKickMode.RemakeEnhanced;
    public float MasterVolume { get; private set; } = 0.7f;
    public bool Muted { get; private set; }
    public PlayerKeyBindings P1 { get; private set; } = PlayerKeyBindings.ClassicFlashPlayer1();
    public PlayerKeyBindings P2 { get; private set; } = PlayerKeyBindings.ClassicFlashPlayer2();

    public void LoadOrCreate(string configPath)
    {
        _configPath = configPath;
        try
        {
            if (File.Exists(configPath))
            {
                var loaded = JsonSerializer.Deserialize<InputConfigFile>(File.ReadAllText(configPath));
                if (loaded != null && loaded.SchemaVersion >= InputConfigFile.CurrentSchemaVersion)
                {
                    ActivePreset = loaded.Preset;
                    JumpKickMode = loaded.JumpKickMode;
                    MasterVolume = Math.Clamp(loaded.MasterVolume, 0f, 1f);
                    Muted = loaded.Muted;
                    bool isModern = ActivePreset == ControlPreset.ModernWasd;
                    P1 = loaded.Player1 ?? (isModern ? PlayerKeyBindings.ModernWasdPlayer1() : PlayerKeyBindings.ClassicFlashPlayer1());
                    P2 = loaded.Player2 ?? (isModern ? PlayerKeyBindings.ModernWasdPlayer2() : PlayerKeyBindings.ClassicFlashPlayer2());
                    return;
                }
            }
            ApplyPreset(ControlPreset.ClassicFlash, save: true);
        }
        catch
        {
            ApplyPreset(ControlPreset.ClassicFlash, save: false);
        }
    }

    public void SetAudioSettings(float masterVolume, bool muted, bool save = true)
    {
        MasterVolume = Math.Clamp(masterVolume, 0f, 1f);
        Muted = muted;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SetJumpKickMode(JumpKickMode mode, bool save = true)
    {
        JumpKickMode = mode;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void ApplyPreset(ControlPreset preset, bool save = true)
    {
        ActivePreset = preset;
        if (preset == ControlPreset.ModernWasd)
        {
            P1 = PlayerKeyBindings.ModernWasdPlayer1();
            P2 = PlayerKeyBindings.ModernWasdPlayer2();
        }
        else
        {
            P1 = PlayerKeyBindings.ClassicFlashPlayer1();
            P2 = PlayerKeyBindings.ClassicFlashPlayer2();
        }
        ResetLatches();
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void Save(string configPath)
    {
        _configPath = configPath;
        try
        {
            var cfg = new InputConfigFile
            {
                SchemaVersion = InputConfigFile.CurrentSchemaVersion,
                Preset = ActivePreset,
                JumpKickMode = JumpKickMode,
                MasterVolume = MasterVolume,
                Muted = Muted,
                Player1 = P1,
                Player2 = P2
            };
            File.WriteAllText(configPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    public void ResetLatches()
    {
        _p1Latch.Reset();
        _p2Latch.Reset();
    }

    /// <summary>
    /// Must be called once every render frame (60+ FPS) so quick taps and double-taps
    /// between 24 Hz simulation ticks are never missed.
    /// </summary>
    public void PollRenderFrame(double nowSeconds, bool allowP1SinglePlayerFallback = false)
    {
        _p1Latch.Poll(ReadLivePlayer1(allowP1SinglePlayerFallback), nowSeconds);
        _p2Latch.Poll(ReadLivePlayer2(), nowSeconds);
    }

    public InputFrame ConsumePlayer1(int tick, int playerId, bool allowSinglePlayerFallback = false)
    {
        var live = ReadLivePlayer1(allowSinglePlayerFallback);
        return new InputFrame(tick, playerId, _p1Latch.Consume(live));
    }

    public InputFrame ConsumePlayer2(int tick, int playerId)
    {
        var live = ReadLivePlayer2();
        return new InputFrame(tick, playerId, _p2Latch.Consume(live));
    }

    public InputFrame SamplePlayer1(int tick, int playerId, bool allowArrowFallback = false)
        => new(tick, playerId, ReadLivePlayer1(allowArrowFallback));

    public InputFrame SamplePlayer2(int tick, int playerId)
        => new(tick, playerId, ReadLivePlayer2());

    private InputButtons ReadLivePlayer1(bool allowSinglePlayerFallback)
    {
        var b = SampleKeyboard(P1);
        if (allowSinglePlayerFallback)
        {
            if (ActivePreset == ControlPreset.ModernWasd)
            {
                if (Raylib.IsKeyDown(KeyboardKey.Left)) b |= InputButtons.Left;
                if (Raylib.IsKeyDown(KeyboardKey.Right)) b |= InputButtons.Right;
                if (Raylib.IsKeyDown(KeyboardKey.Up)) b |= InputButtons.Up;
                if (Raylib.IsKeyDown(KeyboardKey.Down)) b |= InputButtons.Down | InputButtons.Kneel;
                if (Raylib.IsKeyDown(KeyboardKey.J)) b |= InputButtons.Melee;
                if (Raylib.IsKeyDown(KeyboardKey.K)) b |= InputButtons.Fire;
                if (Raylib.IsKeyDown(KeyboardKey.L)) b |= InputButtons.Throw;
            }
            else
            {
                // In solo/online mode on Classic Flash, allow Space as extra Jump convenience without conflicting
                if (Raylib.IsKeyDown(KeyboardKey.Space)) b |= InputButtons.Jump;
            }
        }
        b |= SampleGamepad(0);
        return b;
    }

    private InputButtons ReadLivePlayer2()
    {
        var b = SampleKeyboard(P2);
        if (ActivePreset == ControlPreset.ModernWasd)
        {
            // Secondary laptop bindings when Modern preset is active without Numpad
            if (Raylib.IsKeyDown(KeyboardKey.J)) b |= InputButtons.Melee;
            if (Raylib.IsKeyDown(KeyboardKey.K)) b |= InputButtons.Fire;
            if (Raylib.IsKeyDown(KeyboardKey.L)) b |= InputButtons.Throw;
            if (Raylib.IsKeyDown(KeyboardKey.Enter)) b |= InputButtons.Jump;
            if (Raylib.IsKeyDown(KeyboardKey.U)) b |= InputButtons.Pickup;
            if (Raylib.IsKeyDown(KeyboardKey.O)) b |= InputButtons.Drop;
            if (Raylib.IsKeyDown(KeyboardKey.P)) b |= InputButtons.Powerup;
        }
        b |= SampleGamepad(1);
        return b;
    }

    private static InputButtons SampleKeyboard(PlayerKeyBindings k)
    {
        InputButtons b = InputButtons.None;
        if (IsDown(k.Left)) b |= InputButtons.Left;
        if (IsDown(k.Right)) b |= InputButtons.Right;
        if (IsDown(k.Up)) b |= InputButtons.Up;
        if (IsDown(k.Down)) b |= InputButtons.Down;
        if (IsDown(k.Jump)) b |= InputButtons.Jump;
        if (IsDown(k.Kneel)) b |= InputButtons.Kneel;
        if (IsDown(k.Sprint)) b |= InputButtons.Sprint;
        if (IsDown(k.Melee)) b |= InputButtons.Melee;
        if (IsDown(k.Fire)) b |= InputButtons.Fire;
        if (IsDown(k.Throw)) b |= InputButtons.Throw;
        if (IsDown(k.Pickup)) b |= InputButtons.Pickup;
        if (IsDown(k.Drop)) b |= InputButtons.Drop;
        if (IsDown(k.Powerup)) b |= InputButtons.Powerup;
        return b;
    }

    private static bool IsDown(KeyboardKey key) => key != KeyboardKey.Null && Raylib.IsKeyDown(key);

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
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftTrigger2)) b |= InputButtons.Powerup;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.RightTrigger1)) b |= InputButtons.Pickup;
        if (Raylib.IsGamepadButtonDown(padIndex, GamepadButton.MiddleLeft)) b |= InputButtons.Drop;
        return b;
    }
}
