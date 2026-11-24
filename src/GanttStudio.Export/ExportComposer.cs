using System.Globalization;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Text;
using GanttStudio.Core.Themes;
using GanttStudio.Rendering;
using SkiaSharp;

namespace GanttStudio.Export;

/// <summary>Input for an export: what to export and how.</summary>
public sealed class ExportJob
{
    public required Project Project { get; init; }

    /// <summary>Sheets to export, in order.</summary>
    public required IReadOnlyList<Sheet> Sheets { get; init; }
    public required ExportOptions Options { get; init; }
    public required DateOnly Today { get; init; }

    /// <summary>Resolves custom themes by id; built-in themes are found automatically.</summary>
    public Func<string, ChartTheme?>? ThemeResolver { get; init; }

    public static ExportJob For(Project project, Sheet? current, ExportOptions options, DateOnly today, Func<string, ChartTheme?>? themes = null) => new()
    {
        Project = project,
        Sheets = options.Scope == ExportScope.AllSheets || current is null ? project.Sheets : [current],
        Options = options,
        Today = today,
        ThemeResolver = themes,
    };
}

/// <summary>A composed page. Units are pixels for images and points for PDF/print.</summary>
public sealed class ExportPage
{
    public required float Width { get; init; }
    public required float Height { get; init; }
    public required string SheetName { get; init; }
    internal Action<SKCanvas> Paint { get; init; } = _ => { };

    /// <summary>Background to clear with before painting (null = leave transparent).</summary>
    public SKColor? Background { get; init; }

    public void Draw(SKCanvas canvas)
    {
        if (Background is { } bg) canvas.Clear(bg);
        Paint(canvas);
    }
}

/// <summary>
/// Lays out presentation-quality chart documents: title block, task table and timeline,
/// legend, optional notes appendix and footer. Produces pages for images (one tall page per
/// sheet) or for paged output (PDF, print) with the column header repeated on every page.
/// </summary>
public static class ExportComposer
{
    private const float ImageMargin = 36;
    private const float PageMargin = 30;
    private const float Gap = 18;

    // ------------------------------------------------------------------ layout of one sheet

    internal sealed class SheetLayout
    {
        public required Sheet Sheet { get; init; }
        public required ChartModel Model { get; init; }
        public required SheetAnalysis Analysis { get; init; }
        public required IReadOnlyList<TableColumn> Columns { get; init; }
        public required float TableWidth { get; init; }
        public required TimelineScale Scale { get; init; }
        public required float TimelineWidth { get; init; }
        public required DateOnly RangeStart { get; init; }
        public required DateOnly RangeEnd { get; init; }
        public float ChartWidth => TableWidth + TimelineWidth;
        public ChartStyle Style => Model.Style;
    }

    public static ChartTheme ResolveTheme(ExportJob job, Sheet sheet)
    {
        var id = job.Options.ThemeId ?? sheet.Chart.ThemeId;
        return job.ThemeResolver?.Invoke(id) ?? BuiltInThemes.Find(id) ?? BuiltInThemes.Studio;
    }

    private static RgbColor? BackgroundOverride(ExportOptions o, bool allowTransparent) => o.Background switch
    {
        ExportBackground.White => RgbColor.White,
        ExportBackground.Transparent => allowTransparent ? RgbColor.Transparent : RgbColor.White,
        ExportBackground.Custom => o.CustomBackground ?? RgbColor.White,
        _ => null,
    };

