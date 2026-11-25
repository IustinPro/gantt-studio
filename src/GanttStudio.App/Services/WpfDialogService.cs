using System.Windows;
using GanttStudio.App.Controls;
using GanttStudio.App.Views.Dialogs;
using GanttStudio.ViewModels.Dialogs;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.App.Services;

/// <summary>Shows dialogs for view-models. Maps each dialog view-model type to its window.</summary>
public sealed class WpfDialogService : IDialogService
{
    private static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible) ?? Application.Current?.MainWindow;

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info)
    {
        var dlg = new MessageDialog(title, message, kind, [new("OK", "Btn.Primary", IsDefault: true, IsCancel: true)]);
        dlg.ShowModal(Owner);
    }

    public bool Confirm(string title, string message, string confirmText = "OK", bool destructive = false)
    {
        var dlg = new MessageDialog(title, message, destructive ? MessageKind.Warning : MessageKind.Info,
        [
            new("Cancel", "Btn.Secondary", IsCancel: true),
            new(confirmText, destructive ? "Btn.Danger" : "Btn.Primary", IsDefault: true),
        ]);
        dlg.ShowModal(Owner);
        return dlg.Result == 1;
    }

    public SaveChangesChoice AskSaveChanges(string projectName)
    {
        var dlg = new MessageDialog("Unsaved changes", $"Do you want to save the changes to “{projectName}”?", MessageKind.Info,
        [
            new("Don't save", "Btn.Secondary"),
            new("Cancel", "Btn.Secondary", IsCancel: true),
            new("Save", "Btn.Primary", IsDefault: true),
        ]);
        dlg.ShowModal(Owner);
        return dlg.Result switch
        {
            0 => SaveChangesChoice.DontSave,
            2 => SaveChangesChoice.Save,
            _ => SaveChangesChoice.Cancel,
        };
    }

    public string? Prompt(string title, string label, string initialValue, Func<string, string?>? validate = null)
    {
        var dlg = new PromptDialog(title, label, initialValue, validate);
        return dlg.ShowModal(Owner) == true ? dlg.Value.Trim() : null;
    }

    public bool ShowDialog(object viewModel)
    {
        var window = CreateWindow(viewModel);
        if (window is null) return false;
        window.DataContext = viewModel;
        return window.ShowModal(Owner) == true;
    }

    /// <summary>Creates the window for a dialog view-model (also used by the smoke test).</summary>
    public static DialogWindow? CreateWindow(object viewModel) => viewModel switch
    {
        NewProjectViewModel => new NewProjectDialog(),
        SettingsViewModel => new SettingsDialog(),
        ProjectSettingsViewModel => new ProjectSettingsDialog(),
        ExportViewModel => new ExportDialog(),
        FindReplaceViewModel => new FindReplaceDialog(),
        RenameProjectViewModel => new RenameProjectDialog(),
        AboutViewModel => new AboutDialog(),
        LearnViewModel => new LearnDialog(),
        ShortcutsViewModel => new ShortcutsDialog(),
        _ => null,
    };
}
