namespace GanttStudio.ViewModels.Infrastructure;

/// <summary>A value with a display label for combo boxes.</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public static class Choices
{
    public static IReadOnlyList<Choice<Core.Model.WorkStatus>> Statuses { get; } =
        Enum.GetValues<Core.Model.WorkStatus>().Select(s => new Choice<Core.Model.WorkStatus>(s, Core.Model.EnumText.ToDisplay(s))).ToList();

    public static IReadOnlyList<Choice<Core.Model.TaskPriority>> Priorities { get; } =
        Enum.GetValues<Core.Model.TaskPriority>().Select(p => new Choice<Core.Model.TaskPriority>(p, Core.Model.EnumText.ToDisplay(p))).ToList();

    public static IReadOnlyList<Choice<Core.Model.DependencyType>> DependencyTypes { get; } =
        Enum.GetValues<Core.Model.DependencyType>().Select(t => new Choice<Core.Model.DependencyType>(t, $"{Core.Model.EnumText.ToDisplay(t)} ({Core.Model.EnumText.ToCode(t)})")).ToList();

    public static IReadOnlyList<Choice<Core.Model.TaskKind>> Kinds { get; } =
        Enum.GetValues<Core.Model.TaskKind>().Select(k => new Choice<Core.Model.TaskKind>(k, Core.Model.EnumText.ToDisplay(k))).ToList();

    public static IReadOnlyList<Choice<Core.Model.BarColorMode>> ColorModes { get; } =
        Enum.GetValues<Core.Model.BarColorMode>().Select(m => new Choice<Core.Model.BarColorMode>(m, Core.Model.EnumText.ToDisplay(m))).ToList();

    public static IReadOnlyList<Choice<Core.Model.BarLabelPosition>> LabelPositions { get; } =
    [
        new(Core.Model.BarLabelPosition.Right, "Beside the bar"),
        new(Core.Model.BarLabelPosition.Inside, "Inside the bar"),
        new(Core.Model.BarLabelPosition.None, "No labels"),
    ];

    public static IReadOnlyList<Choice<Core.Model.DurationMode>> DurationModes { get; } =
    [
        new(Core.Model.DurationMode.WorkingDays, "Working days"),
        new(Core.Model.DurationMode.CalendarDays, "Calendar days"),
    ];

    /// <summary>Width of the mini progress bar in the task table.</summary>
    public static double ProgressBarWidth => 30d;

    public static IReadOnlyList<string> FontFamilies { get; } = ["Segoe UI", "Segoe UI Variable Text", "Calibri", "Arial", "Verdana", "Bahnschrift", "Georgia", "Cambria", "Consolas"];
}
