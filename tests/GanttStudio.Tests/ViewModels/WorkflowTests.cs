using GanttStudio.Core.Model;
using GanttStudio.Core.Templates;
using GanttStudio.Data;
using GanttStudio.Export;
using GanttStudio.ViewModels.Dialogs;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.Tests.ViewModels;

public sealed class WorkflowTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private SheetViewModel CreateBlankProject(string name = "Workshop")
    {
        _app.Dialogs.OnDialog = vm =>
        {
            if (vm is NewProjectViewModel np)
            {
                np.Name = name;
                np.Accept();
                return np.Accepted;
            }
            return false;
        };
        _app.Main.NewProjectCommand.Execute(null);
        Assert.NotNull(_app.Main.Workspace);
        return _app.Main.Workspace!.ActiveSheet!;
    }

    [Fact]
    public void The_intended_workflow_creates_a_chart()
    {
        // 1-2. new project with a name (saved immediately)
        var sheet = CreateBlankProject();
        Assert.True(File.Exists(_app.Main.Workspace!.FilePath));
        Assert.True(sheet.IsEmpty);

        // 3. add a section
        sheet.AddSection();
        var section = sheet.PrimaryRow!;
        Assert.True(section.IsSection);
        section.Name = "Production";

        // 4. add tasks underneath it
        sheet.AddTask();
        var t1 = sheet.PrimaryRow!;
        Assert.Equal(1, t1.Level);
        t1.Name = "Creating the moulds";
        sheet.AddTask();
        var t2 = sheet.PrimaryRow!;
        Assert.Equal(1, t2.Level);
        t2.Name = "Preparing materials";
        Assert.True(t2.StartValue > t1.FinishValue); // new task follows the previous one

        // 5. enter start and finish dates as text
        t1.StartText = "2/3/2026";
        t1.FinishText = "6/3/2026";
        Assert.Equal(new DateOnly(2026, 3, 2), t1.StartValue);
        Assert.Equal(new DateOnly(2026, 3, 6), t1.FinishValue);
        Assert.Equal("5 days", t1.DurationText);

        // 6. the chart model reflects it, numbering is hierarchical
        Assert.Equal(["1", "1.1", "1.2"], sheet.Rows.Select(r => r.Wbs));
        Assert.Equal(3, sheet.Chart.Rows.Count);
        var chartRow = sheet.Chart.Rows.First(r => r.Id == t1.Id);
        Assert.Equal(new DateOnly(2026, 3, 6), chartRow.Finish);
        Assert.Equal(section.StartValue, t1.StartValue); // section rolls up

        // 7. customise
        sheet.Format.ThemeId = "ocean";
        sheet.Format.ShowCriticalPath = true;
        Assert.Equal("ocean", sheet.Sheet.Chart.ThemeId);

        // 8. export
        var pdf = _app.PathFor("out.pdf");
        _app.Files.NextExport = pdf;
        _app.Dialogs.OnDialog = vm =>
        {
            if (vm is ExportViewModel ex)
            {
                ex.Format = ExportFormat.Pdf;
                ex.Accept();
                return ex.Accepted;
            }
            return false;
        };
        _app.Main.ExportCommand.Execute(null);
        Assert.True(File.Exists(pdf));

        // save and reopen
        _app.Main.SaveCommand.Execute(null);
        Assert.False(_app.Main.Workspace!.IsDirty);
        var path = _app.Main.Workspace.FilePath!;
        _app.Main.CloseProjectCommand.Execute(null);
        Assert.Null(_app.Main.Workspace);
        _app.Main.OpenPath(path);
        Assert.Equal(3, _app.Main.Workspace!.ActiveSheet!.Rows.Count);
        Assert.Equal("ocean", _app.Main.Workspace.ActiveSheet.Sheet.Chart.ThemeId);
    }

    [Fact]
    public void Undo_and_redo_through_the_main_commands()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask();
        var row = sheet.PrimaryRow!;
        row.Name = "Alpha";
        Assert.True(_app.Main.UndoCommand.CanExecute(null));
        _app.Main.UndoCommand.Execute(null);
        sheet = _app.Main.Workspace!.ActiveSheet!;
        Assert.Equal("New task", sheet.Rows[0].Name);
        _app.Main.RedoCommand.Execute(null);
        Assert.Equal("Alpha", _app.Main.Workspace!.ActiveSheet!.Rows[0].Name);
        Assert.Contains("Rename", _app.Main.UndoToolTip);
    }

    [Fact]
    public void Invalid_edits_are_rejected_with_a_message()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask();
        var row = sheet.PrimaryRow!;
        var finish = row.FinishValue;
        row.FinishText = "not a date";
        Assert.Equal(finish, row.FinishValue);
        Assert.Contains(_app.Main.Notifications.Items, t => t.Message.Contains("isn't a date"));
        row.FinishDate = row.StartValue.AddDays(-3).ToDateTime(TimeOnly.MinValue);
        Assert.Equal(finish, row.FinishValue);
        Assert.Contains(_app.Main.Notifications.Items, t => t.Message.Contains("before the start"));
        row.Name = "   ";
        Assert.Equal("New task", row.Name);
        row.DurationText = "abc";
        row.ProgressText = "250";
        Assert.Equal(0, row.Progress);
    }

    [Fact]
    public void Hierarchy_commands_and_numbering()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask(); sheet.PrimaryRow!.Name = "A";
        sheet.AddTask(); sheet.PrimaryRow!.Name = "B";
        sheet.AddTask(); sheet.PrimaryRow!.Name = "C";
        sheet.Select(sheet.Rows[1].Id);
        sheet.Select(sheet.Rows[2].Id, toggle: true);
        sheet.IndentCommand.Execute(null);
        Assert.Equal(["1", "1.1", "1.2"], sheet.Rows.Select(r => r.Wbs));
        Assert.True(sheet.Rows[0].IsSection);
        sheet.OutdentCommand.Execute(null);
        Assert.Equal(["1", "2", "3"], sheet.Rows.Select(r => r.Wbs));
        sheet.Select(sheet.Rows[2].Id);
        sheet.MoveUpCommand.Execute(null);
        Assert.Equal(["A", "C", "B"], sheet.Rows.Select(r => r.Name));
        // drag and drop C inside A
        sheet.MoveRows([sheet.Rows[1].Id], sheet.Rows[0].Id, DropPosition.Inside);
        Assert.Equal(["1", "1.1", "2"], sheet.Rows.Select(r => r.Wbs));
        // collapse hides children in table and chart
        sheet.Rows[0].IsExpanded = false;
        Assert.Equal(2, sheet.Rows.Count);
        Assert.Equal(2, sheet.Chart.Rows.Count);
        sheet.ExpandAll();
        Assert.Equal(3, sheet.Rows.Count);
    }

    [Fact]
    public void Delete_confirms_for_blocks_and_undo_restores()
    {
        var sheet = CreateBlankProject();
        sheet.AddSection();
        sheet.AddTask();
        sheet.AddTask();
        sheet.Select(sheet.Rows[0].Id);
        _app.Dialogs.ConfirmResult = false;
        sheet.DeleteCommand.Execute(null);
        Assert.Equal(3, sheet.Rows.Count); // cancelled
        _app.Dialogs.ConfirmResult = true;
        sheet.DeleteCommand.Execute(null);
        Assert.Empty(sheet.Rows);
        _app.Main.UndoCommand.Execute(null);
        Assert.Equal(3, _app.Main.Workspace!.ActiveSheet!.Rows.Count);
    }

    [Fact]
    public void Copy_paste_and_duplicate()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask(); sheet.PrimaryRow!.Name = "A";
        sheet.CopyCommand.Execute(null);
        Assert.Contains("A", _app.Clipboard.Text);
        Assert.True(sheet.PasteCommand.CanExecute(null));
        sheet.PasteCommand.Execute(null);
        Assert.Equal(2, sheet.Rows.Count);
        sheet.DuplicateCommand.Execute(null);
        Assert.Equal(3, sheet.Rows.Count);
        Assert.Contains(sheet.Rows, r => r.Name == "A (copy)");
    }

    [Fact]
    public void Links_via_command_chart_and_text_with_cycle_protection()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask(); var a = sheet.PrimaryRow!.Id;
        sheet.AddTask(); var b = sheet.PrimaryRow!.Id;
        sheet.AddTask(); var c = sheet.PrimaryRow!.Id;
        sheet.SelectMany([a, b]);
        sheet.LinkTasksCommand.Execute(null);
        Assert.Single(sheet.Sheet.Dependencies);
        Assert.True(sheet.CreateLink(b, c));
        Assert.False(sheet.CreateLink(c, a)); // cycle
        Assert.Contains(_app.Main.Notifications.Items, t => t.Message.Contains("circular"));
        var rowC = sheet.RowById(c)!;
        Assert.Equal("2", rowC.PredecessorsText);
        rowC.PredecessorsText = "1SS+1";
        Assert.Equal("1SS+1d", sheet.RowById(c)!.PredecessorsText);
        sheet.Select(c);
        sheet.UnlinkTasksCommand.Execute(null);
        Assert.Single(sheet.Sheet.Dependencies);
    }

    [Fact]
    public void Auto_scheduling_moves_successors_when_dragging()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask(); var a = sheet.PrimaryRow!;
        sheet.AddTask(); var b = sheet.PrimaryRow!;
        sheet.CreateLink(a.Id, b.Id);
        var bStart = sheet.RowById(b.Id)!.StartValue;
        sheet.MoveBars(a.Id, 7);
        Assert.True(sheet.RowById(b.Id)!.StartValue > bStart);
        sheet.ResizeBar(a.Id, sheet.RowById(a.Id)!.StartValue, sheet.RowById(a.Id)!.StartValue.AddDays(20));
        Assert.True(sheet.RowById(b.Id)!.StartValue > sheet.RowById(a.Id)!.FinishValue);
    }

    [Fact]
    public void Multi_selection_drag_moves_all_selected()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask(); var a = sheet.PrimaryRow!.Id;
        sheet.AddTask(); var b = sheet.PrimaryRow!.Id;
        var aStart = sheet.RowById(a)!.StartValue;
        var bStart = sheet.RowById(b)!.StartValue;
        sheet.SelectMany([a, b]);
        sheet.MoveBars(a, 14);
        Assert.Equal(aStart.AddDays(14), sheet.RowById(a)!.StartValue);
        Assert.Equal(bStart.AddDays(14), sheet.RowById(b)!.StartValue);
        Assert.Equal(1, _app.Main.Workspace!.Document.History.UndoCount - 2); // a single undo step for the move
    }

    [Fact]
    public void Quick_add_parses_durations_and_milestones()
    {
        var sheet = CreateBlankProject();
        sheet.QuickAdd("Survey site, 3d");
        Assert.Equal(3, sheet.PrimaryRow!.DurationValue);
        sheet.QuickAdd("Two weeks; 2w");
        Assert.Equal(10, sheet.PrimaryRow!.DurationValue);
        sheet.QuickAdd("Sign-off, 0");
        Assert.True(sheet.PrimaryRow!.IsMilestone);
        sheet.QuickAdd("Plain task");
        Assert.Equal(5, sheet.PrimaryRow!.DurationValue);
    }

    [Fact]
    public void Search_and_filters()
    {
        _app.Main.OpenSample();
        var sheet = _app.Main.Workspace!.ActiveSheet!;
        var all = sheet.Rows.Count;
        sheet.SearchText = "packaging";
        Assert.Equal(2, sheet.Rows.Count);
        Assert.True(sheet.IsFiltered);
        Assert.False(sheet.CanMoveRows([sheet.Rows[1].Id], sheet.Rows[0].Id, DropPosition.Before));
        sheet.ClearFilter();
        Assert.Equal(all, sheet.Rows.Count);
        sheet.FilterMilestones = true;
        Assert.Contains(sheet.Rows, r => r.IsMilestone);
        Assert.All(sheet.Rows, r => Assert.True(r.IsMilestone || r.IsSection));
        sheet.ClearFilter();
    }

    [Fact]
    public void Sheets_can_be_added_renamed_duplicated_and_deleted()
    {
        var sheet = CreateBlankProject();
        var ws = _app.Main.Workspace!;
        _app.Dialogs.PromptAnswers.Enqueue("Phase 2");
        ws.AddSheetCommand.Execute(null);
        Assert.Equal(2, ws.Sheets.Count);
        Assert.Equal("Phase 2", ws.ActiveSheet!.Name);
        ws.DuplicateSheetCommand.Execute(ws.Sheets[1]);
        Assert.Equal(3, ws.Sheets.Count);
        _app.Dialogs.PromptAnswers.Enqueue("Renamed");
        ws.RenameSheetCommand.Execute(ws.Sheets[2]);
        Assert.Equal("Renamed", ws.Sheets[2].Name);
        ws.DeleteSheetCommand.Execute(ws.Sheets[2]);
        Assert.Equal(2, ws.Sheets.Count);
        _app.Main.UndoCommand.Execute(null);
        Assert.Equal(3, ws.Sheets.Count);
    }

    [Fact]
    public void Closing_asks_to_save_and_cancel_keeps_project_open()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask();
        _app.Dialogs.SaveChoice = SaveChangesChoice.Cancel;
        Assert.False(_app.Main.OnClosing());
        Assert.NotNull(_app.Main.Workspace);
        _app.Dialogs.SaveChoice = SaveChangesChoice.Save;
        Assert.True(_app.Main.OnClosing());
        var reopened = ProjectFileStore.Load(Directory.GetFiles(Path.Combine(_app.Folder, "projects"))[0]);
        Assert.Single(reopened.Sheets[0].Tasks);
    }

    [Fact]
    public void Autosave_writes_recovery_and_restore_brings_changes_back()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask();
        sheet.PrimaryRow!.Name = "Unsaved work";
        _app.Main.AutosaveNow();
        var recovery = new RecoveryStore(_app.Db);
        var records = _app.Db.GetType(); // keep analyser quiet
        Assert.NotNull(records);
        // Simulate a crash: the record now belongs to a dead process.
        var rec = typeof(AppDatabase).GetMethod("GetRecoveryRecords", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(_app.Db, null) as IReadOnlyList<RecoveryRecord>;
        Assert.Single(rec!);
        typeof(AppDatabase).GetMethod("UpsertRecovery", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(_app.Db, [rec![0] with { ProcessId = 999_999, ProcessStartUtc = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc) }]);
        var orphaned = recovery.GetOrphaned();
        Assert.Single(orphaned);
        // Restoring loads the copy before the current (crashed) session is closed.
        _app.Dialogs.SaveChoice = SaveChangesChoice.DontSave;
        _app.Main.RestoreRecovery(orphaned[0]);
        Assert.Equal("Unsaved work", _app.Main.Workspace!.ActiveSheet!.Rows[0].Name);
        Assert.True(_app.Main.Workspace.IsDirty);
    }

    [Fact]
    public void Baseline_and_inspector()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask();
        sheet.SetBaselineCommand.Execute(null);
        Assert.True(sheet.Sheet.Chart.ShowBaseline);
        Assert.True(sheet.Rows[0].HasBaseline);
        sheet.MoveBars(sheet.Rows[0].Id, 3);
        Assert.Contains("late", sheet.Rows[0].VarianceText);
        var inspector = sheet.Inspector;
        Assert.True(inspector.HasTask);
        inspector.SetColorCommand.Execute("#C2453D");
        Assert.Equal("#C2453D", sheet.Rows[0].OwnColorHex);
        inspector.ClearColorCommand.Execute(null);
        Assert.Null(sheet.Rows[0].OwnColorHex);
        sheet.Rows[0].Notes = "Remember the permits";
        Assert.Equal("Remember the permits", sheet.Sheet.Tasks[0].Notes);
    }

    [Fact]
    public void Inspector_links_and_kind_change()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask(); var a = sheet.PrimaryRow!.Id;
        sheet.AddTask(); var b = sheet.PrimaryRow!.Id;
        var inspector = sheet.Inspector;
        inspector.NewLinkTaskId = a;
        inspector.AddPredecessorCommand.Execute(null);
        Assert.Single(inspector.Predecessors);
        inspector.Predecessors[0].Type = DependencyType.StartToStart;
        Assert.Equal(DependencyType.StartToStart, sheet.Sheet.Dependencies[0].Type);
        inspector.Predecessors[0].RemoveCommand.Execute(null);
        Assert.Empty(sheet.Sheet.Dependencies);
        sheet.RowById(b)!.KindValue = TaskKind.Milestone;
        Assert.True(sheet.RowById(b)!.IsMilestone);
    }

    [Fact]
    public void Export_preview_and_print()
    {
        _app.Main.OpenSample();
        var vm = new ExportViewModel(_app.Main, _app.Main.Workspace!, printMode: false);
        Assert.NotNull(vm.PreviewPng);
        Assert.Equal("1 page · A4 landscape", vm.PreviewInfo);
        vm.Format = ExportFormat.Png;
        vm.UpdatePreviewNow();
        Assert.Contains("px", vm.PreviewInfo);
        vm.AllSheets = true;
        vm.UpdatePreviewNow();
        Assert.Contains("2 files", vm.PreviewInfo);
        vm.Format = ExportFormat.Xlsx;
        vm.UpdatePreviewNow();
        Assert.Contains("Workbook", vm.PreviewInfo);
        vm.Dispose();

        var print = new ExportViewModel(_app.Main, _app.Main.Workspace!, printMode: true);
        print.Accept();
        Assert.True(_app.Printer.PagesPrinted > 0);
    }

    [Fact]
    public void Settings_apply_and_persist()
    {
        var vm = new SettingsViewModel(_app.Main) { DefaultDuration = 3, Theme = GanttStudio.Core.Settings.AppThemeMode.Dark };
        vm.Accept();
        Assert.True(vm.Accepted);
        Assert.True(_app.Main.IsDarkTheme);
        Assert.Equal(3, _app.Db.LoadSettings().DefaultTaskDuration);
        var sheet = CreateBlankProject();
        sheet.AddTask();
        Assert.Equal(3, sheet.PrimaryRow!.DurationValue);
        var bad = new SettingsViewModel(_app.Main) { DefaultDuration = 0 };
        bad.Accept();
        Assert.False(bad.Accepted);
        Assert.NotNull(bad.Error);
    }

    [Fact]
    public void Project_settings_change_calendar_as_one_undo_step()
    {
        var sheet = CreateBlankProject();
        sheet.AddTask();
        var vm = new ProjectSettingsViewModel(_app.Main.Workspace!) { Subtitle = "Spring build" };
        vm.WorkingDays.First(d => d.Day == DayOfWeek.Saturday).IsWorking = true;
        vm.AddHolidayCommand.Execute(null);
        vm.AddCategoryCommand.Execute(null);
        vm.Accept();
        Assert.True(vm.Accepted);
        var p = _app.Main.Workspace!.Document.Project;
        Assert.True(p.Calendar.IsWorkingWeekday(DayOfWeek.Saturday));
        Assert.Single(p.Categories);
        Assert.Equal("Spring build", p.Subtitle);
        _app.Main.UndoCommand.Execute(null);
        Assert.False(_app.Main.Workspace.Document.Project.Calendar.IsWorkingWeekday(DayOfWeek.Saturday));
    }

    [Fact]
    public void New_project_validation()
    {
        var vm = new NewProjectViewModel(_app.Main) { Name = "" };
        vm.Accept();
        Assert.False(vm.Accepted);
        vm.Name = "Bad:/Name?";
        Assert.EndsWith("Bad--Name-.gantt", vm.FilePath);
    }

    [Fact]
    public void Find_and_replace_dialog()
    {
        _app.Main.OpenSample();
        var vm = new FindReplaceViewModel(_app.Main.Workspace!) { FindText = "inspection" };
        vm.FindCommand.Execute(null);
        Assert.Equal(2, vm.Results.Count);
        vm.ReplaceText = "check";
        vm.ReplaceAllCommand.Execute(null);
        Assert.Contains(_app.Main.Workspace!.Document.Project.Sheets[0].Tasks, t => t.Name == "Final check");
    }

    [Fact]
    public void Custom_theme_round_trip()
    {
        _app.Main.OpenSample();
        var sheet = _app.Main.Workspace!.ActiveSheet!;
        sheet.Format.Palette[0].PickCommand.Execute("#112233");
        Assert.Equal("#112233", sheet.Sheet.Chart.CustomPalette![0].ToHex());
        _app.Dialogs.PromptAnswers.Enqueue("House style");
        sheet.Format.SaveAsThemeCommand.Execute(null);
        Assert.Contains(_app.Main.CustomThemes, t => t.Name == "House style");
        Assert.True(sheet.Format.IsCustomThemeSelected);
        sheet.Format.DeleteThemeCommand.Execute(null);
        Assert.Empty(_app.Main.CustomThemes);
        Assert.Equal("studio", sheet.Sheet.Chart.ThemeId);
    }

    [Fact]
    public void Recent_projects_open_rename_duplicate_delete()
    {
        CreateBlankProject("Alpha");
        _app.Main.CloseWorkspace(force: true);
        var start = _app.Main.Start;
        Assert.Single(start.Recent);
        start.DuplicateCommand.Execute(start.Recent[0]);
        Assert.Equal(2, start.Recent.Count);
        _app.Dialogs.PromptAnswers.Enqueue("Beta");
        start.RenameCommand.Execute(start.Recent.First(r => r.Name == "Alpha"));
        Assert.Contains(start.Recent, r => r.Name == "Beta" && r.Path.EndsWith("Beta.gantt"));
        start.DeleteCommand.Execute(start.Recent.First(r => r.Name == "Beta"));
        Assert.Single(start.Recent);
        start.OpenCommand.Execute(start.Recent[0]);
        Assert.NotNull(_app.Main.Workspace);
    }
}
