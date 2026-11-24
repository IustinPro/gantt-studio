using System.Globalization;
using GanttStudio.App.Controls;
using GanttStudio.Core.Text;
using GanttStudio.ViewModels.Dialogs;

namespace GanttStudio.App.Views.Dialogs;

public partial class NewProjectDialog : DialogWindow
{
    public NewProjectDialog()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is NewProjectViewModel vm)
            {
                StartBox.DateFormat = "d MMM yyyy";
                StartBox.Text = vm.StartDate is { } d ? DateOnly.FromDateTime(d).ToString("d MMM yyyy", CultureInfo.InvariantCulture) : string.Empty;
                StartBox.LostKeyboardFocus += (_, _) => ApplyStartDate(vm);
                StartBox.DatePicked += (_, _) => ApplyStartDate(vm);
            }
            NameBox.Focus();
        };
    }

    private void ApplyStartDate(NewProjectViewModel vm)
    {
        if (DateParser.TryParse(StartBox.Text, "d MMM yyyy", DateOnly.FromDateTime(DateTime.Today), out var d))
        {
            vm.StartDate = d.ToDateTime(TimeOnly.MinValue);
            StartBox.Text = d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        }
        else vm.StartDate = null;
    }
}
