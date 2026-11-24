using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace GanttStudio.App.Controls;

/// <summary>
/// DataGrid template column that commits and cancels the bindings of its editing template.
/// (The stock DataGridTemplateColumn leaves bindings alone, so edits would be lost or applied
/// at the wrong time.) Editing bindings should use UpdateSourceTrigger=Explicit.
/// </summary>
public sealed class TemplateEditColumn : DataGridTemplateColumn
{
    private static readonly DependencyProperty[] EditProperties =
    [
        TextBox.TextProperty,
        ComboBox.TextProperty,
        Selector.SelectedValueProperty,
        DateBox.TextProperty,
    ];

    /// <summary>Key of the column (see Core.Model.ColumnKeys).</summary>
    public string Key { get; init; } = string.Empty;

    protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs editingEventArgs)
    {
        editingElement.Dispatcher.BeginInvoke(() =>
        {
            var date = Find<DateBox>(editingElement);
            if (date is not null)
            {
                date.FocusEditor();
                if (editingEventArgs is System.Windows.Input.TextCompositionEventArgs typed)
                {
                    date.Editor.Text = typed.Text;
                    date.Editor.CaretIndex = date.Editor.Text.Length;
                }
                return;
            }
            var combo = Find<ComboBox>(editingElement);
            if (combo is not null)
            {
                combo.Focus();
                if (!combo.IsEditable) combo.IsDropDownOpen = true;
                else if (Find<TextBox>(combo) is { } inner) { inner.Focus(); inner.SelectAll(); }
                return;
            }
            var text = Find<TextBox>(editingElement);
            if (text is not null)
            {
                text.Focus();
                // Typing over a cell replaces its content; F2/double-click selects it for editing.
                if (editingEventArgs is System.Windows.Input.TextCompositionEventArgs tc)
                {
                    text.Text = tc.Text;
                    text.CaretIndex = text.Text.Length;
                }
                else text.SelectAll();
            }
        }, System.Windows.Threading.DispatcherPriority.Input);
        return base.PrepareCellForEdit(editingElement, editingEventArgs);
    }

    protected override bool CommitCellEdit(FrameworkElement editingElement)
    {
        foreach (var element in Descendants(editingElement))
        foreach (var dp in EditProperties)
            BindingOperations.GetBindingExpression(element, dp)?.UpdateSource();
        return base.CommitCellEdit(editingElement);
    }

    protected override void CancelCellEdit(FrameworkElement editingElement, object uneditedValue)
    {
        foreach (var element in Descendants(editingElement))
        foreach (var dp in EditProperties)
            BindingOperations.GetBindingExpression(element, dp)?.UpdateTarget();
        base.CancelCellEdit(editingElement, uneditedValue);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            foreach (var d in Descendants(VisualTreeHelper.GetChild(root, i)))
                yield return d;
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject =>
        Descendants(root).OfType<T>().FirstOrDefault();
}
