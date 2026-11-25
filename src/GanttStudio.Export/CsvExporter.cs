using System.Globalization;
using System.Text;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;

namespace GanttStudio.Export;

/// <summary>
/// Exports the task list as RFC 4180 CSV (UTF-8 with BOM so Excel detects the encoding).
/// Dates are ISO 8601 so they are unambiguous in every locale.
/// </summary>
public static class CsvExporter
{
    public static void Write(ExportJob job, string path)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        w.Write(Build(job));
    }

    public static string Build(ExportJob job)
    {
        var sb = new StringBuilder();
        var multi = job.Sheets.Count > 1;
        var header = new List<string>();
        if (multi) header.Add("Sheet");
        header.AddRange(["WBS", "Name", "Type", "Level", "Start", "Finish", "Duration", "Progress", "Status", "Priority", "Category", "Assigned to", "Predecessors", "Baseline start", "Baseline finish"]);
        if (job.Options.IncludeNotes) header.AddRange(["Description", "Notes"]);
        AppendRow(sb, header);

        foreach (var sheet in job.Sheets)
        {
            var analysis = SheetAnalyzer.Analyze(job.Project, sheet, job.Today);
            var blocks = job.Sheets.Count == 1 ? job.Options.OnlyBlocks : null;
            var include = IncludedRows(sheet, blocks);
            var predecessors = PredecessorText.FormatAll(sheet, analysis.IdToWbs);
            foreach (var t in sheet.Tasks)
            {
                if (!include.Contains(t.Id)) continue;
                var a = analysis.Get(t.Id);
                var cells = new List<string>();
                if (multi) cells.Add(sheet.Name);
                cells.Add(a?.Wbs ?? string.Empty);
                cells.Add(t.Name);
                cells.Add(t.Kind.ToDisplay());
                cells.Add((t.Level + 1).ToString(CultureInfo.InvariantCulture));
                var scheduled = a?.HasSchedule ?? true;
                cells.Add(scheduled ? Iso(t.Start) : string.Empty);
                cells.Add(scheduled ? Iso(t.Finish) : string.Empty);
                cells.Add(scheduled ? (a?.Duration ?? 0).ToString(CultureInfo.InvariantCulture) : string.Empty);
                cells.Add(Math.Round(t.Progress).ToString(CultureInfo.InvariantCulture) + "%");
                cells.Add((a?.EffectiveStatus ?? t.Status).ToDisplay());
                cells.Add(t.IsSection ? string.Empty : t.Priority.ToDisplay());
                cells.Add(job.Project.FindCategory(t.CategoryId)?.Name ?? string.Empty);
                cells.Add(t.AssignedTo);
                cells.Add(predecessors.GetValueOrDefault(t.Id, string.Empty));
                cells.Add(t.BaselineStart is { } bs ? Iso(bs) : string.Empty);
                cells.Add(t.BaselineFinish is { } bf ? Iso(bf) : string.Empty);
                if (job.Options.IncludeNotes)
                {
                    cells.Add(t.Description);
                    cells.Add(t.Notes);
                }
                AppendRow(sb, cells);
            }
        }
        return sb.ToString();
    }

    internal static HashSet<Guid> IncludedRows(Sheet sheet, IReadOnlySet<Guid>? blocks)
    {
        if (blocks is not { Count: > 0 }) return sheet.Tasks.Select(t => t.Id).ToHashSet();
        var set = new HashSet<Guid>();
        for (var i = 0; i < sheet.Tasks.Count; i++)
        {
            if (!blocks.Contains(sheet.Tasks[i].Id)) continue;
            var end = Core.Outline.OutlineOperations.BlockEnd(sheet.Tasks, i);
            for (var j = i; j < end; j++) set.Add(sheet.Tasks[j].Id);
            foreach (var p in Core.Outline.OutlineOperations.AncestorIndices(sheet.Tasks, i)) set.Add(sheet.Tasks[p].Id);
        }
        return set;
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Escape(string value)
    {
        value ??= string.Empty;
        // Guard against spreadsheet formula injection.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' && !double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    private static void AppendRow(StringBuilder sb, IEnumerable<string> cells)
    {
        sb.AppendJoin(',', cells.Select(Escape));
        sb.Append("\r\n");
    }
}
