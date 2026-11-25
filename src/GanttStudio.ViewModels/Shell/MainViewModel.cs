using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core;
using GanttStudio.Core.Documents;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;
using GanttStudio.Core.Settings;
using GanttStudio.Core.Templates;
using GanttStudio.Core.Themes;
using GanttStudio.Data;
using GanttStudio.ViewModels.Dialogs;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Infrastructure;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.ViewModels.Shell;

/// <summary>
/// Root view-model of the main window: project lifecycle (new, open, save, recover),
/// application-wide commands, settings, themes and notifications.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly RecoveryStore _recovery;
    private List<ChartTheme> _customThemes = [];
    private IUiTimer? _autosaveTimer;
    private TaskClipboardData? _taskClipboard;
    private bool _autosaveErrorShown;

    public MainViewModel(AppServices services)
    {
        Services = services;
        _recovery = new RecoveryStore(services.Database);
        Notifications = new NotificationCenter(services.Timers);
        Start = new StartViewModel(this);
    }

    public AppServices Services { get; }
    public AppSettings Settings { get; private set; } = new();
    public NotificationCenter Notifications { get; }
    public StartViewModel Start { get; }
    public string AppName => AppInfo.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkspace), nameof(WindowTitle), nameof(ShowStart), nameof(ShowEditTools))]
    private WorkspaceViewModel? _workspace;

    public bool HasWorkspace => Workspace is not null;
    public bool ShowStart => Workspace is null;

    [ObservableProperty] private bool _isSidebarVisible = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormatPanelOpen))]
    private bool _isInspectorVisible = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormatPanelOpen))]
    private InspectorTab _inspectorTab = InspectorTab.Task;

    /// <summary>The properties panel is open on its Format (chart appearance) tab.</summary>
    public bool IsFormatPanelOpen
    {
        get => IsInspectorVisible && InspectorTab == InspectorTab.Format;
        set
        {
            if (value) ShowInspector(InspectorTab.Format);
            else InspectorTab = InspectorTab.Task;
        }
    }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEditTools))]
    private bool _isPresentationMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEditTools))]
    private bool _isFullScreen;

    /// <summary>Editing commands (insert, structure, search) are shown in the toolbar.</summary>
    public bool ShowEditTools => Workspace is not null && !IsPresentationMode && !IsFullScreen;

    /// <summary>Width of the project and sheets panel (remembered between sessions).</summary>
    public double SidebarWidth => Settings.SidebarWidth;

    /// <summary>Width of the properties panel (remembered between sessions).</summary>
    public double InspectorWidth => Settings.InspectorWidth;

    /// <summary>Remembers the side panel widths after the user resizes them.</summary>
    public void SetPanelWidths(double? sidebar, double? inspector)
    {
        var s = Settings with
        {
            SidebarWidth = sidebar is { } a && double.IsFinite(a) ? Math.Round(a) : Settings.SidebarWidth,
            InspectorWidth = inspector is { } b && double.IsFinite(b) ? Math.Round(b) : Settings.InspectorWidth,
        };
        if (s != Settings) ApplySettings(s, quiet: true);
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(InspectorWidth));
    }

    public bool IsDarkTheme { get; private set; }

    public string WindowTitle => Workspace is null
        ? AppInfo.Name
        : $"{Workspace.ProjectName}{(Workspace.IsDirty ? " •" : "")} — {AppInfo.Name}";

    public string UndoToolTip => Workspace?.Document.History.UndoDescription is { } d ? $"Undo {d} (Ctrl+Z)" : "Undo (Ctrl+Z)";
    public string RedoToolTip => Workspace?.Document.History.RedoDescription is { } d ? $"Redo {d} (Ctrl+Y)" : "Redo (Ctrl+Y)";

    partial void OnWorkspaceChanged(WorkspaceViewModel? value)
    {
        NotifyAllCommands();
        OnPropertyChanged(nameof(UndoToolTip));
        OnPropertyChanged(nameof(RedoToolTip));
    }

    partial void OnIsSidebarVisibleChanged(bool value) => PersistLayout();
    partial void OnIsInspectorVisibleChanged(bool value) => PersistLayout();

    private void PersistLayout()
    {
        if (IsPresentationMode || IsFullScreen) return;
        var s = Settings with { ShowSidebar = IsSidebarVisible, ShowInspector = IsInspectorVisible };
        if (s != Settings) ApplySettings(s, quiet: true);
    }

    // ------------------------------------------------------------------ start-up / shutdown

    /// <summary>Loads settings, checks for recovery copies and optionally opens a file.</summary>
    public void Initialize(string? fileToOpen = null)
    {
        Settings = Services.Database.LoadSettings();
        IsDarkTheme = Services.Theme.Apply(Settings.Theme);
        _isSidebarVisible = Settings.ShowSidebar;
        _isInspectorVisible = Settings.ShowInspector;
        _customThemes = Services.Database.GetCustomThemes().ToList();
        Start.Refresh();
        Start.RefreshRecoveries(_recovery.GetOrphaned());
        ConfigureAutosave();

        if (!string.IsNullOrWhiteSpace(fileToOpen) && File.Exists(fileToOpen)) OpenPath(fileToOpen);
        else if (Settings.ReopenLastProject && Start.Recent.FirstOrDefault(r => r.Exists) is { } last && !Start.HasRecoveries) OpenPath(last.Path);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Called when the window is about to close. Returns false to cancel.</summary>
    public bool OnClosing()
    {
        if (!EnsureCanCloseWorkspace()) return false;
        CloseWorkspace(force: true);
        return true;
    }

    public void Dispose()
    {
        _autosaveTimer?.Dispose();
        Workspace?.Dispose();
    }

    // ------------------------------------------------------------------ settings & themes

    public void ApplySettings(AppSettings settings, bool quiet = false)
    {
        var old = Settings;
        Settings = settings.Normalized();
        try
        {
            Services.Database.SaveSettings(Settings);
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            Notify("Settings couldn't be saved: " + ex.Message, MessageKind.Warning);
        }
        if (old.Theme != Settings.Theme)
        {
            IsDarkTheme = Services.Theme.Apply(Settings.Theme);
            OnPropertyChanged(nameof(IsDarkTheme));
            Workspace?.RefreshCharts();
        }
        if (old.AutosaveIntervalMinutes != Settings.AutosaveIntervalMinutes) ConfigureAutosave();
        if (!quiet && old != Settings) Workspace?.ActiveSheet?.Refresh();
    }

    /// <summary>Re-evaluates the effective theme (e.g. Windows switched between light and dark).</summary>
    public void OnSystemThemeChanged()
    {
        if (Settings.Theme != AppThemeMode.System) return;
        var dark = Services.Theme.Apply(AppThemeMode.System);
        if (dark == IsDarkTheme) return;
        IsDarkTheme = dark;
        OnPropertyChanged(nameof(IsDarkTheme));
        Workspace?.RefreshCharts();
    }

    public IReadOnlyList<ChartTheme> CustomThemes => _customThemes;

    public ChartTheme? FindTheme(string id) => BuiltInThemes.Find(id) ?? _customThemes.FirstOrDefault(t => t.Id == id);

    public ChartTheme ResolveTheme(string id) => FindTheme(id) ?? BuiltInThemes.Studio;

    public void SaveCustomTheme(ChartTheme theme)
    {
        Services.Database.SaveCustomTheme(theme);
        _customThemes = Services.Database.GetCustomThemes().ToList();
        OnPropertyChanged(nameof(CustomThemes));
    }

    public void DeleteCustomTheme(string id)
    {
        Services.Database.DeleteCustomTheme(id);
        _customThemes = Services.Database.GetCustomThemes().ToList();
        OnPropertyChanged(nameof(CustomThemes));
    }

    // ------------------------------------------------------------------ clipboard & notifications

    public TaskClipboardData? TaskClipboard
    {
        get => _taskClipboard;
        set
        {
            _taskClipboard = value;
            Workspace?.ActiveSheet?.NotifyClipboardChanged();
        }
    }

    public void Notify(string message, MessageKind kind = MessageKind.Info, string? actionText = null, Action? action = null) =>
        Notifications.Show(message, kind, actionText, action);

    public void ShowInspector(InspectorTab tab)
    {
        InspectorTab = tab;
        IsInspectorVisible = true;
    }

    // ------------------------------------------------------------------ project lifecycle

    internal void OnDocumentStateChanged()
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(UndoToolTip));
        OnPropertyChanged(nameof(RedoToolTip));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    private void NotifyAllCommands()
    {
        SaveCommand.NotifyCanExecuteChanged();
        SaveAsCommand.NotifyCanExecuteChanged();
        SaveCopyCommand.NotifyCanExecuteChanged();
        CloseProjectCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
        PrintPreviewCommand.NotifyCanExecuteChanged();
        ProjectSettingsCommand.NotifyCanExecuteChanged();
        RenameProjectCommand.NotifyCanExecuteChanged();
        FindReplaceCommand.NotifyCanExecuteChanged();
        TogglePresentationCommand.NotifyCanExecuteChanged();
        ToggleFullScreenCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Asks to save unsaved changes. Returns false if the user cancelled.</summary>
    public bool EnsureCanCloseWorkspace()
    {
        if (Workspace is not { IsDirty: true } ws) return true;
        switch (Services.Dialogs.AskSaveChanges(ws.ProjectName))
        {
            case SaveChangesChoice.Save:
                return TrySave();
            case SaveChangesChoice.DontSave:
                return true;
            default:
                return false;
        }
    }

    public void CloseWorkspace(bool force)
    {
        if (Workspace is null) return;
        if (!force && !EnsureCanCloseWorkspace()) return;
        _recovery.Discard(Workspace.SessionId);
        Workspace.Dispose();
        Workspace = null;
        IsPresentationMode = false;
        IsFullScreen = false;
        Start.Refresh();
    }

    private void OpenWorkspace(ProjectDocument document, bool isExample = false)
    {
        if (Workspace is not null) CloseWorkspace(force: true);
        Workspace = new WorkspaceViewModel(this, document, isExample);
        if (document.FilePath is { } path)
        {
            try
            {
                Services.Database.TouchRecentProject(path, document.Project.Name);
            }
            catch (Exception)
            {
                // The recent list is a convenience; never block opening a project.
            }
        }
        OnDocumentStateChanged();
        _autosaveErrorShown = false;
    }

    public void OpenPath(string path)
    {
        if (Workspace?.FilePath is { } current && string.Equals(Path.GetFullPath(current), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return;
        if (!EnsureCanCloseWorkspace()) return;
        try
        {
            var project = ProjectFileStore.Load(path);
            OpenWorkspace(new ProjectDocument(project, Path.GetFullPath(path), Services.Clock));
        }
        catch (ProjectFileException ex)
        {
            Services.Dialogs.ShowMessage("Couldn't open the project", ex.Message, MessageKind.Error);
            Start.Refresh();
        }
    }

    [RelayCommand]
    private void NewProject() => CreateNewProject(ProjectTemplateKind.Blank);

    public void CreateNewProject(ProjectTemplateKind template)
    {
        if (!EnsureCanCloseWorkspace()) return;
        var vm = new NewProjectViewModel(this, template);
        if (!Services.Dialogs.ShowDialog(vm) || !vm.Accepted) return;
        var project = ProjectTemplates.Create(vm.SelectedTemplate.Kind, vm.Name.Trim(), vm.StartDateValue);
        ApplyNewProjectDefaults(project);
        try
        {
            ProjectFileStore.Save(project, vm.FilePath);
        }
        catch (ProjectFileException ex)
        {
            Services.Dialogs.ShowMessage("Couldn't create the project", ex.Message, MessageKind.Error);
            return;
        }
        var doc = new ProjectDocument(project, vm.FilePath, Services.Clock);
        doc.MarkSaved(vm.FilePath);
        OpenWorkspace(doc);
        if (vm.SelectedTemplate.Kind == ProjectTemplateKind.Blank)
            Notify("Start by adding a section, then add tasks underneath it.", MessageKind.Info);
    }

    private void ApplyNewProjectDefaults(Project project)
    {
        project.Calendar.WorkingDaysMask = Settings.DefaultWorkingDaysMask;
        project.Calendar.DurationMode = Settings.DefaultDurationMode;
        project.AutoScheduleSuccessors = Settings.AutoScheduleNewProjects;
        foreach (var s in project.Sheets)
        {
            s.Chart.ThemeId = Settings.DefaultChartThemeId;
            s.Chart.DateFormat = Settings.DefaultDateFormat;
        }
        Core.Scheduling.ScheduleEngine.RecalculateAll(project);
    }

    [RelayCommand]
    private void OpenProject()
    {
        var folder = Workspace?.FilePath is { } p ? Path.GetDirectoryName(p) : Settings.EffectiveProjectLocation;
        var path = Services.Files.OpenProject(folder);
        if (path is not null) OpenPath(path);
    }

    [RelayCommand]
    private void OpenRecent(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (!File.Exists(path))
        {
            Services.Dialogs.ShowMessage("Project not found", $"“{path}” can't be found. It may have been moved or deleted.", MessageKind.Warning);
            Services.Database.RemoveRecentProject(path);
            Start.Refresh();
            return;
        }
        OpenPath(path);
    }

    /// <summary>Opens a realistic example plan (not saved until the user chooses to).</summary>
    [RelayCommand]
    public void OpenSample()
    {
        if (!EnsureCanCloseWorkspace()) return;
        var project = ProjectTemplates.CreateSample(Services.Clock.Today);
        foreach (var s in project.Sheets) s.Chart.DateFormat = Settings.DefaultDateFormat;
        OpenWorkspace(new ProjectDocument(project, null, Services.Clock), isExample: true);
    }

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void CloseProject() => CloseWorkspace(force: false);

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void Save() => TrySave();

    /// <summary>Saves to the current file (or asks for one). Returns false if not saved.</summary>
    public bool TrySave()
    {
        if (Workspace is null) return false;
        return Workspace.FilePath is { } path ? SaveTo(path) : SaveAsInternal();
    }

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void SaveAs() => SaveAsInternal();

    private bool SaveAsInternal()
    {
        if (Workspace is null) return false;
        var folder = Workspace.FilePath is { } p ? Path.GetDirectoryName(p) : Settings.EffectiveProjectLocation;
        var path = Services.Files.SaveProject(NewProjectViewModel.SafeFileName(Workspace.ProjectName) + AppInfo.ProjectFileExtension, folder);
        return path is not null && SaveTo(path);
    }

    private bool SaveTo(string path, bool quiet = false)
    {
        if (Workspace is null) return false;
        try
        {
            ProjectFileStore.Save(Workspace.Document.Project, path);
            Workspace.Document.MarkSaved(Path.GetFullPath(path));
            _recovery.Discard(Workspace.SessionId);
            try
            {
                Services.Database.TouchRecentProject(path, Workspace.ProjectName);
            }
            catch (Exception)
            {
                // ignore recent-list failures
            }
            OnDocumentStateChanged();
            return true;
        }
        catch (ProjectFileException ex)
        {
            if (quiet) Notify("Autosave failed: " + ex.Message, MessageKind.Warning);
            else Services.Dialogs.ShowMessage("Couldn't save the project", ex.Message, MessageKind.Error);
            return false;
        }
    }

    /// <summary>Saves a copy under a new name (duplicate project) and keeps editing the original.</summary>
    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void SaveCopy()
    {
        if (Workspace is null) return;
        var folder = Workspace.FilePath is { } p ? Path.GetDirectoryName(p) : Settings.EffectiveProjectLocation;
        var path = Services.Files.SaveProject(NewProjectViewModel.SafeFileName($"{Workspace.ProjectName} (copy)") + AppInfo.ProjectFileExtension, folder);
        if (path is null) return;
        try
        {
            var copy = Workspace.Document.Project.Clone();
            copy.Id = Guid.NewGuid();
            copy.Name = Path.GetFileNameWithoutExtension(path);
            ProjectFileStore.Save(copy, path);
            Services.Database.TouchRecentProject(path, copy.Name);
            Notify($"Saved a copy as “{Path.GetFileName(path)}”.", MessageKind.Info, "Open copy", () => OpenPath(path));
        }
        catch (ProjectFileException ex)
        {
            Services.Dialogs.ShowMessage("Couldn't save a copy", ex.Message, MessageKind.Error);
        }
    }

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void RenameProject()
    {
        if (Workspace is null) return;
        var vm = new RenameProjectViewModel(Workspace.ProjectName, Workspace.FilePath);
        if (!Services.Dialogs.ShowDialog(vm) || !vm.Accepted) return;
        var name = vm.Name.Trim();
        if (name != Workspace.ProjectName) Workspace.Document.Execute("Rename project", p => p.Name = name);
        if (vm.RenameFile && Workspace.FilePath is { } oldPath)
        {
            var newPath = Path.Combine(Path.GetDirectoryName(oldPath)!, NewProjectViewModel.SafeFileName(name) + AppInfo.ProjectFileExtension);
            if (string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(newPath))
            {
                Services.Dialogs.ShowMessage("Rename project", $"The project was renamed, but the file wasn't: “{Path.GetFileName(newPath)}” already exists.", MessageKind.Warning);
                return;
            }
            if (SaveTo(newPath))
            {
                try
                {
                    File.Delete(oldPath);
                    Services.Database.RemoveRecentProject(oldPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Notify($"The old file couldn't be removed: {ex.Message}", MessageKind.Warning);
                }
                Notify($"Renamed to “{Path.GetFileName(newPath)}”.", MessageKind.Info);
            }
        }
    }

    // ------------------------------------------------------------------ recovery & autosave

    private void ConfigureAutosave()
    {
        _autosaveTimer?.Dispose();
        _autosaveTimer = null;
        if (Settings.AutosaveIntervalMinutes <= 0) return;
        _autosaveTimer = Services.Timers.Create(TimeSpan.FromMinutes(Settings.AutosaveIntervalMinutes), AutosaveNow);
        _autosaveTimer.Start();
    }

    /// <summary>Writes a recovery copy (and optionally saves the project file) if there are unsaved changes.</summary>
    public void AutosaveNow()
    {
        if (Workspace is not { } ws) return;
        if (!ws.IsDirty && !ws.Document.HasUnsavedViewChanges) return;
        if (Settings.AutosaveToProjectFile && ws.FilePath is { } path)
        {
            SaveTo(path, quiet: true);
            return;
        }
        if (!ws.IsDirty) return;
        try
        {
            _recovery.Write(ws.SessionId, ws.Document.Project.Clone(), ws.FilePath);
        }
        catch (Exception ex) when (ex is ProjectFileException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (!_autosaveErrorShown) Notify("The recovery copy couldn't be written: " + ex.Message, MessageKind.Warning);
            _autosaveErrorShown = true;
        }
    }

    public void RestoreRecovery(RecoveryRecord record)
    {
        if (!EnsureCanCloseWorkspace()) return;
        try
        {
            var project = _recovery.Load(record);
            var doc = new ProjectDocument(project, record.OriginalPath, Services.Clock);
            doc.MarkDirty();
            OpenWorkspace(doc);
            _recovery.Discard(record.DocumentId);
            Start.RefreshRecoveries(_recovery.GetOrphaned());
            Notify(record.OriginalPath is null
                ? "Recovered your unsaved project. Save it to keep the changes."
                : "Recovered unsaved changes. Save to keep them.", MessageKind.Info);
            AutosaveNow();
        }
        catch (ProjectFileException ex)
        {
            Services.Dialogs.ShowMessage("Recovery failed", ex.Message, MessageKind.Error);
        }
    }

    /// <summary>Last-resort save when the application is crashing.</summary>
    public void EmergencySave()
    {
        try
        {
            if (Workspace is { IsDirty: true } ws) _recovery.Write(ws.SessionId, ws.Document.Project.Clone(), ws.FilePath);
        }
        catch
        {
            // nothing more we can do
        }
    }

    // ------------------------------------------------------------------ edit

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (Workspace?.Document.Undo() == true) OnDocumentStateChanged();
    }

    private bool CanUndo() => Workspace?.Document.History.CanUndo == true;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (Workspace?.Document.Redo() == true) OnDocumentStateChanged();
    }

    private bool CanRedo() => Workspace?.Document.History.CanRedo == true;

    // ------------------------------------------------------------------ dialogs

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void Export() => ShowExportDialog(printMode: false);

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void PrintPreview() => ShowExportDialog(printMode: true);

    private void ShowExportDialog(bool printMode)
    {
        if (Workspace?.ActiveSheet is null) return;
        using var vm = new ExportViewModel(this, Workspace, printMode);
        Services.Dialogs.ShowDialog(vm);
    }

    [RelayCommand]
    private void ShowSettings() => Services.Dialogs.ShowDialog(new SettingsViewModel(this));

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void ProjectSettings()
    {
        if (Workspace is not null) Services.Dialogs.ShowDialog(new ProjectSettingsViewModel(Workspace));
    }

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void FindReplace()
    {
        if (Workspace is not null) Services.Dialogs.ShowDialog(new FindReplaceViewModel(Workspace));
    }

    [RelayCommand]
    private void ShowAbout() => Services.Dialogs.ShowDialog(new AboutViewModel { DataFolder = Services.Database.Folder });

    [RelayCommand]
    private void ShowShortcuts() => Services.Dialogs.ShowDialog(new ShortcutsViewModel());

    // ------------------------------------------------------------------ view

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarVisible = !IsSidebarVisible;

    [RelayCommand]
    private void ToggleInspector() => IsInspectorVisible = !IsInspectorVisible;

    [RelayCommand]
    private void ShowFormatPanel() => ShowInspector(InspectorTab.Format);

    [RelayCommand]
    private void ShowTaskPanel() => ShowInspector(InspectorTab.Task);

    /// <summary>Compact presentation: hides the sidebar, properties panel and editing columns.</summary>
    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void TogglePresentation() => IsPresentationMode = !IsPresentationMode;

    /// <summary>Full-screen chart view.</summary>
    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private void ToggleFullScreen() => IsFullScreen = !IsFullScreen;

    [RelayCommand]
    private void ExitPresentation()
    {
        IsPresentationMode = false;
        IsFullScreen = false;
    }
}
