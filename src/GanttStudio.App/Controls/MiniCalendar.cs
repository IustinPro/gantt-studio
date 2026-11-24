using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GanttStudio.App.Controls;

/// <summary>A compact month calendar (Monday-first) used by <see cref="DateBox"/>.</summary>
public sealed class MiniCalendar : Border
{
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly UniformGrid _days = new() { Columns = 7, Rows = 6 };
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime? _selected;

    public event EventHandler<DateTime>? DateSelected;

    public MiniCalendar()
    {
        Padding = new Thickness(10);
        Width = 252;
        var root = new StackPanel();

        var header = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var prev = IconButton("Icon.ChevronLeft", "Previous month");
        prev.Click += (_, _) => ShowMonth(_month.AddMonths(-1));
        var next = IconButton("Icon.ChevronRight", "Next month");
        next.Click += (_, _) => ShowMonth(_month.AddMonths(1));
        Grid.SetColumn(_title, 1);
        Grid.SetColumn(next, 2);
        header.Children.Add(prev);
        header.Children.Add(_title);
        header.Children.Add(next);
        root.Children.Add(header);

        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var n in new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" })
        {
            var t = new TextBlock { Text = n, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 4) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Text.Tertiary");
            names.Children.Add(t);
        }
        root.Children.Add(names);
        root.Children.Add(_days);

        var today = new Button { Content = "Today", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        today.SetResourceReference(StyleProperty, "Btn.Link");
        today.Click += (_, _) => DateSelected?.Invoke(this, DateTime.Today);
        root.Children.Add(today);
        Child = root;
        ShowMonth(_month);
    }

    private static Button IconButton(string glyphKey, string tip)
    {
        var b = new Button { ToolTip = tip };
        b.SetResourceReference(StyleProperty, "Btn.IconSmall");
        b.SetResourceReference(ContentControl.ContentProperty, glyphKey);
        return b;
    }

    public DateTime? SelectedDate
    {
        get => _selected;
        set
        {
            _selected = value?.Date;
            ShowMonth(value is { } d ? new DateTime(d.Year, d.Month, 1) : _month);
        }
    }

    private void ShowMonth(DateTime month)
    {
        _month = new DateTime(month.Year, month.Month, 1);
        _title.Text = _month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        _title.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
        _days.Children.Clear();
        var offset = ((int)_month.DayOfWeek + 6) % 7; // Monday first
        var first = _month.AddDays(-offset);
        for (var i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            var b = new Button
            {
                Content = day.Day.ToString(CultureInfo.CurrentCulture),
                Height = 30,
                Width = 32,
                Padding = new Thickness(0),
                FontSize = 12,
                Tag = day,
            };
            b.SetResourceReference(StyleProperty, day.Date == _selected ? "Btn.Primary" : "Btn.Ghost");
            if (day.Month != _month.Month) b.SetResourceReference(Control.ForegroundProperty, "Text.Tertiary");
            if (day.Date == DateTime.Today && day.Date != _selected)
            {
                b.SetResourceReference(Control.BorderBrushProperty, "Accent");
                b.FontWeight = FontWeights.SemiBold;
            }
            b.Click += (s, _) => DateSelected?.Invoke(this, (DateTime)((Button)s!).Tag);
            _days.Children.Add(b);
        }
    }
}
