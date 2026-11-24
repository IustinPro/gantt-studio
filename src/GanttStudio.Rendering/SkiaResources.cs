using System.Collections.Concurrent;
using GanttStudio.Core.Model;
using SkiaSharp;

namespace GanttStudio.Rendering;

internal static class SkiaExtensions
{
    public static SKColor ToSk(this RgbColor c) => new(c.R, c.G, c.B, c.A);
}

/// <summary>Typeface cache (font lookups are comparatively expensive).</summary>
public static class Fonts
{
    private static readonly ConcurrentDictionary<(string, int), SKTypeface> Cache = new();

    public static SKTypeface Get(string family, SKFontStyleWeight weight = SKFontStyleWeight.Normal) =>
        Cache.GetOrAdd((family, (int)weight), key =>
        {
            var tf = SKTypeface.FromFamilyName(key.Item1, (SKFontStyleWeight)key.Item2, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            return tf ?? SKTypeface.FromFamilyName(null, (SKFontStyleWeight)key.Item2, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;
        });

    public static SKFont Font(string family, float size, SKFontStyleWeight weight = SKFontStyleWeight.Normal) =>
        new(Get(family, weight), size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.Slight };

    /// <summary>Truncates text with an ellipsis so it fits the width. Returns empty if not even "…" fits.</summary>
    public static string Fit(SKFont font, string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0) return string.Empty;
        if (font.MeasureText(text) <= maxWidth) return text;
        const string ell = "…";
        if (font.MeasureText(ell) > maxWidth) return string.Empty;
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text[..mid].TrimEnd() + ell) <= maxWidth) lo = mid;
            else hi = mid - 1;
        }
        return lo == 0 ? ell : text[..lo].TrimEnd() + ell;
    }

    /// <summary>Vertical offset to centre text of this font on a line.</summary>
    public static float CenterBaseline(SKFont font, float centerY)
    {
        var m = font.Metrics;
        return centerY - (m.Ascent + m.Descent) / 2f;
    }
}
