using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using GanttStudio.Core.Text;

namespace GanttStudio.App.Controls;

/// <summary>
/// Date entry: type a date in any supported form, or pick one from the calendar drop-down.
/// The Text property holds what the user typed; parsing happens in the view-model so that
/// the same rules apply everywhere.
/// </summary>
public sealed class DateBox : Grid
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(DateBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnTextChanged)
        {
            DefaultUpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
        });

    public static readonly DependencyProperty DateFormatProperty = DependencyProperty.Register(nameof(DateFormat), typeof(string), typeof(DateBox),
        new PropertyMetadata("dd/MM/yyyy"));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(DateBox),
        new PropertyMetadata(false, (d, _) => ((DateBox)d).ApplyStyle()));

    /// <summary>Raised (bubbling) after a date was picked from the calendar.</summary>
    public static readonly RoutedEvent DatePickedEvent = EventManager.RegisterRoutedEvent(nameof(DatePicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(DateBox));

    private readonly TextBox _text = new();
    private readonly ToggleButton _button = new() { Focusable = false, ToolTip = "Choose a date" };
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
    private readonly MiniCalendar _calendar = new();
    private bool _syncing;

    public DateBox()
    {
        ColumnDefinitions.Add(new ColumnDefinition());
        _text.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            _syncing = true;
            SetCurrentValue(TextProperty, _text.Text);
            _syncing = false;
        };
        _text.KeyDown += OnTextKeyDown;
        Children.Add(_text);

        _button.SetResourceReference(StyleProperty, "Toggle.Icon");
        _button.SetResourceReference(ContentControl.ContentProperty, "Icon.Calendar");
        _button.HorizontalAlignment = HorizontalAlignment.Right;
        _button.Margin = new Thickness(0, 0, 3, 0);
        Children.Add(_button);

        var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 0), Child = _calendar };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg.Popup");
        frame.SetResourceReference(Border.BorderBrushProperty, "Border.Strong");
        _popup.Child = frame;
        _popup.PlacementTarget = this;
        _popup.Opened += (_, _) =>
        {
            _calendar.SelectedDate = DateParser.TryParse(Text, DateFormat, DateOnly.FromDateTime(DateTime.Today), out var d)
                ? d.ToDateTime(TimeOnly.MinValue) : DateTime.Today;
        };
        _popup.Closed += (_, _) => _button.IsChecked = false;
        _button.Checked += (_, _) => _popup.IsOpen = true;
        _calendar.DateSelected += OnDatePicked;
        Children.Add(_popup);
        ApplyStyle();
        GotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus == this) _text.Focus();
        };
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string DateFormat
    {
        get => (string)GetValue(DateFormatProperty);
        set => SetValue(DateFormatProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public event RoutedEventHandler DatePicked
    {
        add => AddHandler(DatePickedEvent, value);
        remove => RemoveHandler(DatePickedEvent, value);
    }

    /// <summary>The inner text box (used by the table to focus and select text when editing starts).</summary>
    public TextBox Editor => _text;

    private void ApplyStyle()
    {
        _text.SetResourceReference(StyleProperty, IsCompact ? "TextBox.Cell" : "TextBox.Base");
        _text.Padding = IsCompact ? new Thickness(5, 0, 26, 0) : new Thickness(8, 0, 32, 0);
        _button.Width = IsCompact ? 22 : 28;
        _button.Height = IsCompact ? 22 : 28;
        _button.FontSize = IsCompact ? 11 : 13;
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (DateBox)d;
        if (box._syncing) return;
        box._syncing = true;
        box._text.Text = e.NewValue as string ?? string.Empty;
        box._syncing = false;
    }

    private void OnTextKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !IsInsideDataGrid())
        {
            GetBindingExpression(TextProperty)?.UpdateSource();
            e.Handled = true;
        }
        else if (e.Key == Key.F4 || (e.Key == Key.Down && (Keyboard.Modifiers & ModifierKeys.Alt) != 0))
        {
            _popup.IsOpen = true;
            e.Handled = true;
        }
    }

    private bool IsInsideDataGrid()
    {
        DependencyObject? p = this;
        while (p is not null)
        {
            if (p is DataGrid) return true;
            p = System.Windows.Media.VisualTreeHelper.GetParent(p);
        }
        return false;
    }

    private void OnDatePicked(object? sender, DateTime date)
    {
        _popup.IsOpen = false;
        // ISO is always understood by the parser, whatever the display format.
        var text = DateOnly.FromDateTime(date).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        _syncing = true;
        _text.Text = text;
        _syncing = false;
        SetCurrentValue(TextProperty, text);
        GetBindingExpression(TextProperty)?.UpdateSource();
        RaiseEvent(new RoutedEventArgs(DatePickedEvent, this));
    }

    /// <summary>Focuses the text and selects it (used when editing starts).</summary>
    public void FocusEditor()
    {
        _text.Focus();
        _text.SelectAll();
    }
}
