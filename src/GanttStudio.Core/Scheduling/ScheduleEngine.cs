using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;

namespace GanttStudio.Core.Scheduling;

/// <summary>
/// Keeps derived schedule data consistent: section roll-ups and (optionally) automatic
/// rescheduling of successors so that every dependency is satisfied.
/// </summary>
public static class ScheduleEngine
{
    /// <summary>Normalises and recalculates every sheet of the project.</summary>
    public static void RecalculateAll(Project project)
    {
        foreach (var sheet in project.Sheets) Recalculate(project, sheet);
    }

    public static void Recalculate(Project project, Sheet sheet)
    {
        OutlineOperations.Normalize(sheet);
        if (project.AutoScheduleSuccessors && sheet.Dependencies.Count > 0)
            EnforceDependencies(sheet, project.Calendar);
        RollUp(sheet, project.Calendar);
    }

    /// <summary>
    /// Computes section dates and progress from their children (unless overridden).
    /// Returns a per-row flag telling whether the row has any dates to show
    /// (an empty section without manual dates has none).
    /// </summary>
    public static bool[] RollUp(Sheet sheet, WorkCalendar cal)
    {
        var tasks = sheet.Tasks;
        var n = tasks.Count;
        var hasSchedule = new bool[n];
        var weight = new double[n];

        // Children always follow their parent, so a reverse pass sees children first.
        for (var i = n - 1; i >= 0; i--)
        {
            var t = tasks[i];
            if (t.Kind != TaskKind.Section || !OutlineOperations.HasChildren(tasks, i))
            {
                if (t.Kind == TaskKind.Section)
                {
                    // Empty section: only scheduled if the user gave it manual dates.
                    hasSchedule[i] = t.ManualDates;
                    weight[i] = t.ManualDates ? Math.Max(1, cal.Duration(t.Start, t.Finish)) : 0;
                    continue;
                }
                hasSchedule[i] = true;
                weight[i] = t.IsMilestone ? 0 : Math.Max(1, cal.Duration(t.Start, t.Finish));
                continue;
            }

            DateOnly? min = null, max = null;
            double sumWeighted = 0, sumWeight = 0, sumPlain = 0;
            var countPlain = 0;
            var end = OutlineOperations.BlockEnd(tasks, i);
            var childLevel = t.Level + 1;
            for (var j = i + 1; j < end; j = OutlineOperations.BlockEnd(tasks, j))
            {
                if (tasks[j].Level != childLevel) continue;
                if (!hasSchedule[j]) continue;
                var c = tasks[j];
                if (min is null || c.Start < min) min = c.Start;
                if (max is null || c.Finish > max) max = c.Finish;
                sumWeighted += c.Progress * weight[j];
                sumWeight += weight[j];
                sumPlain += c.Progress;
                countPlain++;
            }

            if (!t.ManualDates && min is not null && max is not null)
            {
                t.Start = min.Value;
                t.Finish = max.Value;
            }
            hasSchedule[i] = t.ManualDates || min is not null;
            weight[i] = sumWeight;
            if (!t.ManualProgress)
            {
                var progress = sumWeight > 0 ? sumWeighted / sumWeight : countPlain > 0 ? sumPlain / countPlain : 0;
                t.Progress = Math.Round(progress, 1);
            }
        }
        return hasSchedule;
    }

