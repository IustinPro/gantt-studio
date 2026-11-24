using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GanttStudio.App.Infrastructure;
using GanttStudio.Export;
using GanttStudio.ViewModels.Services;
using SkiaSharp;

namespace GanttStudio.App.Services;

/// <summary>Prints composed export pages through the standard Windows print dialog.</summary>
public sealed class WpfPrintService : IPrintService
{
    private const double PrintDpi = 200;

    public bool Print(IReadOnlyList<ExportPage> pages, string jobName)
    {
        if (pages.Count == 0) return false;
        var dialog = new PrintDialog { UserPageRangeEnabled = false };
        try
        {
            var landscape = pages[0].Width > pages[0].Height;
            dialog.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        }
        catch (Exception ex)
        {
            Log.Error("Could not preset print orientation", ex);
        }
        if (dialog.ShowDialog() != true) return false;

        var document = new FixedDocument();
        foreach (var page in pages)
        {
            // Page units are points (1/72 in); WPF uses 1/96 in.
            var widthDip = page.Width * 96 / 72;
            var heightDip = page.Height * 96 / 72;
            var scale = (float)(PrintDpi / 72);
            using var bmp = Exporter.RenderBitmap(page, scale, page.Background ?? SKColors.White);
            var source = BitmapSource.Create(bmp.Width, bmp.Height, PrintDpi, PrintDpi, PixelFormats.Pbgra32, null, bmp.Bytes, bmp.RowBytes);
            source.Freeze();
            var fixedPage = new FixedPage { Width = widthDip, Height = heightDip };
            var image = new Image { Source = source, Width = widthDip, Height = heightDip, Stretch = Stretch.Uniform };
            fixedPage.Children.Add(image);
            var content = new PageContent();
            ((System.Windows.Markup.IAddChild)content).AddChild(fixedPage);
            document.Pages.Add(content);
        }
        dialog.PrintDocument(document.DocumentPaginator, jobName);
        return true;
    }
}
