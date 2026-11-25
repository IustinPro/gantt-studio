using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GanttStudio.App.Controls;
using GanttStudio.ViewModels.Tutorial;

namespace GanttStudio.App.Views;

/// <summary>
/// Draws the running tutorial over the window: a light dimming with a hole over the control the
/// step is about, a ring around it, and the step card beside it. Positions are re-checked a few
/// times a second because panels can move, open and resize while the user works.
/// </summary>
public partial class TutorialOverlay : UserControl
{
    private const double Gap = 12;
    private const double Margin_ = 12;
    private readonly DispatcherTimer _timer;
    private TutorialViewModel? _vm;
    private Rect _lastTarget = Rect.Empty;
    private Size _lastSize;

    public TutorialOverlay()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdateLayoutForStep(force: false);
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => UpdateLayoutForStep(force: true);
        Card.SizeChanged += (_, _) => UpdateLayoutForStep(force: true);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _timer.Start();
            else _timer.Stop();
        };
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.StepChanged -= OnStepChanged;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = e.NewValue as TutorialViewModel;
        if (_vm is null) return;
        _vm.StepChanged += OnStepChanged;
        _vm.PropertyChanged += OnVmPropertyChanged;
        UpdateVisibility();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TutorialViewModel.IsActive) or nameof(TutorialViewModel.IsComplete)) UpdateVisibility();
    }

    private void OnStepChanged(object? sender, EventArgs e)
    {
        UpdateVisibility();
        // Let the step's preparation (opening a panel, selecting a row) lay out first.
        Dispatcher.BeginInvoke(() => UpdateLayoutForStep(force: true), DispatcherPriority.Loaded);
    }

    private void UpdateVisibility() => Visibility = _vm?.IsActive == true ? Visibility.Visible : Visibility.Collapsed;

    private Rect? FindTarget()
    {
        if (_vm is not { IsActive: true, IsComplete: false } || _vm.Step is not { Target: { } key, Placement: not TutorialPlacement.Center }) return null;
        var element = TutorialTarget.Find(key);
        if (element is null) return null;
        try
        {
            var r = element.TransformToVisual(this).TransformBounds(new Rect(element.RenderSize));
            r.Intersect(new Rect(RenderSize));
            return r.IsEmpty || r.Width < 2 || r.Height < 2 ? null : r;
        }
        catch (InvalidOperationException)
        {
            return null; // not in this window (e.g. the element is in a dialog)
        }
    }

    private void UpdateLayoutForStep(bool force)
    {
        if (_vm is not { IsActive: true } || ActualWidth <= 0) return;
        var target = FindTarget();
        var size = new Size(ActualWidth, ActualHeight);
        var key = target ?? Rect.Empty;
        if (!force && key == _lastTarget && size == _lastSize) return;
        _lastTarget = key;
        _lastSize = size;

        var full = new RectangleGeometry(new Rect(size));
        if (target is { } t)
        {
            var hole = Inflate(t, 4);
            Dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(hole, 8, 8));
            Ring.Visibility = Visibility.Visible;
            Ring.Width = hole.Width;
            Ring.Height = hole.Height;
            Canvas.SetLeft(Ring, hole.Left);
            Canvas.SetTop(Ring, hole.Top);
        }
        else
        {
            Dim.Data = full;
            Ring.Visibility = Visibility.Collapsed;
        }
        // Completion and centred steps dim more lightly so the finished chart stays visible.
        Dim.Opacity = _vm.IsComplete ? 0 : target is null ? 0.35 : 0.5;
        PlaceCard(target, size);
    }

    private static Rect Inflate(Rect r, double by) => new(r.X - by, r.Y - by, r.Width + 2 * by, r.Height + 2 * by);

    private void PlaceCard(Rect? target, Size size)
    {
        var card = new Size(Card.ActualWidth > 0 ? Card.ActualWidth : Card.Width, Card.ActualHeight > 0 ? Card.ActualHeight : 200);
        Point p;
        if (target is not { } t || _vm?.IsComplete == true)
        {
            // Centred; when finished, bottom-right so the chart can be admired.
            p = _vm?.IsComplete == true
                ? new Point(size.Width - card.Width - 24, size.Height - card.Height - 48)
                : new Point((size.Width - card.Width) / 2, (size.Height - card.Height) / 2);
        }
        else
        {
            var preferred = _vm?.Step?.Placement ?? TutorialPlacement.Below;
            var order = preferred switch
            {
                TutorialPlacement.Above => new[] { TutorialPlacement.Above, TutorialPlacement.Below, TutorialPlacement.Left, TutorialPlacement.Right },
                TutorialPlacement.Left => new[] { TutorialPlacement.Left, TutorialPlacement.Right, TutorialPlacement.Below, TutorialPlacement.Above },
                TutorialPlacement.Right => new[] { TutorialPlacement.Right, TutorialPlacement.Left, TutorialPlacement.Below, TutorialPlacement.Above },
                _ => new[] { TutorialPlacement.Below, TutorialPlacement.Above, TutorialPlacement.Right, TutorialPlacement.Left },
            };
            p = default;
            var placed = false;
            foreach (var side in order)
            {
                var candidate = side switch
                {
                    TutorialPlacement.Above => new Point(t.Left + t.Width / 2 - card.Width / 2, t.Top - Gap - card.Height),
                    TutorialPlacement.Left => new Point(t.Left - Gap - card.Width, t.Top + Math.Min(t.Height, 300) / 2 - card.Height / 2),
                    TutorialPlacement.Right => new Point(t.Right + Gap, t.Top + Math.Min(t.Height, 300) / 2 - card.Height / 2),
                    _ => new Point(t.Left + t.Width / 2 - card.Width / 2, t.Bottom + Gap),
                };
                candidate = Clamp(candidate, card, size);
                if (!new Rect(candidate, card).IntersectsWith(Inflate(t, 2)))
                {
                    p = candidate;
                    placed = true;
                    break;
                }
            }
            // A target that fills most of the window (e.g. the whole table): sit in its corner.
            if (!placed) p = Clamp(new Point(t.Right - card.Width - 16, t.Bottom - card.Height - 16), card, size);
        }
        p = Clamp(p, card, size);
        Canvas.SetLeft(Card, Math.Round(p.X));
        Canvas.SetTop(Card, Math.Round(p.Y));
    }

    private static Point Clamp(Point p, Size card, Size area) => new(
        Math.Clamp(p.X, Margin_, Math.Max(Margin_, area.Width - card.Width - Margin_)),
        Math.Clamp(p.Y, Margin_, Math.Max(Margin_, area.Height - card.Height - Margin_)));
}
