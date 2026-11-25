## Gantt Studio 1.1.1

**Licence change.** Gantt Studio is now released under the MIT licence with the Commons Clause:

- Free to use for any purpose, including work and client projects.
- Free to copy, change and share.
- Not allowed: selling Gantt Studio, or charging for a product or service that is mainly Gantt Studio. To ask for permission, get in touch through the project's GitHub page.

Help → About and credits explains this in plain words. Nothing else changed since 1.1.0.

**Download:** `GanttStudio.exe` runs as-is on 64-bit Windows 10 or 11, with no installation or .NET runtime required.

---

## Gantt Studio 1.1.0

A redesign of the main window, a guided tutorial for new users, and work on reliability and speed.

**Learning**
- New "Create your first Gantt chart" tutorial: it points at the real controls, waits while you try each step and can do a step for you. At the end you can keep or delete the project it made.
- Short tutorials on the window layout, editing tasks, chart appearance and exporting, in Help → Tutorials.
- The example project is clearly marked and never saved unless you choose to.

**Interface**
- One toolbar with the everyday commands, grouped; on narrow windows it shows icons only.
- The project panel and the properties panel can be resized, and remember their widths.
- The properties panel puts dates, colour, description and links first; less common details fold away.
- The status bar shows the project, sheet, task count, selection, timeline scale and save state.
- The task table no longer cuts a column in half, and leaves more room for the timeline.
- The statistics card has been removed from the project panel; counts are in the status bar.

**Reliability**
- Saving, opening and exporting happen in the background.
- Every saved file is checked before it replaces the previous one, and previous versions are kept (Open → Open a previous version).
- Fixed: quick add with a duration ("Survey, 3d") took two undo steps.
- Damaged or unusual values in project files are repaired when opening.
- Clearer error messages, with details written to a log file.

**Speed**
- Zooming and resizing columns no longer recalculate the plan; editing large plans is several times faster.

**Credits and licence**
- Help → About and credits lists the source code, the licence and the third-party software the application is built with.

**Download:** `GanttStudio.exe` runs as-is on 64-bit Windows 10 or 11, with no installation or .NET runtime required.
