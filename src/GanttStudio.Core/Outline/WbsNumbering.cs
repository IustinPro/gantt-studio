using GanttStudio.Core.Model;

namespace GanttStudio.Core.Outline;

/// <summary>Generates hierarchical outline numbers ("1", "1.2", "1.2.3") from row levels.</summary>
public static class WbsNumbering
{
    public static string[] Compute(IReadOnlyList<TaskItem> tasks)
    {
        var result = new string[tasks.Count];
        var counters = new List<int>();
        for (var i = 0; i < tasks.Count; i++)
        {
            var level = Math.Max(0, tasks[i].Level);
            if (level > counters.Count) level = counters.Count; // defensive: tolerate malformed levels
            while (counters.Count > level + 1) counters.RemoveAt(counters.Count - 1);
            if (counters.Count == level) counters.Add(1);
            else counters[level]++;
            result[i] = string.Join('.', counters);
        }
        return result;
    }

    public static Dictionary<Guid, string> ComputeMap(IReadOnlyList<TaskItem> tasks)
    {
        var numbers = Compute(tasks);
        var map = new Dictionary<Guid, string>(tasks.Count);
        for (var i = 0; i < tasks.Count; i++) map[tasks[i].Id] = numbers[i];
        return map;
    }
}
