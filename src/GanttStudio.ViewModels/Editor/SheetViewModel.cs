using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Calendar;
using GanttStudio.Core.Documents;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;
using GanttStudio.Core.Scheduling;
using GanttStudio.Core.Search;
using GanttStudio.Core.Text;
using GanttStudio.Core.Themes;
using GanttStudio.Rendering;
using GanttStudio.ViewModels.Infrastructure;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Editor;

public sealed record RowRequest(Guid TaskId, string Column);

public sealed record DateScrollRequest(DateOnly Date, bool Center);

public sealed record IssueItem(Guid TaskId, string Wbs, string Message, IssueSeverity Severity);

/// <summary>
/// Editor state for one sheet: visible rows, selection, filter, chart model and every
/// editing command. All model changes go through <see cref="ProjectDocument.Execute"/>.
/// </summary>
public sealed partial class SheetViewModel : ObservableObject, IDisposable
{
    private readonly Dictionary<Guid, TaskRowViewModel> _rowCache = new();
    private readonly HashSet<Guid> _selection = new();
    private Guid? _primary;
    private Guid? _anchor;
    private bool _refreshing;
    private HashSet<Guid>? _visibleIds;

    internal SheetViewModel(WorkspaceViewModel workspace, Guid sheetId)
    {
        Workspace = workspace;
        SheetId = sheetId;
        Inspector = new TaskInspectorViewModel(this);
        Format = new ChartFormatViewModel(this);
        Analysis = Doc.GetAnalysis(Sheet);
        Chart = BuildChart();
        Refresh();
    }

    internal WorkspaceViewModel Workspace { get; }
    internal MainViewModel Main => Workspace.Main;

    /// <summary>The main window view-model (for bindings to application commands).</summary>
    public MainViewModel Shell => Workspace.Main;
    internal ProjectDocument Doc => Workspace.Document;
    internal AppServices Services => Main.Services;
    public Guid SheetId { get; }

    /// <summary>The current sheet instance (changes after undo/redo, so never cache it).</summary>
    internal Sheet Sheet => Doc.Project.FindSheet(SheetId) ?? throw new InvalidOperationException("The sheet no longer exists.");
    internal Project Project => Doc.Project;
    internal WorkCalendar Calendar => Doc.Project.Calendar;
    internal DateOnly Today => Services.Clock.Today;

    public string Name => Sheet.Name;
    public RangeObservableCollection<TaskRowViewModel> Rows { get; } = new();
    public ObservableCollection<IssueItem> Issues { get; } = [];
    public TaskInspectorViewModel Inspector { get; }
    public ChartFormatViewModel Format { get; }
    public SheetAnalysis Analysis { get; private set; }
    public ChartModel Chart { get; private set; }

    public bool IsEmpty => Sheet.Tasks.Count == 0;

    /// <summary>Number of dependency links on this sheet.</summary>
    public int LinkCount => Sheet.Dependencies.Count;

