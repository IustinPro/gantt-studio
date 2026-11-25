using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GanttStudio.App.Infrastructure;
using GanttStudio.App.Services;
using GanttStudio.App.Views.Dialogs;
using GanttStudio.Core.Model;
using GanttStudio.Core.Settings;
using GanttStudio.Core.Templates;
using GanttStudio.Data;
using GanttStudio.Export;
using GanttStudio.ViewModels.Dialogs;
using GanttStudio.ViewModels.Editor;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.App.Smoke;

/// <summary>
/// Automated end-to-end check used by CI (run the app with --smoke-test &lt;folder&gt;).
/// Drives the real UI through the main workflows, captures screenshots of every major
/// screen and dialog, exports every format, and exits with code 0 on success or 1 on failure.
/// </summary>
/// <summary>Collects WPF data-binding errors during the smoke run (they are otherwise silent).</summary>
internal sealed class BindingErrorListener : TraceListener
{
    public static readonly BindingErrorListener Instance = new();
    private readonly Dictionary<string, int> _errors = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> Errors => _errors;

    public static void Attach()
    {
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(Instance);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
    }

    public override void Write(string? message) { }

    public override void WriteLine(string? message)
    {
        if (string.IsNullOrEmpty(message)) return;
        // Keep the useful part: the property path and the target element, not the object ids.
        var key = System.Text.RegularExpressions.Regex.Replace(message, @"HashCode=\d+", "HashCode=…");
        _errors[key] = _errors.GetValueOrDefault(key) + 1;
    }
}

internal static class SmokeTest
{
    private static string _dir = string.Empty;
    private static readonly List<string> Failures = [];
    private static StreamWriter? _log;

    public static void Start(MainWindow window, MainViewModel main, string dir)
    {
        BindingErrorListener.Attach();
        _dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(_dir);
        _log = new StreamWriter(Path.Combine(_dir, "smoke.log")) { AutoFlush = true };
        window.Dispatcher.BeginInvoke(async () => await RunAsync(window, main), DispatcherPriority.ApplicationIdle);
    }

    public static void Fail(Exception ex)
    {
        Failures.Add(ex.ToString());
        Write("FAILURE: " + ex);
    }

    private static void Write(string line)
    {
        _log?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
        Log.Info("[smoke] " + line);
    }

    private static async Task Step(string name, Func<Task> action)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await action();
            Write($"OK   {name} ({sw.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex)
        {
            Write($"FAIL {name}");
            Fail(ex);
        }
    }

    private static async Task Idle(int ms = 350)
    {
        await Task.Delay(ms);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Shot(Visual visual, string name)
    {
        var element = visual as FrameworkElement;
        var w = element?.ActualWidth ?? 0;
        var h = element?.ActualHeight ?? 0;
        if (w < 1 || h < 1) throw new InvalidOperationException($"{name}: nothing to capture ({w}x{h}).");
        var dpi = VisualTreeHelper.GetDpi(visual);
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(Path.Combine(_dir, name + ".png"));
        encoder.Save(fs);
    }

    private static Visual Root(Window w) => (Visual)VisualTreeHelper.GetChild(w, 0);

    /// <summary>
    /// Fails if a visible button has a Command binding that resolved to nothing: such a button
    /// looks usable but does nothing when clicked.
    /// </summary>
    private static void CheckNoDeadButtons(DependencyObject root, string where)
    {
        var dead = new List<string>();
        void Walk(DependencyObject d)
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase b && b.IsVisible &&
                BindingOperations.GetBindingExpression(b, System.Windows.Controls.Primitives.ButtonBase.CommandProperty) is not null && b.Command is null)
                dead.Add(b.ToolTip?.ToString() ?? b.Content?.ToString() ?? b.Name);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(root);
        if (dead.Count > 0) throw new InvalidOperationException($"Buttons with no command on {where}: {string.Join(" | ", dead)}");
    }

