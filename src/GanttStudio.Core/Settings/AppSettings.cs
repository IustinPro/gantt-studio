using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;

namespace GanttStudio.Core.Settings;

public enum AppThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>Default options for the export dialog.</summary>
public sealed record ExportDefaults
{
    public string Format { get; init; } = "pdf";
    public int Dpi { get; init; } = 200;
    public string PageSize { get; init; } = "A4";
    public bool Landscape { get; init; } = true;
    public string Background { get; init; } = "theme"; // theme | white | transparent | custom
    public string? CustomBackground { get; init; }
    public bool IncludeLegend { get; init; } = true;
    public bool IncludeFooter { get; init; } = true;
    public bool IncludeTitle { get; init; } = true;
    public bool IncludeNotes { get; init; }
    public bool IncludeTable { get; init; } = true;
}

/// <summary>Application-wide preferences (not stored in project files).</summary>
public sealed record AppSettings
{
    public AppThemeMode Theme { get; init; } = AppThemeMode.System;
    public string DefaultDateFormat { get; init; } = "dd/MM/yyyy";
    public string DefaultWorkingDaysMask { get; init; } = "0111110";
    public DurationMode DefaultDurationMode { get; init; } = DurationMode.WorkingDays;
    public int DefaultTaskDuration { get; init; } = 5;
    public string DefaultChartThemeId { get; init; } = "studio";
    public string? DefaultProjectLocation { get; init; }
    public int AutosaveIntervalMinutes { get; init; } = 2;

    /// <summary>When true autosave also writes to the project file (in addition to the recovery copy).</summary>
    public bool AutosaveToProjectFile { get; init; }
    public StartEditBehavior StartEditBehavior { get; init; } = StartEditBehavior.KeepDuration;
    public DurationEditBehavior DurationEditBehavior { get; init; } = DurationEditBehavior.AdjustFinish;
    public bool AutoScheduleNewProjects { get; init; } = true;
    public bool ShowSidebar { get; init; } = true;
    public bool ShowInspector { get; init; } = true;
    public bool ReopenLastProject { get; init; }
    public ExportDefaults Export { get; init; } = new();

    /// <summary>Width of the project and sheets panel, in device-independent pixels.</summary>
    public double SidebarWidth { get; init; } = DefaultSidebarWidth;

    /// <summary>Width of the properties panel, in device-independent pixels.</summary>
    public double InspectorWidth { get; init; } = DefaultInspectorWidth;

    /// <summary>Comma-separated ids of the tutorials the user has finished.</summary>
    public string CompletedTutorials { get; init; } = string.Empty;

    /// <summary>True once the user has closed the "take the tutorial" card on the start screen.</summary>
    public bool TutorialCardDismissed { get; init; }

    public const double DefaultSidebarWidth = 228;
    public const double DefaultInspectorWidth = 320;
    public const double MinSidebarWidth = 180;
    public const double MaxSidebarWidth = 420;
    public const double MinInspectorWidth = 272;
    public const double MaxInspectorWidth = 520;

    public bool HasCompletedTutorial(string id) =>
        CompletedTutorials.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(id, StringComparer.Ordinal);

    public AppSettings WithCompletedTutorial(string id) => HasCompletedTutorial(id) ? this
        : this with { CompletedTutorials = string.IsNullOrEmpty(CompletedTutorials) ? id : CompletedTutorials + "," + id };

    /// <summary>Window placement "left,top,width,height,maximized".</summary>
    public string? WindowPlacement { get; init; }

    public static string DefaultDocumentsFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AppInfo.StorageFolderName);

    public string EffectiveProjectLocation =>
        string.IsNullOrWhiteSpace(DefaultProjectLocation) ? DefaultDocumentsFolder() : DefaultProjectLocation!;

    public AppSettings Normalized() => this with
    {
        DefaultTaskDuration = Math.Clamp(DefaultTaskDuration, 1, 365),
        AutosaveIntervalMinutes = Math.Clamp(AutosaveIntervalMinutes, 0, 60),
        DefaultDateFormat = Text.DateFormats.IsValidFormat(DefaultDateFormat) ? DefaultDateFormat : "dd/MM/yyyy",
        DefaultWorkingDaysMask = DefaultWorkingDaysMask is { Length: 7 } m && m.All(c => c is '0' or '1') ? m : "0111110",
        Export = Export ?? new ExportDefaults(),
        SidebarWidth = double.IsFinite(SidebarWidth) ? Math.Clamp(SidebarWidth, MinSidebarWidth, MaxSidebarWidth) : DefaultSidebarWidth,
        InspectorWidth = double.IsFinite(InspectorWidth) ? Math.Clamp(InspectorWidth, MinInspectorWidth, MaxInspectorWidth) : DefaultInspectorWidth,
        CompletedTutorials = CompletedTutorials ?? string.Empty,
    };
}
