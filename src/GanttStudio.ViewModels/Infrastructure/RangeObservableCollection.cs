using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace GanttStudio.ViewModels.Infrastructure;

/// <summary>ObservableCollection with a single-notification bulk replace.</summary>
public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Makes this collection equal to <paramref name="target"/> using Move/Insert/Remove so that
    /// bound list controls keep their scroll position and item containers. Falls back to a
    /// single reset when the difference is very large.
    /// </summary>
    public void SyncTo(IReadOnlyList<T> target)
    {
        if (Count == target.Count)
        {
            var same = true;
            for (var i = 0; i < target.Count && same; i++) same = EqualityComparer<T>.Default.Equals(this[i], target[i]);
            if (same) return;
        }
        var targetSet = new HashSet<T>(target);
        var removals = this.Count(x => !targetSet.Contains(x));
        if (target.Count > 1500 && Math.Abs(target.Count - Count) + removals > 200)
        {
            ReplaceAll(target);
            return;
        }
        for (var i = Count - 1; i >= 0; i--)
            if (!targetSet.Contains(this[i])) RemoveAt(i);
        for (var i = 0; i < target.Count; i++)
        {
            if (i < Count && EqualityComparer<T>.Default.Equals(this[i], target[i])) continue;
            var j = IndexOf(target[i]);
            if (j >= 0) Move(j, i);
            else Insert(i, target[i]);
        }
        while (Count > target.Count) RemoveAt(Count - 1);
    }
}
