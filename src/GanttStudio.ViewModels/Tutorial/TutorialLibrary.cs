using GanttStudio.Core.Model;
using GanttStudio.Core.Text;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Tutorial;

/// <summary>The tutorials offered in the Learn window. Text is short and plain on purpose.</summary>
public static class TutorialLibrary
{
    public const string FirstChart = "first-chart";
    public const string GettingStarted = "getting-started";
    public const string EditingTasks = "editing-tasks";
    public const string Customising = "customising";
    public const string Exporting = "exporting";

    /// <summary>Tasks the first-chart tutorial suggests, with the working days "Do it for me" gives them.</summary>
    internal static readonly (string Name, int Days)[] SampleTasks =
    [
        ("Creating the moulds", 5),
        ("Preparing materials", 3),
        ("Manufacturing", 10),
        ("Quality inspection", 3),
    ];

    public static IReadOnlyList<TutorialDefinition> All { get; } =
    [
        CreateFirstChart(),
        CreateGettingStarted(),
        CreateEditingTasks(),
        CreateCustomising(),
        CreateExporting(),
    ];

    public static TutorialDefinition? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    // ------------------------------------------------------------------ helpers

    private static IEnumerable<TaskRowViewModel> Tasks(TutorialContext c) =>
        c.Sheet?.Rows.Where(r => !r.IsSection) ?? [];

    private static TaskRowViewModel? FirstSection(TutorialContext c) => c.Sheet?.Rows.FirstOrDefault(r => r.IsSection);

    private static void RememberDates(TutorialContext c) =>
        c.Memory["dates"] = c.Sheet?.Rows.ToDictionary(r => r.Id, r => (r.StartValue, r.FinishValue)) ?? [];

    private static bool DatesChanged(TutorialContext c)
    {
        if (c.Remembered<Dictionary<Guid, (DateOnly, DateOnly)>>("dates") is not { } before || c.Sheet is null) return false;
        return c.Sheet.Rows.Any(r => !r.IsSection && before.TryGetValue(r.Id, out var d) && d != (r.StartValue, r.FinishValue));
    }

    private static void SelectFirstTask(TutorialContext c)
    {
        if (c.Sheet is not { } s) return;
        if (s.PrimaryRow is { IsSection: false }) return;
        if (Tasks(c).FirstOrDefault() is { } first) s.Select(first.Id);
    }

    // ------------------------------------------------------------------ 1. first chart

