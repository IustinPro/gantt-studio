using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Templates;
using GanttStudio.Core.Themes;
using GanttStudio.Rendering;
using SkiaSharp;

namespace GanttStudio.Tests.Rendering;

public class RenderingTests
{
    private static readonly DateOnly Today = new(2026, 11, 24);

    private static (Project, ChartModel) Sample(double ppd = 20)
    {
        var p = ProjectTemplates.CreateSample(Today);
        var sheet = p.Sheets[0];
        sheet.Chart.PixelsPerDay = ppd;
        var a = SheetAnalyzer.Analyze(p, sheet, Today);
        var style = ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio, ChartSurface.Light);
        return (p, ChartModelBuilder.Build(p, sheet, a, style, new ChartBuildOptions { Today = Today }));
    }

    [Fact]
    public void Scale_maps_dates_and_back()
    {
        var scale = new TimelineScale(new DateOnly(2026, 1, 1), 10);
        Assert.Equal(0, scale.X(new DateOnly(2026, 1, 1)));
        Assert.Equal(310, scale.X(new DateOnly(2026, 2, 1)));
        Assert.Equal(new DateOnly(2026, 2, 1), scale.DateAt(315));
        Assert.Equal(new DateOnly(2025, 12, 31), scale.DateAt(-0.1));
        Assert.Equal(320, scale.XEnd(new DateOnly(2026, 2, 1)));
        Assert.Equal(new DateOnly(2026, 2, 2), scale.NearestBoundary(318));
    }

    [Theory]
    [InlineData(32, TierUnit.Month, TierUnit.Day)]
    [InlineData(9, TierUnit.Month, TierUnit.Week)]
    [InlineData(2.6, TierUnit.Year, TierUnit.Month)]
    [InlineData(0.9, TierUnit.Year, TierUnit.Quarter)]
    [InlineData(0.25, TierUnit.Decade, TierUnit.Year)]
    public void Zoom_levels_choose_sensible_header_tiers(double ppd, TierUnit top, TierUnit bottom) =>
        Assert.Equal((top, bottom), TimeUnits.TiersFor(ppd));

    [Fact]
    public void Unit_floor_and_range()
    {
        var d = new DateOnly(2026, 11, 26); // Thursday
        Assert.Equal(new DateOnly(2026, 11, 23), TimeUnits.Floor(d, TierUnit.Week));
        Assert.Equal(new DateOnly(2026, 11, 22), TimeUnits.Floor(d, TierUnit.Week, DayOfWeek.Sunday));
        Assert.Equal(new DateOnly(2026, 10, 1), TimeUnits.Floor(d, TierUnit.Quarter));
        Assert.Equal(new DateOnly(2020, 1, 1), TimeUnits.Floor(d, TierUnit.Decade));
        Assert.Equal(3, TimeUnits.Range(new DateOnly(2026, 1, 15), new DateOnly(2026, 3, 1), TierUnit.Month).Count());
    }

    [Fact]
    public void Zoom_presets_nearest_and_step()
    {
        Assert.Equal("Weeks", ZoomPresets.Nearest(10));
        Assert.Equal("Years", ZoomPresets.Nearest(0.1));
        Assert.True(ZoomPresets.Step(10, 1) > 10);
        Assert.Equal(ChartSettings.MaxPixelsPerDay, ZoomPresets.Step(ChartSettings.MaxPixelsPerDay, 1));
        Assert.Equal(10, ZoomPresets.Fit(100, 1000));
    }

    [Fact]
    public void Hit_testing_finds_bar_parts()
    {
        var (_, model) = Sample(20);
        var row = model.Rows.First(r => r.Kind == TaskKind.Task && r.Duration >= 5);
        var idx = model.RowIndex[row.Id];
        var origin = row.Start.AddDays(-5);
        var scale = new TimelineScale(origin, 20);
        var vp = new ChartViewport(0, 0, 2000, 1000);
        var top = ChartGeometry.RowTop(model.Style, vp, idx);
        var bar = ChartGeometry.TaskBar(model.Style, scale, vp, top, row.Start, row.Finish, false);

        Assert.Equal(HitKind.BarBody, ChartHitTester.HitTest(model, scale, vp, bar.MidX, bar.MidY).Kind);
        Assert.Equal(HitKind.BarStart, ChartHitTester.HitTest(model, scale, vp, bar.Left + 1, bar.MidY).Kind);
        Assert.Equal(HitKind.BarEnd, ChartHitTester.HitTest(model, scale, vp, bar.Right - 1, bar.MidY).Kind);
        Assert.Equal(HitKind.LinkHandle, ChartHitTester.HitTest(model, scale, vp, bar.Right + 7, bar.MidY, row.Id).Kind);
        Assert.Equal(HitKind.EmptyRow, ChartHitTester.HitTest(model, scale, vp, bar.Right + 200, bar.MidY).Kind);
        Assert.Equal(HitKind.Header, ChartHitTester.HitTest(model, scale, vp, 10, 5).Kind);
        var hit = ChartHitTester.HitTest(model, scale, vp, bar.MidX, bar.MidY);
        Assert.Equal(row.Id, hit.TaskId);
        Assert.Equal(idx, hit.RowIndex);
    }

    [Fact]
    public void Hit_testing_milestones_and_scrolling()
    {
        var (_, model) = Sample(20);
        var ms = model.Rows.First(r => r.IsMilestone);
        var idx = model.RowIndex[ms.Id];
        var scale = new TimelineScale(ms.Start.AddDays(-10), 20);
        var vp = new ChartViewport(50, 60, 2000, 1000);
        var c = ChartGeometry.MilestoneCenter(model.Style, scale, vp, ChartGeometry.RowTop(model.Style, vp, idx), ms.Start);
        Assert.Equal(HitKind.Milestone, ChartHitTester.HitTest(model, scale, vp, c.X, c.Y).Kind);
    }

    [Fact]
    public void Finish_to_start_route_leaves_from_under_the_bar()
    {
        var pred = new ChartGeometry.LinkEnd(100, 200, 10, 26, 18, false);
        var succ = new ChartGeometry.LinkEnd(260, 300, 40, 56, 48, false);
        var (pts, right) = ChartGeometry.RouteLink(DependencyType.FinishToStart, pred, succ, 30);
        Assert.True(right);
        Assert.Equal(new SKPoint(195, 26), pts[0]);   // underside, just inside the end
        Assert.Equal(new SKPoint(260, 48), pts[^1]);  // enters the successor's start
        // overlapping successor goes round via the corridor
        var early = new ChartGeometry.LinkEnd(150, 300, 40, 56, 48, false);
        var (pts2, _) = ChartGeometry.RouteLink(DependencyType.FinishToStart, pred, early, 30);
        Assert.Equal(5, pts2.Count);
        Assert.True(pts2[2].X < early.Left);
    }

    [Fact]
    public void Renderer_draws_without_errors_for_all_zooms_themes_and_options()
    {
        var p = ProjectTemplates.CreateSample(Today);
        var sheet = p.Sheets[0];
        sheet.Chart.ShowBaseline = true;
        sheet.Chart.ShowCriticalPath = true;
        sheet.Chart.ShowProgressText = true;
        sheet.Chart.LabelPosition = BarLabelPosition.Inside;
        var a = SheetAnalyzer.Analyze(p, sheet, Today);
        using var bmp = new SKBitmap(800, 400);
        using var canvas = new SKCanvas(bmp);
        foreach (var theme in BuiltInThemes.All)
        foreach (var mode in Enum.GetValues<BarColorMode>())
        foreach (var (_, ppd) in ZoomPresets.All)
        {
            sheet.Chart.ColorMode = mode;
            var style = ChartStyle.Resolve(sheet.Chart, theme);
            var model = ChartModelBuilder.Build(p, sheet, a, style, new ChartBuildOptions { Today = Today });
            var scale = new TimelineScale(model.DateSpan()!.Value.Start, ppd);
            new GanttRenderer().Render(canvas, model, scale, new ChartViewport(-20, 0, 800, 400),
                new RenderState { Interactive = true, HoverId = model.Rows[2].Id, Selected = new HashSet<Guid> { model.Rows[1].Id } });
        }
        // something was drawn: not all pixels are equal
        var first = bmp.GetPixel(0, 0);
        Assert.Contains(Enumerable.Range(0, 400).SelectMany(y => new[] { bmp.GetPixel(400, y) }), c => c != first);
    }

    [Fact]
    public void Empty_sheet_renders()
    {
        var p = new Project();
        var sheet = new Sheet();
        p.Sheets.Add(sheet);
        var a = SheetAnalyzer.Analyze(p, sheet, Today);
        var model = ChartModelBuilder.Build(p, sheet, a, ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio), new ChartBuildOptions { Today = Today });
        using var bmp = new SKBitmap(300, 200);
        using var canvas = new SKCanvas(bmp);
        new GanttRenderer().Render(canvas, model, new TimelineScale(Today, 10), new ChartViewport(0, 0, 300, 200));
        Assert.Null(model.DateSpan());
    }

    [Fact]
    public void Collapsed_sections_and_filters_hide_rows()
    {
        var p = ProjectTemplates.CreateSample(Today);
        var sheet = p.Sheets[0];
        sheet.Tasks[0].IsCollapsed = true;
        var a = SheetAnalyzer.Analyze(p, sheet, Today);
        var style = ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio);
        var collapsed = ChartModelBuilder.Build(p, sheet, a, style);
        Assert.Equal(sheet.Tasks.Count - 4, collapsed.Rows.Count);
        var expanded = ChartModelBuilder.Build(p, sheet, a, style, new ChartBuildOptions { RespectCollapsed = false });
        Assert.Equal(sheet.Tasks.Count, expanded.Rows.Count);
        var only = ChartModelBuilder.Build(p, sheet, a, style, new ChartBuildOptions { RespectCollapsed = false, OnlyBlocks = new HashSet<Guid> { sheet.Tasks[5].Id } });
        Assert.Equal(4, only.Rows.Count); // Assembly + 3 tasks
        Assert.All(only.Links, l => Assert.Contains(only.Rows, r => r.Id == l.From));
    }

    [Fact]
    public void Colours_follow_mode_and_overrides()
    {
        var p = ProjectTemplates.CreateSample(Today);
        var sheet = p.Sheets[0];
        var a = SheetAnalyzer.Analyze(p, sheet, Today);
        var style = ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio);
        var m = ChartModelBuilder.Build(p, sheet, a, style);
        Assert.Equal(style.PaletteColor(0), m.Rows[1].Color);
        Assert.Equal(style.PaletteColor(1), m.Rows[6].Color);
        sheet.Tasks[5].Color = RgbColor.FromHex("#123456"); // section override is inherited
        m = ChartModelBuilder.Build(p, sheet, a, style);
        Assert.Equal(RgbColor.FromHex("#123456"), m.Rows[6].Color);
        sheet.Chart.ColorMode = BarColorMode.ByCategory;
        m = ChartModelBuilder.Build(p, sheet, a, style);
        var tooling = p.Categories.First(c => c.Name == "Tooling");
        Assert.Equal(tooling.Color, m.Rows.First(r => r.Name == "Creating the moulds").Color);
    }

    [Fact]
    public void Custom_background_derives_readable_surface()
    {
        var s = new ChartSettings();
        var dark = ChartStyle.Resolve(s, BuiltInThemes.Studio, null, RgbColor.FromHex("#101010"));
        Assert.True(dark.Surface.IsDark);
        Assert.True(RgbColor.ContrastRatio(dark.Surface.Text, dark.Surface.Background) > 7);
        var transparent = ChartStyle.Resolve(s, BuiltInThemes.Studio, null, RgbColor.Transparent);
        Assert.Equal(0, transparent.Surface.Background.A);
    }
}
