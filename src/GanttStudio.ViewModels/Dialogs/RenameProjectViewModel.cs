using CommunityToolkit.Mvvm.ComponentModel;

namespace GanttStudio.ViewModels.Dialogs;

public sealed partial class RenameProjectViewModel(string currentName, string? filePath) : DialogViewModel
{
    public override string Title => "Rename project";
    public override string AcceptText => "Rename";

    [ObservableProperty]
    private string _name = currentName;

    [ObservableProperty]
    private bool _renameFile = filePath is not null;

    public bool HasFile => filePath is not null;
    public string CurrentFileName => filePath is null ? string.Empty : Path.GetFileName(filePath);

    protected override string? Validate() => string.IsNullOrWhiteSpace(Name) ? "Please enter a name." : null;
}
