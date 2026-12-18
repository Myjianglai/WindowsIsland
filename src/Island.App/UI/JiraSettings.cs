using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static Island.App.UI.SettingsCards;
using static Island.Core.SettingsIconPaths;
using Island.App.Providers;
using Island.App.Persistence;
using System.Globalization;

namespace Island.App.UI;

internal static class JiraSettings
{

    public static FrameworkElement Build()
    {
        var username = new TextBox();
        var password = new PasswordBox();
        var masked = new SavedSecret(password);
        string savedAccount = "";
        username.TextChanged += (_,_) => masked.SetSaved(savedAccount.Length>0 && username.Text.Trim()==savedAccount);
        var status = Note("输入 Jira 用户名和密码以关联此设备。");
        try
        {
            var saved = JiraCredentials.Load();
            if (saved is not null)
            {
                savedAccount = saved.Username;
                username.Text = saved.Username;
                status.Text = "凭据已加密保存。修改账号时请重新输入密码。";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            status.Text = "无法读取已保存的 Jira 凭据，请重新填写。";
        }

        var settlement = new StackPanel();
        var queries = new StackPanel();
        RenderSettlement(settlement, queries);
        var save = PrimaryButton("保存 Jira 账号");
        save.Click += (_, _) =>
        {
            string account = username.Text.Trim();
            string secret = password.Password;
            if (account.Length > 0 && account == savedAccount && secret.Length == 0) { status.Text = "已保留原密码。"; return; }
            if (account.Length == 0 || secret.Length == 0)
            {
                status.Text = "请输入 Jira 用户名和密码。";
                return;
            }
            try
            {
                new JiraCredentials(account, secret).Save();
                savedAccount = account;
                masked.SetSaved(true);
                password.Clear();
                RenderSettlement(settlement, queries);
                JiraSettlementSettings.NotifyChanged();
                status.Text = "账号已保存，密码已用当前 Windows 用户加密。";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            {
                status.Text = "无法保存 Jira 凭据，请检查本机配置目录。";
            }
        };

        var credentials = new StackPanel { Children =
        {
            SectionHeader("Jira 账号", JiraClient.Site, AccountIcon),
            Field("用户名", username), Field("密码", new ContentControl { Content = masked, HorizontalContentAlignment = HorizontalAlignment.Stretch }), FormFooter(save, status)
        } };
        return Page(CardPair(Card(credentials), Card(settlement), 720), queries);
    }

    private static void RenderSettlement(StackPanel form, StackPanel queries)
    {
        form.Children.Clear();
        queries.Children.Clear();
        JiraCredentials? account;
        try { account = JiraCredentials.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        {
            account = null;
        }

        if (account is null)
        {
            form.Children.Add(SectionHeader("月度岗位汇总", "保存 Jira 账号后可配置。", CalendarIcon));
            return;
        }

        var settings = JiraSettlementSettings.Load(account.Username);
        var period = JiraSettlementPeriod.At(DateTime.Now);
        var role = new ComboBox
        {
            ItemsSource = new[] { "开发", "测试" },
            SelectedIndex = settings.Options.Role is { } savedRole ? (int)savedRole : -1
        };
        var projects = new TextBox { Text = settings.Options.Projects,
            ToolTip = "逗号分隔，留空查询全部项目" };
        var rest = new TextBox
        {
            Text = settings.RestDays.TryGetValue(period.Key, out decimal days) ? days.ToString(CultureInfo.CurrentCulture) : "0",
            ToolTip = "不含双休，支持半天"
        };
        var feedback = Note("");
        var save = PrimaryButton("保存月度设置");
        save.Click += (_, _) =>
        {
            try
            {
                if (JiraCredentials.Load()?.Username != account.Username || JiraSettlementPeriod.At(DateTime.Now) != period)
                    throw new InvalidOperationException("账号或结算周期已变化，请重新打开设置。");
                var latest = JiraSettlementSettings.Load(account.Username);
                var options = latest.Options with
                {
                    Role = role.SelectedIndex >= 0 ? (JiraSettlementRole)role.SelectedIndex : null,
                    Projects = projects.Text.Trim()
                };
                options.Validate();
                if (!decimal.TryParse(rest.Text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out decimal restDays))
                    throw new ArgumentException("请输入有效的休息天数。");
                var due = period.DueHours(restDays);
                latest.RestDays[period.Key] = restDays;
                (latest with { Options = options }).Save(account.Username);
                feedback.Text = $"已保存。应结算 {JiraSettlementSnapshot.Format(due)} 小时。";
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
                or UnauthorizedAccessException or CryptographicException or JsonException)
            {
                feedback.Text = error.Message;
            }
        };
        form.Children.Add(SectionHeader("月度岗位汇总", $"{period.Caption} · {period.Weekdays} 个工作日", CalendarIcon));
        form.Children.Add(FieldColumns(Field("岗位", role), Field("额外休息天数", rest)));
        form.Children.Add(Field("项目范围", projects, "用逗号分隔，留空查询全部项目。"));
        form.Children.Add(FormFooter(save, feedback));
        queries.Children.Add(JiraCompactQuerySettings.Build(account.Username));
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
