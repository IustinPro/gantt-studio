using GanttStudio.Core.Model;

namespace GanttStudio.Core.Themes;

/// <summary>
/// Background, grid and text colours of the chart area. Kept separate from the bar palette
/// so the editor can show a chart theme's bars on a light or dark editing surface while
/// exports use the theme's own presentation surface.
/// </summary>
public sealed record ChartSurface
{
    public required RgbColor Background { get; init; }
    public required RgbColor HeaderBackground { get; init; }
    public required RgbColor HeaderText { get; init; }
    public required RgbColor HeaderTextMuted { get; init; }
    public required RgbColor GridLine { get; init; }
    public required RgbColor GridLineStrong { get; init; }
    public required RgbColor RowLine { get; init; }
    public required RgbColor SectionRow { get; init; }
    public required RgbColor WeekendShade { get; init; }
    public required RgbColor HolidayShade { get; init; }
    public required RgbColor Text { get; init; }
    public required RgbColor TextMuted { get; init; }
    public required RgbColor Selection { get; init; }
    public required RgbColor Hover { get; init; }

    public bool IsDark => Background.IsDark;

    public static readonly ChartSurface Light = new()
    {
        Background = RgbColor.FromHex("#FFFFFF"),
        HeaderBackground = RgbColor.FromHex("#F7F5F2"),
        HeaderText = RgbColor.FromHex("#3A3835"),
        HeaderTextMuted = RgbColor.FromHex("#8C877F"),
        GridLine = RgbColor.FromHex("#EFECE7"),
        GridLineStrong = RgbColor.FromHex("#DDD8D0"),
        RowLine = RgbColor.FromHex("#F2EFEA"),
        SectionRow = RgbColor.FromHex("#FAF8F5"),
        WeekendShade = RgbColor.FromHex("#F6F3EF"),
        HolidayShade = RgbColor.FromHex("#F3EDE6"),
        Text = RgbColor.FromHex("#2B2A28"),
        TextMuted = RgbColor.FromHex("#7A766F"),
        Selection = RgbColor.FromHex("#E6EEF0"),
        Hover = RgbColor.FromHex("#F4F2EE"),
    };

    public static readonly ChartSurface Dark = new()
    {
        Background = RgbColor.FromHex("#1E1D1B"),
        HeaderBackground = RgbColor.FromHex("#242321"),
        HeaderText = RgbColor.FromHex("#E4E0DA"),
        HeaderTextMuted = RgbColor.FromHex("#8F8A83"),
        GridLine = RgbColor.FromHex("#2A2927"),
        GridLineStrong = RgbColor.FromHex("#3A3835"),
        RowLine = RgbColor.FromHex("#272624"),
        SectionRow = RgbColor.FromHex("#222120"),
        WeekendShade = RgbColor.FromHex("#232220"),
        HolidayShade = RgbColor.FromHex("#2A2724"),
        Text = RgbColor.FromHex("#ECE9E4"),
        TextMuted = RgbColor.FromHex("#A39E96"),
        Selection = RgbColor.FromHex("#243A3F"),
        Hover = RgbColor.FromHex("#262523"),
    };
}

/// <summary>A named set of chart colours: bar palette, accent colours and presentation surface.</summary>
public sealed record ChartTheme
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool IsBuiltIn { get; init; }
    public required IReadOnlyList<RgbColor> Palette { get; init; }
    public required ChartSurface Surface { get; init; }
    public required RgbColor Today { get; init; }
    public required RgbColor Critical { get; init; }
    public required RgbColor Milestone { get; init; }
    public required RgbColor Dependency { get; init; }
    public required RgbColor Baseline { get; init; }
    public required RgbColor Overdue { get; init; }
    public required RgbColor SectionBar { get; init; }

    /// <summary>Status colours used by <see cref="BarColorMode.ByStatus"/>.</summary>
    public required IReadOnlyList<RgbColor> StatusColors { get; init; }

    public RgbColor PaletteColor(int index) => Palette.Count == 0 ? RgbColor.FromHex("#5B8DB8") : Palette[((index % Palette.Count) + Palette.Count) % Palette.Count];
}
