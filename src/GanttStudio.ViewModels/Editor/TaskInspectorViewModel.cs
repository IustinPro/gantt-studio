using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;
using GanttStudio.ViewModels.Infrastructure;

namespace GanttStudio.ViewModels.Editor;

public enum InspectorTab
{
    Task,
    Format,
}

/// <summary>A predecessor or successor link shown in the properties panel.</summary>
public sealed partial class LinkItemViewModel : ObservableObject
{
    private readonly SheetViewModel _sheet;
    private DependencyType _type;
    private int _lag;

    internal LinkItemViewModel(SheetViewModel sheet, Dependency d, Guid otherId, bool violated)
    {
        _sheet = sheet;
        DependencyId = d.Id;
        OtherId = otherId;
        _type = d.Type;
        _lag = d.Lag;
        var other = sheet.Sheet.Find(otherId);
        OtherName = other?.Name ?? "(missing)";
        OtherWbs = sheet.Analysis.IdToWbs.GetValueOrDefault(otherId, string.Empty);
        IsViolated = violated;
    }

    public Guid DependencyId { get; }
    public Guid OtherId { get; }
    public string OtherName { get; }
    public string OtherWbs { get; }
    public bool IsViolated { get; }
    /// <summary>Short codes for the compact type picker on each link row (full names are in the tooltip).</summary>
    public IReadOnlyList<Choice<DependencyType>> TypeChoices { get; } =
        Enum.GetValues<DependencyType>().Select(t => new Choice<DependencyType>(t, t.ToCode())).ToList();

    public string TypeToolTip => $"{_type.ToDisplay()} link. FS: start after it finishes · SS: start when it starts · FF: finish when it finishes · SF: finish when it starts.";

