using GanttStudio.Core.Analysis;
using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;
using static GanttStudio.Tests.SheetFactory;

namespace GanttStudio.Tests.Core;

public class SchedulingTests
{
    private static readonly WorkCalendar Cal = new();

    private static Sheet TwoTasks(out TaskItem a, out TaskItem b)
    {
        var s = new Sheet();
        a = T("A", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        b = T("B", 0, TaskKind.Task, D.Of(2026, 3, 9), D.Of(2026, 3, 13));
        s.Tasks.Add(a);
        s.Tasks.Add(b);
        return s;
    }

    [Fact]
    public void Section_rolls_up_dates_and_weighted_progress()
    {
        var s = new Sheet();
        s.Tasks.Add(T("S", 0, TaskKind.Section));
        s.Tasks.Add(T("a", 1, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6)));   // 5d at 100%
        s.Tasks.Add(T("b", 1, TaskKind.Task, D.Of(2026, 3, 9), D.Of(2026, 3, 23)));  // 11d at 0%
        s.Tasks[1].Progress = 100;
        var hasSchedule = ScheduleEngine.RollUp(s, Cal);
        Assert.All(hasSchedule, Assert.True);
        Assert.Equal(D.Of(2026, 3, 2), s.Tasks[0].Start);
        Assert.Equal(D.Of(2026, 3, 23), s.Tasks[0].Finish);
        Assert.Equal(Math.Round(100.0 * 5 / 16, 1), s.Tasks[0].Progress);
    }

    [Fact]
    public void Nested_sections_roll_up_through_levels()
    {
        var s = new Sheet();
        s.Tasks.Add(T("S", 0, TaskKind.Section));
        s.Tasks.Add(T("S1", 1, TaskKind.Section));
        s.Tasks.Add(T("a", 2, TaskKind.Task, D.Of(2026, 4, 1), D.Of(2026, 4, 3)));
        s.Tasks.Add(T("m", 1, TaskKind.Milestone, D.Of(2026, 4, 10)));
        ScheduleEngine.RollUp(s, Cal);
        Assert.Equal(D.Of(2026, 4, 1), s.Tasks[0].Start);
        Assert.Equal(D.Of(2026, 4, 10), s.Tasks[0].Finish);
    }

    [Fact]
    public void Manual_section_dates_are_kept()
    {
        var s = new Sheet();
        var sec = T("S", 0, TaskKind.Section, D.Of(2026, 1, 1), D.Of(2026, 12, 31));
        sec.ManualDates = true;
        s.Tasks.Add(sec);
        s.Tasks.Add(T("a", 1, TaskKind.Task, D.Of(2026, 4, 1), D.Of(2026, 4, 3)));
        ScheduleEngine.RollUp(s, Cal);
        Assert.Equal(D.Of(2026, 1, 1), sec.Start);
        Assert.Equal(D.Of(2026, 12, 31), sec.Finish);
    }

    [Fact]
    public void Empty_section_has_no_schedule()
    {
        var s = new Sheet();
        s.Tasks.Add(T("S", 0, TaskKind.Section));
        var hs = ScheduleEngine.RollUp(s, Cal);
        Assert.False(hs[0]);
    }

    [Theory]
    // FS: B may start the next working day after A finishes (Fri 6 -> Mon 9)
    [InlineData(DependencyType.FinishToStart, 0, 2026, 3, 9)]
    [InlineData(DependencyType.FinishToStart, 2, 2026, 3, 11)]
    [InlineData(DependencyType.StartToStart, 0, 2026, 3, 2)]
    [InlineData(DependencyType.StartToStart, 3, 2026, 3, 5)]
    [InlineData(DependencyType.FinishToFinish, 0, 2026, 3, 6)]
    [InlineData(DependencyType.StartToFinish, 0, 2026, 2, 27)]
    public void Earliest_anchor_for_each_type(DependencyType type, int lag, int y, int m, int d)
    {
        TwoTasks(out var a, out var b);
        Assert.Equal(D.Of(y, m, d), DependencyRules.EarliestAnchor(a, b, type, lag, Cal));
    }

