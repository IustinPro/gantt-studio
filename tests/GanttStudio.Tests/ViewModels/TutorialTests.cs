using GanttStudio.Core.Model;
using GanttStudio.Export;
using GanttStudio.ViewModels.Dialogs;
using GanttStudio.ViewModels.Shell;
using GanttStudio.ViewModels.Tutorial;

namespace GanttStudio.Tests.ViewModels;

public sealed class TutorialTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private TutorialViewModel Tutorial => _app.Main.Tutorial;

    /// <summary>Answers the New project and Export dialogs like a user would.</summary>
    private void AnswerDialogs(string projectName = "Factory schedule")
    {
        _app.Files.NextExport = _app.PathFor("chart.png");
        _app.Dialogs.OnDialog = vm =>
        {
            switch (vm)
            {
                case NewProjectViewModel np:
                    np.Name = projectName;
                    np.Accept();
                    return np.Accepted;
                case ExportViewModel ex:
                    ex.Format = ExportFormat.Png;
                    ex.Accept();
                    return ex.Accepted;
                default:
                    return false;
            }
        };
    }

    private void Poll() => Tutorial.Evaluate();

    /// <summary>Goes through a tutorial using "Do it for me" wherever a step asks for an action.</summary>
    private void RunWithDoItForMe()
    {
        for (var guard = 0; !Tutorial.IsComplete && guard < 60; guard++)
        {
            var index = Tutorial.StepIndex;
            if (Tutorial.CanDoItForMe)
            {
                Tutorial.DoItForMe();
                if (Tutorial.StepIndex != index) continue; // done, and the tutorial moved on by itself
                Assert.False(Tutorial.IsWaiting, $"'{Tutorial.Step!.Title}' was not completed by 'Do it for me'.");
            }
            Tutorial.Next();
        }
        Assert.True(Tutorial.IsComplete);
    }

    [Fact]
    public void First_chart_walkthrough_follows_the_users_own_actions()
    {
        AnswerDialogs();
        Tutorial.Start(TutorialLibrary.FirstChart);
        Assert.True(Tutorial.IsActive);
        Assert.Equal("Step 1 of 13", Tutorial.StepLabel);
        Assert.Equal("Start", Tutorial.NextText);
        Tutorial.Next();

        // 2. create a project with New
        Assert.Equal("NewProject", Tutorial.Step!.Target);
        Assert.True(Tutorial.IsWaiting);
        _app.Main.NewProjectCommand.Execute(null);
        Poll();
        var sheet = _app.Main.Workspace!.ActiveSheet!;

        // 3. add a section
        Assert.Equal("AddSection", Tutorial.Step!.Target);
        sheet.AddSection();
        Poll();

        // 4. name it
        Assert.Equal("Name the section", Tutorial.Step!.Title);
        sheet.PrimaryRow!.Name = "Production";
        Poll();

        // 5. add four tasks in the quick-add box
        Assert.Equal("QuickAdd", Tutorial.Step!.Target);
        foreach (var name in new[] { "Creating the moulds", "Preparing materials", "Manufacturing" })
        {
            sheet.QuickAdd(name);
            Poll();
            Assert.Equal("QuickAdd", Tutorial.Step!.Target); // not done until the fourth
        }
        sheet.QuickAdd("Quality inspection");
        Poll();
        Assert.Equal(new[] { "1", "1.1", "1.2", "1.3", "1.4" }, sheet.Rows.Select(r => r.Wbs));

        // 6. numbering explained: an information step
        Assert.Equal("Numbering is automatic", Tutorial.Step!.Title);
        Assert.False(Tutorial.IsWaiting);
        Tutorial.Next();

        // 7. change a date: the first task is selected for the user
        Assert.Equal("InspectorSchedule", Tutorial.Step!.Target);
        Assert.False(sheet.PrimaryRow!.IsSection); // a task is selected so its dates show in the properties panel
        sheet.PrimaryRow!.DurationText = "8d";
        Poll();

        // 8. drag a bar (optional): moving one also counts
        Assert.Equal("Chart", Tutorial.Step!.Target);
        sheet.MoveBars(sheet.Rows.First(r => r.Name == "Manufacturing").Id, 2);
        Poll();

        // 9-10. format panel and a theme
        Assert.Equal("FormatButton", Tutorial.Step!.Target);
        _app.Main.IsFormatPanelOpen = true;
        Poll();
        Assert.Equal("FormatThemes", Tutorial.Step!.Target);
        sheet.Format.ThemeId = sheet.Format.Themes.First(t => t.Id != sheet.Format.ThemeId).Id;
        Poll();

        // 11. zoom
        Assert.Equal("Zoom", Tutorial.Step!.Target);
        sheet.ZoomOut();
        Poll();

        // 12. export
        Assert.Equal("Export", Tutorial.Step!.Target);
        _app.Main.ExportCommand.Execute(null);
        Assert.True(File.Exists(_app.PathFor("chart.png")));

        // 13. done
        Assert.True(Tutorial.IsLast);
        Assert.Equal("Finish", Tutorial.NextText);
        Tutorial.Next();
        Assert.True(Tutorial.IsComplete);
        Assert.True(_app.Main.Settings.HasCompletedTutorial(TutorialLibrary.FirstChart));
        Assert.False(_app.Main.Start.ShowTutorialCard);
        Assert.True(Tutorial.CanDeleteCreatedProject);
    }

    [Fact]
    public void Do_it_for_me_completes_every_step_and_the_project_can_then_be_deleted()
    {
        AnswerDialogs();
        Tutorial.Start(TutorialLibrary.FirstChart);
        RunWithDoItForMe();
        Assert.True(Tutorial.IsComplete);

        var ws = _app.Main.Workspace!;
        var path = ws.FilePath!;
        Assert.StartsWith("My first Gantt chart", Path.GetFileName(path), StringComparison.Ordinal);
        var tasks = ws.Document.Project.Sheets[0].Tasks;
        Assert.Equal(TutorialLibrary.SampleTasks.Select(t => t.Name), tasks.Where(t => !t.IsSection).Select(t => t.Name));
        Assert.Contains(tasks, t => t.IsSection && t.Name == "Production");

        _app.Dialogs.ConfirmResult = true;
        Tutorial.DeleteCreatedProjectCommand.Execute(null);
        Assert.False(File.Exists(path));
        Assert.Null(_app.Main.Workspace);
        Assert.False(Tutorial.IsActive);
        Assert.DoesNotContain(_app.Main.Start.Recent, r => r.Path == path);
        Assert.DoesNotContain(_app.Diagnostics.Entries, e => e.StartsWith("ERROR", StringComparison.Ordinal));
    }

    [Fact]
    public void The_users_own_project_is_never_offered_for_deletion_or_changed()
    {
        // The user has a saved project open with work in it.
        AnswerDialogs("My real plan");
        _app.Main.NewProjectCommand.Execute(null);
        var mine = _app.Main.Workspace!;
        mine.ActiveSheet!.AddTask();
        _app.Main.SaveCommand.Execute(null);
        var minePath = mine.FilePath!;
        var before = File.ReadAllBytes(minePath);

        Tutorial.Start(TutorialLibrary.FirstChart);
        Tutorial.Next();
        // Instead of creating a project, the user opens their existing one: the step must not count that.
        _app.Main.CloseWorkspace(force: true);
        _app.Main.OpenPath(minePath);
        Poll();
        Assert.Equal("Create a project", Tutorial.Step!.Title);

        Tutorial.Close();
        Assert.False(Tutorial.CanDeleteCreatedProject);
        Assert.Equal(before, File.ReadAllBytes(minePath));
    }

    [Fact]
    public void Going_back_to_a_finished_step_waits_for_next_instead_of_jumping_ahead()
    {
        AnswerDialogs();
        Tutorial.Start(TutorialLibrary.FirstChart);
        Tutorial.Next();
        Tutorial.DoItForMe();                       // project created → moves to "Add a section"
        Assert.Equal("AddSection", Tutorial.Step!.Target);
        Tutorial.Back();
        Assert.Equal("NewProject", Tutorial.Step!.Target);
        Assert.False(Tutorial.IsWaiting);           // shown as done
        Poll();
        Assert.Equal("NewProject", Tutorial.Step!.Target); // did not skip on its own
        Tutorial.Next();
        Assert.Equal("AddSection", Tutorial.Step!.Target);
    }

    [Fact]
    public void Leaving_and_restarting_works_at_any_point()
    {
        AnswerDialogs();
        Tutorial.Start(TutorialLibrary.FirstChart);
        Tutorial.Next();
        Tutorial.DoItForMe();
        Tutorial.Close();
        Assert.False(Tutorial.IsActive);
        Assert.NotNull(_app.Main.Workspace); // leaving keeps whatever was made
        Tutorial.Start(TutorialLibrary.FirstChart);
        Assert.Equal(0, Tutorial.StepIndex);
        Tutorial.RestartCommand.Execute(null);
        Assert.Equal(0, Tutorial.StepIndex);
        Assert.True(Tutorial.IsActive);
    }

    [Theory]
    [InlineData(TutorialLibrary.GettingStarted)]
    [InlineData(TutorialLibrary.EditingTasks)]
    [InlineData(TutorialLibrary.Customising)]
    [InlineData(TutorialLibrary.Exporting)]
    public void Every_tutorial_runs_to_the_end(string id)
    {
        AnswerDialogs();
        Tutorial.Start(id);
        Assert.True(Tutorial.IsActive);
        var definition = TutorialLibrary.Find(id)!;
        if (definition.ProjectUse != TutorialProjectUse.None) Assert.True(_app.Main.Workspace!.IsExample, "tours use the example project");
        RunWithDoItForMe();
        Assert.True(Tutorial.IsComplete);
        Assert.True(_app.Main.Settings.HasCompletedTutorial(id));
        Assert.False(Tutorial.CanDeleteCreatedProject);
        Assert.DoesNotContain(_app.Diagnostics.Entries, e => e.StartsWith("ERROR", StringComparison.Ordinal));
    }

    [Fact]
    public void Editing_tutorial_uses_the_example_and_leaves_an_open_project_alone()
    {
        AnswerDialogs("Untouched");
        _app.Main.NewProjectCommand.Execute(null);
        _app.Main.Workspace!.ActiveSheet!.AddTask();
        _app.Main.SaveCommand.Execute(null);
        var path = _app.Main.Workspace!.FilePath!;
        var before = File.ReadAllBytes(path);

        Tutorial.Start(TutorialLibrary.EditingTasks);
        Assert.True(_app.Main.Workspace!.IsExample);
        RunWithDoItForMe();
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Every_step_has_short_text_and_targets_only_known_controls()
    {
        var known = new HashSet<string>(StringComparer.Ordinal)
        {
            "NewProject", "AddSection", "AddTask", "AddMilestone", "Indent", "Link", "Zoom", "Export", "Print", "FormatButton", "FormatThemes",
            "ViewOptions", "Help", "Toolbar", "PresentButton", "QuickAdd", "TaskTable", "Chart", "Inspector", "InspectorName",
            "InspectorSchedule", "InspectorAppearance", "InspectorDependencies", "Sidebar", "AddSheet", "StatusBar",
        };
        foreach (var t in TutorialLibrary.All)
        foreach (var s in t.Steps)
        {
            Assert.True(s.Body.Length <= 260, $"'{s.Title}' in '{t.Title}' is too long for the step card ({s.Body.Length} characters)");
            Assert.True(s.Title.Length <= 40, $"'{s.Title}' is too long for a step title");
            if (s.Target is not null) Assert.Contains(s.Target, known);
            if (s.Placement == TutorialPlacement.Center) Assert.Null(s.Target);
        }
    }

    [Fact]
    public void Start_screen_offers_the_tutorial_until_it_is_finished_or_dismissed()
    {
        Assert.True(_app.Main.Start.ShowTutorialCard);
        _app.Main.Start.DismissTutorialCardCommand.Execute(null);
        Assert.False(_app.Main.Start.ShowTutorialCard);
        using var next = new TestApp(dataFolder: _app.Folder);
        Assert.False(next.Main.Start.ShowTutorialCard); // remembered
    }

    [Fact]
    public void Learn_window_lists_the_tutorials_and_starts_one()
    {
        var learn = new LearnViewModel(_app.Main);
        Assert.Equal(TutorialLibrary.FirstChart, learn.MainTutorial.Id);
        Assert.Equal(4, learn.OtherTutorials.Count);
        learn.StartTutorialCommand.Execute(TutorialLibrary.GettingStarted);
        Assert.True(Tutorial.IsActive);
        Assert.Equal("Getting started", Tutorial.Title);
    }
}
