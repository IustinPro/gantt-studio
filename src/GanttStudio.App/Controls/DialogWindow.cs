using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using GanttStudio.App.Infrastructure;
using GanttStudio.ViewModels.Dialogs;

namespace GanttStudio.App.Controls;

/// <summary>Base class for dialogs: shared chrome, Escape to cancel, and view-model driven closing.</summary>
public class DialogWindow : Window
{
    private DialogViewModel? _vm;

    public DialogWindow()
    {
        // Custom chrome keeps the system shadow; set in code (not in the style) so it is
        // independent of when WPF first resolves attached properties.
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 50,
            ResizeBorderThickness = new Thickness(5),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        SetResourceReference(StyleProperty, "DialogWindowStyle");
        WindowStartupLocation = WindowStartupLocation.CenterOwner; // a CLR property: can't be set from a style
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => CancelDialog()));
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) _vm.CloseRequested -= OnCloseRequested;
            _vm = e.NewValue as DialogViewModel;
            if (_vm is not null)
            {
                _vm.CloseRequested += OnCloseRequested;
                if (string.IsNullOrEmpty(Title)) Title = _vm.Title;
            }
        };
        SourceInitialized += (_, _) => NativeMethods.TryRoundCorners(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CancelDialog();
                e.Handled = true;
            }
        };
    }

    private bool IsModal { get; set; }

    public bool? ShowModal(Window? owner)
    {
        if (owner is not null && owner.IsVisible) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        IsModal = true;
        return ShowDialog();
    }

    private void CancelDialog()
    {
        if (_vm is not null) _vm.Cancel();
        else Close();
    }

    private void OnCloseRequested(object? sender, bool accepted)
    {
        if (IsModal)
        {
            try
            {
                DialogResult = accepted;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }
        else Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_vm is not null) _vm.CloseRequested -= OnCloseRequested;
    }
}
