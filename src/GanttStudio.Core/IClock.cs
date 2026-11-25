namespace GanttStudio.Core;

/// <summary>
/// Abstraction over the system clock so that "today" can be controlled in tests.
/// All scheduling uses <see cref="DateOnly"/>; there are no time-of-day or time-zone
/// components anywhere in the schedule, which avoids the classic off-by-one-day
/// errors caused by UTC/local conversions.
/// </summary>
public interface IClock
{
    DateOnly Today { get; }
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    public DateTime UtcNow => DateTime.UtcNow;
}

public sealed class FixedClock(DateOnly today) : IClock
{
    public DateOnly Today { get; set; } = today;

    /// <summary>Time of day added to noon, so tests can move time on (e.g. past the undo merge window).</summary>
    public TimeSpan Offset { get; set; }

    public DateTime UtcNow => Today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc) + Offset;
}
