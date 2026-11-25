namespace GanttStudio.ViewModels.Services;

/// <summary>
/// Runs slow work (saving, loading, exporting) away from the UI thread. Results come back to the
/// caller's context through <c>await</c>, so view-models stay single-threaded. Tests use
/// <see cref="InlineBackgroundRunner"/> so that everything completes synchronously.
/// </summary>
public interface IBackgroundRunner
{
    Task<T> Run<T>(Func<T> work);
    Task Run(Action work);
}

/// <summary>Runs work on the thread pool.</summary>
public sealed class ThreadPoolRunner : IBackgroundRunner
{
    public Task<T> Run<T>(Func<T> work) => Task.Run(work);
    public Task Run(Action work) => Task.Run(work);
}

/// <summary>Runs work immediately on the calling thread (tests, smoke checks).</summary>
public sealed class InlineBackgroundRunner : IBackgroundRunner
{
    public Task<T> Run<T>(Func<T> work)
    {
        try
        {
            return Task.FromResult(work());
        }
        catch (Exception ex)
        {
            return Task.FromException<T>(ex);
        }
    }

    public Task Run(Action work)
    {
        try
        {
            work();
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            return Task.FromException(ex);
        }
    }
}

/// <summary>
/// Records problems for diagnosis. Users see short, plain messages; the full details
/// (exception type, message, stack trace) go here.
/// </summary>
public interface IDiagnostics
{
    void Info(string message);
    void Error(string message, Exception? exception = null);

    /// <summary>Folder containing the log files, if any (offered to users after an error).</summary>
    string? LogFolder { get; }
}

/// <summary>Keeps the most recent entries in memory (default; tests inspect it).</summary>
public sealed class MemoryDiagnostics : IDiagnostics
{
    private readonly List<string> _entries = [];

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_entries) return _entries.ToList();
        }
    }

    public string? LogFolder => null;

    public void Info(string message) => Add("INFO " + message);

    public void Error(string message, Exception? exception = null) =>
        Add("ERROR " + message + (exception is null ? string.Empty : $" ({exception.GetType().Name}: {exception.Message})"));

    private void Add(string line)
    {
        lock (_entries)
        {
            _entries.Add(line);
            if (_entries.Count > 500) _entries.RemoveAt(0);
        }
    }
}
