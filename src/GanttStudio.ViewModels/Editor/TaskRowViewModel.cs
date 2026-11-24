using CommunityToolkit.Mvvm.ComponentModel;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Text;
using GanttStudio.Rendering;

namespace GanttStudio.ViewModels.Editor;

/// <summary>
/// One row of the task table. Values are read from an immutable snapshot that is replaced on
/// every refresh; edits are forwarded to the sheet, which applies them to the document.
/// </summary>
public sealed class TaskRowViewModel : ObservableObject
{
    private readonly SheetViewModel _sheet;
    private RowState _s;

    internal sealed record RowState
    {
        public required string Wbs { get; init; }
        public required string Name { get; init; }
        public required TaskKind Kind { get; init; }
        public required int Level { get; init; }
        public required bool HasChildren { get; init; }
        public required bool IsCollapsed { get; init; }
        public required bool HasSchedule { get; init; }
        public required DateOnly Start { get; init; }
        public required DateOnly Finish { get; init; }
        public required int Duration { get; init; }
        public required double Progress { get; init; }
        public required WorkStatus Status { get; init; }
        public required TaskPriority Priority { get; init; }
        public required Guid CategoryId { get; init; }
        public required string CategoryName { get; init; }
        public required string AssignedTo { get; init; }
        public required string Predecessors { get; init; }
        public required string Description { get; init; }
        public required string Notes { get; init; }
        public required string ColorHex { get; init; }
        public required string? OwnColorHex { get; init; }
        public required bool IsOverdue { get; init; }
        public required bool IsCritical { get; init; }
        public required string IssuesText { get; init; }
        public required bool ManualDates { get; init; }
        public required bool ManualProgress { get; init; }
        public required DateOnly? BaselineStart { get; init; }
        public required DateOnly? BaselineFinish { get; init; }
        public required string DateFormat { get; init; }
        public required bool WorkingDays { get; init; }
        public required double PlannedProgress { get; init; }
        public required int? FinishVariance { get; init; }
        public required int? TotalFloat { get; init; }
    }

    internal TaskRowViewModel(SheetViewModel sheet, Guid id)
    {
        _sheet = sheet;
        Id = id;
        _s = null!;
    }

    public Guid Id { get; }