    /// <summary>Row counts for the status bar, e.g. "14 tasks · 2 milestones".</summary>
    public string CountsText
    {
        get
        {
            var st = Analysis.Statistics;
            if (st.TaskCount + st.MilestoneCount + st.SectionCount == 0) return "No tasks yet";
            var parts = new List<string> { st.TaskCount == 1 ? "1 task" : $"{st.TaskCount} tasks" };
            if (st.MilestoneCount > 0) parts.Add(st.MilestoneCount == 1 ? "1 milestone" : $"{st.MilestoneCount} milestones");
            if (st.SectionCount > 0) parts.Add(st.SectionCount == 1 ? "1 section" : $"{st.SectionCount} sections");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>What is selected, for the status bar: the row's number, name and dates, or a count.</summary>
    public string SelectionSummary
    {
        get
        {
            if (_selection.Count == 0) return string.Empty;
            if (_selection.Count > 1) return $"{_selection.Count} rows selected";
            if (PrimaryRow is not { } r) return string.Empty;
            var label = $"{r.Wbs}  {r.Name}";
            return r.IsMilestone ? $"{label} · {r.StartText}" : $"{label} · {r.StartText} – {r.FinishText} · {r.DurationText}";
        }
    }
    public bool HasRows => Rows.Count > 0;
    public int IssueCount => Issues.Count;
    public bool HasIssues => Issues.Count > 0;

    // ------------------------------------------------------------------ events for the view

    /// <summary>The chart needs repainting (model, selection or view settings changed).</summary>
    public event EventHandler? ChartChanged;

    /// <summary>The selection changed programmatically (the table should mirror it).</summary>
    public event EventHandler? SelectionChanged;

    public event EventHandler<RowRequest>? ScrollIntoViewRequested;

    /// <summary>The view should start editing a cell (e.g. the name of a newly added task).</summary>
    public event EventHandler<RowRequest>? EditRequested;

    public event EventHandler<DateScrollRequest>? ScrollToDateRequested;

    /// <summary>The view should finish (commit) a cell edit in progress, e.g. before an automatic change.</summary>
    public event EventHandler? EndEditRequested;

    internal void RequestEndEdit() => EndEditRequested?.Invoke(this, EventArgs.Empty);

    // ------------------------------------------------------------------ refresh

    private bool _refreshPending;

    /// <summary>
    /// Set by the view while the task table commits a cell edit, so that rows are not added or
    /// removed in the middle of the grid's edit transaction; the refresh runs right after.
    /// </summary>
    public bool DeferRefresh { get; set; }

    /// <summary>Refreshes now, or as soon as the current cell edit has finished.</summary>
    public void RequestRefresh()
    {
        if (!DeferRefresh)
        {
            Refresh();
            return;
        }
        if (_refreshPending) return;
        _refreshPending = true;
        Services.Dispatcher.Post(() =>
        {
            _refreshPending = false;
            Refresh();
        });
    }

    /// <summary>Rebuilds analysis, chart model and the visible rows from the document.</summary>
    public void Refresh()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var sheet = Sheet;
            Analysis = Doc.GetAnalysis(sheet);
            _visibleIds = Filter.VisibleIds(sheet, Analysis);
            Chart = BuildChart();

            var rows = new List<TaskRowViewModel>(Chart.Rows.Count);
            var live = new HashSet<Guid>();
            var dateFormat = sheet.Chart.DateFormat;
            var working = Calendar.UsesWorkingDays;
            foreach (var cr in Chart.Rows)
            {
                var t = sheet.Find(cr.Id);
                if (t is null) continue;
                if (!_rowCache.TryGetValue(cr.Id, out var vm))
                    _rowCache[cr.Id] = vm = new TaskRowViewModel(this, cr.Id);
                vm.Update(t, Analysis.Get(cr.Id), cr, Project.FindCategory(t.CategoryId)?.Name ?? string.Empty, dateFormat, working);
                rows.Add(vm);
                live.Add(cr.Id);
            }
            Rows.SyncTo(rows);

            var existing = sheet.Tasks.Select(t => t.Id).ToHashSet();
            foreach (var stale in _rowCache.Keys.Where(k => !existing.Contains(k)).ToList()) _rowCache.Remove(stale);

            // Selection can only contain visible rows.
            var before = _selection.Count;
            _selection.IntersectWith(live);
            if (_primary is { } p && !_selection.Contains(p)) _primary = _selection.FirstOrDefault() is var f && f != Guid.Empty ? f : null;
            var selectionChanged = before != _selection.Count;

            Issues.Clear();
            foreach (var issue in Analysis.Issues.OrderByDescending(i => i.Severity))
                Issues.Add(new IssueItem(issue.TaskId, Analysis.IdToWbs.GetValueOrDefault(issue.TaskId, ""), issue.Message, issue.Severity));

            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(HasRows));
            OnPropertyChanged(nameof(CountsText));
            OnPropertyChanged(nameof(SelectionSummary));
            OnPropertyChanged(nameof(IssueCount));
            OnPropertyChanged(nameof(HasIssues));
            OnPropertyChanged(nameof(PixelsPerDay));
            OnPropertyChanged(nameof(ZoomName));
            OnPropertyChanged(nameof(HeaderHeight));
            OnPropertyChanged(nameof(RowHeight));
            OnPropertyChanged(nameof(CategoryChoices));
            OnPropertyChanged(nameof(ResourceSuggestions));
            Inspector.Refresh();
            Format.Refresh();
            NotifyCommands();
            if (selectionChanged) SelectionChanged?.Invoke(this, EventArgs.Empty);
            ChartChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>Zoom or a width changed: the rows are the same, so only notify the view and redraw.</summary>
    internal void RefreshLayout()
    {
        OnPropertyChanged(nameof(PixelsPerDay));
        OnPropertyChanged(nameof(ZoomName));
        OnPropertyChanged(nameof(TableWidth));
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Rebuilds only the chart model (e.g. after the app theme changed).</summary>
    public void RefreshChart()
    {
        Chart = BuildChart();
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private ChartModel BuildChart()
    {
        // The editor always draws on the application's own light or dark surface so the chart
        // matches the task table; a theme's presentation background is used for exports.
        var sheet = Sheet;
        var theme = Main.ResolveTheme(sheet.Chart.ThemeId);
        var style = ChartStyle.Resolve(sheet.Chart, theme, Main.IsDarkTheme ? ChartSurface.Dark : ChartSurface.Light, null);
        return ChartModelBuilder.Build(Project, sheet, Analysis, style, new ChartBuildOptions
        {
            RespectCollapsed = _visibleIds is null,
            VisibleIds = _visibleIds,
            Today = Today,
        });
    }

    /// <summary>Header height of the chart, used by the table so both headers line up.</summary>
    public double HeaderHeight => Chart.Style.HeaderHeight;

    /// <summary>Row height shared by the table and the chart.</summary>
    public double RowHeight => Sheet.Chart.RowHeight;

    /// <summary>First visible day of the timeline (view state kept per sheet while the app runs).</summary>
    public double? ViewStartDay { get; set; }

    /// <summary>Vertical scroll position in pixels (view state).</summary>
    public double ScrollY { get; set; }

    // ------------------------------------------------------------------ categories / suggestions

    public IReadOnlyList<Choice<Guid>> CategoryChoices =>
        Project.Categories.Select(c => new Choice<Guid>(c.Id, c.Name)).Prepend(new Choice<Guid>(Guid.Empty, "None")).ToList();

    public IReadOnlyList<string> ResourceSuggestions =>
        Project.Sheets.SelectMany(s => s.Tasks).SelectMany(t => SheetAnalyzer.SplitResources(t.AssignedTo))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();

    // ------------------------------------------------------------------ selection

    public IReadOnlyCollection<Guid> SelectedIds => _selection;
    public IReadOnlySet<Guid> SelectedSet => _selection;
    public int SelectionCount => _selection.Count;
    public bool HasSelection => _selection.Count > 0;
    public TaskRowViewModel? PrimaryRow => _primary is { } id && _rowCache.TryGetValue(id, out var r) ? r : null;

    public TaskRowViewModel? RowById(Guid id) => _rowCache.GetValueOrDefault(id);

    /// <summary>Called by the table when its selection changes.</summary>
    public void SetSelectionFromView(IEnumerable<Guid> ids, Guid? primary)
    {
        var set = ids.ToHashSet();
        if (set.SetEquals(_selection) && primary == _primary) return;
        _selection.Clear();
        _selection.UnionWith(set);
        _primary = primary is { } p && set.Contains(p) ? p : set.FirstOrDefault() is var f && f != Guid.Empty ? f : null;
        _anchor = _primary;
        OnSelectionChanged(raiseForView: false);
    }

    /// <summary>Selects rows programmatically (chart clicks, new rows, issues list).</summary>
    public void Select(Guid id, bool toggle = false, bool extend = false)
    {
        if (extend && _anchor is { } anchor)
        {
            var a = Rows.ToList().FindIndex(r => r.Id == anchor);
            var b = Rows.ToList().FindIndex(r => r.Id == id);
            if (a >= 0 && b >= 0)
            {
                _selection.Clear();
                for (var i = Math.Min(a, b); i <= Math.Max(a, b); i++) _selection.Add(Rows[i].Id);
                _primary = id;
                OnSelectionChanged(raiseForView: true);
                return;
            }
        }
        if (toggle)
        {
            if (!_selection.Remove(id)) _selection.Add(id);
        }
        else
        {
            _selection.Clear();
            _selection.Add(id);
        }
        _primary = _selection.Contains(id) ? id : _selection.FirstOrDefault();
        _anchor = id;
        OnSelectionChanged(raiseForView: true);
    }

    public void SelectMany(IEnumerable<Guid> ids)
    {
        _selection.Clear();
        _selection.UnionWith(ids);
        _primary = _selection.FirstOrDefault();
        _anchor = _primary;
        OnSelectionChanged(raiseForView: true);
    }

    [RelayCommand]
    public void ClearSelection()
    {
        if (_selection.Count == 0) return;
        _selection.Clear();
        _primary = null;
        OnSelectionChanged(raiseForView: true);
    }

    [RelayCommand]
    private void SelectAll() => SelectMany(Rows.Select(r => r.Id));

    private void OnSelectionChanged(bool raiseForView)
    {
        OnPropertyChanged(nameof(SelectedIds));
        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(PrimaryRow));
        OnPropertyChanged(nameof(SelectionSummary));
        Inspector.Refresh();
        NotifyCommands();
        if (raiseForView) SelectionChanged?.Invoke(this, EventArgs.Empty);
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<Guid> SelectedInOutlineOrder()
    {
        var tasks = Sheet.Tasks;
        return tasks.Where(t => _selection.Contains(t.Id)).Select(t => t.Id).ToList();
    }

    // ------------------------------------------------------------------ editing primitives

    /// <summary>Runs an undoable edit against this sheet. Validation errors become a toast.</summary>
    internal bool Execute(string description, Action<Project, Sheet> edit, string? coalesceKey = null)
    {
        try
        {
            Doc.Execute(description, p =>
            {
                var sheet = p.FindSheet(SheetId) ?? throw new InvalidOperationException("The sheet no longer exists.");
                edit(p, sheet);
            }, coalesceKey);
            return true;
        }
        catch (ScheduleEditException ex)
        {
            Main.Notify(ex.Message, MessageKind.Warning);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            // An edit that broke an internal rule: the document has already been restored.
            Services.Diagnostics.Error($"Edit \"{description}\" was rejected", ex);
            Main.Notify("That change couldn't be made, so nothing was changed. " + ex.Message, MessageKind.Warning);
            return false;
        }
    }

    internal bool EditTask(TaskRowViewModel row, string description, Action<TaskItem> edit, string? coalesceKey = null) =>
        EditTask(row, description, (t, _, _) => edit(t), coalesceKey);

    internal bool EditTask(TaskRowViewModel row, string description, Action<TaskItem, Project, Sheet> edit, string? coalesceKey = null)
    {
        var ok = Execute(description, (p, s) =>
        {
            var t = s.Find(row.Id) ?? throw new InvalidOperationException("That row no longer exists.");
            edit(t, p, s);
        }, coalesceKey);
        if (!ok) Services.Dispatcher.Post(row.RaiseAll); // revert the editor to the model value
        return ok;
    }

    private void Reject(TaskRowViewModel row, string message)
    {
        Main.Notify(message, MessageKind.Warning);
        Services.Dispatcher.Post(row.RaiseAll);
    }

    internal void EditName(TaskRowViewModel row, string value)
    {
        var name = (value ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            Reject(row, "A task needs a name.");
            return;
        }
        EditTask(row, "Rename", t => t.Name = name);
    }

    private bool TryParseDate(TaskRowViewModel row, string text, DateOnly relativeTo, out DateOnly date)
    {
        if (DateParser.TryParse(text, Sheet.Chart.DateFormat, Today, out date, relativeTo)) return true;
        Reject(row, $"“{text}” isn't a date I recognise. Try {DateFormats.Format(Today, Sheet.Chart.DateFormat)}, “3 Apr”, “today” or “+5”.");
        return false;
    }

    internal void EditStartText(TaskRowViewModel row, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == row.StartText) return;
        if (TryParseDate(row, text, row.StartValue, out var d)) EditStart(row, d);
    }

    internal void EditFinishText(TaskRowViewModel row, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == row.FinishText) return;
        if (TryParseDate(row, text, row.FinishValue, out var d)) EditFinish(row, d);
    }

    internal void EditStart(TaskRowViewModel row, DateOnly date)
    {
        var behavior = Main.Settings.StartEditBehavior;
        EditTask(row, "Change start date", (t, p, s) =>
        {
            if (t.IsSection && OutlineOperations.HasChildren(s.Tasks, s.IndexOf(t.Id)))
                ScheduleEngine.MoveTo(s, t, date, p.Calendar); // moving a section's start moves its subtasks
            else TaskEditor.SetStart(t, date, p.Calendar, behavior);
        });
    }

    internal void EditFinish(TaskRowViewModel row, DateOnly date)
    {
        if (row.DatesAreAutomatic)
        {
            Reject(row, "Section dates come from their subtasks. Switch on manual dates in the properties panel to set them yourself.");
            return;
        }
        EditTask(row, "Change finish date", t => TaskEditor.SetFinish(t, date));
    }

    internal void EditDurationText(TaskRowViewModel row, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == row.DurationText) return;
        if (row.IsMilestone)
        {
            Reject(row, "Milestones have no duration. Change the row type to a task to give it one.");
            return;
        }
        if (row.DatesAreAutomatic)
        {
            Reject(row, "A section's duration comes from its subtasks.");
            return;
        }
        var perWeek = Calendar.UsesWorkingDays ? Calendar.WorkingDaysPerWeek : 7;
        if (!DurationParser.TryParse(text, perWeek, out var days))
        {
            Reject(row, $"“{text}” isn't a duration. Use a number of days such as 5, 5d or 2w.");
            return;
        }
        var behavior = Main.Settings.DurationEditBehavior;
        EditTask(row, "Change duration", (t, p, _) => TaskEditor.SetDuration(t, days, p.Calendar, behavior));
    }

