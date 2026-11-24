using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GanttStudio.Core.Model;
using GanttStudio.Core.Text;
using GanttStudio.Core.Themes;
using GanttStudio.ViewModels.Infrastructure;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.ViewModels.Editor;

public sealed record ThemeOption(string Id, string Name, IReadOnlyList<string> Colors, string Background, bool IsCustom);

public sealed partial class ColumnOptionViewModel : ObservableObject
{
    private readonly ChartFormatViewModel _owner;

    internal ColumnOptionViewModel(ChartFormatViewModel owner, string key)
    {
        _owner = owner;
        Key = key;
    }

    public string Key { get; }
    public string Title => ColumnKeys.Title(Key);
    public bool CanHide => Key != ColumnKeys.Name;

    public bool IsVisible
    {
        get => _owner.Settings.Column(Key).Visible;
        set
        {
            if (!CanHide || value == IsVisible) return;
            _owner.Apply(value ? $"Show {Title} column" : $"Hide {Title} column", s => s.Column(Key).Visible = value, null);
        }
    }

    internal void Raise() => OnPropertyChanged(nameof(IsVisible));
}

public sealed partial class PaletteSwatchViewModel(ChartFormatViewModel owner, int index, string hex) : ObservableObject
{
    public int Index { get; } = index;
    public string Hex { get; } = hex;

    [RelayCommand]
    private void Pick(string? newHex) => owner.SetPaletteColor(Index, newHex);
}

/// <summary>The chart appearance panel ("Format"). Every change is an undoable edit of the sheet's settings.</summary>
public sealed partial class ChartFormatViewModel : ObservableObject
{
    private readonly SheetViewModel _sheet;

    internal ChartFormatViewModel(SheetViewModel sheet) => _sheet = sheet;

    internal ChartSettings Settings => _sheet.Sheet.Chart;

    internal void Apply(string description, Action<ChartSettings> change, string? key)
    {
        _sheet.Execute(description, (_, s) =>
        {
            change(s.Chart);
            s.Chart.Normalize();
        }, key is null ? null : $"format:{key}");
    }

    public void Refresh()
    {
        Columns.Clear();
        foreach (var c in Settings.Columns) Columns.Add(new ColumnOptionViewModel(this, c.Key));
        Palette.Clear();
        var theme = _sheet.Main.ResolveTheme(Settings.ThemeId);
        var colors = Settings.CustomPalette is { Count: > 0 } p ? p : theme.Palette;
        for (var i = 0; i < colors.Count; i++) Palette.Add(new PaletteSwatchViewModel(this, i, colors[i].ToHex()));
        OnPropertyChanged(string.Empty);
    }

    // ------------------------------------------------------------------ theme & colours

    public IReadOnlyList<ThemeOption> Themes =>
        BuiltInThemes.All.Concat(_sheet.Main.CustomThemes)
            .Select(t => new ThemeOption(t.Id, t.Name, t.Palette.Take(6).Select(c => c.ToHex()).ToList(), t.Surface.Background.ToHex(), !t.IsBuiltIn))
            .ToList();

    public string ThemeId
    {
        get => Settings.ThemeId;
        set
        {
            if (value is null || value == Settings.ThemeId) return;
            Apply("Change chart theme", s =>
            {
                s.ThemeId = value;
                s.CustomPalette = null; // a new theme brings its own palette
            }, null);
        }
    }

    public bool IsCustomThemeSelected => _sheet.Main.CustomThemes.Any(t => t.Id == Settings.ThemeId);

    public ObservableCollection<PaletteSwatchViewModel> Palette { get; } = [];
    public bool HasCustomPalette => Settings.CustomPalette is { Count: > 0 };
    public IReadOnlyList<string> Swatches => ColorSwatches.All;

    internal void SetPaletteColor(int index, string? hex)
    {
        if (hex is null || !RgbColor.TryParse(hex, out var color)) return;
        var theme = _sheet.Main.ResolveTheme(Settings.ThemeId);
        Apply("Change palette colour", s =>
        {
            var palette = (s.CustomPalette is { Count: > 0 } p ? p : theme.Palette).ToList();
            if (index < 0 || index >= palette.Count) return;
            palette[index] = color;
            s.CustomPalette = palette;
        }, null);
    }