    private static TutorialDefinition CreateFirstChart() => new()
    {
        Id = FirstChart,
        Title = "Create your first Gantt chart",
        Description = "Build a small production schedule step by step: a project, a section, tasks with dates, your own colours and an exported image.",
        Length = "5 min",
        Steps =
        [
            new TutorialStep
            {
                Title = "Your first Gantt chart",
                Body = "A Gantt chart shows tasks as bars on a timeline. In a few minutes you'll make one for a small production job and export it. " +
                       "You can leave at any time and pick this up again from Help.",
                Placement = TutorialPlacement.Center,
                OnEnter = c => c.Memory["projectsCreated"] = c.Main.ProjectsCreated,
            },
            new TutorialStep
            {
                Title = "Create a project",
                Body = "Click New, type a name such as “Factory schedule” and choose Create. A project is one .gantt file and can hold several charts.",
                Target = "NewProject",
                OnEnter = c => c.Memory["projectsCreated"] = c.Main.ProjectsCreated,
                IsDone = c => c.Main.ProjectsCreated > c.Remembered<int>("projectsCreated") && c.Workspace is { IsExample: false },
                DoItForMe = c => c.Main.CreateProjectForTutorial("My first Gantt chart"),
                DoItForMeText = "Create it for me",
            },
            new TutorialStep
            {
                Title = "Add a section",
                Body = "Sections group related tasks into phases, such as Production or Delivery. Click Section to add one.",
                Target = "AddSection",
                IsDone = c => c.Sheet?.Rows.Any(r => r.IsSection) == true,
                DoItForMe = c => c.Sheet?.AddSection(),
                DoItForMeText = "Add it for me",
            },
            new TutorialStep
            {
                Title = "Name the section",
                Body = "Type “Production” and press Enter. The section is number 1; the tasks you add next become 1.1, 1.2 and so on.",
                Target = "TaskTable",
                Placement = TutorialPlacement.Right,
                IsDone = c => FirstSection(c) is { } s && s.Name.Trim().Length > 0 && s.Name != "New section",
                DoItForMe = c =>
                {
                    if (FirstSection(c) is { } s) s.Name = "Production";
                },
                DoItForMeText = "Name it for me",
            },
            new TutorialStep
            {
                Title = "Add the tasks",
                Body = "Type each task here and press Enter: Creating the moulds, Preparing materials, Manufacturing, Quality inspection. " +
                       "They go into the selected section.",
                Target = "QuickAdd",
                Placement = TutorialPlacement.Above,
                OnEnter = c =>
                {
                    // Tasks typed in the quick-add box go into the selected section.
                    if (c.Sheet is { } s && FirstSection(c) is { } section && s.PrimaryRow is null) s.Select(section.Id);
                },
                IsDone = c => Tasks(c).Count() >= 4,
                DoItForMe = c =>
                {
                    if (c.Sheet is not { } s) return;
                    if (FirstSection(c) is { } section && s.PrimaryRow is null) s.Select(section.Id);
                    foreach (var (name, _) in SampleTasks.Skip(Tasks(c).Count()))
                        s.QuickAdd(name);
                },
                DoItForMeText = "Add them for me",
            },
            new TutorialStep
            {
                Title = "Numbering is automatic",
                Body = "Each task is numbered after its section: 1.1, 1.2, 1.3. Move, indent or delete rows and the numbers update by themselves.",
                Target = "TaskTable",
                Placement = TutorialPlacement.Right,
            },
            new TutorialStep
            {
                Title = "Set the dates",
                Body = "Select a task and change its Start or Finish date, here or in the table. The bar on the timeline follows the dates you enter.",
                Target = "InspectorSchedule",
                Placement = TutorialPlacement.Left,
                OnEnter = c =>
                {
                    c.Main.ShowInspector(InspectorTab.Task);
                    SelectFirstTask(c);
                    RememberDates(c);
                },
                IsDone = DatesChanged,
                DoItForMe = c =>
                {
                    if (c.Sheet is not { } s) return;
                    var tasks = Tasks(c).ToList();
                    if (tasks.Count == 0) return;
                    var start = tasks[0].StartValue;
                    for (var i = 0; i < tasks.Count; i++)
                    {
                        var days = i < SampleTasks.Length ? SampleTasks[i].Days : 5;
                        tasks[i].StartText = DateFormats.Format(start, tasks[i].DateFormat);
                        if (!tasks[i].IsMilestone) tasks[i].DurationText = $"{days}d";
                        start = s.Calendar.Shift(tasks[i].FinishValue, 1); // the next (working) day
                    }
                },
                DoItForMeText = "Schedule them for me",
            },
            new TutorialStep
            {
                Title = "Drag bars on the timeline",
                Body = "You can also drag a bar to move a task, or drag either end to change its length. Try it, or press Next.",
                Target = "Chart",
                Placement = TutorialPlacement.Above,
                OnEnter = RememberDates,
                IsDone = DatesChanged,
            },
            new TutorialStep
            {
                Title = "Change how it looks",
                Body = "Open the Format panel to choose colours, fonts and what the chart shows.",
                Target = "FormatButton",
                IsDone = c => c.Main.IsFormatPanelOpen,
                DoItForMe = c => c.Main.ShowInspector(InspectorTab.Format),
                DoItForMeText = "Open it for me",
            },
            new TutorialStep
            {
                Title = "Pick a theme",
                Body = "Choose a theme to restyle the whole chart. To colour a single bar, select it and use Bar colour in its properties.",
                Target = "FormatThemes",
                Placement = TutorialPlacement.Left,
                OnEnter = c =>
                {
                    c.Main.ShowInspector(InspectorTab.Format);
                    c.Memory["theme"] = c.Sheet?.Format.ThemeId;
                    c.Memory["colours"] = string.Join(",", c.Sheet?.Rows.Select(r => r.OwnColorHex) ?? []);
                },
                IsDone = c => c.Sheet is { } s &&
                              (s.Format.ThemeId != c.Remembered<string>("theme") || string.Join(",", s.Rows.Select(r => r.OwnColorHex)) != c.Remembered<string>("colours")),
                DoItForMe = c =>
                {
                    if (c.Sheet is not { } s) return;
                    var other = s.Format.Themes.FirstOrDefault(t => t.Id != s.Format.ThemeId && !t.IsCustom);
                    if (other is not null) s.Format.ThemeId = other.Id;
                },
                DoItForMeText = "Choose one for me",
            },
            new TutorialStep
            {
                Title = "Adjust the timeline",
                Body = "Zoom out to see more weeks, or in for more detail. Fit shows the whole project. You can also hold Ctrl and turn the mouse wheel over the chart.",
                Target = "Zoom",
                OnEnter = c => c.Memory["zoom"] = c.Sheet?.PixelsPerDay,
                IsDone = c => c.Sheet is { } s && c.Remembered<double?>("zoom") is { } z && Math.Abs(s.PixelsPerDay - z) > 1e-6,
                DoItForMe = c => c.Sheet?.FitToProject(),
                DoItForMeText = "Fit it for me",
            },
            new TutorialStep
            {
                Title = "Export the chart",
                Body = "Click Export, choose PNG for an image or PDF for printing, and save the file. The preview shows exactly what you'll get.",
                Target = "Export",
                Placement = TutorialPlacement.Below,
                OnEnter = c => c.Memory["exports"] = c.ExportsCompleted,
                IsDone = c => c.ExportsCompleted > c.Remembered<int>("exports"),
                DoItForMe = c => c.Main.ExportCommand.Execute(null),
                DoItForMeText = "Open Export for me",
            },
            new TutorialStep
            {
                Title = "Your chart is ready",
                Body = "You made a project, a section and tasks, set their dates, styled the chart and exported it. " +
                       "Keep editing, or try another tutorial from Help.",
                Placement = TutorialPlacement.Center,
            },
        ],
    };

