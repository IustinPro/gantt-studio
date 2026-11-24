using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace GanttStudio.App.Controls;

/// <summary>Small attached behaviours for text boxes.</summary>
public static class TextBoxBehaviors
{
    /// <summary>Runs a command with the text when Enter is pressed (used by quick add).</summary>
    public static readonly DependencyProperty EnterCommandProperty = DependencyProperty.RegisterAttached(
        "EnterCommand", typeof(ICommand), typeof(TextBoxBehaviors), new PropertyMetadata(null, OnEnterCommandChanged));

    public static ICommand? GetEnterCommand(DependencyObject o) => (ICommand?)o.GetValue(EnterCommandProperty);
    public static void SetEnterCommand(DependencyObject o, ICommand? v) => o.SetValue(EnterCommandProperty, v);

    /// <summary>Clear the text after the Enter command ran.</summary>
    public static readonly DependencyProperty ClearOnEnterProperty = DependencyProperty.RegisterAttached(
        "ClearOnEnter", typeof(bool), typeof(TextBoxBehaviors), new PropertyMetadata(false));

    public static bool GetClearOnEnter(DependencyObject o) => (bool)o.GetValue(ClearOnEnterProperty);
    public static void SetClearOnEnter(DependencyObject o, bool v) => o.SetValue(ClearOnEnterProperty, v);

    private static void OnEnterCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        tb.KeyDown -= OnEnterKeyDown;
        if (e.NewValue is not null) tb.KeyDown += OnEnterKeyDown;
    }

    private static void OnEnterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb) return;
        var cmd = GetEnterCommand(tb);
        if (cmd is null || !cmd.CanExecute(tb.Text)) return;
        cmd.Execute(tb.Text);
        if (GetClearOnEnter(tb)) tb.Clear();
        e.Handled = true;
    }

    /// <summary>Pressing Enter pushes the text to its binding (for LostFocus-bound fields).</summary>
    public static readonly DependencyProperty CommitOnEnterProperty = DependencyProperty.RegisterAttached(
        "CommitOnEnter", typeof(bool), typeof(TextBoxBehaviors), new PropertyMetadata(false, OnCommitOnEnterChanged));

    public static bool GetCommitOnEnter(DependencyObject o) => (bool)o.GetValue(CommitOnEnterProperty);
    public static void SetCommitOnEnter(DependencyObject o, bool v) => o.SetValue(CommitOnEnterProperty, v);

    private static void OnCommitOnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        tb.KeyDown -= OnCommitKeyDown;
        if (e.NewValue is true) tb.KeyDown += OnCommitKeyDown;
    }

    private static void OnCommitKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb || tb.AcceptsReturn) return;
        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        tb.SelectAll();
        e.Handled = true;
    }

    /// <summary>Selects all text when the box receives keyboard focus.</summary>
    public static readonly DependencyProperty SelectAllOnFocusProperty = DependencyProperty.RegisterAttached(
        "SelectAllOnFocus", typeof(bool), typeof(TextBoxBehaviors), new PropertyMetadata(false, OnSelectAllChanged));

    public static bool GetSelectAllOnFocus(DependencyObject o) => (bool)o.GetValue(SelectAllOnFocusProperty);
    public static void SetSelectAllOnFocus(DependencyObject o, bool v) => o.SetValue(SelectAllOnFocusProperty, v);

    private static void OnSelectAllChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        tb.GotKeyboardFocus -= OnGotFocus;
        if (e.NewValue is true) tb.GotKeyboardFocus += OnGotFocus;
    }

    private static void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox tb) tb.Dispatcher.BeginInvoke(tb.SelectAll);
    }
}
