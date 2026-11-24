using System.Globalization;
using System.Text.RegularExpressions;

namespace GanttStudio.Core.Text;

/// <summary>
/// Forgiving parser for manually typed dates. Understands the configured format,
/// partial dates ("3/4" = 3 April of the reference year in day-first locales),
/// month names ("3 Apr", "April 3 2026"), ISO dates, compact digits ("03042026"),
/// keywords ("today", "tomorrow", "yesterday") and relative offsets ("+5", "-2w").
/// </summary>
public static partial class DateParser
{
    private static readonly string[] MonthNames =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    [GeneratedRegex(@"^(?<sign>[+-])\s*(?<n>\d{1,4})\s*(?<unit>d|day|days|w|wk|week|weeks|m|mo|month|months)?$", RegexOptions.IgnoreCase)]
    private static partial Regex RelativeRegex();

    [GeneratedRegex(@"[A-Za-z]+|\d+")]
    private static partial Regex TokenRegex();

    /// <param name="text">User input.</param>
    /// <param name="preferredFormat">Display format; decides day/month order for ambiguous input.</param>
    /// <param name="today">Today's date (keywords and missing years).</param>
    /// <param name="relativeTo">Base for relative input such as "+3"; defaults to today.</param>
    public static bool TryParse(string? text, string preferredFormat, DateOnly today, out DateOnly result, DateOnly? relativeTo = null)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        var lower = s.ToLowerInvariant();

        switch (lower)
        {
            case "today" or "t" or "now":
                result = today; return true;
            case "tomorrow" or "tmr" or "tom":
                result = today.AddDays(1); return true;
            case "yesterday":
                result = today.AddDays(-1); return true;
        }

        var rel = RelativeRegex().Match(lower);
        if (rel.Success)
        {
            var n = int.Parse(rel.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (rel.Groups["sign"].Value == "-") n = -n;
            var unit = rel.Groups["unit"].Value;
            var baseDate = relativeTo ?? today;
            result = unit switch
            {
                "w" or "wk" or "week" or "weeks" => baseDate.AddDays(7 * n),
                "m" or "mo" or "month" or "months" => baseDate.AddMonths(n),
                _ => baseDate.AddDays(n),
            };
            return true;
        }

        // 1) exact match with the configured format (invariant month names).
        if (DateOnly.TryParseExact(s, preferredFormat, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out result))
            return true;

        // 2) ISO
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            return true;

        // 3) token based parsing
        if (TryParseTokens(s, DateFormats.OrderOf(preferredFormat), today, out result))
            return true;

        // 4) last resort: the current culture's own parser
        if (DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
        {
            result = DateOnly.FromDateTime(dt);
            return true;
        }
        return false;
    }

    private static bool TryParseTokens(string s, DateOrder order, DateOnly today, out DateOnly result)
    {
        result = default;
        var tokens = TokenRegex().Matches(s).Select(m => m.Value).ToList();
        if (tokens.Count == 0 || tokens.Count > 4) return false;

        // Drop weekday names such as "Tue" in "Tue 24/11".
        tokens = tokens.Where(t => !IsWeekdayName(t)).ToList();
        if (tokens.Count == 0) return false;

        int? month = null;
        var numbers = new List<string>();
        foreach (var t in tokens)
        {
            if (char.IsLetter(t[0]))
            {
                var m = MonthFromName(t);
                if (m is null || month is not null) return false;
                month = m;
            }
            else numbers.Add(t);
        }

        int day, year = today.Year;
        if (month is not null)
        {
            // "3 Apr", "Apr 3", "3 April 2026", "April 3, 26", "2026 Apr 3"
            if (numbers.Count == 0 || numbers.Count > 2) return false;
            if (numbers.Count == 1)
            {
                if (!TryInt(numbers[0], out day)) return false;
            }
            else
            {
                if (numbers[0].Length == 4)
                {
                    if (!TryInt(numbers[0], out year) || !TryInt(numbers[1], out day)) return false;
                }
                else
                {
                    if (!TryInt(numbers[0], out day) || !TryYear(numbers[1], out year)) return false;
                }
            }
            return TryBuild(year, month.Value, day, out result);
        }

        if (numbers.Count == 1)
        {
            var n = numbers[0];
            if (n.Length == 8)
            {
                // compact: yyyyMMdd if it starts with a plausible year, otherwise by order
                if (order == DateOrder.YearMonthDay || n.StartsWith("19") || n.StartsWith("20"))
                    return TryBuild(int.Parse(n[..4]), int.Parse(n[4..6]), int.Parse(n[6..]), out result);
                return order == DateOrder.MonthDayYear
                    ? TryBuild(int.Parse(n[4..]), int.Parse(n[..2]), int.Parse(n[2..4]), out result)
                    : TryBuild(int.Parse(n[4..]), int.Parse(n[2..4]), int.Parse(n[..2]), out result);
            }
            if (n.Length <= 2 && TryInt(n, out day))
                return TryBuild(today.Year, today.Month, day, out result); // day of current month
            return false;
        }

        int a, b, c;
        if (numbers.Count == 2)
        {
            if (!TryInt(numbers[0], out a) || !TryInt(numbers[1], out b)) return false;
            return order switch
            {
                DateOrder.MonthDayYear or DateOrder.YearMonthDay => TryBuild(today.Year, a, b, out result),
                _ => TryBuild(today.Year, b, a, out result),
            };
        }

        if (numbers.Count != 3) return false;
        if (!TryInt(numbers[0], out a) || !TryInt(numbers[1], out b)) return false;
        if (numbers[0].Length == 4)
        {
            // year first regardless of preferred order
            return TryInt(numbers[2], out c) && TryBuild(a, b, c, out result);
        }
        if (!TryYear(numbers[2], out c)) return false;
        return order == DateOrder.MonthDayYear ? TryBuild(c, a, b, out result) : TryBuild(c, b, a, out result);
    }

    private static bool IsWeekdayName(string t)
    {
        var l = t.ToLowerInvariant();
        string[] days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];
        return l.Length >= 2 && days.Any(d => d.StartsWith(l, StringComparison.Ordinal)) && MonthFromName(t) is null;
    }

    private static int? MonthFromName(string token)
    {
        var l = token.ToLowerInvariant();
        if (l.Length < 3) return null;
        for (var i = 0; i < 12; i++)
            if (MonthNames[i].StartsWith(l, StringComparison.Ordinal) || (l == "sept" && i == 8))
                return i + 1;

        // Current culture month names (e.g. localized input).
        var names = CultureInfo.CurrentCulture.DateTimeFormat.MonthNames;
        var abbr = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedMonthNames;
        for (var i = 0; i < 12; i++)
        {
            if (!string.IsNullOrEmpty(names[i]) && names[i].StartsWith(token, StringComparison.CurrentCultureIgnoreCase)) return i + 1;
            if (!string.IsNullOrEmpty(abbr[i]) && abbr[i].TrimEnd('.').Equals(token, StringComparison.CurrentCultureIgnoreCase)) return i + 1;
        }
        return null;
    }

    private static bool TryInt(string s, out int v) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v);

    private static bool TryYear(string s, out int year)
    {
        if (!TryInt(s, out year)) return false;
        if (s.Length <= 2) year += year < 80 ? 2000 : 1900;
        return s.Length is 2 or 4 or 1;
    }

    private static bool TryBuild(int year, int month, int day, out DateOnly result)
    {
        result = default;
        if (year is < 1900 or > 2200 || month is < 1 or > 12 || day < 1) return false;
        if (day > DateTime.DaysInMonth(year, month)) return false;
        result = new DateOnly(year, month, day);
        return true;
    }
}