    [Fact]
    public void Milestones_are_instantaneous()
    {
        var task = T("t", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        var ms = T("m", 0, TaskKind.Milestone, D.Of(2026, 3, 6));
        // milestone may sit on the finish day of its predecessor
        Assert.Equal(D.Of(2026, 3, 6), DependencyRules.EarliestAnchor(task, ms, DependencyType.FinishToStart, 0, Cal));
        // a task may start on the day of its predecessor milestone
        var next = T("n", 0, TaskKind.Task, D.Of(2026, 3, 6), D.Of(2026, 3, 9));
        Assert.Equal(D.Of(2026, 3, 6), DependencyRules.EarliestAnchor(ms, next, DependencyType.FinishToStart, 0, Cal));
    }

    [Fact]
    public void Violation_is_detected_and_reported()
    {
        var s = TwoTasks(out var a, out var b);
        b.Start = D.Of(2026, 3, 5);
        var dep = new Dependency { PredecessorId = a.Id, SuccessorId = b.Id };
        s.Dependencies.Add(dep);
        Assert.True(DependencyRules.IsViolated(a, b, dep, Cal));
        var project = new Project { AutoScheduleSuccessors = false, Sheets = [s] };
        var analysis = SheetAnalyzer.Analyze(project, s, D.Of(2026, 3, 1));
        Assert.Contains(dep.Id, analysis.ViolatedDependencies);
        Assert.Contains(analysis.Issues, i => i.Kind == IssueKind.DependencyViolated && i.TaskId == b.Id);
    }

    [Fact]
    public void Auto_schedule_pushes_successors_keeping_duration()
    {
        var s = TwoTasks(out var a, out var b);
        s.Dependencies.Add(new Dependency { PredecessorId = a.Id, SuccessorId = b.Id });
        a.Finish = D.Of(2026, 3, 10); // A now runs into week 2
        var moved = ScheduleEngine.EnforceDependencies(s, Cal);
        Assert.Contains(b.Id, moved);
        Assert.Equal(D.Of(2026, 3, 11), b.Start);
        Assert.Equal(5, Cal.Duration(b.Start, b.Finish));
    }

    [Fact]
    public void Auto_schedule_never_pulls_earlier()
    {
        var s = TwoTasks(out var a, out var b);
        b.Start = D.Of(2026, 3, 16);
        b.Finish = D.Of(2026, 3, 20);
        s.Dependencies.Add(new Dependency { PredecessorId = a.Id, SuccessorId = b.Id });
        var moved = ScheduleEngine.EnforceDependencies(s, Cal);
        Assert.Empty(moved);
        Assert.Equal(D.Of(2026, 3, 16), b.Start);
    }

    [Fact]
    public void Auto_schedule_propagates_through_chains_and_sections()
    {
        var s = new Sheet();
        var a = T("a", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        var sec = T("S", 0, TaskKind.Section);
        var c1 = T("c1", 1, TaskKind.Task, D.Of(2026, 3, 4), D.Of(2026, 3, 5));
        var c2 = T("c2", 1, TaskKind.Task, D.Of(2026, 3, 6), D.Of(2026, 3, 9));
        s.Tasks.AddRange([a, sec, c1, c2]);
        s.Dependencies.Add(new Dependency { PredecessorId = a.Id, SuccessorId = sec.Id });
        ScheduleEngine.EnforceDependencies(s, Cal);
        Assert.True(sec.Start >= D.Of(2026, 3, 9));
        Assert.True(c1.Start >= D.Of(2026, 3, 9));
        Assert.True(c2.Start > c1.Start); // relative order preserved
    }

    [Fact]
    public void Direct_cycle_is_rejected()
    {
        var s = TwoTasks(out var a, out var b);
        s.Dependencies.Add(new Dependency { PredecessorId = a.Id, SuccessorId = b.Id });
        Assert.NotNull(DependencyRules.ValidateNewLink(s, b.Id, a.Id));
        Assert.True(DependencyGraph.WouldCreateCycle(s, b.Id, a.Id));
    }

    [Fact]
    public void Indirect_cycle_is_rejected()
    {
        var s = Outline("A:0", "B:0", "C:0");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "A"), SuccessorId = Id(s, "B") });
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "B"), SuccessorId = Id(s, "C") });
        Assert.True(DependencyGraph.WouldCreateCycle(s, Id(s, "C"), Id(s, "A")));
        Assert.False(DependencyGraph.WouldCreateCycle(s, Id(s, "A"), Id(s, "C")));
    }

    [Fact]
    public void Cycle_through_section_hierarchy_is_rejected()
    {
        var s = Outline("A:0", "a1:1", "B:0", "b1:1");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "A"), SuccessorId = Id(s, "B") });
        Assert.True(DependencyGraph.WouldCreateCycle(s, Id(s, "b1"), Id(s, "a1")));
    }

    [Fact]
    public void Sibling_sections_do_not_false_positive()
    {
        var s = Outline("P:0", "A:1", "B:1", "C:1");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "A"), SuccessorId = Id(s, "B") });
        Assert.Null(DependencyRules.ValidateNewLink(s, Id(s, "A"), Id(s, "C")));
        Assert.Null(DependencyRules.ValidateNewLink(s, Id(s, "B"), Id(s, "C")));
    }

    [Fact]
    public void Linking_section_to_own_child_or_itself_is_rejected()
    {
        var s = Outline("A:0", "a1:1");
        Assert.NotNull(DependencyRules.ValidateNewLink(s, Id(s, "A"), Id(s, "a1")));
        Assert.NotNull(DependencyRules.ValidateNewLink(s, Id(s, "a1"), Id(s, "a1")));
    }

    [Fact]
    public void Critical_path_marks_longest_chain()
    {
        var s = new Sheet();
        var a = T("a", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        var b = T("b", 0, TaskKind.Task, D.Of(2026, 3, 9), D.Of(2026, 3, 13));
        var side = T("side", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 3));
        s.Tasks.AddRange([a, b, side]);
        s.Dependencies.Add(new Dependency { PredecessorId = a.Id, SuccessorId = b.Id });
        var hs = ScheduleEngine.RollUp(s, Cal);
        var r = CriticalPath.Compute(s, Cal, hs);
        Assert.Contains(a.Id, r.Critical);
        Assert.Contains(b.Id, r.Critical);
        Assert.DoesNotContain(side.Id, r.Critical);
        Assert.Equal(8, r.TotalFloat[side.Id]); // finishes Tue 3, could finish Fri 13
        Assert.Equal(0, r.TotalFloat[a.Id]);
    }

    [Fact]
    public void Critical_section_when_child_is_critical()
    {
        var s = new Sheet();
        s.Tasks.Add(T("S", 0, TaskKind.Section));
        s.Tasks.Add(T("a", 1, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6)));
        var hs = ScheduleEngine.RollUp(s, Cal);
        var r = CriticalPath.Compute(s, Cal, hs);
        Assert.Contains(s.Tasks[0].Id, r.Critical);
    }

    [Fact]
    public void Task_editor_keeps_duration_when_start_moves()
    {
        var t = T("t", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        TaskEditor.SetStart(t, D.Of(2026, 3, 4), Cal, StartEditBehavior.KeepDuration);
        Assert.Equal(D.Of(2026, 3, 10), t.Finish);
        TaskEditor.SetStart(t, D.Of(2026, 3, 9), Cal, StartEditBehavior.KeepFinish);
        Assert.Equal(D.Of(2026, 3, 10), t.Finish);
        Assert.Throws<ScheduleEditException>(() => TaskEditor.SetStart(t, D.Of(2026, 3, 20), Cal, StartEditBehavior.KeepFinish));
    }

    [Fact]
    public void Task_editor_validates_finish_and_duration()
    {
        var t = T("t", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        Assert.Throws<ScheduleEditException>(() => TaskEditor.SetFinish(t, D.Of(2026, 3, 1)));
        TaskEditor.SetDuration(t, 10, Cal, DurationEditBehavior.AdjustFinish);
        Assert.Equal(D.Of(2026, 3, 13), t.Finish);
        TaskEditor.SetDuration(t, 5, Cal, DurationEditBehavior.AdjustStart);
        Assert.Equal(D.Of(2026, 3, 9), t.Start);
        Assert.Throws<ScheduleEditException>(() => TaskEditor.SetDuration(t, 0, Cal, DurationEditBehavior.AdjustFinish));
    }

    [Fact]
    public void Progress_and_status_stay_in_sync()
    {
        var t = T("t");
        TaskEditor.SetProgress(t, 40);
        Assert.Equal(WorkStatus.InProgress, t.Status);
        TaskEditor.SetProgress(t, 100);
        Assert.Equal(WorkStatus.Completed, t.Status);
        TaskEditor.SetStatus(t, WorkStatus.NotStarted);
        Assert.Equal(0, t.Progress);
        TaskEditor.SetStatus(t, WorkStatus.OnHold);
        TaskEditor.SetProgress(t, 20);
        Assert.Equal(WorkStatus.OnHold, t.Status);
    }

    [Fact]
    public void Predecessor_text_round_trips()
    {
        var s = Outline("A:0", "a1:1", "a2:1", "B:0");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "a1"), SuccessorId = Id(s, "B") });
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "a2"), SuccessorId = Id(s, "B"), Type = DependencyType.StartToStart, Lag = 2 });
        var map = GanttStudio.Core.Outline.WbsNumbering.ComputeMap(s.Tasks);
        var text = PredecessorText.Format(s, Id(s, "B"), map);
        Assert.Equal("1.1, 1.2SS+2d", text);
        var reverse = map.ToDictionary(kv => kv.Value, kv => kv.Key);
        Assert.True(PredecessorText.TryParse("1.1, 1.2SS+2d", reverse, out var entries, out _));
        Assert.Equal(2, entries.Count);
        Assert.Equal(DependencyType.StartToStart, entries[1].Type);
        Assert.Equal(2, entries[1].Lag);
        Assert.True(PredecessorText.TryParse("1.1ff-3", reverse, out entries, out _));
        Assert.Equal(-3, entries[0].Lag);
        Assert.False(PredecessorText.TryParse("9.9", reverse, out _, out var error));
        Assert.Contains("9.9", error);
        Assert.False(PredecessorText.TryParse("1.1, 1.1", reverse, out _, out _));
    }

    [Fact]
    public void Analyzer_flags_overdue_and_resource_conflicts()
    {
        var s = new Sheet();
        s.Tasks.Add(T("S", 0, TaskKind.Section));
        var late = T("late", 1, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        late.AssignedTo = "Sam";
        var overlap = T("overlap", 1, TaskKind.Task, D.Of(2026, 3, 4), D.Of(2026, 3, 10));
        overlap.AssignedTo = "sam, Alex";
        s.Tasks.AddRange([late, overlap]);
        var project = new Project { Sheets = [s] };
        var a = SheetAnalyzer.Analyze(project, s, D.Of(2026, 3, 9));
        Assert.True(a.Get(late.Id)!.IsOverdue);
        Assert.True(a.Get(s.Tasks[0].Id)!.IsOverdue);
        Assert.False(a.Get(overlap.Id)!.IsOverdue);
        Assert.Contains(a.Issues, i => i.Kind == IssueKind.ResourceOverallocated && i.TaskId == overlap.Id);
        Assert.Equal(2, a.Statistics.TaskCount);
        Assert.Equal(1, a.Statistics.OverdueCount);
    }

    [Fact]
    public void Planned_progress_uses_baseline()
    {
        var t = T("t", 0, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 13));
        t.BaselineStart = D.Of(2026, 3, 2);
        t.BaselineFinish = D.Of(2026, 3, 6);
        Assert.Equal(60, SheetAnalyzer.PlannedProgress(t, D.Of(2026, 3, 4), Cal));
        Assert.Equal(100, SheetAnalyzer.PlannedProgress(t, D.Of(2026, 3, 9), Cal));
        Assert.Equal(0, SheetAnalyzer.PlannedProgress(t, D.Of(2026, 3, 1), Cal));
    }

    [Fact]
    public void Section_status_derives_from_children()
    {
        var s = new Sheet();
        s.Tasks.Add(T("S", 0, TaskKind.Section));
        var a = T("a", 1); a.Status = WorkStatus.Completed; a.Progress = 100;
        var b = T("b", 1);
        s.Tasks.AddRange([a, b]);
        var analysis = SheetAnalyzer.Analyze(new Project { Sheets = [s] }, s, D.Mon);
        Assert.Equal(WorkStatus.InProgress, analysis.Get(s.Tasks[0].Id)!.EffectiveStatus);
        b.Status = WorkStatus.Completed;
        analysis = SheetAnalyzer.Analyze(new Project { Sheets = [s] }, s, D.Mon);
        Assert.Equal(WorkStatus.Completed, analysis.Get(s.Tasks[0].Id)!.EffectiveStatus);
    }

    [Fact]
    public void Indenting_a_successor_under_its_predecessor_drops_the_impossible_link()
    {
        var s = Outline("A:0", "B:0");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "A"), SuccessorId = Id(s, "B") });
        GanttStudio.Core.Outline.OutlineOperations.Indent(s, [Id(s, "B")]);
        GanttStudio.Core.Outline.OutlineOperations.Normalize(s);
        Assert.Empty(s.Dependencies);
    }

    [Fact]
    public void Contradictory_links_do_not_push_dates_forever()
    {
        // b1 -> a1 together with A -> B is circular through the hierarchy (possible after moving rows).
        var s = new Sheet();
        var a = T("A", 0, TaskKind.Section);
        var a1 = T("a1", 1, TaskKind.Task, D.Of(2026, 3, 2), D.Of(2026, 3, 6));
        var b = T("B", 0, TaskKind.Section);
        var b1 = T("b1", 1, TaskKind.Task, D.Of(2026, 3, 9), D.Of(2026, 3, 13));
        s.Tasks.AddRange([a, a1, b, b1]);
        s.Dependencies.Add(new Dependency { PredecessorId = a.Id, SuccessorId = b.Id });
        s.Dependencies.Add(new Dependency { PredecessorId = b1.Id, SuccessorId = a1.Id });
        var moved = ScheduleEngine.EnforceDependencies(s, Cal);
        Assert.Empty(moved);
        Assert.Equal(D.Of(2026, 3, 2), a1.Start);
        Assert.Equal(D.Of(2026, 3, 9), b1.Start);
    }
}
