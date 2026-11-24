using System.Globalization;
using System.IO.Compression;
using System.Text;
using GanttStudio.Core;
using GanttStudio.Core.Analysis;
using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;
using GanttStudio.Core.Themes;

namespace GanttStudio.Export;

/// <summary>
/// Writes an Excel workbook (Office Open XML) without third-party libraries. Each sheet
/// becomes a worksheet with the task table on the left and a cell-based timeline on the
/// right, where coloured cells form the Gantt bars — the format people already know from
/// spreadsheet plans, but generated and perfectly aligned.
/// </summary>
public static class XlsxExporter
{
    private const int TableColumns = 8; // WBS, Task, Start, Finish, Duration, Progress, Assigned, Status
    private const int HeaderRow = 4;

    private sealed class StyleBook
    {
        private readonly List<string> _fills = ["<fill><patternFill patternType=\"none\"/></fill>", "<fill><patternFill patternType=\"gray125\"/></fill>"];
        private readonly List<string> _xfs = [];
        private readonly Dictionary<string, int> _xfIndex = new();
        private readonly Dictionary<string, int> _fillIndex = new();

        public StyleBook()
        {
            Xf("default", 0, 0, 0, 0);
        }

        public int Fill(RgbColor c)
        {
            var key = c.ToHex();
            if (_fillIndex.TryGetValue(key, out var i)) return i;
            _fills.Add($"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF{c.R:X2}{c.G:X2}{c.B:X2}\"/><bgColor indexed=\"64\"/></patternFill></fill>");
            return _fillIndex[key] = _fills.Count - 1;
        }

