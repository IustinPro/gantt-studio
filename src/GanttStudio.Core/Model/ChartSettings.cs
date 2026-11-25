namespace GanttStudio.Core.Model;

/// <summary>Identifiers of the task table columns.</summary>
public static class ColumnKeys
{
    public const string Wbs = "wbs";
    public const string Name = "name";
    public const string Start = "start";
    public const string Finish = "finish";
    public const string Duration = "duration";
    public const string Progress = "progress";
    public const string AssignedTo = "assigned";
    public const string Status = "status";
    public const string Priority = "priority";
    public const string Category = "category";
    public const string Predecessors = "predecessors";
    public const string BaselineStart = "baselineStart";
    public const string BaselineFinish = "baselineFinish";

    public static readonly IReadOnlyList<string> All =
    [
        Wbs, Name, Start, Finish, Duration, Progress, AssignedTo, Status, Priority, Category, Predecessors, BaselineStart, BaselineFinish,
    ];

    public static string Title(string key) => key switch
    {
        Wbs => "#",
        Name => "Task name",
        Start => "Start",
        Finish => "Finish",
        Duration => "Duration",
        Progress => "Progress",
        AssignedTo => "Assigned to",
        Status => "Status",
        Priority => "Priority",
        Category => "Category",
        Predecessors => "Predecessors",
        BaselineStart => "Baseline start",
        BaselineFinish => "Baseline finish",
        _ => key,
    };

    public static double DefaultWidth(string key) => key switch
    {
        Wbs => 46,
        Name => 230,
        Start or Finish => 92,
        Duration => 72,
        Progress => 78,
        AssignedTo => 110,
        Status => 96,
        Priority => 74,
        Category => 100,
        Predecessors => 100,
        BaselineStart or BaselineFinish => 100,
        _ => 90,
    };

    public static bool DefaultVisible(string key) =>
        key is Wbs or Name or Start or Finish or Duration or Progress or AssignedTo;
}

public sealed class ColumnSetting
{
    public string Key { get; set; } = ColumnKeys.Name;
    public bool Visible { get; set; } = true;
    public double Width { get; set; } = 100;

    public ColumnSetting Clone() => (ColumnSetting)MemberwiseClone();
}

/// <summary>
/// Appearance and view options for one sheet. Stored with the sheet so that each
/// chart keeps its own look in the project file and in exports.
/// </summary>
public sealed class ChartSettings
{
    public const double MinPixelsPerDay = 0.08;
    public const double MaxPixelsPerDay = 96;
    public const int MinRowHeight = 20;
    public const int MaxRowHeight = 60;

    public string ThemeId { get; set; } = "studio";

    /// <summary>Optional palette that replaces the theme's palette.</summary>
    public List<RgbColor>? CustomPalette { get; set; }

    /// <summary>Optional chart background used for presentation/export.</summary>
    public RgbColor? BackgroundColor { get; set; }

    public BarColorMode ColorMode { get; set; } = BarColorMode.BySection;
    public double PixelsPerDay { get; set; } = 9;
    public int RowHeight { get; set; } = 30;
    public double FontSize { get; set; } = 12;
    public string FontFamily { get; set; } = "Segoe UI";

    /// <summary>Bar height as a fraction of the row height.</summary>
    public double BarHeightRatio { get; set; } = 0.56;
    public double BarCornerRadius { get; set; } = 4;

    public bool ShowGridLines { get; set; } = true;
    public bool ShowRowLines { get; set; } = true;
    public bool ShowWeekendShading { get; set; } = true;
    public bool ShowNonWorkingShading { get; set; } = true;
    public bool ShowToday { get; set; } = true;
    public bool ShowDependencies { get; set; } = true;
    public bool ShowProgress { get; set; } = true;
    public bool ShowNumbering { get; set; } = true;
    public bool ShowBaseline { get; set; }
    public bool ShowCriticalPath { get; set; }
    public bool HighlightOverdue { get; set; } = true;
    public bool ShowProgressText { get; set; }
    public BarLabelPosition LabelPosition { get; set; } = BarLabelPosition.Right;

    /// <summary>.NET date format string used in the table and exports.</summary>
    public string DateFormat { get; set; } = "dd/MM/yyyy";

    public List<ColumnSetting> Columns { get; set; } = CreateDefaultColumns();

    /// <summary>Width of the task table pane in the editor.</summary>
    public double TableWidth { get; set; } = DefaultTableWidth;

    /// <summary>Ends exactly after the Duration column with the default column widths.</summary>
    public const double DefaultTableWidth = 534;

    public static List<ColumnSetting> CreateDefaultColumns() =>
        ColumnKeys.All.Select(k => new ColumnSetting
        {
            Key = k,
            Visible = ColumnKeys.DefaultVisible(k),
            Width = ColumnKeys.DefaultWidth(k),
        }).ToList();

    public ColumnSetting Column(string key)
    {
        var c = Columns.FirstOrDefault(x => x.Key == key);
        if (c is null)
        {
            c = new ColumnSetting { Key = key, Visible = ColumnKeys.DefaultVisible(key), Width = ColumnKeys.DefaultWidth(key) };
            Columns.Add(c);
        }
        return c;
    }

    /// <summary>Repairs settings loaded from older or hand-edited files.</summary>
    public void Normalize()
    {
        PixelsPerDay = double.IsFinite(PixelsPerDay) ? Math.Clamp(PixelsPerDay, MinPixelsPerDay, MaxPixelsPerDay) : 9;
        RowHeight = Math.Clamp(RowHeight, MinRowHeight, MaxRowHeight);
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, 8, 24) : 12;
        BarHeightRatio = double.IsFinite(BarHeightRatio) ? Math.Clamp(BarHeightRatio, 0.25, 0.9) : 0.56;
        BarCornerRadius = double.IsFinite(BarCornerRadius) ? Math.Clamp(BarCornerRadius, 0, 12) : 4;
        if (string.IsNullOrWhiteSpace(FontFamily)) FontFamily = "Segoe UI";
        if (string.IsNullOrWhiteSpace(DateFormat)) DateFormat = "dd/MM/yyyy";
        if (string.IsNullOrWhiteSpace(ThemeId)) ThemeId = "studio";
        Columns ??= CreateDefaultColumns();
        Columns = Columns.Where(c => ColumnKeys.All.Contains(c.Key)).GroupBy(c => c.Key).Select(g => g.First()).ToList();
        foreach (var key in ColumnKeys.All) Column(key);
        Column(ColumnKeys.Name).Visible = true; // the name column can never be hidden
        foreach (var c in Columns) c.Width = double.IsFinite(c.Width) ? Math.Clamp(c.Width, 28, 800) : ColumnKeys.DefaultWidth(c.Key);
        TableWidth = double.IsFinite(TableWidth) ? Math.Clamp(TableWidth, 120, 4000) : DefaultTableWidth;
        if (CustomPalette is { Count: 0 }) CustomPalette = null;
    }

    public ChartSettings Clone()
    {
        var c = (ChartSettings)MemberwiseClone();
        c.Columns = Columns.Select(x => x.Clone()).ToList();
        c.CustomPalette = CustomPalette?.ToList();
        return c;
    }
}
