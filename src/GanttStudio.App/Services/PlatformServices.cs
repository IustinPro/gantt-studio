using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using GanttStudio.App.Infrastructure;
using GanttStudio.Core;
using GanttStudio.ViewModels.Services;
using Microsoft.Win32;

namespace GanttStudio.App.Services;

public sealed class WpfDispatcher : IUiDispatcher
{
    public void Post(Action action) =>
        Application.Current?.Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
}

public sealed class WpfClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        // The clipboard can be briefly locked by other applications; retry a few times.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return;
            }
            catch (COMException) when (attempt < 4)
            {
                Thread.Sleep(40);
            }
        }
    }
}

public sealed class WpfShellService : IShellService
{
    public void OpenWithDefaultApp(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open {path}", ex);
        }
    }

    public void ShowInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not show {path}", ex);
        }
    }

    public bool MoveToRecycleBin(string path)
    {
        try
        {
            return NativeMethods.MoveToRecycleBin(path);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not recycle {path}", ex);
            return false;
        }
    }
}

public sealed class WpfTimer : IUiTimer
{
    private readonly DispatcherTimer _timer;

    public WpfTimer(TimeSpan interval, Action tick, bool repeat)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = interval };
        _timer.Tick += (_, _) =>
        {
            if (!repeat) _timer.Stop();
            try
            {
                tick();
            }
            catch (Exception ex)
            {
                Log.Error("Timer callback failed", ex);
            }
        };
    }

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();
    public void Dispose() => _timer.Stop();
}

public sealed class WpfTimerFactory : ITimerFactory
{
    public IUiTimer Create(TimeSpan interval, Action tick, bool repeat = true) => new WpfTimer(interval, tick, repeat);
}

public sealed class WpfFileDialogService : IFileDialogService
{
    private static string Filter => $"{AppInfo.ProjectFileDescription} (*{AppInfo.ProjectFileExtension})|*{AppInfo.ProjectFileExtension}|All files (*.*)|*.*";

    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    private static string? ExistingFolder(string? folder) => !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) ? folder : null;

    public string? OpenProject(string? initialFolder)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open project",
            Filter = Filter,
            InitialDirectory = ExistingFolder(initialFolder) ?? string.Empty,
            CheckFileExists = true,
        };
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? SaveProject(string suggestedFileName, string? initialFolder)
    {
        var folder = ExistingFolder(initialFolder);
        if (folder is null && initialFolder is not null)
        {
            try
            {
                Directory.CreateDirectory(initialFolder);
                folder = initialFolder;
            }
            catch
            {
                // fall back to the dialog's default folder
            }
        }
        var dlg = new SaveFileDialog
        {
            Title = "Save project",
            Filter = Filter,
            FileName = suggestedFileName,
            DefaultExt = AppInfo.ProjectFileExtension,
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = folder ?? string.Empty,
        };
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? SaveExport(string suggestedFileName, string extension, string filterName, string? initialFolder)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export",
            Filter = $"{filterName} (*{extension})|*{extension}",
            FileName = suggestedFileName,
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = ExistingFolder(initialFolder) ?? string.Empty,
        };
        return dlg.ShowDialog(Owner) == true ? dlg.FileName : null;
    }

    public string? PickFolder(string? initialFolder, string title)
    {
        var dlg = new OpenFolderDialog { Title = title, InitialDirectory = ExistingFolder(initialFolder) ?? string.Empty };
        return dlg.ShowDialog(Owner) == true ? dlg.FolderName : null;
    }
}
