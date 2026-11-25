using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;
using GanttStudio.Core.Scheduling;

namespace GanttStudio.Rendering;

/// <summary>Options controlling which rows end up in a <see cref="ChartModel"/>.</summary>
public sealed record ChartBuildOptions
{
    /// <summary>Hide children of collapsed sections (editor). Exports usually expand everything.</summary>
    public bool RespectCollapsed { get; init; } = true;

    /// <summary>When set, only these rows are included (search/filter results).</summary>
    public IReadOnlySet<Guid>? VisibleIds { get; init; }

    /// <summary>When set, only these top-level blocks (and their descendants) are included (export selected sections).</summary>
    public IReadOnlySet<Guid>? OnlyBlocks { get; init; }

    public DateOnly? Today { get; init; }
}

/// <summary>Turns the document model plus its analysis into a render-ready <see cref="ChartModel"/>.</summary>
public static class ChartModelBuilder
{
    public static ChartModel Build(Project project, Sheet sheet, SheetAnalysis analysis, ChartStyle style, ChartBuildOptions? options = null)
    {
        options ??= new ChartBuildOptions();
        var tasks = sheet.Tasks;
        var settings = sheet.Chart;
        var include = new bool[tasks.Count];

        // 1) block filter (export selected sections)
        if (options.OnlyBlocks is { Count: > 0 } blocks)
        {
            for (var i = 0; i < tasks.Count; i++)
            {
                if (!blocks.Contains(tasks[i].Id)) continue;
                var end = OutlineOperations.BlockEnd(tasks, i);
                for (var j = i; j < end; j++) include[j] = true;
                foreach (var a in OutlineOperations.AncestorIndices(tasks, i)) include[a] = true;
            }
        }
        else Array.Fill(include, true);

        // 2) text/status filter
        if (options.VisibleIds is { } visible)
            for (var i = 0; i < tasks.Count; i++)
                include[i] &= visible.Contains(tasks[i].Id);

        // 3) collapsed sections
        if (options.RespectCollapsed)
        {
            var i = 0;
            while (i < tasks.Count)
            {
                if (tasks[i].IsCollapsed && OutlineOperations.HasChildren(tasks, i))
                {
                    var end = OutlineOperations.BlockEnd(tasks, i);
                    for (var j = i + 1; j < end; j++) include[j] = false;
                    i = end;
                }
                else i++;
            }
        }

        // Colour inheritance: nearest ancestor (or self) with an explicit colour.
        var inherited = new RgbColor?[tasks.Count];
        for (var i = 0; i < tasks.Count; i++)
        {
            if (tasks[i].Color is { } own) inherited[i] = own;
            else
            {
                var p = OutlineOperations.ParentIndex(tasks, i);
                inherited[i] = p >= 0 ? inherited[p] : null;
            }
        }

        var rows = new List<ChartRow>(tasks.Count);
        var predecessors = PredecessorText.FormatAll(sheet, analysis.IdToWbs);
        for (var i = 0; i < tasks.Count; i++)
        {
            if (!include[i]) continue;
            var t = tasks[i];
            var a = analysis.Get(t.Id);
            var category = project.FindCategory(t.CategoryId);
            rows.Add(new ChartRow
            {
                Id = t.Id,
                Name = t.Name,
                Wbs = a?.Wbs ?? string.Empty,
                Kind = t.Kind,
                Level = t.Level,
                HasChildren = a?.HasChildren ?? false,
                IsCollapsed = t.IsCollapsed,
                HasSchedule = a?.HasSchedule ?? true,
                Start = t.Start,
                Finish = t.Finish,
                Progress = t.Progress,
                Color = ResolveColor(t, a, category, inherited[i], settings.ColorMode, style),
                IsCritical = a?.IsCritical ?? false,
                IsOverdue = a?.IsOverdue ?? false,
                HasViolation = a?.HasViolation ?? false,
                BaselineStart = t.BaselineStart,
                BaselineFinish = t.BaselineFinish,
                Duration = a?.Duration ?? 0,
                AssignedTo = t.AssignedTo,
                StatusText = (a?.EffectiveStatus ?? t.Status).ToDisplay(),
                PriorityText = t.IsSection ? string.Empty : t.Priority.ToDisplay(),
                CategoryName = category?.Name ?? string.Empty,
                Predecessors = predecessors.GetValueOrDefault(t.Id, string.Empty),
                Description = t.Description,
                Notes = t.Notes,
            });
        }

        var included = rows.Select(r => r.Id).ToHashSet();
        var links = new List<ChartLink>();
        foreach (var d in sheet.Dependencies)
        {
            if (!included.Contains(d.PredecessorId) || !included.Contains(d.SuccessorId)) continue;
            var pa = analysis.Get(d.PredecessorId);
            var sa = analysis.Get(d.SuccessorId);
            links.Add(new ChartLink
            {
                Id = d.Id,
                From = d.PredecessorId,
                To = d.SuccessorId,
                Type = d.Type,
                Violated = analysis.ViolatedDependencies.Contains(d.Id),
                Critical = pa is { IsCritical: true } && sa is { IsCritical: true },
            });
        }

        return new ChartModel
        {
            Rows = rows,
            Links = links,
            Calendar = project.Calendar,
            Today = options.Today ?? DateOnly.FromDateTime(DateTime.Now),
            Settings = settings,
            Style = style,
            Title = project.Name,
            Subtitle = project.Subtitle,
        };
    }

    private static RgbColor ResolveColor(TaskItem t, TaskAnalysis? a, Category? category, RgbColor? inherited, BarColorMode mode, ChartStyle style)
    {
        if (t.Color is { } own) return own;
        if (t.IsMilestone) return style.Theme.Milestone;
        if (t.IsSection) return inherited ?? style.Theme.SectionBar;
        return mode switch
        {
            BarColorMode.ByCategory => category?.Color ?? RgbColor.FromHex("#A7A29A"),
            BarColorMode.ByStatus => style.Theme.StatusColors.Count > 0
                ? style.Theme.StatusColors[Math.Clamp((int)(a?.EffectiveStatus ?? t.Status), 0, style.Theme.StatusColors.Count - 1)]
                : style.PaletteColor(0),
            BarColorMode.Single => style.PaletteColor(0),
            _ => inherited ?? style.PaletteColor(a?.SectionColorIndex ?? 0),
        };
    }
}
