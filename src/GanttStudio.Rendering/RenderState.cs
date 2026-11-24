using GanttStudio.Core.Model;
using SkiaSharp;

namespace GanttStudio.Rendering;

/// <summary>Visible window onto the chart, in pixels. ScrollX is measured from the scale origin.</summary>
public readonly record struct ChartViewport(double ScrollX, double ScrollY, float Width, float Height, bool DrawHeader = true);

/// <summary>Interactive overlay state for the editor (selection, hover, drag previews).</summary>
public sealed class RenderState
{
    public static readonly RenderState None = new();

    public IReadOnlySet<Guid> Selected { get; init; } = new HashSet<Guid>();
    public Guid? HoverId { get; init; }
    public HitKind HoverKind { get; init; }

    /// <summary>Temporary dates for rows being dragged.</summary>
    public IReadOnlyDictionary<Guid, (DateOnly Start, DateOnly Finish)>? Preview { get; init; }

    /// <summary>Text shown next to the dragged bar (e.g. new dates).</summary>
    public string? DragLabel { get; init; }
    public Guid? DragLabelRow { get; init; }

    /// <summary>A dependency being drawn: from row, current pointer position, current target row.</summary>
    public Guid? LinkFrom { get; init; }
    public SKPoint LinkTo { get; init; }
    public Guid? LinkTarget { get; init; }
    public bool LinkTargetValid { get; init; }

    /// <summary>Selection accent colour of the host application.</summary>
    public RgbColor Accent { get; init; } = RgbColor.FromHex("#2E6B7A");

    /// <summary>Whether to show hover affordances (connector handles).</summary>
    public bool Interactive { get; init; }

    public (DateOnly Start, DateOnly Finish) DatesOf(ChartRow row) =>
        Preview is not null && Preview.TryGetValue(row.Id, out var p) ? p : (row.Start, row.Finish);
}

public enum HitKind
{
    None,
    Header,
    EmptyRow,
    BarBody,
    BarStart,
    BarEnd,
    Milestone,
    SummaryBar,
    LinkHandle,
}

public readonly record struct HitResult(HitKind Kind, int RowIndex, Guid? TaskId, DateOnly Date, double X)
{
    public bool IsOnBar => Kind is HitKind.BarBody or HitKind.BarStart or HitKind.BarEnd or HitKind.Milestone or HitKind.SummaryBar;
}
