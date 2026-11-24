using System.Globalization;
using System.Text.RegularExpressions;

namespace GanttStudio.Core.Text;

/// <summary>Parses durations such as "5", "5d", "5 days", "2w", "1.5 weeks".</summary>
public static partial class DurationParser
{
    [GeneratedRegex(@"^(?<n>\d+(?:[.,]\d+)?)\s*(?<unit>d|day|days|w|wk|wks|week|weeks)?$", RegexOptions.IgnoreCase)]
    private static partial Regex DurationRegex();

    /// <param name="daysPerWeek">How many units make a week (5 for a Mon–Fri calendar, 7 for calendar days).</param>
    public static bool TryParse(string? text, int daysPerWeek, out int days)
    {
        days = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = DurationRegex().Match(text.Trim());
        if (!m.Success) return false;
        var n = double.Parse(m.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        var unit = m.Groups["unit"].Value.ToLowerInvariant();
        var value = unit.StartsWith('w') ? n * Math.Max(1, daysPerWeek) : n;
        if (value > 100_000) return false;
        days = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return true;
    }

    public static string Format(int days, bool workingDays) =>
        days == 1 ? (workingDays ? "1 day" : "1 day") : $"{days} days";

    public static string FormatShort(int days) => $"{days}d";
}
