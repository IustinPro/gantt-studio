using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Documents;
using GanttStudio.Core.Model;
using GanttStudio.Core.Text;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.ViewModels.Shell;

public sealed partial class SheetTabViewModel(WorkspaceViewModel workspace, Guid id) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Name => workspace.Document.Project.FindSheet(Id)?.Name ?? string.Empty;
    public int TaskCount => workspace.Document.Project.FindSheet(Id)?.Tasks.Count(t => !t.IsSection) ?? 0;
    public bool IsActive => workspace.ActiveSheet?.SheetId == Id;
    internal void Raise() => OnPropertyChanged(string.Empty);
}

/// <summary>An open project: its sheets, the active editor and project-level commands.</summary>
public sealed partial class WorkspaceViewModel : ObservableObject, IDisposable
{
    private readonly Dictionary<Guid, SheetViewModel> _sheetVms = new();

    private readonly bool _isExample;

    internal WorkspaceViewModel(MainViewModel main, ProjectDocument document, bool isExample = false)
    {
        _isExample = isExample;
        Main = main;
        Document = document;
        Document.ActiveSheetProvider = () => ActiveSheet?.SheetId;
        Document.Changed += OnDocumentChanged;
        SyncSheets();
        Activate(Document.Project.Sheets[0].Id);
    }

    internal MainViewModel Main { get; }

    /// <summary>The main window view-model (for bindings to application commands).</summary>
    public MainViewModel Shell => Main;

    public ProjectDocument Document { get; }

    /// <summary>Identifies this editing session for crash recovery.</summary>
    public Guid SessionId { get; } = Guid.NewGuid();

