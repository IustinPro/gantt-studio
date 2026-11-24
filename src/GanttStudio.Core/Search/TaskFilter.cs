using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;

namespace GanttStudio.Core.Search;

/// <summary>Filter criteria for the task table and chart.</summary>
public sealed record TaskFilter
{
    public string Text { get; init; } = string.Empty;
    public IReadOnlySet<WorkStatus> Statuses { get; init; } = new HashSet<WorkStatus>();
    public IReadOnlySet<TaskPriority> Priorities { get; init; } = new HashSet<TaskPriority>();
    public Guid? CategoryId { get; init; }
    public string Resource { get; init; } = string.Empty;
    public bool OnlyOverdue { get; init; }
    public bool OnlyCritical { get; init; }
    public bool OnlyMilestones { get; init; }
    public bool OnlyWithIssues { get; init; }

    public static readonly TaskFilter None = new();

    public bool IsActive =>
        !string.IsNullOrWhiteSpace(Text) || Statuses.Count > 0 || Priorities.Count > 0 || CategoryId is not null ||
        !string.IsNullOrWhiteSpace(Resource) || OnlyOverdue || OnlyCritical || OnlyMilestones || OnlyWithIssues;

    /// <summary>True when the row itself matches the criteria.</summary>
    public bool Matches(TaskItem t, TaskAnalysis? a)
    {
        if (!string.IsNullOrWhiteSpace(Text))
        {
            var q = Text.Trim();
            var hit = t.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                      || t.AssignedTo.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                      || t.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                      || t.Notes.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                      || (a is not null && a.Wbs == q);
            if (!hit) return false;
        }
        if (Statuses.Count > 0 && !Statuses.Contains(a?.EffectiveStatus ?? t.Status)) return false;
        if (Priorities.Count > 0 && !Priorities.Contains(t.Priority)) return false;
        if (CategoryId is not null && t.CategoryId != CategoryId) return false;
        if (!string.IsNullOrWhiteSpace(Resource) &&
            !SheetAnalyzer.SplitResources(t.AssignedTo).Any(r => r.Equals(Resource.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            return false;
        if (OnlyOverdue && a is { IsOverdue: false }) return false;
        if (OnlyCritical && a is { IsCritical: false }) return false;
        if (OnlyMilestones && !t.IsMilestone) return false;
        if (OnlyWithIssues && a is { Issues.Count: 0 }) return false;
        return true;
    }

    /// <summary>
    /// Ids of rows to display: every matching row plus its ancestors (so the hierarchy
    /// context stays visible). Returns null when no filter is active.
    /// </summary>
    public HashSet<Guid>? VisibleIds(Sheet sheet, SheetAnalysis analysis)
    {
        if (!IsActive) return null;
        var tasks = sheet.Tasks;
        var result = new HashSet<Guid>();
        for (var i = 0; i < tasks.Count; i++)
        {
            if (!Matches(tasks[i], analysis.Get(tasks[i].Id))) continue;
            result.Add(tasks[i].Id);
            foreach (var p in OutlineOperations.AncestorIndices(tasks, i)) result.Add(tasks[p].Id);
        }
        return result;
    }
}
