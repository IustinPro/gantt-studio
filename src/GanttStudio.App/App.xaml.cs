using System.IO;
using System.Windows;
using System.Windows.Threading;
using GanttStudio.App.Infrastructure;
using GanttStudio.App.Services;
using GanttStudio.App.Views.Dialogs;
using GanttStudio.Data;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;
using Microsoft.Win32;

namespace GanttStudio.App;

public partial class App : Application
{
    private MainViewModel? _main;
    private int _errorCount;

    /// <summary>Set when running the automated smoke test (CI).</summary>
    public static string? SmokeTestFolder { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? file = null;
        string? dataDir = null;
        for (var i = 0; i < e.Args.Length; i++)
        {
            var a = e.Args[i];
            if (a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length) SmokeTestFolder = e.Args[++i];
            else if (a.Equals("--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length) dataDir = e.Args[++i];
            else if (!a.StartsWith("--", StringComparison.Ordinal)) file = a;
        }
        if (SmokeTestFolder is not null) dataDir ??= Path.Combine(SmokeTestFolder, "appdata");
        dataDir ??= AppDatabase.DefaultFolder();

        Log.Initialize(Path.Combine(dataDir, "Logs"));
        Log.Info($"Starting {Core.AppInfo.Name} {Core.AppInfo.Version}");
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("Unhandled exception", args.ExceptionObject as Exception);
            _main?.EmergencySave();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };

        AppDatabase db;
        try
        {
            db = new AppDatabase(dataDir);
        }
        catch (Exception ex)
        {
            Log.Error("Could not open the application database", ex);
            MessageBox.Show($"{Core.AppInfo.Name} couldn't open its settings folder:\n\n{dataDir}\n\n{ex.Message}", Core.AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var services = new AppServices
        {
            Dialogs = SmokeTestFolder is null ? new WpfDialogService() : new Smoke.SmokeDialogService(),
            Files = new WpfFileDialogService(),
            Dispatcher = new WpfDispatcher(),
            Clipboard = new WpfClipboardService(),
            Shell = new WpfShellService(),
            Theme = new ThemeService(),
            Printer = new WpfPrintService(),
            Timers = new WpfTimerFactory(),
            Database = db,
            Background = new ThreadPoolRunner(),
            Diagnostics = new LogDiagnostics(),
        };
        _main = new MainViewModel(services);
        var window = new MainWindow(_main);
        MainWindow = window;
        _main.Initialize(file);
        window.Show();

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        if (SmokeTestFolder is not null) Smoke.SmokeTest.Start(window, _main, SmokeTestFolder);
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            Dispatcher.BeginInvoke(() => _main?.OnSystemThemeChanged());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        // Let a save or recovery copy that is being written finish before the process ends.
        _main?.WaitForPendingWrites(TimeSpan.FromSeconds(10));
        _main?.Dispose();
        Log.Info("Exit");
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        _main?.EmergencySave();
        e.Handled = true;
        if (SmokeTestFolder is not null)
        {
            Smoke.SmokeTest.Fail(e.Exception);
            return;
        }
        if (++_errorCount > 3)
        {
            MessageBox.Show("Too many errors occurred. Your work has been saved to a recovery file and will be offered the next time you start the application.",
                Core.AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        try
        {
            var dialog = new MessageDialog("Something went wrong",
                "An unexpected problem interrupted what you were doing. Your work is safe: a recovery copy has been saved.\n\n" +
                "If it keeps happening, the log file describes what went wrong.",
                MessageKind.Error,
                [new MessageDialog.ButtonSpec("Open log folder", "Btn.Secondary"), new MessageDialog.ButtonSpec("OK", "Btn.Primary", true, true)]);
            dialog.ShowModal(MainWindow);
            if (dialog.Result == 0 && Log.Folder is { } folder) _main?.Services.Shell.OpenWithDefaultApp(folder);
        }
        catch (Exception ex)
        {
            Log.Error("Could not show the error dialog", ex);
        }
    }
}
