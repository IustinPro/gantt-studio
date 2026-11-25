using GanttStudio.Core;
using GanttStudio.Core.Documents;
using GanttStudio.Core.Model;
using GanttStudio.Core.Search;
using GanttStudio.Core.Templates;

namespace GanttStudio.Tests.Core;

public class DocumentTests
{
    private static ProjectDocument NewDoc(out FixedClock clock)
    {
        clock = new FixedClock(D.Mon);
        var p = ProjectTemplates.Create(ProjectTemplateKind.Production, "Test", D.Mon);
        return new ProjectDocument(p, null, clock);
    }

    [Fact]
    public void Execute_undo_redo_round_trip()
    {
        var doc = NewDoc(out _);
        var original = doc.Project.Sheets[0].Tasks[1].Name;
        doc.Execute("Rename", p => p.Sheets[0].Tasks[1].Name = "Renamed");
        Assert.True(doc.IsDirty);
        Assert.Equal("Renamed", doc.Project.Sheets[0].Tasks[1].Name);
        Assert.True(doc.Undo());
        Assert.Equal(original, doc.Project.Sheets[0].Tasks[1].Name);
        Assert.False(doc.IsDirty);
        Assert.True(doc.Redo());
        Assert.Equal("Renamed", doc.Project.Sheets[0].Tasks[1].Name);
        Assert.True(doc.IsDirty);
        Assert.False(doc.Redo());
    }

