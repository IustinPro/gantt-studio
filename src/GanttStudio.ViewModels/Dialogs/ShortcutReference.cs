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
        new("Ctrl+P", "Print", "File"),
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
        new("Ctrl+B", "Show or hide the project panel", "View"),
        new("Ctrl+I", "Show or hide the properties panel", "View"),
        new("F11", "Full-screen chart", "View"),
        new("F5", "Presentation mode", "View"),
        new("Esc", "Leave presentation mode or full screen", "View"),
        new("F1", "Keyboard shortcuts", "Help"),
    ];
}

/// <summary>A piece of software Gantt Studio is built with, shown in the credits.</summary>
public sealed record CreditItem(string Name, string Detail, string Licence, string Url);

public sealed partial class AboutViewModel : DialogViewModel
{
    public const string RepositoryUrl = "https://github.com/IustinPro/gantt-studio";
    public const string LicenceUrl = RepositoryUrl + "/blob/main/LICENSE";
    public const string NoticesUrl = RepositoryUrl + "/blob/main/THIRD-PARTY-NOTICES.md";

    private readonly Services.IShellService? _shell;

    public AboutViewModel(Services.IShellService? shell = null) => _shell = shell;

    public override string Title => $"About {Core.AppInfo.Name}";
    public string AppName => Core.AppInfo.Name;
    public string Version => $"Version {Core.AppInfo.Version}";
    public string Description => "Create and customise Gantt charts, and export them as PDF, images or spreadsheets.";
    public string Copyright => "Copyright © 2026 the Gantt Studio contributors.";

    /// <summary>What the licence (MIT with the Commons Clause) allows, in plain words.</summary>
    public string LicenceSummary =>
        "Free to use for any purpose, including work and client projects, and free to copy, change and share. " +
        "Selling it, or charging for a product or service that is mainly Gantt Studio, is not allowed. " +
        "To ask for permission, get in touch through the GitHub page.";
    public string RepositoryText => RepositoryUrl.Replace("https://", string.Empty, StringComparison.Ordinal);
    public IReadOnlyList<Shortcut> Shortcuts => ShortcutReference.All;
    public string DataFolder { get; init; } = string.Empty;

    /// <summary>Third-party software included in the application, with their licences.</summary>
    public IReadOnlyList<CreditItem> Credits { get; } =
    [
        new(".NET and WPF", "Runtime and user-interface framework, by Microsoft and the .NET Foundation", "MIT", "https://github.com/dotnet/wpf"),
        new("SkiaSharp", "2D drawing for the chart and exports, by Microsoft", "MIT", "https://github.com/mono/SkiaSharp"),
        new("Skia", "Graphics engine used by SkiaSharp, by Google", "BSD 3-Clause", "https://skia.org"),
        new("CommunityToolkit.Mvvm", "Application structure helpers, by the .NET Foundation", "MIT", "https://github.com/CommunityToolkit/dotnet"),
        new("Microsoft.Data.Sqlite", "Project file storage, by the .NET Foundation", "MIT", "https://github.com/dotnet/efcore"),
        new("SQLitePCLRaw", "SQLite bindings for .NET, by Eric Sink", "Apache 2.0", "https://github.com/ericsink/SQLitePCL.raw"),
        new("SQLite", "The database engine inside every .gantt file", "Public domain", "https://sqlite.org"),
        new("Segoe Fluent Icons", "Interface icons, provided by Windows (not included in the app)", "Windows font", "https://learn.microsoft.com/windows/apps/design/style/segoe-fluent-icons-font"),
    ];

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenLink(string? url)
    {
        if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            _shell?.OpenWithDefaultApp(url);
    }
}

public sealed class ShortcutsViewModel : DialogViewModel
{
    public override string Title => "Keyboard shortcuts";
    public IReadOnlyList<IGrouping<string, Shortcut>> Groups => ShortcutReference.All.GroupBy(s => s.Group).ToList();
}
