# Gantt Studio

A Windows desktop application for planning projects as clear, well-structured Gantt charts — and exporting them as polished documents.

Create a project, add sections and tasks, type in dates, and the chart draws itself. Organise work into nested sections, link tasks with dependencies, track progress against a baseline, then export a presentation-ready PDF, image or spreadsheet.

## Download and run

Download `GanttStudio.exe` from the latest release and run it. It is a single, self-contained executable — no installer and no separate .NET runtime are needed (Windows 10 or 11, 64-bit).

Projects are saved as single `.gantt` files. Copy them to another computer like any other document.

## Features

**Planning**
- Sections, subsections and tasks with unlimited nesting and automatic outline numbering (1, 1.1, 1.1.1…)
- Indent, outdent, move up/down, drag-and-drop reordering, collapse and expand, duplicate, copy and paste
- Start and finish dates, durations in working or calendar days, progress, status, priority, category, assignee, description and notes
- Forgiving date entry: `24/11/2026`, `3 Apr`, `2026-04-03`, `today`, `+5`, `-2w`, or pick from a calendar
- Sections roll up their dates and duration-weighted progress automatically, with optional manual overrides
- Milestones as zero-duration diamond markers with their own colour, description and notes
- Quick add: type `Survey site, 3d` and press Enter

**Scheduling**
- Finish-to-start, start-to-start, finish-to-finish and start-to-finish dependencies with lag or lead
- Circular dependencies are prevented — including cycles through section hierarchies
- Optional automatic rescheduling of successors when a predecessor moves
- Dependency violations, resource double-booking and out-of-range dates are flagged for review
- Critical path, baselines and planned-versus-actual progress
- Project calendar with working days, holidays and shutdowns

**The chart**
- Drag bars to move them, drag either end to change dates, drag from a bar's connector to another bar to link them
- Ctrl+mouse-wheel zoom around the pointer, from days to years; fit-to-project and go-to-today
- Weekend and holiday shading, grid lines, today line, month and year separators
- Eight built-in themes plus your own saved themes; colour bars by section, category or status
- Light and dark application themes, presentation mode and full-screen chart view

**Export and print**
- PDF with title block, legend, notes appendix, footer with page numbers, page size and orientation
- PNG and JPEG up to 600 DPI, SVG vector images
- Excel workbook with a colour-coded timeline grid, and CSV
- Export a sheet, all sheets, selected sections or a date range, with a live preview
- Print through the standard Windows print dialog

**Reliability**
- Atomic saves (a crash mid-save can never damage your file), autosave and crash recovery
- Unlimited-feeling undo and redo for every edit
- Recent projects, pinning, rename, duplicate and delete

## Building from source

Requirements: .NET 10 SDK. The application targets Windows (WPF); the libraries and tests are cross-platform.

```bash
dotnet build GanttStudio.slnx
dotnet test tests/GanttStudio.Tests
dotnet publish src/GanttStudio.App/GanttStudio.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o artifacts/publish
```

The Windows app can also be built on Linux or macOS (`EnableWindowsTargeting` is set).

CI runs on Windows for every push: build, unit tests, a resource-reference check, and an automated smoke test that launches the real application, drives the main workflows, exports every format and captures screenshots.

## Project structure

| Project | Purpose |
| --- | --- |
| `GanttStudio.Core` | Domain model, working calendar, outline operations, scheduling engine, dependencies, critical path, undo/redo document |
| `GanttStudio.Data` | `.gantt` project files (SQLite), application database (settings, recent projects, custom themes), crash recovery |
| `GanttStudio.Rendering` | SkiaSharp chart renderer, timeline scale, hit testing — shared by the editor and every export |
| `GanttStudio.Export` | Page composition and PNG, JPEG, SVG, PDF, XLSX and CSV writers |
| `GanttStudio.ViewModels` | MVVM view-models, free of WPF types so they can be tested anywhere |
| `GanttStudio.App` | WPF views, design system, custom controls and platform services |
| `GanttStudio.Tests` | Unit and workflow tests |

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for details.

## Renaming the application

The product name lives in two places: `ProductDisplayName` / `AppExecutableName` in `Directory.Build.props`, and the constants in `src/GanttStudio.Core/AppInfo.cs` (display name, storage folder and file extension).
