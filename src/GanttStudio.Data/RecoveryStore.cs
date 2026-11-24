using System.Diagnostics;
using GanttStudio.Core.Model;

namespace GanttStudio.Data;

/// <summary>Bookkeeping for one autosaved recovery copy.</summary>
public sealed record RecoveryRecord(
    Guid DocumentId,
    string? OriginalPath,
    string ProjectName,
    string RecoveryPath,
    DateTime SavedUtc,
    int ProcessId,
    DateTime ProcessStartUtc);

/// <summary>
/// Crash recovery. While a project has unsaved changes, autosave writes a full copy to the
/// recovery folder. On a clean close the copy is removed; if the application stops
/// unexpectedly, the copy is offered for restoration on the next start.
/// </summary>
public sealed class RecoveryStore(AppDatabase db)
{
    private static readonly (int Id, DateTime StartUtc) CurrentProcess = GetCurrentProcess();

    private static (int, DateTime) GetCurrentProcess()
    {
        using var p = Process.GetCurrentProcess();
        DateTime start;
        try
        {
            start = p.StartTime.ToUniversalTime();
        }
        catch
        {
            start = DateTime.UtcNow;
        }
        return (p.Id, start);
    }

    /// <summary>Writes (or refreshes) the recovery copy for a document.</summary>
    public RecoveryRecord Write(Guid documentId, Project project, string? originalPath)
    {
        Directory.CreateDirectory(db.RecoveryFolder);
        var path = Path.Combine(db.RecoveryFolder, $"{documentId:N}{Core.AppInfo.ProjectFileExtension}");
        ProjectFileStore.Save(project, path);
        var record = new RecoveryRecord(documentId, originalPath, project.Name, path, DateTime.UtcNow, CurrentProcess.Id, CurrentProcess.StartUtc);
        db.UpsertRecovery(record);
        return record;
    }

    /// <summary>Removes the recovery copy (after a save or a clean close).</summary>
    public void Discard(Guid documentId)
    {
        var record = db.GetRecoveryRecords().FirstOrDefault(r => r.DocumentId == documentId);
        if (record is not null) TryDelete(record.RecoveryPath);
        db.DeleteRecovery(documentId);
    }

    /// <summary>
    /// Recovery copies left behind by instances that are no longer running. Copies owned by
    /// another live instance are not offered.
    /// </summary>
    public IReadOnlyList<RecoveryRecord> GetOrphaned()
    {
        var result = new List<RecoveryRecord>();
        foreach (var r in db.GetRecoveryRecords())
        {
            if (!File.Exists(r.RecoveryPath))
            {
                db.DeleteRecovery(r.DocumentId);
                continue;
            }
            if (IsProcessAlive(r.ProcessId, r.ProcessStartUtc)) continue;
            result.Add(r);
        }
        return result;
    }

    public Project Load(RecoveryRecord record) => ProjectFileStore.Load(record.RecoveryPath);

    private static bool IsProcessAlive(int pid, DateTime startUtc)
    {
        if (pid == CurrentProcess.Id && Math.Abs((startUtc - CurrentProcess.StartUtc).TotalSeconds) < 2) return true;
        try
        {
            using var p = Process.GetProcessById(pid);
            return Math.Abs((p.StartTime.ToUniversalTime() - startUtc).TotalSeconds) < 2;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignore
        }
    }
}
