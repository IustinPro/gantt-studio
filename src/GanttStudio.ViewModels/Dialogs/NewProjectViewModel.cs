using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core;
using GanttStudio.Core.Templates;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Dialogs;

/// <summary>Create a project: name, where to save it, start date and a starting template.</summary>
public sealed partial class NewProjectViewModel : DialogViewModel
{
    private readonly MainViewModel _main;

    public NewProjectViewModel(MainViewModel main, ProjectTemplateKind template = ProjectTemplateKind.Blank)
    {
        _main = main;
        _folder = main.Settings.EffectiveProjectLocation;
        _startDate = main.Services.Clock.Today.ToDateTime(TimeOnly.MinValue);
        _selectedTemplate = Templates.First(t => t.Kind == template);
    }

    public override string Title => "New project";
    public override string AcceptText => "Create project";

    public IReadOnlyList<ProjectTemplateInfo> Templates => ProjectTemplates.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilePath))]
    private string _name = "New project";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilePath))]
    private string _folder;

    [ObservableProperty]
    private DateTime? _startDate;

    [ObservableProperty]
    private ProjectTemplateInfo _selectedTemplate;

    public string FilePath => Path.Combine(Folder ?? string.Empty, SafeFileName(Name) + AppInfo.ProjectFileExtension);

    /// <summary>
    /// Characters Windows doesn't allow in file names. Applied on every platform so project
    /// files stay valid when they are moved between computers.
    /// </summary>
    private static readonly char[] InvalidFileNameChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    internal static string SafeFileName(string name)
    {
        var cleaned = string.Concat((name ?? string.Empty).Trim()
            .Select(c => c < 32 || InvalidFileNameChars.Contains(c) ? '-' : c)).Trim('.', ' ');
        if (cleaned.Length > 120) cleaned = cleaned[..120].Trim();
        return cleaned.Length == 0 ? "Project" : cleaned;
    }

    [RelayCommand]
    private void BrowseFolder()
    {
        var picked = _main.Services.Files.PickFolder(Folder, "Choose where to save the project");
        if (picked is not null) Folder = picked;
    }

    protected override string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Please give the project a name.";
        if (string.IsNullOrWhiteSpace(Folder)) return "Please choose a folder for the project.";
        if (StartDate is null) return "Please choose a start date.";
        if (File.Exists(FilePath)) return $"A project called “{Path.GetFileName(FilePath)}” already exists in this folder. Choose another name.";
        return null;
    }

    protected override bool OnAccept()
    {
        Directory.CreateDirectory(Folder);
        return true;
    }

    public DateOnly StartDateValue => DateOnly.FromDateTime(StartDate ?? DateTime.Today);
}