    /// <summary>
    /// Pushes successors later until every dependency is satisfied. Tasks are never pulled
    /// earlier, so deliberate gaps are preserved. Returns the ids of rows that moved.
    /// </summary>
    public static HashSet<Guid> EnforceDependencies(Sheet sheet, WorkCalendar cal)
    {
        var moved = new HashSet<Guid>();
        if (sheet.Dependencies.Count == 0) return moved;

        // Repeat until stable. Each pass settles at least one more level of the dependency
        // chain, so a consistent schedule converges within (rows + a few) passes. Links that
        // contradict each other (a cycle created through the hierarchy, or a bad file) would
        // push dates forever: in that case restore the original dates and leave the conflict
        // to be reported as dependency violations.
        var original = sheet.Tasks.Select(t => (t.Start, t.Finish)).ToArray();
        var maxPasses = Math.Min(400, sheet.Tasks.Count + 10);
        var converged = false;
        for (var pass = 0; pass < maxPasses; pass++)
        {
            RollUp(sheet, cal);
            var changed = false;
            foreach (var dep in sheet.Dependencies)
            {
                var pi = sheet.IndexOf(dep.PredecessorId);
                var si = sheet.IndexOf(dep.SuccessorId);
                if (pi < 0 || si < 0) continue;
                var pred = sheet.Tasks[pi];
                var succ = sheet.Tasks[si];
                if (succ.IsSection && !OutlineOperations.HasChildren(sheet.Tasks, si) && !succ.ManualDates) continue;
                if (pred.IsSection && !OutlineOperations.HasChildren(sheet.Tasks, pi) && !pred.ManualDates) continue;

                var earliest = DependencyRules.EarliestAnchor(pred, succ, dep.Type, dep.Lag, cal);
                var anchor = DependencyRules.Anchor(succ, dep.Type);
                if (anchor >= earliest) continue;

                if (succ.IsSection && OutlineOperations.HasChildren(sheet.Tasks, si))
                {
                    var delta = Math.Max(1, cal.Difference(anchor, earliest));
                    var end = OutlineOperations.BlockEnd(sheet.Tasks, si);
                    for (var j = si; j < end; j++)
                    {
                        var t = sheet.Tasks[j];
                        if (t.IsSection && !t.ManualDates) continue;
                        ShiftKeepingDuration(t, delta, cal);
                        moved.Add(t.Id);
                    }
                }
                else
                {
                    MoveAnchor(succ, dep.Type, earliest, cal);
                    moved.Add(succ.Id);
                }
                changed = true;
            }
            if (!changed)
            {
                converged = true;
                break;
            }
        }
        if (!converged)
        {
            for (var i = 0; i < sheet.Tasks.Count && i < original.Length; i++)
                (sheet.Tasks[i].Start, sheet.Tasks[i].Finish) = original[i];
            moved.Clear();
        }
        RollUp(sheet, cal);
        return moved;
    }

    private static void MoveAnchor(TaskItem t, DependencyType type, DateOnly earliest, WorkCalendar cal)
    {
        if (t.IsMilestone)
        {
            t.Start = t.Finish = earliest;
            return;
        }
        var duration = Math.Max(1, cal.Duration(t.Start, t.Finish));
        if (DependencyRules.ConstrainsStart(type))
        {
            t.Start = cal.SnapStart(earliest);
            t.Finish = cal.FinishFromDuration(t.Start, duration);
        }
        else
        {
            t.Finish = earliest;
            t.Start = cal.StartFromDuration(t.Finish, duration);
            if (t.Start > t.Finish) t.Start = t.Finish;
        }
    }

    /// <summary>Moves a row by <paramref name="delta"/> units while keeping its duration.</summary>
    public static void ShiftKeepingDuration(TaskItem t, int delta, WorkCalendar cal)
    {
        if (delta == 0) return;
        if (t.IsMilestone)
        {
            t.Start = t.Finish = cal.Shift(t.Start, delta);
            return;
        }
        var duration = Math.Max(1, cal.Duration(t.Start, t.Finish));
        t.Start = cal.SnapStart(cal.Shift(t.Start, delta));
        t.Finish = cal.FinishFromDuration(t.Start, duration);
    }

    /// <summary>
    /// Moves a row so that it starts on <paramref name="newStart"/>, keeping its duration in
    /// the project's units (used by bar dragging). Sections move their whole block.
    /// </summary>
    public static void MoveTo(Sheet sheet, TaskItem task, DateOnly newStart, WorkCalendar cal)
    {
        if (task.IsMilestone)
        {
            task.Start = task.Finish = newStart;
            return;
        }
        var i = sheet.IndexOf(task.Id);
        if (task.IsSection && i >= 0 && OutlineOperations.HasChildren(sheet.Tasks, i))
        {
            // Shift every scheduled descendant by the same calendar offset, then snap.
            var offset = newStart.DayNumber - task.Start.DayNumber;
            if (offset == 0) return;
            var end = OutlineOperations.BlockEnd(sheet.Tasks, i);
            for (var j = i + 1; j < end; j++)
            {
                var c = sheet.Tasks[j];
                if (c.IsSection && !c.ManualDates) continue;
                MoveByCalendarDays(c, offset, cal);
            }
            if (task.ManualDates) MoveByCalendarDays(task, offset, cal);
            return;
        }
        MoveByCalendarDays(task, newStart.DayNumber - task.Start.DayNumber, cal);
    }

    private static void MoveByCalendarDays(TaskItem t, int offset, WorkCalendar cal)
    {
        if (offset == 0) return;
        if (t.IsMilestone)
        {
            t.Start = t.Finish = t.Start.AddDays(offset);
            return;
        }
        var duration = Math.Max(1, cal.Duration(t.Start, t.Finish));
        var start = t.Start.AddDays(offset);
        // When counting working days keep the working duration and avoid starting on a day off.
        t.Start = cal.UsesWorkingDays ? cal.NextWorkingDay(start) : start;
        t.Finish = cal.FinishFromDuration(t.Start, duration);
    }
}
