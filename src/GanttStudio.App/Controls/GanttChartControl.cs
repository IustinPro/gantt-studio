using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;
using GanttStudio.Core.Text;
using GanttStudio.Rendering;
using GanttStudio.ViewModels.Editor;
using SkiaSharp;

namespace GanttStudio.App.Controls;

/// <summary>
/// The interactive timeline. Rendering is delegated to <see cref="GanttRenderer"/>; this class
/// handles scrolling, zooming, hover feedback, bar dragging and resizing, creating links by
/// dragging from a bar's connector, panning, and inline renaming.
/// </summary>
public sealed class GanttChartControl : SkiaHost
{
    private enum DragKind { None, PendingBar, PendingPan, Move, ResizeStart, ResizeEnd, Link, Pan }

    private readonly GanttRenderer _renderer = new();
    private SheetViewModel? _sheet;
    private double _viewStartDay;
    private double _scrollY;
    private double _lastPpd;
    private bool _zoomFromWheel;

    private HitResult _hover;
    private DragKind _drag;
    private Point _down;
    private HitResult _downHit;
    private bool _modifierClick;
    private Dictionary<Guid, (DateOnly Start, DateOnly Finish)>? _preview;
    private int _dayDelta;
    private DateOnly _newStart, _newFinish;
    private double _panStartDay;
    private Guid? _linkTarget;
    private bool _linkValid;
    private Point _linkPoint;
    private string? _dragLabel;
    private Popup? _renamePopup;

    public GanttChartControl()
    {
        ClipToBounds = true;
        DataContextChanged += (_, e) => Attach(e.NewValue as SheetViewModel);
        ToolTipService.SetInitialShowDelay(this, 450);
        ToolTipService.SetBetweenShowDelay(this, 150);
        ToolTipService.SetShowDuration(this, 12000);
    }

    /// <summary>Raised when the horizontal view (scroll or zoom) changes.</summary>
    public event EventHandler? ViewChanged;

    /// <summary>Raised with a pixel delta when the wheel should scroll vertically.</summary>
    public event EventHandler<double>? VerticalWheel;

    public SheetViewModel? Sheet => _sheet;
    public double PixelsPerDay => _sheet?.PixelsPerDay ?? 9;
    public double ViewportDays => ActualWidth / Math.Max(0.01, PixelsPerDay);
    public double ContentHeight => (_sheet?.Chart.Rows.Count ?? 0) * (_sheet?.Chart.Style.RowHeight ?? 30);
    public double BodyViewportHeight => Math.Max(0, ActualHeight - (_sheet?.Chart.Style.HeaderHeight ?? 50));

