using GanttStudio.App.Controls;
using GanttStudio.ViewModels.Dialogs;

namespace GanttStudio.App.Views.Dialogs;

public partial class ExportDialog : DialogWindow
{
    public ExportDialog()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ExportViewModel vm) Title = vm.Title;
        };
    }
}
