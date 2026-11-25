using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Model;
using GanttStudio.Core.Settings;
using GanttStudio.Core.Themes;
using GanttStudio.Export;
using GanttStudio.ViewModels.Editor;
using GanttStudio.Rendering;
using GanttStudio.ViewModels.Infrastructure;
using GanttStudio.ViewModels.Services;
using GanttStudio.ViewModels.Shell;
using SkiaSharp;

namespace GanttStudio.ViewModels.Dialogs;

public sealed partial class SectionChoice(Guid id, string label) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isIncluded = true;
}

/// <summary>Export and print preview: options on the left, a live preview on the right.</summary>
public sealed partial class ExportViewModel : DialogViewModel, IDisposable
{
    private readonly MainViewModel _main;
    private readonly WorkspaceViewModel _ws;
    private IUiTimer? _debounce;
    private IReadOnlyList<ExportPage> _pages = [];
    private bool _initialising = true;

    public ExportViewModel(MainViewModel main, WorkspaceViewModel ws, bool printMode)
    {
        _main = main;
        _ws = ws;
        IsPrintMode = printMode;
        var d = main.Settings.Export;
        _format = printMode ? ExportFormat.Pdf : Enum.TryParse<ExportFormat>(d.Format, true, out var f) ? f : ExportFormat.Pdf;
        _dpi = d.Dpi;
        _pageSize = Enum.TryParse<PageSizeKind>(d.PageSize, true, out var ps) ? ps : PageSizeKind.A4;
        _landscape = d.Landscape;
        _includeLegend = d.IncludeLegend;
        _includeFooter = d.IncludeFooter;
        _includeTitle = d.IncludeTitle;
        _includeNotes = d.IncludeNotes;
        _includeTable = d.IncludeTable;
        _background = d.Background switch
        {
            "white" => ExportBackground.White,
            "transparent" => ExportBackground.Transparent,
            "custom" => ExportBackground.Custom,
            _ => ExportBackground.Theme,
        };
        _customBackground = d.CustomBackground ?? "#FFFFFF";
        var project = ws.Document.Project;
        _documentTitle = project.Name;
        _subtitle = project.Subtitle;
        var sheet = ws.ActiveSheet!.Sheet;
        _themeId = sheet.Chart.ThemeId;
        var span = ws.ActiveSheet.Chart.DateSpan();
        _rangeStart = (span?.Start ?? main.Services.Clock.Today).ToDateTime(TimeOnly.MinValue);
        _rangeEnd = (span?.Finish ?? main.Services.Clock.Today.AddDays(30)).ToDateTime(TimeOnly.MinValue);
        var analysis = ws.Document.GetAnalysis(sheet);
        foreach (var t in sheet.Tasks.Where(t => t.Level == 0))
        {
            var s = new SectionChoice(t.Id, $"{analysis.IdToWbs.GetValueOrDefault(t.Id, "")}   {t.Name}");
            s.PropertyChanged += (_, _) => SchedulePreview();
            Sections.Add(s);
        }
        _initialising = false;
        SchedulePreview(immediate: true);
    }

    public override string Title => IsPrintMode ? "Print preview" : "Export";
    public override string AcceptText => IsPrintMode ? "Print…" : "Export…";
    public bool IsPrintMode { get; }

    // ------------------------------------------------------------------ choices

    public IReadOnlyList<Choice<ExportFormat>> Formats { get; } =
    [
        new(ExportFormat.Pdf, "PDF document"),
        new(ExportFormat.Png, "PNG image"),
        new(ExportFormat.Jpeg, "JPEG image"),
        new(ExportFormat.Svg, "SVG vector image"),
        new(ExportFormat.Xlsx, "Excel workbook (.xlsx)"),
        new(ExportFormat.Csv, "CSV spreadsheet"),
    ];

    public IReadOnlyList<int> DpiChoices { get; } = [96, 150, 200, 300, 600];
    public IReadOnlyList<Choice<PageSizeKind>> PageSizes { get; } =
        Enum.GetValues<PageSizeKind>().Select(p => new Choice<PageSizeKind>(p, Export.PageSizes.Display(p))).ToList();
    public IReadOnlyList<Choice<ExportBackground>> Backgrounds { get; } =
    [
        new(ExportBackground.Theme, "Theme background"),
        new(ExportBackground.White, "White"),
        new(ExportBackground.Transparent, "Transparent"),
        new(ExportBackground.Custom, "Custom colour"),
    ];
    public IReadOnlyList<Choice<double>> ZoomChoices { get; } =
        ZoomPresets.All.Select(z => new Choice<double>(z.PixelsPerDay, z.Name)).Prepend(new Choice<double>(0, "Same as the editor")).ToList();
    public IReadOnlyList<ThemeOption> Themes =>
        BuiltInThemes.All.Concat(_main.CustomThemes).Select(t => new ThemeOption(t.Id, t.Name, t.Palette.Take(6).Select(c => c.ToHex()).ToList(), t.Surface.Background.ToHex(), !t.IsBuiltIn)).ToList();
    public IReadOnlyList<string> Swatches => ColorSwatches.All;
    public ObservableCollection<SectionChoice> Sections { get; } = [];
    public bool HasMultipleSheets => _ws.Document.Project.Sheets.Count > 1;

