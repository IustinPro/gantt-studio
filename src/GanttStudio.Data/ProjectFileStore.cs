using System.Globalization;
using System.Text.Json;
using GanttStudio.Core;
using GanttStudio.Core.Model;
using Microsoft.Data.Sqlite;

namespace GanttStudio.Data;

/// <summary>
/// Reads and writes project files. A project file is a self-contained SQLite database
/// (one file, no side files), which makes it portable between computers and robust:
/// saves are written to a temporary file first and then swapped in atomically, so an
/// interrupted save can never corrupt the previous version.
/// </summary>
public static class ProjectFileStore
{
    /// <summary>'GNTS' — identifies our files inside the SQLite header.</summary>
    public const int ApplicationId = 0x474E5453;
    public const int CurrentFormatVersion = 1;

    private static readonly string[] Schema =
    [
        "CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)",
        """
        CREATE TABLE project (
            id TEXT PRIMARY KEY, name TEXT NOT NULL, subtitle TEXT NOT NULL, description TEXT NOT NULL, owner TEXT NOT NULL,
            start_date TEXT, end_date TEXT, duration_mode INTEGER NOT NULL, working_days TEXT NOT NULL, week_start INTEGER NOT NULL,
            auto_schedule INTEGER NOT NULL, created_utc TEXT NOT NULL, modified_utc TEXT NOT NULL)
        """,
        "CREATE TABLE non_working_days (date TEXT PRIMARY KEY, name TEXT NOT NULL)",
        "CREATE TABLE categories (id TEXT PRIMARY KEY, name TEXT NOT NULL, color TEXT NOT NULL, sort_order INTEGER NOT NULL)",
        "CREATE TABLE sheets (id TEXT PRIMARY KEY, name TEXT NOT NULL, sort_order INTEGER NOT NULL, chart_json TEXT NOT NULL)",
        """
        CREATE TABLE tasks (
            id TEXT PRIMARY KEY, sheet_id TEXT NOT NULL REFERENCES sheets(id), sort_order INTEGER NOT NULL, level INTEGER NOT NULL,
            kind INTEGER NOT NULL, name TEXT NOT NULL, start_date TEXT NOT NULL, finish_date TEXT NOT NULL, progress REAL NOT NULL,
            status INTEGER NOT NULL, priority INTEGER NOT NULL, category_id TEXT, assigned_to TEXT NOT NULL, description TEXT NOT NULL,
            notes TEXT NOT NULL, color TEXT, is_collapsed INTEGER NOT NULL, manual_dates INTEGER NOT NULL, manual_progress INTEGER NOT NULL,
            baseline_start TEXT, baseline_finish TEXT)
        """,
        "CREATE INDEX ix_tasks_sheet ON tasks(sheet_id, sort_order)",
        """
        CREATE TABLE dependencies (
            id TEXT PRIMARY KEY, sheet_id TEXT NOT NULL REFERENCES sheets(id), predecessor_id TEXT NOT NULL, successor_id TEXT NOT NULL,
            type INTEGER NOT NULL, lag INTEGER NOT NULL)
        """,
    ];

