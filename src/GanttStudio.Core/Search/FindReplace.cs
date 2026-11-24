using System.Text.RegularExpressions;
using GanttStudio.Core.Model;

namespace GanttStudio.Core.Search;

public enum TaskTextField
{
    Name,
    Description,
    Notes,
    AssignedTo,
}

public sealed record FindOptions
{
    public bool MatchCase { get; init; }
    public bool WholeWord { get; init; }
    public bool IncludeDescription { get; init; } = true;
    public bool IncludeNotes { get; init; } = true;
    public bool IncludeAssignedTo { get; init; }
}

public sealed record FindMatch(Guid SheetId, Guid TaskId, TaskTextField Field, string Text);

/// <summary>Search and replace across task names, descriptions, notes and assignments.</summary>
public static class FindReplace
{
    private static Regex BuildRegex(string query, FindOptions options)
    {
        var pattern = Regex.Escape(query);
        if (options.WholeWord) pattern = $@"\b{pattern}\b";
        var flags = RegexOptions.CultureInvariant;
        if (!options.MatchCase) flags |= RegexOptions.IgnoreCase;
        return new Regex(pattern, flags, TimeSpan.FromSeconds(1));
    }

    private static IEnumerable<TaskTextField> Fields(FindOptions o)
    {
        yield return TaskTextField.Name;
        if (o.IncludeDescription) yield return TaskTextField.Description;
        if (o.IncludeNotes) yield return TaskTextField.Notes;
        if (o.IncludeAssignedTo) yield return TaskTextField.AssignedTo;
    }

    public static string Get(TaskItem t, TaskTextField f) => f switch
    {
        TaskTextField.Description => t.Description,
        TaskTextField.Notes => t.Notes,
        TaskTextField.AssignedTo => t.AssignedTo,
        _ => t.Name,
    };

    private static void Set(TaskItem t, TaskTextField f, string value)
    {
        switch (f)
        {
            case TaskTextField.Description: t.Description = value; break;
            case TaskTextField.Notes: t.Notes = value; break;
            case TaskTextField.AssignedTo: t.AssignedTo = value; break;
            default: t.Name = value; break;
        }
    }

    public static List<FindMatch> Find(IEnumerable<Sheet> sheets, string query, FindOptions options)
    {
        var matches = new List<FindMatch>();
        if (string.IsNullOrEmpty(query)) return matches;
        var regex = BuildRegex(query, options);
        foreach (var sheet in sheets)
        foreach (var t in sheet.Tasks)
        foreach (var f in Fields(options))
        {
            var text = Get(t, f);
            if (!string.IsNullOrEmpty(text) && regex.IsMatch(text))
                matches.Add(new FindMatch(sheet.Id, t.Id, f, text));
        }
        return matches;
    }

    /// <summary>Replaces in the given matches (or all) and returns the number of fields changed.</summary>
    public static int Replace(IEnumerable<Sheet> sheets, string query, string replacement, FindOptions options, ISet<(Guid TaskId, TaskTextField Field)>? only = null)
    {
        if (string.IsNullOrEmpty(query)) return 0;
        var regex = BuildRegex(query, options);
        var count = 0;
        foreach (var sheet in sheets)
        foreach (var t in sheet.Tasks)
        foreach (var f in Fields(options))
        {
            if (only is not null && !only.Contains((t.Id, f))) continue;
            var text = Get(t, f);
            if (string.IsNullOrEmpty(text) || !regex.IsMatch(text)) continue;
            Set(t, f, regex.Replace(text, replacement.Replace("$", "$$")));
            count++;
        }
        return count;
    }
}
