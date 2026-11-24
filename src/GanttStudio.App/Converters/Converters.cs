using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GanttStudio.Core.Model;

namespace GanttStudio.App.Converters;

/// <summary>true → Visible, false → Collapsed. Parameter "invert" reverses; "hidden" uses Hidden instead of Collapsed.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var p = parameter as string ?? string.Empty;
        var b = value is true;
        if (p.Contains("invert", StringComparison.OrdinalIgnoreCase)) b = !b;
        return b ? Visibility.Visible : p.Contains("hidden", StringComparison.OrdinalIgnoreCase) ? Visibility.Hidden : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility.Visible ^ ((parameter as string)?.Contains("invert", StringComparison.OrdinalIgnoreCase) ?? false);
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>null/empty → Collapsed. Parameter "invert" reverses.</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var has = value is not null && (value is not string s || s.Length > 0);
        if ((parameter as string) == "invert") has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Compares a value with the parameter; for radio buttons bound to enums or strings (two-way).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && parameter is not null && string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter is null) return Binding.DoNothing;
        if (targetType.IsEnum) return Enum.Parse(targetType, parameter.ToString()!, true);
        var underlying = Nullable.GetUnderlyingType(targetType);
        if (underlying is { IsEnum: true }) return Enum.Parse(underlying, parameter.ToString()!, true);
        return parameter;
    }
}

/// <summary>true when the first two bound values are equal (string comparison).</summary>
public sealed class MultiEqualsConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length >= 2 && values[0] is not null && values[1] is not null &&
        string.Equals(values[0]!.ToString(), values[1]!.ToString(), StringComparison.OrdinalIgnoreCase);

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>"#RRGGBB" → SolidColorBrush (frozen). Empty → transparent.</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var hex = value switch
        {
            string s => s,
            RgbColor c => c.ToHex(),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(hex) || !RgbColor.TryParse(hex, out var rgb)) return Brushes.Transparent;
        if (Cache.TryGetValue(hex, out var cached)) return cached;
        var brush = new SolidColorBrush(Color.FromArgb(rgb.A, rgb.R, rgb.G, rgb.B));
        brush.Freeze();
        if (Cache.Count < 512) Cache[hex] = brush;
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>PNG bytes → BitmapImage for previews.</summary>
public sealed class PngBytesToImageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } bytes) return null;
        var img = new BitmapImage();
        using var ms = new MemoryStream(bytes);
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Progress (0..100) times the parameter width (or the second binding value) → pixel width.</summary>
public sealed class PercentToWidthConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double pct || values[1] is not double width) return 0d;
        return Math.Max(0, Math.Min(width, width * pct / 100.0));
    }

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>Work status → its colour brush (dynamic resource lookup so it follows the theme).</summary>
public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            WorkStatus.InProgress => "Status.InProgress",
            WorkStatus.Completed => "Status.Completed",
            WorkStatus.OnHold => "Status.OnHold",
            _ => "Status.NotStarted",
        };
        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Level → left margin (16 px per level).</summary>
public sealed class IndentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new Thickness(value is double d ? d : value is int i ? i * 16 : 0, 0, 0, 0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>int count → Visibility (Visible when greater than zero; "invert" reverses).</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var n = value is int i ? i : 0;
        var visible = n > 0;
        if ((parameter as string) == "invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Message kind → accent brush for toasts.</summary>
public sealed class MessageKindToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            ViewModels.Services.MessageKind.Error => "Danger",
            ViewModels.Services.MessageKind.Warning => "Warning",
            _ => "Accent",
        };
        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Formats a double with the format in the parameter (e.g. "0'%'" or "0.#").</summary>
public sealed class NumberFormatConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d ? d.ToString(parameter as string ?? "0", CultureInfo.CurrentCulture) : value?.ToString() ?? string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = (value as string ?? string.Empty).Trim().TrimEnd('%');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out var d) ? d : Binding.DoNothing;
    }
}

/// <summary>DateTime? ↔ display text ("d MMM yyyy"), parsing typed text with the forgiving date parser.</summary>
public sealed class DateTimeTextConverter : IValueConverter
{
    private const string Format = "d MMM yyyy";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime d ? d.ToString(Format, CultureInfo.InvariantCulture) : string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string;
        if (string.IsNullOrWhiteSpace(text)) return null;
        return Core.Text.DateParser.TryParse(text, Format, DateOnly.FromDateTime(DateTime.Today), out var d)
            ? d.ToDateTime(TimeOnly.MinValue)
            : Binding.DoNothing;
    }
}

/// <summary>Visible when "only selected sections" is on and the scope is the current sheet.</summary>
public sealed class SectionsVisibleConverter : IMultiValueConverter
{
    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Length == 2 && values[0] is true && values[1] is false ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}
