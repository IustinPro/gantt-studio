using SkiaSharp;

namespace GanttStudio.Rendering;

/// <summary>Shared geometry so that drawing and hit-testing always agree.</summary>
public static class ChartGeometry
{
    public const float MinBarWidth = 3f;
    public const float LinkGap = 9f;

    public static float BodyTop(ChartStyle s, ChartViewport vp) => vp.DrawHeader ? s.HeaderHeight : 0f;

    public static float RowTop(ChartStyle s, ChartViewport vp, int row) =>
        BodyTop(s, vp) + row * s.RowHeight - (float)vp.ScrollY;

    public static float BarHeight(ChartStyle s) => MathF.Max(6, MathF.Round(s.RowHeight * s.BarHeightRatio));

    /// <summary>Vertical offset applied to bars when baselines are shown underneath.</summary>
    public static float BaselineShift(ChartStyle s, bool baselineShown) => baselineShown ? -MathF.Round(s.RowHeight * 0.08f) : 0f;

    public static SKRect TaskBar(ChartStyle s, TimelineScale scale, ChartViewport vp, float rowTop, DateOnly start, DateOnly finish, bool baselineShown)
    {
        var h = BarHeight(s);
        var x0 = (float)(scale.X(start) - vp.ScrollX);
        var x1 = (float)(scale.XEnd(finish) - vp.ScrollX);
        if (x1 - x0 < MinBarWidth) x1 = x0 + MinBarWidth;
        var top = rowTop + (s.RowHeight - h) / 2f + BaselineShift(s, baselineShown);
        return new SKRect(x0, MathF.Round(top), x1, MathF.Round(top) + h);
    }

    public static SKRect SummaryBar(ChartStyle s, TimelineScale scale, ChartViewport vp, float rowTop, DateOnly start, DateOnly finish)
    {
        var h = MathF.Max(5, MathF.Round(s.RowHeight * 0.22f));
        var x0 = (float)(scale.X(start) - vp.ScrollX);
        var x1 = (float)(scale.XEnd(finish) - vp.ScrollX);
        if (x1 - x0 < MinBarWidth) x1 = x0 + MinBarWidth;
        var top = MathF.Round(rowTop + s.RowHeight / 2f - h / 2f - 2);
        return new SKRect(x0, top, x1, top + h);
    }

    public static float MilestoneHalf(ChartStyle s) => MathF.Max(5, MathF.Min(s.RowHeight * 0.28f, 10f));

    public static SKPoint MilestoneCenter(ChartStyle s, TimelineScale scale, ChartViewport vp, float rowTop, DateOnly date) =>
        new((float)(scale.XCenter(date) - vp.ScrollX), rowTop + s.RowHeight / 2f);

    public static SKRect BaselineBar(ChartStyle s, TimelineScale scale, ChartViewport vp, float rowTop, DateOnly start, DateOnly finish)
    {
        var x0 = (float)(scale.X(start) - vp.ScrollX);
        var x1 = (float)(scale.XEnd(finish) - vp.ScrollX);
        if (x1 - x0 < MinBarWidth) x1 = x0 + MinBarWidth;
        var bar = TaskBar(s, scale, vp, rowTop, start, finish, true);
        var top = bar.Bottom + 2;
        return new SKRect(x0, top, x1, top + MathF.Max(3, MathF.Round(s.RowHeight * 0.12f)));
    }

    /// <summary>Geometry of one end of a dependency connector.</summary>
    public readonly record struct LinkEnd(float Left, float Right, float Top, float Bottom, float Y, bool IsPoint)
    {
        public float CenterX => (Left + Right) / 2f;
        public float Width => Right - Left;
    }

    /// <summary>The extent used as link anchor for a row.</summary>
    public static LinkEnd Anchor(ChartRow row, (DateOnly Start, DateOnly Finish) dates, ChartStyle s,
        TimelineScale scale, ChartViewport vp, float rowTop, bool baselineShown)
    {
        if (row.IsMilestone)
        {
            var c = MilestoneCenter(s, scale, vp, rowTop, dates.Start);
            var half = MilestoneHalf(s);
            return new LinkEnd(c.X - half, c.X + half, c.Y - half, c.Y + half, c.Y, true);
        }
        var r = row.IsSummary
            ? SummaryBar(s, scale, vp, rowTop, dates.Start, dates.Finish)
            : TaskBar(s, scale, vp, rowTop, dates.Start, dates.Finish, baselineShown);
        return new LinkEnd(r.Left, r.Right, r.Top, row.IsSummary ? r.Bottom + 4 : r.Bottom, r.MidY, false);
    }