    internal static SheetLayout Layout(ExportJob job, Sheet sheet, bool allowTransparent, double? forcedPixelsPerDay = null, float? fitTimelineWidth = null)
    {
        var o = job.Options;
        var analysis = SheetAnalyzer.Analyze(job.Project, sheet, job.Today);
        var style = ChartStyle.Resolve(sheet.Chart, ResolveTheme(job, sheet), null, BackgroundOverride(o, allowTransparent));
        var model = ChartModelBuilder.Build(job.Project, sheet, analysis, style, new ChartBuildOptions
        {
            RespectCollapsed = !o.ExpandCollapsed,
            OnlyBlocks = job.Sheets.Count == 1 ? o.OnlyBlocks : null,
            Today = job.Today,
        });

        if (o.RangeStart is { } rs && o.RangeEnd is { } re && o.HideRowsOutsideRange)
            model = FilterToRange(model, rs, re);

        var columns = o.IncludeTable ? TableRenderer.ColumnsFor(sheet.Chart, true) : [];
        var tableWidth = TableRenderer.TotalWidth(columns);

        double ppd = forcedPixelsPerDay ?? o.PixelsPerDay ?? sheet.Chart.PixelsPerDay;
        DateOnly start, end;
        if (o.RangeStart is { } a && o.RangeEnd is { } b && b >= a)
        {
            (start, end) = (a, b);
            if (fitTimelineWidth is { } fw) ppd = fw / (end.DayNumber - start.DayNumber + 1);
        }
        else if (fitTimelineWidth is { } fw)
        {
            var span = model.DateSpan() ?? (job.Today, job.Today.AddDays(30));
            ppd = fw / Math.Max(1, span.Finish.DayNumber - span.Start.DayNumber + 1);
            for (var i = 0; i < 3; i++)
            {
                (start, end) = TimelineRange.ForExport(model, ppd);
                ppd = fw / (end.DayNumber - start.DayNumber + 1);
            }
            (start, end) = TimelineRange.ForExport(model, ppd);
            ppd = fw / (end.DayNumber - start.DayNumber + 1);
        }
        else
        {
            (start, end) = TimelineRange.ForExport(model, ppd);
        }
        ppd = Math.Clamp(ppd, 0.02, ChartSettings.MaxPixelsPerDay);
        var timelineWidth = (float)((end.DayNumber - start.DayNumber + 1) * ppd);
        return new SheetLayout
        {
            Sheet = sheet,
            Model = model,
            Analysis = analysis,
            Columns = columns,
            TableWidth = tableWidth,
            Scale = new TimelineScale(start, ppd),
            TimelineWidth = timelineWidth,
            RangeStart = start,
            RangeEnd = end,
        };
    }

