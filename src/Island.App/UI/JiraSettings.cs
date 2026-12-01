using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Island.App.Providers;

namespace Island.App.UI;

internal static class JiraSettings
{
    public static FrameworkElement Build()
    {
        var username = new TextBox { Width = 250 };
        var password = new PasswordBox { Width = 250 };
        AutomationProperties.SetName(username, "Jira 用户名");
        AutomationProperties.SetName(password, "Jira 密码");
        var status = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap };
        try
        {
            var saved = JiraCredentials.Load();
            if (saved is not null)
            {
                username.Text = saved.Username;
                status.Text = "此 Windows 用户已保存 Jira 凭据。更新配置时请重新输入密码。";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            status.Text = "无法读取已保存的 Jira 凭据，请重新填写。";
        }

        var save = ActionButton("保存 Jira 账号", "\uE74E");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 8, 0, 8);
        save.Click += (_, _) =>
        {
            string account = username.Text.Trim();
            string secret = password.Password;
            if (account.Length == 0 || secret.Length == 0)
            {
                status.Text = "请输入 Jira 用户名和密码。";
                return;
            }
            try
            {
                new JiraCredentials(account, secret).Save();
                password.Clear();
                status.Text = "账号已保存，密码已用当前 Windows 用户加密。";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                status.Text = "无法保存 Jira 凭据，请检查本机配置目录。";
            }
        };

        return new StackPanel
        {
            Children =
            {
                SettingsRows.Row("Jira 站点", new TextBlock { Text = JiraClient.Site, Foreground = SettingsRows.Muted }),
                SettingsRows.Row("用户名", username),
                SettingsRows.Row("密码", password),
                save,
                status
            }
        };
    }

    internal static Button ActionButton(string text, string icon)
    {
        var button = new Button();
        button.SetResourceReference(FrameworkElement.StyleProperty, "JiraSettingsPill");
        SetButtonLabel(button, text, icon);
        return button;
    }

    internal static void SetButtonLabel(Button button, string text, string icon, string? automationName = null)
    {
        var glyph = SettingsRows.Icon(icon);
        glyph.Width = 16;
        glyph.FontSize = 12;
        glyph.Margin = new Thickness(0, 0, 5, 0);
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children =
            { glyph, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
        AutomationProperties.SetName(button, automationName ?? text);
    }
}
