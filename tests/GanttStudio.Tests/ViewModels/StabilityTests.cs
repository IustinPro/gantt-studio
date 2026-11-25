using System.Text.Json;
using GanttStudio.Core.Model;
using GanttStudio.Data;
using GanttStudio.ViewModels.Dialogs;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.Tests.ViewModels;

/// <summary>A runner that holds work until <see cref="RunPending"/> is called, to simulate slow disks.</summary>
internal sealed class DeferredRunner : IBackgroundRunner
{
    private readonly Queue<Action> _pending = new();

    public int PendingCount => _pending.Count;

    public Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>();
        _pending.Enqueue(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public Task Run(Action work) => Run(() => { work(); return true; });

    public void RunPending()
    {
        while (_pending.Count > 0) _pending.Dequeue()();
    }
}

public sealed class StabilityTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private SheetViewModel NewProject(string name = "Stability")
    {
        _app.Dialogs.OnDialog = vm =>
        {
            if (vm is not NewProjectViewModel np) return false;
            np.Name = name;
            np.Accept();
            return np.Accepted;
        };
        _app.Main.NewProjectCommand.Execute(null);
        return _app.Main.Workspace!.ActiveSheet!;
    }

    /// <summary>The project's content as text, ignoring the modification time.</summary>
    private string State()
    {
        var p = _app.Main.Workspace!.Document.Project.Clone();
        p.ModifiedUtc = default;
        return JsonSerializer.Serialize(p, JsonDefaults.Options);
    }

    private SheetViewModel BuildSmallPlan()
    {
        var sheet = NewProject();
        sheet.AddSection();
        sheet.PrimaryRow!.Name = "Production";
        sheet.AddTask();
        sheet.PrimaryRow!.Name = "Moulds";
        sheet.AddTask();
        sheet.PrimaryRow!.Name = "Materials";
        sheet.AddTask();
        sheet.PrimaryRow!.Name = "Manufacturing";
        return sheet;
    }

    private static Guid IdOf(SheetViewModel sheet, string name) => sheet.Rows.First(r => r.Name == name).Id;

    // ------------------------------------------------------------------ undo / redo

    public static TheoryData<string> Edits() =>
    [
        "add task", "add section", "add milestone", "quick add with duration", "quick add milestone",
        "rename", "set start", "set finish", "set duration", "set progress",
        "move bar", "resize bar", "indent", "outdent", "move up", "move down", "drag rows",
        "delete", "duplicate", "paste", "link", "unlink", "colour", "theme", "show grid lines",
        "add sheet", "rename sheet", "duplicate sheet", "delete sheet",
    ];

