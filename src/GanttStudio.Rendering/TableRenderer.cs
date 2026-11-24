using GanttStudio.Core.Model;
using GanttStudio.Core.Text;
using SkiaSharp;

namespace GanttStudio.Rendering;

public sealed record TableColumn(string Key, string Title, float Width);

/// <summary>Draws the task table next to the timeline in exports and print output.</summary>
public static class TableRenderer
{
    public static IReadOnlyList<TableColumn> ColumnsFor(ChartSettings settings, bool includeNumbering)
    {
        var list = new List<TableColumn>();
        foreach (var c in settings.Columns)
        {
            if (!c.Visible) continue;
            if (c.Key == ColumnKeys.Wbs && (!includeNumbering || !settings.ShowNumbering)) continue;
            list.Add(new TableColumn(c.Key, ColumnKeys.Title(c.Key), (float)c.Width));
        }
        if (list.All(c => c.Key != ColumnKeys.Name)) list.Insert(0, new TableColumn(ColumnKeys.Name, ColumnKeys.Title(ColumnKeys.Name), 220));
        return list;
    }

    public static float TotalWidth(IReadOnlyList<TableColumn> columns) => columns.Sum(c => c.Width);

    public static string CellText(ChartRow row, string key, ChartSettings settings) => key switch
    {
        ColumnKeys.Wbs => row.Wbs,
        ColumnKeys.Name => row.Name,
        ColumnKeys.Start => row.HasSchedule ? DateFormats.Format(row.Start, settings.DateFormat) : string.Empty,
        ColumnKeys.Finish => row.HasSchedule ? DateFormats.Format(row.Finish, settings.DateFormat) : string.Empty,
        ColumnKeys.Duration => !row.HasSchedule ? string.Empty : row.IsMilestone ? "◆" : $"{row.Duration}d",
        ColumnKeys.Progress => row.HasSchedule ? $"{Math.Round(row.Progress):0}%" : string.Empty,
        ColumnKeys.AssignedTo => row.AssignedTo,
        ColumnKeys.Status => row.StatusText,
        ColumnKeys.Priority => row.PriorityText,
        ColumnKeys.Category => row.CategoryName,
        ColumnKeys.Predecessors => row.Predecessors,
        ColumnKeys.BaselineStart => row.BaselineStart is { } b ? DateFormats.Format(b, settings.DateFormat) : string.Empty,
        ColumnKeys.BaselineFinish => row.BaselineFinish is { } f ? DateFormats.Format(f, settings.DateFormat) : string.Empty,
        _ => string.Empty,
    };

    private static bool RightAligned(string key) => key is ColumnKeys.Duration or ColumnKeys.Progress;

    /// <summary>Renders the header and rows [firstRow, firstRow+count) at the canvas origin.</summary>
    public static void Render(SKCanvas canvas, ChartModel model, IReadOnlyList<TableColumn> columns, int firstRow, int count, bool drawHeader)
    {
        var s = model.Style;
        var surf = s.Surface;
        var width = TotalWidth(columns);
        var headerH = drawHeader ? s.HeaderHeight : 0;
        var rh = s.RowHeight;
        using var fill = new SKPaint { IsAntialias = true };
        using var line = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        using var text = new SKPaint { IsAntialias = true };
        using var font = Fonts.Font(s.FontFamily, s.FontSize);
        using var bold = Fonts.Font(s.FontFamily, s.FontSize, SKFontStyleWeight.SemiBold);
        using var headerFont = Fonts.Font(s.FontFamily, MathF.Max(9, s.FontSize - 1), SKFontStyleWeight.SemiBold);

        var end = Math.Min(model.Rows.Count, firstRow + count);
        var bodyH = (end - firstRow) * rh;

        if (surf.Background.A > 0)
        {
            fill.Color = surf.Background.ToSk();
            canvas.DrawRect(0, 0, width, headerH + bodyH, fill);
        }

        if (drawHeader)
        {
            if (surf.HeaderBackground.A > 0)
            {
                fill.Color = surf.HeaderBackground.ToSk();
                canvas.DrawRect(0, 0, width, headerH, fill);
            }
            var x = 0f;
            text.Color = surf.HeaderTextMuted.ToSk();
            foreach (var c in columns)
            {
                var title = Fonts.Fit(headerFont, c.Title, c.Width - 14);
                var right = RightAligned(c.Key);
                canvas.DrawText(title, right ? x + c.Width - 8 : x + 8, Fonts.CenterBaseline(headerFont, headerH - s.TierHeight / 2f),
                    right ? SKTextAlign.Right : SKTextAlign.Left, headerFont, text);
                x += c.Width;
            }
            line.Color = surf.GridLineStrong.ToSk();
            canvas.DrawLine(0, headerH - 0.5f, width, headerH - 0.5f, line);
        }

        for (var i = firstRow; i < end; i++)
        {
            var row = model.Rows[i];
            var top = headerH + (i - firstRow) * rh;
            if (row.IsSection && surf.SectionRow.A > 0)
            {
                fill.Color = surf.SectionRow.ToSk();
                canvas.DrawRect(0, top, width, rh, fill);
            }
            var x = 0f;
            foreach (var c in columns)
            {
                var value = CellText(row, c.Key, model.Settings);
                var f = row.IsSection && c.Key is ColumnKeys.Name or ColumnKeys.Wbs ? bold : font;
                var pad = 8f;
                var left = x + pad;
                if (c.Key == ColumnKeys.Name)
                {
                    left += row.Level * 16f;
                    if (row.IsMilestone)
                    {
                        // small diamond marker before milestone names
                        var cx = left + 4;
                        var cy = top + rh / 2f;
                        using var d = new SKPath();
                        d.MoveTo(cx, cy - 4); d.LineTo(cx + 4, cy); d.LineTo(cx, cy + 4); d.LineTo(cx - 4, cy); d.Close();
                        fill.Color = row.Color.ToSk();
                        canvas.DrawPath(d, fill);
                        left += 13;
                    }
                    else if (!row.IsSection)
                    {
                        fill.Color = row.Color.ToSk();
                        canvas.DrawRoundRect(new SKRect(left, top + rh / 2f - 4, left + 3, top + rh / 2f + 4), 1.5f, 1.5f, fill);
                        left += 10;
                    }
                }
                var avail = x + c.Width - pad - left;
                var shown = Fonts.Fit(f, value, avail);
                text.Color = (c.Key is ColumnKeys.Wbs or ColumnKeys.Duration or ColumnKeys.Predecessors ? surf.TextMuted
                    : row.IsOverdue && model.Settings.HighlightOverdue && !row.IsSection && c.Key == ColumnKeys.Finish ? model.Style.Theme.Overdue
                    : surf.Text).ToSk();
                if (RightAligned(c.Key))
                    canvas.DrawText(shown, x + c.Width - pad, Fonts.CenterBaseline(f, top + rh / 2f), SKTextAlign.Right, f, text);
                else
                    canvas.DrawText(shown, left, Fonts.CenterBaseline(f, top + rh / 2f), SKTextAlign.Left, f, text);
                x += c.Width;
            }
            if (model.Settings.ShowRowLines)
            {
                line.Color = surf.RowLine.ToSk();
                canvas.DrawLine(0, MathF.Round(top + rh) + 0.5f, width, MathF.Round(top + rh) + 0.5f, line);
            }
        }

        line.Color = surf.GridLineStrong.ToSk();
        canvas.DrawLine(width - 0.5f, 0, width - 0.5f, headerH + bodyH, line);
    }
}