    private static string ConnectionString(string path, SqliteOpenMode mode) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = mode,
        Pooling = false, // never keep the file open after we're done with it
    }.ToString();

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string? D(DateOnly? d) => d is null ? null : D(d.Value);
    private static DateOnly PD(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DateOnly? PDN(object v) => v is string s && s.Length > 0 ? PD(s) : null;
    private static string T(DateTime utc) => utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static DateTime PT(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    // ------------------------------------------------------------------ save

    /// <summary>Saves atomically to <paramref name="path"/>.</summary>
    public static void Save(Project project, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full) ?? throw new ProjectFileException("The save location is not valid.");
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex)
        {
            throw new ProjectFileException($"The folder “{dir}” could not be created: {ex.Message}", ex);
        }

        var temp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            WriteDatabase(project, temp);
            // Check the new file before it replaces the old one, so a bad write can never cost the user their project.
            Verify(temp, project);
            if (File.Exists(full))
                File.Replace(temp, full, null, ignoreMetadataErrors: true);
            else
                File.Move(temp, full);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ProjectFileException($"You don't have permission to save to “{full}”.", ex);
        }
        catch (IOException ex)
        {
            throw new ProjectFileException($"The project could not be saved to “{full}”. {ex.Message}", ex);
        }
        catch (SqliteException ex)
        {
            throw new ProjectFileException($"The project could not be written: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new ProjectFileException("The project contains data that couldn't be written. Your previous file was kept.", ex);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Re-opens a freshly written file and checks it is intact and complete.</summary>
    private static void Verify(string path, Project project)
    {
        using var conn = new SqliteConnection(ConnectionString(path, SqliteOpenMode.ReadOnly));
        conn.Open();
        var check = Convert.ToString(Scalar(conn, "PRAGMA quick_check"), CultureInfo.InvariantCulture);
        var expected = project.Sheets.Sum(s => s.Tasks.Count);
        var written = Convert.ToInt32(Scalar(conn, "SELECT COUNT(*) FROM tasks"), CultureInfo.InvariantCulture);
        if (!string.Equals(check, "ok", StringComparison.OrdinalIgnoreCase) || written != expected)
            throw new ProjectFileException("The saved file didn't pass its integrity check, so your previous file was kept. Try saving again, or to another folder.");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // best effort: a stray temp file is harmless
        }
    }

    private static void WriteDatabase(Project project, string path)
    {
        if (File.Exists(path)) File.Delete(path);
        using var conn = new SqliteConnection(ConnectionString(path, SqliteOpenMode.ReadWriteCreate));
        conn.Open();
        Exec(conn, $"PRAGMA application_id = {ApplicationId}");
        Exec(conn, $"PRAGMA user_version = {CurrentFormatVersion}");
        Exec(conn, "PRAGMA journal_mode = DELETE");
        using var tx = conn.BeginTransaction();
        foreach (var sql in Schema) Exec(conn, sql, tx);

        Insert(conn, tx, "INSERT INTO meta(key, value) VALUES ($k, $v)", ("$k", "format_version"), ("$v", CurrentFormatVersion.ToString(CultureInfo.InvariantCulture)));
        Insert(conn, tx, "INSERT INTO meta(key, value) VALUES ($k, $v)", ("$k", "app_version"), ("$v", AppInfo.Version));
        Insert(conn, tx, "INSERT INTO meta(key, value) VALUES ($k, $v)", ("$k", "saved_utc"), ("$v", T(DateTime.UtcNow)));

        var cal = project.Calendar;
        Insert(conn, tx,
            "INSERT INTO project VALUES ($id,$name,$subtitle,$desc,$owner,$start,$end,$mode,$wd,$ws,$auto,$created,$modified)",
            ("$id", project.Id.ToString()), ("$name", project.Name), ("$subtitle", project.Subtitle), ("$desc", project.Description),
            ("$owner", project.Owner), ("$start", D(project.StartDate)), ("$end", D(project.EndDate)), ("$mode", (int)cal.DurationMode),
            ("$wd", cal.WorkingDaysMask), ("$ws", (int)cal.WeekStart), ("$auto", project.AutoScheduleSuccessors ? 1 : 0),
            ("$created", T(project.CreatedUtc)), ("$modified", T(project.ModifiedUtc)));

        foreach (var h in cal.NonWorkingDays)
            Insert(conn, tx, "INSERT INTO non_working_days VALUES ($d,$n)", ("$d", D(h.Date)), ("$n", h.Name ?? string.Empty));

        for (var i = 0; i < project.Categories.Count; i++)
        {
            var c = project.Categories[i];
            Insert(conn, tx, "INSERT INTO categories VALUES ($id,$n,$c,$o)", ("$id", c.Id.ToString()), ("$n", c.Name), ("$c", c.Color.ToHex()), ("$o", i));
        }

        using var taskCmd = conn.CreateCommand();
        taskCmd.Transaction = tx;
        taskCmd.CommandText = "INSERT INTO tasks VALUES ($id,$sheet,$order,$level,$kind,$name,$start,$finish,$progress,$status,$priority,$cat,$assigned,$desc,$notes,$color,$collapsed,$md,$mp,$bs,$bf)";
        var tp = new[] { "$id", "$sheet", "$order", "$level", "$kind", "$name", "$start", "$finish", "$progress", "$status", "$priority", "$cat", "$assigned", "$desc", "$notes", "$color", "$collapsed", "$md", "$mp", "$bs", "$bf" }
            .ToDictionary(n => n, n => taskCmd.Parameters.Add(new SqliteParameter { ParameterName = n }));

        for (var si = 0; si < project.Sheets.Count; si++)
        {
            var sheet = project.Sheets[si];
            var chartSettings = sheet.Chart.Clone();
            chartSettings.Normalize(); // never write NaN/out-of-range view values
            var chartJson = JsonSerializer.Serialize(chartSettings, JsonDefaults.Options);
            Insert(conn, tx, "INSERT INTO sheets VALUES ($id,$n,$o,$c)", ("$id", sheet.Id.ToString()), ("$n", sheet.Name), ("$o", si), ("$c", chartJson));
            for (var ti = 0; ti < sheet.Tasks.Count; ti++)
            {
                var t = sheet.Tasks[ti];
                tp["$id"].Value = t.Id.ToString();
                tp["$sheet"].Value = sheet.Id.ToString();
                tp["$order"].Value = ti;
                tp["$level"].Value = t.Level;
                tp["$kind"].Value = (int)t.Kind;
                tp["$name"].Value = t.Name ?? string.Empty;
                tp["$start"].Value = D(t.Start);
                tp["$finish"].Value = D(t.Finish);
                tp["$progress"].Value = double.IsFinite(t.Progress) ? t.Progress : 0d; // SQLite can't store NaN
                tp["$status"].Value = (int)t.Status;
                tp["$priority"].Value = (int)t.Priority;
                tp["$cat"].Value = (object?)t.CategoryId?.ToString() ?? DBNull.Value;
                tp["$assigned"].Value = t.AssignedTo ?? string.Empty;
                tp["$desc"].Value = t.Description ?? string.Empty;
                tp["$notes"].Value = t.Notes ?? string.Empty;
                tp["$color"].Value = (object?)t.Color?.ToHex() ?? DBNull.Value;
                tp["$collapsed"].Value = t.IsCollapsed ? 1 : 0;
                tp["$md"].Value = t.ManualDates ? 1 : 0;
                tp["$mp"].Value = t.ManualProgress ? 1 : 0;
                tp["$bs"].Value = (object?)D(t.BaselineStart) ?? DBNull.Value;
                tp["$bf"].Value = (object?)D(t.BaselineFinish) ?? DBNull.Value;
                taskCmd.ExecuteNonQuery();
            }
            foreach (var d in sheet.Dependencies)
                Insert(conn, tx, "INSERT INTO dependencies VALUES ($id,$s,$p,$su,$t,$l)",
                    ("$id", d.Id.ToString()), ("$s", sheet.Id.ToString()), ("$p", d.PredecessorId.ToString()),
                    ("$su", d.SuccessorId.ToString()), ("$t", (int)d.Type), ("$l", d.Lag));
        }
        tx.Commit();
    }

    // ------------------------------------------------------------------ load

    public static Project Load(string path)
    {
        if (!File.Exists(path)) throw new ProjectFileException($"The file “{path}” could not be found. It may have been moved or deleted.");
        try
        {
            using var conn = new SqliteConnection(ConnectionString(path, SqliteOpenMode.ReadOnly));
            conn.Open();
            var appId = Convert.ToInt32(Scalar(conn, "PRAGMA application_id"), CultureInfo.InvariantCulture);
            if (appId != ApplicationId) throw new ProjectFileException($"“{Path.GetFileName(path)}” is not a {AppInfo.Name} project.");
            var version = Convert.ToInt32(Scalar(conn, "PRAGMA user_version"), CultureInfo.InvariantCulture);
            if (version > CurrentFormatVersion)
                throw new ProjectFileException($"This project was created by a newer version of {AppInfo.Name}. Please update the application to open it.");
            return ReadProject(conn);
        }
        catch (ProjectFileException)
        {
            throw;
        }
        catch (SqliteException ex)
        {
            throw new ProjectFileException($"“{Path.GetFileName(path)}” could not be opened. The file may be damaged or is not a {AppInfo.Name} project.", ex);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidCastException or OverflowException)
        {
            throw new ProjectFileException($"“{Path.GetFileName(path)}” contains data that could not be read. The file may be damaged.", ex);
        }
        catch (IOException ex)
        {
            throw new ProjectFileException($"“{Path.GetFileName(path)}” could not be read: {ex.Message}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ProjectFileException($"You don't have permission to open “{path}”.", ex);
        }
    }

    /// <summary>Quick check used by the open dialog and recent list.</summary>
    public static bool LooksLikeProjectFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var conn = new SqliteConnection(ConnectionString(path, SqliteOpenMode.ReadOnly));
            conn.Open();
            return Convert.ToInt32(Scalar(conn, "PRAGMA application_id"), CultureInfo.InvariantCulture) == ApplicationId;
        }
        catch
        {
            return false;
        }
    }

    private static Project ReadProject(SqliteConnection conn)
    {
        var project = new Project();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id,name,subtitle,description,owner,start_date,end_date,duration_mode,working_days,week_start,auto_schedule,created_utc,modified_utc FROM project LIMIT 1";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) throw new ProjectFileException("The project file is empty.");
            project.Id = Guid.Parse(r.GetString(0));
            project.Name = r.GetString(1);
            project.Subtitle = r.GetString(2);
            project.Description = r.GetString(3);
            project.Owner = r.GetString(4);
            project.StartDate = PDN(r.GetValue(5));
            project.EndDate = PDN(r.GetValue(6));
            project.Calendar.DurationMode = (DurationMode)r.GetInt32(7);
            project.Calendar.WorkingDaysMask = r.GetString(8);
            project.Calendar.WeekStart = (DayOfWeek)r.GetInt32(9);
            project.AutoScheduleSuccessors = r.GetInt32(10) != 0;
            project.CreatedUtc = PT(r.GetString(11));
            project.ModifiedUtc = PT(r.GetString(12));
        }

        var holidays = new List<NonWorkingDay>();
        ForEach(conn, "SELECT date, name FROM non_working_days ORDER BY date", r => holidays.Add(new NonWorkingDay(PD(r.GetString(0)), r.GetString(1))));
        project.Calendar.SetNonWorkingDays(holidays);

        ForEach(conn, "SELECT id, name, color FROM categories ORDER BY sort_order", r => project.Categories.Add(new Category
        {
            Id = Guid.Parse(r.GetString(0)),
            Name = r.GetString(1),
            Color = RgbColor.TryParse(r.GetString(2), out var c) ? c : RgbColor.FromHex("#5B8DB8"),
        }));

        var sheets = new Dictionary<string, Sheet>();
        ForEach(conn, "SELECT id, name, chart_json FROM sheets ORDER BY sort_order", r =>
        {
            ChartSettings chart;
            try
            {
                chart = JsonSerializer.Deserialize<ChartSettings>(r.GetString(2), JsonDefaults.Options) ?? new ChartSettings();
            }
            catch (JsonException)
            {
                chart = new ChartSettings(); // appearance is recoverable; keep the data
            }
            chart.Normalize();
            var sheet = new Sheet { Id = Guid.Parse(r.GetString(0)), Name = r.GetString(1), Chart = chart };
            sheets[r.GetString(0)] = sheet;
            project.Sheets.Add(sheet);
        });

        ForEach(conn,
            "SELECT id,sheet_id,level,kind,name,start_date,finish_date,progress,status,priority,category_id,assigned_to,description,notes,color,is_collapsed,manual_dates,manual_progress,baseline_start,baseline_finish FROM tasks ORDER BY sheet_id, sort_order",
            r =>
            {
                if (!sheets.TryGetValue(r.GetString(1), out var sheet)) return;
                var kind = (TaskKind)r.GetInt32(3);
                if (!Enum.IsDefined(kind)) kind = TaskKind.Task;
                sheet.Tasks.Add(new TaskItem
                {
                    Id = Guid.Parse(r.GetString(0)),
                    Level = r.GetInt32(2),
                    Kind = kind,
                    Name = r.GetString(4),
                    Start = PD(r.GetString(5)),
                    Finish = PD(r.GetString(6)),
                    Progress = r.GetDouble(7),
                    Status = Enum.IsDefined((WorkStatus)r.GetInt32(8)) ? (WorkStatus)r.GetInt32(8) : WorkStatus.NotStarted,
                    Priority = Enum.IsDefined((TaskPriority)r.GetInt32(9)) ? (TaskPriority)r.GetInt32(9) : TaskPriority.Normal,
                    CategoryId = r.IsDBNull(10) ? null : Guid.Parse(r.GetString(10)),
                    AssignedTo = r.GetString(11),
                    Description = r.GetString(12),
                    Notes = r.GetString(13),
                    Color = !r.IsDBNull(14) && RgbColor.TryParse(r.GetString(14), out var col) ? col : null,
                    IsCollapsed = r.GetInt32(15) != 0,
                    ManualDates = r.GetInt32(16) != 0,
                    ManualProgress = r.GetInt32(17) != 0,
                    BaselineStart = PDN(r.GetValue(18)),
                    BaselineFinish = PDN(r.GetValue(19)),
                });
            });

        ForEach(conn, "SELECT id, sheet_id, predecessor_id, successor_id, type, lag FROM dependencies", r =>
        {
            if (!sheets.TryGetValue(r.GetString(1), out var sheet)) return;
            var type = (DependencyType)r.GetInt32(4);
            sheet.Dependencies.Add(new Dependency
            {
                Id = Guid.Parse(r.GetString(0)),
                PredecessorId = Guid.Parse(r.GetString(2)),
                SuccessorId = Guid.Parse(r.GetString(3)),
                Type = Enum.IsDefined(type) ? type : DependencyType.FinishToStart,
                Lag = r.GetInt32(5),
            });
        });

        // Unknown category references are dropped rather than failing the load.
        var categoryIds = project.Categories.Select(c => c.Id).ToHashSet();
        foreach (var t in project.Sheets.SelectMany(s => s.Tasks))
            if (t.CategoryId is { } cid && !categoryIds.Contains(cid)) t.CategoryId = null;

        if (project.Sheets.Count == 0) project.Sheets.Add(new Sheet { Name = "Plan" });
        foreach (var s in project.Sheets) Core.Outline.OutlineOperations.Normalize(s);
        return project;
    }

    // ------------------------------------------------------------------ helpers

    private static void Exec(SqliteConnection conn, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Insert(SqliteConnection conn, SqliteTransaction tx, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static void ForEach(SqliteConnection conn, string sql, Action<SqliteDataReader> row)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        while (r.Read()) row(r);
    }
}
