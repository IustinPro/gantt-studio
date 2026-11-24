using GanttStudio.Core.Model;

namespace GanttStudio.Core.Calendar;

/// <summary>
/// Project-wide working calendar: which weekdays are worked, which specific dates are
/// non-working, and whether durations are counted in working or calendar days.
/// All arithmetic is done on <see cref="DateOnly"/> values with inclusive finish dates:
/// a task from Mon 2 to Fri 6 lasts 5 working days.
/// </summary>
public sealed class WorkCalendar
{
    private readonly bool[] _workingDays = [false, true, true, true, true, true, false]; // indexed by DayOfWeek (Sunday = 0)
    private List<NonWorkingDay> _nonWorkingDays = [];
    private HashSet<DateOnly> _nonWorkingSet = [];

    public DurationMode DurationMode { get; set; } = DurationMode.WorkingDays;

    /// <summary>First day of the week for week headers (Monday by default).</summary>
    public DayOfWeek WeekStart { get; set; } = DayOfWeek.Monday;

    public IReadOnlyList<NonWorkingDay> NonWorkingDays => _nonWorkingDays;

    public bool IsWorkingWeekday(DayOfWeek day) => _workingDays[(int)day];

    public void SetWorkingWeekday(DayOfWeek day, bool working) => _workingDays[(int)day] = working;

    /// <summary>Working weekdays as a 7-character mask starting on Sunday, e.g. "0111110".</summary>
    public string WorkingDaysMask
    {
        get => string.Concat(_workingDays.Select(b => b ? '1' : '0'));
        set
        {
            if (value is null || value.Length != 7 || value.Any(ch => ch is not ('0' or '1')))
                throw new FormatException("Working days mask must be 7 characters of 0/1 starting with Sunday.");
            for (var i = 0; i < 7; i++) _workingDays[i] = value[i] == '1';
        }
    }

    /// <summary>Number of working weekdays; if zero every day is treated as working to avoid infinite loops.</summary>
    public int WorkingDaysPerWeek => _workingDays.Count(b => b);

    private bool HasNoWorkingDays => WorkingDaysPerWeek == 0;

    public bool UsesWorkingDays => DurationMode == DurationMode.WorkingDays && !HasNoWorkingDays;

    public void SetNonWorkingDays(IEnumerable<NonWorkingDay> days)
    {
        _nonWorkingDays = days.GroupBy(d => d.Date).Select(g => g.First()).OrderBy(d => d.Date).ToList();
        _nonWorkingSet = _nonWorkingDays.Select(d => d.Date).ToHashSet();
    }

    public void AddNonWorkingDay(DateOnly date, string name)
    {
        if (_nonWorkingSet.Contains(date)) return;
        SetNonWorkingDays(_nonWorkingDays.Append(new NonWorkingDay(date, name)));
    }

    public void RemoveNonWorkingDay(DateOnly date) => SetNonWorkingDays(_nonWorkingDays.Where(d => d.Date != date));

    public bool IsNonWorkingDate(DateOnly date) => _nonWorkingSet.Contains(date);

    public bool IsWeekend(DateOnly date) => !_workingDays[(int)date.DayOfWeek];

    /// <summary>True when work can happen on the date (working weekday and not a listed non-working day).</summary>
    public bool IsWorkingDay(DateOnly date)
    {
        if (HasNoWorkingDays) return !_nonWorkingSet.Contains(date);
        return _workingDays[(int)date.DayOfWeek] && !_nonWorkingSet.Contains(date);
    }

    /// <summary>Returns <paramref name="date"/> if it is a working day, otherwise the next working day.</summary>
    public DateOnly NextWorkingDay(DateOnly date)
    {
        var d = date;
        for (var guard = 0; guard < 3660 && !IsWorkingDay(d); guard++) d = d.AddDays(1);
        return d;
    }

    /// <summary>Returns <paramref name="date"/> if it is a working day, otherwise the previous working day.</summary>
    public DateOnly PreviousWorkingDay(DateOnly date)
    {
        var d = date;
        for (var guard = 0; guard < 3660 && !IsWorkingDay(d); guard++) d = d.AddDays(-1);
        return d;
    }

