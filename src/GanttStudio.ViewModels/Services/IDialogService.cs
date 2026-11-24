namespace GanttStudio.ViewModels.Services;

public enum SaveChangesChoice
{
    Save,
    DontSave,
    Cancel,
}

public enum MessageKind
{
    Info,
    Warning,
    Error,
}

/// <summary>Modal UI requested by view-models. Implemented by the WPF app (and by fakes in tests).</summary>
public interface IDialogService
{
    void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info);

    /// <summary>Asks a yes/no question. <paramref name="destructive"/> styles the confirm button as dangerous.</summary>
    bool Confirm(string title, string message, string confirmText = "OK", bool destructive = false);

    SaveChangesChoice AskSaveChanges(string projectName);

    /// <summary>Simple single-line text prompt. Returns null when cancelled.</summary>
    string? Prompt(string title, string label, string initialValue, Func<string, string?>? validate = null);

    /// <summary>Shows a dialog for the given view-model (the app maps view-model types to windows).</summary>
    bool ShowDialog(object viewModel);
}

/// <summary>File system pickers.</summary>
public interface IFileDialogService
{
    string? OpenProject(string? initialFolder);
    string? SaveProject(string suggestedFileName, string? initialFolder);
    string? SaveExport(string suggestedFileName, string extension, string filterName, string? initialFolder);
    string? PickFolder(string? initialFolder, string title);
}

/// <summary>Posts work to the UI thread after the current input has been processed.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

public interface IClipboardService
{
    void SetText(string text);
}

/// <summary>Operating system integration.</summary>
public interface IShellService
{
    void OpenWithDefaultApp(string path);
    void ShowInExplorer(string path);

    /// <summary>Moves a file to the recycle bin (or deletes it where unsupported). Returns false on failure.</summary>
    bool MoveToRecycleBin(string path);
}

public interface IThemeService
{
    /// <summary>Applies the application theme and returns whether the effective theme is dark.</summary>
    bool Apply(Core.Settings.AppThemeMode mode);
    bool IsDark { get; }
}

public interface IPrintService
{
    /// <summary>Shows the system print dialog and prints the pages. Returns false when cancelled.</summary>
    bool Print(IReadOnlyList<Export.ExportPage> pages, string jobName);
}

public interface IUiTimer : IDisposable
{
    TimeSpan Interval { get; set; }
    void Start();
    void Stop();
}

public interface ITimerFactory
{
    IUiTimer Create(TimeSpan interval, Action tick, bool repeat = true);
}
