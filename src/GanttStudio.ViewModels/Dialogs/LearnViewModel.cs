using CommunityToolkit.Mvvm.Input;
using GanttStudio.ViewModels.Shell;
using GanttStudio.ViewModels.Tutorial;

namespace GanttStudio.ViewModels.Dialogs;

/// <summary>One tutorial in the Learn window.</summary>
public sealed record TutorialItem(string Id, string Title, string Description, string Length, bool IsCompleted, bool IsMain)
{
    public string StatusText => IsCompleted ? "Done" : Length;
}

/// <summary>The Learn window: tutorials, the example project and the shortcut list.</summary>
public sealed partial class LearnViewModel(MainViewModel main) : DialogViewModel
{
    public override string Title => "Learn";

    public IReadOnlyList<TutorialItem> Tutorials { get; } = TutorialLibrary.All
        .Select(t => new TutorialItem(t.Id, t.Title, t.Description, t.Length, main.Settings.HasCompletedTutorial(t.Id), t.Id == TutorialLibrary.FirstChart))
        .ToList();

    public TutorialItem MainTutorial => Tutorials[0];
    public IReadOnlyList<TutorialItem> OtherTutorials => Tutorials.Skip(1).ToList();

    [RelayCommand]
    private void StartTutorial(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        Cancel();
        main.Tutorial.Start(id);
    }

    [RelayCommand]
    private void OpenExample()
    {
        Cancel();
        main.OpenSample();
    }

    [RelayCommand]
    private void ShowShortcuts()
    {
        Cancel();
        main.ShowShortcutsCommand.Execute(null);
    }
}
