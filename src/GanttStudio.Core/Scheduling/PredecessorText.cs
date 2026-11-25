using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GanttStudio.Core.Model;

namespace GanttStudio.Core.Scheduling;

/// <summary>
/// Converts between dependency lists and the compact text used in the Predecessors
/// column, e.g. "1.2, 3FS+2, 4SS-1d". Rows are referenced by their outline number.
/// </summary>
public static partial class PredecessorText
{
    [GeneratedRegex(@"^(?<wbs>\d+(?:\.\d+)*)\s*(?<type>FS|SS|FF|SF)?\s*(?:(?<sign>[+-])\s*(?<lag>\d+)\s*(?:d|days?)?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ItemRegex();

    public sealed record Entry(Guid PredecessorId, DependencyType Type, int Lag);

    public static string Format(Sheet sheet, Guid successorId, IReadOnlyDictionary<Guid, string> wbs) =>
        Format(sheet.Dependencies.Where(d => d.SuccessorId == successorId), wbs);

    /// <summary>
    /// Formats every row's predecessors in one pass (id → text, rows without links are absent).
    /// Use this when formatting many rows: it avoids scanning all links once per row.
    /// </summary>
    public static Dictionary<Guid, string> FormatAll(Sheet sheet, IReadOnlyDictionary<Guid, string> wbs)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var group in sheet.Dependencies.GroupBy(d => d.SuccessorId))
        {
            var text = Format(group, wbs);
            if (text.Length > 0) result[group.Key] = text;
        }
        return result;
    }

    private static string Format(IEnumerable<Dependency> incoming, IReadOnlyDictionary<Guid, string> wbs)
    {
        var sb = new StringBuilder();
        foreach (var d in incoming)
        {
            if (!wbs.TryGetValue(d.PredecessorId, out var number)) continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(number);
            if (d.Type != DependencyType.FinishToStart || d.Lag != 0) sb.Append(d.Type.ToCode());
            if (d.Lag != 0) sb.Append(d.Lag > 0 ? "+" : "-").Append(Math.Abs(d.Lag).ToString(CultureInfo.InvariantCulture)).Append('d');
        }
        return sb.ToString();
    }

    /// <summary>Parses the text. On failure <paramref name="error"/> describes the problem.</summary>
    public static bool TryParse(string? text, IReadOnlyDictionary<string, Guid> wbsToId, out List<Entry> entries, out string? error)
    {
        entries = [];
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        foreach (var raw in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = ItemRegex().Match(raw);
            if (!m.Success)
            {
                error = $"'{raw}' is not a valid predecessor. Use an outline number such as 1.2, optionally followed by FS, SS, FF or SF and a lag like +2d.";
                return false;
            }
            var number = m.Groups["wbs"].Value;
            if (!wbsToId.TryGetValue(number, out var id))
            {
                error = $"There is no row numbered {number}.";
                return false;
            }
            var type = m.Groups["type"].Success
                ? m.Groups["type"].Value.ToUpperInvariant() switch
                {
                    "SS" => DependencyType.StartToStart,
                    "FF" => DependencyType.FinishToFinish,
                    "SF" => DependencyType.StartToFinish,
                    _ => DependencyType.FinishToStart,
                }
                : DependencyType.FinishToStart;
            var lag = m.Groups["lag"].Success ? int.Parse(m.Groups["lag"].Value, CultureInfo.InvariantCulture) : 0;
            if (m.Groups["sign"].Value == "-") lag = -lag;
            if (entries.Any(e => e.PredecessorId == id))
            {
                error = $"Row {number} is listed more than once.";
                return false;
            }
            entries.Add(new Entry(id, type, lag));
        }
        return true;
    }
}
