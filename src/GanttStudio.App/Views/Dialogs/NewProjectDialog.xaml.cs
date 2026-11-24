using GanttStudio.App.Controls;

namespace GanttStudio.App.Views.Dialogs;

public partial class NewProjectDialog : DialogWindow
{
    public NewProjectDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }
}