    // ------------------------------------------------------------------ options

    [ObservableProperty] private ExportFormat _format;
    [ObservableProperty] private bool _allSheets;
    [ObservableProperty] private bool _onlySelectedSections;
    [ObservableProperty] private bool _useDateRange;
    [ObservableProperty] private DateTime? _rangeStart;
    [ObservableProperty] private DateTime? _rangeEnd;
    [ObservableProperty] private bool _hideRowsOutsideRange = true;
    [ObservableProperty] private int _dpi;
    [ObservableProperty] private double _zoom;
    [ObservableProperty] private ExportBackground _background;
    [ObservableProperty] private string _customBackground;
    [ObservableProperty] private string _themeId;
    [ObservableProperty] private bool _includeTitle;
    [ObservableProperty] private string _documentTitle;
    [ObservableProperty] private string _subtitle;
    [ObservableProperty] private bool _includeTable;
    [ObservableProperty] private bool _includeLegend;
    [ObservableProperty] private bool _includeFooter;
    [ObservableProperty] private string _footerText = string.Empty;
    [ObservableProperty] private bool _includeNotes;
    [ObservableProperty] private PageSizeKind _pageSize;
    [ObservableProperty] private bool _landscape;
    [ObservableProperty] private bool _fitToPageWidth = true;
    [ObservableProperty] private int _jpegQuality = 92;

    public bool IsImage => Format is ExportFormat.Png or ExportFormat.Jpeg or ExportFormat.Svg;
    public bool IsRaster => Format is ExportFormat.Png or ExportFormat.Jpeg;
    public bool IsPaged => Format == ExportFormat.Pdf;
    public bool IsSpreadsheet => Format is ExportFormat.Xlsx or ExportFormat.Csv;
    public bool ShowsVisualOptions => !IsSpreadsheet;
    public bool IsCustomBackground => Background == ExportBackground.Custom;
    public bool CanChooseTransparent => Format is ExportFormat.Png or ExportFormat.Svg;

    partial void OnFormatChanged(ExportFormat value)
    {
        OnPropertyChanged(nameof(IsImage));
        OnPropertyChanged(nameof(IsRaster));
        OnPropertyChanged(nameof(IsPaged));
        OnPropertyChanged(nameof(IsSpreadsheet));
        OnPropertyChanged(nameof(ShowsVisualOptions));
        OnPropertyChanged(nameof(CanChooseTransparent));
        SchedulePreview();
    }

    partial void OnBackgroundChanged(ExportBackground value)
    {
        OnPropertyChanged(nameof(IsCustomBackground));
        SchedulePreview();
    }

    partial void OnAllSheetsChanged(bool value) => SchedulePreview();
    partial void OnOnlySelectedSectionsChanged(bool value) => SchedulePreview();
    partial void OnUseDateRangeChanged(bool value) => SchedulePreview();
    partial void OnRangeStartChanged(DateTime? value) => SchedulePreview();
    partial void OnRangeEndChanged(DateTime? value) => SchedulePreview();
    partial void OnHideRowsOutsideRangeChanged(bool value) => SchedulePreview();
    partial void OnDpiChanged(int value) => SchedulePreview();
    partial void OnZoomChanged(double value) => SchedulePreview();
    partial void OnCustomBackgroundChanged(string value) => SchedulePreview();
    partial void OnThemeIdChanged(string value) => SchedulePreview();
    partial void OnIncludeTitleChanged(bool value) => SchedulePreview();
    partial void OnDocumentTitleChanged(string value) => SchedulePreview();
    partial void OnSubtitleChanged(string value) => SchedulePreview();
    partial void OnIncludeTableChanged(bool value) => SchedulePreview();
    partial void OnIncludeLegendChanged(bool value) => SchedulePreview();
    partial void OnIncludeFooterChanged(bool value) => SchedulePreview();
    partial void OnFooterTextChanged(string value) => SchedulePreview();
    partial void OnIncludeNotesChanged(bool value) => SchedulePreview();
    partial void OnPageSizeChanged(PageSizeKind value) => SchedulePreview();
    partial void OnLandscapeChanged(bool value) => SchedulePreview();
    partial void OnFitToPageWidthChanged(bool value) => SchedulePreview();

