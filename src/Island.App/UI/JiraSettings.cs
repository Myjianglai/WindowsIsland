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
    internal static FrameworkElement CreateHistorySettings(Action openForm)
    {
        var open = PrimaryButton("打开建单");
        open.Foreground = SettingsRows.Accent;
        open.BorderBrush = SettingsRows.Accent;
        open.MinWidth = 116;
        SetButtonLabel(open, "打开建单", "\uE710");
        open.Click += (_, _) => openForm();

        var clear = new Button { MinWidth = 116, Height = 34, IsEnabled = false,
            ToolTip = "清除本机保存的上次建单记录，保留字段默认设置" };
        SetButtonLabel(clear, "清理记录", "\uE74D", "清理上次建单记录");
        var save = new Button { Content = "保存", Height = 34, MinWidth = 56,
            Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        AutomationProperties.SetName(save, "保存建单记录保留期限");

        int[] presets = [0, 1, 3, 7, 14, 30];
        var period = new ComboBox { Width = 132, Height = 34, VerticalContentAlignment = VerticalAlignment.Center };
        foreach (int count in presets) period.Items.Add(count == 0 ? "仅手动清理" : $"保留 {count} 天");
        period.Items.Add("自定义天数");
        AutomationProperties.SetName(period, "建单记录保留期限");
        var days = new TextBox { Width = 62, Height = 34, MaxLength = 4, TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center };
        days.SetResourceReference(Control.TemplateProperty, "MailInputTemplate");
        AutomationProperties.SetName(days, "自定义保留天数");
        var custom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0),
            Visibility = Visibility.Collapsed, Children = { days, new TextBlock { Text = "天", Foreground = SettingsRows.Ink,
                Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } } };
        var controls = new WrapPanel { Children = { period, custom, save } };
        var record = Note("暂无建单记录");
        var feedback = Note("");
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        var policy = Note("从上次成功建单起计算，清理后恢复字段默认值。");
        var panel = new StackPanel();
        void Row(string label, TextBlock detail, FrameworkElement action, string icon, bool first = false)
        {
            var heading = new TextBlock { Text = label, FontSize = first ? 16 : 14,
                FontWeight = FontWeights.SemiBold, Foreground = SettingsRows.Ink, TextWrapping = TextWrapping.Wrap };
            detail.Margin = new Thickness(0, 4, 0, 0);
            var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { heading, detail } };
            if (action == controls) caption.Children.Add(feedback);
            var glyph = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
                Background = first ? SettingsRows.Selection : SettingsRows.Field, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 13, 0), Child = Icon(icon, first ? SettingsRows.Accent : SettingsRows.Muted, 18) };
            var line = new DockPanel { Children = { glyph, action, caption } };
            action.VerticalAlignment = VerticalAlignment.Center;
            void Arrange(bool compact)
            {
                DockPanel.SetDock(action, compact ? Dock.Bottom : Dock.Right);
                if (action == controls) period.Width = compact ? 110 : 132;
                action.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                action.Margin = compact ? new Thickness(0, 10, 0, 0) : new Thickness(16, 0, 0, 0);
            }
            Arrange(false);
            line.SizeChanged += (_, e) => Arrange(e.NewSize.Width < (action == controls ? 620 : 425));
            panel.Children.Add(new Border { Child = line, BorderBrush = SettingsRows.Rule,
                BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 14, 0, 14) });
        }

        Row("创建任务", Note("支持开发任务、子任务和 Bug。"), open,
            "M28 5H10V43H38V15L28 5V15H38 M17 28H31 M24 21V35", true);
        Row("上次建单记录", record, clear, "M6 22A18 18 0 1 1 11 37 M5 10V23H17 M24 14V25L31 30");
        Row("保留期限", policy, controls, CalendarIcon);
        var card = Card(panel);
        card.Padding = new Thickness(18, 1, 18, 1);
        card.Margin = new Thickness(0, 0, 0, 12);

        int savedDays = 0;
        string? account = null;
        int SelectedDays() => period.SelectedIndex >= 0 && period.SelectedIndex < presets.Length
            ? presets[period.SelectedIndex]
            : int.TryParse(days.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is > 0 and <= 9999 ? n : -1;

        void Message(string value)
        {
            feedback.Text = value;
            feedback.Margin = new Thickness(0, value.Length > 0 ? 4 : 0, 0, 0);
            feedback.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            feedback.Foreground = SettingsRows.Accent;
        }
        void Changed()
        {
            custom.Visibility = period.SelectedIndex == presets.Length ? Visibility.Visible : Visibility.Collapsed;
            int count = SelectedDays();
            save.IsEnabled = account != null && count >= 0 && count != savedDays;
            save.Background = save.IsEnabled ? SettingsRows.Selection : SettingsRows.Field;
            save.Foreground = save.IsEnabled ? SettingsRows.Accent : SettingsRows.Ink;
            Message(count < 0 ? "请输入 1 至 9999 的整数。" : "");
        }
        void Refresh(bool update = false, bool remove = false)
        {
            try
            {
                var user = JiraCredentials.Load()?.Username ?? throw new InvalidOperationException("请先保存 Jira 账号。");
                var history = JiraCreateHistory.Load(user);
                if ((update || remove) && user != account)
                    throw new InvalidOperationException("Jira 账号已切换，请重新打开建单设置。");
                account = user;
                if (update)
                {
                    int count = SelectedDays();
                    if (count < 0) { Changed(); return; }
                    (history with { Days = count }).Save(user);
                }
                if (remove) (history with { Last = null }).Save(user);
                history = JiraCreateHistory.Load(user);
                savedDays = history.Days;
                period.IsEnabled = true;
                if (!remove)
                {
                    int index = Array.IndexOf(presets, savedDays);
                    days.Text = index < 0 ? savedDays.ToString(CultureInfo.InvariantCulture) : "";
                    period.SelectedIndex = index < 0 ? presets.Length : index;
                }
                clear.IsEnabled = history.Last != null;
                record.Text = history.Last is { } last
                    ? $"{last.Project}  ·  {last.SavedAt.LocalDateTime:yyyy-MM-dd HH:mm}  ·  已记住项目、版本、人员和计划日期。"
                    : "暂无记录。建单后会记住项目、版本、人员和计划日期。";
                Changed();
                if (update) Message("保留期限已保存。");
                if (remove) Message("已清理上次建单记录。");
            }
            catch (Exception ex)
            {
                if (account is null) period.IsEnabled = save.IsEnabled = clear.IsEnabled = false;
                Message(ex.Message);
            }
        }
        period.SelectionChanged += (_, _) => Changed();
        days.TextChanged += (_, _) => Changed();
        days.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter || !save.IsEnabled) return;
            e.Handled = true;
            Refresh(update: true);
        };
        panel.IsVisibleChanged += (_, _) => { if (panel.IsVisible) Refresh(); };
        save.Click += (_, _) => Refresh(update: true);
        clear.Click += (_, _) => Refresh(remove: true);
        return card;
    }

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
        var loading = new JiraLoadingPanel(settings: true);
        RenderSettlement(settlement, queries, loading);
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
                RenderSettlement(settlement, queries, loading);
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
        return loading.Wrap(Page(CardPair(Card(credentials), Card(settlement), 720), queries));
    }

    private static void RenderSettlement(StackPanel form, StackPanel queries, JiraLoadingPanel loading)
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
        queries.Children.Add(JiraCompactQuerySettings.Build(account.Username, loading));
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