    /// <summary>Forces every application resource to load so a broken one is reported by key.</summary>
    private static void CheckAllResources(string label)
    {
        var failures = new List<string>();
        var count = 0;
        void Visit(ResourceDictionary d, string source)
        {
            foreach (var key in d.Keys.Cast<object>().ToList())
            {
                count++;
                try
                {
                    _ = d[key];
                }
                catch (Exception ex)
                {
                    var inner = ex;
                    while (inner.InnerException is not null) inner = inner.InnerException;
                    failures.Add($"{source}: {key} -> {ex.GetType().Name}: {ex.Message} / {inner.Message}");
                }
            }
            foreach (var m in d.MergedDictionaries) Visit(m, m.Source?.OriginalString ?? "(merged)");
        }
        Visit(Application.Current.Resources, "App.xaml");
        Write($"     {count} resources checked ({label}), {failures.Count} failed");
        foreach (var f in failures) Write("     RESOURCE " + f);
        if (failures.Count > 0) throw new InvalidOperationException($"{failures.Count} resource(s) failed to load ({label}).");
    }

    private static async Task ShowDialog(Window owner, object vm, string name)
    {
        var window = WpfDialogService.CreateWindow(vm) ?? throw new InvalidOperationException($"No window for {vm.GetType().Name}");
        window.DataContext = vm;
        window.Owner = owner;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.Show();
        await Idle(700);
        Shot(Root(window), name);
        window.Close();
        await Idle(150);
    }