    [RelayCommand]
    private void SetCustomBackground(string? hex)
    {
        if (hex is null) return;
        CustomBackground = hex;
        Background = ExportBackground.Custom;
    }

    internal ExportOptions BuildOptions()
    {
        RgbColor? custom = RgbColor.TryParse(CustomBackground, out var c) ? c : null;
        var blocks = OnlySelectedSections && !AllSheets ? Sections.Where(s => s.IsIncluded).Select(s => s.Id).ToHashSet() : null;
        return new ExportOptions
        {
            Format = Format,
            Scope = AllSheets ? ExportScope.AllSheets : ExportScope.CurrentSheet,
            OnlyBlocks = blocks,
            RangeStart = UseDateRange && RangeStart is { } a ? DateOnly.FromDateTime(a) : null,
            RangeEnd = UseDateRange && RangeEnd is { } b ? DateOnly.FromDateTime(b) : null,
            HideRowsOutsideRange = HideRowsOutsideRange,
            PixelsPerDay = Zoom > 0 ? Zoom : null,
            Dpi = Dpi,
            JpegQuality = JpegQuality,
            Background = Background == ExportBackground.Transparent && !CanChooseTransparent ? ExportBackground.White : Background,
            CustomBackground = custom,
            ThemeId = ThemeId,
            IncludeTitle = IncludeTitle,
            Title = string.IsNullOrWhiteSpace(DocumentTitle) || DocumentTitle == _ws.Document.Project.Name ? null : DocumentTitle.Trim(),
            Subtitle = Subtitle?.Trim(),
            IncludeTable = IncludeTable,
            IncludeLegend = IncludeLegend,
            IncludeFooter = IncludeFooter,
            FooterText = string.IsNullOrWhiteSpace(FooterText) ? null : FooterText.Trim(),
            IncludeNotes = IncludeNotes,
            PageSize = PageSize,
            Landscape = Landscape,
            FitToPageWidth = FitToPageWidth,
        };
    }

    internal ExportJob BuildJob() =>
        ExportJob.For(_ws.Document.Project, _ws.ActiveSheet?.Sheet, BuildOptions(), _main.Services.Clock.Today, id => _main.FindTheme(id));

    /// <summary>A job over a private copy of the project, safe to run in the background while editing continues.</summary>
    internal ExportJob BuildSnapshotJob()
    {
        var copy = _ws.Document.Project.Clone();
        var current = _ws.ActiveSheet is { } a ? copy.FindSheet(a.SheetId) : null;
        return ExportJob.For(copy, current, BuildOptions(), _main.Services.Clock.Today, id => _main.FindTheme(id));
    }

    // ------------------------------------------------------------------ preview

    [ObservableProperty] private byte[]? _previewPng;
    [ObservableProperty] private string _previewInfo = string.Empty;
    [ObservableProperty] private int _pageIndex;
    [ObservableProperty] private bool _previewFailed;

    public int PageCount => _pages.Count;
    public string PageLabel => _pages.Count == 0 ? string.Empty : $"Page {PageIndex + 1} of {_pages.Count}";
    public bool HasMultiplePages => _pages.Count > 1;

    /// <summary>Largest preview edge in pixels (the view scales the image to fit).</summary>
    public int PreviewMaxPixels { get; set; } = 1500;

    partial void OnPageIndexChanged(int value) => RenderCurrentPage();

    [RelayCommand]
    private void NextPage()
    {
        if (PageIndex < _pages.Count - 1) PageIndex++;
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (PageIndex > 0) PageIndex--;
    }

    private void SchedulePreview(bool immediate = false)
    {
        if (_initialising) return;
        if (immediate)
        {
            UpdatePreviewNow();
            return;
        }
        _debounce ??= _main.Services.Timers.Create(TimeSpan.FromMilliseconds(250), () =>
        {
            _debounce?.Stop();
            UpdatePreviewNow();
        }, repeat: false);
        _debounce.Stop();
        _debounce.Start();
    }

