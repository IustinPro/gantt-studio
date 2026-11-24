using GanttStudio.Core.Model;
using SkiaSharp;

namespace GanttStudio.Rendering;

/// <summary>
/// Draws the timeline part of a Gantt chart (header, grid, bars, milestones, links, today line)
/// onto any Skia canvas. The same code paints the interactive editor and every export, so
/// what you see on screen is what ends up in the PNG/SVG/PDF.
/// Only rows and dates inside the viewport are visited, which keeps large plans fast.
/// </summary>
public sealed class GanttRenderer
{
    public void Render(SKCanvas canvas, ChartModel model, TimelineScale scale, ChartViewport vp, RenderState? state = null)
    {
        state ??= RenderState.None;
        var s = model.Style;
        var set = model.Settings;
        var surf = s.Surface;
        var rows = model.Rows;
        var bodyTop = ChartGeometry.BodyTop(s, vp);

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var line = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        using var aaLine = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        using var text = new SKPaint { IsAntialias = true };
        using var font = Fonts.Font(s.FontFamily, s.FontSize);
        using var boldFont = Fonts.Font(s.FontFamily, s.FontSize, SKFontStyleWeight.SemiBold);
        using var smallFont = Fonts.Font(s.FontFamily, MathF.Max(9, s.FontSize - 1.5f));

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, vp.Width, vp.Height));

        // Background
        if (surf.Background.A > 0)
        {
            fill.Color = surf.Background.ToSk();
            canvas.DrawRect(0, 0, vp.Width, vp.Height, fill);
        }

        var d0 = scale.DateAt(vp.ScrollX).AddDays(-1);
        var d1 = scale.DateAt(vp.ScrollX + vp.Width).AddDays(1);
        var rh = s.RowHeight;
        var firstRow = Math.Max(0, (int)Math.Floor(vp.ScrollY / rh));
        var lastRow = Math.Min(rows.Count - 1, (int)Math.Floor((vp.ScrollY + vp.Height - bodyTop) / rh));
        var baselineShown = set.ShowBaseline;
        float X(DateOnly d) => (float)(scale.X(d) - vp.ScrollX);

        // ---------------------------------------------------------------- body
        canvas.Save();
        canvas.ClipRect(new SKRect(0, bodyTop, vp.Width, vp.Height));

        // Section row tint
        if (surf.SectionRow.A > 0)
        {
            fill.Color = surf.SectionRow.ToSk();
            for (var i = firstRow; i <= lastRow; i++)
                if (rows[i].IsSection)
                    canvas.DrawRect(0, ChartGeometry.RowTop(s, vp, i), vp.Width, rh, fill);
        }

        // Weekend and holiday shading (only when days are wide enough to read)
        if (scale.PixelsPerDay >= 3.5 && (set.ShowWeekendShading || set.ShowNonWorkingShading))
        {
            for (var d = d0; d <= d1; d = d.AddDays(1))
            {
                RgbColor? shade = null;
                if (set.ShowNonWorkingShading && model.Calendar.IsNonWorkingDate(d)) shade = surf.HolidayShade;
                else if (set.ShowWeekendShading && model.Calendar.IsWeekend(d)) shade = surf.WeekendShade;
                if (shade is null) continue;
                fill.Color = shade.Value.ToSk();
                canvas.DrawRect(X(d), bodyTop, (float)scale.PixelsPerDay, vp.Height - bodyTop, fill);
            }
        }
        else if (set.ShowNonWorkingShading && scale.PixelsPerDay >= 1)
        {
            fill.Color = surf.HolidayShade.ToSk();
            foreach (var h in model.Calendar.NonWorkingDays)
                if (h.Date >= d0 && h.Date <= d1)
                    canvas.DrawRect(X(h.Date), bodyTop, MathF.Max(1, (float)scale.PixelsPerDay), vp.Height - bodyTop, fill);
        }

        // Selection and hover highlight
        for (var i = firstRow; i <= lastRow; i++)
        {
            var id = rows[i].Id;
            RgbColor? c = state.Selected.Contains(id) ? surf.Selection : state.Interactive && state.HoverId == id ? surf.Hover : null;
            if (c is null) continue;
            fill.Color = c.Value.ToSk();
            canvas.DrawRect(0, ChartGeometry.RowTop(s, vp, i), vp.Width, rh, fill);
        }

        // Vertical grid
        var (topUnit, bottomUnit) = TimeUnits.TiersFor(scale.PixelsPerDay);
        if (set.ShowGridLines)
        {
            line.Color = surf.GridLine.ToSk();
            foreach (var u in TimeUnits.Range(d0, d1, bottomUnit, model.Calendar.WeekStart))
            {
                var x = Snap(X(u));
                canvas.DrawLine(x, bodyTop, x, vp.Height, line);
            }
            line.Color = surf.GridLineStrong.ToSk();
            foreach (var u in TimeUnits.Range(d0, d1, topUnit, model.Calendar.WeekStart))
            {
                var x = Snap(X(u));
                canvas.DrawLine(x, bodyTop, x, vp.Height, line);
            }
        }

        // Horizontal row lines
        if (set.ShowRowLines)
        {
            line.Color = surf.RowLine.ToSk();
            for (var i = firstRow; i <= lastRow; i++)
            {
                var y = Snap(ChartGeometry.RowTop(s, vp, i) + rh);
                canvas.DrawLine(0, y, vp.Width, y, line);
            }
        }

        // Project end marker (target end date) – subtle dashed line
        // (drawn by callers that know the project end; kept out of the model on purpose)

        // Today line (behind bars)
        var todayVisible = set.ShowToday && model.Today >= d0 && model.Today <= d1;
        float todayX = 0;
        if (todayVisible)
        {
            todayX = (float)(scale.PixelsPerDay >= 6 ? scale.XCenter(model.Today) : scale.X(model.Today)) - (float)vp.ScrollX;
            using var todayPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, Color = s.Theme.Today.WithOpacity(0.9).ToSk() };
            canvas.DrawLine(todayX, bodyTop, todayX, vp.Height, todayPaint);
        }

        // Dependencies (behind bars)
        if (set.ShowDependencies && model.Links.Count > 0 && scale.PixelsPerDay >= 1.0)
            DrawLinks(canvas, model, scale, vp, state, aaLine, fill, firstRow, lastRow, baselineShown);

        // Bars, milestones and labels
        for (var i = firstRow; i <= lastRow; i++)
        {
            var row = rows[i];
            if (!row.HasSchedule) continue;
            var top = ChartGeometry.RowTop(s, vp, i);
            var dates = state.DatesOf(row);
            var selected = state.Selected.Contains(row.Id);
            var isPreview = state.Preview?.ContainsKey(row.Id) == true;

            if (isPreview)
                DrawGhost(canvas, s, scale, vp, row, top, baselineShown, fill);

            if (baselineShown && row.BaselineStart is { } bs && row.BaselineFinish is { } bf && !row.IsSummary)
            {
                var br = row.IsMilestone
                    ? ChartGeometry.BaselineBar(s, scale, vp, top, bs, bs)
                    : ChartGeometry.BaselineBar(s, scale, vp, top, bs, bf);
                fill.Color = s.Theme.Baseline.ToSk();
                canvas.DrawRoundRect(br, 1.5f, 1.5f, fill);
            }

            float labelX;
            if (row.IsMilestone) labelX = DrawMilestone(canvas, s, scale, vp, row, dates.Start, top, selected, state, fill, aaLine);
            else if (row.IsSummary) labelX = DrawSummary(canvas, s, set, scale, vp, row, dates, top, selected, state, fill, aaLine);
            else labelX = DrawTask(canvas, s, set, scale, vp, row, dates, top, selected, state, fill, aaLine, font, text, baselineShown);

            if (set.LabelPosition != BarLabelPosition.None && labelX > float.MinValue)
            {
                var f = row.IsSection ? boldFont : font;
                var cy = top + rh / 2f + (row.IsSummary ? -2 : ChartGeometry.BaselineShift(s, baselineShown && !row.IsMilestone));
                text.Color = (row.IsOverdue && set.HighlightOverdue && !row.IsSection ? s.Theme.Overdue : surf.Text).ToSk();
                var baseline = Fonts.CenterBaseline(f, cy);
                if (labelX < vp.Width)
                {
                    canvas.DrawText(row.Name, labelX, baseline, SKTextAlign.Left, f, text);
                    if (set.ShowProgressText && !row.IsMilestone)
                    {
                        var w = f.MeasureText(row.Name);
                        text.Color = surf.TextMuted.ToSk();
                        canvas.DrawText($"{Math.Round(row.Progress):0}%", labelX + w + 6, Fonts.CenterBaseline(smallFont, cy), SKTextAlign.Left, smallFont, text);
                    }
                }
            }
        }

        // Link being drawn by the user
        if (state.LinkFrom is { } fromId && model.RowIndex.TryGetValue(fromId, out var fromIdx))
        {
            var row = rows[fromIdx];
            var top = ChartGeometry.RowTop(s, vp, fromIdx);
            var a = ChartGeometry.Anchor(row, state.DatesOf(row), s, scale, vp, top, baselineShown);
            using var p = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f,
                Color = (state.LinkTarget is null || state.LinkTargetValid ? state.Accent : s.Theme.Critical).ToSk(),
                PathEffect = SKPathEffect.CreateDash([5, 4], 0),
            };
            canvas.DrawLine(a.Right, a.Y, state.LinkTo.X, state.LinkTo.Y, p);
            fill.Color = p.Color;
            canvas.DrawCircle(a.Right, a.Y, 3.5f, fill);
            canvas.DrawCircle(state.LinkTo.X, state.LinkTo.Y, 3f, fill);
        }

        // Drag label pill
        if (state.DragLabel is { Length: > 0 } dl && state.DragLabelRow is { } dlRow && model.RowIndex.TryGetValue(dlRow, out var dlIdx))
        {
            var row = rows[dlIdx];
            var top = ChartGeometry.RowTop(s, vp, dlIdx);
            var a = ChartGeometry.Anchor(row, state.DatesOf(row), s, scale, vp, top, baselineShown);
            DrawPill(canvas, smallFont, dl, a.Left, top - 4, surf, fill, text, above: true);
        }

        canvas.Restore(); // body clip

        // ---------------------------------------------------------------- header
        if (vp.DrawHeader)
            DrawHeader(canvas, model, scale, vp, d0, d1, topUnit, bottomUnit, todayVisible, todayX, fill, line, text, font, boldFont, smallFont);

        canvas.Restore();
    }

    private static float Snap(float v) => MathF.Round(v) + 0.5f;

    // ------------------------------------------------------------------ rows

    private static float DrawTask(SKCanvas canvas, ChartStyle s, ChartSettings set, TimelineScale scale, ChartViewport vp, ChartRow row,
        (DateOnly Start, DateOnly Finish) dates, float top, bool selected, RenderState state, SKPaint fill, SKPaint stroke,
        SKFont font, SKPaint text, bool baselineShown)
    {
        var r = ChartGeometry.TaskBar(s, scale, vp, top, dates.Start, dates.Finish, baselineShown);
        if (r.Right < -200 || r.Left > vp.Width + 10) return r.Right + 8;
        var radius = MathF.Min(s.CornerRadius, r.Height / 2f);
        var rr = new SKRoundRect(r, radius, radius);
        var color = row.Color;

        if (set.ShowProgress)
        {
            fill.Color = s.Track(color).ToSk();
            canvas.DrawRoundRect(rr, fill);
            if (row.Progress > 0)
            {
                var w = r.Width * (float)Math.Clamp(row.Progress / 100.0, 0, 1);
                canvas.Save();
                canvas.ClipRoundRect(rr, SKClipOperation.Intersect, true);
                fill.Color = color.ToSk();
                canvas.DrawRect(new SKRect(r.Left, r.Top, r.Left + w, r.Bottom), fill);
                canvas.Restore();
            }
        }
        else
        {
            fill.Color = color.ToSk();
            canvas.DrawRoundRect(rr, fill);
        }

        if (set.ShowCriticalPath && row.IsCritical)
        {
            stroke.Color = s.Theme.Critical.ToSk();
            stroke.StrokeWidth = 1.6f;
            canvas.DrawRoundRect(Inflate(r, 0.8f), radius + 0.8f, radius + 0.8f, stroke);
        }

        if (selected)
        {
            stroke.Color = state.Accent.ToSk();
            stroke.StrokeWidth = 2f;
            canvas.DrawRoundRect(Inflate(r, 2.5f), radius + 2.5f, radius + 2.5f, stroke);
        }

        var labelX = r.Right + 7;
        if (row.IsOverdue && set.HighlightOverdue)
        {
            fill.Color = s.Theme.Overdue.ToSk();
            canvas.DrawCircle(r.Right + 7, r.MidY, 3f, fill);
            labelX += 9;
        }

        if (state.Interactive && state.HoverId == row.Id && state.Preview is null && state.LinkFrom is null)
        {
            // Connector handle: drag from here to create a dependency.
            fill.Color = s.Surface.Background.ToSk();
            canvas.DrawCircle(r.Right + 7, r.MidY, 4f, fill);
            stroke.Color = state.Accent.ToSk();
            stroke.StrokeWidth = 1.5f;
            canvas.DrawCircle(r.Right + 7, r.MidY, 4f, stroke);
            labelX = MathF.Max(labelX, r.Right + 16);
        }

        if (state.LinkTarget == row.Id)
        {
            stroke.Color = (state.LinkTargetValid ? state.Accent : s.Theme.Critical).ToSk();
            stroke.StrokeWidth = 2f;
            canvas.DrawRoundRect(Inflate(r, 2.5f), radius + 2.5f, radius + 2.5f, stroke);
        }

        if (set.LabelPosition == BarLabelPosition.Inside)
        {
            var tw = font.MeasureText(row.Name);
            if (tw + 14 <= r.Width)
            {
                var progressFillCovers = !set.ShowProgress || row.Progress >= 100 * (tw + 14) / r.Width;
                text.Color = (progressFillCovers ? s.TextOn(color) : s.TextOn(s.Track(color))).ToSk();
                canvas.DrawText(row.Name, r.Left + 7, Fonts.CenterBaseline(font, r.MidY), SKTextAlign.Left, font, text);
                return float.MinValue; // label already drawn
            }
        }
        return labelX;
    }

    private static float DrawSummary(SKCanvas canvas, ChartStyle s, ChartSettings set, TimelineScale scale, ChartViewport vp, ChartRow row,
        (DateOnly Start, DateOnly Finish) dates, float top, bool selected, RenderState state, SKPaint fill, SKPaint stroke)
    {
        var r = ChartGeometry.SummaryBar(s, scale, vp, top, dates.Start, dates.Finish);
        if (r.Right < -200 || r.Left > vp.Width + 10) return r.Right + 8;
        var color = row.Color;
        var tab = MathF.Min(6f, r.Width / 2f);

        using var path = new SKPath();
        path.MoveTo(r.Left, r.Top);
        path.LineTo(r.Right, r.Top);
        path.LineTo(r.Right, r.Bottom + 4);
        path.LineTo(r.Right - tab, r.Bottom);
        path.LineTo(r.Left + tab, r.Bottom);
        path.LineTo(r.Left, r.Bottom + 4);
        path.Close();

        if (set.ShowProgress && row.Progress < 100)
        {
            fill.Color = s.Track(color).ToSk();
            canvas.DrawPath(path, fill);
            if (row.Progress > 0)
            {
                canvas.Save();
                canvas.ClipPath(path, SKClipOperation.Intersect, true);
                fill.Color = color.ToSk();
                canvas.DrawRect(new SKRect(r.Left, r.Top, r.Left + r.Width * (float)(row.Progress / 100.0), r.Bottom + 5), fill);
                canvas.Restore();
            }
        }
        else
        {
            fill.Color = color.ToSk();
            canvas.DrawPath(path, fill);
        }

        if (set.ShowCriticalPath && row.IsCritical)
        {
            stroke.Color = s.Theme.Critical.ToSk();
            stroke.StrokeWidth = 1.4f;
            canvas.DrawPath(path, stroke);
        }
        if (selected)
        {
            stroke.Color = state.Accent.ToSk();
            stroke.StrokeWidth = 2f;
            canvas.DrawRoundRect(Inflate(new SKRect(r.Left, r.Top, r.Right, r.Bottom + 4), 3f), 3, 3, stroke);
        }
        return r.Right + 8;
    }

    private static float DrawMilestone(SKCanvas canvas, ChartStyle s, TimelineScale scale, ChartViewport vp, ChartRow row, DateOnly date,
        float top, bool selected, RenderState state, SKPaint fill, SKPaint stroke)
    {
        var c = ChartGeometry.MilestoneCenter(s, scale, vp, top, date);
        var half = ChartGeometry.MilestoneHalf(s);
        if (c.X + half < -200 || c.X - half > vp.Width + 10) return c.X + half + 8;
        using var path = Diamond(c, half);
        fill.Color = row.Color.ToSk();
        canvas.DrawPath(path, fill);
        stroke.Color = row.Color.Darken(0.25).ToSk();
        stroke.StrokeWidth = 1f;
        canvas.DrawPath(path, stroke);
        if (row.Progress < 100)
        {
            // An open (not yet reached) milestone gets a lighter core.
            using var inner = Diamond(c, half * 0.42f);
            fill.Color = s.Surface.Background.A > 0 ? s.Surface.Background.ToSk() : SKColors.White;
            canvas.DrawPath(inner, fill);
        }
        if (selected || state.LinkTarget == row.Id)
        {
            using var ring = Diamond(c, half + 3.5f);
            stroke.Color = (state.LinkTarget == row.Id && !state.LinkTargetValid ? s.Theme.Critical : state.Accent).ToSk();
            stroke.StrokeWidth = 2f;
            canvas.DrawPath(ring, stroke);
        }
        if (state.Interactive && state.HoverId == row.Id && state.Preview is null && state.LinkFrom is null)
        {
            fill.Color = s.Surface.Background.ToSk();
            canvas.DrawCircle(c.X + half + 7, c.Y, 4f, fill);
            stroke.Color = state.Accent.ToSk();
            stroke.StrokeWidth = 1.5f;
            canvas.DrawCircle(c.X + half + 7, c.Y, 4f, stroke);
            return c.X + half + 16;
        }
        return c.X + half + 7;
    }

    private static SKPath Diamond(SKPoint c, float half)
    {
        var p = new SKPath();
        p.MoveTo(c.X, c.Y - half);
        p.LineTo(c.X + half, c.Y);
        p.LineTo(c.X, c.Y + half);
        p.LineTo(c.X - half, c.Y);
        p.Close();
        return p;
    }

    private static void DrawGhost(SKCanvas canvas, ChartStyle s, TimelineScale scale, ChartViewport vp, ChartRow row, float top, bool baselineShown, SKPaint fill)
    {
        using var p = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f,
            Color = s.Surface.TextMuted.WithOpacity(0.7).ToSk(),
            PathEffect = SKPathEffect.CreateDash([4, 3], 0),
        };
        if (row.IsMilestone)
        {
            using var d = Diamond(ChartGeometry.MilestoneCenter(s, scale, vp, top, row.Start), ChartGeometry.MilestoneHalf(s));
            canvas.DrawPath(d, p);
            return;
        }
        var r = row.IsSummary
            ? ChartGeometry.SummaryBar(s, scale, vp, top, row.Start, row.Finish)
            : ChartGeometry.TaskBar(s, scale, vp, top, row.Start, row.Finish, baselineShown);
        fill.Color = s.Surface.TextMuted.WithOpacity(0.08).ToSk();
        canvas.DrawRoundRect(r, s.CornerRadius, s.CornerRadius, fill);
        canvas.DrawRoundRect(r, s.CornerRadius, s.CornerRadius, p);
    }

    private static SKRect Inflate(SKRect r, float d) => new(r.Left - d, r.Top - d, r.Right + d, r.Bottom + d);

    // ------------------------------------------------------------------ links

    private static void DrawLinks(SKCanvas canvas, ChartModel model, TimelineScale scale, ChartViewport vp, RenderState state,
        SKPaint stroke, SKPaint fill, int firstRow, int lastRow, bool baselineShown)
    {
        var s = model.Style;
        var set = model.Settings;
        using var dashed = SKPathEffect.CreateDash([4, 3], 0);
        foreach (var link in model.Links)
        {
            if (!model.RowIndex.TryGetValue(link.From, out var pi) || !model.RowIndex.TryGetValue(link.To, out var si)) continue;
            if (Math.Max(pi, si) < firstRow || Math.Min(pi, si) > lastRow) continue;
            var pr = model.Rows[pi];
            var sr = model.Rows[si];
            if (!pr.HasSchedule || !sr.HasSchedule) continue;
            var pa = ChartGeometry.Anchor(pr, state.DatesOf(pr), s, scale, vp, ChartGeometry.RowTop(s, vp, pi), baselineShown);
            var sa = ChartGeometry.Anchor(sr, state.DatesOf(sr), s, scale, vp, ChartGeometry.RowTop(s, vp, si), baselineShown);
            var (pts, right) = ChartGeometry.RouteLink(link.Type, pa, sa, s.RowHeight);

            var highlight = state.Selected.Contains(link.From) || state.Selected.Contains(link.To);
            RgbColor color;
            if (link.Violated) color = s.Theme.Overdue;
            else if (set.ShowCriticalPath && link.Critical) color = s.Theme.Critical;
            else if (highlight) color = state.Accent;
            else color = s.Theme.Dependency;

            stroke.Color = color.ToSk();
            stroke.StrokeWidth = highlight || link.Violated ? 1.6f : 1.2f;
            stroke.PathEffect = link.Violated ? dashed : null;

            // Stop the line short of the arrow head.
            var end = pts[^1];
            var arrow = 5.5f;
            pts[^1] = new SKPoint(end.X + (right ? -arrow : arrow), end.Y);
            using (var path = ChartGeometry.RoundedPolyline(pts, 4f))
                canvas.DrawPath(path, stroke);
            stroke.PathEffect = null;

            using var head = new SKPath();
            head.MoveTo(end);
            head.LineTo(end.X + (right ? -arrow : arrow), end.Y - arrow * 0.62f);
            head.LineTo(end.X + (right ? -arrow : arrow), end.Y + arrow * 0.62f);
            head.Close();
            fill.Color = color.ToSk();
            canvas.DrawPath(head, fill);
        }
    }

    // ------------------------------------------------------------------ header

    private static void DrawHeader(SKCanvas canvas, ChartModel model, TimelineScale scale, ChartViewport vp, DateOnly d0, DateOnly d1,
        TierUnit topUnit, TierUnit bottomUnit, bool todayVisible, float todayX,
        SKPaint fill, SKPaint line, SKPaint text, SKFont font, SKFont boldFont, SKFont smallFont)
    {
        var s = model.Style;
        var surf = s.Surface;
        var tier = s.TierHeight;
        var h = s.HeaderHeight;
        float X(DateOnly d) => (float)(scale.X(d) - vp.ScrollX);

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, vp.Width, h));
        if (surf.HeaderBackground.A > 0)
        {
            fill.Color = surf.HeaderBackground.ToSk();
            canvas.DrawRect(0, 0, vp.Width, h, fill);
        }

        // Bottom tier: one label format for the whole tier, chosen from the narrowest unit,
        // so labels don't switch style from cell to cell.
        var level = TimeUnits.LabelLevel(t => smallFont.MeasureText(t), bottomUnit, scale.PixelsPerDay);
        foreach (var u in TimeUnits.Range(d0, d1, bottomUnit, model.Calendar.WeekStart))
        {
            var x0 = X(u);
            var x1 = X(TimeUnits.Next(u, bottomUnit));
            var w = x1 - x0;
            line.Color = surf.GridLine.ToSk();
            canvas.DrawLine(Snap(x0), tier, Snap(x0), h, line);
            var muted = bottomUnit == TierUnit.Day && (model.Calendar.IsWeekend(u) || model.Calendar.IsNonWorkingDate(u));
            var isToday = bottomUnit == TierUnit.Day && u == model.Today && model.Settings.ShowToday;
            if (level < 0) continue;
            var label = TimeUnits.Labels(u, bottomUnit, false).ElementAtOrDefault(level) ?? string.Empty;
            var tw = smallFont.MeasureText(label);
            if (label.Length == 0 || x0 + w / 2f - tw / 2f < 0 || x0 + w / 2f + tw / 2f > vp.Width) continue;
            text.Color = (isToday ? s.Theme.Today : muted ? surf.HeaderTextMuted : surf.HeaderText).ToSk();
            var f = isToday ? Fonts.Font(s.FontFamily, smallFont.Size, SKFontStyleWeight.SemiBold) : smallFont;
            canvas.DrawText(label, x0 + w / 2f, Fonts.CenterBaseline(f, tier + tier / 2f), SKTextAlign.Center, f, text);
            if (!ReferenceEquals(f, smallFont)) f.Dispose();
        }

        // Top tier with "sticky" labels that stay visible while the period is on screen.
        foreach (var u in TimeUnits.Range(d0, d1, topUnit, model.Calendar.WeekStart))
        {
            var x0 = X(u);
            var x1 = X(TimeUnits.Next(u, topUnit));
            line.Color = surf.GridLineStrong.ToSk();
            canvas.DrawLine(Snap(x0), 0, Snap(x0), h, line);
            var visibleLeft = MathF.Max(x0, 0);
            var available = MathF.Min(x1, vp.Width) - visibleLeft - 12;
            var label = FirstFitting(boldFont, TimeUnits.Labels(u, topUnit, true), available);
            if (label.Length == 0) continue;
            text.Color = surf.HeaderText.ToSk();
            canvas.DrawText(label, visibleLeft + 8, Fonts.CenterBaseline(boldFont, tier / 2f), SKTextAlign.Left, boldFont, text);
        }

        line.Color = surf.GridLine.ToSk();
        canvas.DrawLine(0, Snap(tier), vp.Width, Snap(tier), line);
        line.Color = surf.GridLineStrong.ToSk();
        canvas.DrawLine(0, Snap(h - 1), vp.Width, Snap(h - 1), line);

        if (todayVisible)
        {
            fill.Color = s.Theme.Today.ToSk();
            using var tri = new SKPath();
            tri.MoveTo(todayX - 5, h - 6);
            tri.LineTo(todayX + 5, h - 6);
            tri.LineTo(todayX, h);
            tri.Close();
            canvas.DrawPath(tri, fill);
        }
        canvas.Restore();
    }

    private static string FirstFitting(SKFont font, IEnumerable<string> candidates, float width)
    {
        foreach (var c in candidates)
            if (font.MeasureText(c) <= width) return c;
        return string.Empty;
    }

    private static void DrawPill(SKCanvas canvas, SKFont font, string label, float x, float y, Core.Themes.ChartSurface surf, SKPaint fill, SKPaint text, bool above)
    {
        var w = font.MeasureText(label) + 14;
        var h = font.Size + 10;
        var top = above ? y - h : y;
        var r = new SKRect(x, top, x + w, top + h);
        fill.Color = surf.Text.WithOpacity(0.92).ToSk();
        canvas.DrawRoundRect(r, h / 2f, h / 2f, fill);
        text.Color = surf.Background.A > 0 ? surf.Background.ToSk() : SKColors.White;
        canvas.DrawText(label, x + 7, Fonts.CenterBaseline(font, r.MidY), SKTextAlign.Left, font, text);
    }
}
