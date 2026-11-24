using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using GanttStudio.Core.Model;
using GanttStudio.Core.Templates;
using GanttStudio.Export;
using SkiaSharp;

namespace GanttStudio.Tests.Export;

public sealed class ExportTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 24);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gs-export-" + Guid.NewGuid().ToString("N"));

    public ExportTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* ignore */ }
    }

    private static Project Sample() => ProjectTemplates.CreateSample(Today);

    private string Out(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Png_resolution_scales_with_dpi()
    {
        var p = Sample();
        var job96 = ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Png, Dpi = 96 }, Today);
        var job192 = ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Png, Dpi = 192 }, Today);
        Exporter.Export(job96, Out("a.png"));
        Exporter.Export(job192, Out("b.png"));
        using var a = SKBitmap.Decode(Out("a.png"));
        using var b = SKBitmap.Decode(Out("b.png"));
        Assert.True(a.Width > 600);
        Assert.InRange(b.Width, a.Width * 2 - 2, a.Width * 2 + 2);
        Assert.InRange(b.Height, a.Height * 2 - 2, a.Height * 2 + 2);
    }

    [Fact]
    public void Transparent_png_and_opaque_jpeg()
    {
        var p = Sample();
        Exporter.Export(ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Png, Dpi = 96, Background = ExportBackground.Transparent }, Today), Out("t.png"));
        using (var t = SKBitmap.Decode(Out("t.png")))
            Assert.Equal(0, t.GetPixel(2, 2).Alpha);
        Exporter.Export(ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Jpeg, Dpi = 96, Background = ExportBackground.Transparent }, Today), Out("t.jpg"));
        using var j = SKBitmap.Decode(Out("t.jpg"));
        Assert.Equal(255, j.GetPixel(2, 2).Alpha);
        Assert.True(j.GetPixel(2, 2).Red > 240);
    }

    [Fact]
    public void All_sheets_as_images_writes_one_file_per_sheet()
    {
        var p = Sample();
        var result = Exporter.Export(ExportJob.For(p, null, new ExportOptions { Format = ExportFormat.Png, Dpi = 96, Scope = ExportScope.AllSheets }, Today), Out("plan.png"));
        Assert.Equal(2, result.Files.Count);
        Assert.All(result.Files, f => Assert.True(File.Exists(f)));
        Assert.Contains(result.Files, f => f.EndsWith("plan - Tooling detail.png"));
    }

    [Fact]
    public void Svg_is_well_formed_vector_with_text()
    {
        var p = Sample();
        Exporter.Export(ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Svg }, Today), Out("x.svg"));
        var doc = XDocument.Load(Out("x.svg"));
        Assert.Equal("svg", doc.Root!.Name.LocalName);
        var xml = File.ReadAllText(Out("x.svg"));
        Assert.Contains("<text", xml);
        Assert.Contains("path", xml);
    }

    [Fact]
    public void Pdf_has_expected_pages()
    {
        var p = Sample();
        // Make the plan long enough to need pagination.
        var sheet = p.Sheets[0];
        for (var i = 0; i < 120; i++)
            sheet.Tasks.Add(new TaskItem { Name = $"Extra {i}", Level = 1, Start = Today, Finish = Today.AddDays(3) });
        var job = ExportJob.For(p, sheet, new ExportOptions { Format = ExportFormat.Pdf, IncludeNotes = true, PageSize = PageSizeKind.A4, Landscape = true }, Today);
        var pages = ExportComposer.ComposePaged(job);
        Assert.True(pages.Count >= 4);
        Exporter.Export(job, Out("x.pdf"));
        var bytes = File.ReadAllBytes(Out("x.pdf"));
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.All(pages, pg =>
        {
            Assert.Equal(841.89f, pg.Width, 1);
            using var bmp = Exporter.RenderBitmap(pg, 0.5f);
        });
    }

    [Fact]
    public void Portrait_and_page_sizes()
    {
        var p = Sample();
        var pages = ExportComposer.ComposePaged(ExportJob.For(p, p.Sheets[0], new ExportOptions { PageSize = PageSizeKind.Letter, Landscape = false }, Today));
        Assert.Equal(612f, pages[0].Width, 1);
        Assert.Equal(792f, pages[0].Height, 1);
    }

    [Fact]
    public void Date_range_filters_rows()
    {
        var p = Sample();
        var s = p.Sheets[0];
        var start = s.Tasks.First(t => t.Name == "Main assembly").Start;
        var job = ExportJob.For(p, s, new ExportOptions { RangeStart = start, RangeEnd = start.AddDays(3) }, Today);
        var layout = ExportComposer.Layout(job, s, true);
        Assert.Contains(layout.Model.Rows, r => r.Name == "Main assembly");
        Assert.Contains(layout.Model.Rows, r => r.Name == "Assembly"); // parent section kept
        Assert.DoesNotContain(layout.Model.Rows, r => r.Name == "Creating the moulds");
        Assert.Equal(start, layout.RangeStart);
    }

    [Fact]
    public void Csv_escapes_and_guards_formulas()
    {
        Assert.Equal("\"a,b\"", CsvExporter.Escape("a,b"));
        Assert.Equal("\"say \"\"hi\"\"\"", CsvExporter.Escape("say \"hi\""));
        Assert.Equal("'=SUM(A1)", CsvExporter.Escape("=SUM(A1)"));
        Assert.Equal("-5", CsvExporter.Escape("-5"));
        var p = Sample();
        p.Sheets[0].Tasks[1].Name = "Moulds, phase \"A\"";
        var csv = CsvExporter.Build(ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Csv, IncludeNotes = true }, Today));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("WBS,Name,Type", lines[0]);
        Assert.Equal(p.Sheets[0].Tasks.Count + 1, lines.Length);
        Assert.Contains("\"Moulds, phase \"\"A\"\"\"", csv);
        Exporter.Export(ExportJob.For(p, p.Sheets[0], new ExportOptions { Format = ExportFormat.Csv }, Today), Out("x.csv"));
        var raw = File.ReadAllBytes(Out("x.csv"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, raw[..3]);
    }

    [Fact]
    public void Xlsx_package_is_valid_open_xml()
    {
        var p = Sample();
        p.Sheets[1].Name = "Tooling: detail/[draft]";
        Exporter.Export(ExportJob.For(p, null, new ExportOptions { Format = ExportFormat.Xlsx, Scope = ExportScope.AllSheets }, Today), Out("x.xlsx"));
        using var zip = ZipFile.OpenRead(Out("x.xlsx"));
        string[] required = ["[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml"];
        foreach (var name in required) Assert.NotNull(zip.GetEntry(name));
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels")))
        {
            using var s = e.Open();
            XDocument.Load(s); // throws if malformed
        }
        using var wb = zip.GetEntry("xl/workbook.xml")!.Open();
        var names = XDocument.Load(wb).Descendants().Where(x => x.Name.LocalName == "sheet").Select(x => (string)x.Attribute("name")!).ToList();
        Assert.Equal(["Production plan", "Tooling  detail  draft"], names);
        using var sheet1 = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var sx = XDocument.Load(sheet1).ToString();
        Assert.Contains("Creating the moulds", sx);
        // styles: cellXfs count attribute matches number of xf elements
        using var st = zip.GetEntry("xl/styles.xml")!.Open();
        var styles = XDocument.Load(st);
        var cellXfs = styles.Descendants().First(x => x.Name.LocalName == "cellXfs");
        Assert.Equal((int)cellXfs.Attribute("count")!, cellXfs.Elements().Count());
        var fills = styles.Descendants().First(x => x.Name.LocalName == "fills");
        Assert.Equal((int)fills.Attribute("count")!, fills.Elements().Count());
    }

    [Fact]
    public void Xlsx_helpers()
    {
        Assert.Equal("A", XlsxExporter.ColumnName(0));
        Assert.Equal("Z", XlsxExporter.ColumnName(25));
        Assert.Equal("AA", XlsxExporter.ColumnName(26));
        Assert.Equal("AMJ", XlsxExporter.ColumnName(1023));
        Assert.Equal(46350, XlsxExporter.Serial(new DateOnly(2026, 11, 24)));
        Assert.Equal("dd/mm/yyyy", XlsxExporter.ExcelDateFormat("dd/MM/yyyy"));
        Assert.Equal("d mmm yyyy", XlsxExporter.ExcelDateFormat("d MMM yyyy"));
        Assert.Equal("a &amp; b", XlsxExporter.Esc("a & b\u0001"));
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Plan", XlsxExporter.UniqueSheetName("Plan", used));
        Assert.Equal("plan (2)", XlsxExporter.UniqueSheetName("plan", used));
        Assert.Equal(31, XlsxExporter.UniqueSheetName(new string('x', 40), used).Length);
    }

    [Fact]
    public void Selected_sections_only()
    {
        var p = Sample();
        var s = p.Sheets[0];
        var assembly = s.Tasks.First(t => t.Name == "Assembly").Id;
        var csv = CsvExporter.Build(ExportJob.For(p, s, new ExportOptions { OnlyBlocks = new HashSet<Guid> { assembly } }, Today));
        Assert.Equal(5, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length); // header + section + 3
    }

    [Fact]
    public void Huge_raster_is_clamped()
    {
        var page = new ExportPage { Width = 40000, Height = 10000, SheetName = "x" };
        var scale = Exporter.SafeScale(page, 4);
        Assert.True(page.Width * scale <= Exporter.MaxPixelsPerSide + 1);
        Assert.True((double)page.Width * scale * page.Height * scale <= Exporter.MaxTotalPixels * 1.01);
    }
}
