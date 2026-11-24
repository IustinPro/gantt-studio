using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Search;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.ViewModels.Dialogs;

public sealed record FindResultItem(Guid SheetId, Guid TaskId, string SheetName, string Wbs, string Field, string Text);

/// <summary>Search and replace across task names, descriptions and notes.</summary>
public sealed partial class FindReplaceViewModel : DialogViewModel
{
    private readonly WorkspaceViewModel _ws;

    public FindReplaceViewModel(WorkspaceViewModel ws) => _ws = ws;

    public override string Title => "Find and replace";
    public override string AcceptText => "Close";

    [ObservableProperty] private string _findText = string.Empty;
    [ObservableProperty] private string _replaceText = string.Empty;
    [ObservableProperty] private bool _matchCase;
    [ObservableProperty] private bool _wholeWord;
    [ObservableProperty] private bool _includeDescriptions = true;
    [ObservableProperty] private bool _includeNotes = true;
    [ObservableProperty] private bool _includeAssignments;
    [ObservableProperty] private bool _allSheets = true;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private FindResultItem? _selectedResult;

    public ObservableCollection<FindResultItem> Results { get; } = [];

    private FindOptions Options => new()
    {
        MatchCase = MatchCase,
        WholeWord = WholeWord,
        IncludeDescription = IncludeDescriptions,
        IncludeNotes = IncludeNotes,
        IncludeAssignedTo = IncludeAssignments,
    };

    private IEnumerable<Core.Model.Sheet> Scope => AllSheets || _ws.ActiveSheet is null
        ? _ws.Document.Project.Sheets
        : [_ws.ActiveSheet.Sheet];

    [RelayCommand]
    private void Find()
    {
        Results.Clear();
        if (string.IsNullOrEmpty(FindText))
        {
            Status = "Type something to search for.";
            return;
        }
        foreach (var m in FindReplace.Find(Scope, FindText, Options))
        {
            var sheet = _ws.Document.Project.FindSheet(m.SheetId)!;
            var wbs = _ws.Document.GetAnalysis(sheet).IdToWbs.GetValueOrDefault(m.TaskId, string.Empty);
            Results.Add(new FindResultItem(m.SheetId, m.TaskId, sheet.Name, wbs, m.Field.ToString(), m.Text));
        }
        Status = Results.Count switch
        {
            0 => "No matches.",
            1 => "1 match.",
            var n => $"{n} matches.",
        };
    }

    partial void OnSelectedResultChanged(FindResultItem? value)
    {
        if (value is null) return;
        _ws.Activate(value.SheetId);
        _ws.ActiveSheet?.Select(value.TaskId);
        _ws.ActiveSheet?.ScrollToTask(value.TaskId);
    }

    [RelayCommand]
    private void ReplaceSelected()
    {
        if (SelectedResult is not { } r) return;
        var field = Enum.Parse<TaskTextField>(r.Field);
        var count = 0;
        _ws.Document.Execute("Replace", p => count = FindReplace.Replace(p.Sheets.Where(s => s.Id == r.SheetId), FindText, ReplaceText, Options,
            new HashSet<(Guid, TaskTextField)> { (r.TaskId, field) }));
        Find();
        Status = count == 0 ? "Nothing replaced." : "Replaced 1 occurrence.";
    }

    [RelayCommand]
    private void ReplaceAll()
    {
        if (string.IsNullOrEmpty(FindText)) return;
        var ids = Scope.Select(s => s.Id).ToHashSet();
        var count = 0;
        _ws.Document.Execute("Replace all", p => count = FindReplace.Replace(p.Sheets.Where(s => ids.Contains(s.Id)), FindText, ReplaceText, Options));
        Results.Clear();
        Status = count == 0 ? "No matches to replace." : $"Replaced text in {count} field{(count == 1 ? "" : "s")}. Use Undo to revert.";
    }
}
