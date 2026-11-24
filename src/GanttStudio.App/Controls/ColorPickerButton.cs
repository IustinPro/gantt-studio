using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GanttStudio.Core.Model;

namespace GanttStudio.App.Controls;

/// <summary>A swatch button that opens a palette of curated colours plus a hex field.</summary>
public sealed class ColorPickerButton : ContentControl
{
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(nameof(SelectedColor), typeof(string), typeof(ColorPickerButton),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorPickerButton)d).UpdateSwatch()));

    public static readonly DependencyProperty SwatchesProperty = DependencyProperty.Register(nameof(Swatches), typeof(IEnumerable), typeof(ColorPickerButton),
        new PropertyMetadata(null));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(ColorPickerButton));

    public static readonly DependencyProperty AutomaticCommandProperty = DependencyProperty.Register(nameof(AutomaticCommand), typeof(ICommand), typeof(ColorPickerButton));

    public static readonly DependencyProperty AutomaticTextProperty = DependencyProperty.Register(nameof(AutomaticText), typeof(string), typeof(ColorPickerButton),
        new PropertyMetadata("Automatic"));

    public static readonly DependencyProperty SwatchSizeProperty = DependencyProperty.Register(nameof(SwatchSize), typeof(double), typeof(ColorPickerButton),
        new PropertyMetadata(18d, (d, _) => ((ColorPickerButton)d).UpdateSwatch()));

    private readonly Border _swatch = new() { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
    private readonly TextBlock _autoText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
    private readonly Button _button = new() { Padding = new Thickness(4) };

    public ColorPickerButton()
    {
        _swatch.SetResourceReference(Border.BorderBrushProperty, "Border.Strong");
        _autoText.SetResourceReference(TextBlock.ForegroundProperty, "Text.Tertiary");
        _swatch.Child = _autoText;
        _button.Content = _swatch;
        _button.SetResourceReference(StyleProperty, "Btn.Ghost");
        _button.Height = double.NaN;
        _button.Click += (_, _) => Open();
        _popup.PlacementTarget = _button;
        var grid = new Grid();
        grid.Children.Add(_button);
        grid.Children.Add(_popup);
        Content = grid;
        Focusable = false;
        UpdateSwatch();
    }

    public string? SelectedColor
    {
        get => (string?)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    public IEnumerable? Swatches
    {
        get => (IEnumerable?)GetValue(SwatchesProperty);
        set => SetValue(SwatchesProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public ICommand? AutomaticCommand
    {
        get => (ICommand?)GetValue(AutomaticCommandProperty);
        set => SetValue(AutomaticCommandProperty, value);
    }

    public string AutomaticText
    {
        get => (string)GetValue(AutomaticTextProperty);
        set => SetValue(AutomaticTextProperty, value);
    }

    public double SwatchSize
    {
        get => (double)GetValue(SwatchSizeProperty);
        set => SetValue(SwatchSizeProperty, value);
    }

    private void UpdateSwatch()
    {
        _swatch.Width = SwatchSize;
        _swatch.Height = SwatchSize;
        if (RgbColor.TryParse(SelectedColor, out var c))
        {
            _swatch.Background = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
            _autoText.Text = string.Empty;
        }
        else
        {
            _swatch.SetResourceReference(Border.BackgroundProperty, "Bg.Subtle");
            _autoText.Text = SwatchSize >= 22 ? "A" : string.Empty;
        }
    }

    private void Open()
    {
        var panel = new StackPanel { Margin = new Thickness(10), Width = 272 };
        var wrap = new WrapPanel();
        foreach (var item in Swatches ?? Infrastructure.DefaultSwatches.All)
        {
            var hex = item?.ToString();
            if (hex is null || !RgbColor.TryParse(hex, out var rgb)) continue;
            var b = new Button
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 3, 3),
                Padding = new Thickness(0),
                ToolTip = hex,
                Background = new SolidColorBrush(Color.FromArgb(rgb.A, rgb.R, rgb.G, rgb.B)),
            };
            b.SetResourceReference(StyleProperty, "Btn.Swatch");
            b.Click += (_, _) => Pick(hex);
            wrap.Children.Add(b);
        }
        panel.Children.Add(wrap);

        var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var hexBox = new TextBox { Text = SelectedColor ?? "#", MinHeight = 30 };
        Ui.SetHint(hexBox, "#RRGGBB");
        var apply = new Button { Content = "Apply", Margin = new Thickness(6, 0, 0, 0), Height = 30 };
        apply.Click += (_, _) => { if (RgbColor.TryParse(hexBox.Text, out var parsed)) Pick(parsed.ToHex()); };
        hexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && RgbColor.TryParse(hexBox.Text, out var parsed))
            {
                Pick(parsed.ToHex());
                e.Handled = true;
            }
        };
        Grid.SetColumn(apply, 1);
        row.Children.Add(hexBox);
        row.Children.Add(apply);
        panel.Children.Add(row);

        if (AutomaticCommand is not null)
        {
            var auto = new Button { Content = AutomaticText, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            auto.SetResourceReference(StyleProperty, "Btn.Link");
            auto.Click += (_, _) =>
            {
                _popup.IsOpen = false;
                if (AutomaticCommand.CanExecute(null)) AutomaticCommand.Execute(null);
            };
            panel.Children.Add(auto);
        }

        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 0), Child = panel };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg.Popup");
        frame.SetResourceReference(Border.BorderBrushProperty, "Border.Strong");
        _popup.Child = frame;
        _popup.IsOpen = true;
    }

    private void Pick(string hex)
    {
        _popup.IsOpen = false;
        if (Command is { } cmd)
        {
            if (cmd.CanExecute(hex)) cmd.Execute(hex);
        }
        else SetCurrentValue(SelectedColorProperty, hex);
    }
}
