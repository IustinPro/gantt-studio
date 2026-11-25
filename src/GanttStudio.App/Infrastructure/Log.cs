using System.IO;
using System.Text;

namespace GanttStudio.App.Infrastructure;

/// <summary>Minimal file logger (one file per day, old files pruned).</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _folder;

    public static void Initialize(string folder)
    {
        _folder = folder;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var f in new DirectoryInfo(folder).GetFiles("*.log").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-14)))
                f.Delete();
        }
        catch
        {
            // logging must never break the app
        }
    }

    public static string? Folder => _folder;

    public static string? CurrentFile => _folder is null ? null : Path.Combine(_folder, $"app-{DateTime.Now:yyyyMMdd}.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        var file = CurrentFile;
        if (file is null) return;
        try
        {
            lock (Gate)
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch
        {
            // ignore
        }
    }
}

/// <summary>Sends view-model diagnostics to the log file.</summary>
public sealed class LogDiagnostics : ViewModels.Services.IDiagnostics
{
    public string? LogFolder => Log.Folder;
    public void Info(string message) => Log.Info(message);
    public void Error(string message, Exception? exception = null) => Log.Error(message, exception);
}
