using GanttStudio.Core.Model;
using GanttStudio.Core.Themes;

namespace GanttStudio.Rendering;

/// <summary>Resolved visual parameters: colours from the theme/surface plus metrics from the settings.</summary>
public sealed record ChartStyle
{
    public required ChartTheme Theme { get; init; }
    public required ChartSurface Surface { get; init; }
    public required IReadOnlyList<RgbColor> Palette { get; init; }
    public required string FontFamily { get; init; }
    public required float FontSize { get; init; }
    public required float RowHeight { get; init; }
    public required float BarHeightRatio { get; init; }
    public required float CornerRadius { get; init; }

    /// <summary>Height of one header tier; the header has two.</summary>
    public float TierHeight { get; init; } = 26;
    public float HeaderHeight => TierHeight * 2;

    public RgbColor PaletteColor(int i) => Palette.Count == 0 ? Theme.PaletteColor(i) : Palette[((i % Palette.Count) + Palette.Count) % Palette.Count];

    /// <param name="surfaceOverride">Editor surface (light/dark app theme); null to use the theme's presentation surface.</param>
    /// <param name="backgroundOverride">Explicit background (export option or chart setting).</param>
    public static ChartStyle Resolve(ChartSettings settings, ChartTheme theme, ChartSurface? surfaceOverride = null, RgbColor? backgroundOverride = null)
    {
        var surface = surfaceOverride ?? theme.Surface;
        var bg = backgroundOverride ?? (surfaceOverride is null ? settings.BackgroundColor : null);
        if (bg is { } b && b.A > 0)
        {
            // Keep everything readable on the chosen background: derive subtle shades from it.
            var dark = b.IsDark;
            surface = surface with
            {
                Background = b,
                HeaderBackground = dark ? b.Lighten(0.04) : b.Darken(0.025),
                SectionRow = dark ? b.Lighten(0.02) : b.Darken(0.012),
                WeekendShade = dark ? b.Lighten(0.03) : b.Darken(0.02),
                HolidayShade = dark ? b.Lighten(0.05) : b.Darken(0.035),
                GridLine = dark ? b.Lighten(0.07) : b.Darken(0.05),
                GridLineStrong = dark ? b.Lighten(0.14) : b.Darken(0.12),
                RowLine = dark ? b.Lighten(0.05) : b.Darken(0.04),
                Text = dark ? RgbColor.FromHex("#ECE9E4") : RgbColor.FromHex("#2B2A28"),
                TextMuted = dark ? RgbColor.FromHex("#A39E96") : RgbColor.FromHex("#7A766F"),
                HeaderText = dark ? RgbColor.FromHex("#E4E0DA") : RgbColor.FromHex("#3A3835"),
                HeaderTextMuted = dark ? RgbColor.FromHex("#8F8A83") : RgbColor.FromHex("#8C877F"),
            };
        }
        else if (bg is { A: 0 })
        {
            surface = surface with { Background = RgbColor.Transparent, HeaderBackground = RgbColor.Transparent, SectionRow = RgbColor.Transparent };
        }

        return new ChartStyle
        {
            Theme = theme,
            Surface = surface,
            Palette = settings.CustomPalette is { Count: > 0 } p ? p : theme.Palette,
            FontFamily = settings.FontFamily,
            FontSize = (float)settings.FontSize,
            RowHeight = settings.RowHeight,
            BarHeightRatio = (float)settings.BarHeightRatio,
            CornerRadius = (float)settings.BarCornerRadius,
            TierHeight = Math.Max(22, (float)Math.Round(settings.FontSize * 2.1)),
        };
    }

    /// <summary>Colour used where milestones and bars need a readable contrast colour for text.</summary>
    public RgbColor TextOn(RgbColor fill) => fill.ContrastingText(RgbColor.FromHex("#1F1E1C"), RgbColor.White);

    /// <summary>Lighter "track" colour behind the progress fill.</summary>
    public RgbColor Track(RgbColor c) => Surface.IsDark ? c.Mix(Surface.Background, 0.55) : c.Mix(RgbColor.White, 0.5);
}
