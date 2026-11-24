namespace GanttStudio.Data;

/// <summary>A project file could not be read or written. The message is suitable for showing to the user.</summary>
public sealed class ProjectFileException(string message, Exception? inner = null) : Exception(message, inner);
