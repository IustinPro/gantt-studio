namespace GanttStudio.Core.Model;

/// <summary>What a row in the plan represents.</summary>
public enum TaskKind
{
    /// <summary>A unit of work with a start and finish date.</summary>
    Task = 0,
    /// <summary>A grouping row (summary). Its dates and progress roll up from its children.</summary>
    Section = 1,
    /// <summary>A zero-duration event shown as a diamond.</summary>
    Milestone = 2,
}

/// <summary>Workflow state of a task. Named WorkStatus to avoid clashing with System.Threading.Tasks.TaskStatus.</summary>
public enum WorkStatus
{
    NotStarted = 0,
    InProgress = 1,
    Completed = 2,
    OnHold = 3,
}

public enum TaskPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3,
}

/// <summary>The four classic precedence relationships.</summary>
public enum DependencyType
{
    /// <summary>Successor cannot start until the predecessor finishes.</summary>
    FinishToStart = 0,
    /// <summary>Successor cannot start until the predecessor starts.</summary>
    StartToStart = 1,
    /// <summary>Successor cannot finish until the predecessor finishes.</summary>
    FinishToFinish = 2,
    /// <summary>Successor cannot finish until the predecessor starts.</summary>
    StartToFinish = 3,
}

/// <summary>Whether durations and lags are counted in working days or calendar days.</summary>
public enum DurationMode
{
    WorkingDays = 0,
    CalendarDays = 1,
}

/// <summary>How bar colours are chosen.</summary>
public enum BarColorMode
{
    /// <summary>Each top-level section gets a palette colour; its children inherit it.</summary>
    BySection = 0,
    /// <summary>Colour comes from the task's category.</summary>
    ByCategory = 1,
    /// <summary>Colour reflects the task status.</summary>
    ByStatus = 2,
    /// <summary>All bars use the first palette colour.</summary>
    Single = 3,
}

public enum BarLabelPosition
{
    None = 0,
    Right = 1,
    Inside = 2,
}

/// <summary>Where a dragged block lands relative to the target row.</summary>
public enum DropPosition
{
    Before = 0,
    After = 1,
    Inside = 2,
}

public enum TaskSortKey
{
    StartDate = 0,
    FinishDate = 1,
    Name = 2,
    Priority = 3,
    Duration = 4,
}

public static class EnumText
{
    public static string ToDisplay(this WorkStatus s) => s switch
    {
        WorkStatus.NotStarted => "Not started",
        WorkStatus.InProgress => "In progress",
        WorkStatus.Completed => "Completed",
        WorkStatus.OnHold => "On hold",
        _ => s.ToString(),
    };

    public static string ToDisplay(this TaskPriority p) => p.ToString();

    public static string ToDisplay(this TaskKind k) => k switch
    {
        TaskKind.Task => "Task",
        TaskKind.Section => "Section",
        TaskKind.Milestone => "Milestone",
        _ => k.ToString(),
    };

    public static string ToDisplay(this DependencyType t) => t switch
    {
        DependencyType.FinishToStart => "Finish-to-start",
        DependencyType.StartToStart => "Start-to-start",
        DependencyType.FinishToFinish => "Finish-to-finish",
        DependencyType.StartToFinish => "Start-to-finish",
        _ => t.ToString(),
    };

    public static string ToCode(this DependencyType t) => t switch
    {
        DependencyType.FinishToStart => "FS",
        DependencyType.StartToStart => "SS",
        DependencyType.FinishToFinish => "FF",
        DependencyType.StartToFinish => "SF",
        _ => "FS",
    };

    public static string ToDisplay(this BarColorMode m) => m switch
    {
        BarColorMode.BySection => "By section",
        BarColorMode.ByCategory => "By category",
        BarColorMode.ByStatus => "By status",
        BarColorMode.Single => "Single colour",
        _ => m.ToString(),
    };

    public static string ToDisplay(this DurationMode m) => m == DurationMode.WorkingDays ? "Working days" : "Calendar days";
}
