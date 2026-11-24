using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace GanttStudio.App.Controls;

/// <summary>Insertion marker shown while dragging rows in the task table.</summary>
public sealed class DropIndicatorAdorner : Adorner
{
    private Rect _target;
    private Core.Model.DropPosition _position;
    private bool _valid;
    private double _indent;

    public DropIndicatorAdorner(UIElement adorned) : base(adorned)
    {
        IsHitTestVisible = false;
    }

    public void Update(Rect rowBounds, Core.Model.DropPosition position, bool valid, double indent)
    {
        _target = rowBounds;
        _position = position;
        _valid = valid;
        _indent = indent;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_target.IsEmpty) return;
        var color = _valid
            ? (TryFindResource("C.Accent") is Color a ? a : Color.FromRgb(0x2E, 0x6B, 0x7A))
            : (TryFindResource("C.Danger") is Color d ? d : Colors.IndianRed);
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, 2);
        if (_position == Core.Model.DropPosition.Inside)
        {
            var fill = new SolidColorBrush(Color.FromArgb(28, color.R, color.G, color.B));
            dc.DrawRoundedRectangle(fill, pen, new Rect(_target.X + 2, _target.Y + 1, Math.Max(0, _target.Width - 4), Math.Max(0, _target.Height - 2)), 4, 4);
            return;
        }
        var y = _position == Core.Model.DropPosition.Before ? _target.Top : _target.Bottom;
        var x0 = _target.Left + _indent;
        dc.DrawEllipse(brush, null, new Point(x0, y), 3.5, 3.5);
        dc.DrawLine(pen, new Point(x0, y), new Point(_target.Right - 4, y));
    }
}