    /// <summary>
    /// Orthogonal connector route for a dependency. Finish-based links leave from the underside
    /// of the predecessor's end so they never run through the task labels drawn to the right of
    /// the bars. Returns the polyline and whether the arrow points right (enters a start).
    /// </summary>
    public static (List<SKPoint> Points, bool ArrowPointsRight) RouteLink(Core.Model.DependencyType type, LinkEnd pred, LinkEnd succ, float rowHeight)
    {
        var g = LinkGap;
        var pts = new List<SKPoint>(6);
        var down = succ.Y >= pred.Y;
        var edgeY = down ? pred.Bottom : pred.Top;
        // Horizontal corridor along the edge of the successor's row facing the predecessor.
        var corridor = down ? succ.Y - rowHeight / 2f : succ.Y + rowHeight / 2f;
        float EndX(LinkEnd e) => e.IsPoint ? e.CenterX : e.Right - MathF.Min(5f, e.Width / 2f);
        float StartX(LinkEnd e) => e.IsPoint ? e.CenterX : e.Left + MathF.Min(5f, e.Width / 2f);

        switch (type)
        {
            case Core.Model.DependencyType.StartToStart:
            {
                var x = MathF.Min(pred.Left, succ.Left) - g;
                pts.Add(new(pred.Left, pred.Y));
                pts.Add(new(x, pred.Y));
                pts.Add(new(x, succ.Y));
                pts.Add(new(succ.Left, succ.Y));
                return (pts, true);
            }
            case Core.Model.DependencyType.FinishToFinish:
            {
                var sx = EndX(pred);
                if (sx - succ.Right >= 8)
                {
                    pts.Add(new(sx, edgeY));
                    pts.Add(new(sx, succ.Y));
                }
                else
                {
                    var x = MathF.Max(pred.Right, succ.Right) + g;
                    pts.Add(new(pred.Right, pred.Y));
                    pts.Add(new(x, pred.Y));
                    pts.Add(new(x, succ.Y));
                }
                pts.Add(new(succ.Right, succ.Y));
                return (pts, false);
            }
            case Core.Model.DependencyType.StartToFinish:
            {
                var sx = StartX(pred);
                if (succ.Right + 8 <= sx)
                {
                    pts.Add(new(sx, edgeY));
                    pts.Add(new(sx, succ.Y));
                }
                else
                {
                    pts.Add(new(sx, edgeY));
                    pts.Add(new(sx, corridor));
                    pts.Add(new(succ.Right + g, corridor));
                    pts.Add(new(succ.Right + g, succ.Y));
                }
                pts.Add(new(succ.Right, succ.Y));
                return (pts, false);
            }
            default: // finish-to-start
            {
                var sx = EndX(pred);
                if (succ.Left - sx >= 8)
                {
                    pts.Add(new(sx, edgeY));
                    pts.Add(new(sx, succ.Y));
                }
                else
                {
                    pts.Add(new(sx, edgeY));
                    pts.Add(new(sx, corridor));
                    pts.Add(new(succ.Left - g, corridor));
                    pts.Add(new(succ.Left - g, succ.Y));
                }
                pts.Add(new(succ.Left, succ.Y));
                return (pts, true);
            }
        }
    }

    /// <summary>Builds a path through the points with rounded corners.</summary>
    public static SKPath RoundedPolyline(IReadOnlyList<SKPoint> pts, float radius)
    {
        var path = new SKPath();
        if (pts.Count == 0) return path;
        path.MoveTo(pts[0]);
        for (var i = 1; i < pts.Count - 1; i++)
        {
            var prev = pts[i - 1];
            var cur = pts[i];
            var next = pts[i + 1];
            var inLen = Distance(prev, cur);
            var outLen = Distance(cur, next);
            var r = MathF.Min(radius, MathF.Min(inLen, outLen) / 2f);
            if (r < 0.5f)
            {
                path.LineTo(cur);
                continue;
            }
            var a = Lerp(cur, prev, r / inLen);
            var b = Lerp(cur, next, r / outLen);
            path.LineTo(a);
            path.QuadTo(cur, b);
        }
        if (pts.Count > 1) path.LineTo(pts[^1]);
        return path;
    }

    private static float Distance(SKPoint a, SKPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static SKPoint Lerp(SKPoint from, SKPoint to, float t) => new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
}