    public void UpdatePreviewNow()
    {
        try
        {
            var job = BuildJob();
            var options = job.Options;
            if (IsSpreadsheet)
            {
                // Spreadsheets have no page layout; preview the chart as it will appear in the workbook's data.
                _pages = ExportComposer.ComposeImages(ExportJob.For(job.Project, _ws.ActiveSheet?.Sheet, options with { Format = ExportFormat.Png, IncludeLegend = false, IncludeNotes = false }, job.Today, id => _main.FindTheme(id)), true);
                PreviewInfo = Format == ExportFormat.Xlsx
                    ? "Workbook with one worksheet per sheet: the task table plus a colour-coded timeline grid."
                    : $"Comma-separated task list ({_ws.ActiveSheet?.Sheet.Tasks.Count ?? 0} rows) with ISO dates — opens in Excel, Numbers or Google Sheets.";
            }
            else
            {
                _pages = Exporter.PreviewPages(job);
                if (IsPaged)
                {
                    var (w, h) = Export.PageSizes.Points(PageSize);
                    PreviewInfo = $"{_pages.Count} page{(_pages.Count == 1 ? "" : "s")} · {Export.PageSizes.Display(PageSize).Split(' ')[0]} {(Landscape ? "landscape" : "portrait")}";
                }
                else if (_pages.Count > 0)
                {
                    var p = _pages[0];
                    var scale = IsRaster ? Exporter.SafeScale(p, options.Scale) : 1f;
                    PreviewInfo = IsRaster
                        ? $"{(int)Math.Ceiling(p.Width * scale)} × {(int)Math.Ceiling(p.Height * scale)} px" + (_pages.Count > 1 ? $" · {_pages.Count} files" : "")
                        : $"Vector image · {(int)p.Width} × {(int)p.Height}" + (_pages.Count > 1 ? $" · {_pages.Count} files" : "");
                }
            }
            if (PageIndex >= _pages.Count) PageIndex = 0;
            PreviewFailed = false;
            RenderCurrentPage();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PreviewFailed = true;
            PreviewInfo = "The preview couldn't be generated: " + ex.Message;
            PreviewPng = null;
        }
        OnPropertyChanged(nameof(PageCount));
        OnPropertyChanged(nameof(PageLabel));
        OnPropertyChanged(nameof(HasMultiplePages));
    }

    private void RenderCurrentPage()
    {
        OnPropertyChanged(nameof(PageLabel));
        if (_pages.Count == 0)
        {
            PreviewPng = null;
            return;
        }
        var page = _pages[Math.Clamp(PageIndex, 0, _pages.Count - 1)];
        var scale = Math.Min(2.5f, PreviewMaxPixels / Math.Max(page.Width, page.Height));
        using var bmp = Exporter.RenderBitmap(page, scale, page.Background ?? SKColors.Transparent);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        PreviewPng = data.ToArray();
    }

    // ------------------------------------------------------------------ actions

    protected override string? Validate()
    {
        if (UseDateRange && (RangeStart is null || RangeEnd is null)) return "Choose both dates for the date range.";
        if (UseDateRange && RangeEnd < RangeStart) return "The end of the date range is before its start.";
        if (OnlySelectedSections && !AllSheets && Sections.All(s => !s.IsIncluded)) return "Select at least one section to export.";
        return null;
    }

    protected override bool OnAccept()
    {
        var job = BuildJob();
        RememberDefaults();
        if (IsPrintMode)
        {
            var pages = ExportComposer.ComposePaged(job);
            return _main.Services.Printer.Print(pages, _ws.Document.Project.Name);
        }
        var ext = Exporter.Extension(Format);
        var suggested = NewProjectViewModel.SafeFileName(_ws.Document.Project.Name) + (AllSheets || _ws.Document.Project.Sheets.Count == 1 ? "" : $" - {_ws.ActiveSheet?.Name}") + ext;
        var folder = _ws.Document.FilePath is { } fp ? Path.GetDirectoryName(fp) : _main.Settings.EffectiveProjectLocation;
        var path = _main.Services.Files.SaveExport(suggested, ext, Exporter.FilterName(Format), folder);
        if (path is null) return false;
        // Close the dialog straight away; the file is written in the background.
        _ = _main.ExportInBackgroundAsync(BuildSnapshotJob(), path);
        return true;
    }

    private void RememberDefaults()
    {
        var s = _main.Settings;
        _main.ApplySettings(s with
        {
            Export = s.Export with
            {
                Format = IsPrintMode ? s.Export.Format : Format.ToString().ToLowerInvariant(),
                Dpi = Dpi,
                PageSize = PageSize.ToString(),
                Landscape = Landscape,
                IncludeLegend = IncludeLegend,
                IncludeFooter = IncludeFooter,
                IncludeTitle = IncludeTitle,
                IncludeNotes = IncludeNotes,
                IncludeTable = IncludeTable,
                Background = Background.ToString().ToLowerInvariant(),
                CustomBackground = CustomBackground,
            },
        }, quiet: true);
    }

    public void Dispose()
    {
        _debounce?.Dispose();
        _debounce = null;
    }
}