    // ------------------------------------------------------------------ 2. getting started (tour)

    private static TutorialDefinition CreateGettingStarted() => new()
    {
        Id = GettingStarted,
        Title = "Getting started",
        Description = "A quick tour of the window: where the commands, sheets, table, timeline and properties are.",
        Length = "2 min",
        ProjectUse = TutorialProjectUse.AnyProject,
        Steps =
        [
            new TutorialStep
            {
                Title = "A quick tour",
                Body = "This tour points out the main parts of the window. Nothing in your project is changed.",
                Placement = TutorialPlacement.Center,
            },
            new TutorialStep
            {
                Title = "Toolbar",
                Body = "Everyday commands: new, open and save, undo, adding tasks, sections and milestones, zoom, search and export. Hover over a button to see what it does and its shortcut.",
                Target = "Toolbar",
            },
            new TutorialStep
            {
                Title = "Project and sheets",
                Body = "A project can hold several charts, called sheets. Add one with +, and right-click a sheet to rename, duplicate or delete it. Ctrl+B hides this panel.",
                Target = "Sidebar",
                Placement = TutorialPlacement.Right,
            },
            new TutorialStep
            {
                Title = "Task table",
                Body = "Every row is a task, section or milestone. Double-click a cell to edit it, drag the number to move a row, and right-click for more options.",
                Target = "TaskTable",
                Placement = TutorialPlacement.Right,
            },
            new TutorialStep
            {
                Title = "Timeline",
                Body = "The bars show when each task happens. Drag a bar to move it, drag its end to resize it, and drag from the end of one bar to another to link them.",
                Target = "Chart",
                Placement = TutorialPlacement.Above,
            },
            new TutorialStep
            {
                Title = "Properties",
                Body = "Details of the selected row: dates, progress, colour, description and links. Use the Format tab to change the look of the whole chart. Ctrl+I hides this panel.",
                Target = "Inspector",
                Placement = TutorialPlacement.Left,
                OnEnter = c => c.Main.ShowInspector(InspectorTab.Task),
            },
            new TutorialStep
            {
                Title = "Status bar",
                Body = "Shows the project and sheet, how many tasks there are, what is selected, the timeline scale and whether your changes are saved.",
                Target = "StatusBar",
                Placement = TutorialPlacement.Above,
            },
            new TutorialStep
            {
                Title = "Help is always here",
                Body = "Open Help for the tutorials, keyboard shortcuts and the example project.",
                Target = "Help",
                Placement = TutorialPlacement.Left,
            },
        ],
    };

    // ------------------------------------------------------------------ 3. editing tasks

