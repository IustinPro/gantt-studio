using System.Windows;

namespace GanttStudio.App.Controls;

/// <summary>
/// Marks a control that a tutorial step can point at, e.g. <c>c:TutorialTarget.Key="AddSection"</c>.
/// The overlay looks targets up by key and highlights the first one that is currently visible.
/// </summary>
public static class TutorialTarget
{
    private static readonly Dictionary<string, List<WeakReference<FrameworkElement>>> Registry = new(StringComparer.Ordinal);

    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(TutorialTarget), new PropertyMetadata(null, OnKeyChanged));

    public static string? GetKey(DependencyObject o) => (string?)o.GetValue(KeyProperty);
    public static void SetKey(DependencyObject o, string? v) => o.SetValue(KeyProperty, v);

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if (e.OldValue is string oldKey && Registry.TryGetValue(oldKey, out var oldList))
            oldList.RemoveAll(w => !w.TryGetTarget(out var t) || ReferenceEquals(t, element));
        if (e.NewValue is not string key || key.Length == 0) return;
        if (!Registry.TryGetValue(key, out var list)) Registry[key] = list = [];
        list.RemoveAll(w => !w.TryGetTarget(out _));
        list.Add(new WeakReference<FrameworkElement>(element));
    }

    /// <summary>The first live, visible element registered under <paramref name="key"/>, if any.</summary>
    public static FrameworkElement? Find(string? key)
    {
        if (string.IsNullOrEmpty(key) || !Registry.TryGetValue(key, out var list)) return null;
        list.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var w in list)
            if (w.TryGetTarget(out var element) && element.IsVisible && element.ActualWidth > 0 && PresentationSource.FromVisual(element) is not null)
                return element;
        return null;
    }
}
