using GanttStudio.Core.Calendar;

namespace GanttStudio.Core.Model;

/// <summary>Root of the document model: a project containing one or more sheets.</summary>
public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Untitled project";
    public string Subtitle { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>"Prepared by" shown in exports.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Optional planned project start. New tasks default to this date.</summary>
    public DateOnly? StartDate { get; set; }

    /// <summary>Optional target end date. Tasks finishing later are flagged.</summary>
    public DateOnly? EndDate { get; set; }

    public WorkCalendar Calendar { get; set; } = new();

    /// <summary>When true, successors are pushed later automatically to satisfy their dependencies.</summary>
    public bool AutoScheduleSuccessors { get; set; } = true;

    public List<Category> Categories { get; set; } = [];
    public List<Sheet> Sheets { get; set; } = [];

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;

    public Sheet? FindSheet(Guid id) => Sheets.FirstOrDefault(s => s.Id == id);

    public Category? FindCategory(Guid? id) => id is null ? null : Categories.FirstOrDefault(c => c.Id == id);

    public Project Clone()
    {
        var c = (Project)MemberwiseClone();
        c.Calendar = Calendar.Clone();
        c.Categories = Categories.Select(x => x.Clone()).ToList();
        c.Sheets = Sheets.Select(s => s.Clone()).ToList();
        return c;
    }
}
