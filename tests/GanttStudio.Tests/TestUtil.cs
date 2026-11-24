using GanttStudio.Core.Model;

namespace GanttStudio.Tests;

internal static class D
{
    /// <summary>Shorthand date constructor: D.Of(2026, 3, 2).</summary>
    public static DateOnly Of(int y, int m, int d) => new(y, m, d);

    // 2026-03-02 is a Monday.
    public static readonly DateOnly Mon = new(2026, 3, 2);
}

internal static class SheetFactory
{
    public static TaskItem T(string name, int level = 0, TaskKind kind = TaskKind.Task, DateOnly? start = null, DateOnly? finish = null) =>
        new()
        {
            Name = name,
            Level = level,
            Kind = kind,
            Start = start ?? D.Mon,
            Finish = finish ?? start ?? D.Mon,
        };

    /// <summary>Builds a sheet from "name:level" specs, making rows with children sections.</summary>
    public static Sheet Outline(params string[] specs)
    {
        var sheet = new Sheet();
        foreach (var s in specs)
        {
            var parts = s.Split(':');
            var kind = parts.Length > 2 && parts[2] == "m" ? TaskKind.Milestone : TaskKind.Task;
            sheet.Tasks.Add(T(parts[0], int.Parse(parts[1]), kind));
        }
        GanttStudio.Core.Outline.OutlineOperations.Normalize(sheet);
        return sheet;
    }

    public static string Dump(Sheet sheet) =>
        string.Join(" | ", sheet.Tasks.Select(t => $"{t.Name}:{t.Level}"));

    public static Guid Id(Sheet sheet, string name) => sheet.Tasks.First(t => t.Name == name).Id;
}
