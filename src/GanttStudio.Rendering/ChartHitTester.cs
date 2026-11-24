namespace GanttStudio.Rendering;

/// <summary>Maps a pointer position to the chart element under it.</summary>
public static class ChartHitTester
{
    private const float EdgeZone = 6f;

    public static HitResult HitTest(ChartModel model, TimelineScale scale, ChartViewport vp, float x, float y, Guid? hoveredRow = null)
    {
        var s = model.Style;
        var date = scale.DateAt(vp.ScrollX + x);
        if (vp.DrawHeader && y < s.HeaderHeight) return new HitResult(HitKind.Header, -1, null, date, x);

        var bodyY = y - ChartGeometry.BodyTop(s, vp) + vp.ScrollY;
        var rowIndex = (int)Math.Floor(bodyY / s.RowHeight);
        if (rowIndex < 0 || rowIndex >= model.Rows.Count) return new HitResult(HitKind.None, -1, null, date, x);

        var row = model.Rows[rowIndex];
        var top = ChartGeometry.RowTop(s, vp, rowIndex);
        if (!row.HasSchedule) return new HitResult(HitKind.EmptyRow, rowIndex, row.Id, date, x);
        var baseline = model.Settings.ShowBaseline;

        if (row.IsMilestone)
        {
            var c = ChartGeometry.MilestoneCenter(s, scale, vp, top, row.Start);
            var half = ChartGeometry.MilestoneHalf(s) + 3;
            if (hoveredRow == row.Id && Math.Abs(x - (c.X + half + 4)) <= 6 && Math.Abs(y - c.Y) <= 6)
                return new HitResult(HitKind.LinkHandle, rowIndex, row.Id, date, x);
            if (Math.Abs(x - c.X) + Math.Abs(y - c.Y) <= half + 1)
                return new HitResult(HitKind.Milestone, rowIndex, row.Id, date, x);
            return new HitResult(HitKind.EmptyRow, rowIndex, row.Id, date, x);
        }

        if (row.IsSummary)
        {
            var r = ChartGeometry.SummaryBar(s, scale, vp, top, row.Start, row.Finish);
            if (x >= r.Left - 2 && x <= r.Right + 2 && y >= r.Top - 5 && y <= r.Bottom + 7)
                return new HitResult(HitKind.SummaryBar, rowIndex, row.Id, date, x);
            return new HitResult(HitKind.EmptyRow, rowIndex, row.Id, date, x);
        }

        var bar = ChartGeometry.TaskBar(s, scale, vp, top, row.Start, row.Finish, baseline);
        var cy = bar.MidY;
        if (hoveredRow == row.Id && Math.Abs(x - (bar.Right + 7)) <= 6 && Math.Abs(y - cy) <= 7)
            return new HitResult(HitKind.LinkHandle, rowIndex, row.Id, date, x);

        var withinY = y >= bar.Top - 4 && y <= bar.Bottom + 4;
        if (!withinY) return new HitResult(HitKind.EmptyRow, rowIndex, row.Id, date, x);

        // For very short bars keep a draggable middle and put the resize zones just outside.
        var zone = Math.Min(EdgeZone, bar.Width / 3f);
        if (x >= bar.Left - 4 && x <= bar.Left + zone) return new HitResult(HitKind.BarStart, rowIndex, row.Id, date, x);
        if (x <= bar.Right + 4 && x >= bar.Right - zone) return new HitResult(HitKind.BarEnd, rowIndex, row.Id, date, x);
        if (x > bar.Left && x < bar.Right) return new HitResult(HitKind.BarBody, rowIndex, row.Id, date, x);
        return new HitResult(HitKind.EmptyRow, rowIndex, row.Id, date, x);
    }
}
