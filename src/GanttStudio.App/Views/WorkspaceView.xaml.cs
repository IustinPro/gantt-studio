using System.Windows.Controls;
using System.Windows.Input;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.App.Views;

public partial class WorkspaceView : UserControl
{
    public WorkspaceView()
    {
        InitializeComponent();
        // Clicking the sidebar or the properties panel finishes a table edit in progress.
        PreviewMouseDown += (_, e) => Editor.CommitPendingEditIfOutside(e.OriginalSource as System.Windows.DependencyObject);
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
