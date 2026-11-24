using GanttStudio.Core.Model;

namespace GanttStudio.Export;

public enum ExportFormat
{
    Png,
    Jpeg,
    Svg,
    Pdf,
    Xlsx,
    Csv,
}

public enum ExportScope
{
    CurrentSheet,
    AllSheets,
}

public enum ExportBackground
{
    /// <summary>The chart theme's presentation background.</summary>
    Theme,
    White,
    Transparent,
    Custom,
}

public enum PageSizeKind
{
    A4,
    A3,
    A5,
    Letter,
    Legal,
    Tabloid,
}

public static class PageSizes
{
    /// <summary>Portrait size in PDF points (1/72 inch).</summary>
    public static (float Width, float Height) Points(PageSizeKind kind) => kind switch
    {
        PageSizeKind.A3 => (841.89f, 1190.55f),
        PageSizeKind.A5 => (419.53f, 595.28f),
        PageSizeKind.Letter => (612f, 792f),
        PageSizeKind.Legal => (612f, 1008f),
        PageSizeKind.Tabloid => (792f, 1224f),
        _ => (595.28f, 841.89f),
    };

    public static string Display(PageSizeKind kind) => kind switch
    {
        PageSizeKind.A3 => "A3 (297 × 420 mm)",
        PageSizeKind.A5 => "A5 (148 × 210 mm)",
        PageSizeKind.Letter => "Letter (8.5 × 11 in)",
        PageSizeKind.Legal => "Legal (8.5 × 14 in)",
        PageSizeKind.Tabloid => "Tabloid (11 × 17 in)",
        _ => "A4 (210 × 297 mm)",
    };
}

/// <summary>Everything the user can choose in the export dialog.</summary>
public sealed record ExportOptions
{
    public ExportFormat Format { get; init; } = ExportFormat.Pdf;
    public ExportScope Scope { get; init; } = ExportScope.CurrentSheet;

    /// <summary>Restrict the current sheet to these top-level blocks (sections). Null = everything.</summary>
    public IReadOnlySet<Guid>? OnlyBlocks { get; init; }

    /// <summary>Optional date window. Null = fit to the plan.</summary>
    public DateOnly? RangeStart { get; init; }
    public DateOnly? RangeEnd { get; init; }

    /// <summary>Drop rows that don't overlap the date window.</summary>
    public bool HideRowsOutsideRange { get; init; } = true;

    /// <summary>Timeline zoom for images. Null = use the sheet's zoom.</summary>
    public double? PixelsPerDay { get; init; }

    /// <summary>Raster resolution in dots per inch (96 = 1:1).</summary>
    public int Dpi { get; init; } = 200;
    public int JpegQuality { get; init; } = 92;

    public ExportBackground Background { get; init; } = ExportBackground.Theme;
    public RgbColor? CustomBackground { get; init; }

    /// <summary>Theme to use instead of the sheet's own theme.</summary>
    public string? ThemeId { get; init; }

    public bool IncludeTitle { get; init; } = true;
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public bool IncludeTable { get; init; } = true;
    public bool IncludeLegend { get; init; } = true;
    public bool IncludeFooter { get; init; } = true;
    public string? FooterText { get; init; }
    public bool IncludeNotes { get; init; }
    public bool ExpandCollapsed { get; init; } = true;

    public PageSizeKind PageSize { get; init; } = PageSizeKind.A4;
    public bool Landscape { get; init; } = true;

    /// <summary>PDF/print: choose the zoom so the whole date range fits the page width.</summary>
    public bool FitToPageWidth { get; init; } = true;

    public float Scale => Math.Clamp(Dpi, 48, 600) / 96f;
}