    public ObservableCollection<SheetTabViewModel> Sheets { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTab))]
    private SheetViewModel? _activeSheet;

    /// <summary>The selected sheet in the sidebar list.</summary>
    public SheetTabViewModel? ActiveTab
    {
        get => Sheets.FirstOrDefault(t => t.Id == ActiveSheet?.SheetId);
        set
        {
            if (value is not null && value.Id != ActiveSheet?.SheetId) Activate(value.Id);
        }
    }

    public string ProjectName => Document.Project.Name;
    public string? FilePath => Document.FilePath;
    public string FileName => Document.FilePath is { } p ? Path.GetFileName(p) : "Not saved yet";
    public bool IsDirty => Document.IsDirty;

    /// <summary>The built-in example project, opened unsaved; it becomes an ordinary project once saved.</summary>
    public bool IsExample => _isExample && Document.FilePath is null;
    public bool CanDeleteSheet => Sheets.Count > 1;

    /// <summary>Shown after the project name in the title bar while there are unsaved changes.</summary>
    public string DirtyMarker => Document.IsDirty ? "  •" : string.Empty;

    public string SavedStatus => Document.FilePath is null ? "Not saved yet"
        : Document.IsDirty ? "Unsaved changes"
        : Document.LastSavedUtc is { } t ? $"Saved {t.ToLocalTime():HH:mm}" : "Saved";

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind == DocumentChangeKind.View && e.LayoutOnly)
        {
            // Zoom or a width changed: nothing to rebuild, just redraw.
            ActiveSheet?.RefreshLayout();
            OnPropertyChanged(nameof(SavedStatus));
            return;
        }
        if (e.Kind == DocumentChangeKind.Replaced)
        {
            SyncSheets();
            var target = Document.LastRestoredSheetId is { } id && Document.Project.FindSheet(id) is not null ? id
                : ActiveSheet is { } a && Document.Project.FindSheet(a.SheetId) is not null ? a.SheetId
                : Document.Project.Sheets[0].Id;
            if (ActiveSheet?.SheetId != target) Activate(target);
            else ActiveSheet.RequestRefresh();
        }
        else if (e.Kind != DocumentChangeKind.Saved)
        {
            SyncSheets();
            if (ActiveSheet is { } a && Document.Project.FindSheet(a.SheetId) is null) Activate(Document.Project.Sheets[0].Id);
            else ActiveSheet?.RequestRefresh();
        }
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(SavedStatus));
        OnPropertyChanged(nameof(DirtyMarker));
        OnPropertyChanged(nameof(IsExample));
        Main.OnDocumentStateChanged();
    }

    private void SyncSheets()
    {
        var ids = Document.Project.Sheets.Select(s => s.Id).ToList();
        for (var i = Sheets.Count - 1; i >= 0; i--)
            if (!ids.Contains(Sheets[i].Id)) Sheets.RemoveAt(i);
        for (var i = 0; i < ids.Count; i++)
        {
            var existing = Sheets.FirstOrDefault(s => s.Id == ids[i]);
            if (existing is null) Sheets.Insert(i, new SheetTabViewModel(this, ids[i]));
            else if (Sheets.IndexOf(existing) != i) Sheets.Move(Sheets.IndexOf(existing), i);
        }
        foreach (var t in Sheets) t.Raise();
        OnPropertyChanged(nameof(ActiveTab));
        foreach (var stale in _sheetVms.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            _sheetVms[stale].Dispose();
            _sheetVms.Remove(stale);
        }
        OnPropertyChanged(nameof(CanDeleteSheet));
    }

    public void Activate(Guid sheetId)
    {
        if (Document.Project.FindSheet(sheetId) is null) return;
        if (!_sheetVms.TryGetValue(sheetId, out var vm)) _sheetVms[sheetId] = vm = new SheetViewModel(this, sheetId);
        else vm.Refresh();
        ActiveSheet = vm;
        foreach (var t in Sheets) t.Raise();
    }

    [RelayCommand]
    private void ActivateSheet(SheetTabViewModel? tab)
    {
        if (tab is not null) Activate(tab.Id);
    }

    /// <summary>Re-renders charts, e.g. after switching between light and dark themes.</summary>
    internal void RefreshCharts()
    {
        foreach (var s in _sheetVms.Values) s.RefreshChart();
    }

    // ------------------------------------------------------------------ sheet commands

    private string UniqueSheetName(string baseName)
    {
        var names = Document.Project.Sheets.Select(s => s.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!names.Contains(baseName)) return baseName;
        for (var i = 2; ; i++)
            if (!names.Contains($"{baseName} {i}")) return $"{baseName} {i}";
    }

    private static string? ValidateSheetName(string name) => string.IsNullOrWhiteSpace(name) ? "Please enter a name." : name.Trim().Length > 80 ? "That name is too long." : null;

    [RelayCommand]
    private void AddSheet()
    {
        var name = Main.Services.Dialogs.Prompt("New sheet", "Sheet name", UniqueSheetName("Sheet " + (Document.Project.Sheets.Count + 1)), ValidateSheetName);
        if (name is null) return;
        var sheet = new Sheet { Name = name.Trim() };
        sheet.Chart.ThemeId = Main.Settings.DefaultChartThemeId;
        sheet.Chart.DateFormat = ActiveSheet?.Sheet.Chart.DateFormat ?? Main.Settings.DefaultDateFormat;
        Document.Execute("Add sheet", p => p.Sheets.Add(sheet));
        Activate(sheet.Id);
    }

    [RelayCommand]
    private void DuplicateSheet(SheetTabViewModel? tab)
    {
        var source = Document.Project.FindSheet(tab?.Id ?? ActiveSheet?.SheetId ?? Guid.Empty);
        if (source is null) return;
        var copy = source.CloneWithNewIds();
        copy.Name = UniqueSheetName($"{source.Name} (copy)");
        Document.Execute("Duplicate sheet", p => p.Sheets.Insert(p.Sheets.FindIndex(s => s.Id == source.Id) + 1, copy));
        Activate(copy.Id);
    }

    [RelayCommand]
    private void RenameSheet(SheetTabViewModel? tab)
    {
        var sheet = Document.Project.FindSheet(tab?.Id ?? ActiveSheet?.SheetId ?? Guid.Empty);
        if (sheet is null) return;
        var name = Main.Services.Dialogs.Prompt("Rename sheet", "Sheet name", sheet.Name, ValidateSheetName);
        if (name is null || name.Trim() == sheet.Name) return;
        var id = sheet.Id;
        Document.Execute("Rename sheet", p => p.FindSheet(id)!.Name = name.Trim());
    }

    [RelayCommand]
    private void DeleteSheet(SheetTabViewModel? tab)
    {
        var sheet = Document.Project.FindSheet(tab?.Id ?? ActiveSheet?.SheetId ?? Guid.Empty);
        if (sheet is null) return;
        if (Document.Project.Sheets.Count <= 1)
        {
            Main.Notify("A project needs at least one sheet.", MessageKind.Info);
            return;
        }
        var count = sheet.Tasks.Count;
        if (!Main.Services.Dialogs.Confirm("Delete sheet",
                $"Delete the sheet “{sheet.Name}”{(count > 0 ? $" and its {count} row{(count == 1 ? "" : "s")}" : "")}? You can undo this with Ctrl+Z.",
                "Delete sheet", destructive: true))
            return;
        var id = sheet.Id;
        var index = Document.Project.Sheets.FindIndex(s => s.Id == id);
        Document.Execute("Delete sheet", p => p.Sheets.RemoveAll(s => s.Id == id));
        Activate(Document.Project.Sheets[Math.Clamp(index - 1, 0, Document.Project.Sheets.Count - 1)].Id);
    }

    [RelayCommand]
    private void MoveSheetUp(SheetTabViewModel? tab) => MoveSheet(tab, -1);

    [RelayCommand]
    private void MoveSheetDown(SheetTabViewModel? tab) => MoveSheet(tab, +1);

    private void MoveSheet(SheetTabViewModel? tab, int delta)
    {
        if (tab is null) return;
        var i = Document.Project.Sheets.FindIndex(s => s.Id == tab.Id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= Document.Project.Sheets.Count) return;
        Document.Execute("Reorder sheets", p =>
        {
            var s = p.Sheets[i];
            p.Sheets.RemoveAt(i);
            p.Sheets.Insert(j, s);
        });
    }

    public void Dispose()
    {
        Document.Changed -= OnDocumentChanged;
        foreach (var s in _sheetVms.Values) s.Dispose();
        _sheetVms.Clear();
    }
}
