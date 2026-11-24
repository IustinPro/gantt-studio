using GanttStudio.Core.Model;

namespace GanttStudio.Core.Themes;

/// <summary>Professionally balanced built-in chart themes.</summary>
public static class BuiltInThemes
{
    private static RgbColor C(string hex) => RgbColor.FromHex(hex);
    private static IReadOnlyList<RgbColor> P(params string[] hex) => hex.Select(C).ToList();

    private static readonly IReadOnlyList<RgbColor> DefaultStatus = P("#A7A29A", "#5B8DB8", "#6FA38A", "#D3A04A");

    public static readonly ChartTheme Studio = new()
    {
        Id = "studio",
        Name = "Studio",
        IsBuiltIn = true,
        Palette = P("#5B8DB8", "#D08A4E", "#6FA38A", "#B56C7E", "#8C7BB8", "#C9A646", "#4F9A9F", "#A0765A"),
        Surface = ChartSurface.Light,
        Today = C("#D9603B"),
        Critical = C("#C2453D"),
        Milestone = C("#3A3835"),
        Dependency = C("#9A958D"),
        Baseline = C("#C9C4BC"),
        Overdue = C("#C2453D"),
        SectionBar = C("#4A4845"),
        StatusColors = DefaultStatus,
    };

    public static readonly ChartTheme Paper = Studio with
    {
        Id = "paper",
        Name = "Paper",
        Palette = P("#7A8F6A", "#B88A5A", "#6E8CA8", "#A8746E", "#8E7FA3", "#B8A060", "#5E9490", "#8F7A66"),
        Surface = ChartSurface.Light with
        {
            Background = C("#FCFAF6"),
            HeaderBackground = C("#F4EFE7"),
            GridLine = C("#EEE8DE"),
            GridLineStrong = C("#DCD3C5"),
            RowLine = C("#F1EBE2"),
            SectionRow = C("#F8F4EE"),
            WeekendShade = C("#F5F0E8"),
            HolidayShade = C("#F1E8DC"),
        },
        Today = C("#C0603E"),
        SectionBar = C("#5A5248"),
        Milestone = C("#4A433A"),
    };

    public static readonly ChartTheme Slate = Studio with
    {
        Id = "slate",
        Name = "Slate",
        Palette = P("#4C6A92", "#6B8BB3", "#5C7C8A", "#8797A8", "#3F5A6E", "#7B8FA6", "#526E7A", "#94A3B5"),
        Surface = ChartSurface.Light with
        {
            Background = C("#FFFFFF"),
            HeaderBackground = C("#F3F5F7"),
            HeaderText = C("#2F3A45"),
            GridLine = C("#ECEFF2"),
            GridLineStrong = C("#D5DBE1"),
            RowLine = C("#EEF1F4"),
            SectionRow = C("#F7F8FA"),
            WeekendShade = C("#F4F6F8"),
            HolidayShade = C("#EEF0F4"),
            Text = C("#26313B"),
            Selection = C("#E3EAF2"),
        },
        Today = C("#D0673F"),
        SectionBar = C("#2F3A45"),
        Milestone = C("#2F3A45"),
    };

    public static readonly ChartTheme Meadow = Studio with
    {
        Id = "meadow",
        Name = "Meadow",
        Palette = P("#5E8C61", "#8FAF6A", "#4E7D74", "#B3A15C", "#7A9C8C", "#6F8F4E", "#A68A5B", "#5B7F95"),
        Today = C("#C8693E"),
        SectionBar = C("#3E4B3F"),
        Milestone = C("#3E4B3F"),
    };

    public static readonly ChartTheme Terracotta = Studio with
    {
        Id = "terracotta",
        Name = "Terracotta",
        Palette = P("#C26B4A", "#D4A058", "#8C6A5A", "#B0807A", "#9E8B5E", "#C48A6A", "#7D6C63", "#D1B184"),
        Surface = Paper.Surface,
        Today = C("#3E6E8E"),
        Critical = C("#A8322A"),
        SectionBar = C("#5A4038"),
        Milestone = C("#5A4038"),
    };

    public static readonly ChartTheme Ocean = Studio with
    {
        Id = "ocean",
        Name = "Ocean",
        Palette = P("#2F7D9A", "#4FA3A5", "#5B7DB8", "#7FB3C8", "#3E6E8E", "#6C9FB0", "#4B8F8C", "#8AA7C9"),
        Today = C("#E07A4F"),
        SectionBar = C("#24465A"),
        Milestone = C("#24465A"),
    };

    public static readonly ChartTheme Monochrome = Studio with
    {
        Id = "monochrome",
        Name = "Monochrome",
        Palette = P("#4A4845", "#6E6B66", "#8E8A84", "#5C5955", "#7D7974", "#A39E97", "#3F3D3A", "#96918A"),
        Today = C("#C2453D"),
        Dependency = C("#8C877F"),
        SectionBar = C("#2B2A28"),
        Milestone = C("#2B2A28"),
        StatusColors = P("#B5B0A8", "#6E6B66", "#3F3D3A", "#8E8A84"),
    };

    public static readonly ChartTheme Midnight = Studio with
    {
        Id = "midnight",
        Name = "Midnight",
        Palette = P("#6F9FD8", "#E0A266", "#7FBF9F", "#D48A9C", "#A694D9", "#D9BE6A", "#62B3B8", "#C29A7E"),
        Surface = ChartSurface.Dark with
        {
            Background = C("#191B20"),
            HeaderBackground = C("#20232A"),
            GridLine = C("#252830"),
            GridLineStrong = C("#353A44"),
            RowLine = C("#22252C"),
            SectionRow = C("#1D2026"),
            WeekendShade = C("#1E2127"),
            HolidayShade = C("#262329"),
            Selection = C("#263447"),
        },
        Today = C("#F08A5D"),
        Critical = C("#E5675F"),
        Milestone = C("#E8E4DE"),
        Dependency = C("#7D8594"),
        Baseline = C("#4A505C"),
        SectionBar = C("#D5D9E0"),
    };

    public static IReadOnlyList<ChartTheme> All { get; } = [Studio, Paper, Slate, Meadow, Terracotta, Ocean, Monochrome, Midnight];

    public static ChartTheme? Find(string id) => All.FirstOrDefault(t => t.Id == id);
}
