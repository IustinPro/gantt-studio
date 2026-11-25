using GanttStudio.Core.Model;

namespace GanttStudio.Core.Documents;

/// <summary>
/// Snapshot-based undo history. Each entry holds a deep copy of the project as it was
/// before an edit. Snapshots make undo/redo trivially correct for every kind of edit
/// (structural or not) at the cost of some memory, which is bounded by <see cref="Capacity"/>.
/// </summary>
public sealed class UndoHistory
{
    internal sealed record Entry(string Description, Project Snapshot, long StateId, string? CoalesceKey, DateTime TimestampUtc, Guid? ActiveSheetId);

    private readonly LinkedList<Entry> _undo = new();
    private readonly Stack<Entry> _redo = new();

    public int Capacity { get; set; } = 150;

    /// <summary>A lower limit for large projects (set by the document from the project size), if any.</summary>
    public int? SizeLimit { get; set; }

    private int EffectiveCapacity => SizeLimit is { } l ? Math.Min(Capacity, l) : Capacity;
    public TimeSpan CoalesceWindow { get; set; } = TimeSpan.FromSeconds(2.5);

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoDescription => _undo.Last?.Value.Description;
    public string? RedoDescription => _redo.Count > 0 ? _redo.Peek().Description : null;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    internal bool TryCoalesce(string? key, DateTime nowUtc)
    {
        if (key is null || _undo.Last is null) return false;
        var last = _undo.Last.Value;
        if (last.CoalesceKey != key || nowUtc - last.TimestampUtc > CoalesceWindow) return false;
        _undo.Last.Value = last with { TimestampUtc = nowUtc };
        _redo.Clear();
        return true;
    }

    internal void Push(Entry entry)
    {
        _undo.AddLast(entry);
        while (_undo.Count > EffectiveCapacity) _undo.RemoveFirst();
        _redo.Clear();
    }

    internal Entry? PopUndo()
    {
        if (_undo.Last is null) return null;
        var e = _undo.Last.Value;
        _undo.RemoveLast();
        return e;
    }

    internal void PushRedo(Entry e) => _redo.Push(e);

    internal Entry? PopRedo() => _redo.Count > 0 ? _redo.Pop() : null;

    internal void PushUndoKeepRedo(Entry e)
    {
        _undo.AddLast(e);
        while (_undo.Count > EffectiveCapacity) _undo.RemoveFirst();
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
