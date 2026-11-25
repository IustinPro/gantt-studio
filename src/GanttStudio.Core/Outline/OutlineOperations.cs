using GanttStudio.Core.Model;

namespace GanttStudio.Core.Outline;

/// <summary>
/// Structural edits on a sheet's outline (flat list + levels). Every operation keeps the
/// outline invariants: the first row is at level 0, a row is at most one level deeper
/// than the row above it, rows with children are sections, and milestones never have children.
/// "Block" means a row together with all of its descendants.
/// </summary>
public static class OutlineOperations
{
    // ------------------------------------------------------------------ queries

    /// <summary>Exclusive end index of the block that starts at <paramref name="index"/>.</summary>
    public static int BlockEnd(IReadOnlyList<TaskItem> tasks, int index)
    {
        var level = tasks[index].Level;
        var j = index + 1;
        while (j < tasks.Count && tasks[j].Level > level) j++;
        return j;
    }

    public static bool HasChildren(IReadOnlyList<TaskItem> tasks, int index) =>
        index + 1 < tasks.Count && tasks[index + 1].Level > tasks[index].Level;

    public static int ParentIndex(IReadOnlyList<TaskItem> tasks, int index)
    {
        var level = tasks[index].Level;
        for (var j = index - 1; j >= 0; j--)
            if (tasks[j].Level < level) return j;
        return -1;
    }

    /// <summary>Index of the previous row with the same parent, or -1.</summary>
    public static int PreviousSiblingIndex(IReadOnlyList<TaskItem> tasks, int index)
    {
        var level = tasks[index].Level;
        for (var j = index - 1; j >= 0; j--)
        {
            if (tasks[j].Level == level) return j;
            if (tasks[j].Level < level) return -1;
        }
        return -1;
    }

    public static int NextSiblingIndex(IReadOnlyList<TaskItem> tasks, int index)
    {
        var end = BlockEnd(tasks, index);
        return end < tasks.Count && tasks[end].Level == tasks[index].Level ? end : -1;
    }

    public static bool IsAncestorOf(IReadOnlyList<TaskItem> tasks, int ancestor, int index) =>
        index > ancestor && index < BlockEnd(tasks, ancestor);

    /// <summary>Ids of all descendants of the row.</summary>
    public static IEnumerable<TaskItem> Descendants(IReadOnlyList<TaskItem> tasks, int index)
    {
        var end = BlockEnd(tasks, index);
        for (var j = index + 1; j < end; j++) yield return tasks[j];
    }

    public static IEnumerable<int> AncestorIndices(IReadOnlyList<TaskItem> tasks, int index)
    {
        var p = ParentIndex(tasks, index);
        while (p >= 0)
        {
            yield return p;
            p = ParentIndex(tasks, p);
        }
    }

    /// <summary>
    /// Reduces a selection to its "roots": rows whose ancestors are not also selected,
    /// returned in outline order.
    /// </summary>
    public static List<int> SelectionRoots(IReadOnlyList<TaskItem> tasks, IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        var roots = new List<int>();
        var i = 0;
        while (i < tasks.Count)
        {
            if (set.Contains(tasks[i].Id))
            {
                roots.Add(i);
                i = BlockEnd(tasks, i); // skip descendants
            }
            else i++;
        }
        return roots;
    }

    // ------------------------------------------------------------------ normalisation

    /// <summary>
    /// Repairs any outline inconsistencies and removes invalid dependencies.
    /// Safe to call after every edit and after loading a file.
    /// </summary>
    /// <summary>Earliest and latest dates the application works with; anything outside is clamped.</summary>
    public static readonly DateOnly MinDate = new(1900, 1, 1);
    public static readonly DateOnly MaxDate = new(2199, 12, 31);

    private static DateOnly ClampDate(DateOnly d) => d < MinDate ? MinDate : d > MaxDate ? MaxDate : d;

