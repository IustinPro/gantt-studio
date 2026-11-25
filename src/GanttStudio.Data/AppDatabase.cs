using System.Globalization;
using System.Text.Json;
using GanttStudio.Core;
using GanttStudio.Core.Model;
using GanttStudio.Core.Settings;
using GanttStudio.Core.Themes;
using Microsoft.Data.Sqlite;

namespace GanttStudio.Data;

public sealed record RecentProject(string Path, string Name, DateTime LastOpenedUtc, bool Pinned)
{
    public bool Exists => File.Exists(Path);
}

/// <summary>A custom chart theme as stored by the user.</summary>
public sealed record StoredTheme(string Id, string Name, string Json);

/// <summary>
/// Per-user application database (settings, recent projects, custom themes and crash
/// recovery records), stored in %LOCALAPPDATA%\Gantt Studio\app.db.
/// </summary>
public sealed class AppDatabase
{
    private const int SchemaVersion = 1;
    private readonly string _connectionString;
    private readonly object _gate = new();

    public AppDatabase(string? folder = null)
    {
        Folder = folder ?? DefaultFolder();
        Directory.CreateDirectory(Folder);
        DatabasePath = Path.Combine(Folder, "app.db");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString();
        try
        {
            EnsureSchema();
        }
        catch (SqliteException)
        {
            // A damaged settings database must never prevent the app from starting:
            // move it aside and start fresh (projects are stored elsewhere).
            var broken = DatabasePath + $".broken-{DateTime.Now:yyyyMMddHHmmss}";
            try { File.Move(DatabasePath, broken); } catch { /* ignore */ }
            EnsureSchema();
        }
    }

    public string Folder { get; }
    public string DatabasePath { get; }
    public string RecoveryFolder => Path.Combine(Folder, "Recovery");

