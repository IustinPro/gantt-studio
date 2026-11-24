using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GanttStudio.App.Controls;
using GanttStudio.Core.Model;
using GanttStudio.ViewModels.Editor;

namespace GanttStudio.App.Views;

/// <summary>
/// The editor: task table on the left, timeline on the right, kept in sync. The view-model
/// is the source of truth; this class only translates between it and the WPF controls.
/// </summary>
public partial class SheetEditorView : UserControl
{
    private SheetViewModel? _vm;
    private ScrollViewer? _gridScroll;
    private bool _syncingScroll;
    private bool _syncingSelection;
    private bool _syncingHScroll;
    private string _columnSignature = string.Empty;
    private bool _isEditing;
    private readonly DispatcherTimer _columnWidthTimer;

    // row drag & drop
    private TaskRowViewModel? _dragCandidate;
    private Point _dragStart;
    private bool _rowDragging;
    private DropIndicatorAdorner? _dropAdorner;
    private (Guid Target, DropPosition Position, bool Valid)? _dropTarget;

    public SheetEditorView()
    {
        InitializeComponent();
        _columnWidthTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _columnWidthTimer.Tick += (_, _) =>
        {
            _columnWidthTimer.Stop();
            PersistColumnWidths();
        };

        DataContextChanged += (_, e) => Attach(e.NewValue as SheetViewModel);
        Loaded += OnLoaded;

        TaskGrid.SelectionChanged += OnGridSelectionChanged;
        TaskGrid.BeginningEdit += OnBeginningEdit;
        TaskGrid.PreparingCellForEdit += OnPreparingCellForEdit;
        TaskGrid.CellEditEnding += OnCellEditEnding;
        TaskGrid.AddHandler(DateBox.DatePickedEvent, new RoutedEventHandler((_, _) => TaskGrid.CommitEdit(DataGridEditingUnit.Row, true)));
        TaskGrid.PreviewMouseLeftButtonDown += OnGridPreviewMouseDown;
        TaskGrid.PreviewMouseMove += OnGridPreviewMouseMove;
        TaskGrid.PreviewMouseLeftButtonUp += OnGridPreviewMouseUp;
        TaskGrid.LostMouseCapture += (_, _) => EndRowDrag(commit: false);

        VScroll.ValueChanged += (_, e) => SetVerticalOffset(e.NewValue);
        HScroll.ValueChanged += (_, e) =>
        {
            if (_syncingHScroll) return;
            Chart.ViewStartDay = e.NewValue;
        };
        Chart.ViewChanged += (_, _) => UpdateHorizontalScrollBar();
        Chart.VerticalWheel += (_, delta) => VScroll.Value = Math.Clamp(VScroll.Value + delta, 0, VScroll.Maximum);
        Chart.SizeChanged += (_, _) => UpdateVerticalScrollBar();
        EditorGrid.SizeChanged += (_, _) => ApplyTableWidth();
    }