    public static void Normalize(Sheet sheet)
    {
        var tasks = sheet.Tasks;
        tasks.RemoveAll(t => t is null);
        // Row ids must be unique (a damaged or hand-edited file could repeat one).
        var seenIds = new HashSet<Guid>();
        foreach (var t in tasks)
            if (t.Id == Guid.Empty || !seenIds.Add(t.Id)) t.Id = Guid.NewGuid();
        for (var i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            t.Start = ClampDate(t.Start);
            t.Finish = ClampDate(t.Finish);
            if (t.BaselineStart is { } bs) t.BaselineStart = ClampDate(bs);
            if (t.BaselineFinish is { } bf) t.BaselineFinish = ClampDate(bf);
            var maxLevel = i == 0 ? 0 : tasks[i - 1].Level + 1;
            if (i > 0 && tasks[i - 1].IsMilestone) maxLevel = tasks[i - 1].Level; // milestones can't parent
            t.Level = Math.Clamp(t.Level, 0, maxLevel);
            if (t.Name is null) t.Name = string.Empty;
            t.Progress = double.IsFinite(t.Progress) ? Math.Clamp(t.Progress, 0, 100) : 0;
            if (t.IsMilestone) t.Finish = t.Start;
            else if (t.Finish < t.Start) t.Finish = t.Start;
        }
        for (var i = 0; i < tasks.Count; i++)
            if (tasks[i].Kind == TaskKind.Task && HasChildren(tasks, i))
                tasks[i].Kind = TaskKind.Section;

        var index = new Dictionary<Guid, int>(tasks.Count);
        for (var i = 0; i < tasks.Count; i++) index[tasks[i].Id] = i;
        var seenPairs = new HashSet<(Guid, Guid)>();
        sheet.Dependencies.RemoveAll(d =>
            d is null ||
            d.PredecessorId == d.SuccessorId ||
            !index.TryGetValue(d.PredecessorId, out var p) ||
            !index.TryGetValue(d.SuccessorId, out var s) ||
            // A link between a section and one of its own subtasks can never be satisfied
            // (e.g. after rows were indented under their predecessor); drop it.
            IsAncestorOf(tasks, p, s) || IsAncestorOf(tasks, s, p) ||
            !seenPairs.Add((d.PredecessorId, d.SuccessorId)));
    }

    // ------------------------------------------------------------------ insertion

    /// <summary>Inserts a row at an index with the given level (clamped to a valid level).</summary>
    public static void InsertAt(Sheet sheet, int index, TaskItem item)
    {
        index = Math.Clamp(index, 0, sheet.Tasks.Count);
        var maxLevel = index == 0 ? 0 : sheet.Tasks[index - 1].Level + (sheet.Tasks[index - 1].IsMilestone ? 0 : 1);
        item.Level = Math.Clamp(item.Level, 0, maxLevel);
        sheet.Tasks.Insert(index, item);
        if (index > 0 && item.Level > sheet.Tasks[index - 1].Level && sheet.Tasks[index - 1].Kind == TaskKind.Task)
            sheet.Tasks[index - 1].Kind = TaskKind.Section;
    }

    /// <summary>Appends a row as the last child of <paramref name="parentId"/>, or at the end of the sheet when null.</summary>
    public static void AddChild(Sheet sheet, Guid? parentId, TaskItem item)
    {
        if (parentId is null)
        {
            item.Level = 0;
            sheet.Tasks.Add(item);
            return;
        }
        var p = sheet.IndexOf(parentId.Value);
        if (p < 0) throw new InvalidOperationException("Parent row not found.");
        var parent = sheet.Tasks[p];
        if (parent.IsMilestone) throw new InvalidOperationException("A milestone cannot contain other rows.");
        if (parent.Kind == TaskKind.Task) parent.Kind = TaskKind.Section;
        item.Level = parent.Level + 1;
        sheet.Tasks.Insert(BlockEnd(sheet.Tasks, p), item);
    }

    /// <summary>Inserts a row directly after the block of <paramref name="afterId"/> as its sibling.</summary>
    public static void InsertAfter(Sheet sheet, Guid afterId, TaskItem item)
    {
        var i = sheet.IndexOf(afterId);
        if (i < 0)
        {
            AddChild(sheet, null, item);
            return;
        }
        item.Level = sheet.Tasks[i].Level;
        sheet.Tasks.Insert(BlockEnd(sheet.Tasks, i), item);
    }

    // ------------------------------------------------------------------ indent / outdent

