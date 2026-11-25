using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core;
using GanttStudio.Core.Templates;
using GanttStudio.Data;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.ViewModels.Shell;

public sealed record RecentProjectItem(string Path, string Name, string Folder, string LastOpenedText, bool Pinned, bool Exists);

public sealed record RecoveryItem(RecoveryRecord Record, string Name, string SavedText, string? OriginalPath);

/// <summary>Welcome screen: recent projects, templates and crash recovery.</summary>
public sealed partial class StartViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    internal StartViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<RecentProjectItem> Recent { get; } = [];
    public ObservableCollection<RecoveryItem> Recoveries { get; } = [];
    public IReadOnlyList<ProjectTemplateInfo> Templates => ProjectTemplates.All.Where(t => t.Kind != ProjectTemplateKind.Blank).ToList();
    public bool HasRecent => Recent.Count > 0;
    public bool HasRecoveries => Recoveries.Count > 0;
    public string AppName => AppInfo.Name;
    public string Version => AppInfo.Version;

    /// <summary>The "new to Gantt charts?" card: shown until the first-chart tutorial is finished or the card is closed.</summary>
    public bool ShowTutorialCard => !_main.Settings.TutorialCardDismissed && !_main.Settings.HasCompletedTutorial(Tutorial.TutorialLibrary.FirstChart);

    internal void RaiseTutorialState() => OnPropertyChanged(nameof(ShowTutorialCard));

    [RelayCommand]
    private void StartTutorial() => _main.Tutorial.Start(Tutorial.TutorialLibrary.FirstChart);

    [RelayCommand]
    private void DismissTutorialCard()
    {
        _main.ApplySettings(_main.Settings with { TutorialCardDismissed = true }, quiet: true);
        RaiseTutorialState();
    }

    public void Refresh()
    {
        Recent.Clear();
        foreach (var r in _main.Services.Database.GetRecentProjects(16))
            Recent.Add(new RecentProjectItem(r.Path, r.Name, System.IO.Path.GetDirectoryName(r.Path) ?? string.Empty, Relative(r.LastOpenedUtc), r.Pinned, r.Exists));
        OnPropertyChanged(nameof(HasRecent));
    }

    internal void RefreshRecoveries(IEnumerable<RecoveryRecord> records)
    {
        Recoveries.Clear();
        foreach (var r in records)
            Recoveries.Add(new RecoveryItem(r, r.ProjectName, r.SavedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture), r.OriginalPath));
        OnPropertyChanged(nameof(HasRecoveries));
    }

    private string Relative(DateTime utc)
    {
        var local = utc.ToLocalTime();
        var today = DateTime.Now.Date;
        if (local.Date == today) return $"Today, {local:HH:mm}";
        if (local.Date == today.AddDays(-1)) return $"Yesterday, {local:HH:mm}";
        if ((today - local.Date).TotalDays < 7) return local.ToString("dddd", CultureInfo.CurrentCulture);
        return local.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }

    [RelayCommand]
    private void Open(RecentProjectItem? item)
    {
        if (item is null) return;
        if (!File.Exists(item.Path))
        {
            if (_main.Services.Dialogs.Confirm("Project not found", $"“{item.Path}” can't be found. It may have been moved or deleted.\n\nRemove it from the recent list?", "Remove"))
            {
                _main.Services.Database.RemoveRecentProject(item.Path);
                Refresh();
            }
            return;
        }
        _main.OpenPath(item.Path);
    }

    [RelayCommand]
    private void NewFromTemplate(ProjectTemplateInfo? template) => _main.CreateNewProject(template?.Kind ?? ProjectTemplateKind.Blank);

    [RelayCommand]
    private void Remove(RecentProjectItem? item)
    {
        if (item is null) return;
        _main.Services.Database.RemoveRecentProject(item.Path);
        Refresh();
    }

    [RelayCommand]
    private void TogglePin(RecentProjectItem? item)
    {
        if (item is null) return;
        _main.Services.Database.SetRecentPinned(item.Path, !item.Pinned);
        Refresh();
    }

    [RelayCommand]
    private void ShowInExplorer(RecentProjectItem? item)
    {
        if (item is not null && File.Exists(item.Path)) _main.Services.Shell.ShowInExplorer(item.Path);
    }

    /// <summary>Renames a project file (and the project title inside it).</summary>
    [RelayCommand]
    private void Rename(RecentProjectItem? item)
    {
        if (item is null || !File.Exists(item.Path)) return;
        if (_main.Workspace?.FilePath is { } open && string.Equals(open, item.Path, StringComparison.OrdinalIgnoreCase))
        {
            _main.RenameProjectCommand.Execute(null);
            return;
        }
        var name = _main.Services.Dialogs.Prompt("Rename project", "Project name", item.Name, v => string.IsNullOrWhiteSpace(v) ? "Please enter a name." : null);
        if (name is null || name.Trim() == item.Name) return;
        try
        {
            var project = ProjectFileStore.Load(item.Path);
            project.Name = name.Trim();
            var target = System.IO.Path.Combine(item.Folder, Dialogs.NewProjectViewModel.SafeFileName(name) + AppInfo.ProjectFileExtension);
            if (!string.Equals(target, item.Path, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                _main.Services.Dialogs.ShowMessage("Rename project", $"A file called “{System.IO.Path.GetFileName(target)}” already exists in that folder.", MessageKind.Warning);
                return;
            }
            ProjectFileStore.Save(project, item.Path);
            if (!string.Equals(target, item.Path, StringComparison.OrdinalIgnoreCase)) File.Move(item.Path, target);
            _main.Services.Database.RenameRecentProject(item.Path, target, project.Name);
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectFileException)
        {
            _main.Services.Diagnostics.Error("Renaming a project file failed", ex);
            _main.Services.Dialogs.ShowMessage("Rename project", ex.Message, MessageKind.Error);
        }
    }

    [RelayCommand]
    private void Duplicate(RecentProjectItem? item)
    {
        if (item is null || !File.Exists(item.Path)) return;
        try
        {
            var project = ProjectFileStore.Load(item.Path);
            var baseName = $"{project.Name} (copy)";
            var target = System.IO.Path.Combine(item.Folder, Dialogs.NewProjectViewModel.SafeFileName(baseName) + AppInfo.ProjectFileExtension);
            for (var i = 2; File.Exists(target); i++)
                target = System.IO.Path.Combine(item.Folder, Dialogs.NewProjectViewModel.SafeFileName($"{baseName} {i}") + AppInfo.ProjectFileExtension);
            project.Id = Guid.NewGuid();
            project.Name = System.IO.Path.GetFileNameWithoutExtension(target);
            ProjectFileStore.Save(project, target);
            _main.Services.Database.TouchRecentProject(target, project.Name);
            Refresh();
            _main.Notify($"Created “{project.Name}”.", MessageKind.Info);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectFileException)
        {
            _main.Services.Diagnostics.Error("Duplicating a project failed", ex);
            _main.Services.Dialogs.ShowMessage("Duplicate project", ex.Message, MessageKind.Error);
        }
    }

    [RelayCommand]
    private void Delete(RecentProjectItem? item)
    {
        if (item is null) return;
        if (!_main.Services.Dialogs.Confirm("Delete project",
                $"Move “{item.Name}” to the Recycle Bin?\n\n{item.Path}", "Move to Recycle Bin", destructive: true))
            return;
        if (_main.Workspace?.FilePath is { } open && string.Equals(open, item.Path, StringComparison.OrdinalIgnoreCase))
            _main.CloseWorkspace(force: true);
        if (File.Exists(item.Path) && !_main.Services.Shell.MoveToRecycleBin(item.Path))
        {
            _main.Services.Dialogs.ShowMessage("Delete project", "The project file couldn't be deleted. It may be open in another program.", MessageKind.Error);
            return;
        }
        _main.Services.Database.RemoveRecentProject(item.Path);
        Refresh();
    }

    [RelayCommand]
    private void Restore(RecoveryItem? item)
    {
        if (item is null) return;
        _main.RestoreRecovery(item.Record);
    }

    [RelayCommand]
    private void DiscardRecovery(RecoveryItem? item)
    {
        if (item is null) return;
        if (!_main.Services.Dialogs.Confirm("Discard recovered changes", $"Permanently discard the unsaved changes recovered for “{item.Name}”?", "Discard", destructive: true)) return;
        new RecoveryStore(_main.Services.Database).Discard(item.Record.DocumentId);
        Recoveries.Remove(item);
        OnPropertyChanged(nameof(HasRecoveries));
    }
}