        /// <param name="font">0 normal, 1 bold, 2 title, 3 muted, 4 small, 5 bold white</param>
        /// <param name="numFmt">0 general, 164 date, 9 percent</param>
        /// <param name="border">0 none, 1 bottom, 2 thin grid</param>
        public int Xf(string key, int font, int fill, int numFmt, int border, string? alignment = null)
        {
            if (_xfIndex.TryGetValue(key, out var i)) return i;
            var align = alignment is null ? string.Empty : $"<alignment {alignment}/>";
            var applies = $"applyFont=\"1\"{(fill > 0 ? " applyFill=\"1\"" : "")}{(numFmt > 0 ? " applyNumberFormat=\"1\"" : "")}{(border > 0 ? " applyBorder=\"1\"" : "")}{(alignment is null ? "" : " applyAlignment=\"1\"")}";
            _xfs.Add($"<xf numFmtId=\"{numFmt}\" fontId=\"{font}\" fillId=\"{fill}\" borderId=\"{border}\" xfId=\"0\" {applies}>{align}</xf>");
            return _xfIndex[key] = _xfs.Count - 1;
        }

        public string Xml(string dateFormat) => $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
            <numFmts count="1"><numFmt numFmtId="164" formatCode="{Esc(ExcelDateFormat(dateFormat))}"/></numFmts>
            <fonts count="6">
            <font><sz val="10"/><color rgb="FF2B2A28"/><name val="Segoe UI"/><family val="2"/></font>
            <font><b/><sz val="10"/><color rgb="FF2B2A28"/><name val="Segoe UI"/><family val="2"/></font>
            <font><b/><sz val="16"/><color rgb="FF2B2A28"/><name val="Segoe UI"/><family val="2"/></font>
            <font><sz val="10"/><color rgb="FF7A766F"/><name val="Segoe UI"/><family val="2"/></font>
            <font><sz val="8"/><color rgb="FF7A766F"/><name val="Segoe UI"/><family val="2"/></font>
            <font><b/><sz val="8"/><color rgb="FFD9603B"/><name val="Segoe UI"/><family val="2"/></font>
            </fonts>
            <fills count="{_fills.Count}">{string.Concat(_fills)}</fills>
            <borders count="3">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border><left/><right/><top/><bottom style="thin"><color rgb="FFDDD8D0"/></bottom><diagonal/></border>
            <border><left style="hair"><color rgb="FFEFECE7"/></left><right/><top/><bottom style="hair"><color rgb="FFEFECE7"/></bottom><diagonal/></border>
            </borders>
            <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
            <cellXfs count="{_xfs.Count}">{string.Concat(_xfs)}</cellXfs>
            <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """;
    }

    /// <summary>Converts a .NET date format into an Excel number format.</summary>
    internal static string ExcelDateFormat(string netFormat)
    {
        if (string.IsNullOrWhiteSpace(netFormat)) return "dd/mm/yyyy";
        // .NET uses MM for months and mm for minutes; Excel infers months for "mm" next to d/y.
        return netFormat.Replace("MMMM", "mmmm").Replace("MMM", "mmm").Replace("MM", "mm").Replace("M", "m");
    }

    public static void Write(ExportJob job, string path)
    {
        var styles = new StyleBook();
        var sheetXml = new List<(string Name, string Xml)>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in job.Sheets)
            sheetXml.Add((UniqueSheetName(sheet.Name, usedNames), BuildWorksheet(job, sheet, styles)));

        var dateFormat = job.Sheets.FirstOrDefault()?.Chart.DateFormat ?? "dd/MM/yyyy";
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(zip, "[Content_Types].xml", ContentTypes(sheetXml.Count));
        Add(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
            <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/>
            </Relationships>
            """);
        var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        Add(zip, "docProps/core.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
            <dc:title>{Esc(job.Project.Name)}</dc:title><dc:creator>{Esc(job.Project.Owner)}</dc:creator>
            <dcterms:created xsi:type="dcterms:W3CDTF">{now}</dcterms:created><dcterms:modified xsi:type="dcterms:W3CDTF">{now}</dcterms:modified>
            </cp:coreProperties>
            """);
        Add(zip, "docProps/app.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Application>{Esc(AppInfo.Name)}</Application></Properties>
            """);
        var wb = new StringBuilder();
        wb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
        for (var i = 0; i < sheetXml.Count; i++)
            wb.Append($"<sheet name=\"{Esc(sheetXml[i].Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        wb.Append("</sheets></workbook>");
        Add(zip, "xl/workbook.xml", wb.ToString());
        var rels = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (var i = 0; i < sheetXml.Count; i++)
            rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
        rels.Append($"<Relationship Id=\"rId{sheetXml.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
        rels.Append("</Relationships>");
        Add(zip, "xl/_rels/workbook.xml.rels", rels.ToString());
        Add(zip, "xl/styles.xml", styles.Xml(dateFormat));
        for (var i = 0; i < sheetXml.Count; i++) Add(zip, $"xl/worksheets/sheet{i + 1}.xml", sheetXml[i].Xml);
    }

    private static string BuildWorksheet(ExportJob job, Sheet sheet, StyleBook st)
    {
        var analysis = SheetAnalyzer.Analyze(job.Project, sheet, job.Today);
        var theme = ExportComposer.ResolveTheme(job, sheet);
        var include = CsvExporter.IncludedRows(sheet, job.Sheets.Count == 1 ? job.Options.OnlyBlocks : null);
        var rows = sheet.Tasks.Where(t => include.Contains(t.Id)).ToList();
        var scheduled = rows.Where(t => analysis.Get(t.Id)?.HasSchedule ?? true).ToList();

        // Timeline window and granularity
        DateOnly from, to;
        if (job.Options.RangeStart is { } rs && job.Options.RangeEnd is { } re && re >= rs) (from, to) = (rs, re);
        else if (scheduled.Count > 0) (from, to) = (scheduled.Min(t => t.Start), scheduled.Max(t => t.Finish));
        else (from, to) = (job.Today, job.Today.AddDays(30));
        var span = to.DayNumber - from.DayNumber + 1;
        var weekly = span > 120;
        if (weekly)
        {
            from = from.AddDays(-(((int)from.DayOfWeek - (int)job.Project.Calendar.WeekStart + 7) % 7));
            span = to.DayNumber - from.DayNumber + 1;
        }
        var step = weekly ? 7 : 1;
        var periods = Math.Min(1000, (span + step - 1) / step);

        var xTitle = st.Xf("title", 2, 0, 0, 0);
        var xMuted = st.Xf("muted", 3, 0, 0, 0);
        var xHeader = st.Xf("header", 1, 0, 0, 1, "vertical=\"center\"");
        var xHeaderSmall = st.Xf("headerSmall", 4, 0, 0, 1, "horizontal=\"center\" vertical=\"center\"");
        var xHeaderToday = st.Xf("headerToday", 5, 0, 0, 1, "horizontal=\"center\" vertical=\"center\"");
        var xText = st.Xf("text", 0, 0, 0, 0, "vertical=\"center\"");
        var xBold = st.Xf("bold", 1, 0, 0, 0, "vertical=\"center\"");
        var xDate = st.Xf("date", 0, 0, 164, 0, "horizontal=\"left\" vertical=\"center\"");
        var xDateBold = st.Xf("dateBold", 1, 0, 164, 0, "horizontal=\"left\" vertical=\"center\"");
        var xPct = st.Xf("pct", 0, 0, 9, 0, "vertical=\"center\"");
        var xPctBold = st.Xf("pctBold", 1, 0, 9, 0, "vertical=\"center\"");
        var xNum = st.Xf("num", 0, 0, 0, 0, "vertical=\"center\"");
        var xGrid = st.Xf("grid", 0, 0, 0, 2);
        var weekendFill = st.Fill(RgbColor.FromHex("#F4F1EC"));
        var xWeekend = st.Xf("weekend", 0, weekendFill, 0, 2);

        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        sb.Append($"<sheetViews><sheetView workbookViewId=\"0\" showGridLines=\"0\"><pane xSplit=\"2\" ySplit=\"{HeaderRow}\" topLeftCell=\"C{HeaderRow + 1}\" activePane=\"bottomRight\" state=\"frozen\"/></sheetView></sheetViews>");
        sb.Append("<sheetFormatPr defaultRowHeight=\"18\"/>");
        sb.Append("<cols>");
        double[] widths = [7, 38, 12, 12, 9, 9, 16, 13];
        for (var c = 0; c < widths.Length; c++) sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{widths[c].ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
        if (periods > 0) sb.Append($"<col min=\"{TableColumns + 1}\" max=\"{TableColumns + periods}\" width=\"{(weekly ? 4.2 : 3.2).ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>");
        sb.Append("</cols><sheetData>");

        var title = job.Project.Sheets.Count > 1 ? $"{job.Project.Name} — {sheet.Name}" : job.Project.Name;
        sb.Append($"<row r=\"1\" ht=\"26\" customHeight=\"1\">{Str("A1", title, xTitle)}</row>");
        var subtitle = string.IsNullOrWhiteSpace(job.Project.Subtitle) ? $"{analysis.Statistics.PercentComplete:0}% complete" : job.Project.Subtitle;
        sb.Append($"<row r=\"2\">{Str("A2", subtitle, xMuted)}</row>");

        // Header row
        sb.Append($"<row r=\"{HeaderRow}\" ht=\"22\" customHeight=\"1\">");
        string[] heads = ["#", "Task", "Start", "Finish", "Duration", "Progress", "Assigned to", "Status"];
        for (var c = 0; c < heads.Length; c++) sb.Append(Str(Ref(c, HeaderRow), heads[c], xHeader));
        for (var p = 0; p < periods; p++)
        {
            var d = from.AddDays(p * step);
            var label = weekly ? d.ToString("d/M", CultureInfo.InvariantCulture) : d.Day.ToString(CultureInfo.InvariantCulture);
            var isToday = job.Today >= d && job.Today < d.AddDays(step);
            sb.Append(Str(Ref(TableColumns + p, HeaderRow), label, isToday ? xHeaderToday : xHeaderSmall));
        }
        sb.Append("</row>");

        var r = HeaderRow + 1;
        foreach (var t in rows)
        {
            var a = analysis.Get(t.Id);
            var section = t.IsSection || (a?.HasChildren ?? false);
            var has = a?.HasSchedule ?? true;
            var indent = Math.Min(15, t.Level);
            var nameStyle = st.Xf($"name-{section}-{indent}", section ? 1 : 0, 0, 0, 0, $"vertical=\"center\" indent=\"{indent}\"");
            sb.Append($"<row r=\"{r}\">");
            sb.Append(Str(Ref(0, r), a?.Wbs ?? string.Empty, section ? xBold : xText));
            sb.Append(Str(Ref(1, r), t.IsMilestone ? "◆ " + t.Name : t.Name, nameStyle));
            if (has)
            {
                sb.Append(Num(Ref(2, r), Serial(t.Start), section ? xDateBold : xDate));
                sb.Append(Num(Ref(3, r), Serial(t.Finish), section ? xDateBold : xDate));
                sb.Append(Num(Ref(4, r), a?.Duration ?? 0, xNum));
            }
            sb.Append(Num(Ref(5, r), Math.Round(t.Progress) / 100.0, section ? xPctBold : xPct));
            sb.Append(Str(Ref(6, r), t.AssignedTo, xText));
            sb.Append(Str(Ref(7, r), (a?.EffectiveStatus ?? t.Status).ToDisplay(), xText));

            var color = BarColor(job.Project, sheet, t, a, theme);
            for (var p = 0; p < periods; p++)
            {
                var d0 = from.AddDays(p * step);
                var d1 = d0.AddDays(step - 1);
                var active = has && t.Start <= d1 && t.Finish >= d0;
                int xf;
                if (active)
                {
                    var c = section ? color.Darken(0.1) : color;
                    if (!t.IsMilestone && !section && t.Progress < 100)
                    {
                        // Completed part solid, remaining part lighter — progress in cells.
                        var doneUntil = t.Start.AddDays((int)Math.Round((t.Finish.DayNumber - t.Start.DayNumber + 1) * t.Progress / 100.0) - 1);
                        if (d0 > doneUntil) c = c.Mix(RgbColor.White, 0.55);
                    }
                    xf = st.Xf($"bar-{c.ToHex()}", 0, st.Fill(c), 0, 2);
                }
                else xf = !weekly && job.Project.Calendar.IsWeekend(d0) ? xWeekend : xGrid;
                sb.Append($"<c r=\"{Ref(TableColumns + p, r)}\" s=\"{xf}\"/>");
            }
            sb.Append("</row>");
            r++;
        }
        sb.Append("</sheetData>");
        sb.Append("<pageMargins left=\"0.4\" right=\"0.4\" top=\"0.5\" bottom=\"0.5\" header=\"0.3\" footer=\"0.3\"/>");
        sb.Append("<pageSetup orientation=\"landscape\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
        sb.Append("</worksheet>");
        return sb.ToString();
    }

    private static RgbColor BarColor(Project project, Sheet sheet, TaskItem t, TaskAnalysis? a, ChartTheme theme)
    {
        if (t.Color is { } c) return c;
        if (t.IsMilestone) return theme.Milestone;
        if (t.IsSection) return theme.SectionBar;
        var palette = sheet.Chart.CustomPalette is { Count: > 0 } p ? p : theme.Palette;
        return sheet.Chart.ColorMode switch
        {
            BarColorMode.ByCategory => project.FindCategory(t.CategoryId)?.Color ?? RgbColor.FromHex("#A7A29A"),
            BarColorMode.ByStatus => theme.StatusColors[Math.Clamp((int)t.Status, 0, theme.StatusColors.Count - 1)],
            BarColorMode.Single => palette[0],
            _ => palette[(a?.SectionColorIndex ?? 0) % palette.Count],
        };
    }

    /// <summary>Excel serial date (days since 1899-12-30).</summary>
    internal static int Serial(DateOnly d) => d.DayNumber - new DateOnly(1899, 12, 30).DayNumber;

    internal static string ColumnName(int index)
    {
        var sb = new StringBuilder();
        index++;
        while (index > 0)
        {
            var m = (index - 1) % 26;
            sb.Insert(0, (char)('A' + m));
            index = (index - 1) / 26;
        }
        return sb.ToString();
    }

    private static string Ref(int col, int row) => ColumnName(col) + row.ToString(CultureInfo.InvariantCulture);

    private static string Str(string cellRef, string value, int style) =>
        string.IsNullOrEmpty(value) ? $"<c r=\"{cellRef}\" s=\"{style}\"/>" : $"<c r=\"{cellRef}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(value)}</t></is></c>";

    private static string Num(string cellRef, double value, int style) =>
        $"<c r=\"{cellRef}\" s=\"{style}\"><v>{value.ToString(CultureInfo.InvariantCulture)}</v></c>";

    internal static string Esc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default:
                    // Strip characters that are illegal in XML 1.0.
                    if (ch == '\t' || ch == '\n' || ch == '\r' || ch >= 0x20) sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }

    internal static string UniqueSheetName(string name, HashSet<string> used)
    {
        var clean = string.Concat((name ?? "Sheet").Select(c => "[]:*?/\\".Contains(c) ? ' ' : c)).Trim().Trim('\'');
        if (clean.Length == 0) clean = "Sheet";
        if (clean.Length > 31) clean = clean[..31];
        var candidate = clean;
        var n = 2;
        while (!used.Add(candidate))
        {
            var suffix = $" ({n++})";
            candidate = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return candidate;
    }

    private static string ContentTypes(int sheets)
    {
        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/><Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>""");
        for (var i = 1; i <= sheets; i++)
            sb.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        sb.Append("</Types>");
        return sb.ToString();
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(content.TrimStart());
    }
}