    /// <summary>Makes each selected block a child of its previous sibling. Returns true if anything changed.</summary>
    public static bool Indent(Sheet sheet, IEnumerable<Guid> ids)
    {
        var changed = false;
        var rootIds = SelectionRoots(sheet.Tasks, ids).Select(i => sheet.Tasks[i].Id).ToList();
        foreach (var id in rootIds)
        {
            var i = sheet.IndexOf(id);
            var prev = PreviousSiblingIndex(sheet.Tasks, i);
            if (prev < 0) continue;
            var newParent = sheet.Tasks[prev];
            if (newParent.IsMilestone) continue;
            if (newParent.Kind == TaskKind.Task) newParent.Kind = TaskKind.Section;
            var end = BlockEnd(sheet.Tasks, i);
            for (var j = i; j < end; j++) sheet.Tasks[j].Level++;
            newParent.IsCollapsed = false;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Moves each selected block up one level. A block that is not the last child of its
    /// parent is moved to just after the parent's block, so it never "adopts" its former
    /// siblings (which would be surprising).
    /// </summary>
    public static bool Outdent(Sheet sheet, IEnumerable<Guid> ids)
    {
        var changed = false;
        var rootIds = SelectionRoots(sheet.Tasks, ids).Select(i => sheet.Tasks[i].Id).ToList();
        rootIds.Reverse(); // process bottom-up so relative order is preserved
        foreach (var id in rootIds)
        {
            var i = sheet.IndexOf(id);
            if (sheet.Tasks[i].Level == 0) continue;
            var p = ParentIndex(sheet.Tasks, i);
            var end = BlockEnd(sheet.Tasks, i);
            var parentEnd = BlockEnd(sheet.Tasks, p);
            var block = sheet.Tasks.GetRange(i, end - i);
            foreach (var t in block) t.Level--;
            if (end != parentEnd)
            {
                sheet.Tasks.RemoveRange(i, block.Count);
                var insertAt = parentEnd - block.Count;
                sheet.Tasks.InsertRange(insertAt, block);
            }
            changed = true;
        }
        return changed;
    }

    // ------------------------------------------------------------------ moving

    /// <summary>Moves each selected block above its previous sibling.</summary>
    public static bool MoveUp(Sheet sheet, IEnumerable<Guid> ids)
    {
        var changed = false;
        var rootIds = SelectionRoots(sheet.Tasks, ids).Select(i => sheet.Tasks[i].Id).ToList();
        foreach (var id in rootIds)
        {
            var i = sheet.IndexOf(id);
            var prev = PreviousSiblingIndex(sheet.Tasks, i);
            if (prev < 0) break; // keep the selection together
            if (rootIds.Contains(sheet.Tasks[prev].Id)) continue;
            var end = BlockEnd(sheet.Tasks, i);
            var block = sheet.Tasks.GetRange(i, end - i);
            sheet.Tasks.RemoveRange(i, block.Count);
            sheet.Tasks.InsertRange(prev, block);
            changed = true;
        }
        return changed;
    }

    /// <summary>Moves each selected block below its next sibling.</summary>
    public static bool MoveDown(Sheet sheet, IEnumerable<Guid> ids)
    {
        var changed = false;
        var rootIds = SelectionRoots(sheet.Tasks, ids).Select(i => sheet.Tasks[i].Id).ToList();
        rootIds.Reverse();
        foreach (var id in rootIds)
        {
            var i = sheet.IndexOf(id);
            var next = NextSiblingIndex(sheet.Tasks, i);
            if (next < 0) break;
            if (rootIds.Contains(sheet.Tasks[next].Id)) continue;
            var end = BlockEnd(sheet.Tasks, i);
            var nextEnd = BlockEnd(sheet.Tasks, next);
            var block = sheet.Tasks.GetRange(i, end - i);
            sheet.Tasks.RemoveRange(i, block.Count);
            sheet.Tasks.InsertRange(nextEnd - block.Count, block);
            changed = true;
        }
        return changed;
    }

    /// <summary>True when the selection can be dropped relative to the target row.</summary>
    public static bool CanMove(Sheet sheet, IEnumerable<Guid> ids, Guid targetId, DropPosition position)
    {
        var t = sheet.IndexOf(targetId);
        if (t < 0) return false;
        var roots = SelectionRoots(sheet.Tasks, ids);
        if (roots.Count == 0) return false;
        foreach (var r in roots)
            if (r == t || IsAncestorOf(sheet.Tasks, r, t)) return false;
        if (position == DropPosition.Inside && sheet.Tasks[t].IsMilestone) return false;
        return true;
    }

    /// <summary>
    /// Drag-and-drop move: places the selected blocks before, after or inside the target row,
    /// adjusting levels so that the blocks keep their internal structure.
    /// </summary>
    public static bool Move(Sheet sheet, IEnumerable<Guid> ids, Guid targetId, DropPosition position)
    {
        var idList = ids.ToList();
        if (!CanMove(sheet, idList, targetId, position)) return false;
        var tasks = sheet.Tasks;
        var roots = SelectionRoots(tasks, idList);

        var blocks = new List<List<TaskItem>>();
        foreach (var r in roots) blocks.Add(tasks.GetRange(r, BlockEnd(tasks, r) - r));
        // Remove blocks from the bottom up so indices stay valid.
        for (var k = roots.Count - 1; k >= 0; k--) tasks.RemoveRange(roots[k], blocks[k].Count);

        var t = sheet.IndexOf(targetId);
        var target = tasks[t];
        int insertAt, newLevel;
        switch (position)
        {
            case DropPosition.Before:
                insertAt = t;
                newLevel = target.Level;
                break;
            case DropPosition.After:
                insertAt = BlockEnd(tasks, t);
                newLevel = target.Level;
                break;
            default:
                if (target.Kind == TaskKind.Task) target.Kind = TaskKind.Section;
                target.IsCollapsed = false;
                insertAt = BlockEnd(tasks, t);
                newLevel = target.Level + 1;
                break;
        }

        var flat = new List<TaskItem>();
        foreach (var block in blocks)
        {
            var delta = newLevel - block[0].Level;
            foreach (var item in block) item.Level += delta;
            flat.AddRange(block);
        }
        tasks.InsertRange(insertAt, flat);
        Normalize(sheet);
        return true;
    }

    // ------------------------------------------------------------------ delete / duplicate

    /// <summary>Deletes the selected blocks and any links that referenced them. Returns the removed rows.</summary>
    public static List<TaskItem> Delete(Sheet sheet, IEnumerable<Guid> ids)
    {
        var roots = SelectionRoots(sheet.Tasks, ids);
        var removed = new List<TaskItem>();
        for (var k = roots.Count - 1; k >= 0; k--)
        {
            var r = roots[k];
            var end = BlockEnd(sheet.Tasks, r);
            removed.InsertRange(0, sheet.Tasks.GetRange(r, end - r));
            sheet.Tasks.RemoveRange(r, end - r);
        }
        var removedIds = removed.Select(t => t.Id).ToHashSet();
        sheet.Dependencies.RemoveAll(d => removedIds.Contains(d.PredecessorId) || removedIds.Contains(d.SuccessorId));
        Normalize(sheet);
        return removed;
    }

    /// <summary>Duplicates each selected block directly below itself. Returns the ids of the new root rows.</summary>
    public static List<Guid> Duplicate(Sheet sheet, IEnumerable<Guid> ids)
    {
        var roots = SelectionRoots(sheet.Tasks, ids);
        var newRootIds = new List<Guid>();
        for (var k = roots.Count - 1; k >= 0; k--)
        {
            var r = roots[k];
            var end = BlockEnd(sheet.Tasks, r);
            var data = Copy(sheet, sheet.Tasks.GetRange(r, end - r).Select(t => t.Id));
            data.Tasks[0].Name = AppendCopySuffix(data.Tasks[0].Name);
            var inserted = PasteAt(sheet, data, end, sheet.Tasks[r].Level);
            newRootIds.Insert(0, inserted[0]);
        }
        return newRootIds;
    }

    public static string AppendCopySuffix(string name) =>
        name.EndsWith("(copy)", StringComparison.OrdinalIgnoreCase) ? name : $"{name} (copy)".Trim();

    // ------------------------------------------------------------------ clipboard

    /// <summary>Copies the selected blocks (with descendants and internal links) into a detached clipboard payload.</summary>
    public static TaskClipboardData Copy(Sheet sheet, IEnumerable<Guid> ids)
    {
        var roots = SelectionRoots(sheet.Tasks, ids);
        var tasks = new List<TaskItem>();
        foreach (var r in roots)
        {
            var end = BlockEnd(sheet.Tasks, r);
            var baseLevel = sheet.Tasks[r].Level;
            for (var j = r; j < end; j++)
            {
                var c = sheet.Tasks[j].Clone();
                c.Level -= baseLevel;
                tasks.Add(c);
            }
        }
        var idSet = tasks.Select(t => t.Id).ToHashSet();
        var deps = sheet.Dependencies
            .Where(d => idSet.Contains(d.PredecessorId) && idSet.Contains(d.SuccessorId))
            .Select(d => d.Clone())
            .ToList();
        return new TaskClipboardData(tasks, deps);
    }

    /// <summary>
    /// Pastes clipboard rows as siblings after the block of <paramref name="afterId"/>
    /// (or at the end of the sheet). Returns the ids of all inserted rows.
    /// </summary>
    public static List<Guid> Paste(Sheet sheet, TaskClipboardData data, Guid? afterId)
    {
        if (data.Tasks.Count == 0) return [];
        var i = afterId is null ? -1 : sheet.IndexOf(afterId.Value);
        if (i < 0) return PasteAt(sheet, data, sheet.Tasks.Count, 0);
        return PasteAt(sheet, data, BlockEnd(sheet.Tasks, i), sheet.Tasks[i].Level);
    }

    private static List<Guid> PasteAt(Sheet sheet, TaskClipboardData data, int index, int baseLevel)
    {
        var map = new Dictionary<Guid, Guid>();
        var rows = new List<TaskItem>();
        foreach (var t in data.Tasks)
        {
            var c = t.Clone();
            c.Id = Guid.NewGuid();
            map[t.Id] = c.Id;
            c.Level = t.Level + baseLevel;
            rows.Add(c);
        }
        sheet.Tasks.InsertRange(index, rows);
        foreach (var d in data.Dependencies)
        {
            if (!map.TryGetValue(d.PredecessorId, out var p) || !map.TryGetValue(d.SuccessorId, out var s)) continue;
            var c = d.Clone();
            c.Id = Guid.NewGuid();
            c.PredecessorId = p;
            c.SuccessorId = s;
            sheet.Dependencies.Add(c);
        }
        Normalize(sheet);
        return rows.Select(r => r.Id).ToList();
    }

    // ------------------------------------------------------------------ sorting

    /// <summary>
    /// Sorts sibling groups. When <paramref name="scopeIds"/> is empty the whole sheet is sorted
    /// (every level); otherwise only the children (recursively) of the given sections.
    /// </summary>
    public static void SortChildren(Sheet sheet, IReadOnlyCollection<Guid> scopeIds, TaskSortKey key, bool descending = false)
    {
        Comparison<TaskItem> cmp = key switch
        {
            TaskSortKey.FinishDate => (a, b) => a.Finish.CompareTo(b.Finish),
            TaskSortKey.Name => (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
            TaskSortKey.Priority => (a, b) => b.Priority.CompareTo(a.Priority),
            TaskSortKey.Duration => (a, b) => (a.Finish.DayNumber - a.Start.DayNumber).CompareTo(b.Finish.DayNumber - b.Start.DayNumber),
            _ => (a, b) => a.Start.CompareTo(b.Start),
        };
        Comparison<TaskItem> final = descending ? (a, b) => cmp(b, a) : cmp;

        if (scopeIds.Count == 0)
        {
            var sorted = SortRange(sheet.Tasks, 0, sheet.Tasks.Count, 0, final);
            sheet.Tasks.Clear();
            sheet.Tasks.AddRange(sorted);
            return;
        }
        foreach (var id in scopeIds)
        {
            var i = sheet.IndexOf(id);
            if (i < 0 || !HasChildren(sheet.Tasks, i)) continue;
            var end = BlockEnd(sheet.Tasks, i);
            var sorted = SortRange(sheet.Tasks, i + 1, end, sheet.Tasks[i].Level + 1, final);
            sheet.Tasks.RemoveRange(i + 1, end - i - 1);
            sheet.Tasks.InsertRange(i + 1, sorted);
        }
    }

    private static List<TaskItem> SortRange(List<TaskItem> tasks, int start, int end, int level, Comparison<TaskItem> cmp)
    {
        // Split into sibling blocks at `level`, sort each block's children recursively, then sort the blocks (stable).
        var blocks = new List<(TaskItem Head, List<TaskItem> Items, int Order)>();
        var i = start;
        var order = 0;
        while (i < end)
        {
            var be = BlockEnd(tasks, i);
            var head = tasks[i];
            var items = new List<TaskItem> { head };
            if (be - i > 1) items.AddRange(SortRange(tasks, i + 1, be, head.Level + 1, cmp));
            blocks.Add((head, items, order++));
            i = be;
        }
        blocks.Sort((a, b) =>
        {
            var c = cmp(a.Head, b.Head);
            return c != 0 ? c : a.Order.CompareTo(b.Order);
        });
        return blocks.SelectMany(b => b.Items).ToList();
    }

    // ------------------------------------------------------------------ visibility

    /// <summary>Indices of rows that are visible given collapsed sections.</summary>
    public static List<int> VisibleIndices(IReadOnlyList<TaskItem> tasks)
    {
        var result = new List<int>(tasks.Count);
        var i = 0;
        while (i < tasks.Count)
        {
            result.Add(i);
            i = tasks[i].IsCollapsed && HasChildren(tasks, i) ? BlockEnd(tasks, i) : i + 1;
        }
        return result;
    }
}

/// <summary>Detached copy of rows and the links between them, used for copy/paste.</summary>
public sealed record TaskClipboardData(List<TaskItem> Tasks, List<Dependency> Dependencies);
