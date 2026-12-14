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

public sealed class GamepadBindings
{
    public GamepadPreset Preset { get; set; } = GamepadPreset.SfdPro;
    public float Deadzone { get; set; } = 0.24f;
    public bool LeftStickUpToJump { get; set; }
    public bool EnableRightStickAim { get; set; } = true;
    public bool EnableRumble { get; set; } = true;
    public float RumbleIntensity { get; set; } = 0.75f;
    public bool AutoStickSprint { get; set; } = true;
    public bool RightTriggerAxisFires { get; set; } = true;
    public bool LeftTriggerAxisAims { get; set; } = true;
    public bool LeftTriggerAxisPowerup { get; set; }

    public GamepadButton Jump { get; set; } = GamepadButton.RightFaceDown;       // A / Cross
    public GamepadButton KneelRoll { get; set; } = GamepadButton.RightFaceRight; // B / Circle (Roll / Crouch)
    public GamepadButton Melee { get; set; } = GamepadButton.RightFaceLeft;      // X / Square
    public GamepadButton Pickup { get; set; } = GamepadButton.RightFaceUp;       // Y / Triangle (Direct Pickup)
    public GamepadButton Aim { get; set; } = GamepadButton.LeftTrigger2;         // LT / L2 / ZL (Hold to Aim)
    public GamepadButton Fire { get; set; } = GamepadButton.RightTrigger2;       // RT / R2 / ZR (Fire)
    public GamepadButton Dive { get; set; } = GamepadButton.RightTrigger1;       // RB / R1 / R (1-tap Dive!)
    public GamepadButton Throw { get; set; } = GamepadButton.LeftTrigger1;       // LB / L1 / L (Grenade / Molotov)
    public GamepadButton Sprint { get; set; } = GamepadButton.LeftThumb;         // L3 (+ fluid Auto-Stick Sprint)
    public GamepadButton Powerup { get; set; } = GamepadButton.RightThumb;       // R3 / D-Pad Up
    public GamepadButton Drop { get; set; } = GamepadButton.MiddleLeft;          // View / Share
    public GamepadButton Pause { get; set; } = GamepadButton.MiddleRight;        // Start / Options

    public static GamepadBindings SfdPro() => new();

    public static GamepadBindings ModernAction() => new()
    {
        Preset = GamepadPreset.ModernAction,
        AutoStickSprint = false,
        RightTriggerAxisFires = true,
        LeftTriggerAxisAims = false,
        LeftTriggerAxisPowerup = true,
        Jump = GamepadButton.RightFaceDown,
        KneelRoll = GamepadButton.Unknown,
        Melee = GamepadButton.RightFaceLeft,
        Fire = GamepadButton.RightFaceRight,
        Aim = GamepadButton.Unknown,
        Dive = GamepadButton.Unknown,
        Throw = GamepadButton.RightTrigger1,
        Pickup = GamepadButton.RightFaceUp,
        Sprint = GamepadButton.LeftTrigger1,
        Powerup = GamepadButton.LeftTrigger2,
        Drop = GamepadButton.MiddleLeft,
        Pause = GamepadButton.MiddleRight
    };

    public static GamepadBindings ClassicArcade() => new()
    {
        Preset = GamepadPreset.ClassicArcade,
        AutoStickSprint = false,
        RightTriggerAxisFires = false,
        LeftTriggerAxisAims = false,
        LeftTriggerAxisPowerup = true,
        Jump = GamepadButton.RightFaceDown,
        KneelRoll = GamepadButton.Unknown,
        Melee = GamepadButton.RightFaceLeft,
        Fire = GamepadButton.RightFaceRight,
        Aim = GamepadButton.Unknown,
        Dive = GamepadButton.Unknown,
        Throw = GamepadButton.RightFaceUp,
        Sprint = GamepadButton.RightTrigger2,
        Pickup = GamepadButton.LeftTrigger1,
        Drop = GamepadButton.RightTrigger1,
        Powerup = GamepadButton.LeftTrigger2
    };
}

public sealed class InputConfigFile
{
    public const int CurrentSchemaVersion = 5;

    // Must default to 0 so legacy schema-less keybindings.json files trigger clean migration.
    public int SchemaVersion { get; set; }
    public ControlPreset Preset { get; set; } = ControlPreset.ClassicFlash;
    public bool CustomKeyboardBindings { get; set; }
    public JumpKickMode JumpKickMode { get; set; } = JumpKickMode.RemakeEnhanced;
    public float MasterVolume { get; set; } = 0.7f;
    public bool Muted { get; set; }
    public bool EnableMenuDemo { get; set; } = true;
    public bool Fullscreen { get; set; }
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;
    public int TargetFps { get; set; } = 60;
    public bool ShowFpsCounter { get; set; }
    public bool EnableScreenShake { get; set; } = true;
    public string DefaultPlayerName { get; set; } = string.Empty;
    public PlayerKeyBindings? Player1 { get; set; } = PlayerKeyBindings.ClassicFlashPlayer1();
    public PlayerKeyBindings? Player2 { get; set; } = PlayerKeyBindings.ClassicFlashPlayer2();
    public GamepadBindings? Gamepad { get; set; } = GamepadBindings.SfdPro();
}

public readonly record struct ConnectedGamepadInfo(int Index, string Name, GamepadBrand Brand);

