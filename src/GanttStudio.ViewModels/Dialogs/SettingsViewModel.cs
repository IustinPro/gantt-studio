using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;
using GanttStudio.Core.Settings;
using GanttStudio.Core.Text;
using GanttStudio.Core.Themes;
using GanttStudio.Export;
using GanttStudio.ViewModels.Infrastructure;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Dialogs;

public sealed partial class WeekdayOption(DayOfWeek day, bool working) : ObservableObject
{
    public DayOfWeek Day { get; } = day;
    public string Label { get; } = day.ToString()[..3];

    [ObservableProperty]
    private bool _isWorking = working;
}

/// <summary>Application preferences.</summary>
public sealed partial class SettingsViewModel : DialogViewModel
{
    private readonly MainViewModel _main;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        var s = main.Settings;
        _theme = s.Theme;
        _dateFormat = s.DefaultDateFormat;
        _defaultDuration = s.DefaultTaskDuration;
        _durationMode = s.DefaultDurationMode;
        _projectLocation = s.EffectiveProjectLocation;
        _autosaveMinutes = s.AutosaveIntervalMinutes;
        _autosaveToFile = s.AutosaveToProjectFile;
        _startBehavior = s.StartEditBehavior;
        _durationBehavior = s.DurationEditBehavior;
        _autoSchedule = s.AutoScheduleNewProjects;
        _chartThemeId = s.DefaultChartThemeId;
        _reopenLast = s.ReopenLastProject;
        _exportFormat = Enum.TryParse<ExportFormat>(s.Export.Format, true, out var f) ? f : ExportFormat.Pdf;
        _exportDpi = s.Export.Dpi;
        _exportPageSize = Enum.TryParse<PageSizeKind>(s.Export.PageSize, true, out var ps) ? ps : PageSizeKind.A4;
        _exportLandscape = s.Export.Landscape;
        _exportLegend = s.Export.IncludeLegend;
        _exportFooter = s.Export.IncludeFooter;
        _exportNotes = s.Export.IncludeNotes;
        _exportWhite = s.Export.Background == "white";
        // Monday-first display order
        foreach (var d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            WorkingDays.Add(new WeekdayOption(d, s.DefaultWorkingDaysMask[(int)d] == '1'));
    }

    public override string Title => "Settings";
    public override string AcceptText => "Save";

    public IReadOnlyList<Choice<AppThemeMode>> ThemeChoices { get; } =
    [
        new(AppThemeMode.System, "Match Windows"),
        new(AppThemeMode.Light, "Light"),
        new(AppThemeMode.Dark, "Dark"),
    ];

    public IReadOnlyList<DateFormats.DateFormatOption> DateFormatOptions => DateFormats.Options;
    public IReadOnlyList<Choice<DurationMode>> DurationModes => Choices.DurationModes;
    public IReadOnlyList<Choice<StartEditBehavior>> StartBehaviors { get; } =
    [
        new(StartEditBehavior.KeepDuration, "Keep the duration and move the finish date"),
        new(StartEditBehavior.KeepFinish, "Keep the finish date and change the duration"),
    ];
    public IReadOnlyList<Choice<DurationEditBehavior>> DurationBehaviors { get; } =
    [
        new(DurationEditBehavior.AdjustFinish, "Move the finish date"),
        new(DurationEditBehavior.AdjustStart, "Move the start date"),
    ];
    public IReadOnlyList<ChartTheme> ChartThemes => BuiltInThemes.All.Concat(_main.CustomThemes).ToList();
    public IReadOnlyList<Choice<ExportFormat>> ExportFormats { get; } =
        Enum.GetValues<ExportFormat>().Select(f => new Choice<ExportFormat>(f, Exporter.FilterName(f))).ToList();
    public IReadOnlyList<int> DpiChoices { get; } = [96, 150, 200, 300, 600];
    public IReadOnlyList<Choice<PageSizeKind>> PageSizes { get; } =
        Enum.GetValues<PageSizeKind>().Select(p => new Choice<PageSizeKind>(p, Export.PageSizes.Display(p))).ToList();
    public IReadOnlyList<Choice<int>> AutosaveChoices { get; } =
    [
        new(0, "Off"), new(1, "Every minute"), new(2, "Every 2 minutes"), new(5, "Every 5 minutes"),
        new(10, "Every 10 minutes"), new(15, "Every 15 minutes"), new(30, "Every 30 minutes"),
    ];
    public IReadOnlyList<Shortcut> Shortcuts => ShortcutReference.All;
    public System.Collections.ObjectModel.ObservableCollection<WeekdayOption> WorkingDays { get; } = [];