    public DependencyType Type
    {
        get => _type;
        set
        {
            if (value == _type) return;
            if (_sheet.Execute("Change link type", (_, s) =>
                {
                    if (s.Dependencies.FirstOrDefault(x => x.Id == DependencyId) is { } d) d.Type = value;
                }))
                _type = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TypeToolTip));
        }
    }

    public int Lag
    {
        get => _lag;
        set
        {
            if (value == _lag) return;
            if (Math.Abs(value) > 3650)
            {
                OnPropertyChanged();
                return;
            }
            if (_sheet.Execute("Change link lag", (_, s) =>
                {
                    if (s.Dependencies.FirstOrDefault(x => x.Id == DependencyId) is { } d) d.Lag = value;
                }, $"lag:{DependencyId}"))
                _lag = value;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void Remove() => _sheet.Execute("Remove link", (_, s) => s.Dependencies.RemoveAll(x => x.Id == DependencyId));

    [RelayCommand]
    private void GoTo()
    {
        _sheet.Select(OtherId);
        _sheet.ScrollToTask(OtherId);
    }
}

/// <summary>The task properties panel: details of the selected row(s).</summary>
public sealed partial class TaskInspectorViewModel : ObservableObject
{
    private readonly SheetViewModel _sheet;

    internal TaskInspectorViewModel(SheetViewModel sheet) => _sheet = sheet;

    public TaskRowViewModel? Task { get; private set; }
    public int SelectionCount => _sheet.SelectionCount;
    public bool HasTask => Task is not null && SelectionCount == 1;
    public bool IsMultiple => SelectionCount > 1;
    public bool IsEmpty => SelectionCount == 0;
    public string MultipleTitle => $"{SelectionCount} rows selected";

    public ObservableCollection<LinkItemViewModel> Predecessors { get; } = [];
    public ObservableCollection<LinkItemViewModel> Successors { get; } = [];
    public IReadOnlyList<Choice<TaskKind>> KindChoices => Choices.Kinds;
    public IReadOnlyList<Choice<WorkStatus>> StatusChoices => Choices.Statuses;
    public IReadOnlyList<Choice<TaskPriority>> PriorityChoices => Choices.Priorities;
    public IReadOnlyList<Choice<DependencyType>> LinkTypeChoices => Choices.DependencyTypes;
    public IReadOnlyList<Choice<Guid>> CategoryChoices => _sheet.CategoryChoices;
    public IReadOnlyList<string> Swatches => ColorSwatches.All;
    public IReadOnlyList<string> ResourceSuggestions => _sheet.ResourceSuggestions;

    /// <summary>Other rows that could be linked to the selected one.</summary>
    public IReadOnlyList<Choice<Guid>> LinkCandidates { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddPredecessorCommand), nameof(AddSuccessorCommand))]
    private Guid? _newLinkTaskId;

    [ObservableProperty]
    private DependencyType _newLinkType = DependencyType.FinishToStart;

    [ObservableProperty]
    private int _newLinkLag;

    public bool HasLinks => Predecessors.Count + Successors.Count > 0;

    public void Refresh()
    {
        Task = _sheet.PrimaryRow;
        Predecessors.Clear();
        Successors.Clear();
        if (Task is not null)
        {
            var sheet = _sheet.Sheet;
            foreach (var d in sheet.Dependencies)
            {
                var violated = _sheet.Analysis.ViolatedDependencies.Contains(d.Id);
                if (d.SuccessorId == Task.Id) Predecessors.Add(new LinkItemViewModel(_sheet, d, d.PredecessorId, violated));
                else if (d.PredecessorId == Task.Id) Successors.Add(new LinkItemViewModel(_sheet, d, d.SuccessorId, violated));
            }
            var self = Task.Id;
            LinkCandidates = sheet.Tasks.Where(t => t.Id != self)
                .Select(t => new Choice<Guid>(t.Id, $"{_sheet.Analysis.IdToWbs.GetValueOrDefault(t.Id, "")}   {t.Name}")).ToList();
        }
        else LinkCandidates = [];
        if (NewLinkTaskId is { } n && LinkCandidates.All(c => c.Value != n)) NewLinkTaskId = null;
        OnPropertyChanged(string.Empty);
    }

    private bool CanAddLink() => Task is not null && NewLinkTaskId is not null;

    [RelayCommand(CanExecute = nameof(CanAddLink))]
    private void AddPredecessor() => AddLink(NewLinkTaskId!.Value, Task!.Id);

    [RelayCommand(CanExecute = nameof(CanAddLink))]
    private void AddSuccessor() => AddLink(Task!.Id, NewLinkTaskId!.Value);

    private void AddLink(Guid pred, Guid succ)
    {
        var reason = _sheet.ValidateLink(pred, succ);
        if (reason is not null)
        {
            _sheet.Main.Notify(reason, Services.MessageKind.Warning);
            return;
        }
        var type = NewLinkType;
        var lag = NewLinkLag;
        if (_sheet.Execute("Link tasks", (_, s) => s.Dependencies.Add(new Dependency { PredecessorId = pred, SuccessorId = succ, Type = type, Lag = lag })))
        {
            NewLinkTaskId = null;
            NewLinkLag = 0;
        }
    }

    // ------------------------------------------------------------------ colour

    [RelayCommand]
    private void SetColor(string? hex)
    {
        if (hex is null || !RgbColor.TryParse(hex, out var c)) return;
        _sheet.SetColor(_sheet.SelectedIds, c);
    }

    [RelayCommand]
    private void ClearColor() => _sheet.SetColor(_sheet.SelectedIds, null);

    // ------------------------------------------------------------------ bulk edits for multi-selection

    /// <summary>Combo-box friendly setters: choosing a value applies it to every selected row.</summary>
    public Choice<WorkStatus>? BulkStatusChoice
    {
        get => null;
        set
        {
            if (value is not null) BulkStatus(value);
            OnPropertyChanged();
        }
    }

    public Choice<TaskPriority>? BulkPriorityChoice
    {
        get => null;
        set
        {
            if (value is not null) BulkPriority(value);
            OnPropertyChanged();
        }
    }

    public Choice<Guid>? BulkCategoryChoice
    {
        get => null;
        set
        {
            if (value is not null) BulkCategory(value);
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void BulkStatus(Choice<WorkStatus>? choice)
    {
        if (choice is null) return;
        var ids = _sheet.SelectedIds.ToList();
        _sheet.Execute("Change status", (_, s) =>
        {
            foreach (var id in ids)
                if (s.Find(id) is { IsSection: false } t) TaskEditor.SetStatus(t, choice.Value);
        });
    }

    [RelayCommand]
    private void BulkPriority(Choice<TaskPriority>? choice)
    {
        if (choice is null) return;
        var ids = _sheet.SelectedIds.ToList();
        _sheet.Execute("Change priority", (_, s) =>
        {
            foreach (var id in ids)
                if (s.Find(id) is { } t) t.Priority = choice.Value;
        });
    }

    [RelayCommand]
    private void BulkCategory(Choice<Guid>? choice)
    {
        if (choice is null) return;
        var ids = _sheet.SelectedIds.ToList();
        _sheet.Execute("Change category", (_, s) =>
        {
            foreach (var id in ids)
                if (s.Find(id) is { } t) t.CategoryId = choice.Value == Guid.Empty ? null : choice.Value;
        });
    }

    [RelayCommand]
    private void BulkAssign(string? person)
    {
        var name = (person ?? string.Empty).Trim();
        var ids = _sheet.SelectedIds.ToList();
        _sheet.Execute("Assign tasks", (_, s) =>
        {
            foreach (var id in ids)
                if (s.Find(id) is { IsSection: false } t) t.AssignedTo = name;
        });
    }

    [RelayCommand]
    private void BulkProgress(string? value)
    {
        if (!double.TryParse((value ?? string.Empty).TrimEnd('%'), out var p) || p is < 0 or > 100) return;
        var ids = _sheet.SelectedIds.ToList();
        _sheet.Execute("Change progress", (_, s) =>
        {
            foreach (var id in ids)
                if (s.Find(id) is { IsSection: false } t) TaskEditor.SetProgress(t, p);
        });
    }
}
