using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using GanttStudio.App.Infrastructure;
using GanttStudio.Core;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.App;

public partial class MainWindow : Window
{
    private const double TitleBarHeight = 34;
    private readonly MainViewModel _vm;
    private Rect _restoreBounds;
    private WindowState _restoreState;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        RestorePlacement();
        StateChanged += (_, _) => UpdateMaximizedLayout();
        SourceInitialized += (_, _) =>
        {
            NativeMethods.TryRoundCorners(this);
            UpdateMaximizedLayout();
        };
        vm.PropertyChanged += OnViewModelPropertyChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        // Clicking anywhere outside the task table (toolbar, panels) finishes a cell edit first.
        PreviewMouseDown += (_, e) => WorkspaceHost.Editor.CommitPendingEditIfOutside(e.OriginalSource as DependencyObject);
        Drop += OnDrop;
        DragOver += OnDragOver;
    }

    internal Views.SheetEditorView WorkspaceEditor() => WorkspaceHost.Editor;

    // ------------------------------------------------------------------ window chrome

    private void UpdateMaximizedLayout()
    {
        RootBorder.Margin = WindowState == WindowState.Maximized && !_vm.IsFullScreen ? NativeMethods.MaximizedPadding() : new Thickness(0);
        MaxButton.SetResourceReference(ContentProperty, WindowState == WindowState.Maximized ? "Icon.Restore" : "Icon.Maximize");
        MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximise";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsFullScreen)) ApplyFullScreen(_vm.IsFullScreen);
    }

    private void ApplyFullScreen(bool on)
    {
        if (on)
        {
            _restoreState = WindowState;
            _restoreBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            var bounds = NativeMethods.MonitorBounds(this);
            WindowState = WindowState.Normal;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
            WindowChrome.SetWindowChrome(this, CreateChrome(0, 0));
            TitleRow.Height = new GridLength(0);
            TitleBar.Visibility = Visibility.Collapsed;
            Topmost = true;
        }
        else
        {
            Topmost = false;
            TitleBar.Visibility = Visibility.Visible;
            TitleRow.Height = new GridLength(TitleBarHeight);
            WindowChrome.SetWindowChrome(this, CreateChrome(TitleBarHeight, 6));
            if (!_restoreBounds.IsEmpty)
            {
                Left = _restoreBounds.Left;
                Top = _restoreBounds.Top;
                Width = _restoreBounds.Width;
                Height = _restoreBounds.Height;
            }
            WindowState = _restoreState;
        }
        UpdateMaximizedLayout();
    }

    private static WindowChrome CreateChrome(double caption, double resize) => new()
    {
        CaptionHeight = caption,
        ResizeBorderThickness = new Thickness(resize),
        GlassFrameThickness = new Thickness(0, 0, 0, 1),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
    };

    // ------------------------------------------------------------------ keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (_vm.IsFullScreen || _vm.IsPresentationMode) && Keyboard.FocusedElement is not TextBox)
        {
            _vm.ExitPresentationCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && _vm.HasWorkspace)
        {
            if (Toolbar.FocusSearch()) e.Handled = true;
            return;
        }
        if (WorkspaceHost.HandleShortcut(e)) e.Handled = true;
    }

    // ------------------------------------------------------------------ drag & drop project files

    private static string? DroppedProject(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files &&
        files[0].EndsWith(AppInfo.ProjectFileExtension, StringComparison.OrdinalIgnoreCase) ? files[0] : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedProject(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (DroppedProject(e) is { } path) _vm.OpenPath(path);
    }

    // ------------------------------------------------------------------ closing & placement

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (App.SmokeTestFolder is null && !_vm.OnClosing())
        {
            e.Cancel = true;
            return;
        }
        SavePlacement();
    }

    private void RestorePlacement()
    {
        var p = _vm.Services.Database.LoadSettings().WindowPlacement;
        if (string.IsNullOrEmpty(p)) return;
        var parts = p.Split(',');
        if (parts.Length != 5) return;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var l) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ||
            !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var h)) return;
        // Only restore when the window would be visible on the current desktop.
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (w < MinWidth || h < MinHeight || !vs.IntersectsWith(new Rect(l, t, w, h))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = l;
        Top = t;
        Width = w;
        Height = h;
        if (parts[4] == "1") WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        if (_vm.IsFullScreen) return;
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (b.IsEmpty) return;
        var value = string.Create(CultureInfo.InvariantCulture, $"{b.Left:0},{b.Top:0},{b.Width:0},{b.Height:0},{(WindowState == WindowState.Maximized ? 1 : 0)}");
        try
        {
            _vm.ApplySettings(_vm.Settings with { WindowPlacement = value }, quiet: true);
        }
        catch (Exception ex)
        {
            Log.Error("Could not save window placement", ex);
        }
    }
}