    [ObservableProperty] private AppThemeMode _theme;
    [ObservableProperty] private string _dateFormat;
    [ObservableProperty] private int _defaultDuration;
    [ObservableProperty] private DurationMode _durationMode;
    [ObservableProperty] private string _projectLocation;
    [ObservableProperty] private int _autosaveMinutes;
    [ObservableProperty] private bool _autosaveToFile;
    [ObservableProperty] private StartEditBehavior _startBehavior;
    [ObservableProperty] private DurationEditBehavior _durationBehavior;
    [ObservableProperty] private bool _autoSchedule;
    [ObservableProperty] private string _chartThemeId;
    [ObservableProperty] private bool _reopenLast;
    [ObservableProperty] private ExportFormat _exportFormat;
    [ObservableProperty] private int _exportDpi;
    [ObservableProperty] private PageSizeKind _exportPageSize;
    [ObservableProperty] private bool _exportLandscape;
    [ObservableProperty] private bool _exportLegend;
    [ObservableProperty] private bool _exportFooter;
    [ObservableProperty] private bool _exportNotes;
    [ObservableProperty] private bool _exportWhite;

    public string DateFormatPreview => DateFormats.Format(_main.Services.Clock.Today, DateFormat);
    partial void OnDateFormatChanged(string value) => OnPropertyChanged(nameof(DateFormatPreview));

    [RelayCommand]
    private void BrowseLocation()
    {
        var picked = _main.Services.Files.PickFolder(ProjectLocation, "Default folder for new projects");
        if (picked is not null) ProjectLocation = picked;
    }

    protected override string? Validate()
    {
        if (DefaultDuration is < 1 or > 365) return "The default task duration must be between 1 and 365 days.";
        if (!DateFormats.IsValidFormat(DateFormat)) return "That date format isn't valid.";
        if (WorkingDays.All(d => !d.IsWorking)) return "Choose at least one working day.";
        return null;
    }

    protected override bool OnAccept()
    {
        var mask = new char[7];
        foreach (var d in WorkingDays) mask[(int)d.Day] = d.IsWorking ? '1' : '0';
        var s = _main.Settings with
        {
            Theme = Theme,
            DefaultDateFormat = DateFormat,
            DefaultTaskDuration = DefaultDuration,
            DefaultDurationMode = DurationMode,
            DefaultWorkingDaysMask = new string(mask),
            DefaultProjectLocation = ProjectLocation,
            AutosaveIntervalMinutes = AutosaveMinutes,
            AutosaveToProjectFile = AutosaveToFile,
            StartEditBehavior = StartBehavior,
            DurationEditBehavior = DurationBehavior,
            AutoScheduleNewProjects = AutoSchedule,
            DefaultChartThemeId = ChartThemeId,
            ReopenLastProject = ReopenLast,
            Export = _main.Settings.Export with
            {
                Format = ExportFormat.ToString().ToLowerInvariant(),
                Dpi = ExportDpi,
                PageSize = ExportPageSize.ToString(),
                Landscape = ExportLandscape,
                IncludeLegend = ExportLegend,
                IncludeFooter = ExportFooter,
                IncludeNotes = ExportNotes,
                Background = ExportWhite ? "white" : "theme",
            },
        };
        _main.ApplySettings(s);
        return true;
    }
}