    public (DateOnly Start, DateOnly End) Range =>
        _sheet is null ? (DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today).AddDays(90))
            : TimelineRange.For(_sheet.Chart, PixelsPerDay, Math.Max(ActualWidth, 400));

    public double ScrollY
    {
        get => _scrollY;
        set
        {
            var v = Math.Max(0, value);
            if (Math.Abs(v - _scrollY) < 0.01) return;
            _scrollY = v;
            if (_sheet is not null) _sheet.ScrollY = v;
            InvalidateVisual();
        }
    }

    /// <summary>First visible day (fractional day number).</summary>
    public double ViewStartDay
    {
        get => _viewStartDay;
        set
        {
            var (start, end) = Range;
            var max = Math.Max(start.DayNumber, end.DayNumber - ViewportDays);
            var v = Math.Clamp(value, start.DayNumber, max);
            if (Math.Abs(v - _viewStartDay) < 1e-6) return;
            _viewStartDay = v;
            if (_sheet is not null) _sheet.ViewStartDay = v;
            InvalidateVisual();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Attach(SheetViewModel? sheet)
    {
        if (_sheet is not null)
        {
            _sheet.ChartChanged -= OnChartChanged;
            _sheet.ScrollToDateRequested -= OnScrollToDate;
            _sheet.PropertyChanged -= OnSheetPropertyChanged;
        }
        CancelDrag();
        _sheet = sheet;
        if (_sheet is null)
        {
            InvalidateVisual();
            return;
        }
        _sheet.ChartChanged += OnChartChanged;
        _sheet.ScrollToDateRequested += OnScrollToDate;
        _sheet.PropertyChanged += OnSheetPropertyChanged;
        _lastPpd = _sheet.PixelsPerDay;
        _scrollY = _sheet.ScrollY;
        if (_sheet.ViewStartDay is { } v) _viewStartDay = v;
        else
        {
            var span = _sheet.Chart.DateSpan();
            var first = span?.Start ?? _sheet.Chart.Today.AddDays(-7);
            _viewStartDay = first.AddDays(-3).DayNumber;
            _sheet.ViewStartDay = _viewStartDay;
        }
        InvalidateVisual();
        Dispatcher.BeginInvoke(() => ViewChanged?.Invoke(this, EventArgs.Empty));
    }

    private void OnChartChanged(object? sender, EventArgs e)
    {
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSheetPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SheetViewModel.PixelsPerDay) || _sheet is null) return;
        var newPpd = _sheet.PixelsPerDay;
        if (!_zoomFromWheel && _lastPpd > 0 && Math.Abs(newPpd - _lastPpd) > 1e-9)
        {
            // Keep the centre of the view fixed for toolbar/keyboard zooming.
            var center = _viewStartDay + ActualWidth / 2 / _lastPpd;
            _lastPpd = newPpd;
            _viewStartDay = double.NaN; // force update
            ViewStartDay = center - ActualWidth / 2 / newPpd;
        }
        _lastPpd = newPpd;
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnScrollToDate(object? sender, DateScrollRequest r)
    {
        ViewStartDay = r.Center ? r.Date.DayNumber + 0.5 - ViewportDays / 2 : r.Date.DayNumber;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_sheet is not null) _sheet.ChartViewportWidth = ActualWidth;
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ painting

    private (TimelineScale Scale, ChartViewport Viewport) Geometry(float width, float height)
    {
        var (start, _) = Range;
        var ppd = PixelsPerDay;
        var scale = new TimelineScale(start, ppd);
        var scrollX = (_viewStartDay - start.DayNumber) * ppd;
        return (scale, new ChartViewport(scrollX, _scrollY, width, height, true));
    }

    private (TimelineScale Scale, ChartViewport Viewport) Geometry() => Geometry((float)ActualWidth, (float)ActualHeight);

    private static SKColor Sk(Color c) => new(c.R, c.G, c.B, c.A);

    protected override void Paint(SKCanvas canvas, float width, float height)
    {
        if (_sheet is null)
        {
            if (TryFindResource("C.Bg.Surface") is Color bg) canvas.Clear(Sk(bg));
            return;
        }
        if (double.IsNaN(_viewStartDay)) _viewStartDay = Range.Start.DayNumber;
        var (scale, vp) = Geometry(width, height);
        var accent = TryFindResource("C.Accent") is Color a ? new RgbColor(a.R, a.G, a.B) : RgbColor.FromHex("#2E6B7A");
        var state = new RenderState
        {
            Selected = _sheet.SelectedSet,
            HoverId = _drag == DragKind.None ? _hover.TaskId : null,
            HoverKind = _hover.Kind,
            Preview = _preview,
            DragLabel = _dragLabel,
            DragLabelRow = _drag is DragKind.Move or DragKind.ResizeStart or DragKind.ResizeEnd ? _downHit.TaskId : null,
            LinkFrom = _drag == DragKind.Link ? _downHit.TaskId : null,
            LinkTo = new SKPoint((float)_linkPoint.X, (float)_linkPoint.Y),
            LinkTarget = _drag == DragKind.Link ? _linkTarget : null,
            LinkTargetValid = _linkValid,
            Accent = accent,
            Interactive = true,
        };
        _renderer.Render(canvas, _sheet.Chart, scale, vp, state);
    }

    // ------------------------------------------------------------------ hit testing & hover

    private HitResult Hit(Point p)
    {
        if (_sheet is null) return default;
        var (scale, vp) = Geometry();
        return ChartHitTester.HitTest(_sheet.Chart, scale, vp, (float)p.X, (float)p.Y, _hover.TaskId);
    }

    private void UpdateHover(Point p)
    {
        var hit = Hit(p);
        var changed = hit.TaskId != _hover.TaskId || hit.Kind != _hover.Kind;
        _hover = hit;
        Cursor = hit.Kind switch
        {
            HitKind.BarStart or HitKind.BarEnd => Cursors.SizeWE,
            HitKind.BarBody or HitKind.Milestone or HitKind.SummaryBar => Cursors.SizeAll,
            HitKind.LinkHandle => Cursors.Cross,
            _ => Cursors.Arrow,
        };
        if (changed)
        {
            ToolTip = hit.IsOnBar && hit.TaskId is { } id && _sheet?.RowById(id) is { } row ? row.ToolTipText
                : hit.Kind == HitKind.LinkHandle ? "Drag to another bar to link the tasks" : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_drag != DragKind.None) return;
        _hover = default;
        ToolTip = null;
        InvalidateVisual();
    }

    // ------------------------------------------------------------------ mouse input

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_sheet is null) return;
        Focus();
        var p = e.GetPosition(this);
        var hit = Hit(p);
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        _modifierClick = ctrl || shift;

        if (e.ClickCount == 2 && hit.IsOnBar && hit.TaskId is { } dbl)
        {
            BeginInlineRename(dbl);
            e.Handled = true;
            return;
        }

        _down = p;
        _downHit = hit;
        switch (hit.Kind)
        {
            case HitKind.BarBody or HitKind.Milestone or HitKind.SummaryBar or HitKind.BarStart or HitKind.BarEnd:
                var id = hit.TaskId!.Value;
                if (ctrl || shift) _sheet.Select(id, toggle: ctrl, extend: shift);
                else if (!_sheet.SelectedSet.Contains(id)) _sheet.Select(id);
                _drag = DragKind.PendingBar;
                break;
            case HitKind.LinkHandle:
                _drag = DragKind.Link;
                _linkPoint = p;
                _linkTarget = null;
                break;
            case HitKind.EmptyRow:
                if (hit.TaskId is { } rowId) _sheet.Select(rowId, toggle: ctrl, extend: shift);
                _drag = DragKind.PendingPan;
                break;
            default:
                if (!ctrl && !shift) _sheet.ClearSelection();
                _drag = DragKind.PendingPan;
                break;
        }
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_sheet is null) return;
        var p = e.GetPosition(this);
        if (_drag == DragKind.None)
        {
            UpdateHover(p);
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelDrag();
            return;
        }

        if (_drag is DragKind.PendingBar or DragKind.PendingPan)
        {
            if (Math.Abs(p.X - _down.X) < 4 && Math.Abs(p.Y - _down.Y) < 4) return;
            if (_drag == DragKind.PendingPan)
            {
                _drag = DragKind.Pan;
                _panStartDay = _viewStartDay;
                Cursor = Cursors.ScrollWE;
            }
            else
            {
                _drag = _downHit.Kind switch
                {
                    HitKind.BarStart => DragKind.ResizeStart,
                    HitKind.BarEnd => DragKind.ResizeEnd,
                    _ => DragKind.Move,
                };
                BeginPreview();
            }
        }

        var ppd = PixelsPerDay;
        var fmt = _sheet.Sheet.Chart.DateFormat;
        switch (_drag)
        {
            case DragKind.Pan:
                ViewStartDay = _panStartDay - (p.X - _down.X) / ppd;
                break;

            case DragKind.Move:
            {
                _dayDelta = (int)Math.Round((p.X - _down.X) / ppd);
                var source = BaseDates();
                _preview = source.ToDictionary(kv => kv.Key, kv => (kv.Value.Start.AddDays(_dayDelta), kv.Value.Finish.AddDays(_dayDelta)));
                if (_downHit.TaskId is { } id && _preview.TryGetValue(id, out var d))
                    _dragLabel = _sheet.Chart.Rows.FirstOrDefault(r => r.Id == id)?.IsMilestone == true
                        ? DateFormats.Format(d.Item1, fmt)
                        : $"{DateFormats.Format(d.Item1, fmt)}  →  {DateFormats.Format(d.Item2, fmt)}";
                break;
            }

            case DragKind.ResizeStart or DragKind.ResizeEnd:
            {
                if (_downHit.TaskId is not { } id) break;
                var row = _sheet.Chart.Rows.FirstOrDefault(r => r.Id == id);
                if (row is null) break;
                var (scale, vp) = Geometry();
                var boundary = scale.NearestBoundary(vp.ScrollX + p.X);
                if (_drag == DragKind.ResizeStart)
                {
                    _newStart = boundary > row.Finish ? row.Finish : boundary;
                    _newFinish = row.Finish;
                }
                else
                {
                    var finish = boundary.AddDays(-1);
                    _newFinish = finish < row.Start ? row.Start : finish;
                    _newStart = row.Start;
                }
                _preview = new Dictionary<Guid, (DateOnly, DateOnly)> { [id] = (_newStart, _newFinish) };
                var days = _sheet.Doc.Project.Calendar.Duration(_newStart, _newFinish);
                _dragLabel = $"{DateFormats.Format(_newStart, fmt)}  →  {DateFormats.Format(_newFinish, fmt)}   {days} day{(days == 1 ? "" : "s")}";
                break;
            }

            case DragKind.Link:
            {
                _linkPoint = p;
                var target = Hit(p);
                _linkTarget = target.IsOnBar && target.TaskId != _downHit.TaskId ? target.TaskId : null;
                _linkValid = _linkTarget is { } t && _downHit.TaskId is { } from && _sheet.ValidateLink(from, t) is null;
                break;
            }
        }
        InvalidateVisual();
    }

    /// <summary>Rows that move with the dragged bar: the selection (if it contains the bar) plus section subtasks.</summary>
    private Dictionary<Guid, (DateOnly Start, DateOnly Finish)> BaseDates()
    {
        var result = new Dictionary<Guid, (DateOnly, DateOnly)>();
        if (_sheet is null || _downHit.TaskId is not { } id) return result;
        var sheet = _sheet.Sheet;
        var ids = _sheet.SelectedSet.Contains(id) && _sheet.SelectionCount > 1 ? _sheet.SelectedSet.ToList() : [id];
        foreach (var r in OutlineOperations.SelectionRoots(sheet.Tasks, ids))
        {
            var end = OutlineOperations.BlockEnd(sheet.Tasks, r);
            for (var j = r; j < end; j++) result[sheet.Tasks[j].Id] = (sheet.Tasks[j].Start, sheet.Tasks[j].Finish);
        }
        return result;
    }

    private void BeginPreview()
    {
        ToolTip = null;
        _preview = BaseDates();
        _dayDelta = 0;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_sheet is null || _drag == DragKind.None) return;
        var drag = _drag;
        var hit = _downHit;
        var dayDelta = _dayDelta;
        var (newStart, newFinish) = (_newStart, _newFinish);
        var linkTarget = _linkTarget;
        ResetDrag();
        ReleaseMouseCapture();

        switch (drag)
        {
            case DragKind.PendingBar when !_modifierClick && hit.TaskId is { } clicked:
                _sheet.ShowProperties(clicked);
                break;
            case DragKind.Move when dayDelta != 0 && hit.TaskId is { } moved:
                _sheet.MoveBars(moved, dayDelta);
                break;
            case DragKind.ResizeStart or DragKind.ResizeEnd when hit.TaskId is { } resized:
                var row = _sheet.Chart.Rows.FirstOrDefault(r => r.Id == resized);
                if (row is not null && (row.Start != newStart || row.Finish != newFinish)) _sheet.ResizeBar(resized, newStart, newFinish);
                break;
            case DragKind.Link when hit.TaskId is { } from && linkTarget is { } to:
                _sheet.CreateLink(from, to);
                break;
        }
        UpdateHover(e.GetPosition(this));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag != DragKind.None) CancelDrag();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _drag != DragKind.None)
        {
            CancelDrag();
            e.Handled = true;
        }
    }

    private void ResetDrag()
    {
        _drag = DragKind.None;
        _preview = null;
        _dragLabel = null;
        _linkTarget = null;
        _dayDelta = 0;
    }

    private void CancelDrag()
    {
        ResetDrag();
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        if (_sheet is null) return;
        Focus();
        var hit = Hit(e.GetPosition(this));
        if (hit.TaskId is { } id && !_sheet.SelectedSet.Contains(id)) _sheet.Select(id);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_sheet is null) return;
        var notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            var p = e.GetPosition(this);
            var oldPpd = PixelsPerDay;
            var anchor = _viewStartDay + p.X / oldPpd;
            var newPpd = oldPpd;
            for (var i = 0; i < Math.Max(1, (int)Math.Abs(Math.Round(notches))); i++) newPpd = ZoomPresets.Step(newPpd, Math.Sign(notches), 1.18);
            _zoomFromWheel = true;
            try
            {
                _sheet.PixelsPerDay = newPpd;
            }
            finally
            {
                _zoomFromWheel = false;
            }
            _lastPpd = _sheet.PixelsPerDay;
            _viewStartDay = double.NaN;
            ViewStartDay = anchor - p.X / _sheet.PixelsPerDay;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            ViewStartDay -= notches * 80 / PixelsPerDay;
        }
        else
        {
            VerticalWheel?.Invoke(this, -notches * _sheet.Chart.Style.RowHeight * 3);
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ inline rename

    private void BeginInlineRename(Guid id)
    {
        if (_sheet?.RowById(id) is not { } row) return;
        var index = _sheet.Rows.IndexOf(row);
        if (index < 0) return;
        var (scale, vp) = Geometry();
        var top = ChartGeometry.RowTop(_sheet.Chart.Style, vp, index);
        var chartRow = _sheet.Chart.Rows[index];
        var anchor = ChartGeometry.Anchor(chartRow, (chartRow.Start, chartRow.Finish), _sheet.Chart.Style, scale, vp, top, _sheet.Sheet.Chart.ShowBaseline);
        var box = new TextBox
        {
            Text = row.Name,
            MinWidth = 180,
            Height = Math.Max(26, _sheet.Chart.Style.RowHeight - 4),
            MinHeight = 0,
            FontSize = 12.5,
        };
        box.SetResourceReference(StyleProperty, "TextBox.Cell");
        var popup = new Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.Relative,
            HorizontalOffset = Math.Max(0, Math.Min(anchor.Right + 6, ActualWidth - 200)),
            VerticalOffset = top + 2,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = box,
        };
        var committed = false;
        void Commit(bool apply)
        {
            if (committed) return;
            committed = true;
            popup.IsOpen = false;
            if (apply && !string.IsNullOrWhiteSpace(box.Text) && box.Text != row.Name) _sheet?.RenameFromChart(id, box.Text);
            Focus();
        }
        box.KeyDown += (_, k) =>
        {
            if (k.Key == Key.Enter) { Commit(true); k.Handled = true; }
            else if (k.Key == Key.Escape) { Commit(false); k.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Commit(true);
        popup.Closed += (_, _) => Commit(true);
        _renamePopup = popup;
        popup.IsOpen = true;
        box.Focus();
        box.SelectAll();
    }
}
