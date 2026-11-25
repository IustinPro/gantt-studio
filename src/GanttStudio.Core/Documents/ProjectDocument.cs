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

public sealed class DocumentChangedEventArgs(DocumentChangeKind kind, string? description, bool layoutOnly = false) : EventArgs
{
    public DocumentChangeKind Kind { get; } = kind;
    public string? Description { get; } = description;

    /// <summary>
    /// A view change that affects only layout (zoom, column or table width): the rows, their
    /// order and the analysis are unchanged, so the editor only needs to redraw.
    /// </summary>
    public bool LayoutOnly { get; } = layoutOnly;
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

    /// <summary>Incremented when the project's content changes (edit, undo, redo), not for view changes.</summary>
    public long ContentVersion { get; private set; }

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
            EnsureUniqueIds(Project);
            ScheduleEngine.RecalculateAll(Project);
        }
        catch
        {
            Project = snapshot;
            Version++;
            ContentVersion++;
            _analysisCache.Clear();
            Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Replaced, null));
            throw;
        }

        if (!coalesced)
        {
            History.SizeLimit = UndoCapacityFor(Project);
            History.Push(new UndoHistory.Entry(description, snapshot, _currentStateId, coalesceKey, now, ActiveSheetProvider?.Invoke()));
        }
        Project.ModifiedUtc = now;
        _currentStateId = NextStateId();
        Version++;
        ContentVersion++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Edit, description));
    }

    /// <summary>
    /// Each undo step keeps a full copy of the project, so very large plans keep fewer steps to
    /// stay light on memory: about 150,000 rows of history in total, between 25 and 150 steps.
    /// </summary>
    public static int UndoCapacityFor(Project project)
    {
        var rows = Math.Max(1, project.Sheets.Sum(s => s.Tasks.Count));
        return Math.Clamp(150_000 / rows, 25, 150);
    }

    /// <summary>
    /// Row ids must be unique across the project (the file format enforces it, so a duplicate
    /// would make every later save fail). Repairs any duplicate an edit may have introduced.
    /// </summary>
    internal static int EnsureUniqueIds(Project project)
    {
        var seen = new HashSet<Guid>();
        var repaired = 0;
        foreach (var sheet in project.Sheets)
            foreach (var t in sheet.Tasks)
                if (!seen.Add(t.Id))
                {
                    t.Id = Guid.NewGuid();
                    seen.Add(t.Id);
                    repaired++;
                }
        return repaired;
    }

    /// <summary>
    /// Applies a non-undoable view change (zoom, collapsed state, column widths). These are
    /// saved with the project but do not mark it as having unsaved edits.
    /// </summary>
    /// <param name="layoutOnly">True when only sizes or zoom change (rows and their order stay the same).</param>
    public void ApplyViewChange(Action<Project> change, bool layoutOnly = false)
    {
        change(Project);
        HasUnsavedViewChanges = true;
        Version++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.View, null, layoutOnly));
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
        ContentVersion++;
    }

    /// <summary>Identifies the state captured for a save (see <see cref="CaptureForSave"/>).</summary>
    public readonly record struct SavePoint(long StateId, long Version);

    /// <summary>
    /// Takes a copy of the project to write in the background, plus the state it represents.
    /// Edits made while the copy is being written leave the document marked as unsaved.
    /// </summary>
    public (Project Snapshot, SavePoint Point) CaptureForSave() => (Project.Clone(), new SavePoint(_currentStateId, Version));

    /// <summary>Called by the persistence layer after a successful save of the current state.</summary>
    public void MarkSaved(string filePath) => MarkSaved(filePath, new SavePoint(_currentStateId, Version));

    /// <summary>Called after a snapshot taken with <see cref="CaptureForSave"/> was written successfully.</summary>
    public void MarkSaved(string filePath, SavePoint point)
    {
        FilePath = filePath;
        _savedStateId = point.StateId;
        if (point.Version == Version) HasUnsavedViewChanges = false;
        LastSavedUtc = _clock.UtcNow;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Saved, null));
    }

    /// <summary>Marks the document as modified without an undo entry (e.g. restored from recovery).</summary>
    public void MarkDirty()
    {
        _currentStateId = NextStateId();
        Version++;
        ContentVersion++;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Edit, null));
    }

    /// <summary>
    /// Analysis for a sheet, cached per content version and day. View changes (zoom, collapsing
    /// sections, column widths) don't affect the analysis, so they reuse the cached result.
    /// </summary>
    public SheetAnalysis GetAnalysis(Sheet sheet)
    {
        var today = _clock.Today;
        if (_analysisCache.TryGetValue(sheet.Id, out var cached) && cached.Version == ContentVersion && cached.Today == today)
            return cached.Analysis;
        var analysis = SheetAnalyzer.Analyze(Project, sheet, today);
        _analysisCache[sheet.Id] = (ContentVersion, today, analysis);
        return analysis;
    }

    public ProjectStatistics GetProjectStatistics() =>
        ProjectStatistics.Combine(Project.Sheets.Select(s => GetAnalysis(s).Statistics));
}
