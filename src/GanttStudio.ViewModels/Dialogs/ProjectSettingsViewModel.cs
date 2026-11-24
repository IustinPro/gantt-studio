using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Model;
using GanttStudio.ViewModels.Infrastructure;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Dialogs;

public sealed partial class HolidayItem : ObservableObject
{
    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private string _name = string.Empty;
}

public sealed partial class CategoryItem : ObservableObject
{
    public Guid Id { get; init; } = Guid.NewGuid();
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _colorHex = "#5B8DB8";

    [RelayCommand]
    private void PickColor(string? hex)
    {
        if (hex is not null && RgbColor.TryParse(hex, out _)) ColorHex = hex;
    }
}

/// <summary>Project details, working calendar and categories. Applied as a single undoable edit.</summary>
public sealed partial class ProjectSettingsViewModel : DialogViewModel
{
    private readonly WorkspaceViewModel _ws;

    public ProjectSettingsViewModel(WorkspaceViewModel ws)
    {
        _ws = ws;
        var p = ws.Document.Project;
        _name = p.Name;
        _subtitle = p.Subtitle;
        _owner = p.Owner;
        _description = p.Description;
        _startDate = p.StartDate?.ToDateTime(TimeOnly.MinValue);
        _endDate = p.EndDate?.ToDateTime(TimeOnly.MinValue);
        _durationMode = p.Calendar.DurationMode;
        _autoSchedule = p.AutoScheduleSuccessors;
        _weekStart = p.Calendar.WeekStart;
        foreach (var d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            WorkingDays.Add(new WeekdayOption(d, p.Calendar.IsWorkingWeekday(d)));
        foreach (var h in p.Calendar.NonWorkingDays)
            Holidays.Add(new HolidayItem { Date = h.Date.ToDateTime(TimeOnly.MinValue), Name = h.Name });
        foreach (var c in p.Categories)
            Categories.Add(new CategoryItem { Id = c.Id, Name = c.Name, ColorHex = c.Color.ToHex() });
    }

    public override string Title => "Project settings";
    public override string AcceptText => "Apply";

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _subtitle;
    [ObservableProperty] private string _owner;
    [ObservableProperty] private string _description;
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _endDate;
    [ObservableProperty] private DurationMode _durationMode;
    [ObservableProperty] private bool _autoSchedule;
    [ObservableProperty] private DayOfWeek _weekStart;

    public ObservableCollection<WeekdayOption> WorkingDays { get; } = [];
    public ObservableCollection<HolidayItem> Holidays { get; } = [];
    public ObservableCollection<CategoryItem> Categories { get; } = [];
    public IReadOnlyList<Choice<DurationMode>> DurationModes => Choices.DurationModes;
    public IReadOnlyList<Choice<DayOfWeek>> WeekStarts { get; } =
    [
        new(DayOfWeek.Monday, "Monday"),
        new(DayOfWeek.Sunday, "Sunday"),
        new(DayOfWeek.Saturday, "Saturday"),
    ];
    public IReadOnlyList<string> Swatches => ColorSwatches.All;

    [RelayCommand]
    private void AddHoliday() => Holidays.Add(new HolidayItem { Date = DateTime.Today, Name = "Holiday" });

    [RelayCommand]
    private void RemoveHoliday(HolidayItem? item)
    {
        if (item is not null) Holidays.Remove(item);
    }

    [RelayCommand]
    private void AddCategory()
    {
        var color = ColorSwatches.All[Categories.Count % 10];
        Categories.Add(new CategoryItem { Name = $"Category {Categories.Count + 1}", ColorHex = color });
    }

    [RelayCommand]
    private void RemoveCategory(CategoryItem? item)
    {
        if (item is not null) Categories.Remove(item);
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "The project needs a name.";
        if (StartDate is { } s && EndDate is { } e && e < s) return "The end date can't be before the start date.";
        if (WorkingDays.All(d => !d.IsWorking)) return "Choose at least one working day.";
        if (Holidays.Any(h => h.Date is null)) return "Every non-working day needs a date.";
        if (Categories.Any(c => string.IsNullOrWhiteSpace(c.Name))) return "Every category needs a name.";
        if (Categories.Any(c => !RgbColor.TryParse(c.ColorHex, out _))) return "One of the category colours isn't valid.";
        return null;
    }

    protected override bool OnAccept()
    {
        var mask = new char[7];
        foreach (var d in WorkingDays) mask[(int)d.Day] = d.IsWorking ? '1' : '0';
        var holidays = Holidays.Select(h => new NonWorkingDay(DateOnly.FromDateTime(h.Date!.Value), string.IsNullOrWhiteSpace(h.Name) ? "Non-working day" : h.Name.Trim())).ToList();
        var categories = Categories.Select(c => new Category { Id = c.Id, Name = c.Name.Trim(), Color = RgbColor.FromHex(c.ColorHex) }).ToList();
        var categoryIds = categories.Select(c => c.Id).ToHashSet();
        var start = StartDate is { } sd ? DateOnly.FromDateTime(sd) : (DateOnly?)null;
        var end = EndDate is { } ed ? DateOnly.FromDateTime(ed) : (DateOnly?)null;
        _ws.Document.Execute("Project settings", p =>
        {
            p.Name = Name.Trim();
            p.Subtitle = Subtitle?.Trim() ?? string.Empty;
            p.Owner = Owner?.Trim() ?? string.Empty;
            p.Description = Description ?? string.Empty;
            p.StartDate = start;
            p.EndDate = end;
            p.AutoScheduleSuccessors = AutoSchedule;
            p.Calendar.DurationMode = DurationMode;
            p.Calendar.WeekStart = WeekStart;
            p.Calendar.WorkingDaysMask = new string(mask);
            p.Calendar.SetNonWorkingDays(holidays);
            p.Categories = categories;
            foreach (var t in p.Sheets.SelectMany(s => s.Tasks))
                if (t.CategoryId is { } cid && !categoryIds.Contains(cid)) t.CategoryId = null;
        });
        return true;
    }
}
