# Architecture

## Layers

```
GanttStudio.App (WPF views, controls, platform services)
        │
GanttStudio.ViewModels (MVVM, no WPF types)
        │
 ┌──────┼──────────────┬─────────────────┐
Data  Export ──── Rendering (SkiaSharp)  │
 └──────┴──────────────┴──── Core ◄──────┘
```

Dependencies only point downwards. `Core` has no dependencies at all.

## Core

- **Model** – `Project` → `Sheet` → `TaskItem` / `Dependency`, plus `WorkCalendar`, `Category` and per-sheet `ChartSettings`.
  Rows are stored as a flat list in outline order with a `Level`; the hierarchy is implied, like an outline in a word processor.
  This keeps persistence trivial and makes structural edits easy to reason about. `OutlineOperations.Normalize` repairs any inconsistency.
- **Dates** – everything uses `DateOnly` with inclusive finish dates. There is no time-of-day or time-zone anywhere in the schedule,
  which removes the classic off-by-one-day errors. `WorkCalendar` converts between dates and durations in working or calendar days.
- **Scheduling** – `ScheduleEngine` rolls up section dates/progress and (optionally) pushes successors so every dependency holds.
  `DependencyRules` defines the four link types (milestones are instantaneous), `DependencyGraph` prevents cycles including those
  created through section hierarchies, and `CriticalPath` computes total float.
- **Analysis** – `SheetAnalyzer` produces derived data (outline numbers, overdue/critical flags, issues, statistics). It is never stored.
- **Documents** – `ProjectDocument.Execute` is the only way to change a project. It snapshots the model for undo, applies the change,
  repairs duplicate row ids, recalculates the schedule and raises `Changed`. Rapid edits with the same key (e.g. dragging a slider)
  merge into one undo step. Each user action is exactly one undo step (tested for every kind of edit).
  `Version` counts every change, `ContentVersion` only content changes: zoom, widths and collapsing are view changes, so the
  cached analysis survives them, and layout-only changes just redraw.
- **Lookups** – `Sheet.Find`/`IndexOf` use an id → position index that verifies itself on every lookup (O(1)) and rebuilds when stale,
  because many operations edit `Sheet.Tasks` directly.

## Rendering

`GanttRenderer` draws the timeline onto any `SKCanvas`: the editor (via `SkiaHost`, a WriteableBitmap at the monitor's real DPI),
PNG/JPEG bitmaps, the SVG canvas and the PDF document. What you see in the editor is exactly what is exported.
`ChartGeometry` is shared by drawing and hit-testing so clicks always land where things are drawn. Only visible rows and dates are visited.

## Persistence

A `.gantt` file is a self-contained SQLite database (journal mode DELETE, so there are no side files). Saving writes a temporary
file, checks it (`PRAGMA quick_check` and a row count) and only then swaps it in with `File.Replace`, so an interrupted or bad
write can't cost the previous version. The file carries an application id and a format version for forward compatibility.
Loading runs `OutlineOperations.Normalize`, which repairs levels, out-of-range dates and progress, and invalid links.

`BackupStore` keeps previous versions: before a save replaces a project file, the old file is copied to
`Backups/<project id>/` (at most every 10 minutes, newest 5 kept). They are opened as new, unsaved projects.

`app.db` in `%LOCALAPPDATA%\Gantt Studio` holds settings, recent projects, custom themes and crash-recovery records. While a project has
unsaved changes, autosave writes a recovery copy; copies left by a process that is no longer running are offered on the next start.

## View-models

Slow work runs through `IBackgroundRunner` (thread pool in the app, inline in tests): saving and autosave write a snapshot
taken on the UI thread, so editing continues and edits made meanwhile stay unsaved; a semaphore stops file writes from
overlapping. Opening loads, repairs and schedules the project off the UI thread; exports work on a cloned project.
Failures go to `IDiagnostics` (the log file in the app); users get a short message without technical detail.

The **tutorial engine** (`ViewModels/Tutorial`) is plain view-model code. A `TutorialDefinition` is a list of steps; a step names
the control to highlight (a `TutorialTarget` key set in XAML), and optionally a condition (`IsDone`) that is checked against
the application state a few times a second, plus a "Do it for me" action. Tutorials that change things run on the example
project; the first-chart tutorial only ever offers to delete a project created while it was running. In the app,
`TutorialOverlay` draws a light dim with a hole and a ring over the target and positions the step card beside it; nothing
in the overlay takes clicks except the card.

View-models depend on small service interfaces (`IDialogService`, `IFileDialogService`, `IUiDispatcher`, `ITimerFactory`, …) and never
on WPF. The whole editing workflow is therefore tested on any OS with fake services (see `tests/GanttStudio.Tests/ViewModels`).

`SheetViewModel.Refresh` rebuilds analysis, chart model and row view-models from the document; row view-models are reused by id and
the visible collection is patched with move/insert/remove so the table keeps its scroll position and editing state.

## WPF application

- `Themes/` – colour tokens (light and dark dictionaries with identical keys, swapped at runtime), icons, control templates.
- `SheetEditorView` – a `DataGrid` and the `GanttChartControl` share one vertical scroll position (pixel scrolling, equal viewports),
  so every row lines up with its bar. Cell edits commit through `TemplateEditColumn`.
- `MainToolbar` – the one command toolbar; `Ui.IsCompact` (inherited) hides labels on narrow windows.
- `PanelResizer` – drag handles that resize the side panels (widths are remembered in settings).
- `tools/check_resources.py` – verifies every resource key referenced in XAML and code exists (missing `StaticResource` keys are the most
  common cause of WPF start-up crashes), flags `Visibility`/`IsEnabled` bindings on elements that also set `DataContext`
  (they silently bind to the wrong object), and runs in CI.
- `--smoke-test <folder>` – an unattended end-to-end run used by CI: it drives the main workflows and the tutorial, fails on any
  visible button whose command binding resolved to nothing, tries several window sizes and captures screenshots of every screen.
