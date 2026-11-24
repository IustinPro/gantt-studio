using GanttStudio.App.Controls;

namespace GanttStudio.App.Views.Dialogs;

public partial class FindReplaceDialog : DialogWindow
{
    public FindReplaceDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => FindBox.Focus();
    }
}