    /// <summary>
    /// Commits a cell edit in progress when the user clicks anywhere outside the task table
    /// (toolbar, chart, properties panel…). The DataGrid would otherwise keep the half-finished
    /// edit open. Clicks inside the table, or in its pop-ups (calendar, drop-downs), are ignored.
    /// </summary>
    public void CommitPendingEditIfOutside(DependencyObject? clicked)
    {
        if (!_isEditing || clicked is null || IsInside(clicked, TaskGrid)) return;
        TaskGrid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private static bool IsInside(DependencyObject d, DependencyObject ancestor)
    {
        var current = d;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor)) return true;
            var parent = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : null;
            // Pop-up content (calendar, drop-down lists) has no visual parent: continue through the logical tree.
            current = parent ?? LogicalTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.TemplatedParent;
        }
        return false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_gridScroll is null)
        {
            TaskGrid.ApplyTemplate();
            _gridScroll = TaskGrid.Template?.FindName("DG_ScrollViewer", TaskGrid) as ScrollViewer;
            if (_gridScroll is not null) _gridScroll.ScrollChanged += OnGridScrollChanged;
        }
        UpdateVerticalScrollBar();
        UpdateHorizontalScrollBar();
    }

    // ------------------------------------------------------------------ view-model wiring

    private void Attach(SheetViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.ChartChanged -= OnChartChanged;
            _vm.SelectionChanged -= OnVmSelectionChanged;
            _vm.ScrollIntoViewRequested -= OnScrollIntoView;
            _vm.EditRequested -= OnEditRequested;
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.Shell.PropertyChanged -= OnShellPropertyChanged;
        }
        _vm = vm;
        _columnSignature = string.Empty;
        if (_vm is null) return;
        _vm.ChartChanged += OnChartChanged;
        _vm.SelectionChanged += OnVmSelectionChanged;
        _vm.ScrollIntoViewRequested += OnScrollIntoView;
        _vm.EditRequested += OnEditRequested;
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.Shell.PropertyChanged += OnShellPropertyChanged;
        RebuildColumnsIfNeeded();
        ApplyTableWidth();
        Dispatcher.BeginInvoke(() =>
        {
            SyncSelectionToGrid();
            SetVerticalOffset(_vm?.ScrollY ?? 0);
            UpdateVerticalScrollBar();
        }, DispatcherPriority.Loaded);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SheetViewModel.HeaderHeight))
        {
            VScroll.Margin = new Thickness(0, _vm?.HeaderHeight ?? 50, 0, 12);
            VScrollHeader.Height = _vm?.HeaderHeight ?? 50;
        }
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModels.Shell.MainViewModel.IsPresentationMode) or nameof(ViewModels.Shell.MainViewModel.IsFullScreen))
        {
            _columnSignature = string.Empty;
            RebuildColumnsIfNeeded();
            ApplyTableWidth();
            var presenting = _vm?.Shell.IsPresentationMode == true || _vm?.Shell.IsFullScreen == true;
            QuickAddBar.Visibility = presenting ? Visibility.Collapsed : Visibility.Visible;
            EditTools.Visibility = presenting ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnChartChanged(object? sender, EventArgs e)
    {
        RebuildColumnsIfNeeded();
        UpdateVerticalScrollBar();
        VScroll.Margin = new Thickness(0, _vm?.HeaderHeight ?? 50, 0, 12);
        VScrollHeader.Height = _vm?.HeaderHeight ?? 50;
    }

    // ------------------------------------------------------------------ columns

    private bool IsPresenting => _vm?.Shell.IsPresentationMode == true || _vm?.Shell.IsFullScreen == true;

    private void RebuildColumnsIfNeeded()
    {
        if (_vm is null) return;
        var settings = _vm.Sheet.Chart;
        var visible = settings.Columns
            .Where(c => c.Visible || c.Key == ColumnKeys.Name)
            .Where(c => c.Key != ColumnKeys.Wbs || settings.ShowNumbering)
            .Where(c => !IsPresenting || c.Key is ColumnKeys.Wbs or ColumnKeys.Name or ColumnKeys.Start or ColumnKeys.Finish)
            .ToList();
        var signature = string.Join("|", visible.Select(c => $"{c.Key}:{Math.Round(c.Width)}")) + $"|{IsPresenting}";
        if (signature == _columnSignature) return;
        _columnSignature = signature;

        if (TaskGrid.IsKeyboardFocusWithin && _isEditing) TaskGrid.CancelEdit();
        foreach (var col in TaskGrid.Columns) DependencyPropertyDescriptor.FromProperty(DataGridColumn.ActualWidthProperty, typeof(DataGridColumn)).RemoveValueChanged(col, OnColumnWidthChanged);
        TaskGrid.Columns.Clear();
        foreach (var c in visible)
        {
            var cell = TryFindResource(c.Key + "Cell") as DataTemplate;
            var edit = TryFindResource(c.Key + "Edit") as DataTemplate;
            if (cell is null) continue;
            var column = new TemplateEditColumn
            {
                Key = c.Key,
                Header = ColumnKeys.Title(c.Key),
                CellTemplate = cell,
                CellEditingTemplate = edit,
                IsReadOnly = edit is null || IsPresenting,
                Width = new DataGridLength(c.Width),
                MinWidth = c.Key == ColumnKeys.Name ? 120 : 32,
            };
            if (c.Key is ColumnKeys.Duration or ColumnKeys.Progress)
                column.HeaderStyle = RightAlignedHeaderStyle();
            TaskGrid.Columns.Add(column);
            DependencyPropertyDescriptor.FromProperty(DataGridColumn.ActualWidthProperty, typeof(DataGridColumn)).AddValueChanged(column, OnColumnWidthChanged);
        }
    }

    private Style RightAlignedHeaderStyle()
    {
        var style = new Style(typeof(DataGridColumnHeader), (Style)FindResource("TaskGrid.Header"));
        style.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
        return style;
    }

    private void OnColumnWidthChanged(object? sender, EventArgs e)
    {
        _columnWidthTimer.Stop();
        _columnWidthTimer.Start();
    }

    private void PersistColumnWidths()
    {
        if (_vm is null || IsPresenting) return;
        foreach (var col in TaskGrid.Columns.OfType<TemplateEditColumn>())
            _vm.SetColumnWidth(col.Key, col.ActualWidth);
    }

    private void ApplyTableWidth()
    {
        if (_vm is null) return;
        var desired = IsPresenting ? Math.Min(360, _vm.TableWidth) : _vm.TableWidth;
        // Always leave room for the timeline: on narrow windows the table gives way.
        var available = EditorGrid.ActualWidth;
        if (available > 0) desired = Math.Min(desired, Math.Max(160, (available - 17) * 0.62));
        TableColumn.Width = new GridLength(Math.Round(desired));
    }

    private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!IsPresenting) _vm?.SetTableWidth(TableColumn.ActualWidth);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        CommitPendingEditIfOutside(e.OriginalSource as DependencyObject);
    }

    // ------------------------------------------------------------------ scrolling

    private void SetVerticalOffset(double value)
    {
        if (_syncingScroll) return;
        _syncingScroll = true;
        try
        {
            Chart.ScrollY = value;
            _gridScroll?.ScrollToVerticalOffset(value);
            if (Math.Abs(VScroll.Value - value) > 0.5) VScroll.Value = value;
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private void OnGridScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0 && !_syncingScroll)
        {
            _syncingScroll = true;
            try
            {
                Chart.ScrollY = e.VerticalOffset;
                VScroll.Value = e.VerticalOffset;
            }
            finally
            {
                _syncingScroll = false;
            }
        }
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) UpdateVerticalScrollBar();
    }

    private void UpdateVerticalScrollBar()
    {
        var content = Chart.ContentHeight;
        var viewport = Chart.BodyViewportHeight;
        var max = Math.Max(0, content - viewport);
        VScroll.Maximum = max;
        VScroll.ViewportSize = Math.Max(1, viewport);
        VScroll.LargeChange = Math.Max(1, viewport * 0.9);
        VScroll.SmallChange = _vm?.RowHeight ?? 30;
        VScroll.Visibility = max > 0.5 ? Visibility.Visible : Visibility.Hidden;
        if (VScroll.Value > max) SetVerticalOffset(max);
    }

    private void UpdateHorizontalScrollBar()
    {
        if (_vm is null) return;
        _syncingHScroll = true;
        try
        {
            var (start, end) = Chart.Range;
            var viewportDays = Math.Max(1, Chart.ViewportDays);
            HScroll.Minimum = start.DayNumber;
            HScroll.Maximum = Math.Max(start.DayNumber, end.DayNumber - viewportDays);
            HScroll.ViewportSize = viewportDays;
            HScroll.LargeChange = viewportDays * 0.8;
            HScroll.SmallChange = Math.Max(1, viewportDays / 20);
            HScroll.Value = Math.Clamp(Chart.ViewStartDay, HScroll.Minimum, HScroll.Maximum);
        }
        finally
        {
            _syncingHScroll = false;
        }
    }

    // ------------------------------------------------------------------ selection

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection || _vm is null || e.OriginalSource != TaskGrid) return;
        var ids = TaskGrid.SelectedItems.OfType<TaskRowViewModel>().Select(r => r.Id).ToList();
        var primary = (TaskGrid.CurrentItem as TaskRowViewModel)?.Id ?? (TaskGrid.SelectedItem as TaskRowViewModel)?.Id;
        _vm.SetSelectionFromView(ids, primary);
    }

    private void OnVmSelectionChanged(object? sender, EventArgs e)
    {
        // The selection changed from outside the table (chart, issues list…): finish any edit first.
        if (_isEditing && !TaskGrid.IsKeyboardFocusWithin) TaskGrid.CommitEdit(DataGridEditingUnit.Row, true);
        SyncSelectionToGrid();
    }

    private void SyncSelectionToGrid()
    {
        if (_vm is null) return;
        _syncingSelection = true;
        try
        {
            TaskGrid.SelectedItems.Clear();
            foreach (var row in _vm.Rows)
                if (_vm.SelectedSet.Contains(row.Id)) TaskGrid.SelectedItems.Add(row);
            if (_vm.PrimaryRow is { } p && TaskGrid.Columns.Count > 0)
            {
                var nameCol = TaskGrid.Columns.OfType<TemplateEditColumn>().FirstOrDefault(c => c.Key == ColumnKeys.Name) ?? TaskGrid.Columns[0];
                TaskGrid.CurrentCell = new DataGridCellInfo(p, nameCol);
            }
        }
        catch (InvalidOperationException)
        {
            // selection can't change while the grid is committing an edit; it will resync on the next change
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnScrollIntoView(object? sender, RowRequest r)
    {
        if (_vm?.RowById(r.TaskId) is not { } row || !_vm.Rows.Contains(row)) return;
        TaskGrid.ScrollIntoView(row);
    }

    private void OnEditRequested(object? sender, RowRequest r)
    {
        if (_vm?.RowById(r.TaskId) is not { } row || !_vm.Rows.Contains(row)) return;
        if (_isEditing) TaskGrid.CommitEdit(DataGridEditingUnit.Row, true);
        TaskGrid.ScrollIntoView(row);
        Dispatcher.BeginInvoke(() =>
        {
            // The selection may have moved on before this ran (fast typing, scripted edits): don't edit a stale row.
            if (_vm is null || _vm.PrimaryRow?.Id != r.TaskId || !_vm.Rows.Contains(row)) return;
            var column = TaskGrid.Columns.OfType<TemplateEditColumn>().FirstOrDefault(c => c.Key == r.Column) ??
                         TaskGrid.Columns.OfType<TemplateEditColumn>().FirstOrDefault(c => c.Key == ColumnKeys.Name);
            if (column is null || column.IsReadOnly) return;
            TaskGrid.Focus();
            TaskGrid.CurrentCell = new DataGridCellInfo(row, column);
            TaskGrid.BeginEdit();
        }, DispatcherPriority.Background);
    }

    // ------------------------------------------------------------------ editing

    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (_vm is null || e.Row.Item is not TaskRowViewModel row || e.Column is not TemplateEditColumn col) return;
        string? reason = col.Key switch
        {
            ColumnKeys.Finish or ColumnKeys.Duration when row.DatesAreAutomatic =>
                "Section dates come from their subtasks. Switch on manual dates in the properties panel to change them.",
            ColumnKeys.Duration when row.IsMilestone => "Milestones have no duration.",
            ColumnKeys.Progress or ColumnKeys.Status when row.ProgressIsAutomatic =>
                "A section's progress comes from its subtasks. Switch on manual progress in the properties panel to set it.",
            ColumnKeys.Priority when row.IsSection => "Sections don't have a priority.",
            _ => null,
        };
        if (reason is not null)
        {
            e.Cancel = true;
            _vm.Shell.Notify(reason);
            return;
        }
        _isEditing = true;
    }

    private void OnPreparingCellForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        // Combo boxes commit as soon as a choice is made.
        foreach (var combo in FindDescendants<ComboBox>(e.EditingElement))
        {
            if (combo.IsEditable) continue;
            combo.DropDownClosed += (_, _) => Dispatcher.BeginInvoke(() => TaskGrid.CommitEdit(DataGridEditingUnit.Row, true), DispatcherPriority.Input);
        }
    }

    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        _isEditing = false;
        if (_vm is null) return;
        // Avoid adding or removing rows while the grid is still inside its edit transaction.
        _vm.DeferRefresh = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (_vm is not null) _vm.DeferRefresh = false;
        }, DispatcherPriority.Background);
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in FindDescendants<T>(child)) yield return d;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    // ------------------------------------------------------------------ row drag & drop

    private static bool IsDragHandle(object source)
    {
        var d = source as DependencyObject;
        while (d is not null and not DataGridCell)
        {
            if (d is FrameworkElement { Tag: "DragHandle" }) return true;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void OnGridPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        if (_vm is null || _isEditing || IsPresenting || !IsDragHandle(e.OriginalSource)) return;
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row?.Item is not TaskRowViewModel item) return;
        _dragCandidate = item;
        _dragStart = e.GetPosition(TaskGrid);
        // Keep an existing multi-selection when grabbing one of its rows.
        if (_vm.SelectedSet.Contains(item.Id) && _vm.SelectionCount > 1) e.Handled = true;
    }

    private void OnGridPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_vm is null || _dragCandidate is null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndRowDrag(commit: false);
            return;
        }
        var p = e.GetPosition(TaskGrid);
        if (!_rowDragging)
        {
            if (Math.Abs(p.Y - _dragStart.Y) < 5) return;
            if (!_vm.SelectedSet.Contains(_dragCandidate.Id)) _vm.Select(_dragCandidate.Id);
            _rowDragging = true;
            TaskGrid.CaptureMouse();
            var layer = AdornerLayer.GetAdornerLayer(TaskGrid);
            if (layer is not null)
            {
                _dropAdorner = new DropIndicatorAdorner(TaskGrid);
                layer.Add(_dropAdorner);
            }
        }

        // Auto-scroll near the edges.
        var header = _vm.HeaderHeight;
        if (p.Y < header + 16) VScroll.Value = Math.Max(0, VScroll.Value - _vm.RowHeight / 2);
        else if (p.Y > TaskGrid.ActualHeight - 28) VScroll.Value = Math.Min(VScroll.Maximum, VScroll.Value + _vm.RowHeight / 2);

        _dropTarget = null;
        if (TaskGrid.InputHitTest(p) is DependencyObject hit && FindAncestor<DataGridRow>(hit) is { Item: TaskRowViewModel target } row)
        {
            var bounds = row.TransformToAncestor(TaskGrid).TransformBounds(new Rect(row.RenderSize));
            var rel = (p.Y - bounds.Top) / Math.Max(1, bounds.Height);
            var position = target.IsSection && rel is > 0.3 and < 0.7 ? DropPosition.Inside
                : rel < 0.5 ? DropPosition.Before : DropPosition.After;
            var ids = _vm.SelectedSet.ToList();
            var valid = _vm.CanMoveRows(ids, target.Id, position);
            _dropTarget = (target.Id, position, valid);
            var indent = 24 + target.Level * 16 + (position == DropPosition.Inside ? 16 : 0);
            _dropAdorner?.Update(bounds, position, valid, indent);
        }
        else
        {
            _dropAdorner?.Update(Rect.Empty, DropPosition.After, false, 0);
        }
        e.Handled = true;
    }

    private void OnGridPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_rowDragging)
        {
            EndRowDrag(commit: true);
            e.Handled = true;
        }
        _dragCandidate = null;
    }

    private void EndRowDrag(bool commit)
    {
        if (!_rowDragging)
        {
            _dragCandidate = null;
            return;
        }
        _rowDragging = false;
        _dragCandidate = null;
        if (_dropAdorner is not null)
        {
            AdornerLayer.GetAdornerLayer(TaskGrid)?.Remove(_dropAdorner);
            _dropAdorner = null;
        }
        if (TaskGrid.IsMouseCaptured) TaskGrid.ReleaseMouseCapture();
        if (commit && _vm is not null && _dropTarget is { Valid: true } t)
            _vm.MoveRows(_vm.SelectedSet.ToList(), t.Target, t.Position);
        _dropTarget = null;
    }

    // ------------------------------------------------------------------ toolbar menus

    private void ZoomButton_Click(object sender, RoutedEventArgs e) => OpenMenu(ZoomButton);

    private void ViewButton_Click(object sender, RoutedEventArgs e) => OpenMenu(ViewButton);

    private static void OpenMenu(Button button)
    {
        if (button.ContextMenu is null) return;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.VerticalOffset = 4;
        button.ContextMenu.DataContext = button.DataContext;
        button.ContextMenu.IsOpen = true;
    }

    // ------------------------------------------------------------------ keyboard

    /// <summary>Handles editor shortcuts. Returns true when the key was used.</summary>
    public bool HandleShortcut(KeyEventArgs e)
    {
        if (_vm is null) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        var ctrl = mods == ModifierKeys.Control;
        var ctrlShift = mods == (ModifierKeys.Control | ModifierKeys.Shift);
        var altShift = mods == (ModifierKeys.Alt | ModifierKeys.Shift);

        if (key == Key.Escape && _rowDragging)
        {
            EndRowDrag(commit: false);
            return true;
        }
        if (ctrl && key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            return true;
        }

        var focused = Keyboard.FocusedElement as DependencyObject;
        var typing = focused is TextBox or PasswordBox || (focused is ComboBox { IsEditable: true }) || _isEditing;
        if (typing) return false;
        var inEditor = TaskGrid.IsKeyboardFocusWithin || Chart.IsKeyboardFocusWithin;

        if (ctrl && key == Key.Enter || mods == ModifierKeys.None && key == Key.Insert) return Run(_vm.AddTaskCommand);
        if (ctrlShift && key == Key.Enter) return Run(_vm.AddSectionCommand);
        if (ctrl && key == Key.M) return Run(_vm.AddMilestoneCommand);
        if (altShift && key == Key.Right) return Run(_vm.IndentCommand);
        if (altShift && key == Key.Left) return Run(_vm.OutdentCommand);
        if (altShift && key == Key.Up) return Run(_vm.MoveUpCommand);
        if (altShift && key == Key.Down) return Run(_vm.MoveDownCommand);
        if (ctrl && key == Key.D) return Run(_vm.DuplicateCommand);
        if (ctrl && key == Key.L) return Run(_vm.LinkTasksCommand);
        if (ctrlShift && key == Key.L) return Run(_vm.UnlinkTasksCommand);
        if (ctrl && key is Key.OemPlus or Key.Add) return Run(_vm.ZoomInCommand);
        if (ctrl && key is Key.OemMinus or Key.Subtract) return Run(_vm.ZoomOutCommand);
        if (ctrl && key is Key.D0 or Key.NumPad0) return Run(_vm.FitToProjectCommand);
        if (ctrl && key == Key.T) return Run(_vm.GoToTodayCommand);

        if (!inEditor) return false;
        if (mods == ModifierKeys.None && key == Key.Delete) return Run(_vm.DeleteCommand);
        if (ctrl && key == Key.C) return Run(_vm.CopyCommand);
        if (ctrl && key == Key.X) return Run(_vm.CutCommand);
        if (ctrl && key == Key.V) return Run(_vm.PasteCommand);
        if (ctrl && key == Key.A) return Run(_vm.SelectAllCommand);
        if (mods == ModifierKeys.None && key == Key.F2 && Chart.IsKeyboardFocusWithin) return Run(_vm.RenameCommand);
        return false;
    }

    private static bool Run(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
        return true;
    }
}
