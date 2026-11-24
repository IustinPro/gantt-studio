using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;
using GanttStudio.Core.Scheduling;

namespace GanttStudio.Core.Analysis;

/// <summary>
/// Produces <see cref="SheetAnalysis"/>: outline numbers, durations, overdue and critical
/// flags, dependency violations, conflicts and statistics. Pure function of the model.
/// </summary>
public static class SheetAnalyzer
{
    public static SheetAnalysis Analyze(Project project, Sheet sheet, DateOnly today)
    {
        var cal = project.Calendar;
        var tasks = sheet.Tasks;
        var n = tasks.Count;
        var wbs = WbsNumbering.Compute(tasks);
        var hasSchedule = ScheduleEngine.RollUp(sheet, cal);
        var cpm = CriticalPath.Compute(sheet, cal, hasSchedule);

        var idToWbs = new Dictionary<Guid, string>(n);
        var wbsToId = new Dictionary<string, Guid>(n);
        for (var i = 0; i < n; i++)
        {
            idToWbs[tasks[i].Id] = wbs[i];
            wbsToId[wbs[i]] = tasks[i].Id;
        }

        // Palette index per top-level section ("by section" colouring).
        var colorIndex = new int[n];
        var topCounter = -1;
        for (var i = 0; i < n; i++)
        {
            if (tasks[i].Level == 0) topCounter++;
            colorIndex[i] = Math.Max(0, topCounter);
        }

        var rows = new TaskAnalysis[n];
        var issues = new List<ScheduleIssue>();
        var overdue = new bool[n];
        for (var i = 0; i < n; i++)
        {
            var t = tasks[i];
            var leaf = !OutlineOperations.HasChildren(tasks, i);
            overdue[i] = leaf && t.Kind != TaskKind.Section && hasSchedule[i] && t.Finish < today && t.Progress < 100 && t.Status != WorkStatus.Completed;
        }
        // Sections are overdue if a subtask is.
        for (var i = n - 1; i >= 0; i--)
        {
            if (!overdue[i]) continue;
            var p = OutlineOperations.ParentIndex(tasks, i);
            if (p >= 0) overdue[p] = true;
        }

        var effectiveStatus = ComputeStatuses(tasks);

        for (var i = 0; i < n; i++)
        {
            var t = tasks[i];
            var parent = OutlineOperations.ParentIndex(tasks, i);
            int? variance = t.HasBaseline && hasSchedule[i] ? cal.Difference(t.BaselineFinish!.Value, t.Finish) : null;
            rows[i] = new TaskAnalysis
            {
                Id = t.Id,
                Index = i,
                Wbs = wbs[i],
                ParentId = parent >= 0 ? tasks[parent].Id : null,
                HasChildren = OutlineOperations.HasChildren(tasks, i),
                HasSchedule = hasSchedule[i],
                Duration = t.IsMilestone || !hasSchedule[i] ? 0 : cal.Duration(t.Start, t.Finish),
                IsOverdue = overdue[i],
                IsCritical = cpm.Critical.Contains(t.Id),
                TotalFloat = cpm.TotalFloat.TryGetValue(t.Id, out var f) ? f : null,
                EffectiveStatus = effectiveStatus[i],
                PlannedProgress = hasSchedule[i] ? PlannedProgress(t, today, cal) : 0,
                FinishVariance = variance,
                SectionColorIndex = colorIndex[i],
            };
        }

        // Dependency violations.
        var violated = new HashSet<Guid>();
        var index = new Dictionary<Guid, int>(n);
        for (var i = 0; i < n; i++) index[tasks[i].Id] = i;
        foreach (var d in sheet.Dependencies)
        {
            if (!index.TryGetValue(d.PredecessorId, out var p) || !index.TryGetValue(d.SuccessorId, out var s)) continue;
            if (!hasSchedule[p] || !hasSchedule[s]) continue;
            if (!DependencyRules.IsViolated(tasks[p], tasks[s], d, cal)) continue;
            violated.Add(d.Id);
            var msg = $"{wbs[s]} “{tasks[s].Name}” conflicts with its {d.Type.ToDisplay().ToLowerInvariant()} link from {wbs[p]} “{tasks[p].Name}”.";
            var issue = new ScheduleIssue(IssueKind.DependencyViolated, IssueSeverity.Error, tasks[s].Id, msg, d.Id);
            rows[s].Issues.Add(issue);
            issues.Add(issue);
        }

        // Project date window.
        for (var i = 0; i < n; i++)
        {
            var t = tasks[i];
            if (!hasSchedule[i] || rows[i].HasChildren) continue;
            if (project.StartDate is { } ps && t.Start < ps)
                Add(i, new ScheduleIssue(IssueKind.StartsBeforeProjectStart, IssueSeverity.Warning, t.Id,
                    $"{wbs[i]} “{t.Name}” starts before the project start date."));
            if (project.EndDate is { } pe && t.Finish > pe)
                Add(i, new ScheduleIssue(IssueKind.FinishesAfterProjectEnd, IssueSeverity.Warning, t.Id,
                    $"{wbs[i]} “{t.Name}” finishes after the project end date."));
        }

        // Manually dated sections that don't contain their subtasks.
        for (var i = 0; i < n; i++)
        {
            var t = tasks[i];
            if (!t.IsSection || !t.ManualDates || !rows[i].HasChildren) continue;
            var end = OutlineOperations.BlockEnd(tasks, i);
            for (var j = i + 1; j < end; j++)
            {
                if (!hasSchedule[j]) continue;
                if (tasks[j].Start < t.Start || tasks[j].Finish > t.Finish)
                {
                    Add(i, new ScheduleIssue(IssueKind.SectionDoesNotCoverSubtasks, IssueSeverity.Warning, t.Id,
                        $"Section {wbs[i]} “{t.Name}” has manual dates that don't cover all of its subtasks."));
                    break;
                }
            }
        }

        // Resource over-allocation: the same person on overlapping leaf tasks.
        var byResource = new Dictionary<string, List<int>>(StringComparer.CurrentCultureIgnoreCase);
        for (var i = 0; i < n; i++)
        {
            var t = tasks[i];
            if (t.Kind != TaskKind.Task || rows[i].HasChildren || string.IsNullOrWhiteSpace(t.AssignedTo) || t.Status == WorkStatus.Completed) continue;
            foreach (var person in SplitResources(t.AssignedTo))
            {
                if (!byResource.TryGetValue(person, out var list)) byResource[person] = list = [];
                list.Add(i);
            }
        }
        foreach (var (person, list) in byResource)
        {
            list.Sort((a, b) => tasks[a].Start.CompareTo(tasks[b].Start));
            var flagged = new HashSet<int>();
            for (var a = 0; a < list.Count; a++)
            for (var b = a + 1; b < list.Count; b++)
            {
                var ta = tasks[list[a]];
                var tb = tasks[list[b]];
                if (tb.Start > ta.Finish) break;
                if (flagged.Add(list[b]))
                    Add(list[b], new ScheduleIssue(IssueKind.ResourceOverallocated, IssueSeverity.Warning, tb.Id,
                        $"{person} is assigned to {wbs[list[a]]} “{ta.Name}” and {wbs[list[b]]} “{tb.Name}” at the same time."));
            }
        }

        var stats = ComputeStatistics(tasks, rows, hasSchedule, cal, issues.Count);
        var byId = rows.ToDictionary(r => r.Id);
        return new SheetAnalysis
        {
            SheetId = sheet.Id,
            Rows = rows,
            ById = byId,
            Issues = issues,
            Statistics = stats,
            ViolatedDependencies = violated,
            WbsToId = wbsToId,
            IdToWbs = idToWbs,
        };

        void Add(int row, ScheduleIssue issue)
        {
            rows[row].Issues.Add(issue);
            issues.Add(issue);
        }
    }

