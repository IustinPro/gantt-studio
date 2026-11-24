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

    public TaskItem? Find(Guid id)
    {
        foreach (var t in Tasks)
            if (t.Id == id) return t;
        return null;
    }

    public int IndexOf(Guid id)
    {
        for (var i = 0; i < Tasks.Count; i++)
            if (Tasks[i].Id == id) return i;
        return -1;
    }

    public Sheet Clone()
    {
        var c = (Sheet)MemberwiseClone();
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
