using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;

namespace GanttStudio.Core.Scheduling;

/// <summary>
/// Cycle detection that understands the hierarchy. A link on a section constrains all of
/// its subtasks, so A → B together with b1 → a1 (a1 in A, b1 in B) is circular even though
/// no single pair of rows is linked both ways.
/// </summary>
public static class DependencyGraph
{
    public static bool WouldCreateCycle(Sheet sheet, Guid predecessorId, Guid successorId)
    {
        var tasks = sheet.Tasks;
        var index = new Dictionary<Guid, int>(tasks.Count);
        for (var i = 0; i < tasks.Count; i++) index[tasks[i].Id] = i;
        if (!index.TryGetValue(predecessorId, out var p) || !index.TryGetValue(successorId, out var s)) return false;

        // "Group" of a row = the row plus its descendants.
        var predGroup = Group(tasks, p);

        // Outgoing edges: from a row (or any of its ancestors) to every row in the successor's group.
        var outgoing = new Dictionary<int, List<int>>();
        foreach (var d in sheet.Dependencies)
        {
            if (!index.TryGetValue(d.PredecessorId, out var dp) || !index.TryGetValue(d.SuccessorId, out var ds)) continue;
            if (!outgoing.TryGetValue(dp, out var list)) outgoing[dp] = list = [];
            list.Add(ds);
        }

        // BFS from the successor's group; a cycle exists if we can reach the predecessor's group.
        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (var g in Group(tasks, s))
            if (visited.Add(g)) queue.Enqueue(g);

        while (queue.Count > 0)
        {
            var x = queue.Dequeue();
            if (predGroup.Contains(x)) return true;
            // links leaving x itself or any ancestor of x
            foreach (var source in OutlineOperations.AncestorIndices(tasks, x).Prepend(x))
            {
                if (!outgoing.TryGetValue(source, out var targets)) continue;
                foreach (var t in targets)
                    foreach (var g in Group(tasks, t))
                        if (visited.Add(g)) queue.Enqueue(g);
            }
        }
        return false;
    }

    private static HashSet<int> Group(IReadOnlyList<TaskItem> tasks, int index)
    {
        var set = new HashSet<int> { index };
        var end = OutlineOperations.BlockEnd(tasks, index);
        for (var j = index + 1; j < end; j++) set.Add(j);
        return set;
    }
}
