using GanttStudio.Core;
using GanttStudio.Data;

namespace GanttStudio.ViewModels.Services;

/// <summary>Bundle of the services the view-models need. Built once by the app (or by tests).</summary>
public sealed class AppServices
{
    public required IDialogService Dialogs { get; init; }
    public required IFileDialogService Files { get; init; }
    public required IUiDispatcher Dispatcher { get; init; }
    public required IClipboardService Clipboard { get; init; }
    public required IShellService Shell { get; init; }
    public required IThemeService Theme { get; init; }
    public required IPrintService Printer { get; init; }
    public required ITimerFactory Timers { get; init; }
    public required AppDatabase Database { get; init; }
    public IClock Clock { get; init; } = SystemClock.Instance;
}
