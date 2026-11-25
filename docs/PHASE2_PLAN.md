# Phase 2: audit and implementation plan

Scope: refine the existing application (interface, wording, stability, performance, onboarding).
Nothing is rebuilt from scratch; working components stay unless there is a measured reason.

## 1. Audit

### Architecture (unchanged, sound)

| Layer | Project | Notes |
|---|---|---|
| Domain | `GanttStudio.Core` | Model, calendar, outline operations, scheduling, critical path, analysis, undo (`ProjectDocument`) |
| Storage | `GanttStudio.Data` | `.gantt` = single SQLite file, atomic save (temp + replace), app database, recovery copies |
| Rendering | `GanttStudio.Rendering` | One SkiaSharp renderer for the editor and every export; viewport-culled |
| Export | `GanttStudio.Export` | PDF, PNG, JPEG, SVG, XLSX, CSV, print pages |
| View-models | `GanttStudio.ViewModels` | WPF-free, unit-tested on Linux |
| UI | `GanttStudio.App` | WPF views, controls, themes, dialogs, smoke test |

The separation is good and stays. Problems found are local, not architectural.

### Interface

- Two stacked 46 px bars: a title bar with file commands, then a sheet toolbar with editing commands.
  Add task, section and milestone live in the second bar, Settings in the window corner.
  Together with the quick-add bar (44 px) and status bar (28 px), about 165 px of the height is chrome.
- The sidebar ends in an "Overview" statistics card (percent complete, dates, counts, badges).
  That is a dashboard element, which the brief asks to avoid.
- Sidebar and properties panel can be hidden but not resized.
- The status bar exists but repeats statistics; it lacks the sheet name and selection details.
- The properties panel already covers name, type, dates, duration, progress, status, priority,
  category, assignee, colour, description, notes and dependencies. The pieces are fine; the layout needs tightening.
- The quick-add bar repeats instructions in a long caption.

### Wording

A full search found no AI references, slogans, placeholder text or TODOs. The start-screen tagline is
replaced with the plainer "Create and customise Gantt charts." and every visible string is reviewed again
during the redesign.

### Stability

- Saving, autosave (recovery copies) and opening run synchronously on the UI thread. That's fast on a
  local disk (about 20 ms for 1,000 tasks) but can freeze on slow or network drives.
- Some failures are swallowed without logging (recent-list updates, theme loading). The view-model layer
  has no access to the log.
- The unexpected-error dialog shows the raw exception message and gives no way to reach the log.
- Undo is snapshot-based (whole project per step), so restores are always consistent. Kept.

### Performance (measured: `tests/GanttStudio.Tests/Performance/PerformanceBenchmarks.cs`)

On the development machine (a fast server CPU; expect a budget laptop to be several times slower):

| rows | drag a bar | rename | zoom step | undo+redo | render viewport | save |
|---:|---:|---:|---:|---:|---:|---:|
| 100 | 4 ms | 4 ms | 3 ms | 7 ms | 1.6 ms | 6 ms |
| 500 | 25 ms | 19 ms | 13 ms | 21 ms | 1.7 ms | 12 ms |
| 1,000 | 48 ms | 45 ms | 25 ms | 51 ms | 1.7 ms | 21 ms |
| 2,000 | 182 ms | 128 ms | 86 ms | 179 ms | 1.7 ms | 31 ms |

- Drawing is already culled to the visible rows and doesn't depend on project size.
- The editing pipeline grows faster than linearly (2× rows ≈ 4× time): `Sheet.Find` is a linear scan
  called once per row during refresh, scheduling and model building (O(n²)).
- Zooming, resizing a column or collapsing a section is a view-only change, but it bumps the
  document version. That throws away the cached analysis and rebuilds every row.
- Every edit rebuilds every row view-model, the issue list and the chart model.

## 2. Plan (in order, building and testing after each step)

### A. Interface redesign
Files: `MainWindow.xaml(.cs)`, `Views/WorkspaceView.xaml(.cs)`, `Views/SheetEditorView.xaml(.cs)`,
`Views/InspectorView.xaml`, `Views/StartView.xaml`, `Themes/*.xaml`, `Shell/WorkspaceViewModel.cs`,
`Shell/MainViewModel.cs`, `Core/Settings/AppSettings.cs`.

1. Slim title bar (icon, project · sheet, save state, window buttons).
2. One command toolbar, grouped as File (new, open, save) · Edit (undo, redo) · Insert (task, section,
   milestone) · Structure (indent, outdent, link, delete) · View (zoom, fit, today, search) ·
   Output (export, print) · Format, Settings, Help.
3. Sidebar: project and sheets only. The statistics card is removed (its useful bits move to the
   status bar). Sheet actions get a visible "…" menu as well as the context menu. Resizable, with the width remembered.
4. Properties panel: resizable, width remembered, tighter layout. With nothing selected it shows the chart's settings.
5. Status bar: project · sheet · task count · selection summary · issues · zoom · save state.
6. Quick-add bar slimmed; the explanations move to the tutorial and tooltips.

### B. Stability
Files: `Shell/MainViewModel.cs`, `Data/*`, `ViewModels/Services/AppServices.cs` (+ log service),
`App.xaml.cs`, `Infrastructure/Log.cs`.

1. Save, autosave and open run in the background on a snapshot. Edits made during a save keep the project marked as unsaved.
   Saves can't overlap.
2. A diagnostics service for the view-model layer. Every caught failure is logged; nothing is swallowed silently.
3. A friendlier error dialog with "Open log folder"; full details only in the log.
4. Extra tests around save/load, recovery, sheet/project switching and undo for every edit type.

### C. Performance
Files: `Core/Model/Sheet.cs`, `Core/Documents/ProjectDocument.cs`, `Core/Scheduling/*`,
`Rendering/ChartModelBuilder.cs`, `ViewModels/Editor/SheetViewModel.cs`.

1. Indexed task lookup (removes the O(n²) paths).
2. Separate content and view versions. View-only changes redraw without re-analysing or rebuilding rows.
3. Re-measure with the benchmark and record the results honestly in the docs.

### D. Tutorial and learning
New: `ViewModels/Tutorial/*` (engine, steps, tested), `App/Controls/TutorialOverlay`,
`App/Views/Dialogs/LearnDialog`, `App/Views/Dialogs/CreditsDialog`, target markers on existing controls.

1. Learn window (Help menu, start screen, F1 area): Getting started, Create your first Gantt chart,
   Editing tasks, Customising appearance, Exporting a chart. Plus the example project and shortcuts.
2. An overlay that highlights the real control, with a small step card (step x of y, Back, Next,
   Skip, Restart). It never blocks the rest of the window.
3. Action steps wait for the real action (e.g. a section appears). "Do it for me" is always available.
4. The first-chart walkthrough creates its own project and never touches existing ones.
   It ends with a short message and keep/delete options.
5. The example project is clearly labelled and opens unsaved.
6. Credits (repository link, third-party components and licences) in Help → About.

### E. Regression
Unit tests, the extended Windows smoke test (including the tutorial end to end and several window
sizes), and screenshot review.
