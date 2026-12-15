using System.Numerics;
using System.Text;
using Raylib_cs;

namespace Superfighters.Client.UI;

/// <summary>
/// Crisp UTF-8 / Latin-1 UI text helper for Raylib-cs.
/// Loads a system TrueType font with codepoints 32..255 so Portuguese/European player names
/// (e.g. "João Kauê") render properly instead of missing-glyph '?' blocks.
/// Falls back cleanly to Raylib's built-in bitmap font with ASCII diacritic transliteration.
/// </summary>
public static class UiText
{
    private static Font _font;
    private static Font _titleFont;
    private static bool _hasCustomFont;
    private static bool _hasTitleFont;
    private static readonly Dictionary<(string Text, int Size, bool IsTitle), int> _measureCache = new(256);
    private const int MaxMeasureCacheEntries = 1024;

    public static bool HasCustomFont => _hasCustomFont;

    public static void Initialize()
    {
        if (_hasCustomFont) return;

        string? winFonts = null;
        try { winFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts); } catch { }

        string[] candidates =
        {
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "segoeui.ttf") : "",
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "arial.ttf") : "",
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "consola.ttf") : "",
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "tahoma.ttf") : "",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"
        };

        int[] codepoints = BuildLatin1Codepoints();
        foreach (string path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            try
            {
                Font loaded = Raylib.LoadFontEx(path, 32, codepoints, codepoints.Length);
                if (loaded.Texture.Id != 0 && loaded.GlyphCount >= 180)
                {
                    Raylib.SetTextureFilter(loaded.Texture, TextureFilter.Bilinear);
                    _font = loaded;
                    _hasCustomFont = true;
                    break;
                }
                if (loaded.Texture.Id != 0)
                    Raylib.UnloadFont(loaded);
            }
            catch
            {
                // Try next system font candidate
            }
        }

        // Bold condensed display font for arcade titles & menu rail items (hybrid typography w/ PT-BR Latin-1)
        string[] titleCandidates =
        {
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "bahnschrift.ttf") : "",
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "segoeuib.ttf") : "",
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "arialbd.ttf") : "",
            !string.IsNullOrEmpty(winFonts) ? Path.Combine(winFonts, "consolab.ttf") : "",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"
        };

        foreach (string path in titleCandidates)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            try
            {
                Font loaded = Raylib.LoadFontEx(path, 38, codepoints, codepoints.Length);
                if (loaded.Texture.Id != 0 && loaded.GlyphCount >= 180)
                {
                    Raylib.SetTextureFilter(loaded.Texture, TextureFilter.Bilinear);
                    _titleFont = loaded;
                    _hasTitleFont = true;
                    break;
                }
                if (loaded.Texture.Id != 0)
                    Raylib.UnloadFont(loaded);
            }
            catch
            {
                // Fallback to regular font
            }
        }
    }

    public static void Unload()
    {
        _measureCache.Clear();
        if (_hasCustomFont)
        {
            Raylib.UnloadFont(_font);
            _font = default;
            _hasCustomFont = false;
        }
        if (_hasTitleFont)
        {
            Raylib.UnloadFont(_titleFont);
            _titleFont = default;
            _hasTitleFont = false;
        }
    }

    public static void DrawTitle(string? text, int x, int y, int fontSize, Color color, bool shadow = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (shadow)
            DrawTitleCore(text, x + 2, y + 2, fontSize, new Color((byte)0, (byte)0, (byte)0, (byte)Math.Min((int)color.A, 210)));
        DrawTitleCore(text, x, y, fontSize, color);
    }

    private static void DrawTitleCore(string text, int x, int y, int fontSize, Color color)
    {
        if (_hasTitleFont)
        {
            float scaledSize = fontSize * 1.18f;
            float spacing = MathF.Max(0.8f, fontSize * 0.055f);
            Raylib.DrawTextEx(_titleFont, text, new Vector2(x, y - fontSize * 0.08f), scaledSize, spacing, color);
        }
        else
        {
            Draw(text, x, y, fontSize, color);
        }
    }

    public static int MeasureTitle(string? text, int fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var key = (text, fontSize, true);
        if (_measureCache.TryGetValue(key, out int cached))
            return cached;
        int w;
        if (_hasTitleFont)
        {
            float scaledSize = fontSize * 1.18f;
            float spacing = MathF.Max(0.8f, fontSize * 0.055f);
            w = (int)MathF.Ceiling(Raylib.MeasureTextEx(_titleFont, text, scaledSize, spacing).X);
        }
        else
        {
            w = Measure(text, fontSize);
        }
        if (_measureCache.Count >= MaxMeasureCacheEntries) _measureCache.Clear();
        _measureCache[key] = w;
        return w;
    }

    public static void Draw(string? text, int x, int y, int fontSize, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (_hasCustomFont)
        {
            float scaledSize = fontSize * 1.15f;
            float spacing = MathF.Max(0.4f, fontSize * 0.03f);
            Raylib.DrawTextEx(_font, text, new Vector2(x, y - fontSize * 0.08f), scaledSize, spacing, color);
        }
        else
        {
            Raylib.DrawText(TransliterateToAscii(text), x, y, fontSize, color);
        }
    }

    public static int Measure(string? text, int fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var key = (text, fontSize, false);
        if (_measureCache.TryGetValue(key, out int cached))
            return cached;
        int w;
        if (_hasCustomFont)
        {
            float scaledSize = fontSize * 1.15f;
            float spacing = MathF.Max(0.4f, fontSize * 0.03f);
            w = (int)MathF.Ceiling(Raylib.MeasureTextEx(_font, text, scaledSize, spacing).X);
        }
        else
        {
            w = Raylib.MeasureText(TransliterateToAscii(text), fontSize);
        }
        if (_measureCache.Count >= MaxMeasureCacheEntries) _measureCache.Clear();
        _measureCache[key] = w;
        return w;
    }

    /// <summary>
    /// Locale-independent Latin-1 diacritic transliteration (safe under InvariantGlobalization).
    /// </summary>
    public static string TransliterateToAscii(string input)
    {
        bool needsFix = false;
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] > 126) { needsFix = true; break; }
        }
        if (!needsFix) return input;

        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            sb.Append(c switch
            {
                >= ' ' and <= '~' => c,
                'À' or 'Á' or 'Â' or 'Ã' or 'Ä' or 'Å' => 'A',
                'à' or 'á' or 'â' or 'ã' or 'ä' or 'å' => 'a',
                'Ç' => 'C',
                'ç' => 'c',
                'È' or 'É' or 'Ê' or 'Ë' => 'E',
                'è' or 'é' or 'ê' or 'ë' => 'e',
                'Ì' or 'Í' or 'Î' or 'Ï' => 'I',
                'ì' or 'í' or 'î' or 'ï' => 'i',
                'Ñ' => 'N',
                'ñ' => 'n',
                'Ò' or 'Ó' or 'Ô' or 'Õ' or 'Ö' or 'Ø' => 'O',
                'ò' or 'ó' or 'ô' or 'õ' or 'ö' or 'ø' => 'o',
                'Ù' or 'Ú' or 'Û' or 'Ü' => 'U',
                'ù' or 'ú' or 'û' or 'ü' => 'u',
                'Ý' => 'Y',
                'ý' or 'ÿ' => 'y',
                'º' or '°' => 'o',
                'ª' => 'a',
                '–' or '—' => '-',
                '•' or '·' => '|',
                '…' => '.',
                '→' or '▸' => '>',
                '←' => '<',
                '↑' => '^',
                '↓' => 'v',
                '★' => '*',
                '×' => 'x',
                _ => '?'
            });
        }
        return sb.ToString();
    }

    private static int[] BuildLatin1Codepoints()
    {
        // Printable ASCII (32..126) + Latin-1 Supplement (160..255) + common UI punctuation/arrows
        var list = new List<int>(95 + 96 + 10);
        for (int cp = 32; cp <= 126; cp++) list.Add(cp);
        for (int cp = 160; cp <= 255; cp++) list.Add(cp);
        list.Add(0x2013); // en-dash –
        list.Add(0x2014); // em-dash —
        list.Add(0x2022); // bullet •
        list.Add(0x2026); // ellipsis …
        list.Add(0x2190); // ←
        list.Add(0x2191); // ↑
        list.Add(0x2192); // →
        list.Add(0x2193); // ↓
        list.Add(0x25B8); // ▸
        list.Add(0x2605); // ★
        return list.ToArray();
    }
}
