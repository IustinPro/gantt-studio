using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;

namespace GanttStudio.Core.Scheduling;

/// <summary>
/// Date constraints implied by dependencies.
/// Dates are inclusive days. A task occupies the whole of its start and finish days.
/// Milestones are instantaneous: a milestone can be reached on the same day a predecessor
/// task finishes, and a task can start on the same day as a predecessor milestone.
/// </summary>
public static class DependencyRules
{
    /// <summary>Whether the constraint applies to the successor's start (FS, SS) or finish (FF, SF).</summary>
    public static bool ConstrainsStart(DependencyType type) =>
        type is DependencyType.FinishToStart or DependencyType.StartToStart;

    /// <summary>
    /// Earliest permitted date for the successor's anchor (its start for FS/SS, its finish for FF/SF).
    /// </summary>
    public static DateOnly EarliestAnchor(TaskItem pred, TaskItem succ, DependencyType type, int lag, WorkCalendar cal)
    {
        var instantaneous = pred.IsMilestone || succ.IsMilestone;
        return type switch
        {
            DependencyType.FinishToStart => cal.Shift(pred.Finish, (instantaneous ? 0 : 1) + lag),
            DependencyType.StartToStart => cal.Shift(pred.Start, lag),
            DependencyType.FinishToFinish => cal.Shift(pred.Finish, lag),
            DependencyType.StartToFinish => cal.Shift(pred.Start, (instantaneous ? 0 : -1) + lag),
            _ => pred.Finish,
        };
    }

    public static DateOnly Anchor(TaskItem succ, DependencyType type) => ConstrainsStart(type) ? succ.Start : succ.Finish;

    /// <summary>True when the successor violates the dependency.</summary>
    public static bool IsViolated(TaskItem pred, TaskItem succ, Dependency dep, WorkCalendar cal) =>
        Anchor(succ, dep.Type) < EarliestAnchor(pred, succ, dep.Type, dep.Lag, cal);

    /// <summary>
    /// Checks whether a new link may be created. Returns null when allowed, otherwise a
    /// user-facing explanation.
    /// </summary>
    public static string? ValidateNewLink(Sheet sheet, Guid predecessorId, Guid successorId)
    {
        if (predecessorId == successorId) return "A task cannot depend on itself.";
        var p = sheet.IndexOf(predecessorId);
        var s = sheet.IndexOf(successorId);
        if (p < 0 || s < 0) return "Both tasks must be on the same sheet.";
        if (OutlineOperations.IsAncestorOf(sheet.Tasks, p, s) || OutlineOperations.IsAncestorOf(sheet.Tasks, s, p))
            return "A section cannot be linked to one of its own subtasks.";
        if (sheet.Dependencies.Any(d =>
                (d.PredecessorId == predecessorId && d.SuccessorId == successorId) ||
                (d.PredecessorId == successorId && d.SuccessorId == predecessorId)))
            return "These tasks are already linked.";
        if (DependencyGraph.WouldCreateCycle(sheet, predecessorId, successorId))
            return "This link would create a circular dependency.";
        return null;
    }
}
