namespace GanttStudio.Core.Model;

/// <summary>
/// A single row of a plan: a task, a section (summary) or a milestone.
/// Rows are stored in a flat list in outline order; the hierarchy is expressed
/// through <see cref="Level"/> (like an outline in a word processor). This keeps
/// persistence trivial and makes hierarchy operations easy to reason about.
/// </summary>
public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public TaskKind Kind { get; set; } = TaskKind.Task;

    /// <summary>Outline depth, 0 for top level. Invariant: Level[i] &lt;= Level[i-1] + 1.</summary>
    public int Level { get; set; }

    /// <summary>First day of work (inclusive).</summary>
    public DateOnly Start { get; set; }

    /// <summary>Last day of work (inclusive). Equal to <see cref="Start"/> for milestones.</summary>
    public DateOnly Finish { get; set; }

    /// <summary>Percent complete, 0..100.</summary>
    public double Progress { get; set; }

    public WorkStatus Status { get; set; } = WorkStatus.NotStarted;
    public TaskPriority Priority { get; set; } = TaskPriority.Normal;
    public Guid? CategoryId { get; set; }
    public string AssignedTo { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;

    /// <summary>Optional explicit colour that overrides the sheet's colour mode.</summary>
    public RgbColor? Color { get; set; }

    /// <summary>Whether the children of this section are hidden.</summary>
    public bool IsCollapsed { get; set; }

    /// <summary>For sections: use <see cref="Start"/>/<see cref="Finish"/> as entered instead of rolling them up.</summary>
    public bool ManualDates { get; set; }

    /// <summary>For sections: use <see cref="Progress"/> as entered instead of rolling it up.</summary>
    public bool ManualProgress { get; set; }

    public DateOnly? BaselineStart { get; set; }
    public DateOnly? BaselineFinish { get; set; }

    public bool IsSection => Kind == TaskKind.Section;
    public bool IsMilestone => Kind == TaskKind.Milestone;
    public bool HasBaseline => BaselineStart.HasValue && BaselineFinish.HasValue;

    public TaskItem Clone() => (TaskItem)MemberwiseClone();

    /// <summary>Clone with a fresh identity.</summary>
    public TaskItem CloneWithNewId()
    {
        var c = Clone();
        c.Id = Guid.NewGuid();
        return c;
    }

    public override string ToString() => $"{Kind} '{Name}' L{Level} {Start:yyyy-MM-dd}..{Finish:yyyy-MM-dd}";
}
