using Avalonia.Controls;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private void RenderJiraCreateSettings()
    {
        if (_jiraCredentials is { } login)
        {
            var retention = new NumericUpDown { Minimum=0, Maximum=3650, Width=110, Increment=1,
                Value=JiraCreateHistory.Load(login.Username).Days };
            AddSettingsRow("建单记录保留天数", Row(retention, Button("保存", () =>
            {
                var old=JiraCreateHistory.Load(login.Username);
                (old with { Days=(int)(retention.Value??0) }).Save(login.Username);
                SettingsFeedback("已保存保留天数。");
            }), Button("清理上次记录",()=>
            {
                (JiraCreateHistory.Load(login.Username) with {Last=null}).Save(login.Username);
                if (_draftAccount==login.Username) _clearDraftHistory?.Invoke();
                SettingsFeedback("已清理上次建单记录。");
            })));
            AddSettingsNote("沿用项目、解决版本、开发人、测试人、设计人和计划日期。填 0 关闭自动清理。");
        }
        var rules = JiraFieldPreferences.Load(true);
        var project = new TextBox { Text = "HB", Width = 100 };
        var type = new TextBox { Text = "开发", Width = 130 };
        var rows = new StackPanel { Spacing = 5 };
        _settingsBody.Children.Add(Row(project, type, ActionButton("读取字段", async () =>
        {
            var metadata = await Jira().Metadata(project.Text?.Trim() ?? "", type.Text?.Trim() ?? "");
            rows.Children.Clear();
            foreach (var (id, field) in metadata["fields"] as System.Text.Json.Nodes.JsonObject ?? new())
            {
                if (id is "project" or "issuetype" or "parent" || field is null) continue;
                bool required = field["required"]?.GetValue<bool>() == true;
                string name = JiraClient.Text(field["name"]);
                var old = rules.GetValueOrDefault(id);
                var show = new CheckBox { Content = "显示", IsEnabled = !required, IsChecked = required || old?.Visible != false };
                var must = new CheckBox { Content = "必填", IsEnabled = !required, IsChecked = required || old?.Required == true };
                var initial = new TextBox { Text = old?.DefaultValue, Watermark = "默认值（选项填 ID 或名称）", Width = 205 };
                var save = Button("保存", () =>
                {
                    rules[id] = new(id, name, JiraClient.Text(field["schema"]?["type"]), "", show.IsChecked == true,
                        false, must.IsChecked == true, initial.Text?.Trim() ?? "");
                    JiraFieldPreferences.Save(true, rules);
                    SettingsFeedback("已保存。重新读取建单字段后生效。");
                });
                rows.Children.Add(Card(new StackPanel { Children = { Text($"{name} · {id}"), Row(show, must, initial, save) } }));
            }
        })));
        _settingsBody.Children.Add(rows);
        AddSettingsNote("Jira 本身要求必填的字段始终显示。默认值按字段保存，所有使用该字段的建单表单共用。");
    }
}
