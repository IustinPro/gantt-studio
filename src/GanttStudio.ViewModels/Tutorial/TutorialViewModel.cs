using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Tutorial;

/// <summary>
/// Runs a guided tutorial over the real application. The overlay in the window shows the
/// current step and highlights its control; this class decides which step is current, notices
/// when the user has done what a step asks (by checking the application state a few times a
/// second) and moves on. Nothing blocks the rest of the window: the user can keep working,
/// skip steps, go back, leave and restart.
/// </summary>
public sealed partial class TutorialViewModel : ObservableObject, IDisposable
{
    private readonly MainViewModel _main;
    private IUiTimer? _poll;
    private bool _doneAtEntry;
    private TutorialContext _context;

    // Action steps already completed in this run stay ticked when the user goes back to them.
    private readonly HashSet<int> _completedSteps = [];

    internal TutorialViewModel(MainViewModel main)
    {
        _main = main;
        _context = new TutorialContext(main);
        _main.ExportCompleted += (_, _) =>
        {
            if (!IsActive) return;
            _context.ExportsCompleted++;
            Evaluate();
        };
    }

    public IReadOnlyList<TutorialDefinition> All => TutorialLibrary.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(Title), nameof(StepCount))]
    private TutorialDefinition? _definition;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Step), nameof(StepLabel), nameof(IsFirst), nameof(IsLast), nameof(Progress), nameof(NextText), nameof(CanDoItForMe), nameof(IsWaiting), nameof(StepIsDone))]
    private int _stepIndex;

    /// <summary>The finished-tutorial card is showing (keep or delete the tutorial project).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(CanDeleteCreatedProject))]
    private bool _isComplete;

    /// <summary>The current action step has been done (shown as a tick until the user moves on).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaiting), nameof(CanDoItForMe))]
    private bool _stepIsDone;

    public bool IsActive => Definition is not null;
    public string Title => Definition?.Title ?? string.Empty;
    public int StepCount => Definition?.Steps.Count ?? 0;
    public TutorialStep? Step => Definition is { } d && StepIndex >= 0 && StepIndex < d.Steps.Count ? d.Steps[StepIndex] : null;
    public string StepLabel => Definition is null ? string.Empty : $"Step {StepIndex + 1} of {StepCount}";
    public bool IsFirst => StepIndex == 0;
    public bool IsLast => Definition is { } d && StepIndex == d.Steps.Count - 1;
    public double Progress => StepCount == 0 ? 0 : (StepIndex + 1) * 100.0 / StepCount;
    public string NextText => IsLast ? "Finish" : IsFirst && Step?.Placement == TutorialPlacement.Center ? "Start" : "Next";

    /// <summary>The step is waiting for the user to do something.</summary>
    public bool IsWaiting => Step is { IsAction: true } && !StepIsDone;

    public bool CanDoItForMe => Step?.DoItForMe is not null && !StepIsDone;

    /// <summary>The tutorial created a project file that still exists.</summary>
    public bool CanDeleteCreatedProject => _context.CreatedProjectPath is { } p && File.Exists(p);

    /// <summary>Raised whenever the highlighted control may have changed (step change, layout change).</summary>
    public event EventHandler? StepChanged;

    // ------------------------------------------------------------------ starting and stopping

    /// <summary>Starts (or restarts) a tutorial by id.</summary>
    public void Start(string id)
    {
        var definition = TutorialLibrary.Find(id) ?? throw new ArgumentException($"Unknown tutorial '{id}'.", nameof(id));
        Close();
        if (!PrepareProject(definition)) return;
        _context = new TutorialContext(_main);
        _completedSteps.Clear();
        IsComplete = false;
        Definition = definition;
        _poll ??= _main.Services.Timers.Create(TimeSpan.FromMilliseconds(300), Evaluate);
        _poll.Start();
        EnterStep(0);
        _main.Services.Diagnostics.Info($"Tutorial started: {definition.Id}");
    }

    [RelayCommand]
    private void StartTutorial(string? id)
    {
        if (!string.IsNullOrEmpty(id)) Start(id);
    }

    private bool PrepareProject(TutorialDefinition definition)
    {
        switch (definition.ProjectUse)
        {
            case TutorialProjectUse.ExampleProject when _main.Workspace?.IsExample != true:
            case TutorialProjectUse.AnyProject when _main.Workspace is null:
                _main.OpenSample();
                return _main.Workspace?.IsExample == true;
            default:
                return true;
        }
    }

    /// <summary>Leaves the tutorial (it can be restarted from Help at any time).</summary>
    [RelayCommand]
    public void Close()
    {
        if (Definition is { } d && !IsComplete) _main.Services.Diagnostics.Info($"Tutorial left at step {StepIndex + 1}: {d.Id}");
        _poll?.Stop();
        Definition = null;
        IsComplete = false;
        StepIndex = 0;
        StepChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Restart()
    {
        if (Definition is { } d) Start(d.Id);
    }

    // ------------------------------------------------------------------ navigation

    [RelayCommand]
    public void Next()
    {
        if (Definition is not { } d) return;
        if (StepIndex >= d.Steps.Count - 1)
        {
            Finish();
            return;
        }
        EnterStep(StepIndex + 1);
    }

    [RelayCommand]
    public void Back()
    {
        if (Definition is null || StepIndex == 0) return;
        if (IsComplete) IsComplete = false;
        EnterStep(StepIndex - 1);
    }

    [RelayCommand]
    public void DoItForMe()
    {
        if (Step?.DoItForMe is not { } action) return;
        try
        {
            _main.Workspace?.ActiveSheet?.RequestEndEdit(); // finish any cell the user was typing in first
            action(_context);
        }
        catch (Exception ex)
        {
            _main.Services.Diagnostics.Error($"Tutorial action failed at step {StepIndex + 1}", ex);
            _main.Notify("That step couldn't be done automatically. You can do it yourself or press Next.", MessageKind.Warning);
        }
        Evaluate();
    }

    private void EnterStep(int index)
    {
        if (Definition is not { } d) return;
        StepIndex = Math.Clamp(index, 0, d.Steps.Count - 1);
        _context.SessionAtStepStart = _main.Workspace?.SessionId;
        try
        {
            Step?.OnEnter?.Invoke(_context);
        }
        catch (Exception ex)
        {
            _main.Services.Diagnostics.Error($"Preparing tutorial step {StepIndex + 1} failed", ex);
        }
        _doneAtEntry = _completedSteps.Contains(StepIndex) || CheckDone();
        StepIsDone = _doneAtEntry;
        // Refresh everything the card shows: the index may not have changed (restarting at step 1).
        OnPropertyChanged(string.Empty);
        StepChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CheckDone()
    {
        if (Step?.IsDone is not { } done) return false;
        try
        {
            return done(_context);
        }
        catch (Exception ex)
        {
            _main.Services.Diagnostics.Error($"Checking tutorial step {StepIndex + 1} failed", ex);
            return false;
        }
    }

    /// <summary>
    /// Checks whether the user has done what the current step asks; if so the tutorial moves on.
    /// (A step that was already done when it was shown, e.g. after going back, waits for Next.)
    /// </summary>
    public void Evaluate()
    {
        if (!IsActive || IsComplete || Step is not { IsAction: true } || _completedSteps.Contains(StepIndex)) return;
        var done = CheckDone();
        if (done == StepIsDone) return;
        StepIsDone = done;
        if (!done) return;
        _completedSteps.Add(StepIndex);
        if (!_doneAtEntry) Next();
    }

    private void Finish()
    {
        if (Definition is not { } d) return;
        IsComplete = true;
        _poll?.Stop();
        _main.MarkTutorialCompleted(d.Id);
        _main.Services.Diagnostics.Info($"Tutorial finished: {d.Id}");
        OnPropertyChanged(nameof(CanDeleteCreatedProject));
        StepChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called when a project is created with New while a tutorial is running.</summary>
    internal void NoteCreatedProject(string path)
    {
        if (Definition?.Id == TutorialLibrary.FirstChart) _context.CreatedProjectPath = path;
        Evaluate();
    }

    // ------------------------------------------------------------------ completion choices

    /// <summary>Keeps the project made during the tutorial and closes the tutorial.</summary>
    [RelayCommand]
    private void KeepProject() => Close();

    /// <summary>Deletes the project file the tutorial created (after confirmation) and closes the tutorial.</summary>
    [RelayCommand]
    private void DeleteCreatedProject()
    {
        if (_context.CreatedProjectPath is not { } path || !File.Exists(path))
        {
            Close();
            return;
        }
        if (!_main.Services.Dialogs.Confirm("Delete the tutorial project",
                $"“{Path.GetFileName(path)}” will be moved to the Recycle Bin. Your other projects are not affected.", "Delete", destructive: true))
            return;
        if (_main.Workspace?.FilePath is { } open && string.Equals(Path.GetFullPath(open), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            _main.CloseWorkspace(force: true);
        if (!_main.Services.Shell.MoveToRecycleBin(path))
            _main.Notify("The tutorial project couldn't be deleted. You can remove it yourself from its folder.", MessageKind.Warning);
        else
            _main.ForgetRecentProject(path);
        Close();
    }

    public void Dispose()
    {
        _poll?.Dispose();
        _poll = null;
    }
}