    /// <summary>Every user action is exactly one undo step, undo restores the previous state exactly, and redo reapplies it.</summary>
    [Theory]
    [MemberData(nameof(Edits))]
    public void Each_action_is_one_undo_step_that_restores_the_exact_state(string edit)
    {
        var sheet = BuildSmallPlan();
        var ws = _app.Main.Workspace!;
        var history = ws.Document.History;
        var moulds = IdOf(sheet, "Moulds");
        var materials = IdOf(sheet, "Materials");
        sheet.Select(moulds);
        _app.Dialogs.ConfirmResult = true;
        _app.Dialogs.PromptAnswers.Clear();

        // a few edits need setup that is itself undoable; do it before taking the "before" state
        if (edit == "unlink")
        {
            sheet.SelectMany([moulds, materials]);
            sheet.LinkTasks();
        }
        if (edit == "paste")
        {
            sheet.Select(moulds);
            sheet.Copy();
        }
        if (edit == "outdent")
        {
            sheet.Select(materials);
            sheet.Indent();
        }
        if (edit is "drag rows" or "move up") sheet.Select(materials);

        // Move time on so the edit under test can't merge with the setup edits (typing merges within 2.5 s).
        _app.Clock.Offset += TimeSpan.FromMinutes(1);
        var before = State();
        var undoCount = history.UndoCount;

        switch (edit)
        {
            case "add task": sheet.AddTask(); break;
            case "add section": sheet.AddSection(); break;
            case "add milestone": sheet.AddMilestone(); break;
            case "quick add with duration": sheet.QuickAdd("Inspection, 3d"); break;
            case "quick add milestone": sheet.QuickAdd("Signed off, 0"); break;
            case "rename": sheet.PrimaryRow!.Name = "Tooling"; break;
            case "set start": sheet.PrimaryRow!.StartText = "10/03/2026"; break;
            case "set finish": sheet.PrimaryRow!.FinishText = "20/03/2026"; break;
            case "set duration": sheet.PrimaryRow!.DurationText = "9d"; break;
            case "set progress": sheet.PrimaryRow!.ProgressText = "40%"; break;
            case "move bar": sheet.MoveBars(moulds, 3); break;
            case "resize bar": sheet.ResizeBar(moulds, new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 20)); break;
            case "indent": sheet.Select(materials); sheet.Indent(); break;
            case "outdent": sheet.Outdent(); break;
            case "move up": sheet.MoveUp(); break;
            case "move down": sheet.MoveDown(); break;
            case "drag rows": sheet.MoveRows([materials], moulds, DropPosition.Before); break;
            case "delete": sheet.Delete(); break;
            case "duplicate": sheet.Duplicate(); break;
            case "paste": sheet.Paste(); break;
            case "link": sheet.SelectMany([moulds, materials]); sheet.LinkTasks(); break;
            case "unlink": sheet.UnlinkTasks(); break;
            case "colour": sheet.Inspector.SetColorCommand.Execute("#C2453D"); break;
            case "theme": sheet.Format.ThemeId = sheet.Format.Themes.First(t => t.Id != sheet.Format.ThemeId).Id; break;
            case "show grid lines": sheet.Format.ShowGridLines = !sheet.Format.ShowGridLines; break;
            case "add sheet": _app.Dialogs.PromptAnswers.Enqueue("Second"); ws.AddSheetCommand.Execute(null); break;
            case "rename sheet": _app.Dialogs.PromptAnswers.Enqueue("Renamed"); ws.RenameSheetCommand.Execute(ws.ActiveTab); break;
            case "duplicate sheet": ws.DuplicateSheetCommand.Execute(ws.ActiveTab); break;
            case "delete sheet":
                _app.Dialogs.PromptAnswers.Enqueue("Spare");
                ws.AddSheetCommand.Execute(null);
                _app.Clock.Offset += TimeSpan.FromMinutes(1);
                before = State();
                undoCount = history.UndoCount;
                ws.DeleteSheetCommand.Execute(ws.ActiveTab);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(edit));
        }

        var after = State();
        Assert.NotEqual(before, after);
        Assert.Equal(undoCount + 1, history.UndoCount);

        _app.Main.UndoCommand.Execute(null);
        Assert.Equal(before, State());

        _app.Main.RedoCommand.Execute(null);
        Assert.Equal(after, State());
    }

    [Fact]
    public void Undo_and_redo_all_the_way_back_and_forth_is_consistent()
    {
        var sheet = BuildSmallPlan();
        var initial = State();
        sheet.Select(IdOf(sheet, "Materials"));
        sheet.Indent();
        sheet.QuickAdd("Inspection, 2d");
        sheet.MoveBars(IdOf(sheet, "Moulds"), 5);
        sheet.SelectMany([IdOf(sheet, "Moulds"), IdOf(sheet, "Manufacturing")]);
        sheet.LinkTasks();
        sheet.Delete();
        var final = State();

        while (_app.Main.UndoCommand.CanExecute(null)) _app.Main.UndoCommand.Execute(null);
        while (_app.Main.RedoCommand.CanExecute(null)) _app.Main.RedoCommand.Execute(null);
        Assert.Equal(final, State());
        _ = initial;
    }

    // ------------------------------------------------------------------ saving

    [Fact]
    public void Edits_made_while_a_save_is_being_written_stay_unsaved()
    {
        var deferred = new DeferredRunner();
        using var app = new TestApp(deferred);
        app.Dialogs.OnDialog = vm => vm is NewProjectViewModel np && (np.Name = "Slow disk") is not null && Accept(np);
        app.Main.NewProjectCommand.Execute(null);
        var ws = app.Main.Workspace!;
        var sheet = ws.ActiveSheet!;
        sheet.AddTask();
        sheet.PrimaryRow!.Name = "Before save";
        Assert.True(ws.IsDirty);

        app.Main.SaveCommand.Execute(null);          // snapshot taken, write pending
        Assert.Equal(1, deferred.PendingCount);
        sheet.PrimaryRow!.Name = "During save";      // edit while the file is being written
        deferred.RunPending();

        Assert.True(ws.IsDirty, "an edit made during the save must not be marked as saved");
        var saved = ProjectFileStore.Load(ws.FilePath!);
        Assert.Contains(saved.Sheets[0].Tasks, t => t.Name == "Before save");
        Assert.DoesNotContain(saved.Sheets[0].Tasks, t => t.Name == "During save");

        app.Main.SaveCommand.Execute(null);
        deferred.RunPending();
        Assert.False(ws.IsDirty);
        Assert.Contains(ProjectFileStore.Load(ws.FilePath!).Sheets[0].Tasks, t => t.Name == "During save");
    }

    private static bool Accept(NewProjectViewModel np)
    {
        np.Accept();
        return np.Accepted;
    }

    [Fact]
    public void Saves_never_overlap()
    {
        var deferred = new DeferredRunner();
        using var app = new TestApp(deferred);
        app.Dialogs.OnDialog = vm => vm is NewProjectViewModel np && (np.Name = "Overlap") is not null && Accept(np);
        app.Main.NewProjectCommand.Execute(null);
        var sheet = app.Main.Workspace!.ActiveSheet!;
        sheet.AddTask();
        app.Main.SaveCommand.Execute(null);
        Assert.False(app.Main.SaveCommand.CanExecute(null), "Save is disabled while a save is running");
        sheet.AddTask();
        app.Main.AutosaveNow();                      // recovery copy waits for the save to finish
        Assert.Equal(1, deferred.PendingCount);
        deferred.RunPending();                       // finishes the save, then lets the recovery write queue
        deferred.RunPending();
        Assert.Equal(0, deferred.PendingCount);
        Assert.True(app.Main.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void A_failed_save_keeps_the_work_open_and_explains_what_happened()
    {
        var sheet = NewProject("Unwritable");
        sheet.AddTask();
        var ws = _app.Main.Workspace!;
        var blocker = _app.PathFor("not-a-folder");
        File.WriteAllText(blocker, "x");
        _app.Files.NextSave = Path.Combine(blocker, "plan.gantt"); // a "folder" that is really a file

        _app.Main.SaveAsCommand.Execute(null);

        Assert.True(ws.IsDirty);
        Assert.Contains(_app.Dialogs.Messages, m => m.StartsWith("Couldn't save the project", StringComparison.Ordinal));
        Assert.Contains(_app.Diagnostics.Entries, e => e.StartsWith("ERROR Saving", StringComparison.Ordinal));
        Assert.Same(ws, _app.Main.Workspace);
    }

    [Fact]
    public void Opening_a_damaged_file_reports_it_and_keeps_the_current_project()
    {
        var sheet = NewProject("Current");
        var ws = _app.Main.Workspace!;
        var bad = _app.PathFor("damaged.gantt");
        File.WriteAllBytes(bad, [0x53, 0x51, 0x4C, 0x69, 0x74, 0x65, 0, 1, 2, 3, 4, 5, 6, 7]);

        _app.Main.OpenPath(bad);

        Assert.Same(ws, _app.Main.Workspace);
        Assert.Contains(_app.Dialogs.Messages, m => m.StartsWith("Couldn't open the project", StringComparison.Ordinal));
        _ = sheet;
    }

    [Fact]
    public void Truncated_project_files_are_rejected_cleanly()
    {
        NewProject("Truncate me").AddTask();
        _app.Main.SaveCommand.Execute(null);
        var path = _app.Main.Workspace!.FilePath!;
        var bytes = File.ReadAllBytes(path);
        var truncated = _app.PathFor("truncated.gantt");
        File.WriteAllBytes(truncated, bytes[..(bytes.Length / 3)]);
        _app.Main.CloseWorkspace(force: true);

        _app.Main.OpenPath(truncated);

        Assert.Null(_app.Main.Workspace);
        Assert.Contains(_app.Dialogs.Messages, m => m.StartsWith("Couldn't open the project", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ recovery

    [Fact]
    public void Unsaved_work_is_recovered_after_an_unexpected_exit()
    {
        var folder = _app.Folder;
        var sheet = NewProject("Crash test");
        sheet.AddTask();
        sheet.PrimaryRow!.Name = "Not saved yet";
        _app.Main.AutosaveNow();
        // The process "dies" here: no close, no save. Mark the copy as owned by a process that no
        // longer exists (this test process is obviously still alive), then start a new session.
        var record = Assert.Single(_app.Db.GetRecoveryRecords());
        _app.Db.UpsertRecovery(record with { ProcessId = int.MaxValue - 7 });
        using var next = new TestApp(dataFolder: folder);
        Assert.True(next.Main.Start.HasRecoveries);
        next.Main.RestoreRecovery(next.Main.Start.Recoveries[0].Record);
        Assert.Contains(next.Main.Workspace!.ActiveSheet!.Rows, r => r.Name == "Not saved yet");
        Assert.True(next.Main.Workspace!.IsDirty);
    }

    [Fact]
    public void Saving_removes_the_recovery_copy()
    {
        var sheet = NewProject("Saved properly");
        sheet.AddTask();
        _app.Main.AutosaveNow();
        _app.Main.SaveCommand.Execute(null);
        using var next = new TestApp(dataFolder: _app.Folder);
        Assert.False(next.Main.Start.HasRecoveries);
    }

    // ------------------------------------------------------------------ switching

    [Fact]
    public void Switching_projects_and_sheets_repeatedly_is_stable()
    {
        var first = NewProject("First");
        first.AddSection();
        first.AddTask();
        _app.Main.SaveCommand.Execute(null);
        var firstPath = _app.Main.Workspace!.FilePath!;
        _app.Dialogs.PromptAnswers.Enqueue("Second sheet");
        _app.Main.Workspace!.AddSheetCommand.Execute(null);
        _app.Main.SaveCommand.Execute(null);

        NewProject("Second").AddTask();
        _app.Main.SaveCommand.Execute(null);
        var secondPath = _app.Main.Workspace!.FilePath!;

        for (var i = 0; i < 20; i++)
        {
            _app.Main.OpenPath(i % 2 == 0 ? firstPath : secondPath);
            var ws = _app.Main.Workspace!;
            foreach (var tab in ws.Sheets.ToList())
            {
                ws.ActiveTab = tab;
                Assert.Equal(tab.Id, ws.ActiveSheet!.SheetId);
            }
            Assert.False(ws.IsDirty);
        }
        _app.Main.OpenSample();
        Assert.True(_app.Main.Workspace!.IsExample);
        Assert.DoesNotContain(_app.Diagnostics.Entries, e => e.StartsWith("ERROR", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ backups and damaged data

    [Fact]
    public void Saving_over_a_project_keeps_previous_versions()
    {
        var sheet = NewProject("Versions");
        var ws = _app.Main.Workspace!;
        for (var i = 0; i < 8; i++)
        {
            sheet.AddTask();
            sheet.PrimaryRow!.Name = $"Version {i}";
            _app.Clock.Offset += TimeSpan.FromMinutes(11); // past the minimum interval between backups
            _app.Main.SaveCommand.Execute(null);
        }
        var backups = new BackupStore(_app.Db.BackupFolder).List(ws.Document.Project.Id);
        Assert.Equal(BackupStore.KeepCount, backups.Count);
        Assert.True(_app.Main.HasPreviousVersions);

        // The newest backup is the version before the last save; it opens as a new, unsaved project.
        _app.Files.NextOpen = backups[0].Path;
        _app.Main.OpenPreviousVersionCommand.Execute(null);
        var reopened = _app.Main.Workspace!;
        Assert.NotSame(ws, reopened);
        Assert.Null(reopened.FilePath);
        Assert.EndsWith("(previous version)", reopened.ProjectName, StringComparison.Ordinal);
        Assert.Contains(reopened.ActiveSheet!.Rows, r => r.Name == "Version 6");
        Assert.DoesNotContain(reopened.ActiveSheet!.Rows, r => r.Name == "Version 7");
    }

    [Fact]
    public void Backups_are_not_taken_more_often_than_the_minimum_interval()
    {
        var sheet = NewProject("Frequent saves");
        for (var i = 0; i < 4; i++)
        {
            sheet.AddTask();
            _app.Clock.Offset += TimeSpan.FromMinutes(1);
            _app.Main.SaveCommand.Execute(null);
        }
        Assert.Single(new BackupStore(_app.Db.BackupFolder).List(_app.Main.Workspace!.Document.Project.Id));
    }

    [Fact]
    public void Out_of_range_values_are_repaired_when_a_project_is_opened()
    {
        var project = new Project { Name = "Odd data" };
        var sheet = new Sheet();
        project.Sheets.Add(sheet);
        sheet.Tasks.Add(new TaskItem { Name = "Far past", Start = new DateOnly(1, 1, 1), Finish = new DateOnly(1, 1, 5) });
        sheet.Tasks.Add(new TaskItem { Name = "Normal", Start = new DateOnly(2026, 3, 2), Finish = new DateOnly(2026, 3, 6) });
        sheet.Tasks.Add(new TaskItem { Name = "Far future", Start = new DateOnly(9999, 1, 1), Finish = new DateOnly(9999, 12, 31), Progress = double.NaN });
        var path = _app.PathFor("odd.gantt");
        ProjectFileStore.Save(project, path);

        _app.Main.OpenPath(path);

        var loaded = _app.Main.Workspace!.Document.Project.Sheets[0].Tasks;
        Assert.All(loaded, t => Assert.InRange(t.Start, GanttStudio.Core.Outline.OutlineOperations.MinDate, GanttStudio.Core.Outline.OutlineOperations.MaxDate));
        Assert.All(loaded, t => Assert.InRange(t.Finish, GanttStudio.Core.Outline.OutlineOperations.MinDate, GanttStudio.Core.Outline.OutlineOperations.MaxDate));
        Assert.All(loaded, t => Assert.InRange(t.Progress, 0, 100));
        _app.Main.Workspace!.ActiveSheet!.FitToProject(); // must not hang or throw on a 300-year range
    }

    [Fact]
    public void A_duplicate_row_id_from_an_edit_is_repaired_so_saving_still_works()
    {
        var sheet = BuildSmallPlan();
        var doc = _app.Main.Workspace!.Document;
        var moulds = IdOf(sheet, "Moulds");
        doc.Execute("Simulated bug", p => p.Sheets[0].Tasks.First(t => t.Name == "Materials").Id = moulds);
        Assert.Equal(doc.Project.Sheets[0].Tasks.Count, doc.Project.Sheets[0].Tasks.Select(t => t.Id).Distinct().Count());
        _app.Main.SaveCommand.Execute(null);
        Assert.False(_app.Main.Workspace!.IsDirty);
    }

    [Fact]
    public void Narrow_windows_hide_the_project_panel_without_changing_the_saved_preference()
    {
        NewProject("Narrow");
        var main = _app.Main;
        Assert.True(main.IsSidebarVisible);
        main.AutoHideSidebar(true);
        Assert.False(main.IsSidebarVisible);
        Assert.True(main.Settings.ShowSidebar, "the remembered preference is unchanged");
        main.AutoHideSidebar(false);
        Assert.True(main.IsSidebarVisible);

        // A panel the user hid themselves is not brought back automatically.
        main.IsSidebarVisible = false;
        Assert.False(main.Settings.ShowSidebar);
        main.AutoHideSidebar(false);
        Assert.False(main.IsSidebarVisible);

        // Showing it while auto-hidden is the user's choice and is remembered.
        main.IsSidebarVisible = true;
        main.AutoHideSidebar(true);
        main.IsSidebarVisible = true;
        Assert.True(main.Settings.ShowSidebar);
        main.AutoHideSidebar(false);
        Assert.True(main.IsSidebarVisible);
    }
}