    public static IEnumerable<string> SplitResources(string assigned) =>
        assigned.Split([',', ';', '/', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0);

    /// <summary>Planned % complete at <paramref name="today"/>, based on the baseline if present.</summary>
    public static double PlannedProgress(TaskItem t, DateOnly today, WorkCalendar cal)
    {
        var start = t.BaselineStart ?? t.Start;
        var finish = t.BaselineFinish ?? t.Finish;
        if (today < start) return 0;
        if (today > finish) return 100;
        if (t.IsMilestone) return today >= start ? 100 : 0;
        var total = Math.Max(1, cal.Duration(start, finish));
        var elapsed = cal.Duration(start, today);
        return Math.Round(Math.Clamp(100.0 * elapsed / total, 0, 100), 1);
    }

    private static WorkStatus[] ComputeStatuses(List<TaskItem> tasks)
    {
        var n = tasks.Count;
        var result = new WorkStatus[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var t = tasks[i];
            if (!OutlineOperations.HasChildren(tasks, i))
            {
                result[i] = t.Status;
                continue;
            }
            var end = OutlineOperations.BlockEnd(tasks, i);
            bool all = true, none = true, anyHold = false;
            for (var j = i + 1; j < end; j = OutlineOperations.BlockEnd(tasks, j))
            {
                if (tasks[j].Level != t.Level + 1) continue;
                var s = result[j];
                if (s != WorkStatus.Completed) all = false;
                if (s != WorkStatus.NotStarted) none = false;
                if (s == WorkStatus.OnHold) anyHold = true;
            }
            result[i] = all ? WorkStatus.Completed : none ? WorkStatus.NotStarted : anyHold && !tasksInProgress(i, end) ? WorkStatus.OnHold : WorkStatus.InProgress;
        }
        return result;

        bool tasksInProgress(int i, int end)
        {
            for (var j = i + 1; j < end; j++)
                if (result[j] is WorkStatus.InProgress or WorkStatus.Completed) return true;
            return false;
        }
    }

    private static ProjectStatistics ComputeStatistics(List<TaskItem> tasks, TaskAnalysis[] rows, bool[] hasSchedule, WorkCalendar cal, int issueCount)
    {
        DateOnly? start = null, finish = null;
        int taskCount = 0, milestones = 0, sections = 0, completed = 0, inProgress = 0, overdue = 0, critical = 0;
        double weighted = 0, plannedWeighted = 0, weightSum = 0;
        for (var i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            if (t.IsSection || rows[i].HasChildren)
            {
                sections++;
                continue;
            }
            if (!hasSchedule[i]) continue;
            if (start is null || t.Start < start) start = t.Start;
            if (finish is null || t.Finish > finish) finish = t.Finish;
            if (t.IsMilestone) milestones++;
            else taskCount++;
            if (t.Status == WorkStatus.Completed || t.Progress >= 100) completed++;
            else if (t.Status == WorkStatus.InProgress || t.Progress > 0) inProgress++;
            if (rows[i].IsOverdue) overdue++;
            if (rows[i].IsCritical) critical++;
            var w = t.IsMilestone ? 0 : Math.Max(1, rows[i].Duration);
            weighted += t.Progress * w;
            plannedWeighted += rows[i].PlannedProgress * w;
            weightSum += w;
        }
        return new ProjectStatistics
        {
            Start = start,
            Finish = finish,
            TaskCount = taskCount,
            MilestoneCount = milestones,
            SectionCount = sections,
            CompletedCount = completed,
            InProgressCount = inProgress,
            OverdueCount = overdue,
            CriticalCount = critical,
            IssueCount = issueCount,
            PercentComplete = weightSum > 0 ? Math.Round(weighted / weightSum, 1) : 0,
            PlannedPercentComplete = weightSum > 0 ? Math.Round(plannedWeighted / weightSum, 1) : 0,
            Duration = start is not null && finish is not null ? cal.Duration(start.Value, finish.Value) : 0,
            CalendarDays = start is not null && finish is not null ? finish.Value.DayNumber - start.Value.DayNumber + 1 : 0,
        };
    }
}