    [RelayCommand]
    private void ResetPalette() => Apply("Reset palette", s => s.CustomPalette = null, null);

    public IReadOnlyList<Choice<BarColorMode>> ColorModes => Choices.ColorModes;

    public BarColorMode ColorMode
    {
        get => Settings.ColorMode;
        set => Apply("Change bar colouring", s => s.ColorMode = value, null);
    }

    /// <summary>Background colour as hex, or empty for the theme's own background.</summary>
    public string BackgroundHex
    {
        get => Settings.BackgroundColor?.ToHex() ?? string.Empty;
        set
        {
            RgbColor? c = string.IsNullOrWhiteSpace(value) ? null : RgbColor.TryParse(value, out var parsed) ? parsed : Settings.BackgroundColor;
            if (c == Settings.BackgroundColor) return;
            Apply("Change chart background", s => s.BackgroundColor = c, null);
        }
    }

    [RelayCommand]
    private void SetBackground(string? hex) => BackgroundHex = hex ?? string.Empty;

    [RelayCommand]
    private void ResetBackground() => BackgroundHex = string.Empty;

    /// <summary>Saves the current theme plus palette/background tweaks as a reusable custom theme.</summary>
    [RelayCommand]
    private void SaveAsTheme()
    {
        var baseTheme = _sheet.Main.ResolveTheme(Settings.ThemeId);
        var name = _sheet.Services.Dialogs.Prompt("Save theme", "Theme name", baseTheme.IsBuiltIn ? $"{baseTheme.Name} (custom)" : baseTheme.Name,
            v => string.IsNullOrWhiteSpace(v) ? "Please enter a name." : null);
        if (name is null) return;
        var surface = Settings.BackgroundColor is { } bg
            ? Rendering.ChartStyle.Resolve(Settings, baseTheme).Surface
            : baseTheme.Surface;
        var theme = baseTheme with
        {
            Id = baseTheme.IsBuiltIn ? $"custom-{Guid.NewGuid():N}" : baseTheme.Id,
            Name = name.Trim(),
            IsBuiltIn = false,
            Palette = (Settings.CustomPalette is { Count: > 0 } p ? p : baseTheme.Palette).ToList(),
            Surface = surface,
        };
        _sheet.Main.SaveCustomTheme(theme);
        Apply("Apply custom theme", s =>
        {
            s.ThemeId = theme.Id;
            s.CustomPalette = null;
            s.BackgroundColor = null;
        }, null);
        _sheet.Main.Notify($"Saved theme “{theme.Name}”. It's now available for every project.", MessageKind.Info);
    }

    [RelayCommand]
    private void DeleteTheme()
    {
        var theme = _sheet.Main.CustomThemes.FirstOrDefault(t => t.Id == Settings.ThemeId);
        if (theme is null) return;
        if (!_sheet.Services.Dialogs.Confirm("Delete theme", $"Delete the custom theme “{theme.Name}”? Charts using it will switch to Studio.", "Delete", destructive: true)) return;
        _sheet.Main.DeleteCustomTheme(theme.Id);
        Apply("Delete theme", s => s.ThemeId = BuiltInThemes.Studio.Id, null);
    }

    // ------------------------------------------------------------------ layout

    public int RowHeight
    {
        get => Settings.RowHeight;
        set => Apply("Change row height", s => s.RowHeight = value, "rowHeight");
    }

    public double FontSize
    {
        get => Settings.FontSize;
        set => Apply("Change font size", s => s.FontSize = value, "fontSize");
    }

    public IReadOnlyList<string> FontFamilies => Choices.FontFamilies;

