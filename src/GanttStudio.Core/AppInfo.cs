namespace GanttStudio.Core;

/// <summary>
/// Central branding and identity constants. Rename the application by changing
/// the values here (and ProductDisplayName in Directory.Build.props).
/// </summary>
public static class AppInfo
{
    /// <summary>Display name shown in title bars, dialogs and exported documents.</summary>
    public const string Name = "Gantt Studio";

    /// <summary>Folder name used under %LOCALAPPDATA% and Documents.</summary>
    public const string StorageFolderName = "Gantt Studio";

    /// <summary>File extension (including the dot) of project files.</summary>
    public const string ProjectFileExtension = ".gantt";

    /// <summary>Human readable description of the project file type.</summary>
    public const string ProjectFileDescription = Name + " project";

    /// <summary>Application version as a display string.</summary>
    public static string Version =>
        typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
}
