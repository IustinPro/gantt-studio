namespace GanttStudio.ViewModels.Dialogs;

public sealed record Shortcut(string Keys, string Action, string Group);

/// <summary>Keyboard shortcuts (the single source for the help dialog and the app's key bindings).</summary>
public static class ShortcutReference
{
    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new("Ctrl+N", "New project", "File"),
        new("Ctrl+O", "Open project", "File"),
        new("Ctrl+S", "Save", "File"),
        new("Ctrl+Shift+S", "Save as", "File"),
        new("Ctrl+E", "Export", "File"),
        new("Ctrl+P", "Print preview", "File"),
        new("Ctrl+Z", "Undo", "Edit"),
        new("Ctrl+Y / Ctrl+Shift+Z", "Redo", "Edit"),
        new("Ctrl+C / Ctrl+X / Ctrl+V", "Copy, cut and paste rows", "Edit"),
        new("Ctrl+D", "Duplicate selected rows", "Edit"),
        new("Delete", "Delete selected rows", "Edit"),
        new("Ctrl+F", "Search tasks", "Edit"),
        new("Ctrl+H", "Find and replace", "Edit"),
        new("Ctrl+A", "Select all rows", "Edit"),
        new("Ctrl+Enter / Insert", "Add a task below the selection", "Tasks"),
        new("Enter", "Finish editing a cell", "Tasks"),
        new("Ctrl+Shift+Enter", "Add section", "Tasks"),
        new("Ctrl+M", "Add milestone", "Tasks"),
        new("F2", "Rename selected row", "Tasks"),
        new("Alt+Shift+Right", "Indent (make subtask)", "Tasks"),
        new("Alt+Shift+Left", "Outdent", "Tasks"),
        new("Alt+Shift+Up / Down", "Move rows up or down", "Tasks"),
        new("Ctrl+L", "Link selected tasks", "Tasks"),
        new("Ctrl+Shift+L", "Remove links", "Tasks"),
        new("Ctrl+Plus / Ctrl+Minus", "Zoom timeline in or out", "View"),
        new("Ctrl+Mouse wheel", "Zoom around the pointer", "View"),
        new("Shift+Mouse wheel", "Scroll the timeline sideways", "View"),
        new("Ctrl+0", "Fit the project in view", "View"),
        new("Ctrl+T", "Go to today", "View"),
        new("Ctrl+B", "Show or hide the sidebar", "View"),
        new("Ctrl+I", "Show or hide the properties panel", "View"),
        new("F11", "Full-screen chart", "View"),
        new("F5", "Presentation mode", "View"),
        new("F1", "Keyboard shortcuts", "Help"),
    ];
}

public sealed class AboutViewModel : DialogViewModel
{
    public override string Title => $"About {Core.AppInfo.Name}";
    public string AppName => Core.AppInfo.Name;
    public string Version => $"Version {Core.AppInfo.Version}";
    public string Description => "Plan projects as clear, well-structured Gantt charts — then export them as polished documents.";
    public IReadOnlyList<Shortcut> Shortcuts => ShortcutReference.All;
    public string DataFolder { get; init; } = string.Empty;
}

public sealed class ShortcutsViewModel : DialogViewModel
{
    public override string Title => "Keyboard shortcuts";
    public IReadOnlyList<IGrouping<string, Shortcut>> Groups => ShortcutReference.All.GroupBy(s => s.Group).ToList();
}