    [Fact]
    public void Saved_state_tracks_through_undo()
    {
        var doc = NewDoc(out _);
        doc.Execute("A", p => p.Name = "A");
        doc.MarkSaved("/tmp/x.gantt");
        Assert.False(doc.IsDirty);
        doc.Execute("B", p => p.Name = "B");
        Assert.True(doc.IsDirty);
        doc.Undo();
        Assert.False(doc.IsDirty);
        doc.Undo();
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void New_edit_clears_redo()
    {
        var doc = NewDoc(out _);
        doc.Execute("A", p => p.Name = "A");
        doc.Undo();
        Assert.True(doc.History.CanRedo);
        doc.Execute("B", p => p.Name = "B");
        Assert.False(doc.History.CanRedo);
    }

    [Fact]
    public void Coalescing_merges_rapid_edits()
    {
        var doc = NewDoc(out _);
        var before = doc.Project.Sheets[0].Tasks[1].Progress;
        for (var i = 1; i <= 10; i++)
        {
            var v = i * 5;
            doc.Execute("Progress", p => p.Sheets[0].Tasks[1].Progress = v, coalesceKey: "progress");
        }
        Assert.Equal(1, doc.History.UndoCount);
        doc.Undo();
        Assert.Equal(before, doc.Project.Sheets[0].Tasks[1].Progress);
    }

    [Fact]
    public void Failed_mutation_restores_state()
    {
        var doc = NewDoc(out _);
        var count = doc.Project.Sheets[0].Tasks.Count;
        Assert.Throws<InvalidOperationException>(() => doc.Execute("Bad", p =>
        {
            p.Sheets[0].Tasks.Clear();
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal(count, doc.Project.Sheets[0].Tasks.Count);
        Assert.False(doc.History.CanUndo);
    }

    [Fact]
    public void Execute_recalculates_rollups()
    {
        var doc = NewDoc(out _);
        var sheet = doc.Project.Sheets[0];
        var lastChild = sheet.Tasks[4]; // Quality inspection
        doc.Execute("Move", p =>
        {
            var t = p.Sheets[0].Tasks[4];
            t.Finish = t.Finish.AddDays(30);
        });
        Assert.Equal(doc.Project.Sheets[0].Tasks[4].Finish, doc.Project.Sheets[0].Tasks[0].Finish);
        Assert.NotSame(lastChild, null);
    }

    [Fact]
    public void Undo_capacity_is_bounded()
    {
        var doc = NewDoc(out _);
        doc.History.Capacity = 5;
        for (var i = 0; i < 20; i++)
        {
            var n = i;
            doc.Execute("edit", p => p.Name = n.ToString());
        }
        Assert.Equal(5, doc.History.UndoCount);
    }

    [Fact]
    public void View_changes_are_not_undoable_and_not_dirty()
    {
        var doc = NewDoc(out _);
        doc.ApplyViewChange(p => p.Sheets[0].Chart.PixelsPerDay = 30);
        Assert.False(doc.IsDirty);
        Assert.True(doc.HasUnsavedViewChanges);
        Assert.False(doc.History.CanUndo);
    }

    [Fact]
    public void Analysis_is_cached_per_version()
    {
        var doc = NewDoc(out _);
        var a1 = doc.GetAnalysis(doc.Project.Sheets[0]);
        Assert.Same(a1, doc.GetAnalysis(doc.Project.Sheets[0]));
        doc.Execute("x", p => p.Name = "x");
        Assert.NotSame(a1, doc.GetAnalysis(doc.Project.Sheets[0]));
    }

    [Fact]
    public void Templates_produce_valid_schedules()
    {
        foreach (var info in ProjectTemplates.All)
        {
            var p = ProjectTemplates.Create(info.Kind, info.Name, D.Mon);
            var doc = new ProjectDocument(p, null, new FixedClock(D.Mon));
            var a = doc.GetAnalysis(p.Sheets[0]);
            Assert.Empty(a.ViolatedDependencies);
        }
        var sample = ProjectTemplates.CreateSample(new DateOnly(2026, 11, 24));
        Assert.Equal(2, sample.Sheets.Count);
        Assert.Contains(sample.Sheets[0].Tasks, t => t.Progress == 100);
        Assert.Contains(sample.Sheets[0].Tasks, t => t.Progress == 0);
    }

    [Fact]
    public void Find_and_replace()
    {
        var p = ProjectTemplates.Create(ProjectTemplateKind.Production, "x", D.Mon);
        var matches = FindReplace.Find(p.Sheets, "inspection", new FindOptions());
        Assert.Equal(2, matches.Count);
        var count = FindReplace.Replace(p.Sheets, "inspection", "check", new FindOptions());
        Assert.Equal(2, count);
        Assert.Contains(p.Sheets[0].Tasks, t => t.Name == "Quality check");
        Assert.Empty(FindReplace.Find(p.Sheets, "Inspection", new FindOptions { MatchCase = true }));
        Assert.Single(FindReplace.Find(p.Sheets, "Final", new FindOptions { WholeWord = true }));
    }

    [Fact]
    public void Filter_includes_ancestors()
    {
        var p = ProjectTemplates.Create(ProjectTemplateKind.Production, "x", D.Mon);
        var sheet = p.Sheets[0];
        var analysis = GanttStudio.Core.Analysis.SheetAnalyzer.Analyze(p, sheet, D.Mon);
        var visible = new TaskFilter { Text = "packaging" }.VisibleIds(sheet, analysis)!;
        Assert.Equal(2, visible.Count); // Packaging + Finalisation
        Assert.Null(TaskFilter.None.VisibleIds(sheet, analysis));
    }

    [Fact]
    public void Colour_parsing_and_contrast()
    {
        Assert.Equal(new RgbColor(0x5B, 0x8D, 0xB8), RgbColor.FromHex("#5B8DB8"));
        Assert.Equal(new RgbColor(0x11, 0x22, 0x33, 0x80), RgbColor.FromHex("#80112233"));
        Assert.Equal(new RgbColor(0xAA, 0xBB, 0xCC), RgbColor.FromHex("abc"));
        Assert.False(RgbColor.TryParse("#12345", out _));
        Assert.Equal("#5B8DB8", RgbColor.FromHex("#5b8db8").ToHex());
        Assert.Equal(RgbColor.White, RgbColor.Black.ContrastingText(RgbColor.Black, RgbColor.White));
    }

    [Fact]
    public void Undo_depth_shrinks_for_very_large_plans()
    {
        var small = new Project();
        small.Sheets.Add(new Sheet());
        for (var i = 0; i < 50; i++) small.Sheets[0].Tasks.Add(new TaskItem { Name = $"T{i}" });
        Assert.Equal(150, ProjectDocument.UndoCapacityFor(small));

        var large = new Project();
        large.Sheets.Add(new Sheet());
        for (var i = 0; i < 3000; i++) large.Sheets[0].Tasks.Add(new TaskItem { Name = $"T{i}" });
        Assert.Equal(50, ProjectDocument.UndoCapacityFor(large));

        var doc = new ProjectDocument(large);
        for (var i = 0; i < 80; i++) doc.Execute($"Edit {i}", p => p.Sheets[0].Tasks[0].Name = $"Name {i}");
        Assert.Equal(50, doc.History.UndoCount);
    }
}
