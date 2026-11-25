using System.Globalization;

namespace GanttStudio.Data;

/// <summary>
/// Keeps a few previous versions of each project. Before a save overwrites a project file, the
/// file on disk is copied to <c>Backups/&lt;project id&gt;/</c> in the application data folder
/// (at most once every <see cref="MinimumInterval"/>, newest <see cref="KeepCount"/> kept), so an
/// unwanted overwrite or a damaged disk write can be undone with "Open a previous version".
/// </summary>
public sealed class BackupStore(string rootFolder)
{
    public const int KeepCount = 5;
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(10);
    private const string StampFormat = "yyyyMMdd-HHmmss";

    public string RootFolder { get; } = rootFolder;

    public string FolderFor(Guid projectId) => Path.Combine(RootFolder, projectId.ToString("N"));

    /// <summary>
    /// Copies <paramref name="existingFile"/> into the project's backup folder if the newest backup
    /// is older than <see cref="MinimumInterval"/>. Returns the backup path, or null when none was
    /// needed. Throws on I/O errors (callers log them; a failed backup never blocks a save).
    /// </summary>
    public string? BackupBeforeOverwrite(string existingFile, Guid projectId, DateTime utcNow)
    {
        if (!File.Exists(existingFile) || !ProjectFileStore.LooksLikeProjectFile(existingFile)) return null;
        var folder = FolderFor(projectId);
        Directory.CreateDirectory(folder);
        var existing = List(projectId);
        if (existing.Count > 0 && utcNow - existing[0].SavedUtc < MinimumInterval) return null;

        var name = Path.GetFileNameWithoutExtension(existingFile);
        var target = Path.Combine(folder, $"{utcNow.ToString(StampFormat, CultureInfo.InvariantCulture)} {Sanitize(name)}{Core.AppInfo.ProjectFileExtension}");
        File.Copy(existingFile, target, overwrite: true);
        foreach (var old in List(projectId).Skip(KeepCount)) File.Delete(old.Path);
        return target;
    }

    /// <summary>Backups of a project, newest first.</summary>
    public IReadOnlyList<(string Path, DateTime SavedUtc)> List(Guid projectId)
    {
        var folder = FolderFor(projectId);
        if (!Directory.Exists(folder)) return [];
        var result = new List<(string, DateTime)>();
        foreach (var f in Directory.EnumerateFiles(folder, "*" + Core.AppInfo.ProjectFileExtension))
        {
            var stamp = Path.GetFileName(f).Split(' ')[0];
            if (DateTime.TryParseExact(stamp, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when))
                result.Add((f, when));
        }
        return result.OrderByDescending(r => r.Item2).ToList();
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return clean.Length == 0 ? "project" : clean[..Math.Min(clean.Length, 80)];
    }
}
