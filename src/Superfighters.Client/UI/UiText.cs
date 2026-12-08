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
    private static bool _hasCustomFont;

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
                    return;
                }
                if (loaded.Texture.Id != 0)
                    Raylib.UnloadFont(loaded);
            }
            catch
            {
                // Try next system font candidate
            }
        }
    }

    public static void Unload()
    {
        if (!_hasCustomFont) return;
        Raylib.UnloadFont(_font);
        _font = default;
        _hasCustomFont = false;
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
        if (_hasCustomFont)
        {
            float scaledSize = fontSize * 1.15f;
            float spacing = MathF.Max(0.4f, fontSize * 0.03f);
            return (int)MathF.Ceiling(Raylib.MeasureTextEx(_font, text, scaledSize, spacing).X);
        }
        return Raylib.MeasureText(TransliterateToAscii(text), fontSize);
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
                _ => '?'
            });
        }
        return sb.ToString();
    }

    private static int[] BuildLatin1Codepoints()
    {
        // Printable ASCII (32..126) + Latin-1 Supplement (160..255)
        var list = new List<int>(95 + 96);
        for (int cp = 32; cp <= 126; cp++) list.Add(cp);
        for (int cp = 160; cp <= 255; cp++) list.Add(cp);
        return list.ToArray();
    }
}
