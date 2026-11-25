# Gantt Studio

A Windows desktop application for creating, customising and exporting Gantt charts.

Create a project, add sections and tasks, enter their dates, and each task appears as a bar on the timeline. Group work into nested sections, link tasks, compare progress with a saved baseline, and export the chart as a PDF, an image or a spreadsheet.

## Download and run

Download `GanttStudio.exe` from the latest release and run it. It is a single self-contained file: no installer and no separate .NET runtime are needed (Windows 10 or 11, 64-bit). The file is not code-signed, so Windows may ask you to confirm the first time you run it (More info → Run anyway).

New to Gantt charts? The start screen offers a five-minute guided tutorial that builds a first chart with you. All tutorials are in **Help → Tutorials**.

Projects are saved as single `.gantt` files that you can copy to another computer like any other document.

## Features

**Learning**
- Guided tutorials that point at the real controls and wait while you try each step, with Back, Next, Skip, Restart and "Do it for me"
- "Create your first Gantt chart" walkthrough, plus short tutorials on the window layout, editing tasks, chart appearance and exporting
- An example project to explore (opened unsaved, clearly marked)

**Planning**
- Sections, subsections, tasks and milestones with automatic outline numbering (1, 1.1, 1.1.1…)
- Indent, outdent, drag-and-drop reordering, collapse and expand, duplicate, copy and paste
- Start and finish dates, durations in working or calendar days, progress, status, priority, category, assignee, description and notes
- Flexible date entry: `24/11/2026`, `3 Apr`, `2026-04-03`, `today`, `+5`, `-2w`, or a calendar picker
- Sections take their dates and progress from their tasks, with optional manual overrides
- Quick add: type `Survey site, 3d` and press Enter

**Scheduling**
- Finish-to-start, start-to-start, finish-to-finish and start-to-finish links with lag or lead
- Circular links are prevented, including cycles through sections
- Optional automatic rescheduling of linked tasks when a task moves
- Link conflicts, double-booked people and out-of-range dates are listed for review
- Critical path, baselines and planned-versus-actual progress
- Project calendar with working days, holidays and shutdowns

**The chart**
- Drag bars to move them, drag either end to change dates, drag from a bar's end to another bar to link them
- Zoom from days to years (Ctrl + mouse wheel zooms around the pointer); fit to project; go to today
- Weekend and holiday shading, grid lines, today line
- Eight built-in themes plus your own; colour bars by section, category or status, or individually
- Light and dark application themes, presentation mode and full-screen chart

**Export and print**
- PDF with title, legend, notes, page numbers, page size and orientation
- PNG and JPEG up to 600 DPI, SVG
- Excel workbook with a colour-coded timeline, and CSV
- Export a sheet, all sheets, selected sections or a date range, with a preview
- Printing through the standard Windows print dialog

**Looking after your work**
- Saving, opening and exporting run in the background, so the window stays responsive
- Each saved file is checked before it replaces the previous one; an interrupted save never damages the existing file
- Previous versions are kept automatically (File → Open a previous version)
- Autosave and recovery after an unexpected exit
- Undo and redo for every edit, one step per action
- Problems are written to a log file (in the settings folder) without technical details in the way

## Performance

Measured with `tests/GanttStudio.Tests/Performance/PerformanceBenchmarks.cs` on generated plans with sections, subsections, milestones and links. Figures are from a fast desktop CPU; expect a budget laptop to take roughly three to five times as long.

| Rows | Move a bar (full update) | Zoom step | Draw the visible chart | Save | Open |
|---:|---:|---:|---:|---:|---:|
| 100 | 4 ms | under 1 ms | 2 ms | 8 ms | 2 ms |
| 500 | 18 ms | under 1 ms | 2 ms | 15 ms | 7 ms |
| 1,000 | 15 ms | under 1 ms | 2 ms | 24 ms | 14 ms |
| 2,000 | 45 ms | under 1 ms | 2 ms | 40 ms | 15 ms |

Drawing only covers the visible rows, so it doesn't depend on the size of the project. Editing gets slower as projects grow, because every edit re-checks the whole schedule (dates, links and the critical path). Plans of up to about 1,000 rows feel immediate on modest hardware. A few thousand rows still work, with a short pause after each edit.

## Building from source

Requirements: .NET 10 SDK. The application targets Windows (WPF); the libraries and tests are cross-platform.

```bash
dotnet build GanttStudio.slnx
dotnet test tests/GanttStudio.Tests
dotnet publish src/GanttStudio.App/GanttStudio.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o artifacts/publish
```

The Windows app can also be built on Linux or macOS (`EnableWindowsTargeting` is set).

CI runs on Windows for every push. It builds, runs the unit tests and a XAML resource check, then runs an automated smoke test that launches the real application. The smoke test drives the main workflows, goes through the tutorial, exports every format, checks for buttons with no command behind them and saves screenshots.

## Project structure

| Project | Purpose |
| --- | --- |
| `GanttStudio.Core` | Domain model, working calendar, outline operations, scheduling engine, dependencies, critical path, undo/redo document |
| `GanttStudio.Data` | `.gantt` project files (SQLite), application database (settings, recent projects, custom themes), crash recovery, previous versions |
| `GanttStudio.Rendering` | SkiaSharp chart renderer, timeline scale, hit testing, shared by the editor and every export |
| `GanttStudio.Export` | Page composition and PNG, JPEG, SVG, PDF, XLSX and CSV writers |
| `GanttStudio.ViewModels` | MVVM view-models and the tutorial engine, free of WPF types so they can be tested anywhere |
| `GanttStudio.App` | WPF views, design system, custom controls, tutorial overlay and platform services |
| `GanttStudio.Tests` | Unit, workflow, stability, tutorial and performance tests |

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for details.

## Renaming the application

The product name lives in two places: `ProductDisplayName` / `AppExecutableName` in `Directory.Build.props`, and the constants in `src/GanttStudio.Core/AppInfo.cs` (display name, storage folder and file extension).

## Licence

Gantt Studio is free to use for any purpose, including work and client projects, and you may copy, change and share it. **Selling it is not allowed**: nobody may sell Gantt Studio, or charge for a product or service that is mainly Gantt Studio. To ask for permission, get in touch through this repository.

Formally, it is released under the [MIT licence with the Commons Clause](LICENSE). This makes it *source-available* rather than "open source" in the strict sense, because that term requires allowing commercial sale.

It includes third-party components under their own licences; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The same list is in the application under **Help → About and credits**.
