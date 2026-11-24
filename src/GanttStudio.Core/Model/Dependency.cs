namespace GanttStudio.Core.Model;

/// <summary>A precedence link between two rows of the same sheet.</summary>
public sealed class Dependency
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PredecessorId { get; set; }
    public Guid SuccessorId { get; set; }
    public DependencyType Type { get; set; } = DependencyType.FinishToStart;

    /// <summary>Lag (positive) or lead (negative) in the project's duration units.</summary>
    public int Lag { get; set; }

    public Dependency Clone() => (Dependency)MemberwiseClone();
}
