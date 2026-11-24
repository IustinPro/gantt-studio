using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Templates;
using GanttStudio.Core.Themes;
using GanttStudio.Export;
using GanttStudio.Rendering;
using SkiaSharp;

namespace GanttStudio.Tests.Rendering;

/// <summary>
/// Writes sample renders to $GS_RENDER_DIR for visual review during development.
/// Skipped (passes trivially) when the variable is not set.
/// </summary>
public class VisualSnapshots
{
    private static readonly DateOnly Today = new(2026, 11, 24);

    private static string? Dir => Environment.GetEnvironmentVariable("GS_RENDER_DIR");

    [Fact]
    public void Render_editor_and_exports()
    {
        if (Dir is null) return;
        Directory.CreateDirectory(Dir);
        var project = ProjectTemplates.CreateSample(Today);
        var sheet = project.Sheets[0];
        sheet.Chart.ShowBaseline = false;

        // Editor-style viewport render at several zoom levels
        foreach (var (name, ppd) in ZoomPresets.All)
        {
            sheet.Chart.PixelsPerDay = ppd;
            var analysis = SheetAnalyzer.Analyze(project, sheet, Today);
            var style = ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio, ChartSurface.Light);
            var model = ChartModelBuilder.Build(project, sheet, analysis, style, new ChartBuildOptions { Today = Today });
            var (start, _) = TimelineRange.For(model, ppd, 1100);
            var scale = new TimelineScale(start, ppd);
            var firstDate = model.DateSpan()!.Value.Start.AddDays(-3);
            using var bmp = new SKBitmap(1100, 520);
            using var canvas = new SKCanvas(bmp);
            var selected = new HashSet<Guid> { sheet.Tasks[3].Id };
            new GanttRenderer().Render(canvas, model, scale, new ChartViewport(scale.X(firstDate), 0, 1100, 520),
                new RenderState { Selected = selected, Interactive = true, HoverId = sheet.Tasks[2].Id });
            Save(bmp, $"editor-{name}.png");
        }

        // Dark editor surface
        {
            sheet.Chart.PixelsPerDay = 9;
            sheet.Chart.ShowCriticalPath = true;
            var analysis = SheetAnalyzer.Analyze(project, sheet, Today);
            var style = ChartStyle.Resolve(sheet.Chart, BuiltInThemes.Studio, ChartSurface.Dark);
            var model = ChartModelBuilder.Build(project, sheet, analysis, style, new ChartBuildOptions { Today = Today });
            var scale = new TimelineScale(model.DateSpan()!.Value.Start.AddDays(-3), 9);
            using var bmp = new SKBitmap(1100, 520);
            using var canvas = new SKCanvas(bmp);
            new GanttRenderer().Render(canvas, model, scale, new ChartViewport(0, 0, 1100, 520));
            Save(bmp, "editor-dark.png");
            sheet.Chart.ShowCriticalPath = false;
        }

        // Exports
        sheet.Chart.ShowBaseline = true;
        foreach (var theme in new[] { "studio", "midnight", "paper" })
        {
            var job = ExportJob.For(project, sheet, new ExportOptions { Format = ExportFormat.Png, Dpi = 96, ThemeId = theme, IncludeNotes = theme == "studio" }, Today);
            Exporter.Export(job, Path.Combine(Dir, $"export-{theme}.png"));
        }
        var pdfJob = ExportJob.For(project, sheet, new ExportOptions { Format = ExportFormat.Pdf, Scope = ExportScope.AllSheets, IncludeNotes = true }, Today);
        Exporter.Export(pdfJob, Path.Combine(Dir, "export.pdf"));
        var pages = Exporter.PreviewPages(pdfJob);
        for (var i = 0; i < pages.Count; i++)
        {
            using var b = Exporter.RenderBitmap(pages[i], 1.4f, SKColors.White);
            Save(b, $"pdf-page{i + 1}.png");
        }
        Exporter.Export(ExportJob.For(project, sheet, new ExportOptions { Format = ExportFormat.Xlsx }, Today), Path.Combine(Dir, "export.xlsx"));
        Exporter.Export(ExportJob.For(project, sheet, new ExportOptions { Format = ExportFormat.Svg }, Today), Path.Combine(Dir, "export.svg"));
    }

    private static void Save(SKBitmap bmp, string name)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(Path.Combine(Dir!, name));
        data.SaveTo(fs);
    }
}
