using GanttStudio.Core;
using GanttStudio.Core.Settings;
using GanttStudio.Data;
using GanttStudio.Export;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.Tests.ViewModels;

internal sealed class FakeDialogs : IDialogService
{
    public bool ConfirmResult { get; set; } = true;
    public SaveChangesChoice SaveChoice { get; set; } = SaveChangesChoice.DontSave;
    public Queue<string?> PromptAnswers { get; } = new();
    public Func<object, bool>? OnDialog { get; set; }
    public List<string> Messages { get; } = [];
    public List<string> Confirms { get; } = [];
    public List<object> Dialogs { get; } = [];

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info) => Messages.Add($"{title}: {message}");

    public bool Confirm(string title, string message, string confirmText = "OK", bool destructive = false)
    {
        Confirms.Add(title);
        return ConfirmResult;
    }

    public SaveChangesChoice AskSaveChanges(string projectName) => SaveChoice;

    public string? Prompt(string title, string label, string initialValue, Func<string, string?>? validate = null) =>
        PromptAnswers.Count > 0 ? PromptAnswers.Dequeue() : initialValue;

    public bool ShowDialog(object viewModel)
    {
        Dialogs.Add(viewModel);
        return OnDialog?.Invoke(viewModel) ?? false;
    }
}

internal sealed class FakeFiles : IFileDialogService
{
    public string? NextOpen { get; set; }
    public string? NextSave { get; set; }
    public string? NextExport { get; set; }
    public string? OpenProject(string? initialFolder) => NextOpen;
    public string? SaveProject(string suggestedFileName, string? initialFolder) => NextSave;
    public string? SaveExport(string suggestedFileName, string extension, string filterName, string? initialFolder) => NextExport;
    public string? PickFolder(string? initialFolder, string title) => initialFolder;
}

internal sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

internal sealed class FakeClipboard : IClipboardService
{
    public string? Text { get; private set; }
    public void SetText(string text) => Text = text;
}

internal sealed class FakeShell : IShellService
{
    public List<string> Opened { get; } = [];
    public void OpenWithDefaultApp(string path) => Opened.Add(path);
    public void ShowInExplorer(string path) { }

    public bool MoveToRecycleBin(string path)
    {
        File.Delete(path);
        return true;
    }
}

internal sealed class FakeTheme : IThemeService
{
    public bool IsDark { get; private set; }

    public bool Apply(AppThemeMode mode)
    {
        IsDark = mode == AppThemeMode.Dark;
        return IsDark;
    }
}

internal sealed class FakePrinter : IPrintService
{
    public int PagesPrinted { get; private set; }

    public bool Print(IReadOnlyList<ExportPage> pages, string jobName)
    {
        PagesPrinted += pages.Count;
        return true;
    }
}

internal sealed class FakeTimer(Action tick) : IUiTimer
{
    public TimeSpan Interval { get; set; }
    public bool Running { get; private set; }
    public void Start() => Running = true;
    public void Stop() => Running = false;
    public void Dispose() => Running = false;
    public void Fire() => tick();
}

internal sealed class FakeTimers : ITimerFactory
{
    public List<FakeTimer> Created { get; } = [];

    public IUiTimer Create(TimeSpan interval, Action tick, bool repeat = true)
    {
        var t = new FakeTimer(tick) { Interval = interval };
        Created.Add(t);
        return t;
    }
}

/// <summary>A fully wired MainViewModel with fakes and a temporary data folder.</summary>
internal sealed class TestApp : IDisposable
{
    public string Folder { get; }
    public FakeDialogs Dialogs { get; } = new();
    public FakeFiles Files { get; } = new();
    public FakeClipboard Clipboard { get; } = new();
    public FakeShell Shell { get; } = new();
    public FakePrinter Printer { get; } = new();
    public FakeTimers Timers { get; } = new();
    public FixedClock Clock { get; } = new(new DateOnly(2026, 3, 2)); // a Monday
    public MainViewModel Main { get; }
    public AppDatabase Db { get; }
    public MemoryDiagnostics Diagnostics { get; } = new();

    /// <param name="background">Where slow work runs (inline by default).</param>
    /// <param name="dataFolder">Reuse another session's folder (to test recovery after a crash).</param>
    public TestApp(IBackgroundRunner? background = null, string? dataFolder = null)
    {
        Folder = dataFolder ?? Path.Combine(Path.GetTempPath(), "gs-vm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        Db = new AppDatabase(Path.Combine(Folder, "appdata"));
        if (dataFolder is null) // a reused folder keeps the settings of the earlier session
            Db.SaveSettings(new AppSettings { DefaultProjectLocation = Path.Combine(Folder, "projects"), AutosaveIntervalMinutes = 2 });
        Main = new MainViewModel(new AppServices
        {
            Dialogs = Dialogs,
            Files = Files,
            Dispatcher = new ImmediateDispatcher(),
            Clipboard = Clipboard,
            Shell = Shell,
            Theme = new FakeTheme(),
            Printer = Printer,
            Timers = Timers,
            Database = Db,
            Clock = Clock,
            Background = background ?? new InlineBackgroundRunner(),
            Diagnostics = Diagnostics,
        });
        Main.Initialize();
    }

    public string PathFor(string name) => System.IO.Path.Combine(Folder, name);

    public void Dispose()
    {
        Main.Dispose();
        try { Directory.Delete(Folder, true); } catch { /* ignore */ }
    }
}
