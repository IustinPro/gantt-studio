using GanttStudio.Core.Text;

namespace GanttStudio.Tests.Core;

public class ParserTests
{
    private static readonly DateOnly Today = new(2026, 11, 24);

    [Theory]
    [InlineData("24/11/2026", "dd/MM/yyyy", 2026, 11, 24)]
    [InlineData("3/4/2026", "dd/MM/yyyy", 2026, 4, 3)]
    [InlineData("3/4/2026", "MM/dd/yyyy", 2026, 3, 4)]
    [InlineData("2026-04-03", "dd/MM/yyyy", 2026, 4, 3)]
    [InlineData("2026/4/3", "MM/dd/yyyy", 2026, 4, 3)]
    [InlineData("3/4", "dd/MM/yyyy", 2026, 4, 3)]
    [InlineData("3/4", "MM/dd/yyyy", 2026, 3, 4)]
    [InlineData("3 Apr", "dd/MM/yyyy", 2026, 4, 3)]
    [InlineData("Apr 3", "MM/dd/yyyy", 2026, 4, 3)]
    [InlineData("3 April 2027", "dd/MM/yyyy", 2027, 4, 3)]
    [InlineData("April 3, 27", "MM/dd/yyyy", 2027, 4, 3)]
    [InlineData("24.11.26", "dd.MM.yyyy", 2026, 11, 24)]
    [InlineData("03042026", "dd/MM/yyyy", 2026, 4, 3)]
    [InlineData("20260403", "dd/MM/yyyy", 2026, 4, 3)]
    [InlineData("24 Nov 2026", "d MMM yyyy", 2026, 11, 24)]
    [InlineData("Tue 24/11", "ddd dd/MM", 2026, 11, 24)]
    [InlineData("15", "dd/MM/yyyy", 2026, 11, 15)]
    [InlineData("today", "dd/MM/yyyy", 2026, 11, 24)]
    [InlineData("tomorrow", "dd/MM/yyyy", 2026, 11, 25)]
    [InlineData("+5", "dd/MM/yyyy", 2026, 11, 29)]
    [InlineData("-2w", "dd/MM/yyyy", 2026, 11, 10)]
    [InlineData("+1m", "dd/MM/yyyy", 2026, 12, 24)]
    public void Parses(string input, string format, int y, int m, int d)
    {
        Assert.True(DateParser.TryParse(input, format, Today, out var result), input);
        Assert.Equal(new DateOnly(y, m, d), result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("31/02/2026")]
    [InlineData("hello")]
    [InlineData("13/13/2026")]
    [InlineData("1/2/3/4/5")]
    public void Rejects(string input) => Assert.False(DateParser.TryParse(input, "dd/MM/yyyy", Today, out _));

    [Fact]
    public void Relative_uses_reference_date()
    {
        Assert.True(DateParser.TryParse("+3", "dd/MM/yyyy", Today, out var r, relativeTo: new DateOnly(2026, 1, 1)));
        Assert.Equal(new DateOnly(2026, 1, 4), r);
    }

    [Theory]
    [InlineData("5", 5, 5)]
    [InlineData("5d", 5, 5)]
    [InlineData("5 days", 5, 5)]
    [InlineData("2w", 5, 10)]
    [InlineData("2 weeks", 7, 14)]
    [InlineData("1.5w", 5, 8)]
    [InlineData("0", 5, 0)]
    public void Durations(string input, int perWeek, int expected)
    {
        Assert.True(DurationParser.TryParse(input, perWeek, out var days));
        Assert.Equal(expected, days);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-3")]
    [InlineData("")]
    public void Bad_durations(string input) => Assert.False(DurationParser.TryParse(input, 5, out _));

    [Fact]
    public void Format_order_detection()
    {
        Assert.Equal(DateOrder.DayMonthYear, DateFormats.OrderOf("dd/MM/yyyy"));
        Assert.Equal(DateOrder.MonthDayYear, DateFormats.OrderOf("MMM d, yyyy"));
        Assert.Equal(DateOrder.YearMonthDay, DateFormats.OrderOf("yyyy-MM-dd"));
        Assert.Equal(DateOrder.DayMonthYear, DateFormats.OrderOf("ddd dd/MM"));
    }

    [Fact]
    public void Formatting_all_options_round_trips()
    {
        foreach (var option in DateFormats.Options)
        {
            var text = DateFormats.Format(Today, option.Format);
            Assert.True(DateParser.TryParse(text, option.Format, Today, out var back), $"{option.Format}: {text}");
            Assert.Equal(Today, back);
        }
    }
}
