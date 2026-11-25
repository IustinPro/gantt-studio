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
using GanttStudio.Export;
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
    private readonly BackupStore _backups;
    private List<ChartTheme> _customThemes = [];
    private IUiTimer? _autosaveTimer;
    private TaskClipboardData? _taskClipboard;
    private bool _autosaveErrorShown;
    private bool _autosaving;
    private bool _opening;

    // Serialises file writes (saves, copies, recovery copies) so they never overlap.
    private readonly SemaphoreSlim _fileGate = new(1, 1);

    public MainViewModel(AppServices services)
    {
        Services = services;
        _recovery = new RecoveryStore(services.Database);
        _backups = new BackupStore(services.Database.BackupFolder);
        Notifications = new NotificationCenter(services.Timers);
        Start = new StartViewModel(this);
        Tutorial = new Tutorial.TutorialViewModel(this);
    }

    /// <summary>The guided tutorial shown over the window.</summary>
    public Tutorial.TutorialViewModel Tutorial { get; }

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

    /// <summary>Short description of slow work in progress ("Saving…"), or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private string? _busyText;

    public bool IsBusy => BusyText is not null;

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

    private bool _sidebarAutoHidden;
    private bool _changingSidebarAutomatically;

    partial void OnIsSidebarVisibleChanged(bool value)
    {
        if (_changingSidebarAutomatically) return;
        _sidebarAutoHidden = false; // the user's own choice
        PersistLayout();
    }

    /// <summary>
    /// Hides the project panel while the window is too narrow for the timeline, and brings it back
    /// when there is room again. This never changes the remembered preference.
    /// </summary>
    public void AutoHideSidebar(bool hide)
    {
        if (hide == !IsSidebarVisible) return;
        if (!hide && !_sidebarAutoHidden) return; // only restore what was hidden automatically
        _changingSidebarAutomatically = true;
        try
        {
            IsSidebarVisible = !hide;
            _sidebarAutoHidden = hide;
        }
        finally
        {
            _changingSidebarAutomatically = false;
        }
    }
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
        Tutorial.Dispose();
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
            Services.Diagnostics.Error("Saving settings failed", ex);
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
        OpenPreviousVersionCommand.NotifyCanExecuteChanged();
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
        // Wait for a background write of this project to finish so it can't leave a stale recovery copy.
        _fileGate.Wait();
        try
        {
            DiscardRecovery(Workspace.SessionId);
        }
        finally
        {
            _fileGate.Release();
        }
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
        if (document.FilePath is { } path) TouchRecent(path, document.Project.Name);
        OnDocumentStateChanged();
        _autosaveErrorShown = false;
    }

    /// <summary>Opens a project file (loaded in the background). Failures are reported to the user.</summary>
    public void OpenPath(string path) => _ = OpenPathAsync(path);

    public async Task<bool> OpenPathAsync(string path)
    {
        if (_opening) return false;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Services.Diagnostics.Error($"Invalid project path: {path}", ex);
            Services.Dialogs.ShowMessage("Couldn't open the project", $"“{path}” isn't a valid file location.", MessageKind.Error);
            return false;
        }
        if (Workspace?.FilePath is { } current && string.Equals(Path.GetFullPath(current), full, StringComparison.OrdinalIgnoreCase)) return true;
        if (!EnsureCanCloseWorkspace()) return false;

        _opening = true;
        BusyText = "Opening…";
        try
        {
            var clock = Services.Clock;
            // Reading, repairing and scheduling the project happen off the UI thread.
            var document = await Services.Background.Run(() => new ProjectDocument(ProjectFileStore.Load(full), full, clock));
            OpenWorkspace(document);
            return true;
        }
        catch (ProjectFileException ex)
        {
            Services.Diagnostics.Error($"Opening {full} failed", ex);
            Services.Dialogs.ShowMessage("Couldn't open the project", ex.Message, MessageKind.Error);
            Start.Refresh();
            return false;
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error($"Opening {full} failed unexpectedly", ex);
            Services.Dialogs.ShowMessage("Couldn't open the project",
                $"Something unexpected went wrong while reading “{Path.GetFileName(full)}”. The file was not changed. Details were written to the log.", MessageKind.Error);
            Start.Refresh();
            return false;
        }
        finally
        {
            _opening = false;
            BusyText = null;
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
        OnProjectCreated(vm.FilePath);
        if (vm.SelectedTemplate.Kind == ProjectTemplateKind.Blank)
            Notify("Start by adding a section, then add tasks underneath it.", MessageKind.Info);
    }

    /// <summary>Number of projects created with New in this session (the tutorial watches it).</summary>
    public int ProjectsCreated { get; private set; }

    private void OnProjectCreated(string path)
    {
        ProjectsCreated++;
        // A project made while the first-chart tutorial asks for one is the tutorial's project:
        // it is the only file the tutorial will ever offer to delete.
        if (Tutorial.IsActive) Tutorial.NoteCreatedProject(path);
    }

    /// <summary>
    /// Creates and opens a new blank project without asking questions (the tutorial's
    /// "Create it for me"). It goes in the default projects folder under a name that is not taken.
    /// </summary>
    public string? CreateProjectForTutorial(string name)
    {
        if (!EnsureCanCloseWorkspace()) return null;
        var folder = Settings.EffectiveProjectLocation;
        var path = Path.Combine(folder, NewProjectViewModel.SafeFileName(name) + AppInfo.ProjectFileExtension);
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{NewProjectViewModel.SafeFileName(name)} ({n}){AppInfo.ProjectFileExtension}");
        var project = ProjectTemplates.Create(ProjectTemplateKind.Blank, Path.GetFileNameWithoutExtension(path), Services.Clock.Today);
        ApplyNewProjectDefaults(project);
        try
        {
            ProjectFileStore.Save(project, path);
        }
        catch (ProjectFileException ex)
        {
            Services.Diagnostics.Error($"Creating the tutorial project {path} failed", ex);
            Services.Dialogs.ShowMessage("Couldn't create the project", ex.Message, MessageKind.Error);
            return null;
        }
        var doc = new ProjectDocument(project, path, Services.Clock);
        doc.MarkSaved(path);
        OpenWorkspace(doc);
        OnProjectCreated(path);
        return path;
    }

    /// <summary>Records that a tutorial has been finished (it gets a tick in the Learn window).</summary>
    public void MarkTutorialCompleted(string id)
    {
        if (!Settings.HasCompletedTutorial(id)) ApplySettings(Settings.WithCompletedTutorial(id), quiet: true);
        Start.RaiseTutorialState();
    }

    /// <summary>Removes a project from the recent list (after it was deleted).</summary>
    public void ForgetRecentProject(string path)
    {
        try
        {
            Services.Database.RemoveRecentProject(path);
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error("Updating the recent projects list failed", ex);
        }
        Start.Refresh();
    }

    /// <summary>Opens the Learn window (tutorials, example project, shortcuts).</summary>
    [RelayCommand]
    private void ShowLearn() => Services.Dialogs.ShowDialog(new LearnViewModel(this));

    /// <summary>Starts the "Create your first Gantt chart" walkthrough.</summary>
    [RelayCommand]
    private void StartFirstChartTutorial() => Tutorial.Start(GanttStudio.ViewModels.Tutorial.TutorialLibrary.FirstChart);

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
    private async Task Save()
    {
        if (Workspace is null) return;
        var path = Workspace.FilePath ?? AskSavePath();
        if (path is not null) await SaveInBackgroundAsync(path);
    }

    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private async Task SaveAs()
    {
        var path = AskSavePath();
        if (path is not null) await SaveInBackgroundAsync(path);
    }

    /// <summary>
    /// Saves now and waits for the result (used when a project or the app is about to close,
    /// where the answer is needed before continuing). Returns false if not saved.
    /// </summary>
    public bool TrySave()
    {
        if (Workspace is null) return false;
        var path = Workspace.FilePath ?? AskSavePath();
        return path is not null && SaveNow(path);
    }

    private string? AskSavePath()
    {
        if (Workspace is null) return null;
        var folder = Workspace.FilePath is { } p ? Path.GetDirectoryName(p) : Settings.EffectiveProjectLocation;
        return Services.Files.SaveProject(NewProjectViewModel.SafeFileName(Workspace.ProjectName) + AppInfo.ProjectFileExtension, folder);
    }

    /// <summary>True while a save is being written.</summary>
    public bool IsSaving { get; private set; }

    /// <summary>
    /// Writes a snapshot of the project in the background so the window stays responsive.
    /// Edits made meanwhile keep the project marked as unsaved. Saves never overlap.
    /// </summary>
    private async Task<bool> SaveInBackgroundAsync(string path, bool quiet = false)
    {
        if (Workspace is not { } ws || !TryGetFullPath(path, quiet, out var full)) return false;
        var doc = ws.Document;
        var (snapshot, point) = doc.CaptureForSave();
        await _fileGate.WaitAsync();
        IsSaving = true;
        if (!quiet) BusyText = "Saving…";
        try
        {
            var now = Services.Clock.UtcNow;
            await Services.Background.Run(() =>
            {
                BackUp(full, snapshot.Id, now);
                ProjectFileStore.Save(snapshot, full);
            });
            AfterSaved(ws, full, point);
            return true;
        }
        catch (Exception ex)
        {
            ReportSaveFailure(full, ex, quiet);
            return false;
        }
        finally
        {
            IsSaving = false;
            if (!quiet) BusyText = null;
            _fileGate.Release();
        }
    }

    /// <summary>Writes the project on the calling thread and waits (closing paths only).</summary>
    private bool SaveNow(string path)
    {
        if (Workspace is not { } ws || !TryGetFullPath(path, quiet: false, out var full)) return false;
        var (snapshot, point) = ws.Document.CaptureForSave();
        _fileGate.Wait();
        try
        {
            BackUp(full, snapshot.Id, Services.Clock.UtcNow);
            ProjectFileStore.Save(snapshot, full);
            AfterSaved(ws, full, point);
            return true;
        }
        catch (Exception ex)
        {
            ReportSaveFailure(full, ex, quiet: false);
            return false;
        }
        finally
        {
            _fileGate.Release();
        }
    }

    // Keeps the version on disk before it is overwritten. Never blocks the save itself.
    private void BackUp(string path, Guid projectId, DateTime utcNow)
    {
        try
        {
            if (_backups.BackupBeforeOverwrite(path, projectId, utcNow) is { } copy) Services.Diagnostics.Info($"Kept previous version as {copy}");
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error($"Keeping a previous version of {path} failed", ex);
        }
    }

    /// <summary>True when previous versions of the open project have been kept.</summary>
    public bool HasPreviousVersions => Workspace is { } ws && _backups.List(ws.Document.Project.Id).Count > 0;

    /// <summary>Opens a kept previous version as a new, unsaved project (the original file is untouched).</summary>
    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private async Task OpenPreviousVersion()
    {
        if (Workspace is not { } ws) return;
        var folder = _backups.FolderFor(ws.Document.Project.Id);
        if (!Directory.Exists(folder))
        {
            Services.Dialogs.ShowMessage("No previous versions yet",
                "A previous version is kept each time saving replaces this project's file (at most every 10 minutes, the last 5 are kept).", MessageKind.Info);
            return;
        }
        var path = Services.Files.OpenProject(folder);
        if (path is null || !EnsureCanCloseWorkspace()) return;
        BusyText = "Opening…";
        try
        {
            var clock = Services.Clock;
            var project = await Services.Background.Run(() => ProjectFileStore.Load(path));
            project.Id = Guid.NewGuid();
            project.Name += " (previous version)";
            var doc = new ProjectDocument(project, null, clock);
            doc.MarkDirty();
            OpenWorkspace(doc);
            Notify("Opened a previous version as a new project. Save it under a new name to keep it.", MessageKind.Info);
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error($"Opening previous version {path} failed", ex);
            Services.Dialogs.ShowMessage("Couldn't open the previous version", ex is ProjectFileException ? ex.Message
                : "The file couldn't be read. Details were written to the log.", MessageKind.Error);
        }
        finally
        {
            BusyText = null;
        }
    }

    private bool TryGetFullPath(string path, bool quiet, out string full)
    {
        try
        {
            full = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            full = path;
            ReportSaveFailure(path, new ProjectFileException($"“{path}” isn't a valid file location.", ex), quiet);
            return false;
        }
    }

    // Runs on the UI thread while the file gate is held, so a recovery write can't slip in between.
    private void AfterSaved(WorkspaceViewModel ws, string full, ProjectDocument.SavePoint point)
    {
        ws.Document.MarkSaved(full, point);
        if (!ws.Document.IsDirty) DiscardRecovery(ws.SessionId);
        TouchRecent(full, ws.Document.Project.Name);
        _autosaveErrorShown = false;
        OnDocumentStateChanged();
        Services.Diagnostics.Info($"Saved {full}");
    }

    private void ReportSaveFailure(string path, Exception ex, bool quiet)
    {
        Services.Diagnostics.Error($"Saving {path} failed", ex);
        var reason = ex is ProjectFileException ? ex.Message
            : "Something unexpected went wrong while writing the file. Details were written to the log.";
        if (quiet)
        {
            if (!_autosaveErrorShown) Notify("Autosave couldn't write the project file. " + reason, MessageKind.Warning);
            _autosaveErrorShown = true;
            return;
        }
        Services.Dialogs.ShowMessage("Couldn't save the project",
            reason + "\n\nYour changes are still open. You can try again, or use Save as to save to a different folder.", MessageKind.Error);
    }

    private void TouchRecent(string path, string name)
    {
        try
        {
            Services.Database.TouchRecentProject(path, name);
        }
        catch (Exception ex)
        {
            // The recent list is a convenience; never let it block saving or opening.
            Services.Diagnostics.Error("Updating the recent projects list failed", ex);
        }
    }

    private void DiscardRecovery(Guid sessionId)
    {
        try
        {
            _recovery.Discard(sessionId);
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error("Removing a recovery copy failed", ex);
        }
    }

    /// <summary>Saves a copy under a new name (duplicate project) and keeps editing the original.</summary>
    [RelayCommand(CanExecute = nameof(HasWorkspace))]
    private async Task SaveCopy()
    {
        if (Workspace is null) return;
        var folder = Workspace.FilePath is { } p ? Path.GetDirectoryName(p) : Settings.EffectiveProjectLocation;
        var path = Services.Files.SaveProject(NewProjectViewModel.SafeFileName($"{Workspace.ProjectName} (copy)") + AppInfo.ProjectFileExtension, folder);
        if (path is null) return;
        var copy = Workspace.Document.Project.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = Path.GetFileNameWithoutExtension(path);
        await _fileGate.WaitAsync();
        BusyText = "Saving a copy…";
        try
        {
            await Services.Background.Run(() => ProjectFileStore.Save(copy, path));
            TouchRecent(path, copy.Name);
            Notify($"Saved a copy as “{Path.GetFileName(path)}”.", MessageKind.Info, "Open copy", () => OpenPath(path));
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error($"Saving a copy to {path} failed", ex);
            Services.Dialogs.ShowMessage("Couldn't save a copy", ex is ProjectFileException ? ex.Message
                : "Something unexpected went wrong while writing the file. Details were written to the log.", MessageKind.Error);
        }
        finally
        {
            BusyText = null;
            _fileGate.Release();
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
            if (SaveNow(newPath))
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
    public void AutosaveNow() => _ = AutosaveAsync();

    public async Task AutosaveAsync()
    {
        if (Workspace is not { } ws || _autosaving) return;
        if (!ws.IsDirty && !ws.Document.HasUnsavedViewChanges) return;
        _autosaving = true;
        try
        {
            if (Settings.AutosaveToProjectFile && ws.FilePath is { } path)
            {
                await SaveInBackgroundAsync(path, quiet: true);
                return;
            }
            if (!ws.IsDirty) return;
            var snapshot = ws.Document.Project.Clone();
            var sessionId = ws.SessionId;
            var originalPath = ws.FilePath;
            await _fileGate.WaitAsync();
            try
            {
                // The project may have been saved or closed while we waited.
                if (Workspace != ws || !ws.IsDirty) return;
                await Services.Background.Run(() => _recovery.Write(sessionId, snapshot, originalPath));
            }
            finally
            {
                _fileGate.Release();
            }
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error("Writing the recovery copy failed", ex);
            if (!_autosaveErrorShown) Notify("The recovery copy couldn't be written. Save your project to keep your changes safe.", MessageKind.Warning);
            _autosaveErrorShown = true;
        }
        finally
        {
            _autosaving = false;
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
        catch (Exception ex)
        {
            Services.Diagnostics.Error("Restoring a recovery copy failed", ex);
            Services.Dialogs.ShowMessage("Recovery failed", ex is ProjectFileException ? ex.Message
                : "The recovery copy couldn't be read. Details were written to the log.", MessageKind.Error);
        }
    }

    /// <summary>Last-resort save when the application is crashing.</summary>
    public void EmergencySave()
    {
        try
        {
            if (Workspace is not { IsDirty: true } ws) return;
            // Don't wait long for a save in progress: the process may be going down.
            var gate = _fileGate.Wait(TimeSpan.FromSeconds(2));
            try
            {
                _recovery.Write(ws.SessionId, ws.Document.Project.Clone(), ws.FilePath);
            }
            finally
            {
                if (gate) _fileGate.Release();
            }
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error("Emergency recovery copy failed", ex);
        }
    }

    /// <summary>Waits for any file write in progress to finish (called before the app exits).</summary>
    public void WaitForPendingWrites(TimeSpan timeout)
    {
        if (_fileGate.Wait(timeout)) _fileGate.Release();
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

    /// <summary>Raised after an export has been written (the tutorial listens for this).</summary>
    public event EventHandler<ExportResult>? ExportCompleted;

    /// <summary>
    /// Writes an export in the background (large PDFs and high-resolution images can take a few
    /// seconds). The job must work on a snapshot of the project, not the live model.
    /// </summary>
    public async Task<bool> ExportInBackgroundAsync(ExportJob job, string path)
    {
        BusyText = "Exporting…";
        try
        {
            var result = await Services.Background.Run(() => Exporter.Export(job, path));
            foreach (var w in result.Warnings) Notify(w, MessageKind.Warning);
            var first = result.Files[0];
            Notify(result.Files.Count == 1 ? $"Exported {Path.GetFileName(first)}" : $"Exported {result.Files.Count} files", MessageKind.Info,
                "Open", () => Services.Shell.OpenWithDefaultApp(first));
            Services.Diagnostics.Info($"Exported {string.Join(", ", result.Files)}");
            ExportCompleted?.Invoke(this, result);
            return true;
        }
        catch (Exception ex)
        {
            Services.Diagnostics.Error($"Export to {path} failed", ex);
            var reason = ex is IOException or UnauthorizedAccessException or ProjectFileException
                ? ex.Message
                : ex is OutOfMemoryException
                    ? "There isn't enough memory for an image this large. Try a lower resolution or a smaller date range."
                    : "Something unexpected went wrong. Details were written to the log.";
            Services.Dialogs.ShowMessage("Couldn't export the chart", reason, MessageKind.Error);
            return false;
        }
        finally
        {
            BusyText = null;
        }
    }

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
    private void ShowAbout() => Services.Dialogs.ShowDialog(new AboutViewModel(Services.Shell) { DataFolder = Services.Database.Folder });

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
