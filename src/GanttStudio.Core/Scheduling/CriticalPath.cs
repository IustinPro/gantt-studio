using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;

namespace GanttStudio.Core.Scheduling;

/// <summary>
/// Critical path analysis on the current schedule. Late finish dates are propagated
/// backwards from the project finish through dependencies (and from sections to their
/// children); total float is the slack between a row's finish and its late finish.
/// Rows with no float are critical: any delay to them delays the project.
/// </summary>
public static class CriticalPath
{
    public sealed record Result(Dictionary<Guid, int> TotalFloat, HashSet<Guid> Critical, DateOnly ProjectFinish);

    public static Result Compute(Sheet sheet, WorkCalendar cal, bool[] hasSchedule)
    {
        var tasks = sheet.Tasks;
        var n = tasks.Count;
        var floatMap = new Dictionary<Guid, int>();
        var critical = new HashSet<Guid>();
        if (n == 0) return new Result(floatMap, critical, default);

        DateOnly? finish = null;
        for (var i = 0; i < n; i++)
            if (hasSchedule[i] && (finish is null || tasks[i].Finish > finish)) finish = tasks[i].Finish;
        if (finish is null) return new Result(floatMap, critical, default);
        var projectFinish = finish.Value;

        var lateFinish = new DateOnly[n];
        for (var i = 0; i < n; i++) lateFinish[i] = projectFinish;

        var index = new Dictionary<Guid, int>(n);
        for (var i = 0; i < n; i++) index[tasks[i].Id] = i;
        var parent = new int[n];
        for (var i = 0; i < n; i++) parent[i] = OutlineOperations.ParentIndex(tasks, i);

        int Dur(int i) => tasks[i].IsMilestone ? 0 : Math.Max(1, cal.Duration(tasks[i].Start, tasks[i].Finish));
        DateOnly LateStart(int i) => Dur(i) <= 1 ? lateFinish[i] : cal.Shift(lateFinish[i], -(Dur(i) - 1));

        // Monotone relaxation; converges because the dependency graph is acyclic.
        for (var pass = 0; pass < n + 5; pass++)
        {
            var changed = false;
            foreach (var d in sheet.Dependencies)
            {
                if (!index.TryGetValue(d.PredecessorId, out var p) || !index.TryGetValue(d.SuccessorId, out var s)) continue;
                if (!hasSchedule[p] || !hasSchedule[s]) continue;
                var instantaneous = tasks[p].IsMilestone || tasks[s].IsMilestone;
                var bound = d.Type switch
                {
                    DependencyType.FinishToStart => cal.Shift(LateStart(s), -((instantaneous ? 0 : 1) + d.Lag)),
                    DependencyType.StartToStart => cal.Shift(cal.Shift(LateStart(s), -d.Lag), Math.Max(0, Dur(p) - 1)),
                    DependencyType.FinishToFinish => cal.Shift(lateFinish[s], -d.Lag),
                    DependencyType.StartToFinish => cal.Shift(cal.Shift(lateFinish[s], -d.Lag + (instantaneous ? 0 : 1)), Math.Max(0, Dur(p) - 1)),
                    _ => lateFinish[p],
                };
                if (bound < lateFinish[p])
                {
                    lateFinish[p] = bound;
                    changed = true;
                }
            }
            for (var i = 0; i < n; i++)
            {
                var pi = parent[i];
                if (pi >= 0 && lateFinish[pi] < lateFinish[i])
                {
                    lateFinish[i] = lateFinish[pi];
                    changed = true;
                }
            }
            if (!changed) break;
        }

        for (var i = 0; i < n; i++)
        {
            if (!hasSchedule[i]) continue;
            var f = cal.Difference(tasks[i].Finish, lateFinish[i]);
            floatMap[tasks[i].Id] = f;
            var isLeaf = !OutlineOperations.HasChildren(tasks, i);
            if (isLeaf && f <= 0) critical.Add(tasks[i].Id);
        }
        // A section is critical when any of its subtasks is.
        for (var i = n - 1; i >= 0; i--)
        {
            if (!critical.Contains(tasks[i].Id)) continue;
            var pi = parent[i];
            while (pi >= 0)
            {
                critical.Add(tasks[pi].Id);
                pi = parent[pi];
            }
        }
        return new Result(floatMap, critical, projectFinish);
    }
}