    /// <summary>Previous versions of projects, kept when a save overwrites a file.</summary>
    public string BackupFolder => Path.Combine(Folder, "Backups");
    public string LogFolder => Path.Combine(Folder, "Logs");

    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.StorageFolderName);

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private void EnsureSchema()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS recent_projects (path TEXT PRIMARY KEY COLLATE NOCASE, name TEXT NOT NULL, last_opened_utc TEXT NOT NULL, pinned INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS custom_themes (id TEXT PRIMARY KEY, name TEXT NOT NULL, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS recovery (
                document_id TEXT PRIMARY KEY, original_path TEXT, project_name TEXT NOT NULL, recovery_path TEXT NOT NULL,
                saved_utc TEXT NOT NULL, process_id INTEGER NOT NULL, process_start_utc TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        using var v = c.CreateCommand();
        v.CommandText = $"PRAGMA user_version = {SchemaVersion}";
        v.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ settings

    public AppSettings LoadSettings()
    {
        lock (_gate)
        {
            try
            {
                using var c = Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT value FROM settings WHERE key = 'app'";
                if (cmd.ExecuteScalar() is string json)
                    return (JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options) ?? new AppSettings()).Normalized();
            }
            catch (JsonException)
            {
                // fall through to defaults
            }
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key, value) VALUES ('app', $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
            cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(settings.Normalized(), JsonDefaults.Options));
            cmd.ExecuteNonQuery();
        }
    }

    // ------------------------------------------------------------------ recent projects

    public IReadOnlyList<RecentProject> GetRecentProjects(int limit = 20)
    {
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT path, name, last_opened_utc, pinned FROM recent_projects ORDER BY pinned DESC, last_opened_utc DESC LIMIT $l";
            cmd.Parameters.AddWithValue("$l", limit);
            using var r = cmd.ExecuteReader();
            var list = new List<RecentProject>();
            while (r.Read())
                list.Add(new RecentProject(r.GetString(0), r.GetString(1),
                    DateTime.Parse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                    r.GetInt32(3) != 0));
            return list;
        }
    }

    public void TouchRecentProject(string path, string name, DateTime? whenUtc = null)
    {
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO recent_projects(path, name, last_opened_utc, pinned) VALUES ($p, $n, $t, 0)
                ON CONFLICT(path) DO UPDATE SET name = excluded.name, last_opened_utc = excluded.last_opened_utc
                """;
            cmd.Parameters.AddWithValue("$p", Path.GetFullPath(path));
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$t", (whenUtc ?? DateTime.UtcNow).ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
            using var trim = c.CreateCommand();
            trim.CommandText = "DELETE FROM recent_projects WHERE pinned = 0 AND path NOT IN (SELECT path FROM recent_projects ORDER BY pinned DESC, last_opened_utc DESC LIMIT 30)";
            trim.ExecuteNonQuery();
        }
    }

    public void RemoveRecentProject(string path) => NonQuery("DELETE FROM recent_projects WHERE path = $p", ("$p", Path.GetFullPath(path)));

    public void SetRecentPinned(string path, bool pinned) =>
        NonQuery("UPDATE recent_projects SET pinned = $v WHERE path = $p", ("$p", Path.GetFullPath(path)), ("$v", pinned ? 1 : 0));

    public void RenameRecentProject(string oldPath, string newPath, string name)
    {
        lock (_gate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using (var del = c.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM recent_projects WHERE path = $p";
                del.Parameters.AddWithValue("$p", Path.GetFullPath(oldPath));
                del.ExecuteNonQuery();
            }
            using (var ins = c.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = "INSERT OR REPLACE INTO recent_projects(path, name, last_opened_utc, pinned) VALUES ($p, $n, $t, 0)";
                ins.Parameters.AddWithValue("$p", Path.GetFullPath(newPath));
                ins.Parameters.AddWithValue("$n", name);
                ins.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                ins.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ custom themes

    public IReadOnlyList<ChartTheme> GetCustomThemes()
    {
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT id, name, json FROM custom_themes ORDER BY name";
            using var r = cmd.ExecuteReader();
            var list = new List<ChartTheme>();
            while (r.Read())
            {
                try
                {
                    var theme = JsonSerializer.Deserialize<ChartTheme>(r.GetString(2), JsonDefaults.Options);
                    if (theme is not null) list.Add(theme with { Id = r.GetString(0), Name = r.GetString(1), IsBuiltIn = false });
                }
                catch (JsonException)
                {
                    // skip damaged theme entries
                }
            }
            return list;
        }
    }

    public void SaveCustomTheme(ChartTheme theme)
    {
        var json = JsonSerializer.Serialize(theme with { IsBuiltIn = false }, JsonDefaults.Options);
        NonQuery("INSERT INTO custom_themes(id, name, json) VALUES ($id, $n, $j) ON CONFLICT(id) DO UPDATE SET name = excluded.name, json = excluded.json",
            ("$id", theme.Id), ("$n", theme.Name), ("$j", json));
    }

    public void DeleteCustomTheme(string id) => NonQuery("DELETE FROM custom_themes WHERE id = $id", ("$id", id));

    // ------------------------------------------------------------------ recovery records

    internal void UpsertRecovery(RecoveryRecord r) => NonQuery(
        """
        INSERT INTO recovery VALUES ($id, $op, $n, $rp, $t, $pid, $ps)
        ON CONFLICT(document_id) DO UPDATE SET original_path = excluded.original_path, project_name = excluded.project_name,
            recovery_path = excluded.recovery_path, saved_utc = excluded.saved_utc, process_id = excluded.process_id, process_start_utc = excluded.process_start_utc
        """,
        ("$id", r.DocumentId.ToString()), ("$op", r.OriginalPath), ("$n", r.ProjectName), ("$rp", r.RecoveryPath),
        ("$t", r.SavedUtc.ToString("O", CultureInfo.InvariantCulture)), ("$pid", r.ProcessId),
        ("$ps", r.ProcessStartUtc.ToString("O", CultureInfo.InvariantCulture)));

    internal IReadOnlyList<RecoveryRecord> GetRecoveryRecords()
    {
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT document_id, original_path, project_name, recovery_path, saved_utc, process_id, process_start_utc FROM recovery ORDER BY saved_utc DESC";
            using var r = cmd.ExecuteReader();
            var list = new List<RecoveryRecord>();
            while (r.Read())
            {
                list.Add(new RecoveryRecord(
                    Guid.Parse(r.GetString(0)),
                    r.IsDBNull(1) ? null : r.GetString(1),
                    r.GetString(2),
                    r.GetString(3),
                    DateTime.Parse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                    r.GetInt32(5),
                    DateTime.Parse(r.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)));
            }
            return list;
        }
    }

    internal void DeleteRecovery(Guid documentId) => NonQuery("DELETE FROM recovery WHERE document_id = $id", ("$id", documentId.ToString()));

    private void NonQuery(string sql, params (string Name, object? Value)[] args)
    {
        lock (_gate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }
}