    internal void EditProgress(TaskRowViewModel row, double value, bool coalesce)
    {
        if (Math.Abs(value - row.Progress) < 0.05) return;
        EditTask(row, "Change progress", t => TaskEditor.SetProgress(t, value), coalesce ? $"progress:{row.Id}" : null);
    }

    internal void EditProgressText(TaskRowViewModel row, string text)
    {
        var s = (text ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (s.Length == 0 || s == row.ProgressText.TrimEnd('%')) return;
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) &&
            !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
        {
            Reject(row, "Progress must be a number between 0 and 100.");
            return;
        }
        if (v is < 0 or > 100)
        {
            Reject(row, "Progress must be between 0% and 100%.");
            return;
        }
        EditProgress(row, v, coalesce: false);
    }

    internal void EditStatus(TaskRowViewModel row, WorkStatus status)
    {
        if (row.ProgressIsAutomatic)
        {
            Reject(row, "A section's status comes from its subtasks.");
            return;
        }
        EditTask(row, "Change status", t => TaskEditor.SetStatus(t, status));
    }

    internal void EditPredecessorsText(TaskRowViewModel row, string text)
    {
        if (!PredecessorText.TryParse(text, Analysis.WbsToId, out var entries, out var error))
        {
            Reject(row, error ?? "Those predecessors couldn't be read.");
            return;
        }
        EditTask(row, "Change predecessors", (t, _, s) =>
        {
            s.Dependencies.RemoveAll(d => d.SuccessorId == t.Id);
            foreach (var e in entries)
            {
                var reason = DependencyRules.ValidateNewLink(s, e.PredecessorId, t.Id);
                if (reason is not null) throw new ScheduleEditException(reason);
                s.Dependencies.Add(new Dependency { PredecessorId = e.PredecessorId, SuccessorId = t.Id, Type = e.Type, Lag = e.Lag });
            }
        });
    }

