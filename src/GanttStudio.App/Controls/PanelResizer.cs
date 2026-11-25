using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace GanttStudio.App.Controls;

/// <summary>
/// A thin drag handle on the inner edge of a side panel. Dragging changes the width of
/// <see cref="Target"/> within <see cref="MinWidth"/>..<see cref="MaxWidth"/>; <see cref="Resized"/>
/// fires once the drag ends so the width can be remembered. Double-click restores the default width.
/// </summary>
public sealed class PanelResizer : Thumb
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(FrameworkElement), typeof(PanelResizer));

    /// <summary>+1 when the panel is on the left (dragging right widens it), -1 when it is on the right.</summary>
    public static readonly DependencyProperty DirectionProperty = DependencyProperty.Register(
        nameof(Direction), typeof(int), typeof(PanelResizer), new PropertyMetadata(1));

    public static readonly DependencyProperty PanelMinWidthProperty = DependencyProperty.Register(
        nameof(PanelMinWidth), typeof(double), typeof(PanelResizer), new PropertyMetadata(160d));

    public static readonly DependencyProperty PanelMaxWidthProperty = DependencyProperty.Register(
        nameof(PanelMaxWidth), typeof(double), typeof(PanelResizer), new PropertyMetadata(480d));

    public static readonly DependencyProperty DefaultPanelWidthProperty = DependencyProperty.Register(
        nameof(DefaultPanelWidth), typeof(double), typeof(PanelResizer), new PropertyMetadata(260d));

    public PanelResizer()
    {
        Width = 6;
        Cursor = Cursors.SizeWE;
        Focusable = false;
        Background = System.Windows.Media.Brushes.Transparent;
        SetResourceReference(StyleProperty, "PanelResizer");
        DragDelta += OnDragDelta;
        DragCompleted += (_, _) => Resized?.Invoke(this, EventArgs.Empty);
        MouseDoubleClick += (_, _) =>
        {
            if (Target is null) return;
            Target.Width = DefaultPanelWidth;
            Resized?.Invoke(this, EventArgs.Empty);
        };
    }

    public FrameworkElement? Target
    {
        get => (FrameworkElement?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    public int Direction
    {
        get => (int)GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
    }

    public double PanelMinWidth
    {
        get => (double)GetValue(PanelMinWidthProperty);
        set => SetValue(PanelMinWidthProperty, value);
    }

    public double PanelMaxWidth
    {
        get => (double)GetValue(PanelMaxWidthProperty);
        set => SetValue(PanelMaxWidthProperty, value);
    }

    public double DefaultPanelWidth
    {
        get => (double)GetValue(DefaultPanelWidthProperty);
        set => SetValue(DefaultPanelWidthProperty, value);
    }

    /// <summary>Raised when a resize has finished.</summary>
    public event EventHandler? Resized;

    private void OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        if (Target is null) return;
        var current = double.IsNaN(Target.Width) ? Target.ActualWidth : Target.Width;
        Target.Width = Math.Clamp(current + Direction * e.HorizontalChange, PanelMinWidth, PanelMaxWidth);
    }
}
