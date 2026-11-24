using GanttStudio.Core.Model;
using GanttStudio.Core.Settings;
using GanttStudio.Core.Templates;
using GanttStudio.Core.Themes;
using GanttStudio.Data;

namespace GanttStudio.Tests.Data;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gs-tests-" + Guid.NewGuid().ToString("N"));

    public PersistenceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* ignore */ }
    }

    private static Project RichProject()
    {
        var p = ProjectTemplates.CreateSample(new DateOnly(2026, 11, 24));
        p.EndDate = new DateOnly(2027, 6, 30);
        p.Calendar.AddNonWorkingDay(new DateOnly(2026, 12, 25), "Christmas Day");
        p.Calendar.DurationMode = DurationMode.CalendarDays;
        p.Calendar.WorkingDaysMask = "0111111";
        p.AutoScheduleSuccessors = false;
        var s = p.Sheets[0];
        s.Chart.ThemeId = "midnight";
        s.Chart.CustomPalette = [RgbColor.FromHex("#112233"), RgbColor.FromHex("#445566")];
        s.Chart.BackgroundColor = RgbColor.FromHex("#FAFAFA");
        s.Chart.ShowBaseline = true;
        s.Chart.ColorMode = BarColorMode.ByCategory;
        s.Chart.Column(ColumnKeys.Status).Visible = true;
        s.Chart.Column(ColumnKeys.Name).Width = 321;
        s.Tasks[1].Notes = "Line 1\nLine 2 with \"quotes\" and ünïcödé";
        s.Tasks[1].IsCollapsed = true;
        s.Tasks[2].Color = RgbColor.FromHex("#AA3355");
        s.Tasks[0].ManualProgress = true;
        s.Dependencies.Add(new Dependency { PredecessorId = s.Tasks[1].Id, SuccessorId = s.Tasks[2].Id, Type = DependencyType.StartToFinish, Lag = -2 });
        return p;
    }

    [Fact]
    public void Round_trip_preserves_everything()
    {
        var p = RichProject();
        var path = Path.Combine(_dir, "rich.gantt");
        ProjectFileStore.Save(p, path);
        var q = ProjectFileStore.Load(path);

        Assert.Equal(p.Id, q.Id);
        Assert.Equal(p.Name, q.Name);
        Assert.Equal(p.Subtitle, q.Subtitle);
        Assert.Equal(p.Owner, q.Owner);
        Assert.Equal(p.StartDate, q.StartDate);
        Assert.Equal(p.EndDate, q.EndDate);
        Assert.Equal(p.AutoScheduleSuccessors, q.AutoScheduleSuccessors);
        Assert.Equal(p.Calendar.WorkingDaysMask, q.Calendar.WorkingDaysMask);
        Assert.Equal(p.Calendar.DurationMode, q.Calendar.DurationMode);
        Assert.Equal(p.Calendar.NonWorkingDays, q.Calendar.NonWorkingDays);
        Assert.Equal(p.Categories.Select(c => (c.Id, c.Name, c.Color)), q.Categories.Select(c => (c.Id, c.Name, c.Color)));
        Assert.Equal(p.Sheets.Count, q.Sheets.Count);
        for (var i = 0; i < p.Sheets.Count; i++)
        {
            var a = p.Sheets[i];
            var b = q.Sheets[i];
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Tasks.Count, b.Tasks.Count);
            for (var t = 0; t < a.Tasks.Count; t++)
            {
                var x = a.Tasks[t];
                var y = b.Tasks[t];
                Assert.Equal(x.Id, y.Id);
                Assert.Equal(x.Name, y.Name);
                Assert.Equal(x.Kind, y.Kind);
                Assert.Equal(x.Level, y.Level);
                Assert.Equal(x.Start, y.Start);
                Assert.Equal(x.Finish, y.Finish);
                Assert.Equal(x.Progress, y.Progress);
                Assert.Equal(x.Status, y.Status);
                Assert.Equal(x.Priority, y.Priority);
                Assert.Equal(x.CategoryId, y.CategoryId);
                Assert.Equal(x.AssignedTo, y.AssignedTo);
                Assert.Equal(x.Description, y.Description);
                Assert.Equal(x.Notes, y.Notes);
                Assert.Equal(x.Color, y.Color);
                Assert.Equal(x.IsCollapsed, y.IsCollapsed);
                Assert.Equal(x.ManualDates, y.ManualDates);
                Assert.Equal(x.ManualProgress, y.ManualProgress);
                Assert.Equal(x.BaselineStart, y.BaselineStart);
                Assert.Equal(x.BaselineFinish, y.BaselineFinish);
            }
            Assert.Equal(a.Dependencies.Select(d => (d.Id, d.PredecessorId, d.SuccessorId, d.Type, d.Lag)),
                b.Dependencies.Select(d => (d.Id, d.PredecessorId, d.SuccessorId, d.Type, d.Lag)));
            Assert.Equal(a.Chart.ThemeId, b.Chart.ThemeId);
            Assert.Equal(a.Chart.CustomPalette, b.Chart.CustomPalette);
            Assert.Equal(a.Chart.BackgroundColor, b.Chart.BackgroundColor);
            Assert.Equal(a.Chart.ShowBaseline, b.Chart.ShowBaseline);
            Assert.Equal(a.Chart.ColorMode, b.Chart.ColorMode);
            Assert.Equal(a.Chart.Column(ColumnKeys.Name).Width, b.Chart.Column(ColumnKeys.Name).Width);
            Assert.Equal(a.Chart.Column(ColumnKeys.Status).Visible, b.Chart.Column(ColumnKeys.Status).Visible);
        }
    }

    [Fact]
    public void Save_overwrites_atomically_and_leaves_no_temp_files()
    {
        var path = Path.Combine(_dir, "x.gantt");
        var p = ProjectTemplates.Create(ProjectTemplateKind.Academic, "First", new DateOnly(2026, 3, 2));
        ProjectFileStore.Save(p, path);
        p.Name = "Second";
        ProjectFileStore.Save(p, path);
        Assert.Equal("Second", ProjectFileStore.Load(path).Name);
        Assert.Single(Directory.GetFiles(_dir));
        // file is not locked after saving or loading
        File.Delete(path);
    }

    [Fact]
    public void Rejects_non_project_files_with_friendly_errors()
    {
        var text = Path.Combine(_dir, "notes.gantt");
        File.WriteAllText(text, "this is not a database");
        var ex = Assert.Throws<ProjectFileException>(() => ProjectFileStore.Load(text));
        Assert.Contains("notes.gantt", ex.Message);
        Assert.False(ProjectFileStore.LooksLikeProjectFile(text));

        var missing = Assert.Throws<ProjectFileException>(() => ProjectFileStore.Load(Path.Combine(_dir, "nope.gantt")));
        Assert.Contains("could not be found", missing.Message);
    }

    [Fact]
    public void Other_sqlite_databases_are_rejected()
    {
        var path = Path.Combine(_dir, "other.db");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE x(a)";
            cmd.ExecuteNonQuery();
        }
        var ex = Assert.Throws<ProjectFileException>(() => ProjectFileStore.Load(path));
        Assert.Contains("is not a", ex.Message);
    }

    [Fact]
    public void App_database_settings_recents_and_themes()
    {
        var db = new AppDatabase(Path.Combine(_dir, "app"));
        Assert.Equal(new AppSettings(), db.LoadSettings());
        var s = new AppSettings { Theme = AppThemeMode.Dark, DefaultTaskDuration = 3, Export = new ExportDefaults { Dpi = 300 } };
        db.SaveSettings(s);
        var loaded = db.LoadSettings();
        Assert.Equal(AppThemeMode.Dark, loaded.Theme);
        Assert.Equal(3, loaded.DefaultTaskDuration);
        Assert.Equal(300, loaded.Export.Dpi);

        var a = Path.Combine(_dir, "a.gantt");
        var b = Path.Combine(_dir, "b.gantt");
        db.TouchRecentProject(a, "A", DateTime.UtcNow.AddMinutes(-5));
        db.TouchRecentProject(b, "B");
        Assert.Equal(["B", "A"], db.GetRecentProjects().Select(r => r.Name));
        db.SetRecentPinned(a, true);
        Assert.Equal("A", db.GetRecentProjects()[0].Name);
        db.RenameRecentProject(a, Path.Combine(_dir, "c.gantt"), "C");
        Assert.Contains(db.GetRecentProjects(), r => r.Name == "C");
        db.RemoveRecentProject(b);
        Assert.Single(db.GetRecentProjects());

        var theme = BuiltInThemes.Ocean with { Id = "custom-1", Name = "My theme" };
        db.SaveCustomTheme(theme);
        var themes = db.GetCustomThemes();
        Assert.Single(themes);
        Assert.Equal("My theme", themes[0].Name);
        Assert.Equal(theme.Palette, themes[0].Palette);
        Assert.Equal(theme.Surface.Background, themes[0].Surface.Background);
        Assert.False(themes[0].IsBuiltIn);
        db.DeleteCustomTheme("custom-1");
        Assert.Empty(db.GetCustomThemes());
    }

    [Fact]
    public void Damaged_app_database_is_replaced()
    {
        var folder = Path.Combine(_dir, "broken");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "app.db"), "garbage garbage garbage garbage garbage");
        var db = new AppDatabase(folder);
        db.SaveSettings(new AppSettings { DefaultTaskDuration = 7 });
        Assert.Equal(7, db.LoadSettings().DefaultTaskDuration);
    }

    [Fact]
    public void Recovery_offers_copies_from_dead_processes_only()
    {
        var db = new AppDatabase(Path.Combine(_dir, "rec"));
        var store = new RecoveryStore(db);
        var p = ProjectTemplates.Create(ProjectTemplateKind.Production, "Crashy", new DateOnly(2026, 3, 2));
        var docId = Guid.NewGuid();
        var record = store.Write(docId, p, "/somewhere/crashy.gantt");
        Assert.True(File.Exists(record.RecoveryPath));
        Assert.Empty(store.GetOrphaned()); // owned by this live process

        // Simulate a crashed process owning the record.
        db.UpsertRecovery(record with { ProcessId = 999_999, ProcessStartUtc = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        var orphaned = store.GetOrphaned();
        Assert.Single(orphaned);
        Assert.Equal("Crashy", store.Load(orphaned[0]).Name);
        Assert.Equal("/somewhere/crashy.gantt", orphaned[0].OriginalPath);

        store.Discard(docId);
        Assert.Empty(store.GetOrphaned());
        Assert.False(File.Exists(record.RecoveryPath));
    }
}
