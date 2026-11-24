using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;

namespace GanttStudio.Rendering;

/// <summary>One row as the renderer sees it: everything needed to draw it, already resolved.</summary>
public sealed class ChartRow
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Wbs { get; init; }
    public required TaskKind Kind { get; init; }
    public required int Level { get; init; }
    public bool HasChildren { get; init; }
    public bool IsCollapsed { get; init; }
    public bool HasSchedule { get; init; }
    public DateOnly Start { get; init; }
    public DateOnly Finish { get; init; }
    public double Progress { get; init; }
    public RgbColor Color { get; init; }
    public bool IsCritical { get; init; }
    public bool IsOverdue { get; init; }
    public bool HasViolation { get; init; }
    public DateOnly? BaselineStart { get; init; }
    public DateOnly? BaselineFinish { get; init; }

    // Table values (used by exports and tooltips).
    public int Duration { get; init; }
    public string AssignedTo { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public string PriorityText { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public string Predecessors { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;

    public bool IsSection => Kind == TaskKind.Section;
    public bool IsMilestone => Kind == TaskKind.Milestone;
    public bool IsSummary => Kind == TaskKind.Section;
}

public sealed class ChartLink
{
    public required Guid Id { get; init; }
    public required Guid From { get; init; }
    public required Guid To { get; init; }
    public required DependencyType Type { get; init; }
    public bool Violated { get; init; }
    public bool Critical { get; init; }
}

/// <summary>Immutable input for one render pass.</summary>
public sealed class ChartModel
{
    public required IReadOnlyList<ChartRow> Rows { get; init; }
    public required IReadOnlyList<ChartLink> Links { get; init; }
    public required WorkCalendar Calendar { get; init; }
    public required DateOnly Today { get; init; }
    public required ChartSettings Settings { get; init; }
    public required ChartStyle Style { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;

    private Dictionary<Guid, int>? _rowIndex;

    public IReadOnlyDictionary<Guid, int> RowIndex => _rowIndex ??= BuildIndex();

    private Dictionary<Guid, int> BuildIndex()
    {
        var d = new Dictionary<Guid, int>(Rows.Count);
        for (var i = 0; i < Rows.Count; i++) d[Rows[i].Id] = i;
        return d;
    }

    /// <summary>Earliest start and latest finish of all scheduled rows, or null when nothing is scheduled.</summary>
    public (DateOnly Start, DateOnly Finish)? DateSpan()
    {
        DateOnly? s = null, f = null;
        foreach (var r in Rows)
        {
            if (!r.HasSchedule) continue;
            if (s is null || r.Start < s) s = r.Start;
            if (f is null || r.Finish > f) f = r.Finish;
            if (r.BaselineStart is { } bs && Settings.ShowBaseline && bs < s) s = bs;
            if (r.BaselineFinish is { } bf && Settings.ShowBaseline && bf > f) f = bf;
        }
        return s is null || f is null ? null : (s.Value, f.Value);
    }
}
