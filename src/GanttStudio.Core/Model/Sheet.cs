namespace GanttStudio.Core.Model;

/// <summary>One Gantt chart within a project.</summary>
public sealed class Sheet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Plan";

    /// <summary>Rows in outline (display) order.</summary>
    public List<TaskItem> Tasks { get; set; } = [];

    public List<Dependency> Dependencies { get; set; } = [];

    public ChartSettings Chart { get; set; } = new();

    // Lookup cache: id -> position in Tasks. Tasks is a plain list that many operations edit
    // directly, so instead of tracking every change the cache is verified on each lookup
    // (O(1): the row at the cached position must still have that id) and rebuilt when stale.
    private Dictionary<Guid, int>? _index;
    private List<TaskItem>? _indexedList;

    public TaskItem? Find(Guid id)
    {
        var i = IndexOf(id);
        return i >= 0 ? Tasks[i] : null;
    }

    public int IndexOf(Guid id)
    {
        if (TryCached(id, out var i)) return i;
        RebuildIndex();
        return TryCached(id, out i) ? i : -1;
    }

    private bool TryCached(Guid id, out int index)
    {
        index = -1;
        if (_index is null || !ReferenceEquals(_indexedList, Tasks) || !_index.TryGetValue(id, out var i)) return false;
        if (i >= Tasks.Count || Tasks[i].Id != id) return false;
        index = i;
        return true;
    }

    private void RebuildIndex()
    {
        var index = _index ?? new Dictionary<Guid, int>(Tasks.Count);
        index.Clear();
        for (var i = 0; i < Tasks.Count; i++) index.TryAdd(Tasks[i].Id, i);
        _index = index;
        _indexedList = Tasks;
    }

    public Sheet Clone()
    {
        var c = (Sheet)MemberwiseClone();
        c._index = null;
        c._indexedList = null;
        c.Tasks = Tasks.Select(t => t.Clone()).ToList();
        c.Dependencies = Dependencies.Select(d => d.Clone()).ToList();
        c.Chart = Chart.Clone();
        return c;
    }

    /// <summary>Deep copy with new identities for the sheet, its rows and links.</summary>
    public Sheet CloneWithNewIds()
    {
        var map = new Dictionary<Guid, Guid>();
        var c = Clone();
        c.Id = Guid.NewGuid();
        foreach (var t in c.Tasks)
        {
            var newId = Guid.NewGuid();
            map[t.Id] = newId;
            t.Id = newId;
        }
        foreach (var d in c.Dependencies)
        {
            d.Id = Guid.NewGuid();
            d.PredecessorId = map.GetValueOrDefault(d.PredecessorId);
            d.SuccessorId = map.GetValueOrDefault(d.SuccessorId);
        }
        return c;
    }
}
