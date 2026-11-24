using System.Globalization;

namespace GanttStudio.Rendering;

public enum TierUnit
{
    Day,
    Week,
    Month,
    Quarter,
    Year,
    Decade,
}

/// <summary>Calendar unit arithmetic and header labels for the timeline.</summary>
public static class TimeUnits
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Header tiers that suit a zoom level (top tier, bottom tier).</summary>
    public static (TierUnit Top, TierUnit Bottom) TiersFor(double pixelsPerDay) => pixelsPerDay switch
    {
        >= 18 => (TierUnit.Month, TierUnit.Day),
        >= 5 => (TierUnit.Month, TierUnit.Week),
        >= 1.4 => (TierUnit.Year, TierUnit.Month),
        >= 0.45 => (TierUnit.Year, TierUnit.Quarter),
        _ => (TierUnit.Decade, TierUnit.Year),
    };

    /// <summary>Start of the unit containing <paramref name="d"/>.</summary>
    public static DateOnly Floor(DateOnly d, TierUnit unit, DayOfWeek weekStart = DayOfWeek.Monday) => unit switch
    {
        TierUnit.Day => d,
        TierUnit.Week => d.AddDays(-(((int)d.DayOfWeek - (int)weekStart + 7) % 7)),
        TierUnit.Month => new DateOnly(d.Year, d.Month, 1),
        TierUnit.Quarter => new DateOnly(d.Year, (d.Month - 1) / 3 * 3 + 1, 1),
        TierUnit.Year => new DateOnly(d.Year, 1, 1),
        _ => new DateOnly(d.Year / 10 * 10, 1, 1),
    };

    public static DateOnly Next(DateOnly unitStart, TierUnit unit) => unit switch
    {
        TierUnit.Day => unitStart.AddDays(1),
        TierUnit.Week => unitStart.AddDays(7),
        TierUnit.Month => unitStart.AddMonths(1),
        TierUnit.Quarter => unitStart.AddMonths(3),
        TierUnit.Year => unitStart.AddYears(1),
        _ => unitStart.AddYears(10),
    };

    /// <summary>Unit starts covering [from, to].</summary>
    public static IEnumerable<DateOnly> Range(DateOnly from, DateOnly to, TierUnit unit, DayOfWeek weekStart = DayOfWeek.Monday)
    {
        var d = Floor(from, unit, weekStart);
        var guard = 0;
        while (d <= to && guard++ < 100_000)
        {
            yield return d;
            d = Next(d, unit);
        }
    }

    /// <summary>
    /// Index of the label candidate to use for a whole tier: the longest format whose widest
    /// representative label fits the narrowest unit at this zoom. -1 when nothing fits.
    /// </summary>
    public static int LabelLevel(Func<string, float> measure, TierUnit unit, double pixelsPerDay)
    {
        var (sample, minDays) = unit switch
        {
            TierUnit.Day => (new DateOnly(2026, 9, 30), 1),       // "Wed 30"
            TierUnit.Week => (new DateOnly(2026, 9, 28), 7),      // "28 Sep"
            TierUnit.Month => (new DateOnly(2026, 9, 1), 28),     // "September" in a February-sized cell
            TierUnit.Quarter => (new DateOnly(2026, 10, 1), 90),
            TierUnit.Year => (new DateOnly(2028, 1, 1), 365),
            _ => (new DateOnly(2020, 1, 1), 3652),
        };
        var width = minDays * pixelsPerDay - 8;
        var i = 0;
        foreach (var label in Labels(sample, unit, false))
        {
            if (measure(label) <= width) return i;
            i++;
        }
        return -1;
    }

    /// <summary>Label candidates from longest to shortest; the renderer uses the first that fits.</summary>
    public static IEnumerable<string> Labels(DateOnly d, TierUnit unit, bool top)
    {
        switch (unit)
        {
            case TierUnit.Day:
                yield return d.ToString("ddd d", Inv);
                yield return d.Day.ToString(Inv);
                break;
            case TierUnit.Week:
                yield return d.ToString("d MMM", Inv);
                yield return d.Day.ToString(Inv);
                break;
            case TierUnit.Month:
                if (top)
                {
                    yield return d.ToString("MMMM yyyy", Inv);
                    yield return d.ToString("MMM yyyy", Inv);
                    yield return d.ToString("MMM", Inv);
                }
                else
                {
                    yield return d.ToString("MMMM", Inv);
                    yield return d.ToString("MMM", Inv);
                    yield return d.ToString("MMM", Inv)[..1];
                }
                break;
            case TierUnit.Quarter:
                yield return $"Q{(d.Month - 1) / 3 + 1}";
                break;
            case TierUnit.Year:
                yield return d.Year.ToString(Inv);
                yield return $"'{d.Year % 100:00}";
                break;
            default:
                yield return $"{d.Year}s";
                yield return $"{d.Year % 100:00}s";
                break;
        }
    }
}
