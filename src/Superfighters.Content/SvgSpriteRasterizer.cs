using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Superfighters.Content.Models;

namespace Superfighters.Content;

public sealed class RasterizedSvgSprite
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Rgba { get; init; } = Array.Empty<byte>();
    public byte[] EraseMask { get; init; } = Array.Empty<byte>();
    public bool IsOverlay { get; init; }
    public string? BaseCharacter { get; init; }
    public float? AnchorX { get; init; }
    public float? AnchorY { get; init; }
    public float? Scale { get; init; }
}

/// <summary>
/// Zero-dependency Pixel-Vector SVG rasterizer and run-length exporter (pure C#, no Raylib/Skia required).
/// Supports crisp pixel-art SVGs (&lt;rect&gt;, &lt;path&gt; M/L/H/V/Z, &lt;polygon&gt;, &lt;circle&gt;, &lt;ellipse&gt;, &lt;line&gt;),
/// nested &lt;g&gt; transforms (translate/scale), semantic recolorable layers (data-slot="skin|torso|sleeves|hair|beard|shades|detail|outline"),
/// and cutout masking (data-slot="eraser" or fill="erase") for editing directly over Johnny/Boris/etc. with ZERO PNGs on disk.
/// </summary>
public static class SvgSpriteRasterizer
{
    public const int MaxRasterDimension = 512;

    private readonly record struct DrawStyle(
        string? Fill,
        string? Stroke,
        float StrokeWidth,
        float Opacity,
        SemanticSlot Slot,
        float Tx,
        float Ty,
        float Sx,
        float Sy);

    public static RasterizedSvgSprite? RasterizeFile(
        string svgPath,
        CharacterPaletteDef? palette = null,
        int? targetWidth = null,
        int? targetHeight = null)
    {
        if (string.IsNullOrWhiteSpace(svgPath) || !File.Exists(svgPath))
            return null;
        return RasterizeXml(File.ReadAllText(svgPath), palette, targetWidth, targetHeight);
    }

