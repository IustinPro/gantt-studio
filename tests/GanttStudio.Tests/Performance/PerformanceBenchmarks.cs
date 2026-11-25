using System.Diagnostics;
using GanttStudio.Core;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Documents;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;
using GanttStudio.Core.Themes;
using GanttStudio.Data;
using GanttStudio.Rendering;
using GanttStudio.Tests.ViewModels;
using SkiaSharp;
using Xunit.Abstractions;

namespace GanttStudio.Tests.Performance;

/// <summary>
/// Measures the editing pipeline on generated projects of increasing size and prints the
/// timings (run with <c>--logger "console;verbosity=detailed"</c> to see them). The limits
/// asserted here are deliberately generous so that slow CI machines don't fail the build;
/// they exist to catch order-of-magnitude regressions, not to make performance claims.
/// </summary>
public sealed class PerformanceBenchmarks(ITestOutputHelper output)
{
    private static readonly DateOnly Origin = new(2026, 3, 2);

    /// <summary>
    /// A realistic plan: sections of ~19 rows with a subsection every few sections, a milestone
    /// per section, finish-to-start chains and dates spread over roughly two years.
    /// </summary>
    internal static Project Generate(int taskCount, int seed = 7)
    {
        var rnd = new Random(seed);
        var project = new Project { Name = $"Benchmark {taskCount}" };
        var sheet = new Sheet { Name = "Plan" };
        project.Sheets.Add(sheet);
        var sectionIndex = 0;
        while (sheet.Tasks.Count < taskCount)
        {
            var sectionStart = Origin.AddDays(sectionIndex * 9 % 600);
            sheet.Tasks.Add(new TaskItem { Name = $"Phase {sectionIndex + 1}", Kind = TaskKind.Section, Level = 0, Start = sectionStart, Finish = sectionStart });
            TaskItem? previous = null;
            for (var i = 0; i < 18 && sheet.Tasks.Count < taskCount; i++)
            {
                var level = 1;
                if (sectionIndex % 3 == 0 && i == 6)
                {
                    sheet.Tasks.Add(new TaskItem { Name = "Detail", Kind = TaskKind.Section, Level = 1, Start = sectionStart, Finish = sectionStart });
                    previous = null;
                    continue;
                }
                if (sectionIndex % 3 == 0 && i is > 6 and < 12) level = 2;
                var start = sectionStart.AddDays(i * 3 + rnd.Next(0, 3));
                var kind = i == 17 ? TaskKind.Milestone : TaskKind.Task;
                var task = new TaskItem
                {
                    Name = kind == TaskKind.Milestone ? $"Phase {sectionIndex + 1} complete" : $"Task {sectionIndex + 1}.{i + 1}",
                    Kind = kind,
                    Level = level,
                    Start = start,
                    Finish = kind == TaskKind.Milestone ? start : start.AddDays(rnd.Next(1, 12)),
                    Progress = rnd.Next(0, 5) * 25,
                    AssignedTo = rnd.Next(0, 4) switch { 0 => "Line A", 1 => "Line B", 2 => "QA", _ => "" },
                };
                sheet.Tasks.Add(task);
                if (previous is not null && rnd.Next(0, 3) > 0)
                    sheet.Dependencies.Add(new Dependency { PredecessorId = previous.Id, SuccessorId = task.Id });
                previous = task;
            }
            sectionIndex++;
        }
        ScheduleEngine.RecalculateAll(project);
        return project;
    }