    internal void Update(TaskItem t, TaskAnalysis? a, ChartRow? chartRow, string categoryName, string dateFormat, bool workingDays)
    {
        var s = new RowState
        {
            Wbs = a?.Wbs ?? string.Empty,
            Name = t.Name,
            Kind = t.Kind,
            Level = t.Level,
            HasChildren = a?.HasChildren ?? false,
            IsCollapsed = t.IsCollapsed,
            HasSchedule = a?.HasSchedule ?? true,
            Start = t.Start,
            Finish = t.Finish,
            Duration = a?.Duration ?? 0,
            Progress = t.Progress,
            Status = a?.EffectiveStatus ?? t.Status,
            Priority = t.Priority,
            CategoryId = t.CategoryId ?? Guid.Empty,
            CategoryName = categoryName,
            AssignedTo = t.AssignedTo,
            Predecessors = chartRow?.Predecessors ?? string.Empty,
            Description = t.Description,
            Notes = t.Notes,
            ColorHex = (chartRow?.Color ?? RgbColor.FromHex("#5B8DB8")).ToHex(),
            OwnColorHex = t.Color?.ToHex(),
            IsOverdue = a?.IsOverdue ?? false,
            IsCritical = a?.IsCritical ?? false,
            IssuesText = a is null ? string.Empty : string.Join(Environment.NewLine, a.Issues.Select(i => i.Message)),
            ManualDates = t.ManualDates,
            ManualProgress = t.ManualProgress,
            BaselineStart = t.BaselineStart,
            BaselineFinish = t.BaselineFinish,
            DateFormat = dateFormat,
            WorkingDays = workingDays,
            PlannedProgress = a?.PlannedProgress ?? 0,
            FinishVariance = a?.FinishVariance,
            TotalFloat = a?.TotalFloat,
        };
        if (_s is not null && _s == s) return;
        _s = s;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Re-raises change notifications so bound editors revert after a rejected edit.</summary>
    internal void RaiseAll() => OnPropertyChanged(string.Empty);

    // ------------------------------------------------------------------ read-only display

    public string Wbs => _s.Wbs;
    public TaskKind Kind => _s.Kind;
    public int Level => _s.Level;
    public double IndentWidth => _s.Level * 16;
    public bool HasChildren => _s.HasChildren;
    public bool IsSection => _s.Kind == TaskKind.Section;
    public bool IsMilestone => _s.Kind == TaskKind.Milestone;
    public bool IsTask => _s.Kind == TaskKind.Task;
    public bool HasSchedule => _s.HasSchedule;
    public bool IsOverdue => _s.IsOverdue;
    public bool IsCritical => _s.IsCritical;
    public bool HasIssues => _s.IssuesText.Length > 0;
    public string IssuesText => _s.IssuesText;
    public string ColorHex => _s.ColorHex;
    public string? OwnColorHex => _s.OwnColorHex;
    public bool ManualDatesValue => _s.ManualDates;
    public string CategoryName => _s.CategoryName;
    public string StatusText => _s.Status.ToDisplay();
    public string PriorityText => IsSection ? string.Empty : _s.Priority.ToDisplay();
    public string KindText => _s.Kind.ToDisplay();
    public string DateFormat => _s.DateFormat;
    public DateOnly StartValue => _s.Start;
    public DateOnly FinishValue => _s.Finish;
    public int DurationValue => _s.Duration;

    public string BaselineStartText => _s.BaselineStart is { } d ? DateFormats.Format(d, _s.DateFormat) : string.Empty;
    public string BaselineFinishText => _s.BaselineFinish is { } d ? DateFormats.Format(d, _s.DateFormat) : string.Empty;
    public bool HasBaseline => _s.BaselineStart is not null && _s.BaselineFinish is not null;

    /// <summary>Dates of sections come from their subtasks unless manual dates are switched on.</summary>
    public bool DatesAreAutomatic => IsSection && HasChildren && !_s.ManualDates;
    public bool CanEditFinish => !IsMilestone && !DatesAreAutomatic;
    public bool CanEditDuration => !IsMilestone && !DatesAreAutomatic;
    public bool ProgressIsAutomatic => IsSection && HasChildren && !_s.ManualProgress;

    public string PlannedProgressText => HasSchedule ? $"{_s.PlannedProgress:0}%" : string.Empty;

    public string VarianceText => _s.FinishVariance switch
    {
        null => "No baseline",
        0 => "On schedule",
        > 0 and var v => $"{v} {(v == 1 ? "day" : "days")} late",
        var v => $"{-v} {(v == -1 ? "day" : "days")} early",
    };

    public string FloatText => _s.TotalFloat switch
    {
        null => string.Empty,
        <= 0 => "None — on the critical path",
        var f => $"{f} {(f == 1 ? "day" : "days")}",
    };

    public string ToolTipText
    {
        get
        {
            if (!HasSchedule) return $"{Wbs}  {Name}\nNo dates yet — add subtasks to this section.";
            var dates = IsMilestone
                ? DateFormats.Format(_s.Start, _s.DateFormat)
                : $"{DateFormats.Format(_s.Start, _s.DateFormat)} → {DateFormats.Format(_s.Finish, _s.DateFormat)}  ·  {DurationText}";
            var text = $"{Wbs}  {Name}\n{dates}\n{ProgressText} complete · {StatusText}";
            if (_s.AssignedTo.Length > 0) text += $"\nAssigned to {_s.AssignedTo}";
            if (_s.IssuesText.Length > 0) text += "\n\n" + _s.IssuesText;
            return text;
        }
    }

    // ------------------------------------------------------------------ editable

    public string Name
    {
        get => _s.Name;
        set
        {
            if (value == _s.Name) return;
            _sheet.EditName(this, value);
        }
    }

    public bool IsExpanded
    {
        get => !_s.IsCollapsed;
        set
        {
            if (value == !_s.IsCollapsed) return;
            _sheet.SetCollapsed(Id, !value);
        }
    }

    public string StartText
    {
        get => _s.HasSchedule ? DateFormats.Format(_s.Start, _s.DateFormat) : string.Empty;
        set => _sheet.EditStartText(this, value);
    }

    public string FinishText
    {
        get => _s.HasSchedule ? DateFormats.Format(_s.Finish, _s.DateFormat) : string.Empty;
        set => _sheet.EditFinishText(this, value);
    }

    /// <summary>Calendar-picker friendly start date (DateTime with no time or zone meaning).</summary>
    public DateTime? StartDate
    {
        get => _s.HasSchedule ? _s.Start.ToDateTime(TimeOnly.MinValue) : null;
        set
        {
            if (value is null) return;
            var d = DateOnly.FromDateTime(value.Value);
            if (d != _s.Start) _sheet.EditStart(this, d);
        }
    }

    public DateTime? FinishDate
    {
        get => _s.HasSchedule ? _s.Finish.ToDateTime(TimeOnly.MinValue) : null;
        set
        {
            if (value is null) return;
            var d = DateOnly.FromDateTime(value.Value);
            if (d != _s.Finish) _sheet.EditFinish(this, d);
        }
    }

    public string DurationText
    {
        get => !_s.HasSchedule ? string.Empty : IsMilestone ? "Milestone" : _s.Duration == 1 ? "1 day" : $"{_s.Duration} days";
        set => _sheet.EditDurationText(this, value);
    }

    public double Progress
    {
        get => _s.Progress;
        set => _sheet.EditProgress(this, value, coalesce: true);
    }

    public string ProgressText
    {
        get => $"{Math.Round(_s.Progress):0}%";
        set => _sheet.EditProgressText(this, value);
    }

    public string AssignedTo
    {
        get => _s.AssignedTo;
        set
        {
            if ((value ?? string.Empty).Trim() == _s.AssignedTo) return;
            _sheet.EditTask(this, "Assign task", t => t.AssignedTo = (value ?? string.Empty).Trim());
        }
    }

    public WorkStatus Status
    {
        get => _s.Status;
        set
        {
            if (value == _s.Status) return;
            _sheet.EditStatus(this, value);
        }
    }

    public TaskPriority Priority
    {
        get => _s.Priority;
        set
        {
            if (value == _s.Priority) return;
            _sheet.EditTask(this, "Change priority", t => t.Priority = value);
        }
    }

    /// <summary>Category id, or <see cref="Guid.Empty"/> for none (combo boxes can't select null).</summary>
    public Guid CategoryId
    {
        get => _s.CategoryId;
        set
        {
            if (value == _s.CategoryId) return;
            _sheet.EditTask(this, "Change category", t => t.CategoryId = value == Guid.Empty ? null : value);
        }
    }

    public string PredecessorsText
    {
        get => _s.Predecessors;
        set
        {
            if ((value ?? string.Empty).Trim() == _s.Predecessors) return;
            _sheet.EditPredecessorsText(this, value ?? string.Empty);
        }
    }

    public string Description
    {
        get => _s.Description;
        set
        {
            if ((value ?? string.Empty) == _s.Description) return;
            _sheet.EditTask(this, "Edit description", t => t.Description = value ?? string.Empty, $"desc:{Id}");
        }
    }

    public string Notes
    {
        get => _s.Notes;
        set
        {
            if ((value ?? string.Empty) == _s.Notes) return;
            _sheet.EditTask(this, "Edit notes", t => t.Notes = value ?? string.Empty, $"notes:{Id}");
        }
    }

    public bool ManualDates
    {
        get => _s.ManualDates;
        set
        {
            if (value == _s.ManualDates) return;
            _sheet.EditTask(this, value ? "Use manual section dates" : "Use automatic section dates", t => t.ManualDates = value);
        }
    }

    public bool ManualProgress
    {
        get => _s.ManualProgress;
        set
        {
            if (value == _s.ManualProgress) return;
            _sheet.EditTask(this, value ? "Use manual section progress" : "Use automatic section progress", t => t.ManualProgress = value);
        }
    }

    public TaskKind KindValue
    {
        get => _s.Kind;
        set
        {
            if (value == _s.Kind) return;
            _sheet.ChangeKind(this, value);
        }
    }

    public override string ToString() => $"{Wbs} {Name}";
}
