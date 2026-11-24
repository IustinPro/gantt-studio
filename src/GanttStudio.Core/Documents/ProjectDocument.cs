using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;

namespace GanttStudio.Core.Documents;

public enum DocumentChangeKind
{
    /// <summary>A normal edit made through <see cref="ProjectDocument.Execute"/>.</summary>
    Edit,
    /// <summary>The whole project instance was replaced (undo, redo, reload).</summary>
    Replaced,
    /// <summary>View state (zoom, collapsed sections, column widths) changed. Not undoable.</summary>
    View,
    /// <summary>The document was saved or its path changed.</summary>
    Saved,
}

public sealed class DocumentChangedEventArgs(DocumentChangeKind kind, string? description) : EventArgs
{
    public DocumentChangeKind Kind { get; } = kind;
    public string? Description { get; } = description;
}

/// <summary>
/// An open project: the model plus undo history, dirty tracking and cached analysis.
/// All edits go through <see cref="Execute"/>, which snapshots the model for undo,
/// applies the change, recalculates the schedule and raises <see cref="Changed"/>.
/// </summary>
public sealed class ProjectDocument
{
    private readonly IClock _clock;
    private readonly Dictionary<Guid, (long Version, DateOnly Today, SheetAnalysis Analysis)> _analysisCache = new();
    private long _stateCounter;
    private long _currentStateId;
    private long _savedStateId;

    public ProjectDocument(Project project, string? filePath = null, IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
        Project = project;
        FilePath = filePath;
        if (Project.Sheets.Count == 0) Project.Sheets.Add(new Sheet { Name = "Plan" });
        foreach (var s in Project.Sheets) s.Chart.Normalize();
        ScheduleEngine.RecalculateAll(Project);
        _currentStateId = _savedStateId = NextStateId();
    }

    public Project Project { get; private set; }
    public string? FilePath { get; private set; }
    public UndoHistory History { get; } = new();
    public IClock Clock => _clock;

    /// <summary>Incremented on every change (edit, undo, redo, view change).</summary>
    public long Version { get; private set; }

    /// <summary>True when there are edits that have not been saved.</summary>
    public bool IsDirty => _currentStateId != _savedStateId;

    /// <summary>True when only view state (zoom, collapse...) changed since the last save.</summary>
    public bool HasUnsavedViewChanges { get; private set; }

    /// <summary>Sheet that was active when the last undo/redo happened, so the UI can switch to it.</summary>
    public Guid? LastRestoredSheetId { get; private set; }

    /// <summary>Optional hook the UI sets so undo snapshots remember which sheet was active.</summary>
    public Func<Guid?>? ActiveSheetProvider { get; set; }

    public DateTime? LastSavedUtc { get; private set; }

    public event EventHandler<DocumentChangedEventArgs>? Changed;

    private long NextStateId() => ++_stateCounter;

    /// <summary>
    /// Applies an undoable edit. If the mutation throws, the project is restored and the
    /// exception propagates. Edits with the same <paramref name="coalesceKey"/> made in quick
    /// succession (e.g. dragging a slider) merge into a single undo step.
    /// </summary>
    public void Execute(string description, Action<Project> mutation, string? coalesceKey = null)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        var now = _clock.UtcNow;
        var coalesced = History.TryCoalesce(coalesceKey, now);
        var snapshot = Project.Clone();
        try
        {
            mutation(Project);
            ScheduleEngine.RecalculateAll(Project);
        }
        catch
        {
            Project = snapshot;
            Version++;
            _analysisCache.Clear();
            Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Replaced, null));
            throw;
        }

        if (!coalesced)
            History.Push(new UndoHistory.Entry(description, snapshot, _currentStateId, coalesceKey, now, ActiveSheetProvider?.Invoke()));
        Project.ModifiedUtc = now;
        _currentStateId = NextStateId();
        Version++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Edit, description));
    }

    /// <summary>
    /// Applies a non-undoable view change (zoom, collapsed state, column widths). These are
    /// saved with the project but do not mark it as having unsaved edits.
    /// </summary>
    public void ApplyViewChange(Action<Project> change)
    {
        change(Project);
        HasUnsavedViewChanges = true;
        Version++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.View, null));
    }

    public bool Undo()
    {
        var entry = History.PopUndo();
        if (entry is null) return false;
        var current = Project;
        History.PushRedo(entry with { Snapshot = current, StateId = _currentStateId, ActiveSheetId = ActiveSheetProvider?.Invoke() ?? entry.ActiveSheetId });
        Restore(entry.Snapshot, entry.StateId, entry.ActiveSheetId);
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Replaced, "Undo " + entry.Description));
        return true;
    }

    public bool Redo()
    {
        var entry = History.PopRedo();
        if (entry is null) return false;
        History.PushUndoKeepRedo(entry with { Snapshot = Project, StateId = _currentStateId, CoalesceKey = null });
        Restore(entry.Snapshot, entry.StateId, entry.ActiveSheetId);
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Replaced, "Redo " + entry.Description));
        return true;
    }

    private void Restore(Project snapshot, long stateId, Guid? activeSheetId)
    {
        // Keep view state (zoom, collapse, column widths) from the current model so undo
        // doesn't unexpectedly jump the view around.
        foreach (var sheet in snapshot.Sheets)
        {
            var live = Project.FindSheet(sheet.Id);
            if (live is null) continue;
            sheet.Chart.PixelsPerDay = live.Chart.PixelsPerDay;
            sheet.Chart.TableWidth = live.Chart.TableWidth;
            foreach (var col in sheet.Chart.Columns)
                if (live.Chart.Columns.FirstOrDefault(c => c.Key == col.Key) is { } liveCol) col.Width = liveCol.Width;
            var liveCollapsed = live.Tasks.ToDictionary(t => t.Id, t => t.IsCollapsed);
            foreach (var t in sheet.Tasks)
                if (liveCollapsed.TryGetValue(t.Id, out var collapsed)) t.IsCollapsed = collapsed;
        }
        Project = snapshot;
        _currentStateId = stateId;
        LastRestoredSheetId = activeSheetId;
        _analysisCache.Clear();
        Version++;
    }

    /// <summary>Called by the persistence layer after a successful save.</summary>
    public void MarkSaved(string filePath)
    {
        FilePath = filePath;
        _savedStateId = _currentStateId;
        HasUnsavedViewChanges = false;
        LastSavedUtc = _clock.UtcNow;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Saved, null));
    }

    /// <summary>Marks the document as modified without an undo entry (e.g. restored from recovery).</summary>
    public void MarkDirty()
    {
        _currentStateId = NextStateId();
        Version++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Edit, null));
    }

    /// <summary>Analysis for a sheet, cached per document version and day.</summary>
    public SheetAnalysis GetAnalysis(Sheet sheet)
    {
        var today = _clock.Today;
        if (_analysisCache.TryGetValue(sheet.Id, out var cached) && cached.Version == Version && cached.Today == today)
            return cached.Analysis;
        var analysis = SheetAnalyzer.Analyze(Project, sheet, today);
        _analysisCache[sheet.Id] = (Version, today, analysis);
        return analysis;
    }

    public ProjectStatistics GetProjectStatistics() =>
        ProjectStatistics.Combine(Project.Sheets.Select(s => GetAnalysis(s).Statistics));
}
