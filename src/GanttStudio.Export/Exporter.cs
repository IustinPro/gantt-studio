using GanttStudio.Core;
using SkiaSharp;

namespace GanttStudio.Export;

public sealed record ExportResult(IReadOnlyList<string> Files, IReadOnlyList<string> Warnings);

/// <summary>Entry point for writing exports to disk and rendering previews.</summary>
public static class Exporter
{
    /// <summary>Largest raster we will allocate (pixels per side / total) before reducing resolution.</summary>
    public const int MaxPixelsPerSide = 32000;
    public const long MaxTotalPixels = 160_000_000;

    public static string Extension(ExportFormat f) => f switch
    {
        ExportFormat.Png => ".png",
        ExportFormat.Jpeg => ".jpg",
        ExportFormat.Svg => ".svg",
        ExportFormat.Pdf => ".pdf",
        ExportFormat.Xlsx => ".xlsx",
        ExportFormat.Csv => ".csv",
        _ => ".bin",
    };

    public static string FilterName(ExportFormat f) => f switch
    {
        ExportFormat.Png => "PNG image",
        ExportFormat.Jpeg => "JPEG image",
        ExportFormat.Svg => "SVG vector image",
        ExportFormat.Pdf => "PDF document",
        ExportFormat.Xlsx => "Excel workbook",
        ExportFormat.Csv => "CSV (comma separated)",
        _ => "File",
    };

    public static ExportResult Export(ExportJob job, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var warnings = new List<string>();
        var files = new List<string>();
        try
        {
            switch (job.Options.Format)
            {
                case ExportFormat.Pdf:
                    WritePdf(job, path);
                    files.Add(path);
                    break;
                case ExportFormat.Csv:
                    CsvExporter.Write(job, path);
                    files.Add(path);
                    break;
                case ExportFormat.Xlsx:
                    XlsxExporter.Write(job, path);
                    files.Add(path);
                    break;
                default:
                    var pages = ExportComposer.ComposeImages(job, job.Options.Format != ExportFormat.Jpeg);
                    for (var i = 0; i < pages.Count; i++)
                    {
                        var target = pages.Count == 1 ? path : SuffixPath(path, pages[i].SheetName, i);
                        if (job.Options.Format == ExportFormat.Svg) WriteSvg(pages[i], target);
                        else
                        {
                            var w = WriteRaster(pages[i], target, job.Options);
                            if (w is not null) warnings.Add(w);
                        }
                        files.Add(target);
                    }
                    break;
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException($"You don't have permission to write to “{path}”.", ex);
        }
        return new ExportResult(files, warnings);
    }

    /// <summary>Pages for the preview pane, matching what the chosen format will produce.</summary>
    public static IReadOnlyList<ExportPage> PreviewPages(ExportJob job) => job.Options.Format switch
    {
        ExportFormat.Pdf => ExportComposer.ComposePaged(job),
        ExportFormat.Jpeg => ExportComposer.ComposeImages(job, false),
        _ => ExportComposer.ComposeImages(job, true),
    };

    /// <summary>Renders a page to an RGBA bitmap at the given scale (1 = page units).</summary>
    public static SKBitmap RenderBitmap(ExportPage page, float scale, SKColor? background = null)
    {
        var w = Math.Max(1, (int)Math.Ceiling(page.Width * scale));
        var h = Math.Max(1, (int)Math.Ceiling(page.Height * scale));
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(background ?? SKColors.Transparent);
        canvas.Scale(scale);
        page.Draw(canvas);
        canvas.Flush();
        return bmp;
    }

    /// <summary>Clamps a requested scale so the bitmap stays within sensible memory limits.</summary>
    public static float SafeScale(ExportPage page, float requested)
    {
        var s = requested;
        if (page.Width * s > MaxPixelsPerSide) s = MaxPixelsPerSide / page.Width;
        if (page.Height * s > MaxPixelsPerSide) s = MaxPixelsPerSide / page.Height;
        var total = (double)page.Width * s * page.Height * s;
        if (total > MaxTotalPixels) s *= (float)Math.Sqrt(MaxTotalPixels / total);
        return Math.Max(0.05f, s);
    }

    private static string? WriteRaster(ExportPage page, string path, ExportOptions o)
    {
        var scale = SafeScale(page, o.Scale);
        string? warning = null;
        if (scale < o.Scale - 0.01f)
            warning = $"The image was exported at {Math.Round(scale * 96)} DPI instead of {o.Dpi} DPI because the chart is very large.";
        var jpeg = o.Format == ExportFormat.Jpeg;
        using var bmp = RenderBitmap(page, scale, jpeg ? page.Background ?? SKColors.White : null);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? Math.Clamp(o.JpegQuality, 40, 100) : 100);
        if (data is null) throw new IOException("The image could not be encoded.");
        using var fs = File.Create(path);
        data.SaveTo(fs);
        return warning;
    }

    private static void WriteSvg(ExportPage page, string path)
    {
        using var fs = File.Create(path);
        using (var canvas = SKSvgCanvas.Create(new SKRect(0, 0, page.Width, page.Height), fs))
        {
            page.Draw(canvas);
        }
        fs.Flush();
    }

    private static void WritePdf(ExportJob job, string path)
    {
        var pages = ExportComposer.ComposePaged(job);
        using var fs = File.Create(path);
        var meta = new SKDocumentPdfMetadata
        {
            Title = job.Options.Title ?? job.Project.Name,
            Subject = job.Project.Subtitle,
            Author = string.IsNullOrWhiteSpace(job.Project.Owner) ? null : job.Project.Owner,
            Creator = AppInfo.Name,
            Producer = AppInfo.Name,
            Creation = DateTime.Now,
            Modified = DateTime.Now,
            RasterDpi = 300,
        };
        using var doc = SKDocument.CreatePdf(fs, meta) ?? throw new IOException("PDF output is not available.");
        foreach (var page in pages)
        {
            var canvas = doc.BeginPage(page.Width, page.Height);
            page.Draw(canvas);
            doc.EndPage();
        }
        doc.Close();
    }

    internal static string SuffixPath(string path, string sheetName, int index)
    {
        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        var safe = string.Concat(sheetName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (safe.Length == 0) safe = $"sheet{index + 1}";
        return Path.Combine(dir, $"{name} - {safe}{ext}");
    }
}
