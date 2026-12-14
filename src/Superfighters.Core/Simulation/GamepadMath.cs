using System.Text.Json.Serialization;

namespace Superfighters.Core.Simulation;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GamepadBrand : byte
{
    Generic = 0,
    Xbox = 1,
    PlayStation = 2,
    Nintendo = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GamepadPreset : byte
{
    ModernAction = 0,
    ClassicArcade = 1,
    SfdPro = 2
}

/// <summary>
/// Pure headless gamepad helpers: brand auto-detection, glyph formatting, radial deadzone with
/// smooth rescaling, trigger axis normalization, and deterministic right-stick aiming translation.
/// </summary>
public static class GamepadMath
{
    public static GamepadBrand DetectBrand(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return GamepadBrand.Generic;

        string n = deviceName.ToLowerInvariant();
        if (n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("playstation") ||
            n.Contains("ps4") || n.Contains("ps5") || n.Contains("ps3") || n.Contains("sony") ||
            n.Contains("wireless controller"))
            return GamepadBrand.PlayStation;

        if (n.Contains("xbox") || n.Contains("xinput") || n.Contains("x-box") ||
            n.Contains("microsoft") || n.Contains("360") || n.Contains("series x") || n.Contains("series s"))
            return GamepadBrand.Xbox;

        if (n.Contains("nintendo") || n.Contains("switch") || n.Contains("joy-con") ||
            n.Contains("pro controller") || n.Contains("gamecube"))
            return GamepadBrand.Nintendo;

        return GamepadBrand.Generic;
    }

    /// <summary>
    /// Applies a radial deadzone and rescales the remaining magnitude smoothly across [0, 1].
    /// Prevents diagonal clipping caused by naive independent X/Y square thresholds.
    /// </summary>
    public static (float X, float Y, float Magnitude) ApplyRadialDeadzone(float rawX, float rawY, float deadzone)
    {
        float dz = Math.Clamp(deadzone, 0.05f, 0.75f);
        float len = MathF.Sqrt(rawX * rawX + rawY * rawY);
        if (len <= dz || len < 1e-6f)
            return (0f, 0f, 0f);

        float clampedLen = MathF.Min(len, 1f);
        float normMag = Math.Clamp((clampedLen - dz) / (1f - dz), 0f, 1f);
        float scale = normMag / len;
        return (rawX * scale, rawY * scale, normMag);
    }

    /// <summary>
    /// Normalizes a Raylib/GLFW analog trigger axis into [0, 1].
    /// GLFW reports triggers on [-1, +1] once touched (-1 = released, +1 = pressed),
    /// while untouched axes may initially read 0.0 until a negative value is observed.
    /// </summary>
    public static float NormalizeTriggerAxis(float rawAxis, bool seenNegativeBaseline)
    {
        if (seenNegativeBaseline || rawAxis < -0.05f)
            return Math.Clamp((rawAxis + 1f) * 0.5f, 0f, 1f);
        // Before baseline initializes at -1, require deliberate positive press (> 0.15)
        return rawAxis > 0.15f ? Math.Clamp(rawAxis, 0f, 1f) : 0f;
    }

    /// <summary>
    /// Translates right-stick deflection into deterministic Flash aiming direction bits
    /// while the player is aiming/holding Fire (keeping ushort InputButtons 100% replay-compatible).
    /// </summary>
    public static InputButtons ComputeRightStickAimButtons(float rx, float ry, float deadzone, bool isFireHeld)
    {
        var (ax, ay, mag) = ApplyRadialDeadzone(rx, ry, MathF.Max(deadzone, 0.25f));
        if (mag < 0.22f)
            return InputButtons.None;

        InputButtons bits = InputButtons.None;
        if (isFireHeld)
        {
            if (ay < -0.25f) bits |= InputButtons.Up;
            else if (ay > 0.25f) bits |= InputButtons.Down;

            if (ax < -0.45f) bits |= InputButtons.Left;
            else if (ax > 0.45f) bits |= InputButtons.Right;
        }
        return bits;
    }

    public static string GetBrandTag(GamepadBrand brand) => brand switch
    {
        GamepadBrand.Xbox => "XBOX",
        GamepadBrand.PlayStation => "PS",
        GamepadBrand.Nintendo => "SWITCH",
        _ => "PAD"
    };

