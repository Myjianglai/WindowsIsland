using System;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace Island.App.UI;

internal sealed class JiraChoiceBox : ComboBox
{
    private TextBox? _editor;
    private bool _changing;
    public bool IsFiltering => _changing;
    public event Action<string>? QueryChanged;

    public JiraChoiceBox()
    {
        IsEditable = true;
        IsTextSearchEnabled = false;
        DropDownClosed += (_, _) => ClearFilter();
    }

    public override void OnApplyTemplate()
    {
        if (_editor is not null) _editor.TextChanged -= Search;
        base.OnApplyTemplate();
        _editor = GetTemplateChild("PART_EditableTextBox") as TextBox;
        if (_editor is not null) _editor.TextChanged += Search;
    }

    public void ResetInput()
    {
        _changing = true;
        try
        {
            ClearFilter();
            SelectedIndex = -1;
            Text = "";
        }
        finally { _changing = false; }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && IsDropDownOpen && SelectedItem is null && Items.Count > 0)
        {
            var match = Items.Cast<object>().FirstOrDefault(item =>
                string.Equals(item.ToString(), Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
            SelectedItem = match ?? (Items.Count == 1 ? Items[0] : null);
            if (SelectedItem is not null) IsDropDownOpen = false;
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void Search(object sender, TextChangedEventArgs e)
    {
        if (_changing || _editor is not { IsKeyboardFocused: true } editor ||
            string.Equals(editor.Text, SelectedItem?.ToString(), StringComparison.Ordinal)) return;
        string entered = editor.Text;
        int caret = editor.CaretIndex;
        string query = entered.Trim();
        _changing = true;
        try
        {
            SetCurrentValue(SelectedItemProperty, null);
            if (Items.CanFilter)
                Items.Filter = query.Length == 0 ? null :
                    item => item.ToString()?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;
            SetCurrentValue(TextProperty, entered);
            editor.CaretIndex = Math.Min(caret, editor.Text.Length);
            if (ItemsSource is not null) IsDropDownOpen = true;
        }
        finally { _changing = false; }
        QueryChanged?.Invoke(query);
    }

    private void ClearFilter()
    {
        if (Items.CanFilter && Items.Filter is not null) Items.Filter = null;
    }
}
