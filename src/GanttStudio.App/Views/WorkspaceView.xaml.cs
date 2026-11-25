using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.App.Views;

public partial class WorkspaceView : UserControl
{
    /// <summary>Below this many pixels for the editor, the project panel tucks itself away.</summary>
    private const double MinEditorWidth = 560;
    private bool? _wasNarrow;

    public WorkspaceView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateNarrowLayout();
    }

    /// <summary>
    /// When the window becomes too narrow for the timeline, the project panel is hidden; when it
    /// becomes wide enough again, it comes back. Only the change across the limit acts, so a panel
    /// the user shows or hides in between is left as they chose.
    /// </summary>
    private void UpdateNarrowLayout()
    {
        if (DataContext is not WorkspaceViewModel { Shell: { } shell } || ActualWidth <= 0) return;
        var inspector = shell.IsInspectorVisible ? shell.InspectorWidth : 0;
        var narrow = ActualWidth - inspector - shell.SidebarWidth < MinEditorWidth;
        if (narrow == _wasNarrow) return;
        _wasNarrow = narrow;
        shell.AutoHideSidebar(narrow);
    }

    private void PanelResized(object? sender, EventArgs e)
    {
        if (DataContext is WorkspaceViewModel ws)
            ws.Shell.SetPanelWidths(Sidebar.ActualWidth > 0 ? Sidebar.Width : null, Inspector.ActualWidth > 0 ? Inspector.Width : null);
    }

    private void SheetMore_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        // Opens the same menu as a right-click on the sheet.
        if (sender is not Button { Parent: Grid item } button || item.ContextMenu is null) return;
        if (item.DataContext is SheetTabViewModel tab && DataContext is WorkspaceViewModel ws) ws.ActiveTab = tab;
        button.Tag = item.Tag; // the menu items bind through PlacementTarget.Tag
        item.ContextMenu.DataContext = item.DataContext;
        item.ContextMenu.PlacementTarget = button;
        item.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        item.ContextMenu.IsOpen = true;
    }

    /// <summary>Keyboard shortcuts for the editor (routed from the main window).</summary>
    public bool HandleShortcut(KeyEventArgs e) => IsVisible && Editor.HandleShortcut(e);

    private void SheetList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is WorkspaceViewModel ws && SheetList.SelectedItem is SheetTabViewModel tab)
            ws.RenameSheetCommand.Execute(tab);
    }

    private void IssueList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: IssueItem issue } list && DataContext is WorkspaceViewModel { ActiveSheet: { } sheet })
        {
            IssuesToggle.IsChecked = false;
            sheet.SelectIssueCommand.Execute(issue);
            list.SelectedItem = null;
        }
    }

    private void IssuesPopup_Closed(object? sender, EventArgs e) => IssuesToggle.IsChecked = false;
}
