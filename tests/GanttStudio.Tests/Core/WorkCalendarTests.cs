using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;

namespace GanttStudio.Tests.Core;

public class WorkCalendarTests
{
    private static readonly WorkCalendar Cal = new();

    [Fact]
    public void Monday_to_friday_is_five_working_days()
    {
        Assert.Equal(5, Cal.CountWorkingDays(D.Of(2026, 3, 2), D.Of(2026, 3, 6)));
        Assert.Equal(5, Cal.Duration(D.Of(2026, 3, 2), D.Of(2026, 3, 6)));
    }

    [Fact]
    public void Counting_spans_weekends_and_long_ranges()
    {
        Assert.Equal(10, Cal.CountWorkingDays(D.Of(2026, 3, 2), D.Of(2026, 3, 13)));
        Assert.Equal(0, Cal.CountWorkingDays(D.Of(2026, 3, 7), D.Of(2026, 3, 8)));
        // 2026 has 261 weekdays
        Assert.Equal(261, Cal.CountWorkingDays(D.Of(2026, 1, 1), D.Of(2026, 12, 31)));
        Assert.Equal(0, Cal.CountWorkingDays(D.Of(2026, 3, 10), D.Of(2026, 3, 2)));
    }

    [Fact]
    public void Brute_force_agrees_with_fast_counting()
    {
        var cal = new WorkCalendar();
        cal.AddNonWorkingDay(D.Of(2026, 3, 4), "Holiday");
        cal.AddNonWorkingDay(D.Of(2026, 3, 7), "Saturday holiday (no effect)");
        var start = D.Of(2026, 2, 20);
        for (var len = 0; len < 40; len++)
        {
            var finish = start.AddDays(len);
            var expected = 0;
            for (var d = start; d <= finish; d = d.AddDays(1)) if (cal.IsWorkingDay(d)) expected++;
            Assert.Equal(expected, cal.CountWorkingDays(start, finish));
        }
    }

    [Fact]
    public void Holidays_are_excluded()
    {
        var cal = new WorkCalendar();
        cal.AddNonWorkingDay(D.Of(2026, 3, 4), "Holiday");
        Assert.Equal(4, cal.CountWorkingDays(D.Of(2026, 3, 2), D.Of(2026, 3, 6)));
        Assert.False(cal.IsWorkingDay(D.Of(2026, 3, 4)));
        Assert.Equal(D.Of(2026, 3, 5), cal.AddWorkingDays(D.Of(2026, 3, 3), 1));
    }

    [Theory]
    [InlineData(2026, 3, 6, 1, 2026, 3, 9)]   // Fri + 1 = Mon
    [InlineData(2026, 3, 9, -1, 2026, 3, 6)]  // Mon - 1 = Fri
    [InlineData(2026, 3, 2, 5, 2026, 3, 9)]
    [InlineData(2026, 3, 7, 0, 2026, 3, 7)]   // 0 keeps date
    [InlineData(2026, 3, 7, 1, 2026, 3, 9)]   // Sat + 1 = Mon
    public void AddWorkingDays(int y, int m, int d, int n, int ey, int em, int ed) =>
        Assert.Equal(D.Of(ey, em, ed), Cal.AddWorkingDays(D.Of(y, m, d), n));

    [Fact]
    public void Finish_from_duration_round_trips()
    {
        var start = D.Of(2026, 3, 2);
        for (var dur = 1; dur < 30; dur++)
        {
            var finish = Cal.FinishFromDuration(start, dur);
            Assert.Equal(dur, Cal.Duration(start, finish));
            Assert.Equal(start, Cal.StartFromDuration(finish, dur));
        }
    }

    [Fact]
    public void Start_on_weekend_snaps_for_duration()
    {
        // Sat + 5 working days = Mon..Fri
        Assert.Equal(D.Of(2026, 3, 13), Cal.FinishFromDuration(D.Of(2026, 3, 7), 5));
        Assert.Equal(5, Cal.Duration(D.Of(2026, 3, 7), D.Of(2026, 3, 13)));
    }

    [Fact]
    public void Calendar_day_mode_counts_every_day()
    {
        var cal = new WorkCalendar { DurationMode = DurationMode.CalendarDays };
        Assert.Equal(7, cal.Duration(D.Of(2026, 3, 2), D.Of(2026, 3, 8)));
        Assert.Equal(D.Of(2026, 3, 8), cal.FinishFromDuration(D.Of(2026, 3, 2), 7));
        Assert.Equal(D.Of(2026, 3, 7), cal.Shift(D.Of(2026, 3, 6), 1));
    }

    [Fact]
    public void Difference_is_signed()
    {
        Assert.Equal(1, Cal.Difference(D.Of(2026, 3, 6), D.Of(2026, 3, 9)));
        Assert.Equal(-1, Cal.Difference(D.Of(2026, 3, 9), D.Of(2026, 3, 6)));
        Assert.Equal(0, Cal.Difference(D.Of(2026, 3, 9), D.Of(2026, 3, 9)));
    }

    [Fact]
    public void No_working_weekdays_does_not_hang()
    {
        var cal = new WorkCalendar { WorkingDaysMask = "0000000" };
        Assert.Equal(7, cal.CountWorkingDays(D.Of(2026, 3, 2), D.Of(2026, 3, 8)));
        Assert.Equal(D.Of(2026, 3, 3), cal.AddWorkingDays(D.Of(2026, 3, 2), 1));
    }

    [Fact]
    public void Mask_round_trips_and_rejects_bad_input()
    {
        var cal = new WorkCalendar { WorkingDaysMask = "0111111" };
        Assert.True(cal.IsWorkingWeekday(DayOfWeek.Saturday));
        Assert.Equal("0111111", cal.WorkingDaysMask);
        Assert.Throws<FormatException>(() => cal.WorkingDaysMask = "11");
    }

    [Fact]
    public void Leap_year_and_year_boundaries()
    {
        var cal = new WorkCalendar { DurationMode = DurationMode.CalendarDays };
        Assert.Equal(D.Of(2028, 3, 1), cal.FinishFromDuration(D.Of(2028, 2, 28), 3)); // 28, 29, 1
        Assert.Equal(D.Of(2027, 1, 4), Cal.AddWorkingDays(D.Of(2026, 12, 31), 2));
    }
}