    /// <summary>Counts working days in the inclusive range [start, finish]. Returns 0 if finish &lt; start.</summary>
    public int CountWorkingDays(DateOnly start, DateOnly finish)
    {
        if (finish < start) return 0;
        var totalDays = finish.DayNumber - start.DayNumber + 1;
        if (HasNoWorkingDays)
            return totalDays - _nonWorkingDays.Count(h => h.Date >= start && h.Date <= finish);

        // Whole weeks contribute a fixed number of working days; walk the remainder.
        var fullWeeks = totalDays / 7;
        var count = fullWeeks * WorkingDaysPerWeek;
        var d = start.AddDays(fullWeeks * 7);
        for (var i = 0; i < totalDays % 7; i++, d = d.AddDays(1))
            if (_workingDays[(int)d.DayOfWeek]) count++;

        // Subtract listed non-working dates that fall on otherwise working weekdays.
        foreach (var h in _nonWorkingDays)
            if (h.Date >= start && h.Date <= finish && _workingDays[(int)h.Date.DayOfWeek]) count--;
        return count;
    }

    /// <summary>
    /// Moves <paramref name="n"/> working days forwards (n &gt; 0) or backwards (n &lt; 0).
    /// AddWorkingDays(Fri, 1) = Mon. With n = 0 the date is returned unchanged.
    /// </summary>
    public DateOnly AddWorkingDays(DateOnly date, int n)
    {
        if (n == 0) return date;
        var step = n > 0 ? 1 : -1;
        var remaining = Math.Abs(n);
        var d = date;
        var guard = 0;
        while (remaining > 0 && guard++ < 1_000_000)
        {
            d = d.AddDays(step);
            if (IsWorkingDay(d)) remaining--;
        }
        return d;
    }

    // ----- Mode-aware helpers. "Units" are working days or calendar days depending on DurationMode. -----

    /// <summary>Duration in units of an inclusive range. Milestones should be handled by the caller (duration 0).</summary>
    public int Duration(DateOnly start, DateOnly finish)
    {
        if (finish < start) return 0;
        return UsesWorkingDays ? CountWorkingDays(start, finish) : finish.DayNumber - start.DayNumber + 1;
    }

    /// <summary>Finish date for a task starting on <paramref name="start"/> lasting <paramref name="duration"/> units.</summary>
    public DateOnly FinishFromDuration(DateOnly start, int duration)
    {
        if (duration <= 1)
            return duration <= 0 ? start : (UsesWorkingDays ? NextWorkingDay(start) : start);
        if (!UsesWorkingDays) return start.AddDays(duration - 1);
        return AddWorkingDays(NextWorkingDay(start), duration - 1);
    }

    /// <summary>Start date for a task finishing on <paramref name="finish"/> lasting <paramref name="duration"/> units.</summary>
    public DateOnly StartFromDuration(DateOnly finish, int duration)
    {
        if (duration <= 1)
            return duration <= 0 ? finish : (UsesWorkingDays ? PreviousWorkingDay(finish) : finish);
        if (!UsesWorkingDays) return finish.AddDays(-(duration - 1));
        return AddWorkingDays(PreviousWorkingDay(finish), -(duration - 1));
    }

    /// <summary>Shifts by n units (working or calendar days).</summary>
    public DateOnly Shift(DateOnly date, int n) => UsesWorkingDays ? AddWorkingDays(date, n) : date.AddDays(n);

    /// <summary>
    /// Signed number of units from <paramref name="from"/> to <paramref name="to"/>:
    /// the number of working days in (from, to] (negated when to &lt; from).
    /// </summary>
    public int Difference(DateOnly from, DateOnly to)
    {
        if (!UsesWorkingDays) return to.DayNumber - from.DayNumber;
        if (to == from) return 0;
        return to > from ? CountWorkingDays(from.AddDays(1), to) : -CountWorkingDays(to.AddDays(1), from);
    }

    /// <summary>Snaps a start date to a working day when counting working days.</summary>
    public DateOnly SnapStart(DateOnly date) => UsesWorkingDays ? NextWorkingDay(date) : date;

    public WorkCalendar Clone()
    {
        var c = new WorkCalendar { DurationMode = DurationMode, WeekStart = WeekStart };
        Array.Copy(_workingDays, c._workingDays, 7);
        c.SetNonWorkingDays(_nonWorkingDays);
        return c;
    }
}
