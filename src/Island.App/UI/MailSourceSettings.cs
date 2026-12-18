using System;
using System.Net.Mail;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed partial class ActivityPanel
{
    private static FrameworkElement MailConfiguration(CheckBox enabled, Action refreshSource)
    {
        var body = new StackPanel();
        var accounts = new StackPanel();
        body.Children.Add(accounts);
        var info = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap,
            Text = "使用邮箱授权码连接 IMAP，同步新邮件提醒。" };
        var add = new Button { Content = "＋ 添加邮箱", Foreground = SettingsRows.Accent, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(add, Dock.Right);
        var entry = new DockPanel { Children = { add, info } };
        body.Children.Add(entry);

        var form = new StackPanel { Visibility = Visibility.Collapsed };
        form.Children.Add(new TextBlock { Text = "添加邮箱", Foreground = SettingsRows.Ink, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 7) });
        var address = new TextBox { ToolTip = "例如 name@qq.com 或 name@163.com" };
        var secret = new PasswordBox { ToolTip = "邮箱服务提供的 IMAP 授权码或应用专用密码" };
        var host = new TextBox { ToolTip = "IMAP 主机名，可附带端口。默认端口 993。" };
        form.Children.Add(MailInputRow("邮箱地址", address));
        var domains = new WrapPanel { Margin = new Thickness(0, 3, 0, 8) };
        foreach (var domain in new[] { "qq.com", "163.com", "gmail.com", "outlook.com" })
        {
            var chip = new Button { Content = "@" + domain, Margin = new Thickness(0, 0, 6, 3) };
            chip.SetResourceReference(FrameworkElement.StyleProperty, "MailDomain");
            chip.Click += (_, _) =>
            {
                string local = address.Text.Split('@')[0].Trim();
                address.Text = local + "@" + domain;
                address.Focus();
                if (local.Length == 0) address.Select(0, 0);
                else address.CaretIndex = address.Text.Length;
            };
            domains.Children.Add(chip);
        }
        form.Children.Add(domains);
        form.Children.Add(MailInputRow("邮箱授权码", secret));
        var serverRow = MailInputRow("IMAP 服务器", host);
        serverRow.Visibility = Visibility.Collapsed;
        form.Children.Add(serverRow);
        var feedback = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap };
        var helpText = new TextBlock { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Text = "在邮箱网页端启用 IMAP，并生成授权码或应用专用密码。部分邮箱要求 OAuth 登录，请以服务商的设置为准。" };
        var help = new Button { Content = "ⓘ 开启 IMAP / 获取授权码" };
        help.Click += (_, _) => helpText.Visibility = helpText.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        var custom = new Button { Content = "自己填服务器" };
        custom.Click += (_, _) =>
        {
            serverRow.Visibility = serverRow.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            if (!serverRow.IsVisible) host.Clear();
        };
        var cancel = new Button { Content = "取消" };
        var connect = new Button { Content = "→ 连接", Foreground = SettingsRows.Brush("#142630"),
            Background = SettingsRows.Brush("#83CDE8"), BorderBrush = System.Windows.Media.Brushes.Transparent };
        var buttons = new WrapPanel { Children = { help, custom, cancel, connect } };
        foreach (Button button in buttons.Children) button.Margin = new Thickness(0, 4, 6, 4);
        foreach (var button in new[] { add, help, custom, cancel })
        {
            button.Background = button.BorderBrush = System.Windows.Media.Brushes.Transparent;
            button.Foreground = button == custom ? SettingsRows.Muted : SettingsRows.Accent;
        }
        form.Children.Add(buttons);
        form.Children.Add(helpText);
        body.Children.Add(form);
        body.Children.Add(feedback);

        void Refresh()
        {
            accounts.Children.Clear();
            foreach (var account in MessageSources.Accounts)
            {
                var remove = new Button { Content = "断开" };
                remove.Click += (_, _) =>
                {
                    try { MessageSources.Remove(account.Address); Refresh(); }
                    catch (Exception) { feedback.Text = "无法移除邮箱配置"; }
                };
                var label = new TextBlock { Text = account.Address + "    ••••••••  已保存" };
                label.Inlines.InsertBefore(label.Inlines.FirstInline,
                    new System.Windows.Documents.InlineUIContainer(SourceIcon(MessageSources.MailBrand(account.Address)))
                    { BaselineAlignment = BaselineAlignment.Center });
                accounts.Children.Add(SettingsRows.Row(label, remove));
            }
            refreshSource();
        }

        void CloseForm()
        {
            secret.Clear();
            address.Clear();
            host.Clear();
            serverRow.Visibility = Visibility.Collapsed;
            helpText.Visibility = Visibility.Collapsed;
            form.Visibility = Visibility.Collapsed;
            entry.Visibility = Visibility.Visible;
        }
        add.Click += (_, _) =>
        {
            feedback.Text = "";
            entry.Visibility = Visibility.Collapsed;
            form.Visibility = Visibility.Visible;
            address.Focus();
        };
        cancel.Click += (_, _) => { CloseForm(); feedback.Text = ""; };
        enabled.Unchecked += (_, _) => CloseForm();
        connect.Click += async (_, _) =>
        {
            string email = address.Text.Trim();
            if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || string.IsNullOrWhiteSpace(secret.Password))
            { feedback.Text = "请输入邮箱地址和授权码。"; return; }
            var server = host.Text.Trim();
            if (server.Length == 0) server = parsed.Host.ToLowerInvariant() switch
            {
                "outlook.com" or "hotmail.com" or "live.com" => "outlook.office365.com",
                "foxmail.com" => "imap.qq.com", "yeah.net" => "imap.yeah.net", _ => "imap." + parsed.Host
            };
            if (!Uri.TryCreate("imaps://" + server, UriKind.Absolute, out var endpoint) || endpoint.Host.Length == 0 ||
                endpoint.UserInfo.Length != 0 || endpoint.AbsolutePath != "/" || endpoint.Query.Length != 0 ||
                endpoint.Fragment.Length != 0 || endpoint.Port == 0)
            { feedback.Text = "请输入 IMAP 主机名，可附带端口。"; return; }
            form.IsEnabled = false;
            feedback.Text = "正在连接邮箱…";
            try
            {
                await MessageSources.ConnectAsync(new MailAccount(email, secret.Password, endpoint.Host, endpoint.Port < 0 ? 993 : endpoint.Port));
                CloseForm();
                Refresh();
                feedback.Text = "邮箱已连接。";
            }
            catch (Exception) { feedback.Text = "连接失败，请检查服务器、邮箱地址和授权码。"; }
            finally { form.IsEnabled = true; }
        };
        Refresh();

        var card = WrapMessageSources(body);
        card.Padding = new Thickness(12);
        card.Background = SettingsRows.MailInset;
        card.Margin = new Thickness(36, 8, 10, 8);
        card.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = enabled,
            Converter = new BooleanToVisibilityConverter() });
        return card;
    }

    private static Border MailInputRow(string label, Control field)
    {
        field.SetResourceReference(Control.TemplateProperty, "MailInputTemplate");
        var row = SettingsRows.Row(label, field);
        row.Padding = new Thickness(0, 4, 0, 4);
        row.BorderThickness = new Thickness(0);
        row.Background = System.Windows.Media.Brushes.Transparent;
        return row;
    }
}