    public string FontFamily
    {
        get => Settings.FontFamily;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == Settings.FontFamily) return;
            Apply("Change font", s => s.FontFamily = value, null);
        }
    }

    public double BarHeightPercent
    {
        get => Math.Round(Settings.BarHeightRatio * 100);
        set => Apply("Change bar height", s => s.BarHeightRatio = value / 100.0, "barHeight");
    }

    public double CornerRadius
    {
        get => Settings.BarCornerRadius;
        set => Apply("Change bar corners", s => s.BarCornerRadius = value, "corners");
    }

    public IReadOnlyList<Choice<BarLabelPosition>> LabelPositions => Choices.LabelPositions;

    public BarLabelPosition LabelPosition
    {
        get => Settings.LabelPosition;
        set => Apply("Change bar labels", s => s.LabelPosition = value, null);
    }

    public IReadOnlyList<DateFormats.DateFormatOption> DateFormatOptions => DateFormats.Options;

    public string DateFormat
    {
        get => Settings.DateFormat;
        set
        {
            if (!DateFormats.IsValidFormat(value) || value == Settings.DateFormat) return;
            Apply("Change date format", s => s.DateFormat = value, null);
        }
    }

    public ObservableCollection<ColumnOptionViewModel> Columns { get; } = [];

    // ------------------------------------------------------------------ toggles

    private void Toggle(string what, bool value, Action<ChartSettings, bool> set) =>
        Apply(value ? $"Show {what}" : $"Hide {what}", s => set(s, value), null);

    public bool ShowGridLines { get => Settings.ShowGridLines; set => Toggle("grid lines", value, (s, v) => s.ShowGridLines = v); }
    public bool ShowRowLines { get => Settings.ShowRowLines; set => Toggle("row lines", value, (s, v) => s.ShowRowLines = v); }
    public bool ShowWeekendShading { get => Settings.ShowWeekendShading; set => Toggle("weekend shading", value, (s, v) => s.ShowWeekendShading = v); }
    public bool ShowNonWorkingShading { get => Settings.ShowNonWorkingShading; set => Toggle("holiday shading", value, (s, v) => s.ShowNonWorkingShading = v); }
    public bool ShowToday { get => Settings.ShowToday; set => Toggle("today line", value, (s, v) => s.ShowToday = v); }
    public bool ShowDependencies { get => Settings.ShowDependencies; set => Toggle("dependencies", value, (s, v) => s.ShowDependencies = v); }
    public bool ShowProgress { get => Settings.ShowProgress; set => Toggle("progress", value, (s, v) => s.ShowProgress = v); }
    public bool ShowProgressText { get => Settings.ShowProgressText; set => Toggle("progress percentages", value, (s, v) => s.ShowProgressText = v); }
    public bool ShowNumbering { get => Settings.ShowNumbering; set => Toggle("numbering", value, (s, v) => s.ShowNumbering = v); }
    public bool ShowBaseline { get => Settings.ShowBaseline; set => Toggle("baseline", value, (s, v) => s.ShowBaseline = v); }
    public bool ShowCriticalPath { get => Settings.ShowCriticalPath; set => Toggle("critical path", value, (s, v) => s.ShowCriticalPath = v); }
    public bool HighlightOverdue { get => Settings.HighlightOverdue; set => Toggle("overdue highlighting", value, (s, v) => s.HighlightOverdue = v); }

    /// <summary>Restores every appearance option of this sheet to the defaults.</summary>
    [RelayCommand]
    private void ResetAppearance()
    {
        if (!_sheet.Services.Dialogs.Confirm("Reset appearance", "Reset this chart's theme, colours, sizes and display options to the defaults?", "Reset")) return;
        var defaults = new ChartSettings { ThemeId = _sheet.Main.Settings.DefaultChartThemeId, DateFormat = _sheet.Main.Settings.DefaultDateFormat };
        Apply("Reset appearance", s =>
        {
            var zoom = s.PixelsPerDay;
            var table = s.TableWidth;
            var columns = s.Columns.Select(c => c.Clone()).ToList();
            var fresh = defaults.Clone();
            foreach (var prop in typeof(ChartSettings).GetProperties().Where(p => p.CanWrite))
                prop.SetValue(s, prop.GetValue(fresh));
            s.PixelsPerDay = zoom;
            s.TableWidth = table;
            s.Columns = columns;
        }, null);
    }
}