    /// <summary>Keeps rows that overlap [start, end] plus the sections that contain them.</summary>
    internal static ChartModel FilterToRange(ChartModel model, DateOnly start, DateOnly end)
    {
        var rows = model.Rows;
        var keep = new bool[rows.Count];
        var stack = new List<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            while (stack.Count > 0 && rows[stack[^1]].Level >= rows[i].Level) stack.RemoveAt(stack.Count - 1);
            var r = rows[i];
            var overlaps = r.HasSchedule && r.Finish >= start && r.Start <= end;
            if (overlaps && !r.IsSection)
            {
                keep[i] = true;
                foreach (var p in stack) keep[p] = true;
            }
            stack.Add(i);
        }
        var kept = rows.Where((_, i) => keep[i]).ToList();
        var ids = kept.Select(r => r.Id).ToHashSet();
        return new ChartModel
        {
            Rows = kept,
            Links = model.Links.Where(l => ids.Contains(l.From) && ids.Contains(l.To)).ToList(),
            Calendar = model.Calendar,
            Today = model.Today,
            Settings = model.Settings,
            Style = model.Style,
            Title = model.Title,
            Subtitle = model.Subtitle,
        };
    }

    // ------------------------------------------------------------------ images

    /// <summary>One page per sheet containing the whole chart (PNG, JPEG, SVG).</summary>
    public static IReadOnlyList<ExportPage> ComposeImages(ExportJob job, bool allowTransparent)
    {
        var pages = new List<ExportPage>();
        foreach (var sheet in job.Sheets)
        {
            var L = Layout(job, sheet, allowTransparent);
            var width = MathF.Ceiling(ImageMargin * 2 + L.ChartWidth);
            var titleH = job.Options.IncludeTitle ? MeasureTitle(job, L, width - ImageMargin * 2) : 0;
            var chartH = L.Style.HeaderHeight + L.Model.Rows.Count * L.Style.RowHeight;
            var legend = job.Options.IncludeLegend ? LegendItems(L) : [];
            var legendH = legend.Count > 0 ? MeasureLegend(L, legend, width - ImageMargin * 2) : 0;
            var notes = job.Options.IncludeNotes ? NoteEntries(L) : [];
            var notesH = notes.Count > 0 ? MeasureNotes(L, notes, width - ImageMargin * 2) : 0;
            var footerH = job.Options.IncludeFooter ? 26f : 0;
            var height = MathF.Ceiling(ImageMargin + (titleH > 0 ? titleH + Gap : 0) + chartH + (legendH > 0 ? Gap + legendH : 0)
                + (notesH > 0 ? Gap * 1.5f + notesH : 0) + (footerH > 0 ? Gap + footerH : 0) + ImageMargin);
            var bg = L.Style.Surface.Background;
            var page = new ExportPage
            {
                Width = width,
                Height = height,
                SheetName = sheet.Name,
                Background = bg.A > 0 ? bg.ToSkColor() : null,
                Paint = canvas =>
                {
                    var y = ImageMargin;
                    if (titleH > 0)
                    {
                        DrawTitle(canvas, job, L, ImageMargin, y, width - ImageMargin * 2);
                        y += titleH + Gap;
                    }
                    DrawChart(canvas, L, ImageMargin, y, 0, L.Model.Rows.Count);
                    y += chartH;
                    if (legendH > 0)
                    {
                        y += Gap;
                        DrawLegend(canvas, L, legend, ImageMargin, y, width - ImageMargin * 2);
                        y += legendH;
                    }
                    if (notesH > 0)
                    {
                        y += Gap * 1.5f;
                        DrawNotes(canvas, L, notes, 0, notes.Count, ImageMargin, y, width - ImageMargin * 2, true);
                        y += notesH;
                    }
                    if (footerH > 0)
                        DrawFooter(canvas, job, L, ImageMargin, height - ImageMargin - footerH + 8, width - ImageMargin * 2, null);
                },
            };
            pages.Add(page);
        }
        return pages;
    }

    // ------------------------------------------------------------------ paged output

    /// <summary>Pages for PDF and printing. Sizes are in points.</summary>
    public static IReadOnlyList<ExportPage> ComposePaged(ExportJob job)
    {
        var o = job.Options;
        var (pw, ph) = PageSizes.Points(o.PageSize);
        if (o.Landscape) (pw, ph) = (ph, pw);
        var contentW = pw - PageMargin * 2;
        var footerH = o.IncludeFooter ? 22f : 0f;
        var pageSpecs = new List<(SheetLayout L, float K, Action<SKCanvas, int, int> Paint)>();

        foreach (var sheet in job.Sheets)
        {
            // Scale factor k maps layout pixels to points. Keep text at natural size where
            // possible; shrink only if the table alone would dominate the page.
            var probe = Layout(job, sheet, false);
            var k = 1f;
            if (probe.TableWidth > contentW * 0.55f) k = contentW * 0.55f / probe.TableWidth;
            SheetLayout L;
            if (o.FitToPageWidth)
            {
                L = Layout(job, sheet, false, fitTimelineWidth: MathF.Max(120, contentW / k - probe.TableWidth));
            }
            else
            {
                L = probe;
                k = MathF.Min(1f, contentW / L.ChartWidth);
            }

            var usableH = (ph - PageMargin * 2 - footerH - (footerH > 0 ? 8 : 0)) / k;
            var widthPx = contentW / k;
            var header = L.Style.HeaderHeight;
            var rh = L.Style.RowHeight;
            var legend = o.IncludeLegend ? LegendItems(L) : [];
            var notes = o.IncludeNotes ? NoteEntries(L) : [];
            var capturedL = L;

            // Simple flow layout: blocks are appended to the current page until one doesn't fit.
            var current = new List<Action<SKCanvas>>();
            var y = 0f;
            void NewPage()
            {
                if (current.Count > 0)
                {
                    var actions = current.ToArray();
                    pageSpecs.Add((capturedL, k, (canvas, _, _) => { foreach (var a in actions) a(canvas); }));
                }
                current = [];
                y = 0;
            }
            void Place(float height, Action<SKCanvas, float> draw)
            {
                var at = y;
                current.Add(canvas => draw(canvas, at));
                y += height;
            }

            if (o.IncludeTitle)
                Place(MeasureTitle(job, L, widthPx) + Gap, (c, at) => DrawTitle(c, job, capturedL, 0, at, widthPx));

            var row = 0;
            var rowCount = L.Model.Rows.Count;
            while (row < rowCount || (row == 0 && rowCount == 0))
            {
                var fit = (int)Math.Floor((usableH - y - header) / rh);
                if (fit < 1 && current.Count > 0)
                {
                    NewPage();
                    continue;
                }
                var take = Math.Clamp(fit, 1, Math.Max(1, rowCount - row));
                if (rowCount == 0) take = 0;
                var from = row;
                Place(header + take * rh, (c, at) => DrawChart(c, capturedL, 0, at, from, take));
                row += take;
                if (rowCount == 0) break;
            }

            if (legend.Count > 0)
            {
                var lh = MeasureLegend(L, legend, widthPx);
                if (y + Gap + lh > usableH) NewPage();
                else y += Gap;
                Place(lh, (c, at) => DrawLegend(c, capturedL, legend, 0, at, widthPx));
            }

            if (notes.Count > 0)
            {
                const float headingH = 30;
                var first = MeasureNote(L, notes[0], widthPx);
                if (y + Gap * 1.5f + headingH + first > usableH) NewPage();
                else y += Gap * 1.5f;
                var chunkStart = 0;
                var heading = true;
                var chunkTop = y;
                var chunkH = headingH;
                for (var i = 0; i < notes.Count; i++)
                {
                    var h = MeasureNote(L, notes[i], widthPx);
                    if (chunkTop + chunkH + h > usableH && i > chunkStart)
                    {
                        var (a, b, hd) = (chunkStart, i, heading);
                        Place(chunkH, (c, at) => DrawNotes(c, capturedL, notes, a, b, 0, at, widthPx, hd));
                        NewPage();
                        chunkStart = i;
                        heading = false;
                        chunkTop = y;
                        chunkH = 0;
                    }
                    chunkH += h;
                }
                var (s0, s1, sh) = (chunkStart, notes.Count, heading);
                Place(chunkH, (c, at) => DrawNotes(c, capturedL, notes, s0, s1, 0, at, widthPx, sh));
            }
            NewPage();
        }

        var total = pageSpecs.Count;
        var pages = new List<ExportPage>(total);
        for (var i = 0; i < total; i++)
        {
            var (L, k, paint) = pageSpecs[i];
            var pageNo = i + 1;
            var bg = L.Style.Surface.Background;
            pages.Add(new ExportPage
            {
                Width = pw,
                Height = ph,
                SheetName = L.Sheet.Name,
                Background = bg.A > 0 ? bg.ToSkColor() : SKColors.White,
                Paint = canvas =>
                {
                    canvas.Save();
                    canvas.Translate(PageMargin, PageMargin);
                    canvas.Scale(k);
                    paint(canvas, pageNo, total);
                    canvas.Restore();
                    if (footerH > 0)
                    {
                        canvas.Save();
                        canvas.Translate(PageMargin, ph - PageMargin - footerH + 8);
                        DrawFooter(canvas, job, L, 0, 0, contentW, (pageNo, total));
                        canvas.Restore();
                    }
                },
            });
        }
        return pages;
    }

    // ------------------------------------------------------------------ blocks

    private static string DateRangeText(SheetLayout L)
    {
        var span = L.Model.DateSpan();
        if (span is null) return string.Empty;
        var fmt = L.Sheet.Chart.DateFormat;
        return $"{DateFormats.Format(span.Value.Start, fmt)} – {DateFormats.Format(span.Value.Finish, fmt)}";
    }

    private static string MetaLine(ExportJob job, SheetLayout L)
    {
        var parts = new List<string>();
        var range = DateRangeText(L);
        if (range.Length > 0) parts.Add(range);
        var st = L.Analysis.Statistics;
        if (st.Duration > 0)
            parts.Add($"{st.Duration} {(job.Project.Calendar.UsesWorkingDays ? "working days" : "days")}");
        parts.Add($"{st.PercentComplete:0}% complete");
        if (!string.IsNullOrWhiteSpace(job.Project.Owner)) parts.Add($"Prepared by {job.Project.Owner}");
        return string.Join("   ·   ", parts);
    }

    private static string TitleText(ExportJob job, SheetLayout L)
    {
        var title = job.Options.Title is { Length: > 0 } t ? t : job.Project.Name;
        return job.Project.Sheets.Count > 1 && job.Options.Title is null ? $"{title} — {L.Sheet.Name}" : title;
    }

    private static string SubtitleText(ExportJob job) => job.Options.Subtitle ?? job.Project.Subtitle;

    internal static float MeasureTitle(ExportJob job, SheetLayout L, float width)
    {
        var h = 30f;
        if (!string.IsNullOrWhiteSpace(SubtitleText(job))) h += 21;
        h += 22;
        return h;
    }

    internal static void DrawTitle(SKCanvas canvas, ExportJob job, SheetLayout L, float x, float y, float width)
    {
        var s = L.Style;
        using var titleFont = Fonts.Font(s.FontFamily, 22, SKFontStyleWeight.SemiBold);
        using var subFont = Fonts.Font(s.FontFamily, 13.5f);
        using var metaFont = Fonts.Font(s.FontFamily, 11);
        using var paint = new SKPaint { IsAntialias = true };
        var cy = y;
        paint.Color = s.Surface.Text.ToSkColor();
        canvas.DrawText(Fonts.Fit(titleFont, TitleText(job, L), width), x, cy + 22, SKTextAlign.Left, titleFont, paint);
        cy += 30;
        var sub = SubtitleText(job);
        if (!string.IsNullOrWhiteSpace(sub))
        {
            paint.Color = s.Surface.Text.WithOpacity(0.78).ToSkColor();
            canvas.DrawText(Fonts.Fit(subFont, sub, width), x, cy + 15, SKTextAlign.Left, subFont, paint);
            cy += 21;
        }
        paint.Color = s.Surface.TextMuted.ToSkColor();
        canvas.DrawText(Fonts.Fit(metaFont, MetaLine(job, L), width), x, cy + 15, SKTextAlign.Left, metaFont, paint);
    }

    internal static void DrawChart(SKCanvas canvas, SheetLayout L, float x, float y, int firstRow, int count)
    {
        var s = L.Style;
        var h = s.HeaderHeight + count * s.RowHeight;
        if (L.TableWidth > 0)
        {
            canvas.Save();
            canvas.Translate(x, y);
            canvas.ClipRect(new SKRect(0, 0, L.TableWidth, h));
            TableRenderer.Render(canvas, L.Model, L.Columns, firstRow, count, true);
            canvas.Restore();
        }
        canvas.Save();
        canvas.Translate(x + L.TableWidth, y);
        new GanttRenderer().Render(canvas, L.Model, L.Scale, new ChartViewport(0, firstRow * s.RowHeight, L.TimelineWidth, h));
        canvas.Restore();

        using var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = s.Surface.GridLineStrong.ToSkColor() };
        canvas.DrawRect(new SKRect(x + 0.5f, y + 0.5f, x + L.ChartWidth - 0.5f, y + h - 0.5f), border);
    }

    internal sealed record LegendItem(string Label, RgbColor Color, string Kind);

    internal static List<LegendItem> LegendItems(SheetLayout L)
    {
        var items = new List<LegendItem>();
        var set = L.Sheet.Chart;
        var theme = L.Style.Theme;
        var model = L.Model;
        switch (set.ColorMode)
        {
            case BarColorMode.BySection:
                foreach (var r in model.Rows.Where(r => r.Level == 0 && r.IsSection))
                    items.Add(new LegendItem(r.Name, ChildColor(model, r), "bar"));
                break;
            case BarColorMode.ByCategory:
                foreach (var name in model.Rows.Where(r => !r.IsSection && !r.IsMilestone && r.CategoryName.Length > 0)
                             .GroupBy(r => r.CategoryName).Select(g => (g.Key, g.First().Color)))
                    items.Add(new LegendItem(name.Key, name.Color, "bar"));
                break;
            case BarColorMode.ByStatus:
                foreach (var st in Enum.GetValues<WorkStatus>())
                    items.Add(new LegendItem(st.ToDisplay(), theme.StatusColors.Count > (int)st ? theme.StatusColors[(int)st] : theme.PaletteColor(0), "bar"));
                break;
        }
        if (model.Rows.Any(r => r.IsMilestone)) items.Add(new LegendItem("Milestone", theme.Milestone, "milestone"));
        if (model.Rows.Any(r => r.IsSection)) items.Add(new LegendItem("Section", theme.SectionBar, "summary"));
        if (set.ShowProgress) items.Add(new LegendItem("Progress", L.Style.PaletteColor(0), "progress"));
        if (set.ShowDependencies && model.Links.Count > 0) items.Add(new LegendItem("Dependency", theme.Dependency, "link"));
        if (set.ShowToday && model.Today >= L.RangeStart && model.Today <= L.RangeEnd) items.Add(new LegendItem("Today", theme.Today, "today"));
        if (set.ShowBaseline && model.Rows.Any(r => r.BaselineStart is not null)) items.Add(new LegendItem("Baseline", theme.Baseline, "baseline"));
        if (set.ShowCriticalPath && model.Rows.Any(r => r.IsCritical)) items.Add(new LegendItem("Critical path", theme.Critical, "critical"));
        if (set.HighlightOverdue && model.Rows.Any(r => r.IsOverdue && !r.IsSection)) items.Add(new LegendItem("Overdue", theme.Overdue, "overdue"));
        return items;
    }

    private static RgbColor ChildColor(ChartModel model, ChartRow section)
    {
        var idx = model.RowIndex[section.Id];
        for (var i = idx + 1; i < model.Rows.Count && model.Rows[i].Level > section.Level; i++)
            if (model.Rows[i].Kind == TaskKind.Task) return model.Rows[i].Color;
        return section.Color;
    }

    private const float LegendRowHeight = 22;

    private static float LegendItemWidth(SKFont font, LegendItem item) => 22 + font.MeasureText(item.Label) + 22;

    internal static float MeasureLegend(SheetLayout L, List<LegendItem> items, float width)
    {
        using var font = Fonts.Font(L.Style.FontFamily, 11);
        var x = 0f;
        var lines = 1;
        foreach (var it in items)
        {
            var w = LegendItemWidth(font, it);
            if (x > 0 && x + w > width)
            {
                lines++;
                x = 0;
            }
            x += w;
        }
        return lines * LegendRowHeight;
    }

    internal static void DrawLegend(SKCanvas canvas, SheetLayout L, List<LegendItem> items, float x0, float y0, float width)
    {
        var s = L.Style;
        using var font = Fonts.Font(s.FontFamily, 11);
        using var fill = new SKPaint { IsAntialias = true };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f };
        using var text = new SKPaint { IsAntialias = true, Color = s.Surface.TextMuted.ToSkColor() };
        var x = 0f;
        var y = y0;
        foreach (var it in items)
        {
            var w = LegendItemWidth(font, it);
            if (x > 0 && x + w > width)
            {
                x = 0;
                y += LegendRowHeight;
            }
            var cx = x0 + x;
            var cy = y + LegendRowHeight / 2f;
            fill.Color = it.Color.ToSkColor();
            stroke.Color = it.Color.ToSkColor();
            switch (it.Kind)
            {
                case "milestone":
                    using (var d = new SKPath())
                    {
                        d.MoveTo(cx + 8, cy - 6); d.LineTo(cx + 14, cy); d.LineTo(cx + 8, cy + 6); d.LineTo(cx + 2, cy); d.Close();
                        canvas.DrawPath(d, fill);
                    }
                    break;
                case "summary":
                    canvas.DrawRect(new SKRect(cx, cy - 3, cx + 16, cy + 1), fill);
                    break;
                case "progress":
                    fill.Color = s.Track(it.Color).ToSkColor();
                    canvas.DrawRoundRect(new SKRect(cx, cy - 5, cx + 16, cy + 5), 2.5f, 2.5f, fill);
                    fill.Color = it.Color.ToSkColor();
                    canvas.Save();
                    canvas.ClipRect(new SKRect(cx, cy - 5, cx + 9, cy + 5));
                    canvas.DrawRoundRect(new SKRect(cx, cy - 5, cx + 16, cy + 5), 2.5f, 2.5f, fill);
                    canvas.Restore();
                    break;
                case "link":
                    canvas.DrawLine(cx, cy, cx + 12, cy, stroke);
                    using (var a = new SKPath())
                    {
                        a.MoveTo(cx + 16, cy); a.LineTo(cx + 11, cy - 3.5f); a.LineTo(cx + 11, cy + 3.5f); a.Close();
                        canvas.DrawPath(a, fill);
                    }
                    break;
                case "today":
                    stroke.StrokeWidth = 2;
                    canvas.DrawLine(cx + 8, cy - 7, cx + 8, cy + 7, stroke);
                    stroke.StrokeWidth = 1.4f;
                    break;
                case "baseline":
                    canvas.DrawRoundRect(new SKRect(cx, cy - 2, cx + 16, cy + 2), 1.5f, 1.5f, fill);
                    break;
                case "critical":
                    canvas.DrawRoundRect(new SKRect(cx + 1, cy - 5, cx + 15, cy + 5), 2.5f, 2.5f, stroke);
                    break;
                case "overdue":
                    canvas.DrawCircle(cx + 8, cy, 3.5f, fill);
                    break;
                default:
                    canvas.DrawRoundRect(new SKRect(cx, cy - 5, cx + 16, cy + 5), 2.5f, 2.5f, fill);
                    break;
            }
            canvas.DrawText(it.Label, cx + 22, Fonts.CenterBaseline(font, cy), SKTextAlign.Left, font, text);
            x += w;
        }
    }

    internal sealed record NoteEntry(string Wbs, string Name, string Description, string Notes);

    internal static List<NoteEntry> NoteEntries(SheetLayout L) =>
        L.Model.Rows.Where(r => !string.IsNullOrWhiteSpace(r.Description) || !string.IsNullOrWhiteSpace(r.Notes))
            .Select(r => new NoteEntry(r.Wbs, r.Name, r.Description.Trim(), r.Notes.Trim()))
            .ToList();

    internal static float MeasureNote(SheetLayout L, NoteEntry e, float width)
    {
        using var font = Fonts.Font(L.Style.FontFamily, 11);
        var lines = 0;
        if (e.Description.Length > 0) lines += TextLayout.Wrap(font, e.Description, width - 70).Count;
        if (e.Notes.Length > 0) lines += TextLayout.Wrap(font, e.Notes, width - 70).Count;
        return 20 + lines * 15 + 10;
    }

    internal static float MeasureNotes(SheetLayout L, List<NoteEntry> notes, float width) =>
        30 + notes.Sum(n => MeasureNote(L, n, width));

    internal static void DrawNotes(SKCanvas canvas, SheetLayout L, List<NoteEntry> notes, int from, int to, float x, float y, float width, bool heading)
    {
        var s = L.Style;
        using var head = Fonts.Font(s.FontFamily, 14, SKFontStyleWeight.SemiBold);
        using var bold = Fonts.Font(s.FontFamily, 11.5f, SKFontStyleWeight.SemiBold);
        using var font = Fonts.Font(s.FontFamily, 11);
        using var paint = new SKPaint { IsAntialias = true };
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = s.Surface.GridLine.ToSkColor() };
        var cy = y;
        if (heading)
        {
            paint.Color = s.Surface.Text.ToSkColor();
            canvas.DrawText("Notes and descriptions", x, cy + 16, SKTextAlign.Left, head, paint);
            cy += 30;
        }
        for (var i = from; i < to; i++)
        {
            var e = notes[i];
            paint.Color = s.Surface.TextMuted.ToSkColor();
            canvas.DrawText(e.Wbs, x, cy + 14, SKTextAlign.Left, bold, paint);
            paint.Color = s.Surface.Text.ToSkColor();
            canvas.DrawText(Fonts.Fit(bold, e.Name, width - 70), x + 56, cy + 14, SKTextAlign.Left, bold, paint);
            var ly = cy + 20;
            foreach (var (label, body) in new[] { ("", e.Description), ("Notes: ", e.Notes) })
            {
                if (body.Length == 0) continue;
                paint.Color = s.Surface.Text.WithOpacity(0.85).ToSkColor();
                foreach (var l in TextLayout.Wrap(font, label + body, width - 70))
                {
                    canvas.DrawText(l, x + 56, ly + 12, SKTextAlign.Left, font, paint);
                    ly += 15;
                }
            }
            cy = ly + 10;
            canvas.DrawLine(x, cy - 5.5f, x + width, cy - 5.5f, line);
        }
    }

    internal static void DrawFooter(SKCanvas canvas, ExportJob job, SheetLayout L, float x, float y, float width, (int Page, int Count)? page)
    {
        var s = L.Style;
        using var font = Fonts.Font(s.FontFamily, page is null ? 9.5f : 8f);
        using var paint = new SKPaint { IsAntialias = true, Color = s.Surface.TextMuted.ToSkColor() };
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.75f, Color = s.Surface.GridLineStrong.ToSkColor() };
        canvas.DrawLine(x, y, x + width, y, line);
        var left = job.Options.FooterText is { Length: > 0 } ft ? ft : $"{job.Project.Name}  ·  {L.Sheet.Name}";
        var right = $"Generated {job.Today.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}";
        if (page is { } p) right += $"   ·   Page {p.Page} of {p.Count}";
        var rw = font.MeasureText(right);
        canvas.DrawText(Fonts.Fit(font, left, width - rw - 24), x, y + 14, SKTextAlign.Left, font, paint);
        canvas.DrawText(right, x + width, y + 14, SKTextAlign.Right, font, paint);
    }
}

internal static class ExportColorExtensions
{
    public static SKColor ToSkColor(this RgbColor c) => new(c.R, c.G, c.B, c.A);
}