    /// <summary>
    /// ASCII/Latin-1 safe button glyph labels matching controller brand (zero missing-glyph boxes).
    /// Tokens: South, East, West, North, LB, RB, LT, RT, Start, Select.
    /// </summary>
    public static string GetGlyph(GamepadBrand brand, string token) => (brand, token) switch
    {
        (GamepadBrand.PlayStation, "South") => "[X]",
        (GamepadBrand.PlayStation, "East") => "[O]",
        (GamepadBrand.PlayStation, "West") => "[SQ]",
        (GamepadBrand.PlayStation, "North") => "[TRI]",
        (GamepadBrand.PlayStation, "LB") => "[L1]",
        (GamepadBrand.PlayStation, "RB") => "[R1]",
        (GamepadBrand.PlayStation, "LT") => "[L2]",
        (GamepadBrand.PlayStation, "RT") => "[R2]",
        (GamepadBrand.PlayStation, "Start") => "[OPT]",
        (GamepadBrand.PlayStation, "Select") => "[SHR]",

        (GamepadBrand.Nintendo, "South") => "[B]",
        (GamepadBrand.Nintendo, "East") => "[A]",
        (GamepadBrand.Nintendo, "West") => "[Y]",
        (GamepadBrand.Nintendo, "North") => "[X]",
        (GamepadBrand.Nintendo, "LB") => "[L]",
        (GamepadBrand.Nintendo, "RB") => "[R]",
        (GamepadBrand.Nintendo, "LT") => "[ZL]",
        (GamepadBrand.Nintendo, "RT") => "[ZR]",
        (GamepadBrand.Nintendo, "Start") => "[+]",
        (GamepadBrand.Nintendo, "Select") => "[-]",

        (GamepadBrand.Generic, "South") => "[B1]",
        (GamepadBrand.Generic, "East") => "[B2]",
        (GamepadBrand.Generic, "West") => "[B3]",
        (GamepadBrand.Generic, "North") => "[B4]",
        (GamepadBrand.Generic, "LB") => "[L1]",
        (GamepadBrand.Generic, "RB") => "[R1]",
        (GamepadBrand.Generic, "LT") => "[L2]",
        (GamepadBrand.Generic, "RT") => "[R2]",
        (GamepadBrand.Generic, "Start") => "[STR]",
        (GamepadBrand.Generic, "Select") => "[SEL]",

        // Xbox default
        (_, "South") => "[A]",
        (_, "East") => "[B]",
        (_, "West") => "[X]",
        (_, "North") => "[Y]",
        (_, "LB") => "[LB]",
        (_, "RB") => "[RB]",
        (_, "LT") => "[LT]",
        (_, "RT") => "[RT]",
        (_, "Start") => "[START]",
        (_, "Select") => "[VIEW]",
        _ => $"[{token}]"
    };

    public static string BuildHudPrompt(GamepadBrand brand, GamepadPreset preset)
    {
        string tag = GetBrandTag(brand);
        string south = GetGlyph(brand, "South");
        string east = GetGlyph(brand, "East");
        string west = GetGlyph(brand, "West");
        string north = GetGlyph(brand, "North");
        string lb = GetGlyph(brand, "LB");
        string rb = GetGlyph(brand, "RB");
        string lt = GetGlyph(brand, "LT");
        string rt = GetGlyph(brand, "RT");
        string start = GetGlyph(brand, "Start");

        return preset switch
        {
            GamepadPreset.SfdPro => $"[{tag} SFD]: {lt}Mirar+{rt}Atirar {rb}Mergulho {south}Pular {east}Rolar {west}Melee {north}Pegar {lb}Gran  |  {start}Pausa",
            GamepadPreset.ClassicArcade => $"[{tag}]: Stick/D-Pad + {south}Pular {west}Melee {east}Atirar {north}Gran {rt}Correr {lb}Pegar {lt}Powerup  |  {start}Pausa",
            _ => $"[{tag}]: Stick + {south}Pular {west}Melee {rt}/{east}Atirar(R-Stick:Mira) {rb}Gran {north}Pegar {lb}Correr {lt}Powerup  |  {start}Pausa"
        };
    }
}
