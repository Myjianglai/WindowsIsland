using System.Windows;
using System.Windows.Controls;

namespace Island.App.UI;

internal sealed class SavedSecret : Grid
{
    readonly PasswordBox input;
    readonly TextBlock hint = new() { Text = "••••••••    已保存", Foreground = SettingsRows.Muted, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    bool saved;

    public SavedSecret(PasswordBox box)
    {
        input = box;
        Children.Add(input);
        Children.Add(hint);
        input.PasswordChanged += (_, _) => Refresh();
        input.IsKeyboardFocusWithinChanged += (_, _) => Refresh();
        Refresh();
    }

    public void SetSaved(bool value)
    {
        saved = value;
        Refresh();
    }

    void Refresh()
    {
        using var current = input.SecurePassword;
        hint.Visibility = saved && !input.IsKeyboardFocusWithin && current.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