    private static TutorialDefinition CreateEditingTasks() => new()
    {
        Id = EditingTasks,
        Title = "Editing tasks",
        Description = "Select, rename, indent, add milestones and link tasks. Uses the example project, so your own work is never changed.",
        Length = "3 min",
        ProjectUse = TutorialProjectUse.ExampleProject,
        Steps =
        [
            new TutorialStep
            {
                Title = "Editing tasks",
                Body = "This tutorial uses the example project, so feel free to change anything. Nothing is saved unless you choose to.",
                Placement = TutorialPlacement.Center,
            },
            new TutorialStep
            {
                Title = "Select a task",
                Body = "Click a task in the table or its bar on the timeline. Hold Ctrl to select several, or Shift for a range.",
                Target = "TaskTable",
                Placement = TutorialPlacement.Right,
                OnEnter = c => c.Sheet?.ClearSelection(),
                IsDone = c => c.Sheet?.PrimaryRow is { IsSection: false },
                DoItForMe = SelectFirstTask,
                DoItForMeText = "Select one for me",
            },
            new TutorialStep
            {
                Title = "Rename it",
                Body = "Double-click the name, or press F2 on the timeline, type a new name and press Enter. You can also edit it in the properties panel.",
                Target = "InspectorName",
                Placement = TutorialPlacement.Left,
                OnEnter = c =>
                {
                    c.Main.ShowInspector(InspectorTab.Task);
                    SelectFirstTask(c);
                    c.Memory["name"] = c.Sheet?.PrimaryRow?.Name;
                    c.Memory["row"] = c.Sheet?.PrimaryRow?.Id;
                },
                IsDone = c => c.Sheet?.Rows.FirstOrDefault(r => r.Id == c.Remembered<Guid?>("row")) is { } r && r.Name != c.Remembered<string>("name"),
                DoItForMe = c =>
                {
                    if (c.Sheet?.PrimaryRow is { } r) r.Name = r.Name + " (renamed)";
                },
                DoItForMeText = "Rename it for me",
            },
            new TutorialStep
            {
                Title = "Make a subtask",
                Body = "Indent turns the selected task into a subtask of the row above, so it becomes its own small section. Outdent moves it back out.",
                Target = "Indent",
                OnEnter = c => c.Memory["levels"] = string.Join(",", c.Sheet?.Rows.Select(r => r.Level) ?? []),
                IsDone = c => string.Join(",", c.Sheet?.Rows.Select(r => r.Level) ?? []) != c.Remembered<string>("levels"),
                DoItForMe = c =>
                {
                    if (c.Sheet is not { } s) return;
                    // Indent the second task of a section (the first has no task above it to belong to).
                    var candidate = s.Rows.Where(r => !r.IsSection && !r.IsMilestone).Skip(1).FirstOrDefault();
                    if (candidate is null) return;
                    s.Select(candidate.Id);
                    s.Indent();
                },
                DoItForMeText = "Indent one for me",
            },
            new TutorialStep
            {
                Title = "Add a milestone",
                Body = "A milestone marks a key date, such as a delivery or a sign-off. It appears as a diamond.",
                Target = "AddMilestone",
                OnEnter = c => c.Memory["milestones"] = c.Sheet?.Rows.Count(r => r.IsMilestone) ?? 0,
                IsDone = c => (c.Sheet?.Rows.Count(r => r.IsMilestone) ?? 0) > c.Remembered<int>("milestones"),
                DoItForMe = c => c.Sheet?.AddMilestone(),
                DoItForMeText = "Add one for me",
            },
            new TutorialStep
            {
                Title = "Link tasks",
                Body = "Select two tasks (hold Ctrl) and click Link, so the second starts after the first finishes. Or drag from the end of one bar onto another.",
                Target = "Link",
                OnEnter = c => c.Memory["links"] = c.Workspace?.ActiveSheet?.LinkCount ?? 0,
                IsDone = c => (c.Sheet?.LinkCount ?? 0) > c.Remembered<int>("links"),
                DoItForMe = c =>
                {
                    if (c.Sheet is not { } s) return;
                    var unlinked = s.Rows.Where(r => !r.IsSection && r.PredecessorsText.Length == 0).Take(2).Select(r => r.Id).ToList();
                    if (unlinked.Count < 2) return;
                    s.SelectMany(unlinked);
                    s.LinkTasks();
                },
                DoItForMeText = "Link two for me",
            },
            new TutorialStep
            {
                Title = "Undo is always there",
                Body = "Made a mistake? Ctrl+Z undoes it and Ctrl+Y redoes it, one step at a time. Right-click a row for copy, paste, duplicate and delete.",
                Target = "Toolbar",
            },
        ],
    };

    // ------------------------------------------------------------------ 4. customising

