using GanttStudio.Core.Model;

namespace GanttStudio.Core.Analysis;

public enum IssueKind
{
    DependencyViolated,
    StartsBeforeProjectStart,
    FinishesAfterProjectEnd,
    ResourceOverallocated,
    SectionDoesNotCoverSubtasks,
}

public enum IssueSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>A scheduling problem detected on a row.</summary>
public sealed record ScheduleIssue(IssueKind Kind, IssueSeverity Severity, Guid TaskId, string Message, Guid? DependencyId = null);

/// <summary>Derived (never persisted) information about one row.</summary>
public sealed class TaskAnalysis
{
    public required Guid Id { get; init; }
    public required int Index { get; init; }
    public required string Wbs { get; init; }
    public Guid? ParentId { get; init; }
    public bool HasChildren { get; init; }

    /// <summary>False for an empty section without manual dates: there is nothing to draw.</summary>
    public bool HasSchedule { get; init; }

    /// <summary>Duration in project units (working or calendar days). 0 for milestones.</summary>
    public int Duration { get; init; }
    public bool IsOverdue { get; init; }
    public bool IsCritical { get; init; }
    public int? TotalFloat { get; init; }

    /// <summary>Status shown for the row; sections derive theirs from their subtasks.</summary>
    public WorkStatus EffectiveStatus { get; init; }

    /// <summary>Progress that should have been achieved by today according to the plan (baseline if set).</summary>
    public double PlannedProgress { get; init; }

    /// <summary>Finish variance against the baseline, in project units (positive = late). Null without a baseline.</summary>
    public int? FinishVariance { get; init; }

    /// <summary>Index into the palette used for "by section" colouring.</summary>
    public int SectionColorIndex { get; init; }

    public List<ScheduleIssue> Issues { get; } = [];
    public bool HasViolation => Issues.Any(i => i.Kind == IssueKind.DependencyViolated);
}

/// <summary>Results of analysing a sheet at a point in time.</summary>
public sealed class SheetAnalysis
{
    public required Guid SheetId { get; init; }
    public required IReadOnlyList<TaskAnalysis> Rows { get; init; }
    public required IReadOnlyDictionary<Guid, TaskAnalysis> ById { get; init; }
    public required IReadOnlyList<ScheduleIssue> Issues { get; init; }
    public required ProjectStatistics Statistics { get; init; }
    public required HashSet<Guid> ViolatedDependencies { get; init; }
    public required IReadOnlyDictionary<string, Guid> WbsToId { get; init; }
    public required IReadOnlyDictionary<Guid, string> IdToWbs { get; init; }

    public TaskAnalysis? Get(Guid id) => ById.GetValueOrDefault(id);
}

/// <summary>Headline numbers for the overview panel and exports.</summary>
public sealed record ProjectStatistics
{
    public DateOnly? Start { get; init; }
    public DateOnly? Finish { get; init; }
    public int TaskCount { get; init; }
    public int MilestoneCount { get; init; }
    public int SectionCount { get; init; }
    public int CompletedCount { get; init; }
    public int InProgressCount { get; init; }
    public int OverdueCount { get; init; }
    public int CriticalCount { get; init; }
    public int IssueCount { get; init; }
    public double PercentComplete { get; init; }
    public double PlannedPercentComplete { get; init; }

    /// <summary>Length in project units (working or calendar days).</summary>
    public int Duration { get; init; }
    public int CalendarDays { get; init; }

    public static readonly ProjectStatistics Empty = new();

    /// <summary>Combines per-sheet statistics into project-wide figures.</summary>
    public static ProjectStatistics Combine(IEnumerable<ProjectStatistics> parts)
    {
        var list = parts.ToList();
        if (list.Count == 0) return Empty;
        var starts = list.Where(p => p.Start.HasValue).Select(p => p.Start!.Value).ToList();
        var finishes = list.Where(p => p.Finish.HasValue).Select(p => p.Finish!.Value).ToList();
        var totalWeight = list.Sum(p => Math.Max(1, p.Duration) * (p.TaskCount + p.MilestoneCount > 0 ? 1 : 0));
        double Weighted(Func<ProjectStatistics, double> f) => totalWeight == 0 ? 0 :
            list.Sum(p => f(p) * Math.Max(1, p.Duration) * (p.TaskCount + p.MilestoneCount > 0 ? 1 : 0)) / totalWeight;
        DateOnly? start = starts.Count > 0 ? starts.Min() : null;
        DateOnly? finish = finishes.Count > 0 ? finishes.Max() : null;
        return new ProjectStatistics
        {
            Start = start,
            Finish = finish,
            TaskCount = list.Sum(p => p.TaskCount),
            MilestoneCount = list.Sum(p => p.MilestoneCount),
            SectionCount = list.Sum(p => p.SectionCount),
            CompletedCount = list.Sum(p => p.CompletedCount),
            InProgressCount = list.Sum(p => p.InProgressCount),
            OverdueCount = list.Sum(p => p.OverdueCount),
            CriticalCount = list.Sum(p => p.CriticalCount),
            IssueCount = list.Sum(p => p.IssueCount),
            PercentComplete = Math.Round(Weighted(p => p.PercentComplete), 1),
            PlannedPercentComplete = Math.Round(Weighted(p => p.PlannedPercentComplete), 1),
            Duration = list.Max(p => p.Duration),
            CalendarDays = start is not null && finish is not null ? finish.Value.DayNumber - start.Value.DayNumber + 1 : 0,
        };
    }
}
