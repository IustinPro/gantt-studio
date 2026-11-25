using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Tutorial;

/// <summary>Where the step card sits relative to the highlighted control.</summary>
public enum TutorialPlacement
{
    Below,
    Above,
    Left,
    Right,

    /// <summary>A centred card with no highlighted control (welcome and completion steps).</summary>
    Center,
}

/// <summary>
/// One step of a guided tutorial. A step with <see cref="IsDone"/> waits for the user to do
/// something in the real application and moves on by itself once it is done; the user can
/// always press Next instead, or let <see cref="DoItForMe"/> perform the action.
/// </summary>
public sealed class TutorialStep
{
    public required string Title { get; init; }

    /// <summary>One to three short sentences.</summary>
    public required string Body { get; init; }

    /// <summary>Key of the control to highlight (see TutorialTarget in the app), or null.</summary>
    public string? Target { get; init; }

    public TutorialPlacement Placement { get; init; } = TutorialPlacement.Below;

    /// <summary>Runs when the step is shown (select a row, open a panel, remember the starting state).</summary>
    public Action<TutorialContext>? OnEnter { get; init; }

    /// <summary>When set, the step waits for this to become true and then advances.</summary>
    public Func<TutorialContext, bool>? IsDone { get; init; }

    /// <summary>Performs the step's action for the user.</summary>
    public Action<TutorialContext>? DoItForMe { get; init; }

    /// <summary>Label for <see cref="DoItForMe"/>, e.g. "Add it for me".</summary>
    public string DoItForMeText { get; init; } = "Do it for me";

    public bool IsAction => IsDone is not null;
}

/// <summary>A complete tutorial: a title for the Learn window plus its steps.</summary>
public sealed class TutorialDefinition
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }

    /// <summary>Rough length, e.g. "5 min".</summary>
    public required string Length { get; init; }
    public required IReadOnlyList<TutorialStep> Steps { get; init; }

    /// <summary>
    /// The tutorial works on the example project (opened unsaved) so that it never changes the
    /// user's own projects. Tours that only look around use the open project if there is one.
    /// </summary>
    public TutorialProjectUse ProjectUse { get; init; } = TutorialProjectUse.None;
}

public enum TutorialProjectUse
{
    /// <summary>The tutorial creates or opens what it needs itself.</summary>
    None,

    /// <summary>Uses the open project for looking around (nothing is changed); opens the example if none is open.</summary>
    AnyProject,

    /// <summary>Changes things, so it always works on the unsaved example project.</summary>
    ExampleProject,
}

/// <summary>State shared by the steps of a running tutorial.</summary>
public sealed class TutorialContext(MainViewModel main)
{
    public MainViewModel Main { get; } = main;
    public WorkspaceViewModel? Workspace => Main.Workspace;
    public SheetViewModel? Sheet => Main.Workspace?.ActiveSheet;

    /// <summary>The project file this tutorial created, offered for deletion at the end.</summary>
    public string? CreatedProjectPath { get; set; }

    /// <summary>Workspace session that was open when a step began (to notice a new project).</summary>
    public Guid? SessionAtStepStart { get; set; }

    /// <summary>Set when an export finishes while the tutorial runs.</summary>
    public int ExportsCompleted { get; set; }

    /// <summary>Scratch values steps remember when they start (dates, theme, zoom…).</summary>
    public Dictionary<string, object?> Memory { get; } = new(StringComparer.Ordinal);

    public T? Remembered<T>(string key) => Memory.TryGetValue(key, out var v) && v is T t ? t : default;
}