public struct MenuNavInput
{
    public bool Up;
    public bool Down;
    public bool Left;
    public bool Right;
    public bool Confirm;
    public bool Cancel;
    public bool Pause;
    public bool PrevTab;
    public bool NextTab;
    public bool ActionX;
    public bool ActionY;
    public bool AnyGamepadPressed;
}

/// <summary>
/// Full keyboard + console-grade multi-gamepad input manager (up to 4 local human fighters,
/// up to 8 tracked gamepads with hot-plug detection, brand/glyph detection, radial deadzone,
/// right-stick aiming, analog trigger normalization, menu navigation with hold-repeat,
/// live button remapping, and safe keybindings.json v3 -> v4 auto-migration).
/// </summary>
public sealed class InputManager
{
    public const int MaxLocalPlayers = 4;
    public const int MaxTrackedGamepads = 8;

    private static readonly GamepadButton[] RemappableButtons =
    {
        GamepadButton.RightFaceDown,
        GamepadButton.RightFaceRight,
        GamepadButton.RightFaceLeft,
        GamepadButton.RightFaceUp,
        GamepadButton.LeftTrigger1,
        GamepadButton.RightTrigger1,
        GamepadButton.LeftTrigger2,
        GamepadButton.RightTrigger2,
        GamepadButton.LeftThumb,
        GamepadButton.RightThumb,
        GamepadButton.MiddleLeft,
        GamepadButton.MiddleRight
    };

    private readonly InputEdgeLatch[] _latches =
    {
        new(), new(), new(), new()
    };
    private readonly bool[] _padConnected = new bool[MaxTrackedGamepads];
    private readonly string[] _padNames = new string[MaxTrackedGamepads];
    private readonly GamepadBrand[] _padBrands = new GamepadBrand[MaxTrackedGamepads];
    private readonly bool[] _ltSeenNeg = new bool[MaxTrackedGamepads];
    private readonly bool[] _rtSeenNeg = new bool[MaxTrackedGamepads];
    private readonly List<ConnectedGamepadInfo> _connectedList = new(MaxTrackedGamepads);
    private bool _hotPlugInitialized;

    private double _navRepeatTimerY;
    private int _navHeldDirY;
    private double _navRepeatTimerX;
    private int _navHeldDirX;
    private string? _configPath;

    public ControlPreset ActivePreset { get; private set; } = ControlPreset.ClassicFlash;
    public bool CustomKeyboardBindings { get; private set; }
    public JumpKickMode JumpKickMode { get; private set; } = JumpKickMode.RemakeEnhanced;
    public float MasterVolume { get; private set; } = 0.7f;
    public bool Muted { get; private set; }
    public bool EnableMenuDemo { get; private set; } = true;
    public bool Fullscreen { get; private set; }
    public int WindowWidth { get; private set; } = 1280;
    public int WindowHeight { get; private set; } = 720;
    public int TargetFps { get; private set; } = 60;
    public bool ShowFpsCounter { get; private set; }
    public bool EnableScreenShake { get; private set; } = true;
    public string DefaultPlayerName { get; private set; } = string.Empty;
    public PlayerKeyBindings P1 { get; private set; } = PlayerKeyBindings.ClassicFlashPlayer1();
    public PlayerKeyBindings P2 { get; private set; } = PlayerKeyBindings.ClassicFlashPlayer2();
    public GamepadBindings Pad { get; private set; } = GamepadBindings.SfdPro();

    /// <summary>True when the most recent user button/stick press came from a gamepad (drives HUD prompts).</summary>
    public bool LastInputWasGamepad { get; private set; }
    public GamepadBrand LastActiveBrand { get; private set; } = GamepadBrand.Xbox;
    public int ConnectedGamepadMask { get; private set; }
    public IReadOnlyList<ConnectedGamepadInfo> ConnectedGamepads => _connectedList;

    /// <summary>When true, P1 uses Keyboard 1 + Pad 0; when false (e.g. 1 keyboard + 1 pad for 2P), P2 gets Pad 0!</summary>
    public bool SharePad0WithP1 { get; set; } = true;

