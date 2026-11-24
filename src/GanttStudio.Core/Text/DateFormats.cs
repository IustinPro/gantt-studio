using System.Globalization;

namespace GanttStudio.Core.Text;

/// <summary>The date formats offered in settings, with a friendly description.</summary>
public static class DateFormats
{
    public sealed record DateFormatOption(string Format, string Description);

    public static readonly IReadOnlyList<DateFormatOption> Options =
    [
        new("dd/MM/yyyy", "Day/Month/Year (24/11/2026)"),
        new("MM/dd/yyyy", "Month/Day/Year (11/24/2026)"),
        new("yyyy-MM-dd", "ISO 8601 (2026-11-24)"),
        new("d MMM yyyy", "Day month year (24 Nov 2026)"),
        new("dd MMM yy", "Short (24 Nov 26)"),
        new("MMM d, yyyy", "Month day, year (Nov 24, 2026)"),
        new("dd.MM.yyyy", "Day.Month.Year (24.11.2026)"),
        new("ddd dd/MM", "Weekday (Tue 24/11)"),
    ];

    public static string Format(DateOnly date, string format)
    {
        try
        {
            return date.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    public static bool IsValidFormat(string format)
    {
        if (string.IsNullOrWhiteSpace(format)) return false;
        try
        {
            var s = new DateOnly(2026, 11, 24).ToString(format, CultureInfo.InvariantCulture);
            return !string.IsNullOrWhiteSpace(s);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Order of day/month/year components implied by a format string.</summary>
    public static DateOrder OrderOf(string format)
    {
        var d = format.IndexOf('d');
        var m = format.IndexOf('M');
        var y = format.IndexOf('y');
        if (y >= 0 && (d < 0 || y < d) && (m < 0 || y < m)) return DateOrder.YearMonthDay;
        if (m >= 0 && d >= 0 && m < d) return DateOrder.MonthDayYear;
        // "ddd dd/MM" contains 'd' before 'M' => day first
        return DateOrder.DayMonthYear;
    }
}

public enum DateOrder
{
    DayMonthYear,
    MonthDayYear,
    YearMonthDay,
}
