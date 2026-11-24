using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GanttStudio.App.Controls;
using GanttStudio.ViewModels.Services;

namespace GanttStudio.App.Views.Dialogs;

/// <summary>Message, confirmation and "save changes?" dialog in the application's style.</summary>
public sealed class MessageDialog : DialogWindow
{
    public int Result { get; private set; } = -1;

    public sealed record ButtonSpec(string Text, string Style, bool IsDefault = false, bool IsCancel = false);

    public MessageDialog(string title, string message, MessageKind kind, IReadOnlyList<ButtonSpec> buttons)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;

        var root = new DockPanel();
        var footer = new Border();
        footer.SetResourceReference(StyleProperty, "DialogFooter");
        DockPanel.SetDock(footer, Dock.Bottom);
        var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Count; i++)
        {
            var spec = buttons[i];
            var index = i;
            var b = new Button { Content = spec.Text, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsDefault = spec.IsDefault, IsCancel = spec.IsCancel };
            b.SetResourceReference(StyleProperty, spec.Style);
            b.Click += (_, _) =>
            {
                Result = index;
                DialogResult = !spec.IsCancel;
            };
            buttonPanel.Children.Add(b);
        }
        footer.Child = buttonPanel;
        root.Children.Add(footer);

        var body = new Grid { Margin = new Thickness(24, 4, 24, 22) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = new TextBlock
        {
            FontSize = 22,
            Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        icon.SetResourceReference(StyleProperty, "Icon");
        icon.SetResourceReference(TextBlock.TextProperty, kind == MessageKind.Info ? "Icon.Info" : "Icon.Warning");
        icon.SetResourceReference(TextBlock.ForegroundProperty, kind switch
        {
            MessageKind.Error => "Danger",
            MessageKind.Warning => "Warning",
            _ => "Accent",
        });
        icon.VerticalAlignment = VerticalAlignment.Top;
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
        Grid.SetColumn(text, 1);
        body.Children.Add(icon);
        body.Children.Add(text);
        root.Children.Add(body);
        Content = root;
    }
}

/// <summary>Single-line text input dialog with validation.</summary>
public sealed class PromptDialog : DialogWindow
{
    private readonly TextBox _box;
    private readonly TextBlock _error;
    private readonly Func<string, string?>? _validate;

    public string Value => _box.Text;

    public PromptDialog(string title, string label, string initial, Func<string, string?>? validate)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        _validate = validate;

        var root = new DockPanel();
        var footer = new Border();
        footer.SetResourceReference(StyleProperty, "DialogFooter");
        DockPanel.SetDock(footer, Dock.Bottom);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        cancel.Click += (_, _) => DialogResult = false;
        var ok = new Button { Content = "OK", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "Btn.Primary");
        ok.Click += (_, _) => Accept();
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        footer.Child = buttons;
        root.Children.Add(footer);

        var body = new StackPanel { Margin = new Thickness(24, 2, 24, 20) };
        var lbl = new TextBlock { Text = label };
        lbl.SetResourceReference(StyleProperty, "Text.Label");
        _box = new TextBox { Text = initial };
        _error = new TextBlock { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        body.Children.Add(lbl);
        body.Children.Add(_box);
        body.Children.Add(_error);
        root.Children.Add(body);
        Content = root;
        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    private void Accept()
    {
        var error = _validate?.Invoke(_box.Text);
        if (error is not null)
        {
            _error.Text = error;
            _error.Visibility = Visibility.Visible;
            return;
        }
        DialogResult = true;
    }
}