    private static TutorialDefinition CreateCustomising() => new()
    {
        Id = Customising,
        Title = "Customising chart appearance",
        Description = "Themes, bar colours, fonts, sizes and what the chart shows. Uses the example project.",
        Length = "3 min",
        ProjectUse = TutorialProjectUse.ExampleProject,
        Steps =
        [
            new TutorialStep
            {
                Title = "Make it yours",
                Body = "Each chart has its own appearance, which is also what exports use. This tutorial uses the example project.",
                Placement = TutorialPlacement.Center,
            },
            new TutorialStep
            {
                Title = "Open Format",
                Body = "The Format panel holds everything about how the chart looks.",
                Target = "FormatButton",
                IsDone = c => c.Main.IsFormatPanelOpen,
                DoItForMe = c => c.Main.ShowInspector(InspectorTab.Format),
                DoItForMeText = "Open it for me",
            },
            new TutorialStep
            {
                Title = "Choose a theme",
                Body = "A theme sets the bar colours, background and text together. You can save your own changes as a new theme.",
                Target = "FormatThemes",
                Placement = TutorialPlacement.Left,
                OnEnter = c =>
                {
                    c.Main.ShowInspector(InspectorTab.Format);
                    c.Memory["theme"] = c.Sheet?.Format.ThemeId;
                },
                IsDone = c => c.Sheet is { } s && s.Format.ThemeId != c.Remembered<string>("theme"),
                DoItForMe = c =>
                {
                    if (c.Sheet is not { } s) return;
                    var other = s.Format.Themes.FirstOrDefault(t => t.Id != s.Format.ThemeId && !t.IsCustom);
                    if (other is not null) s.Format.ThemeId = other.Id;
                },
                DoItForMeText = "Choose one for me",
            },
            new TutorialStep
            {
                Title = "Colour a single bar",
                Body = "Select a task, then pick a colour under Appearance in its properties. Sections pass their colour on to their tasks.",
                Target = "InspectorAppearance",
                Placement = TutorialPlacement.Left,
                OnEnter = c =>
                {
                    c.Main.ShowInspector(InspectorTab.Task);
                    SelectFirstTask(c);
                    c.Memory["colours"] = string.Join(",", c.Sheet?.Rows.Select(r => r.OwnColorHex) ?? []);
                },
                IsDone = c => string.Join(",", c.Sheet?.Rows.Select(r => r.OwnColorHex) ?? []) != c.Remembered<string>("colours"),
                DoItForMe = c =>
                {
                    SelectFirstTask(c);
                    c.Sheet?.Inspector.SetColorCommand.Execute("#C2453D");
                },
                DoItForMeText = "Colour it for me",
            },
            new TutorialStep
            {
                Title = "Show or hide details",
                Body = "This menu turns chart elements on and off: dependency lines, progress, weekends, the today line, the critical path and the baseline.",
                Target = "ViewOptions",
            },
            new TutorialStep
            {
                Title = "Present it",
                Body = "Presentation mode (F5) hides the panels and editing tools so the chart fills the window. Press F5 or Esc to come back.",
                Target = "PresentButton",
                Placement = TutorialPlacement.Left,
            },
        ],
    };

    // ------------------------------------------------------------------ 5. exporting

    private static TutorialDefinition CreateExporting() => new()
    {
        Id = Exporting,
        Title = "Exporting a chart",
        Description = "Save the chart as PDF, PNG, JPEG or SVG, or the task list as Excel or CSV.",
        Length = "2 min",
        ProjectUse = TutorialProjectUse.AnyProject,
        Steps =
        [
            new TutorialStep
            {
                Title = "Exporting",
                Body = "Exports use the chart's own appearance, not the editor's, so they look the same on any computer.",
                Placement = TutorialPlacement.Center,
            },
            new TutorialStep
            {
                Title = "Open Export",
                Body = "Click Export (Ctrl+E). Pick a format on the left: PDF for printing and sharing, PNG or JPEG for slides and documents, SVG for scaling without blur, Excel or CSV for the data.",
                Target = "Export",
                OnEnter = c => c.Memory["exports"] = c.ExportsCompleted,
                IsDone = c => c.ExportsCompleted > c.Remembered<int>("exports"),
                DoItForMe = c => c.Main.ExportCommand.Execute(null),
                DoItForMeText = "Open Export for me",
            },
            new TutorialStep
            {
                Title = "Printing",
                Body = "Print (Ctrl+P) uses the same layout as PDF, with a preview of every page. Wide charts are split across pages in order.",
                Target = "Print",
            },
        ],
    };
}