    private static async Task RunAsync(MainWindow window, MainViewModel main)
    {
        Write($"Smoke test started. OS: {Environment.OSVersion}, .NET {Environment.Version}");
        window.WindowState = WindowState.Normal;
        window.Width = Math.Min(1600, SystemParameters.WorkArea.Width - 40);
        window.Height = Math.Min(1000, SystemParameters.WorkArea.Height - 40);
        window.Left = 20;
        window.Top = 20;
        await Idle(800);

        await Step("resources (light)", async () => { CheckAllResources("light"); await Idle(50); });

        await Step("start screen", async () =>
        {
            await Idle();
            Shot(Root(window), "01-start");
            CheckNoDeadButtons(window, "the start screen");
        });

        await Step("open sample", async () =>
        {
            main.OpenSample();
            await Idle(900);
            if (main.Workspace?.ActiveSheet is null) throw new InvalidOperationException("Sample did not open.");
            Shot(Root(window), "02-workspace");
            CheckNoDeadButtons(window, "the workspace");
        });

        var ws = main.Workspace!;
        SheetViewModel Sheet() => main.Workspace!.ActiveSheet!;

        await Step("select task + properties", async () =>
        {
            var sheet = Sheet();
            sheet.Select(sheet.Rows[3].Id);
            main.ShowInspector(InspectorTab.Task);
            await Idle(600);
            Shot(Root(window), "03-task-properties");
        });

        await Step("format panel", async () =>
        {
            main.ShowInspector(InspectorTab.Format);
            await Idle(600);
            Shot(Root(window), "04-format-panel");
            main.ShowInspector(InspectorTab.Task);
        });

        await Step("zoom levels", async () =>
        {
            var sheet = Sheet();
            foreach (var z in new[] { "Days", "Months", "Quarters" })
            {
                sheet.ZoomTo(z);
                sheet.GoToToday();
                await Idle(400);
                Shot(Root(window), $"05-zoom-{z.ToLowerInvariant()}");
            }
            sheet.FitToProject();
            await Idle(400);
            Shot(Root(window), "06-fit-project");
        });

        await Step("editing", async () =>
        {
            var sheet = Sheet();
            sheet.ClearSelection();
            sheet.AddSection();
            await Idle(500);
            window.WorkspaceEditor().CommitPendingEditIfOutside(window);
            sheet.PrimaryRow!.Name = "Commissioning";
            sheet.AddTask();
            await Idle(600);
            Shot(Root(window), "07-inline-editing");
            sheet.PrimaryRow!.Name = "Site acceptance test";
            sheet.PrimaryRow!.DurationText = "4d";
            sheet.QuickAdd("Handover documents, 2d");
            sheet.AddMilestone();
            sheet.PrimaryRow!.Name = "Line signed off";
            var rows = sheet.Rows.Where(r => r.Name is "Site acceptance test" or "Handover documents" or "Line signed off").Select(r => r.Id).ToList();
            sheet.SelectMany(rows);
            sheet.LinkTasks();
            sheet.Select(rows[0]);
            sheet.Outdent();
            sheet.Indent();
            await Idle(500);
            Shot(Root(window), "08-after-edits");
            main.UndoCommand.Execute(null);
            main.RedoCommand.Execute(null);
            if (!main.Workspace!.IsDirty) throw new InvalidOperationException("Edits did not mark the project as changed.");
        });

        await Step("critical path and baseline", async () =>
        {
            var sheet = Sheet();
            sheet.Format.ShowCriticalPath = true;
            sheet.Format.ShowBaseline = true;
            sheet.FitToProject();
            await Idle(500);
            Shot(Root(window), "09-critical-baseline");
            sheet.Format.ShowCriticalPath = false;
        });

        await Step("filter", async () =>
        {
            var sheet = Sheet();
            sheet.SearchText = "inspection";
            await Idle(600);
            Shot(Root(window), "10-search");
            sheet.ClearFilter();
        });

        await Step("second sheet", async () =>
        {
            ws.Activate(ws.Sheets[1].Id);
            await Idle(600);
            Shot(Root(window), "11-second-sheet");
            ws.Activate(ws.Sheets[0].Id);
        });

        await Step("presentation mode", async () =>
        {
            main.IsPresentationMode = true;
            await Idle(600);
            Shot(Root(window), "12-presentation");
            CheckNoDeadButtons(window, "presentation mode");
            main.IsPresentationMode = false;
            await Idle(300);
        });

        await Step("dark theme", async () =>
        {
            main.ApplySettings(main.Settings with { Theme = AppThemeMode.Dark });
            await Idle(800);
            CheckAllResources("dark");
            Shot(Root(window), "13-dark");
            main.ShowInspector(InspectorTab.Format);
            await Idle(400);
            Shot(Root(window), "14-dark-format");
            main.ShowInspector(InspectorTab.Task);
            await ShowDialog(window, new ExportViewModel(main, ws, false), "15-dark-export-dialog");
            main.ApplySettings(main.Settings with { Theme = AppThemeMode.Light });
            await Idle(500);
        });

        await Step("dialogs", async () =>
        {
            await ShowDialog(window, new NewProjectViewModel(main, ProjectTemplateKind.Production), "20-dialog-new-project");
            await ShowDialog(window, new SettingsViewModel(main), "21-dialog-settings");
            await ShowDialog(window, new ProjectSettingsViewModel(ws), "22-dialog-project-settings");
            using (var export = new ExportViewModel(main, ws, false)) await ShowDialog(window, export, "23-dialog-export");
            using (var png = new ExportViewModel(main, ws, false) { Format = ExportFormat.Png })
            {
                png.UpdatePreviewNow();
                await ShowDialog(window, png, "24-dialog-export-png");
            }
            using (var print = new ExportViewModel(main, ws, true)) await ShowDialog(window, print, "25-dialog-print-preview");
            var find = new FindReplaceViewModel(ws) { FindText = "inspection" };
            find.FindCommand.Execute(null);
            await ShowDialog(window, find, "26-dialog-find-replace");
            await ShowDialog(window, new RenameProjectViewModel("Production line refit", null), "27-dialog-rename");
            await ShowDialog(window, new AboutViewModel(main.Services.Shell) { DataFolder = main.Services.Database.Folder }, "28-dialog-about");
            await ShowDialog(window, new LearnViewModel(main), "28-dialog-learn");
            await ShowDialog(window, new ShortcutsViewModel(), "29-dialog-shortcuts");
            var msg = new MessageDialog("Unsaved changes", "Do you want to save the changes to “Production line refit”?", MessageKind.Info,
                [new("Don't save", "Btn.Secondary"), new("Cancel", "Btn.Secondary", IsCancel: true), new("Save", "Btn.Primary", IsDefault: true)]) { Owner = window };
            msg.Show();
            await Idle(500);
            Shot(Root(msg), "30-dialog-message");
            msg.Close();
        });

        await Step("exports", async () =>
        {
            var exports = Path.Combine(_dir, "exports");
            Directory.CreateDirectory(exports);
            foreach (var format in Enum.GetValues<ExportFormat>())
            {
                var job = ExportJob.For(ws.Document.Project, Sheet().Sheet, new ExportOptions { Format = format, Dpi = 150, IncludeNotes = true }, main.Services.Clock.Today, main.FindTheme);
                var result = Exporter.Export(job, Path.Combine(exports, "sample" + Exporter.Extension(format)));
                foreach (var f in result.Files)
                    if (!File.Exists(f) || new FileInfo(f).Length == 0) throw new InvalidOperationException($"Export {format} produced no data.");
            }
            await Idle(100);
        });

        await Step("save and reopen", async () =>
        {
            var path = Path.Combine(_dir, "Smoke project.gantt");
            ProjectFileStore.Save(ws.Document.Project, path);
            ws.Document.MarkSaved(path);
            var count = Sheet().Sheet.Tasks.Count;
            main.CloseWorkspace(force: true);
            await Idle(300);
            await main.OpenPathAsync(path);
            await Idle(700);
            if (main.Workspace?.ActiveSheet?.Sheet.Tasks.Count != count) throw new InvalidOperationException("Reopened project differs.");
            Shot(Root(window), "40-reopened");
        });

        await Step("first-chart tutorial", async () =>
        {
            main.CloseWorkspace(force: true);
            await Idle(300);
            var t = main.Tutorial;
            t.Start(GanttStudio.ViewModels.Tutorial.TutorialLibrary.FirstChart);
            await Idle(600);
            Shot(Root(window), "50-tutorial-welcome");
            t.Next();
            await Idle(600);
            Shot(Root(window), "51-tutorial-new-project");
            var shots = new Dictionary<string, string>
            {
                ["AddSection"] = "52-tutorial-section",
                ["QuickAdd"] = "53-tutorial-quick-add",
                ["InspectorSchedule"] = "54-tutorial-dates",
                ["FormatThemes"] = "55-tutorial-theme",
                ["Export"] = "56-tutorial-export",
            };
            for (var guard = 0; !t.IsComplete && guard < 40; guard++)
            {
                if (t.Step?.Target is { } key && shots.Remove(key, out var shot))
                {
                    await Idle(500);
                    Shot(Root(window), shot);
                }
                if (t.Step?.Target == "Export")
                {
                    // The Export dialog isn't interactive here: export directly, as the dialog would.
                    var job = ExportJob.For(main.Workspace!.Document.Project.Clone(), null, new ExportOptions { Format = ExportFormat.Png }, main.Services.Clock.Today, id => main.FindTheme(id));
                    if (!await main.ExportInBackgroundAsync(job, Path.Combine(_dir, "tutorial-chart.png"))) throw new InvalidOperationException("Tutorial export failed.");
                    await Idle(300);
                    continue;
                }
                var index = t.StepIndex;
                if (t.CanDoItForMe)
                {
                    t.DoItForMe();
                    await Idle(250);
                    if (t.StepIndex != index) continue;
                    if (t.IsWaiting) throw new InvalidOperationException($"Tutorial step '{t.Step?.Title}' was not completed by 'Do it for me'.");
                }
                t.Next();
                await Idle(250);
            }
            if (!t.IsComplete) throw new InvalidOperationException("The tutorial did not finish.");
            await Idle(500);
            Shot(Root(window), "57-tutorial-done");
            var created = main.Workspace?.FilePath ?? throw new InvalidOperationException("The tutorial project is not open.");
            if (main.Workspace!.Document.Project.Sheets[0].Tasks.Count(x => !x.IsSection) < 4) throw new InvalidOperationException("The tutorial chart is incomplete.");
            t.DeleteCreatedProjectCommand.Execute(null);
            await Idle(400);
            if (File.Exists(created)) throw new InvalidOperationException("The tutorial project was not deleted.");
            if (t.IsActive) throw new InvalidOperationException("The tutorial did not close.");

            // A tour over the example project.
            t.Start(GanttStudio.ViewModels.Tutorial.TutorialLibrary.GettingStarted);
            t.Next();
            await Idle(600);
            Shot(Root(window), "58-tour-toolbar");
            t.Next();
            t.Next();
            await Idle(600);
            Shot(Root(window), "59-tour-table");
            t.Close();
        });

        await Step("window sizes", async () =>
        {
            main.OpenSample();
            await Idle(400);
            var state = window.WindowState;
            window.WindowState = WindowState.Normal;
            foreach (var (w, h) in new[] { (1366, 768), (1024, 700) })
            {
                window.Width = w;
                window.Height = h;
                window.Left = 0;
                window.Top = 0;
                await Idle(700);
                Shot(Root(window), $"60-size-{w}x{h}");
                CheckNoDeadButtons(window, $"a {w}x{h} window");
            }
            window.WindowState = state;
            await Idle(400);
        });

        await Step("large project performance", async () =>
        {
            var p = ProjectTemplates.Create(ProjectTemplateKind.Blank, "Large plan", main.Services.Clock.Today);
            var sheet = p.Sheets[0];
            var start = main.Services.Clock.Today;
            for (var s = 0; s < 100; s++)
            {
                sheet.Tasks.Add(new TaskItem { Name = $"Phase {s + 1}", Kind = TaskKind.Section, Level = 0, Start = start, Finish = start });
                for (var t = 0; t < 19; t++)
                {
                    var ts = start.AddDays(s * 7 + t * 2);
                    sheet.Tasks.Add(new TaskItem { Name = $"Task {s + 1}.{t + 1}", Level = 1, Start = ts, Finish = ts.AddDays(4), Progress = (t * 7) % 100 });
                }
            }
            for (var i = 2; i < sheet.Tasks.Count; i += 3)
                if (!sheet.Tasks[i].IsSection && !sheet.Tasks[i - 1].IsSection)
                    sheet.Dependencies.Add(new Dependency { PredecessorId = sheet.Tasks[i - 1].Id, SuccessorId = sheet.Tasks[i].Id });
            var path = Path.Combine(_dir, "Large.gantt");
            ProjectFileStore.Save(p, path);
            main.CloseWorkspace(force: true);
            var sw = Stopwatch.StartNew();
            await main.OpenPathAsync(path);
            Write($"     opened 2000-row project in {sw.ElapsedMilliseconds} ms (loaded in the background)");
            await Idle(300);
            var vm = Sheet();
            sw.Restart();
            vm.Select(vm.Rows[50].Id);
            vm.MoveBars(vm.Rows[50].Id, 3);
            Write($"     edit + refresh of 2000 rows took {sw.ElapsedMilliseconds} ms");
            sw.Restart();
            for (var i = 0; i < 20; i++)
            {
                vm.ZoomIn();
                await Dispatcher.Yield(DispatcherPriority.Render);
            }
            Write($"     20 zoom steps with redraw took {sw.ElapsedMilliseconds} ms");
            await Idle(400);
            Shot(Root(window), "41-large-project");
        });

        var bindingErrors = BindingErrorListener.Instance.Errors;
        Write($"Binding errors: {bindingErrors.Count} distinct");
        foreach (var (message, count) in bindingErrors.OrderByDescending(e => e.Value).Take(60))
            Write($"  [{count}x] {message}");
        // A binding error means a control is silently not connected to its data (e.g. a button with
        // no command, or a banner that never hides), so any binding error fails the run.
        if (bindingErrors.Count > 0) Failures.Add($"{bindingErrors.Count} distinct binding errors");
        Write(Failures.Count == 0 ? "SMOKE TEST PASSED" : $"SMOKE TEST FAILED ({Failures.Count} failures)");
        _log?.Flush();
        Application.Current.Shutdown(Failures.Count == 0 ? 0 : 1);
    }
}

/// <summary>Non-blocking dialog answers for the unattended smoke test.</summary>
internal sealed class SmokeDialogService : IDialogService
{
    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info) => Log.Info($"[smoke] message: {title}: {message}");
    public bool Confirm(string title, string message, string confirmText = "OK", bool destructive = false) => true;
    public SaveChangesChoice AskSaveChanges(string projectName) => SaveChangesChoice.DontSave;
    public string? Prompt(string title, string label, string initialValue, Func<string, string?>? validate = null) => initialValue;
    public bool ShowDialog(object viewModel) => false;
}
