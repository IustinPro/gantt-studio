using SkiaSharp;

namespace GanttStudio.Export;

internal static class TextLayout
{
    /// <summary>Greedy word wrap. Long words are hard-broken.</summary>
    public static List<string> Wrap(SKFont font, string text, float width)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text)) return lines;
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var current = string.Empty;
            foreach (var w in words)
            {
                var candidate = current.Length == 0 ? w : current + " " + w;
                if (font.MeasureText(candidate) <= width)
                {
                    current = candidate;
                    continue;
                }
                if (current.Length > 0) lines.Add(current);
                current = w;
                while (font.MeasureText(current) > width && current.Length > 1)
                {
                    var cut = current.Length - 1;
                    while (cut > 1 && font.MeasureText(current[..cut]) > width) cut--;
                    lines.Add(current[..cut]);
                    current = current[cut..];
                }
            }
            lines.Add(current);
        }
        return lines;
    }
}