    internal void ChangeKind(TaskRowViewModel row, TaskKind kind)
    {
        EditTask(row, $"Change to {kind.ToDisplay().ToLowerInvariant()}", (t, p, s) =>
            TaskEditor.ChangeKind(t, kind, p.Calendar, Main.Settings.DefaultTaskDuration, OutlineOperations.HasChildren(s.Tasks, s.IndexOf(t.Id))));
    }

    internal void SetCollapsed(Guid id, bool collapsed)
    {
        Doc.ApplyViewChange(p =>
        {
            var t = p.FindSheet(SheetId)?.Find(id);
            if (t is not null) t.IsCollapsed = collapsed;
        });
    }

    internal void SetColor(IEnumerable<Guid> ids, RgbColor? color)
    {
        var list = ids.ToList();
        if (list.Count == 0) return;
        Execute(color is null ? "Use automatic colour" : "Change colour", (_, s) =>
        {
            foreach (var id in list)
                if (s.Find(id) is { } t) t.Color = color;
        });
    }

    // ------------------------------------------------------------------ insertion

    private int PrimaryIndex => _primary is { } id ? Sheet.IndexOf(id) : -1;

    /// <summary>Start date for a new row placed after <paramref name="reference"/>.</summary>
    private DateOnly NextStart(TaskItem? reference)
    {
        if (reference is null) return Calendar.SnapStart(Project.StartDate is { } ps && ps > Today.AddYears(-50) ? ps : Today);
        if (reference.IsMilestone) return Calendar.SnapStart(reference.Start);
        return Calendar.SnapStart(Calendar.Shift(reference.Finish, 1));
    }

    private TaskItem? LastScheduledIn(Sheet sheet, int from, int to)
    {
        TaskItem? last = null;
        for (var i = from; i < to; i++)
        {
            var t = sheet.Tasks[i];
            if (t.IsSection) continue;
            if (last is null || t.Finish >= last.Finish) last = t;
        }
        return last;
    }

    private Guid InsertRow(TaskKind kind, string name, bool asChildOfSelectedSection, bool topLevel, int? duration = null)
    {
        var newId = Guid.NewGuid();
        duration = Math.Max(1, duration ?? Main.Settings.DefaultTaskDuration);
        var ok = Execute($"Add {kind.ToDisplay().ToLowerInvariant()}", (p, s) =>
        {
            var cal = p.Calendar;
            var item = new TaskItem { Id = newId, Name = name, Kind = kind };
            var i = _primary is { } pid ? s.IndexOf(pid) : -1;
            TaskItem? reference;
            if (topLevel)
            {
                // New section after the top-level block containing the selection.
                var root = i;
                while (root >= 0 && s.Tasks[root].Level > 0) root = OutlineOperations.ParentIndex(s.Tasks, root);
                var at = root >= 0 ? OutlineOperations.BlockEnd(s.Tasks, root) : s.Tasks.Count;
                reference = LastScheduledIn(s, 0, at);
                item.Level = 0;
                SetDefaultDates(item, NextStart(reference), duration.Value, cal);
                OutlineOperations.InsertAt(s, at, item);
                return;
            }
            if (i >= 0 && asChildOfSelectedSection && s.Tasks[i].IsSection)
            {
                var end = OutlineOperations.BlockEnd(s.Tasks, i);
                reference = LastScheduledIn(s, i + 1, end) ?? (s.Tasks[i].ManualDates ? s.Tasks[i] : null);
                var start = reference is null ? NextStart(LastScheduledIn(s, 0, i)) : NextStart(reference);
                if (reference is not null && reference == s.Tasks[i]) start = cal.SnapStart(s.Tasks[i].Start);
                SetDefaultDates(item, start, duration.Value, cal);
                s.Tasks[i].IsCollapsed = false;
                OutlineOperations.AddChild(s, s.Tasks[i].Id, item);
                return;
            }
            if (i >= 0)
            {
                reference = s.Tasks[i].IsSection ? LastScheduledIn(s, i, OutlineOperations.BlockEnd(s.Tasks, i)) : s.Tasks[i];
                SetDefaultDates(item, NextStart(reference), duration.Value, cal);
                OutlineOperations.InsertAfter(s, s.Tasks[i].Id, item);
                return;
            }
            // Nothing selected: append to the last top-level section if there is one, otherwise at the end.
            reference = LastScheduledIn(s, 0, s.Tasks.Count);
            SetDefaultDates(item, NextStart(reference), duration.Value, cal);
            var lastTop = s.Tasks.FindLastIndex(t => t.Level == 0);
            if (kind != TaskKind.Section && lastTop >= 0 && s.Tasks[lastTop].IsSection)
                OutlineOperations.AddChild(s, s.Tasks[lastTop].Id, item);
            else
            {
                item.Level = 0;
                s.Tasks.Add(item);
            }
        });
        return ok ? newId : Guid.Empty;
    }

