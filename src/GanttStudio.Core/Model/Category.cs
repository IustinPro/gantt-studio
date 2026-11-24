namespace GanttStudio.Core.Model;

/// <summary>A user-defined task category with its own colour.</summary>
public sealed class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public RgbColor Color { get; set; } = RgbColor.FromHex("#5B8DB8");

    public Category Clone() => (Category)MemberwiseClone();
}

/// <summary>A specific date on which no work happens (public holiday, shutdown...).</summary>
public sealed record NonWorkingDay(DateOnly Date, string Name);
