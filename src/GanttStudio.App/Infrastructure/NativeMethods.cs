using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GanttStudio.App.Infrastructure;

internal static class NativeMethods
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int SM_CXPADDEDBORDER = 92;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>Asks Windows 11 to round the window corners (ignored on Windows 10).</summary>
    public static void TryRoundCorners(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            var pref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch (Exception ex)
        {
            Log.Info($"Rounded window corners not available: {ex.Message}"); // Windows 10
        }
    }

    /// <summary>Extra border Windows adds around maximized custom-chrome windows.</summary>
    public static Thickness MaximizedPadding()
    {
        var b = SystemParameters.WindowResizeBorderThickness;
        double padded = 0;
        try
        {
            padded = GetSystemMetrics(SM_CXPADDEDBORDER);
        }
        catch (Exception ex)
        {
            Log.Info($"Reading the frame size failed, using defaults: {ex.Message}");
        }
        var dpiScale = 1.0;
        if (Application.Current?.MainWindow is { } w && PresentationSource.FromVisual(w) is { CompositionTarget: { } ct })
            dpiScale = ct.TransformToDevice.M11;
        var extra = padded / dpiScale;
        return new Thickness(b.Left + extra, b.Top + extra, b.Right + extra, b.Bottom + extra);
    }

    // ----- monitor bounds (for full screen)

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    /// <summary>Bounds of the monitor showing the window, in device-independent units.</summary>
    public static Rect MonitorBounds(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref info) && PresentationSource.FromVisual(window) is { CompositionTarget: { } ct })
            {
                var m = ct.TransformFromDevice;
                var tl = m.Transform(new Point(info.rcMonitor.Left, info.rcMonitor.Top));
                var br = m.Transform(new Point(info.rcMonitor.Right, info.rcMonitor.Bottom));
                return new Rect(tl, br);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"Reading the monitor bounds failed, using the primary screen: {ex.Message}");
        }
        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    // ----- recycle bin

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    private const uint FO_DELETE = 3;
    private const ushort FOF_ALLOWUNDO = 0x40;
    private const ushort FOF_NOCONFIRMATION = 0x10;
    private const ushort FOF_SILENT = 0x4;
    private const ushort FOF_NOERRORUI = 0x400;

    public static bool MoveToRecycleBin(string path)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + '\0' + '\0',
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }
}
