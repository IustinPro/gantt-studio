using GanttStudio.App.Controls;

namespace GanttStudio.App.Views.Dialogs;

public partial class RenameProjectDialog : DialogWindow
{
    public RenameProjectDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }
}