    public static RasterizedSvgSprite? RasterizeXml(
        string svgContent,
        CharacterPaletteDef? palette = null,
        int? targetWidth = null,
        int? targetHeight = null)
    {
        if (string.IsNullOrWhiteSpace(svgContent))
            return null;

        XDocument doc;
        try
        {
            doc = XDocument.Parse(svgContent, LoadOptions.None);
        }
        catch
        {
            return null;
        }

        var root = doc.Root;
        if (root == null || !root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
            return null;

        float vbX = 0, vbY = 0, vbW = 0, vbH = 0;
        string? vbAttr = Attr(root, "viewBox");
        if (!string.IsNullOrWhiteSpace(vbAttr))
        {
            var nums = ParseNumberList(vbAttr);
            if (nums.Count >= 4 && nums[2] > 0 && nums[3] > 0)
            {
                vbX = nums[0];
                vbY = nums[1];
                vbW = nums[2];
                vbH = nums[3];
            }
        }

        float attrW = ParseLength(Attr(root, "width"), vbW > 0 ? vbW : 32);
        float attrH = ParseLength(Attr(root, "height"), vbH > 0 ? vbH : 29);
        if (vbW <= 0) vbW = attrW;
        if (vbH <= 0) vbH = attrH;

        int outW = Math.Clamp(targetWidth ?? (int)MathF.Round(attrW), 1, MaxRasterDimension);
        int outH = Math.Clamp(targetHeight ?? (int)MathF.Round(attrH), 1, MaxRasterDimension);

        float rootSx = outW / MathF.Max(0.001f, vbW);
        float rootSy = outH / MathF.Max(0.001f, vbH);
        float rootTx = -vbX * rootSx;
        float rootTy = -vbY * rootSy;

        string? mode = Attr(root, "data-mode");
        bool isOverlay = string.Equals(mode, "overlay", StringComparison.OrdinalIgnoreCase);

        var rgba = new byte[outW * outH * 4];
        var erase = new byte[outW * outH];

        var initialStyle = new DrawStyle(
            Fill: Attr(root, "fill") ?? "#000000",
            Stroke: Attr(root, "stroke"),
            StrokeWidth: ParseLength(Attr(root, "stroke-width"), 1f),
            Opacity: Math.Clamp(ParseFloat(Attr(root, "opacity"), 1f), 0f, 1f),
            Slot: CharacterPaletteRules.ParseSlotName(Attr(root, "data-slot")),
            Tx: rootTx,
            Ty: rootTy,
            Sx: rootSx,
            Sy: rootSy);

        WalkElement(root, initialStyle, palette, outW, outH, rgba, erase);

        return new RasterizedSvgSprite
        {
            Width = outW,
            Height = outH,
            Rgba = rgba,
            EraseMask = erase,
            IsOverlay = isOverlay,
            BaseCharacter = Attr(root, "data-base"),
            AnchorX = TryParseNullableFloat(Attr(root, "data-anchor-x")),
            AnchorY = TryParseNullableFloat(Attr(root, "data-anchor-y")),
            Scale = TryParseNullableFloat(Attr(root, "data-scale"))
        };
    }

    /// <summary>
    /// Composites a rasterized overlay SVG onto an existing RGBA buffer.
    /// Pixels flagged in EraseMask are punched transparent first; opaque/semi-transparent overlay pixels blend on top.
    /// </summary>
    public static void CompositeOver(byte[] dstRgba, int dstW, int dstH, int offsetX, int offsetY, RasterizedSvgSprite overlay)
    {
        for (int y = 0; y < overlay.Height; y++)
        {
            int dy = offsetY + y;
            if (dy < 0 || dy >= dstH) continue;
            for (int x = 0; x < overlay.Width; x++)
            {
                int dx = offsetX + x;
                if (dx < 0 || dx >= dstW) continue;

                int sPix = y * overlay.Width + x;
                int sIdx = sPix * 4;
                int dIdx = (dy * dstW + dx) * 4;

                if (overlay.EraseMask[sPix] != 0)
                {
                    dstRgba[dIdx] = 0;
                    dstRgba[dIdx + 1] = 0;
                    dstRgba[dIdx + 2] = 0;
                    dstRgba[dIdx + 3] = 0;
                }

                byte sa = overlay.Rgba[sIdx + 3];
                if (sa == 0) continue;

                if (sa == 255 || dstRgba[dIdx + 3] == 0)
                {
                    dstRgba[dIdx] = overlay.Rgba[sIdx];
                    dstRgba[dIdx + 1] = overlay.Rgba[sIdx + 1];
                    dstRgba[dIdx + 2] = overlay.Rgba[sIdx + 2];
                    dstRgba[dIdx + 3] = sa;
                }
                else
                {
                    float fa = sa / 255f;
                    float da = dstRgba[dIdx + 3] / 255f;
                    float outA = fa + da * (1f - fa);
                    if (outA <= 0.0001f) continue;
                    dstRgba[dIdx] = (byte)Math.Clamp((int)MathF.Round((overlay.Rgba[sIdx] * fa + dstRgba[dIdx] * da * (1f - fa)) / outA), 0, 255);
                    dstRgba[dIdx + 1] = (byte)Math.Clamp((int)MathF.Round((overlay.Rgba[sIdx + 1] * fa + dstRgba[dIdx + 1] * da * (1f - fa)) / outA), 0, 255);
                    dstRgba[dIdx + 2] = (byte)Math.Clamp((int)MathF.Round((overlay.Rgba[sIdx + 2] * fa + dstRgba[dIdx + 2] * da * (1f - fa)) / outA), 0, 255);
                    dstRgba[dIdx + 3] = (byte)Math.Clamp((int)MathF.Round(outA * 255f), 0, 255);
                }
            }
        }
    }

    /// <summary>
    /// Exports a crisp RGBA pixel sprite into compact, human-readable Pixel-Vector SVG
    /// with horizontal run-length merged &lt;rect&gt; elements grouped by semantic slot (&lt;g data-slot="..."&gt;).
    /// </summary>
    public static string ExportRgbaToPixelSvg(
        int width,
        int height,
        ReadOnlySpan<byte> rgba,
        ReadOnlySpan<SemanticSlot> slots = default,
        ReadOnlySpan<byte> eraseMask = default,
        bool isOverlay = false,
        string? baseCharacter = null,
        float? anchorX = null,
        float? anchorY = null)
    {
        var groups = new Dictionary<(SemanticSlot Slot, string Fill), List<(int X, int Y, int W, int H)>>();
        bool hasSlots = slots.Length >= width * height;
        bool hasErase = eraseMask.Length >= width * height;

        // 1. Optional eraser runs first so rasterizer carves base pixels before painting new ones
        if (hasErase)
        {
            var eraseRects = new List<(int X, int Y, int W, int H)>();
            for (int y = 0; y < height; y++)
            {
                int x = 0;
                while (x < width)
                {
                    if (eraseMask[y * width + x] == 0) { x++; continue; }
                    int start = x;
                    while (x < width && eraseMask[y * width + x] != 0) x++;
                    eraseRects.Add((start, y, x - start, 1));
                }
            }
            if (eraseRects.Count > 0)
                groups[(SemanticSlot.Eraser, "erase")] = eraseRects;
        }

        // 2. Horizontal run-length merge of identical (slot, hex) pixels
        for (int y = 0; y < height; y++)
        {
            int x = 0;
            while (x < width)
            {
                int idx = (y * width + x) * 4;
                byte a = rgba[idx + 3];
                if (a == 0) { x++; continue; }

                byte r = rgba[idx], g = rgba[idx + 1], b = rgba[idx + 2];
                SemanticSlot slot = hasSlots ? slots[y * width + x] : SemanticSlot.None;
                int start = x;
                x++;
                while (x < width)
                {
                    int nIdx = (y * width + x) * 4;
                    if (rgba[nIdx] != r || rgba[nIdx + 1] != g || rgba[nIdx + 2] != b || rgba[nIdx + 3] != a)
                        break;
                    SemanticSlot nSlot = hasSlots ? slots[y * width + x] : SemanticSlot.None;
                    if (nSlot != slot) break;
                    x++;
                }

                string fill = a == 255 ? $"#{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}{a:X2}";
                var gk = (slot, fill);
                if (!groups.TryGetValue(gk, out var list))
                {
                    list = new List<(int, int, int, int)>();
                    groups[gk] = list;
                }
                list.Add((start, y, x - start, 1));
            }
        }

        var sb = new StringBuilder(1024);
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\" shape-rendering=\"crispEdges\"");
        if (isOverlay)
            sb.Append(" data-mode=\"overlay\"");
        if (!string.IsNullOrWhiteSpace(baseCharacter))
            sb.Append($" data-base=\"{EscapeXml(baseCharacter)}\"");
        if (anchorX.HasValue)
            sb.Append(CultureInfo.InvariantCulture, $" data-anchor-x=\"{anchorX.Value:0.###}\"");
        if (anchorY.HasValue)
            sb.Append(CultureInfo.InvariantCulture, $" data-anchor-y=\"{anchorY.Value:0.###}\"");
        sb.AppendLine(">");

        // Emit eraser first, then semantic layers in stable order
        var ordered = groups.OrderBy(k => k.Key.Slot == SemanticSlot.Eraser ? -1 : (int)k.Key.Slot)
                            .ThenBy(k => k.Key.Fill, StringComparer.Ordinal);
        foreach (var kv in ordered)
        {
            var (slot, fill) = kv.Key;
            if (slot == SemanticSlot.Eraser)
            {
                sb.AppendLine("  <g id=\"eraser\" data-slot=\"eraser\" fill=\"erase\">");
            }
            else if (slot != SemanticSlot.None)
            {
                string sid = CharacterPaletteRules.SlotToId(slot);
                sb.AppendLine($"  <g id=\"{sid}\" data-slot=\"{sid}\" fill=\"{fill}\">");
            }
            else
            {
                sb.AppendLine($"  <g fill=\"{fill}\">");
            }

            foreach (var (rx, ry, rw, rh) in kv.Value)
                sb.AppendLine(CultureInfo.InvariantCulture, $"    <rect x=\"{rx}\" y=\"{ry}\" width=\"{rw}\" height=\"{rh}\"/>");

            sb.AppendLine("  </g>");
        }

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static void WalkElement(
        XElement parent,
        DrawStyle inherited,
        CharacterPaletteDef? palette,
        int w,
        int h,
        byte[] rgba,
        byte[] erase)
    {
        foreach (var el in parent.Elements())
        {
            string tag = el.Name.LocalName.ToLowerInvariant();
            if (tag is "defs" or "title" or "desc" or "metadata" or "style")
                continue;
            if (string.Equals(Attr(el, "display"), "none", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Attr(el, "visibility"), "hidden", StringComparison.OrdinalIgnoreCase))
                continue;

            var style = InheritStyle(el, inherited);

            switch (tag)
            {
                case "g":
                case "svg":
                    WalkElement(el, style, palette, w, h, rgba, erase);
                    break;

                case "rect":
                {
                    float x = ParseFloat(Attr(el, "x"), 0f);
                    float y = ParseFloat(Attr(el, "y"), 0f);
                    float rw = ParseFloat(Attr(el, "width"), 0f);
                    float rh = ParseFloat(Attr(el, "height"), 0f);
                    if (rw <= 0 || rh <= 0) break;
                    if (TryResolveColor(style.Fill, style.Slot, style.Opacity * ParseFloat(Attr(el, "fill-opacity"), 1f), palette, out var col, out bool isErase))
                        FillRect(w, h, rgba, erase, x * style.Sx + style.Tx, y * style.Sy + style.Ty, rw * style.Sx, rh * style.Sy, col, isErase);
                    break;
                }

                case "circle":
                {
                    float cx = ParseFloat(Attr(el, "cx"), 0f);
                    float cy = ParseFloat(Attr(el, "cy"), 0f);
                    float r = ParseFloat(Attr(el, "r"), 0f);
                    if (r <= 0) break;
                    if (TryResolveColor(style.Fill, style.Slot, style.Opacity * ParseFloat(Attr(el, "fill-opacity"), 1f), palette, out var col, out bool isErase))
                        FillEllipse(w, h, rgba, erase, cx * style.Sx + style.Tx, cy * style.Sy + style.Ty, r * MathF.Abs(style.Sx), r * MathF.Abs(style.Sy), col, isErase);
                    break;
                }

                case "ellipse":
                {
                    float cx = ParseFloat(Attr(el, "cx"), 0f);
                    float cy = ParseFloat(Attr(el, "cy"), 0f);
                    float rx = ParseFloat(Attr(el, "rx"), 0f);
                    float ry = ParseFloat(Attr(el, "ry"), 0f);
                    if (rx <= 0 || ry <= 0) break;
                    if (TryResolveColor(style.Fill, style.Slot, style.Opacity * ParseFloat(Attr(el, "fill-opacity"), 1f), palette, out var col, out bool isErase))
                        FillEllipse(w, h, rgba, erase, cx * style.Sx + style.Tx, cy * style.Sy + style.Ty, rx * MathF.Abs(style.Sx), ry * MathF.Abs(style.Sy), col, isErase);
                    break;
                }

                case "line":
                {
                    float x1 = ParseFloat(Attr(el, "x1"), 0f) * style.Sx + style.Tx;
                    float y1 = ParseFloat(Attr(el, "y1"), 0f) * style.Sy + style.Ty;
                    float x2 = ParseFloat(Attr(el, "x2"), 0f) * style.Sx + style.Tx;
                    float y2 = ParseFloat(Attr(el, "y2"), 0f) * style.Sy + style.Ty;
                    string? strokeSpec = style.Stroke ?? style.Fill;
                    if (TryResolveColor(strokeSpec, style.Slot, style.Opacity * ParseFloat(Attr(el, "stroke-opacity"), 1f), palette, out var col, out bool isErase))
                        DrawThickLine(w, h, rgba, erase, x1, y1, x2, y2, MathF.Max(1f, style.StrokeWidth * MathF.Max(MathF.Abs(style.Sx), MathF.Abs(style.Sy))), col, isErase);
                    break;
                }

                case "polygon":
                case "polyline":
                {
                    string? ptsAttr = Attr(el, "points");
                    if (string.IsNullOrWhiteSpace(ptsAttr)) break;
                    var nums = ParseNumberList(ptsAttr);
                    if (nums.Count < 4) break;
                    var poly = new List<(float X, float Y)>(nums.Count / 2);
                    for (int i = 0; i + 1 < nums.Count; i += 2)
                        poly.Add((nums[i] * style.Sx + style.Tx, nums[i + 1] * style.Sy + style.Ty));
                    if (tag == "polygon" && poly.Count >= 3 &&
                        TryResolveColor(style.Fill, style.Slot, style.Opacity * ParseFloat(Attr(el, "fill-opacity"), 1f), palette, out var fillCol, out bool isErase))
                    {
                        FillPolygons(w, h, rgba, erase, new List<List<(float, float)>> { poly }, fillCol, isErase);
                    }
                    if (!string.IsNullOrWhiteSpace(style.Stroke) &&
                        TryResolveColor(style.Stroke, style.Slot, style.Opacity * ParseFloat(Attr(el, "stroke-opacity"), 1f), palette, out var strokeCol, out bool sErase))
                    {
                        float sw = MathF.Max(1f, style.StrokeWidth * MathF.Max(MathF.Abs(style.Sx), MathF.Abs(style.Sy)));
                        for (int i = 0; i + 1 < poly.Count; i++)
                            DrawThickLine(w, h, rgba, erase, poly[i].X, poly[i].Y, poly[i + 1].X, poly[i + 1].Y, sw, strokeCol, sErase);
                        if (tag == "polygon")
                            DrawThickLine(w, h, rgba, erase, poly[^1].X, poly[^1].Y, poly[0].X, poly[0].Y, sw, strokeCol, sErase);
                    }
                    break;
                }

                case "path":
                {
                    string? d = Attr(el, "d");
                    if (string.IsNullOrWhiteSpace(d)) break;
                    var subPaths = ParseLinearPath(d, style);
                    if (subPaths.Count == 0) break;
                    if (TryResolveColor(style.Fill, style.Slot, style.Opacity * ParseFloat(Attr(el, "fill-opacity"), 1f), palette, out var col, out bool isErase))
                        FillPolygons(w, h, rgba, erase, subPaths, col, isErase);
                    if (!string.IsNullOrWhiteSpace(style.Stroke) &&
                        TryResolveColor(style.Stroke, style.Slot, style.Opacity * ParseFloat(Attr(el, "stroke-opacity"), 1f), palette, out var scol, out bool sErase))
                    {
                        float sw = MathF.Max(1f, style.StrokeWidth * MathF.Max(MathF.Abs(style.Sx), MathF.Abs(style.Sy)));
                        foreach (var sp in subPaths)
                            for (int i = 0; i + 1 < sp.Count; i++)
                                DrawThickLine(w, h, rgba, erase, sp[i].X, sp[i].Y, sp[i + 1].X, sp[i + 1].Y, sw, scol, sErase);
                    }
                    break;
                }
            }
        }
    }

    private static DrawStyle InheritStyle(XElement el, DrawStyle parent)
    {
        string? inlineStyle = Attr(el, "style");
        string? fill = Attr(el, "fill") ?? ExtractCssProp(inlineStyle, "fill") ?? parent.Fill;
        string? stroke = Attr(el, "stroke") ?? ExtractCssProp(inlineStyle, "stroke") ?? parent.Stroke;
        float sw = ParseLength(Attr(el, "stroke-width") ?? ExtractCssProp(inlineStyle, "stroke-width"), parent.StrokeWidth);
        float op = parent.Opacity * Math.Clamp(ParseFloat(Attr(el, "opacity") ?? ExtractCssProp(inlineStyle, "opacity"), 1f), 0f, 1f);

        SemanticSlot slot = CharacterPaletteRules.ParseSlotName(Attr(el, "data-slot"));
        if (slot == SemanticSlot.None)
        {
            // Also recognize conventional group IDs like <g id="eraser"> or <g id="skin">
            string? id = Attr(el, "id");
            if (string.Equals(id, "eraser", StringComparison.OrdinalIgnoreCase))
                slot = SemanticSlot.Eraser;
        }
        if (slot == SemanticSlot.None) slot = parent.Slot;

        float tx = parent.Tx, ty = parent.Ty, sx = parent.Sx, sy = parent.Sy;
        string? tf = Attr(el, "transform");
        if (!string.IsNullOrWhiteSpace(tf))
            ApplySimpleTransform(tf, ref tx, ref ty, ref sx, ref sy);

        return new DrawStyle(fill, stroke, sw, op, slot, tx, ty, sx, sy);
    }

    private static void ApplySimpleTransform(string tf, ref float tx, ref float ty, ref float sx, ref float sy)
    {
        int i = 0;
        while (i < tf.Length)
        {
            while (i < tf.Length && !char.IsLetter(tf[i])) i++;
            int nameStart = i;
            while (i < tf.Length && char.IsLetter(tf[i])) i++;
            string name = tf[nameStart..i].ToLowerInvariant();
            int open = tf.IndexOf('(', i);
            if (open < 0) break;
            int close = tf.IndexOf(')', open + 1);
            if (close < 0) break;
            var args = ParseNumberList(tf[(open + 1)..close]);
            if (name == "translate" && args.Count >= 1)
            {
                tx += args[0] * sx;
                if (args.Count >= 2) ty += args[1] * sy;
            }
            else if (name == "scale" && args.Count >= 1)
            {
                sx *= args[0];
                sy *= args.Count >= 2 ? args[1] : args[0];
            }
            i = close + 1;
        }
    }

    private static bool TryResolveColor(
        string? spec,
        SemanticSlot slot,
        float opacity,
        CharacterPaletteDef? palette,
        out (byte R, byte G, byte B, byte A) color,
        out bool isErase)
    {
        color = default;
        isErase = false;
        if (slot == SemanticSlot.Eraser ||
            string.Equals(spec?.Trim(), "erase", StringComparison.OrdinalIgnoreCase))
        {
            isErase = true;
            return true;
        }

        if (string.IsNullOrWhiteSpace(spec))
            return false;

        string s = spec.Trim();
        if (s.Equals("none", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return false;

        // If element is tagged with a semantic slot and user palette overrides it, swap dynamically!
        string? paletteHex = CharacterPaletteRules.GetPaletteHexForSlot(palette, slot);
        if (!string.IsNullOrWhiteSpace(paletteHex) &&
            CharacterPaletteRules.TryParseHexColor(paletteHex, out byte pr, out byte pg, out byte pb, out byte pa))
        {
            byte fa = (byte)Math.Clamp((int)MathF.Round(pa * opacity), 0, 255);
            if (fa == 0) return false;
            color = (pr, pg, pb, fa);
            return true;
        }

        if (!TryParseSvgColor(s, out byte r, out byte g, out byte b, out byte a))
            return false;

        byte finalA = (byte)Math.Clamp((int)MathF.Round(a * opacity), 0, 255);
        if (finalA == 0) return false;
        color = (r, g, b, finalA);
        return true;
    }

    private static bool TryParseSvgColor(string s, out byte r, out byte g, out byte b, out byte a)
    {
        if (s.StartsWith('#'))
            return CharacterPaletteRules.TryParseHexColor(s, out r, out g, out b, out a);

        r = g = b = 0;
        a = 255;
        if (s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase))
        {
            int o = s.IndexOf('(');
            int c = s.IndexOf(')');
            if (o >= 0 && c > o)
            {
                var nums = ParseNumberList(s[(o + 1)..c]);
                if (nums.Count >= 3)
                {
                    r = (byte)Math.Clamp((int)MathF.Round(nums[0]), 0, 255);
                    g = (byte)Math.Clamp((int)MathF.Round(nums[1]), 0, 255);
                    b = (byte)Math.Clamp((int)MathF.Round(nums[2]), 0, 255);
                    if (nums.Count >= 4)
                        a = (byte)Math.Clamp((int)MathF.Round(nums[3] <= 1f ? nums[3] * 255f : nums[3]), 0, 255);
                    return true;
                }
            }
            return false;
        }

        string lower = s.ToLowerInvariant();
        string? named = lower switch
        {
            "black" => "#000000",
            "white" => "#FFFFFF",
            "red" => "#FF0000",
            "green" => "#008000",
            "lime" => "#00FF00",
            "blue" => "#0000FF",
            "yellow" => "#FFFF00",
            "cyan" or "aqua" => "#00FFFF",
            "magenta" or "fuchsia" => "#FF00FF",
            "gray" or "grey" => "#808080",
            "silver" => "#C0C0C0",
            "orange" => "#FFA500",
            "purple" => "#800080",
            "brown" => "#804020",
            "gold" => "#FFD700",
            "navy" => "#000080",
            "maroon" => "#800000",
            _ => null
        };
        return named != null && CharacterPaletteRules.TryParseHexColor(named, out r, out g, out b, out a);
    }

    private static void Plot(int w, int h, byte[] rgba, byte[] erase, int x, int y, (byte R, byte G, byte B, byte A) col, bool isErase)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int pix = y * w + x;
        int idx = pix * 4;
        if (isErase)
        {
            erase[pix] = 1;
            rgba[idx] = rgba[idx + 1] = rgba[idx + 2] = rgba[idx + 3] = 0;
            return;
        }

        if (col.A == 255 || rgba[idx + 3] == 0)
        {
            rgba[idx] = col.R;
            rgba[idx + 1] = col.G;
            rgba[idx + 2] = col.B;
            rgba[idx + 3] = col.A;
        }
        else
        {
            float fa = col.A / 255f;
            float da = rgba[idx + 3] / 255f;
            float outA = fa + da * (1f - fa);
            if (outA <= 0.0001f) return;
            rgba[idx] = (byte)Math.Clamp((int)MathF.Round((col.R * fa + rgba[idx] * da * (1f - fa)) / outA), 0, 255);
            rgba[idx + 1] = (byte)Math.Clamp((int)MathF.Round((col.G * fa + rgba[idx + 1] * da * (1f - fa)) / outA), 0, 255);
            rgba[idx + 2] = (byte)Math.Clamp((int)MathF.Round((col.B * fa + rgba[idx + 2] * da * (1f - fa)) / outA), 0, 255);
            rgba[idx + 3] = (byte)Math.Clamp((int)MathF.Round(outA * 255f), 0, 255);
        }
    }

    private static void FillRect(int w, int h, byte[] rgba, byte[] erase, float x, float y, float rw, float rh, (byte, byte, byte, byte) col, bool isErase)
    {
        float x0f = MathF.Min(x, x + rw);
        float x1f = MathF.Max(x, x + rw);
        float y0f = MathF.Min(y, y + rh);
        float y1f = MathF.Max(y, y + rh);
        int x0 = Math.Max(0, (int)MathF.Floor(x0f + 0.0001f));
        int y0 = Math.Max(0, (int)MathF.Floor(y0f + 0.0001f));
        int x1 = Math.Min(w, (int)MathF.Ceiling(x1f - 0.0001f));
        int y1 = Math.Min(h, (int)MathF.Ceiling(y1f - 0.0001f));
        for (int py = y0; py < y1; py++)
            for (int px = x0; px < x1; px++)
                Plot(w, h, rgba, erase, px, py, col, isErase);
    }

    private static void FillEllipse(int w, int h, byte[] rgba, byte[] erase, float cx, float cy, float rx, float ry, (byte, byte, byte, byte) col, bool isErase)
    {
        if (rx <= 0 || ry <= 0) return;
        int x0 = Math.Max(0, (int)MathF.Floor(cx - rx));
        int x1 = Math.Min(w - 1, (int)MathF.Ceiling(cx + rx));
        int y0 = Math.Max(0, (int)MathF.Floor(cy - ry));
        int y1 = Math.Min(h - 1, (int)MathF.Ceiling(cy + ry));
        float invRx2 = 1f / (rx * rx);
        float invRy2 = 1f / (ry * ry);
        for (int py = y0; py <= y1; py++)
        {
            float dy = (py + 0.5f) - cy;
            float dy2 = dy * dy * invRy2;
            for (int px = x0; px <= x1; px++)
            {
                float dx = (px + 0.5f) - cx;
                if (dx * dx * invRx2 + dy2 <= 1.0f)
                    Plot(w, h, rgba, erase, px, py, col, isErase);
            }
        }
    }

    private static void DrawThickLine(int w, int h, byte[] rgba, byte[] erase, float x0, float y0, float x1, float y1, float width, (byte, byte, byte, byte) col, bool isErase)
    {
        float dx = x1 - x0;
        float dy = y1 - y0;
        int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) * 2f));
        float rad = MathF.Max(0f, (width - 1f) * 0.5f);
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            float px = x0 + dx * t;
            float py = y0 + dy * t;
            if (rad <= 0.1f)
                Plot(w, h, rgba, erase, (int)MathF.Floor(px), (int)MathF.Floor(py), col, isErase);
            else
                FillEllipse(w, h, rgba, erase, px, py, rad + 0.5f, rad + 0.5f, col, isErase);
        }
    }

    private static void FillPolygons(int w, int h, byte[] rgba, byte[] erase, List<List<(float X, float Y)>> polys, (byte, byte, byte, byte) col, bool isErase)
    {
        var xs = new List<float>(16);
        for (int py = 0; py < h; py++)
        {
            float sy = py + 0.5f;
            xs.Clear();
            foreach (var poly in polys)
            {
                int n = poly.Count;
                if (n < 3) continue;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    var a = poly[j];
                    var b = poly[i];
                    if ((a.Y <= sy && b.Y > sy) || (b.Y <= sy && a.Y > sy))
                        xs.Add(a.X + (sy - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                }
            }
            if (xs.Count < 2) continue;
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int xStart = Math.Max(0, (int)MathF.Ceiling(xs[k] - 0.5f));
                int xEnd = Math.Min(w - 1, (int)MathF.Floor(xs[k + 1] - 0.5f));
                for (int px = xStart; px <= xEnd; px++)
                    Plot(w, h, rgba, erase, px, py, col, isErase);
            }
        }
    }

    private static List<List<(float X, float Y)>> ParseLinearPath(string d, DrawStyle st)
    {
        var result = new List<List<(float X, float Y)>>();
        List<(float X, float Y)>? current = null;
        float cx = 0, cy = 0, sx = 0, sy = 0;
        char cmd = '\0';
        int i = 0;

        bool ReadNextFloat(out float val)
        {
            val = 0;
            while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
            if (i >= d.Length || char.IsLetter(d[i])) return false;
            int start = i;
            if (d[i] is '+' or '-') i++;
            while (i < d.Length && char.IsDigit(d[i])) i++;
            if (i < d.Length && d[i] == '.')
            {
                i++;
                while (i < d.Length && char.IsDigit(d[i])) i++;
            }
            if (i < d.Length && d[i] is 'e' or 'E')
            {
                i++;
                if (i < d.Length && d[i] is '+' or '-') i++;
                while (i < d.Length && char.IsDigit(d[i])) i++;
            }
            return float.TryParse(d[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out val);
        }

        while (i < d.Length)
        {
            while (i < d.Length && (char.IsWhiteSpace(d[i]) || d[i] == ',')) i++;
            if (i >= d.Length) break;
            if (char.IsLetter(d[i]))
            {
                cmd = d[i++];
                if (cmd is 'Z' or 'z')
                {
                    if (current != null && current.Count > 0)
                    {
                        cx = sx;
                        cy = sy;
                        current = null;
                    }
                    continue;
                }
            }

            switch (cmd)
            {
                case 'M':
                case 'm':
                    if (!ReadNextFloat(out float mx) || !ReadNextFloat(out float my)) { i = d.Length; break; }
                    cx = cmd == 'm' ? cx + mx : mx;
                    cy = cmd == 'm' ? cy + my : my;
                    sx = cx; sy = cy;
                    current = new List<(float, float)> { (cx * st.Sx + st.Tx, cy * st.Sy + st.Ty) };
                    result.Add(current);
                    cmd = cmd == 'm' ? 'l' : 'L';
                    break;

                case 'L':
                case 'l':
                    if (!ReadNextFloat(out float lx) || !ReadNextFloat(out float ly)) { i = d.Length; break; }
                    cx = cmd == 'l' ? cx + lx : lx;
                    cy = cmd == 'l' ? cy + ly : ly;
                    current ??= StartNew(result, cx, cy, st);
                    current.Add((cx * st.Sx + st.Tx, cy * st.Sy + st.Ty));
                    break;

                case 'H':
                case 'h':
                    if (!ReadNextFloat(out float hx)) { i = d.Length; break; }
                    cx = cmd == 'h' ? cx + hx : hx;
                    current ??= StartNew(result, cx, cy, st);
                    current.Add((cx * st.Sx + st.Tx, cy * st.Sy + st.Ty));
                    break;

                case 'V':
                case 'v':
                    if (!ReadNextFloat(out float vy)) { i = d.Length; break; }
                    cy = cmd == 'v' ? cy + vy : vy;
                    current ??= StartNew(result, cx, cy, st);
                    current.Add((cx * st.Sx + st.Tx, cy * st.Sy + st.Ty));
                    break;

                default:
                    // Gracefully advance over unsupported curve numbers if present
                    if (!ReadNextFloat(out _)) i++;
                    break;
            }
        }

        return result;

        static List<(float, float)> StartNew(List<List<(float, float)>> list, float x, float y, DrawStyle st)
        {
            var n = new List<(float, float)> { (x * st.Sx + st.Tx, y * st.Sy + st.Ty) };
            list.Add(n);
            return n;
        }
    }

    private static string? Attr(XElement el, string localName) =>
        el.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))?.Value;

    private static string? ExtractCssProp(string? style, string prop)
    {
        if (string.IsNullOrWhiteSpace(style)) return null;
        foreach (string part in style.Split(';'))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            if (part[..colon].Trim().Equals(prop, StringComparison.OrdinalIgnoreCase))
                return part[(colon + 1)..].Trim();
        }
        return null;
    }

    private static float ParseLength(string? raw, float fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string s = raw.Trim();
        if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase)) s = s[..^2].Trim();
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }

    private static float ParseFloat(string? raw, float fallback) =>
        float.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

    private static float? TryParseNullableFloat(string? raw) =>
        float.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : null;

    private static List<float> ParseNumberList(string s)
    {
        var list = new List<float>();
        int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',')) i++;
            if (i >= s.Length) break;
            int start = i;
            if (s[i] is '+' or '-') i++;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i < s.Length && s[i] == '.')
            {
                i++;
                while (i < s.Length && char.IsDigit(s[i])) i++;
            }
            if (i < s.Length && s[i] is 'e' or 'E')
            {
                i++;
                if (i < s.Length && s[i] is '+' or '-') i++;
                while (i < s.Length && char.IsDigit(s[i])) i++;
            }
            if (i > start && float.TryParse(s[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                list.Add(v);
            else
                i++;
        }
        return list;
    }

    private static string EscapeXml(string s) =>
        s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");
}
