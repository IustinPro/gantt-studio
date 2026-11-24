namespace GanttStudio.Rendering;

/// <summary>
/// Maps dates to horizontal pixels. A day d occupies [X(d), X(d+1)). Everything is based on
/// <see cref="DateOnly.DayNumber"/>, so there are no time-zone or DST effects.
/// </summary>
public readonly record struct TimelineScale(DateOnly Origin, double PixelsPerDay)
{
    public double X(DateOnly date) => (date.DayNumber - Origin.DayNumber) * PixelsPerDay;

    /// <summary>X of the end of the day (start of the following day).</summary>
    public double XEnd(DateOnly date) => (date.DayNumber + 1 - Origin.DayNumber) * PixelsPerDay;

    public double XCenter(DateOnly date) => (date.DayNumber + 0.5 - Origin.DayNumber) * PixelsPerDay;

    /// <summary>Date containing the given x.</summary>
    public DateOnly DateAt(double x) => DateOnly.FromDayNumber(Origin.DayNumber + (int)Math.Floor(x / PixelsPerDay));

    /// <summary>Nearest day boundary to x (for snapping drag edges).</summary>
    public DateOnly NearestBoundary(double x) => DateOnly.FromDayNumber(Origin.DayNumber + (int)Math.Round(x / PixelsPerDay));

    public double DayNumberAt(double x) => Origin.DayNumber + x / PixelsPerDay;
}

/// <summary>Standard zoom presets (pixels per day).</summary>
public static class ZoomPresets
{
    public const double Days = 32;
    public const double Weeks = 9;
    public const double Months = 2.6;
    public const double Quarters = 0.9;
    public const double Years = 0.25;

    public static readonly (string Name, double PixelsPerDay)[] All =
    [
        ("Days", Days), ("Weeks", Weeks), ("Months", Months), ("Quarters", Quarters), ("Years", Years),
    ];

    /// <summary>Name of the preset closest to the given zoom (log scale).</summary>
    public static string Nearest(double ppd) =>
        All.OrderBy(p => Math.Abs(Math.Log(p.PixelsPerDay) - Math.Log(Math.Max(ppd, 0.0001)))).First().Name;

    /// <summary>Zoom that fits a span of days into a width.</summary>
    public static double Fit(int days, double width) =>
        Math.Clamp(width / Math.Max(1, days), Core.Model.ChartSettings.MinPixelsPerDay, Core.Model.ChartSettings.MaxPixelsPerDay);

    /// <summary>Next zoom step in or out (multiplicative, smooth).</summary>
    public static double Step(double ppd, int direction, double factor = 1.25) =>
        Math.Clamp(direction > 0 ? ppd * factor : ppd / factor, Core.Model.ChartSettings.MinPixelsPerDay, Core.Model.ChartSettings.MaxPixelsPerDay);
}

/// <summary>The scrollable date range for a chart: the plan plus generous room on both sides.</summary>
public static class TimelineRange
{
    public static (DateOnly Start, DateOnly End) For(ChartModel model, double pixelsPerDay, double viewportWidth)
    {
        var viewportDays = (int)Math.Ceiling(viewportWidth / Math.Max(pixelsPerDay, 0.01));
        var span = model.DateSpan();
        var first = span?.Start ?? model.Today;
        var last = span?.Finish ?? model.Today;
        if (model.Today < first) first = model.Today;
        if (model.Today > last) last = model.Today;
        var before = Math.Max(31, viewportDays);
        var after = Math.Max(92, viewportDays * 2);
        return (first.AddDays(-before), last.AddDays(after));
    }

    /// <summary>Range used by exports: the plan with a small, tidy margin.</summary>
    public static (DateOnly Start, DateOnly End) ForExport(ChartModel model, double pixelsPerDay)
    {
        var span = model.DateSpan() ?? (model.Today, model.Today.AddDays(30));
        var marginDays = (int)Math.Ceiling(Math.Max(2, 24 / Math.Max(pixelsPerDay, 0.01)));
        var labelRoom = (int)Math.Ceiling(Math.Min(400, 160 / Math.Max(pixelsPerDay, 0.01))); // room for the last bar's label
        return (span.Start.AddDays(-marginDays), span.Finish.AddDays(Math.Max(marginDays, labelRoom)));
    }
}
