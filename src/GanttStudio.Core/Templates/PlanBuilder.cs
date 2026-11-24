using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;

namespace GanttStudio.Core.Templates;

/// <summary>
/// Small fluent helper for building plans in code (templates, samples and tests).
/// Offsets and durations are in working days relative to the project start.
/// </summary>
public sealed class PlanBuilder(Sheet sheet, WorkCalendar calendar, DateOnly projectStart)
{
    private readonly Dictionary<string, Guid> _keys = new(StringComparer.Ordinal);
    private int _level;

    public Sheet Sheet { get; } = sheet;

    public Guid this[string key] => _keys[key];

    public PlanBuilder Section(string name, Action<PlanBuilder> children, string? key = null, RgbColor? color = null)
    {
        var t = new TaskItem { Name = name, Kind = TaskKind.Section, Level = _level, Start = projectStart, Finish = projectStart, Color = color };
        Sheet.Tasks.Add(t);
        if (key is not null) _keys[key] = t.Id;
        _level++;
        children(this);
        _level--;
        return this;
    }

    public PlanBuilder Task(string name, int offset, int duration, double progress = 0, string? key = null, string assigned = "",
        TaskPriority priority = TaskPriority.Normal, string description = "", Guid? category = null)
    {
        var start = calendar.SnapStart(calendar.Shift(calendar.SnapStart(projectStart), offset));
        var t = new TaskItem
        {
            Name = name,
            Kind = TaskKind.Task,
            Level = _level,
            Start = start,
            Finish = calendar.FinishFromDuration(start, duration),
            AssignedTo = assigned,
            Priority = priority,
            Description = description,
            CategoryId = category,
        };
        Scheduling.TaskEditor.SetProgress(t, progress);
        Sheet.Tasks.Add(t);
        if (key is not null) _keys[key] = t.Id;
        return this;
    }

    public PlanBuilder Milestone(string name, int offset, string? key = null, RgbColor? color = null, string description = "", double progress = 0)
    {
        var date = calendar.SnapStart(calendar.Shift(calendar.SnapStart(projectStart), offset));
        var t = new TaskItem { Name = name, Kind = TaskKind.Milestone, Level = _level, Start = date, Finish = date, Color = color, Description = description };
        Scheduling.TaskEditor.SetProgress(t, progress);
        Sheet.Tasks.Add(t);
        if (key is not null) _keys[key] = t.Id;
        return this;
    }

    public PlanBuilder Link(string predecessor, string successor, DependencyType type = DependencyType.FinishToStart, int lag = 0)
    {
        Sheet.Dependencies.Add(new Dependency { PredecessorId = _keys[predecessor], SuccessorId = _keys[successor], Type = type, Lag = lag });
        return this;
    }
}