    public void LoadOrCreate(string configPath)
    {
        _configPath = configPath;
        try
        {
            if (File.Exists(configPath))
            {
                var loaded = JsonSerializer.Deserialize<InputConfigFile>(File.ReadAllText(configPath));
                if (loaded != null && loaded.SchemaVersion >= 3)
                {
                    ActivePreset = loaded.Preset;
                    CustomKeyboardBindings = loaded.CustomKeyboardBindings;
                    JumpKickMode = loaded.JumpKickMode;
                    MasterVolume = Math.Clamp(loaded.MasterVolume, 0f, 1f);
                    Muted = loaded.Muted;
                    EnableMenuDemo = loaded.EnableMenuDemo;
                    Fullscreen = loaded.Fullscreen;
                    WindowWidth = Math.Clamp(loaded.WindowWidth > 0 ? loaded.WindowWidth : 1280, 800, 3840);
                    WindowHeight = Math.Clamp(loaded.WindowHeight > 0 ? loaded.WindowHeight : 720, 480, 2160);
                    TargetFps = loaded.TargetFps is 0 or 60 or 120 or 144 ? loaded.TargetFps : 60;
                    ShowFpsCounter = loaded.ShowFpsCounter;
                    EnableScreenShake = loaded.EnableScreenShake;
                    DefaultPlayerName = (loaded.DefaultPlayerName ?? string.Empty).Trim();
                    if (DefaultPlayerName.Length > 14) DefaultPlayerName = DefaultPlayerName[..14];
                    bool isModern = ActivePreset == ControlPreset.ModernWasd;
                    P1 = loaded.Player1 ?? (isModern ? PlayerKeyBindings.ModernWasdPlayer1() : PlayerKeyBindings.ClassicFlashPlayer1());
                    P2 = loaded.Player2 ?? (isModern ? PlayerKeyBindings.ModernWasdPlayer2() : PlayerKeyBindings.ClassicFlashPlayer2());
                    Pad = loaded.Gamepad ?? GamepadBindings.SfdPro();
                    if (loaded.SchemaVersion < 5 && Pad.Preset == GamepadPreset.ModernAction)
                    {
                        // Seamless v0.6.3 -> v0.6.4 migration: adopt SFD Pro (L2/R2/RB) while keeping user's deadzone & rumble prefs
                        float dz = Pad.Deadzone;
                        bool upJump = Pad.LeftStickUpToJump;
                        bool rsAim = Pad.EnableRightStickAim;
                        bool rumble = Pad.EnableRumble;
                        float rumbleInt = Pad.RumbleIntensity;
                        Pad = GamepadBindings.SfdPro();
                        Pad.Deadzone = dz;
                        Pad.LeftStickUpToJump = upJump;
                        Pad.EnableRightStickAim = rsAim;
                        Pad.EnableRumble = rumble;
                        Pad.RumbleIntensity = rumbleInt;
                    }
                    Pad.Deadzone = Math.Clamp(Pad.Deadzone, 0.10f, 0.55f);
                    Pad.RumbleIntensity = Math.Clamp(Pad.RumbleIntensity, 0f, 1f);

                    if (loaded.SchemaVersion < InputConfigFile.CurrentSchemaVersion)
                        Save(configPath); // Seamless v3/v4 -> v5 migration keeping all user settings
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

    public void SetEnableMenuDemo(bool enabled, bool save = true)
    {
        EnableMenuDemo = enabled;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SetJumpKickMode(JumpKickMode mode, bool save = true)
    {
        JumpKickMode = mode;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SetVideoSettings(bool fullscreen, int windowWidth, int windowHeight, int targetFps, bool save = true)
    {
        Fullscreen = fullscreen;
        WindowWidth = Math.Clamp(windowWidth, 800, 3840);
        WindowHeight = Math.Clamp(windowHeight, 480, 2160);
        TargetFps = targetFps is 0 or 60 or 120 or 144 ? targetFps : 60;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SetShowFpsCounter(bool show, bool save = true)
    {
        ShowFpsCounter = show;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SetEnableScreenShake(bool enabled, bool save = true)
    {
        EnableScreenShake = enabled;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SetDefaultPlayerName(string name, bool save = true)
    {
        string clean = (name ?? string.Empty).Trim();
        if (clean.Length > 14) clean = clean[..14];
        if (string.Equals(DefaultPlayerName, clean, StringComparison.Ordinal)) return;
        DefaultPlayerName = clean;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void ResetAllSettingsToDefaults(bool save = true)
    {
        MasterVolume = 0.7f;
        Muted = false;
        EnableMenuDemo = true;
        Fullscreen = false;
        WindowWidth = 1280;
        WindowHeight = 720;
        TargetFps = 60;
        ShowFpsCounter = false;
        EnableScreenShake = true;
        JumpKickMode = JumpKickMode.RemakeEnhanced;
        Pad = GamepadBindings.SfdPro();
        SharePad0WithP1 = true;
        ApplyPreset(ControlPreset.ClassicFlash, save: save);
    }

    public void ResetPlayerKeys(int playerSlot, bool save = true)
    {
        bool modern = ActivePreset == ControlPreset.ModernWasd;
        if (playerSlot == 0)
            P1 = modern ? PlayerKeyBindings.ModernWasdPlayer1() : PlayerKeyBindings.ClassicFlashPlayer1();
        else
            P2 = modern ? PlayerKeyBindings.ModernWasdPlayer2() : PlayerKeyBindings.ClassicFlashPlayer2();
        ResetLatches();
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public KeyboardKey GetKeyBinding(int playerSlot, string actionKey)
    {
        var k = playerSlot == 0 ? P1 : P2;
        return actionKey switch
        {
            "Left" => k.Left,
            "Right" => k.Right,
            "Up" => k.Up,
            "Down" => k.Down,
            "Jump" => k.Jump,
            "Kneel" => k.Kneel,
            "Sprint" => k.Sprint,
            "Melee" => k.Melee,
            "Fire" => k.Fire,
            "Throw" => k.Throw,
            "Pickup" => k.Pickup,
            "Drop" => k.Drop,
            "Powerup" => k.Powerup,
            _ => KeyboardKey.Null
        };
    }

    public void SetKeyBinding(int playerSlot, string actionKey, KeyboardKey key, bool save = true)
    {
        var k = playerSlot == 0 ? P1 : P2;
        switch (actionKey)
        {
            case "Left": k.Left = key; break;
            case "Right": k.Right = key; break;
            case "Up": k.Up = key; break;
            case "Down": k.Down = key; break;
            case "Jump": k.Jump = key; break;
            case "Kneel": k.Kneel = key; break;
            case "Sprint": k.Sprint = key; break;
            case "Melee": k.Melee = key; break;
            case "Fire": k.Fire = key; break;
            case "Throw": k.Throw = key; break;
            case "Pickup": k.Pickup = key; break;
            case "Drop": k.Drop = key; break;
            case "Powerup": k.Powerup = key; break;
            default: return;
        }
        CustomKeyboardBindings = true;
        ResetLatches();
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    private static readonly KeyboardKey[] RemappableKeys =
    {
        KeyboardKey.A, KeyboardKey.B, KeyboardKey.C, KeyboardKey.D, KeyboardKey.E, KeyboardKey.F, KeyboardKey.G,
        KeyboardKey.H, KeyboardKey.I, KeyboardKey.J, KeyboardKey.K, KeyboardKey.L, KeyboardKey.M, KeyboardKey.N,
        KeyboardKey.O, KeyboardKey.P, KeyboardKey.Q, KeyboardKey.R, KeyboardKey.S, KeyboardKey.T, KeyboardKey.U,
        KeyboardKey.V, KeyboardKey.W, KeyboardKey.X, KeyboardKey.Y, KeyboardKey.Z,
        KeyboardKey.Zero, KeyboardKey.One, KeyboardKey.Two, KeyboardKey.Three, KeyboardKey.Four,
        KeyboardKey.Five, KeyboardKey.Six, KeyboardKey.Seven, KeyboardKey.Eight, KeyboardKey.Nine,
        KeyboardKey.Left, KeyboardKey.Right, KeyboardKey.Up, KeyboardKey.Down,
        KeyboardKey.Space, KeyboardKey.Enter, KeyboardKey.Tab,
        KeyboardKey.LeftShift, KeyboardKey.RightShift, KeyboardKey.LeftControl, KeyboardKey.RightControl,
        KeyboardKey.LeftAlt, KeyboardKey.RightAlt,
        KeyboardKey.Comma, KeyboardKey.Period, KeyboardKey.Slash, KeyboardKey.Semicolon, KeyboardKey.Apostrophe,
        KeyboardKey.LeftBracket, KeyboardKey.RightBracket, KeyboardKey.Backslash, KeyboardKey.Minus, KeyboardKey.Equal,
        KeyboardKey.Grave,
        KeyboardKey.Kp0, KeyboardKey.Kp1, KeyboardKey.Kp2, KeyboardKey.Kp3, KeyboardKey.Kp4,
        KeyboardKey.Kp5, KeyboardKey.Kp6, KeyboardKey.Kp7, KeyboardKey.Kp8, KeyboardKey.Kp9,
        KeyboardKey.KpDecimal, KeyboardKey.KpDivide, KeyboardKey.KpMultiply, KeyboardKey.KpSubtract, KeyboardKey.KpAdd, KeyboardKey.KpEnter,
        KeyboardKey.Insert, KeyboardKey.Home, KeyboardKey.End, KeyboardKey.PageUp, KeyboardKey.PageDown
    };

    public bool TryCaptureRemapKey(out KeyboardKey captured, out bool clearRequested, out bool cancelled)
    {
        captured = KeyboardKey.Null;
        clearRequested = false;
        cancelled = false;

        if (Raylib.IsKeyPressed(KeyboardKey.Escape))
        {
            cancelled = true;
            return true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.Delete) || Raylib.IsKeyPressed(KeyboardKey.Backspace))
        {
            clearRequested = true;
            return true;
        }
        for (int i = 0; i < RemappableKeys.Length; i++)
        {
            var key = RemappableKeys[i];
            if (Raylib.IsKeyPressed(key))
            {
                captured = key;
                return true;
            }
        }
        return false;
    }

    public static string FormatKeyboardKey(KeyboardKey key) => key switch
    {
        KeyboardKey.Null => "---",
        KeyboardKey.Left => "ESQ",
        KeyboardKey.Right => "DIR",
        KeyboardKey.Up => "CIMA",
        KeyboardKey.Down => "BAIXO",
        KeyboardKey.Space => "ESPAÇO",
        KeyboardKey.Enter => "ENTER",
        KeyboardKey.Tab => "TAB",
        KeyboardKey.LeftShift => "LShift",
        KeyboardKey.RightShift => "RShift",
        KeyboardKey.LeftControl => "LCtrl",
        KeyboardKey.RightControl => "RCtrl",
        KeyboardKey.LeftAlt => "LAlt",
        KeyboardKey.RightAlt => "RAlt",
        KeyboardKey.Zero => "0",
        KeyboardKey.One => "1",
        KeyboardKey.Two => "2",
        KeyboardKey.Three => "3",
        KeyboardKey.Four => "4",
        KeyboardKey.Five => "5",
        KeyboardKey.Six => "6",
        KeyboardKey.Seven => "7",
        KeyboardKey.Eight => "8",
        KeyboardKey.Nine => "9",
        KeyboardKey.Comma => ",",
        KeyboardKey.Period => ".",
        KeyboardKey.Slash => "/",
        KeyboardKey.Semicolon => ";",
        KeyboardKey.Apostrophe => "'",
        KeyboardKey.LeftBracket => "[",
        KeyboardKey.RightBracket => "]",
        KeyboardKey.Backslash => "\\",
        KeyboardKey.Minus => "-",
        KeyboardKey.Equal => "=",
        KeyboardKey.Grave => "`",
        KeyboardKey.Kp0 => "Num0",
        KeyboardKey.Kp1 => "Num1",
        KeyboardKey.Kp2 => "Num2",
        KeyboardKey.Kp3 => "Num3",
        KeyboardKey.Kp4 => "Num4",
        KeyboardKey.Kp5 => "Num5",
        KeyboardKey.Kp6 => "Num6",
        KeyboardKey.Kp7 => "Num7",
        KeyboardKey.Kp8 => "Num8",
        KeyboardKey.Kp9 => "Num9",
        KeyboardKey.KpDecimal => "Num.",
        KeyboardKey.KpDivide => "Num/",
        KeyboardKey.KpMultiply => "Num*",
        KeyboardKey.KpSubtract => "Num-",
        KeyboardKey.KpAdd => "Num+",
        KeyboardKey.KpEnter => "NumEnt",
        KeyboardKey.PageUp => "PgUp",
        KeyboardKey.PageDown => "PgDn",
        _ => key.ToString().ToUpperInvariant()
    };

    public void ApplyGamepadPreset(GamepadPreset preset, bool save = true)
    {
        float dz = Pad.Deadzone;
        bool upJump = Pad.LeftStickUpToJump;
        bool rAim = Pad.EnableRightStickAim;
        bool rumble = Pad.EnableRumble;
        float rumbleInt = Pad.RumbleIntensity;

        Pad = preset switch
        {
            GamepadPreset.SfdPro => GamepadBindings.SfdPro(),
            GamepadPreset.ClassicArcade => GamepadBindings.ClassicArcade(),
            _ => GamepadBindings.ModernAction()
        };
        Pad.Deadzone = dz;
        Pad.LeftStickUpToJump = upJump;
        Pad.EnableRightStickAim = rAim;
        Pad.EnableRumble = rumble;
        Pad.RumbleIntensity = rumbleInt;
        if (save && !string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void SaveCurrent()
    {
        if (!string.IsNullOrWhiteSpace(_configPath))
            Save(_configPath);
    }

    public void ApplyPreset(ControlPreset preset, bool save = true)
    {
        ActivePreset = preset;
        CustomKeyboardBindings = false;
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
                CustomKeyboardBindings = CustomKeyboardBindings,
                JumpKickMode = JumpKickMode,
                MasterVolume = MasterVolume,
                Muted = Muted,
                EnableMenuDemo = EnableMenuDemo,
                Fullscreen = Fullscreen,
                WindowWidth = WindowWidth,
                WindowHeight = WindowHeight,
                TargetFps = TargetFps,
                ShowFpsCounter = ShowFpsCounter,
                EnableScreenShake = EnableScreenShake,
                DefaultPlayerName = DefaultPlayerName,
                Player1 = P1,
                Player2 = P2,
                Gamepad = Pad
            };
            File.WriteAllText(configPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }

    public void ResetLatches()
    {
        for (int i = 0; i < _latches.Length; i++)
            _latches[i].Reset();
    }

    /// <summary>
    /// Refreshes connected gamepads (0..7) and returns a toast message whenever a pad connects/disconnects.
    /// </summary>
    public string? PollHotPlug()
    {
        _connectedList.Clear();
        int mask = 0;
        string? toast = null;

        for (int i = 0; i < MaxTrackedGamepads; i++)
        {
            bool avail = Raylib.IsGamepadAvailable(i);
            if (avail)
            {
                mask |= 1 << i;
                string rawName = Raylib.GetGamepadName_(i);
                if (string.IsNullOrWhiteSpace(rawName)) rawName = $"Gamepad {i + 1}";
                var brand = GamepadMath.DetectBrand(rawName);
                _padNames[i] = rawName;
                _padBrands[i] = brand;
                _connectedList.Add(new ConnectedGamepadInfo(i, rawName, brand));

                if (_hotPlugInitialized && !_padConnected[i])
                {
                    LastActiveBrand = brand;
                    toast = $"Controle {i + 1} conectado [{GamepadMath.GetBrandTag(brand)}]: {ShortPadName(rawName)}";
                }
            }
            else if (_hotPlugInitialized && _padConnected[i])
            {
                _ltSeenNeg[i] = false;
                _rtSeenNeg[i] = false;
                toast = $"Controle {i + 1} desconectado.";
            }
            _padConnected[i] = avail;
        }

        ConnectedGamepadMask = mask;
        _hotPlugInitialized = true;
        return toast;
    }

    public bool IsAnyGamepadPausePressed()
    {
        for (int i = 0; i < _connectedList.Count; i++)
        {
            int idx = _connectedList[i].Index;
            if (Raylib.IsGamepadButtonPressed(idx, Pad.Pause))
            {
                MarkGamepadActive(idx);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Samples unified gamepad UI navigation (D-pad + left stick with smooth repeat + A/B/LB/RB/X/Y/Start).
    /// </summary>
    public MenuNavInput PollMenuNavigation(double dtSeconds, bool blockTextEditing = false)
    {
        var nav = new MenuNavInput();
        if (Raylib.GetKeyPressed() != 0)
            LastInputWasGamepad = false;

        int heldY = 0;
        int heldX = 0;

        for (int i = 0; i < _connectedList.Count; i++)
        {
            int pad = _connectedList[i].Index;
            var (lx, ly, _) = GamepadMath.ApplyRadialDeadzone(
                Raylib.GetGamepadAxisMovement(pad, GamepadAxis.LeftX),
                Raylib.GetGamepadAxisMovement(pad, GamepadAxis.LeftY),
                MathF.Max(Pad.Deadzone, 0.30f));

            if (Raylib.IsGamepadButtonDown(pad, GamepadButton.LeftFaceUp) || ly < -0.50f) heldY = -1;
            else if (Raylib.IsGamepadButtonDown(pad, GamepadButton.LeftFaceDown) || ly > 0.50f) heldY = 1;

            if (Raylib.IsGamepadButtonDown(pad, GamepadButton.LeftFaceLeft) || lx < -0.50f) heldX = -1;
            else if (Raylib.IsGamepadButtonDown(pad, GamepadButton.LeftFaceRight) || lx > 0.50f) heldX = 1;

            if (Raylib.IsGamepadButtonPressed(pad, GamepadButton.RightFaceDown)) { nav.Confirm = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
            if (Raylib.IsGamepadButtonPressed(pad, GamepadButton.RightFaceRight)) { nav.Cancel = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
            if (Raylib.IsGamepadButtonPressed(pad, Pad.Pause)) { nav.Pause = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
            if (Raylib.IsGamepadButtonPressed(pad, GamepadButton.LeftTrigger1)) { nav.PrevTab = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
            if (Raylib.IsGamepadButtonPressed(pad, GamepadButton.RightTrigger1)) { nav.NextTab = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
            if (Raylib.IsGamepadButtonPressed(pad, GamepadButton.RightFaceLeft)) { nav.ActionX = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
            if (Raylib.IsGamepadButtonPressed(pad, GamepadButton.RightFaceUp)) { nav.ActionY = true; nav.AnyGamepadPressed = true; MarkGamepadActive(pad); }
        }

        // Also allow keyboard Up/Down arrow menu selection when not typing in a text box
        if (!blockTextEditing)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.Up)) nav.Up = true;
            if (Raylib.IsKeyPressed(KeyboardKey.Down)) nav.Down = true;
        }

        if (heldY != 0)
        {
            nav.AnyGamepadPressed = true;
            LastInputWasGamepad = true;
            if (heldY != _navHeldDirY)
            {
                _navHeldDirY = heldY;
                _navRepeatTimerY = 0.36;
                if (heldY < 0) nav.Up = true; else nav.Down = true;
            }
            else
            {
                _navRepeatTimerY -= dtSeconds;
                if (_navRepeatTimerY <= 0)
                {
                    _navRepeatTimerY = 0.12;
                    if (heldY < 0) nav.Up = true; else nav.Down = true;
                }
            }
        }
        else
        {
            _navHeldDirY = 0;
            _navRepeatTimerY = 0;
        }

        if (heldX != 0)
        {
            nav.AnyGamepadPressed = true;
            LastInputWasGamepad = true;
            if (heldX != _navHeldDirX)
            {
                _navHeldDirX = heldX;
                _navRepeatTimerX = 0.36;
                if (heldX < 0) nav.Left = true; else nav.Right = true;
            }
            else
            {
                _navRepeatTimerX -= dtSeconds;
                if (_navRepeatTimerX <= 0)
                {
                    _navRepeatTimerX = 0.12;
                    if (heldX < 0) nav.Left = true; else nav.Right = true;
                }
            }
        }
        else
        {
            _navHeldDirX = 0;
            _navRepeatTimerX = 0;
        }

        return nav;
    }

    public bool TryCaptureRemapButton(out GamepadButton captured)
    {
        for (int i = 0; i < _connectedList.Count; i++)
        {
            int pad = _connectedList[i].Index;
            for (int b = 0; b < RemappableButtons.Length; b++)
            {
                var btn = RemappableButtons[b];
                if (Raylib.IsGamepadButtonPressed(pad, btn))
                {
                    MarkGamepadActive(pad);
                    captured = btn;
                    return true;
                }
            }
        }
        captured = GamepadButton.Unknown;
        return false;
    }

    public float GetNormalizedTrigger(int padIndex, bool rightTrigger)
    {
        if ((uint)padIndex >= MaxTrackedGamepads || !Raylib.IsGamepadAvailable(padIndex))
            return 0f;
        float raw = Raylib.GetGamepadAxisMovement(padIndex, rightTrigger ? GamepadAxis.RightTrigger : GamepadAxis.LeftTrigger);
        if (raw < -0.05f)
        {
            if (rightTrigger) _rtSeenNeg[padIndex] = true;
            else _ltSeenNeg[padIndex] = true;
        }
        bool seen = rightTrigger ? _rtSeenNeg[padIndex] : _ltSeenNeg[padIndex];
        return GamepadMath.NormalizeTriggerAxis(raw, seen);
    }

    public string FormatGamepadButton(GamepadButton btn, GamepadBrand? brandOverride = null)
    {
        var brand = brandOverride ?? LastActiveBrand;
        return btn switch
        {
            GamepadButton.RightFaceDown => GamepadMath.GetGlyph(brand, "South"),
            GamepadButton.RightFaceRight => GamepadMath.GetGlyph(brand, "East"),
            GamepadButton.RightFaceLeft => GamepadMath.GetGlyph(brand, "West"),
            GamepadButton.RightFaceUp => GamepadMath.GetGlyph(brand, "North"),
            GamepadButton.LeftTrigger1 => GamepadMath.GetGlyph(brand, "LB"),
            GamepadButton.RightTrigger1 => GamepadMath.GetGlyph(brand, "RB"),
            GamepadButton.LeftTrigger2 => GamepadMath.GetGlyph(brand, "LT"),
            GamepadButton.RightTrigger2 => GamepadMath.GetGlyph(brand, "RT"),
            GamepadButton.MiddleRight => GamepadMath.GetGlyph(brand, "Start"),
            GamepadButton.MiddleLeft => GamepadMath.GetGlyph(brand, "Select"),
            GamepadButton.LeftThumb => "[L3]",
            GamepadButton.RightThumb => "[R3]",
            _ => btn.ToString()
        };
    }

    /// <summary>
    /// Must be called once every render frame (60+ FPS) so quick taps and double-taps
    /// between 24 Hz simulation ticks are never missed (for up to 4 local players).
    /// </summary>
    public void PollRenderFrame(double nowSeconds, bool allowP1SinglePlayerFallback = false, int localHumanCount = 2)
    {
        int count = Math.Clamp(localHumanCount, 1, MaxLocalPlayers);
        for (int slot = 0; slot < count; slot++)
        {
            _latches[slot].Poll(ReadLiveLocalSlot(slot, allowP1SinglePlayerFallback && slot == 0), nowSeconds);
        }
    }

    public InputFrame ConsumeLocalPlayer(int slotIndex, int tick, int playerId, bool allowP1SinglePlayerFallback = false)
    {
        int slot = Math.Clamp(slotIndex, 0, MaxLocalPlayers - 1);
        var live = ReadLiveLocalSlot(slot, allowP1SinglePlayerFallback && slot == 0);
        return new InputFrame(tick, playerId, _latches[slot].Consume(live));
    }

    public InputFrame ConsumePlayer1(int tick, int playerId, bool allowSinglePlayerFallback = false)
        => ConsumeLocalPlayer(0, tick, playerId, allowSinglePlayerFallback);

    public InputFrame ConsumePlayer2(int tick, int playerId)
        => ConsumeLocalPlayer(1, tick, playerId, allowP1SinglePlayerFallback: false);

    public InputFrame SamplePlayer1(int tick, int playerId, bool allowArrowFallback = false)
        => new(tick, playerId, ReadLivePlayer1(allowArrowFallback));

    public InputFrame SamplePlayer2(int tick, int playerId)
        => new(tick, playerId, ReadLivePlayer2());

    public int GetAssignedGamepadIndex(int localSlot)
    {
        // When SharePad0WithP1 is false (1 keyboard for P1 + 1 controller for P2), P2 gets Pad 0, P3 gets Pad 1, P4 gets Pad 2
        if (!SharePad0WithP1)
            return localSlot == 0 ? -1 : localSlot - 1;
        return localSlot;
    }

    private InputButtons ReadLiveLocalSlot(int slot, bool allowP1SinglePlayerFallback) => slot switch
    {
        0 => ReadLivePlayer1(allowP1SinglePlayerFallback),
        1 => ReadLivePlayer2(),
        2 => SampleGamepad(GetAssignedGamepadIndex(2)),
        3 => SampleGamepad(GetAssignedGamepadIndex(3)),
        _ => InputButtons.None
    };

    private InputButtons ReadLivePlayer1(bool allowSinglePlayerFallback)
    {
        var kb = SampleKeyboard(P1);
        if (allowSinglePlayerFallback && !CustomKeyboardBindings)
        {
            if (ActivePreset == ControlPreset.ModernWasd)
            {
                if (Raylib.IsKeyDown(KeyboardKey.Left)) kb |= InputButtons.Left;
                if (Raylib.IsKeyDown(KeyboardKey.Right)) kb |= InputButtons.Right;
                if (Raylib.IsKeyDown(KeyboardKey.Up)) kb |= InputButtons.Up;
                if (Raylib.IsKeyDown(KeyboardKey.Down)) kb |= InputButtons.Down | InputButtons.Kneel;
                if (Raylib.IsKeyDown(KeyboardKey.J)) kb |= InputButtons.Melee;
                if (Raylib.IsKeyDown(KeyboardKey.K)) kb |= InputButtons.Fire;
                if (Raylib.IsKeyDown(KeyboardKey.L)) kb |= InputButtons.Throw;
            }
            else
            {
                if (Raylib.IsKeyDown(KeyboardKey.Space)) kb |= InputButtons.Jump;
            }
        }
        if (kb != InputButtons.None) LastInputWasGamepad = false;

        int padIdx = allowSinglePlayerFallback ? 0 : GetAssignedGamepadIndex(0);
        var gp = padIdx >= 0 ? SampleGamepad(padIdx) : InputButtons.None;
        return kb | gp;
    }

    private InputButtons ReadLivePlayer2()
    {
        var kb = SampleKeyboard(P2);
        if (ActivePreset == ControlPreset.ModernWasd && !CustomKeyboardBindings)
        {
            if (Raylib.IsKeyDown(KeyboardKey.J)) kb |= InputButtons.Melee;
            if (Raylib.IsKeyDown(KeyboardKey.K)) kb |= InputButtons.Fire;
            if (Raylib.IsKeyDown(KeyboardKey.L)) kb |= InputButtons.Throw;
            if (Raylib.IsKeyDown(KeyboardKey.Enter)) kb |= InputButtons.Jump;
            if (Raylib.IsKeyDown(KeyboardKey.U)) kb |= InputButtons.Pickup;
            if (Raylib.IsKeyDown(KeyboardKey.O)) kb |= InputButtons.Drop;
            if (Raylib.IsKeyDown(KeyboardKey.P)) kb |= InputButtons.Powerup;
        }
        int padIdx = GetAssignedGamepadIndex(1);
        return kb | (padIdx >= 0 ? SampleGamepad(padIdx) : InputButtons.None);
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

    private InputButtons SampleGamepad(int padIndex)
    {
        if ((uint)padIndex >= MaxTrackedGamepads || !Raylib.IsGamepadAvailable(padIndex))
            return InputButtons.None;

        InputButtons b = InputButtons.None;
        var (lx, ly, _) = GamepadMath.ApplyRadialDeadzone(
            Raylib.GetGamepadAxisMovement(padIndex, GamepadAxis.LeftX),
            Raylib.GetGamepadAxisMovement(padIndex, GamepadAxis.LeftY),
            Pad.Deadzone);

        if (lx < -0.25f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceLeft)) b |= InputButtons.Left;
        if (lx > 0.25f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceRight)) b |= InputButtons.Right;
        if (ly < -0.35f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceUp))
        {
            b |= InputButtons.Up;
            if (Pad.LeftStickUpToJump && ly < -0.65f) b |= InputButtons.Jump;
        }
        if (ly > 0.35f || Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceDown))
            b |= InputButtons.Down | InputButtons.Kneel;

        if (IsPadDown(padIndex, Pad.Jump)) b |= InputButtons.Jump;
        if (IsPadDown(padIndex, Pad.KneelRoll)) b |= InputButtons.Kneel | InputButtons.Down;
        if (IsPadDown(padIndex, Pad.Melee)) b |= InputButtons.Melee;
        if (IsPadDown(padIndex, Pad.Aim)) b |= InputButtons.AimHold;
        if (IsPadDown(padIndex, Pad.Fire)) b |= InputButtons.Fire;
        if (IsPadDown(padIndex, Pad.Dive)) b |= InputButtons.DiveAction;
        if (IsPadDown(padIndex, Pad.Throw)) b |= InputButtons.Throw;
        if (IsPadDown(padIndex, Pad.Pickup)) b |= InputButtons.Pickup;
        if (IsPadDown(padIndex, Pad.Sprint)) b |= InputButtons.Sprint;
        if (IsPadDown(padIndex, Pad.Powerup)) b |= InputButtons.Powerup;
        if (IsPadDown(padIndex, Pad.Drop)) b |= InputButtons.Drop;

        // Analog triggers (handles Xbox/XInput/GLFW drivers reporting triggers on [-1, +1] axis only)
        float rt = GetNormalizedTrigger(padIndex, rightTrigger: true);
        float lt = GetNormalizedTrigger(padIndex, rightTrigger: false);
        if (Pad.RightTriggerAxisFires && rt > 0.28f) b |= InputButtons.Fire;
        if (Pad.Preset == GamepadPreset.ClassicArcade && rt > 0.30f) b |= InputButtons.Sprint;
        if (Pad.LeftTriggerAxisAims && lt > 0.24f) b |= InputButtons.AimHold;
        if (Pad.LeftTriggerAxisPowerup && lt > 0.30f) b |= InputButtons.Powerup;

        // SFD Pro: fluid stick sprint when pushing Left Stick hard horizontally (>= 85%) while not aiming
        bool aimingActive = (b & (InputButtons.AimHold | InputButtons.Fire)) != 0;
        if (Pad.AutoStickSprint && !aimingActive && MathF.Abs(lx) >= 0.85f)
            b |= InputButtons.Sprint;

        // SFD Pro: D-Pad Up doubles as convenient Powerup activation when not aiming
        if (Pad.Preset == GamepadPreset.SfdPro && !aimingActive &&
            Raylib.IsGamepadButtonDown(padIndex, GamepadButton.LeftFaceUp))
        {
            b |= InputButtons.Powerup;
        }

        // Right-stick aiming pitch & turn control while aiming (L2 AimHold or R2 Fire!)
        if (Pad.EnableRightStickAim)
        {
            float rx = Raylib.GetGamepadAxisMovement(padIndex, GamepadAxis.RightX);
            float ry = Raylib.GetGamepadAxisMovement(padIndex, GamepadAxis.RightY);
            var aimBits = GamepadMath.ComputeRightStickAimButtons(rx, ry, Pad.Deadzone, aimingActive);
            if (aimBits != InputButtons.None)
            {
                // Right stick vertical takes priority for pitch while aiming
                if ((aimBits & (InputButtons.Up | InputButtons.Down)) != 0)
                    b = (b & ~(InputButtons.Up | InputButtons.Down)) | (aimBits & (InputButtons.Up | InputButtons.Down));
                if ((aimBits & (InputButtons.Left | InputButtons.Right)) != 0)
                    b = (b & ~(InputButtons.Left | InputButtons.Right)) | (aimBits & (InputButtons.Left | InputButtons.Right));
            }
        }

        if (b != InputButtons.None)
            MarkGamepadActive(padIndex);

        return b;
    }

    private static bool IsPadDown(int padIndex, GamepadButton btn)
        => btn != GamepadButton.Unknown && Raylib.IsGamepadButtonDown(padIndex, btn);

    private void MarkGamepadActive(int padIndex)
    {
        LastInputWasGamepad = true;
        if ((uint)padIndex < MaxTrackedGamepads)
            LastActiveBrand = _padBrands[padIndex];
    }

    private static string ShortPadName(string raw)
        => raw.Length <= 28 ? raw : raw[..28].TrimEnd() + "...";
}