    private static void SetDefaultDates(TaskItem item, DateOnly start, int duration, WorkCalendar cal)
    {
        item.Start = start;
        item.Finish = item.Kind == TaskKind.Milestone ? start : cal.FinishFromDuration(start, duration);
    }

    private void AfterInsert(Guid id, bool edit = true)
    {
        if (id == Guid.Empty) return;
        Select(id);
        ScrollIntoViewRequested?.Invoke(this, new RowRequest(id, "name"));
        if (edit) EditRequested?.Invoke(this, new RowRequest(id, "name"));
    }

    [RelayCommand]
    public void AddTask() => AfterInsert(InsertRow(TaskKind.Task, "New task", asChildOfSelectedSection: true, topLevel: false));

    [RelayCommand]
    public void AddSection() => AfterInsert(InsertRow(TaskKind.Section, "New section", false, topLevel: true));

    [RelayCommand]
    public void AddSubsection() => AfterInsert(InsertRow(TaskKind.Section, "New subsection", asChildOfSelectedSection: true, topLevel: false));

    [RelayCommand]
    public void AddMilestone() => AfterInsert(InsertRow(TaskKind.Milestone, "New milestone", asChildOfSelectedSection: true, topLevel: false));

    private static readonly Regex QuickAddRegex = new(@"^(?<name>.*?)(?:\s*[,;]\s*(?<dur>\d+(?:[.,]\d+)?\s*(?:d|days?|w|wks?|weeks?)?))?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Adds a task from the quick-add box. "Name" uses the default duration;
    /// "Name, 3d" or "Name; 2w" sets the duration. Milestones: "Name, 0".
    /// </summary>
    [RelayCommand]
    public void QuickAdd(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var m = QuickAddRegex.Match(text.Trim());
        var name = m.Success ? m.Groups["name"].Value.Trim() : text.Trim();
        if (name.Length == 0) return;
        int? duration = null;
        if (m.Success && m.Groups["dur"].Success)
        {
            var perWeek = Calendar.UsesWorkingDays ? Calendar.WorkingDaysPerWeek : 7;
            if (DurationParser.TryParse(m.Groups["dur"].Value, perWeek, out var d)) duration = d;
        }
        var kind = duration == 0 ? TaskKind.Milestone : TaskKind.Task;
        // One edit (and one undo step), with the typed duration applied as the row is created.
        var id = InsertRow(kind, name, asChildOfSelectedSection: true, topLevel: false, duration: duration is > 0 ? duration : null);
        if (id == Guid.Empty) return;
        // Keep adding at the same level: the new task becomes the insertion point.
        Select(id);
        ScrollIntoViewRequested?.Invoke(this, new RowRequest(id, "name"));
    }

    // ------------------------------------------------------------------ structure

    private bool CanEditSelection() => _selection.Count > 0;

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Indent()
    {
        var ids = SelectedInOutlineOrder();
        var changed = false;
        Execute("Indent", (_, s) => changed = OutlineOperations.Indent(s, ids));
        if (!changed) Main.Notify("These rows can't be indented further — there's no row above them at the same level, or it is a milestone.", MessageKind.Info);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Outdent()
    {
        var ids = SelectedInOutlineOrder();
        Execute("Outdent", (_, s) => OutlineOperations.Outdent(s, ids));
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void MoveUp()
    {
        var ids = SelectedInOutlineOrder();
        Execute("Move up", (_, s) => OutlineOperations.MoveUp(s, ids));
        ScrollToPrimary();
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void MoveDown()
    {
        var ids = SelectedInOutlineOrder();
        Execute("Move down", (_, s) => OutlineOperations.MoveDown(s, ids));
        ScrollToPrimary();
    }

    private void ScrollToPrimary()
    {
        if (_primary is { } p) ScrollIntoViewRequested?.Invoke(this, new RowRequest(p, "name"));
    }

    /// <summary>Drag-and-drop in the table.</summary>
    public bool CanMoveRows(IEnumerable<Guid> ids, Guid targetId, DropPosition position) =>
        _visibleIds is null && OutlineOperations.CanMove(Sheet, ids, targetId, position);

    public void MoveRows(IEnumerable<Guid> ids, Guid targetId, DropPosition position)
    {
        if (_visibleIds is not null)
        {
            Main.Notify("Clear the search or filter before reordering rows.", MessageKind.Info);
            return;
        }
        var list = ids.ToList();
        if (Execute("Move rows", (_, s) =>
            {
                if (!OutlineOperations.Move(s, list, targetId, position))
                    throw new ScheduleEditException("Rows can't be moved into themselves or under a milestone.");
            }))
            SelectMany(list);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Delete()
    {
        var sheet = Sheet;
        var roots = OutlineOperations.SelectionRoots(sheet.Tasks, _selection);
        if (roots.Count == 0) return;
        var total = roots.Sum(r => OutlineOperations.BlockEnd(sheet.Tasks, r) - r);
        if (roots.Count > 1 || total > 1)
        {
            var what = roots.Count == 1 ? $"“{sheet.Tasks[roots[0]].Name}”" : $"{roots.Count} rows";
            var extra = total > roots.Count ? $" and {total - roots.Count} subtask{(total - roots.Count == 1 ? "" : "s")}" : string.Empty;
            if (!Services.Dialogs.Confirm("Delete rows", $"Delete {what}{extra}? You can undo this with Ctrl+Z.", "Delete", destructive: true)) return;
        }
        var name = sheet.Tasks[roots[0]].Name;
        var ids = _selection.ToList();
        if (Execute("Delete", (_, s) => OutlineOperations.Delete(s, ids)))
        {
            _selection.Clear();
            _primary = null;
            OnSelectionChanged(raiseForView: true);
            if (total == 1) Main.Notify($"Deleted “{name}”.", MessageKind.Info, "Undo", () => Main.UndoCommand.Execute(null));
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Duplicate()
    {
        var ids = _selection.ToList();
        List<Guid> created = [];
        if (Execute("Duplicate", (_, s) => created = OutlineOperations.Duplicate(s, ids)))
            SelectMany(created);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Copy()
    {
        var data = OutlineOperations.Copy(Sheet, _selection);
        if (data.Tasks.Count == 0) return;
        Main.TaskClipboard = data;
        // Also offer a plain-text version for spreadsheets and documents.
        var sb = new StringBuilder();
        sb.Append("#\tTask\tStart\tFinish\tDuration\tProgress\tAssigned to\r\n");
        foreach (var t in data.Tasks)
        {
            var a = Analysis.Get(t.Id);
            sb.Append(a?.Wbs).Append('\t').Append(new string(' ', t.Level * 2)).Append(t.Name).Append('\t')
              .Append(DateFormats.Format(t.Start, Sheet.Chart.DateFormat)).Append('\t')
              .Append(DateFormats.Format(t.Finish, Sheet.Chart.DateFormat)).Append('\t')
              .Append(a?.Duration ?? 0).Append('\t').Append(Math.Round(t.Progress)).Append("%\t").Append(t.AssignedTo).Append("\r\n");
        }
        try
        {
            Services.Clipboard.SetText(sb.ToString());
        }
        catch (Exception ex)
        {
            // The system clipboard can be locked by other apps; the internal clipboard still works.
            Services.Diagnostics.Error("Copying to the system clipboard failed", ex);
        }
        Main.Notify(data.Tasks.Count == 1 ? "Copied 1 row." : $"Copied {data.Tasks.Count} rows.", MessageKind.Info);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    public void Cut()
    {
        var data = OutlineOperations.Copy(Sheet, _selection);
        if (data.Tasks.Count == 0) return;
        Main.TaskClipboard = data;
        var ids = _selection.ToList();
        if (Execute("Cut", (_, s) => OutlineOperations.Delete(s, ids)))
        {
            _selection.Clear();
            _primary = null;
            OnSelectionChanged(raiseForView: true);
        }
    }

    private bool CanPaste() => Main.TaskClipboard is { Tasks.Count: > 0 };

    [RelayCommand(CanExecute = nameof(CanPaste))]
    public void Paste()
    {
        if (Main.TaskClipboard is not { } data) return;
        var after = _primary;
        List<Guid> ids = [];
        if (Execute("Paste", (_, s) => ids = OutlineOperations.Paste(s, data, after)))
        {
            var sheet = Sheet;
            var roots = OutlineOperations.SelectionRoots(sheet.Tasks, ids).Select(i => sheet.Tasks[i].Id);
            SelectMany(roots);
            if (_primary is { } p) ScrollIntoViewRequested?.Invoke(this, new RowRequest(p, "name"));
        }
    }

    [RelayCommand]
    public void ToggleExpand(TaskRowViewModel? row)
    {
        if (row is { HasChildren: true }) row.IsExpanded = !row.IsExpanded;
    }

    [RelayCommand]
    public void ExpandAll() => Doc.ApplyViewChange(p =>
    {
        foreach (var t in p.FindSheet(SheetId)!.Tasks) t.IsCollapsed = false;
    });

    [RelayCommand]
    public void CollapseAll() => Doc.ApplyViewChange(p =>
    {
        foreach (var t in p.FindSheet(SheetId)!.Tasks) t.IsCollapsed = t.IsSection;
    });

    [RelayCommand]
    public void SortBy(string? key)
    {
        var sortKey = Enum.TryParse<TaskSortKey>(key, true, out var k) ? k : TaskSortKey.StartDate;
        var sections = _selection.Where(id => Sheet.Find(id) is { IsSection: true }).ToList();
        Execute($"Sort by {SortLabel(sortKey)}", (_, s) => OutlineOperations.SortChildren(s, sections, sortKey));
        Main.Notify(sections.Count > 0 ? $"Sorted the selected section{(sections.Count == 1 ? "" : "s")} by {SortLabel(sortKey)}." : $"Sorted the sheet by {SortLabel(sortKey)}.", MessageKind.Info);
    }

    private static string SortLabel(TaskSortKey key) => key switch
    {
        TaskSortKey.FinishDate => "finish date",
        TaskSortKey.Name => "name",
        TaskSortKey.Priority => "priority",
        TaskSortKey.Duration => "duration",
        _ => "start date",
    };

    // ------------------------------------------------------------------ dependencies

    private bool CanLink() => _selection.Count >= 2;

    /// <summary>Links the selected rows in outline order with finish-to-start dependencies.</summary>
    [RelayCommand(CanExecute = nameof(CanLink))]
    public void LinkTasks()
    {
        var ids = SelectedInOutlineOrder();
        var created = 0;
        string? firstProblem = null;
        Execute("Link tasks", (_, s) =>
        {
            for (var i = 0; i + 1 < ids.Count; i++)
            {
                var reason = DependencyRules.ValidateNewLink(s, ids[i], ids[i + 1]);
                if (reason is not null)
                {
                    firstProblem ??= reason;
                    continue;
                }
                s.Dependencies.Add(new Dependency { PredecessorId = ids[i], SuccessorId = ids[i + 1] });
                created++;
            }
            if (created == 0) throw new ScheduleEditException(firstProblem ?? "These tasks can't be linked.");
        });
        if (created > 0 && firstProblem is not null) Main.Notify($"Some rows weren't linked: {firstProblem}", MessageKind.Warning);
    }

    private bool CanUnlink() => _selection.Count > 0 && Sheet.Dependencies.Any(d => _selection.Contains(d.PredecessorId) || _selection.Contains(d.SuccessorId));

    [RelayCommand(CanExecute = nameof(CanUnlink))]
    public void UnlinkTasks()
    {
        var ids = _selection.ToHashSet();
        var removed = 0;
        Execute("Remove links", (_, s) =>
        {
            removed = ids.Count == 1
                ? s.Dependencies.RemoveAll(d => ids.Contains(d.PredecessorId) || ids.Contains(d.SuccessorId))
                : s.Dependencies.RemoveAll(d => ids.Contains(d.PredecessorId) && ids.Contains(d.SuccessorId));
        });
        Main.Notify(removed == 0 ? "There were no links between the selected rows." : $"Removed {removed} link{(removed == 1 ? "" : "s")}.", MessageKind.Info);
    }

    /// <summary>Creates a dependency (drag from a bar's connector to another bar).</summary>
    public bool CreateLink(Guid predecessor, Guid successor, DependencyType type = DependencyType.FinishToStart)
    {
        var reason = DependencyRules.ValidateNewLink(Sheet, predecessor, successor);
        if (reason is not null)
        {
            Main.Notify(reason, MessageKind.Warning);
            return false;
        }
        var ok = Execute("Link tasks", (_, s) => s.Dependencies.Add(new Dependency { PredecessorId = predecessor, SuccessorId = successor, Type = type }));
        if (ok) Select(successor);
        return ok;
    }

    public string? ValidateLink(Guid predecessor, Guid successor) => DependencyRules.ValidateNewLink(Sheet, predecessor, successor);

    // ------------------------------------------------------------------ chart interactions

    /// <summary>Moves a bar (and the rest of the selection) by a number of calendar days.</summary>
    public void MoveBars(Guid draggedId, int dayOffset)
    {
        if (dayOffset == 0) return;
        var ids = _selection.Contains(draggedId) && _selection.Count > 1 ? _selection.ToList() : [draggedId];
        Execute(ids.Count == 1 ? "Move task" : "Move tasks", (p, s) =>
        {
            var roots = OutlineOperations.SelectionRoots(s.Tasks, ids).Select(i => s.Tasks[i]).ToList();
            foreach (var t in roots) ScheduleEngine.MoveTo(s, t, t.Start.AddDays(dayOffset), p.Calendar);
        });
    }

    /// <summary>Sets both dates of a task (bar edge resize).</summary>
    public void ResizeBar(Guid id, DateOnly start, DateOnly finish)
    {
        if (finish < start) (start, finish) = (finish, start);
        Execute("Resize task", (_, s) =>
        {
            var t = s.Find(id) ?? throw new InvalidOperationException("That row no longer exists.");
            TaskEditor.SetDates(t, start, finish);
        });
    }

    public void RenameFromChart(Guid id, string name)
    {
        if (RowById(id) is { } row) EditName(row, name);
    }

    /// <summary>Opens the properties panel for a row (single click on a bar).</summary>
    public void ShowProperties(Guid id)
    {
        Select(id);
        Main.ShowInspector(InspectorTab.Task);
    }

    /// <summary>Starts inline renaming in the table (double click, F2).</summary>
    [RelayCommand]
    public void Rename()
    {
        if (_primary is { } p)
        {
            ScrollIntoViewRequested?.Invoke(this, new RowRequest(p, "name"));
            EditRequested?.Invoke(this, new RowRequest(p, "name"));
        }
    }

    public void RequestEdit(Guid id, string column) => EditRequested?.Invoke(this, new RowRequest(id, column));

    // ------------------------------------------------------------------ zoom & scrolling

    /// <summary>Viewport width of the chart in pixels, reported by the view (used for "fit").</summary>
    public double ChartViewportWidth { get; set; } = 900;

    public double PixelsPerDay
    {
        get => Sheet.Chart.PixelsPerDay;
        set
        {
            if (!double.IsFinite(value)) return;
            var v = Math.Clamp(value, ChartSettings.MinPixelsPerDay, ChartSettings.MaxPixelsPerDay);
            if (Math.Abs(v - Sheet.Chart.PixelsPerDay) < 1e-9) return;
            Doc.ApplyViewChange(p => p.FindSheet(SheetId)!.Chart.PixelsPerDay = v, layoutOnly: true);
        }
    }

    public string ZoomName => ZoomPresets.Nearest(PixelsPerDay);

    /// <summary>Remembers a column width changed by the user (view state).</summary>
    public void SetColumnWidth(string key, double width)
    {
        if (!double.IsFinite(width) || width < 20) return;
        var current = Sheet.Chart.Column(key).Width;
        if (Math.Abs(current - width) < 0.5) return;
        Doc.ApplyViewChange(p => p.FindSheet(SheetId)!.Chart.Column(key).Width = Math.Round(width), layoutOnly: true);
    }

    /// <summary>Remembers the width of the task table pane (view state).</summary>
    public void SetTableWidth(double width)
    {
        if (!double.IsFinite(width) || width < 100) return;
        Doc.ApplyViewChange(p => p.FindSheet(SheetId)!.Chart.TableWidth = Math.Round(width), layoutOnly: true);
    }

    public double TableWidth => Sheet.Chart.TableWidth;

    [RelayCommand]
    public void ZoomIn() => PixelsPerDay = ZoomPresets.Step(PixelsPerDay, +1);

    [RelayCommand]
    public void ZoomOut() => PixelsPerDay = ZoomPresets.Step(PixelsPerDay, -1);

    [RelayCommand]
    public void ZoomTo(string? preset)
    {
        var match = ZoomPresets.All.FirstOrDefault(z => string.Equals(z.Name, preset, StringComparison.OrdinalIgnoreCase));
        if (match.Name is not null) PixelsPerDay = match.PixelsPerDay;
    }

    [RelayCommand]
    public void FitToProject()
    {
        var span = Chart.DateSpan();
        if (span is null)
        {
            GoToToday();
            return;
        }
        var days = span.Value.Finish.DayNumber - span.Value.Start.DayNumber + 1;
        var margin = Math.Max(2, (int)Math.Ceiling(days * 0.06));
        PixelsPerDay = ZoomPresets.Fit(days + margin * 2 + 6, Math.Max(200, ChartViewportWidth - 160));
        ScrollToDateRequested?.Invoke(this, new DateScrollRequest(span.Value.Start.AddDays(-margin), false));
    }

    [RelayCommand]
    public void GoToToday() => ScrollToDateRequested?.Invoke(this, new DateScrollRequest(Today, true));

    public void ScrollToTask(Guid id)
    {
        var t = Sheet.Find(id);
        if (t is null) return;
        ScrollIntoViewRequested?.Invoke(this, new RowRequest(id, "name"));
        ScrollToDateRequested?.Invoke(this, new DateScrollRequest(t.Start, true));
    }

    [RelayCommand]
    public void SelectIssue(IssueItem? issue)
    {
        if (issue is null) return;
        if (_visibleIds is not null && !_visibleIds.Contains(issue.TaskId)) ClearFilter();
        // Make sure the row is visible (expand its ancestors).
        var sheet = Sheet;
        var i = sheet.IndexOf(issue.TaskId);
        if (i < 0) return;
        var collapsedAncestors = OutlineOperations.AncestorIndices(sheet.Tasks, i).Where(a => sheet.Tasks[a].IsCollapsed).Select(a => sheet.Tasks[a].Id).ToList();
        if (collapsedAncestors.Count > 0)
            Doc.ApplyViewChange(p =>
            {
                foreach (var id in collapsedAncestors) p.FindSheet(SheetId)!.Find(id)!.IsCollapsed = false;
            });
        Select(issue.TaskId);
        ScrollToTask(issue.TaskId);
        Main.ShowInspector(InspectorTab.Task);
    }

    // ------------------------------------------------------------------ baseline

    [RelayCommand]
    public void SetBaseline()
    {
        var sheet = Sheet;
        var scope = _selection.Count > 1 ? _selection.ToHashSet() : null;
        var targets = sheet.Tasks.Where(t => scope is null || scope.Contains(t.Id)).ToList();
        if (targets.Any(t => t.HasBaseline) &&
            !Services.Dialogs.Confirm("Set baseline", scope is null
                ? "Replace the existing baseline with the current dates for every row on this sheet?"
                : $"Replace the baseline of the {scope.Count} selected rows with their current dates?", "Set baseline"))
            return;
        Execute("Set baseline", (_, s) =>
        {
            foreach (var t in s.Tasks.Where(t => scope is null || scope.Contains(t.Id)))
            {
                t.BaselineStart = t.Start;
                t.BaselineFinish = t.Finish;
            }
            s.Chart.ShowBaseline = true;
        });
        Main.Notify("Baseline saved. Planned dates now appear under each bar.", MessageKind.Info);
    }

    [RelayCommand]
    public void ClearBaseline()
    {
        if (!Sheet.Tasks.Any(t => t.HasBaseline)) return;
        if (!Services.Dialogs.Confirm("Clear baseline", "Remove the saved baseline from every row on this sheet?", "Clear", destructive: true)) return;
        Execute("Clear baseline", (_, s) =>
        {
            foreach (var t in s.Tasks)
            {
                t.BaselineStart = null;
                t.BaselineFinish = null;
            }
            s.Chart.ShowBaseline = false;
        });
    }

    // ------------------------------------------------------------------ search & filter

    public TaskFilter Filter { get; private set; } = TaskFilter.None;
    public bool IsFiltered => Filter.IsActive;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _filterOverdue;

    [ObservableProperty]
    private bool _filterCritical;

    [ObservableProperty]
    private bool _filterMilestones;

    [ObservableProperty]
    private bool _filterIssues;

    [ObservableProperty]
    private WorkStatus? _filterStatus;

    [ObservableProperty]
    private string _filterResource = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnFilterOverdueChanged(bool value) => ApplyFilter();
    partial void OnFilterCriticalChanged(bool value) => ApplyFilter();
    partial void OnFilterMilestonesChanged(bool value) => ApplyFilter();
    partial void OnFilterIssuesChanged(bool value) => ApplyFilter();
    partial void OnFilterStatusChanged(WorkStatus? value) => ApplyFilter();
    partial void OnFilterResourceChanged(string value) => ApplyFilter();

    public IReadOnlyList<Choice<WorkStatus?>> StatusFilterChoices { get; } =
        Choices.Statuses.Select(s => new Choice<WorkStatus?>(s.Value, s.Label)).Prepend(new Choice<WorkStatus?>(null, "Any status")).ToList();

    private void ApplyFilter()
    {
        Filter = new TaskFilter
        {
            Text = SearchText,
            OnlyOverdue = FilterOverdue,
            OnlyCritical = FilterCritical,
            OnlyMilestones = FilterMilestones,
            OnlyWithIssues = FilterIssues,
            Statuses = FilterStatus is { } st ? new HashSet<WorkStatus> { st } : new HashSet<WorkStatus>(),
            Resource = FilterResource,
        };
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(HasAdvancedFilter));
        Refresh();
    }

    public bool HasAdvancedFilter => FilterOverdue || FilterCritical || FilterMilestones || FilterIssues || FilterStatus is not null || FilterResource.Length > 0;

    [RelayCommand]
    public void ClearFilter()
    {
        _searchText = string.Empty;
        _filterOverdue = _filterCritical = _filterMilestones = _filterIssues = false;
        _filterStatus = null;
        _filterResource = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(FilterOverdue));
        OnPropertyChanged(nameof(FilterCritical));
        OnPropertyChanged(nameof(FilterMilestones));
        OnPropertyChanged(nameof(FilterIssues));
        OnPropertyChanged(nameof(FilterStatus));
        OnPropertyChanged(nameof(FilterResource));
        ApplyFilter();
    }

    // ------------------------------------------------------------------ commands state

    private void NotifyCommands()
    {
        IndentCommand.NotifyCanExecuteChanged();
        OutdentCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        LinkTasksCommand.NotifyCanExecuteChanged();
        UnlinkTasksCommand.NotifyCanExecuteChanged();
    }

    internal void NotifyClipboardChanged() => PasteCommand.NotifyCanExecuteChanged();

    public void Dispose()
    {
        ChartChanged = null;
        SelectionChanged = null;
        ScrollIntoViewRequested = null;
        EditRequested = null;
        ScrollToDateRequested = null;
    }
}
