using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace GanttStudio.App.Controls;

/// <summary>
/// Hosts SkiaSharp drawing inside WPF. Paints into a WriteableBitmap at the monitor's real
/// pixel density (per-monitor DPI aware), so the chart stays crisp at any scaling.
/// </summary>
public abstract class SkiaHost : FrameworkElement
{
    private WriteableBitmap? _bitmap;

    protected SkiaHost()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Focusable = true;
        FocusVisualStyle = null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 1 || h < 1) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var pw = Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX));
        var ph = Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY));
        if (_bitmap is null || _bitmap.PixelWidth != pw || _bitmap.PixelHeight != ph)
            _bitmap = new WriteableBitmap(pw, ph, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);

        _bitmap.Lock();
        try
        {
            var info = new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, _bitmap.BackBuffer, _bitmap.BackBufferStride);
            if (surface is not null)
            {
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                canvas.Scale((float)dpi.DpiScaleX, (float)dpi.DpiScaleY);
                Paint(canvas, (float)w, (float)h);
                canvas.Flush();
            }
            _bitmap.AddDirtyRect(new Int32Rect(0, 0, pw, ph));
        }
        finally
        {
            _bitmap.Unlock();
        }
        dc.DrawImage(_bitmap, new Rect(0, 0, w, h));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _bitmap = null;
        InvalidateVisual();
    }

    /// <summary>Draws the content in device-independent units.</summary>
    protected abstract void Paint(SKCanvas canvas, float width, float height);
}
