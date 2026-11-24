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
  recalculates the schedule and raises `Changed`. Rapid edits with the same key (e.g. dragging a slider) merge into one undo step.

## Rendering

`GanttRenderer` draws the timeline onto any `SKCanvas`: the editor (via `SkiaHost`, a WriteableBitmap at the monitor's real DPI),
PNG/JPEG bitmaps, the SVG canvas and the PDF document. What you see in the editor is exactly what is exported.
`ChartGeometry` is shared by drawing and hit-testing so clicks always land where things are drawn. Only visible rows and dates are visited.

## Persistence

A `.gantt` file is a self-contained SQLite database (journal mode DELETE, so there are no side files). Saving writes a temporary
file and swaps it in with `File.Replace`, so an interrupted save can't corrupt the previous version. The file carries an
application id and a format version for forward compatibility.

`app.db` in `%LOCALAPPDATA%\Gantt Studio` holds settings, recent projects, custom themes and crash-recovery records. While a project has
unsaved changes, autosave writes a recovery copy; copies left by a process that is no longer running are offered on the next start.

## View-models

View-models depend on small service interfaces (`IDialogService`, `IFileDialogService`, `IUiDispatcher`, `ITimerFactory`, …) and never
on WPF. The whole editing workflow is therefore tested on any OS with fake services (see `tests/GanttStudio.Tests/ViewModels`).

`SheetViewModel.Refresh` rebuilds analysis, chart model and row view-models from the document; row view-models are reused by id and
the visible collection is patched with move/insert/remove so the table keeps its scroll position and editing state.

## WPF application

- `Themes/` – colour tokens (light and dark dictionaries with identical keys, swapped at runtime), icons, control templates.
- `SheetEditorView` – a `DataGrid` and the `GanttChartControl` share one vertical scroll position (pixel scrolling, equal viewports),
  so every row lines up with its bar. Cell edits commit through `TemplateEditColumn`.
- `tools/check_resources.py` – verifies every resource key referenced in XAML and code exists (missing `StaticResource` keys are the most
  common cause of WPF start-up crashes), runs in CI.
- `--smoke-test <folder>` – an unattended end-to-end run used by CI that captures screenshots of every screen.