    private static double Time(Action action, int repeat = 1)
    {
        action(); // warm up (JIT, caches)
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < repeat; i++) action();
        return sw.Elapsed.TotalMilliseconds / repeat;
    }

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(1000)]
    [InlineData(2000)]
    public void Core_pipeline_scales(int count)
    {
        var project = Generate(count);
        var sheet = project.Sheets[0];
        var today = Origin.AddDays(60);
        var doc = new ProjectDocument(project, null, new FixedClock(today));

        var analyse = Time(() => SheetAnalyzer.Analyze(doc.Project, doc.Project.Sheets[0], today), 5);
        var analysis = SheetAnalyzer.Analyze(doc.Project, doc.Project.Sheets[0], today);
        var style = ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio, ChartSurface.Light);
        var build = Time(() => ChartModelBuilder.Build(doc.Project, doc.Project.Sheets[0], analysis, style, new ChartBuildOptions { Today = today }), 5);
        var model = ChartModelBuilder.Build(doc.Project, doc.Project.Sheets[0], analysis, style, new ChartBuildOptions { Today = today });

        var target = doc.Project.Sheets[0].Tasks.First(t => t.Kind == TaskKind.Task && t.Level == 1).Id;
        var shift = 0;
        var edit = Time(() => doc.Execute("Move", p => p.Sheets[0].Find(target)!.Start = Origin.AddDays(++shift % 5)), 5);

        using var surface = SKSurface.Create(new SKImageInfo(1600, 900));
        var renderer = new GanttRenderer();
        var scale = new TimelineScale(Origin.AddDays(-7), 16);
        var vp = new ChartViewport(0, 0, 1600, 900);
        var render = Time(() => renderer.Render(surface.Canvas, model, scale, vp), 10);
        var scrolled = new ChartViewport(0, Math.Max(0, model.Rows.Count * style.RowHeight - 900), 1600, 900);
        var renderBottom = Time(() => renderer.Render(surface.Canvas, model, scale, scrolled), 10);

        var path = Path.Combine(Path.GetTempPath(), $"gs-bench-{Guid.NewGuid():N}.gantt");
        try
        {
            var save = Time(() => ProjectFileStore.Save(doc.Project, path), 3);
            var load = Time(() => ProjectFileStore.Load(path), 3);
            output.WriteLine($"{count,5} rows | analyse {analyse,6:F1} ms | chart model {build,6:F1} ms | edit (snapshot + reschedule) {edit,6:F1} ms | " +
                             $"render top {render,6:F1} ms | render bottom {renderBottom,6:F1} ms | save {save,6:F1} ms | load {load,6:F1} ms | file {new FileInfo(path).Length / 1024} KB");
            Assert.True(edit < 1000 && render < 1000 && save < 5000 && load < 5000, "An operation took more than a second; something has regressed badly.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(1000)]
    [InlineData(2000)]
    public void Editor_view_model_scales(int count)
    {
        using var app = new TestApp();
        var path = app.PathFor($"bench-{count}.gantt");
        ProjectFileStore.Save(Generate(count), path);

        var sw = Stopwatch.StartNew();
        app.Main.OpenPath(path);
        var open = sw.Elapsed.TotalMilliseconds;
        var sheet = app.Main.Workspace!.ActiveSheet!;
        var row = sheet.Rows.First(r => !r.IsSection && !r.IsMilestone);
        sheet.Select(row.Id);

        var drag = Time(() => sheet.MoveBars(row.Id, 1), 5);
        var rename = Time(() => sheet.RenameFromChart(row.Id, "Renamed " + Guid.NewGuid().ToString("N")[..4]), 5);
        var zoom = Time(() => sheet.ZoomIn(), 5);
        var select = Time(() => sheet.Select(sheet.Rows[sheet.Rows.Count / 2].Id), 5);
        var undo = Time(() =>
        {
            app.Main.UndoCommand.Execute(null);
            app.Main.RedoCommand.Execute(null);
        }, 5);
        var add = Time(() => sheet.AddTask(), 3);

        output.WriteLine($"{count,5} rows | open {open,6:F1} ms | drag bar {drag,6:F1} ms | rename {rename,6:F1} ms | zoom step {zoom,6:F1} ms | " +
                         $"select {select,6:F1} ms | undo+redo {undo,6:F1} ms | add task {add,6:F1} ms");
        Assert.True(drag < 2000 && zoom < 2000 && undo < 4000, "An editor operation took more than two seconds; something has regressed badly.");
    }
}
