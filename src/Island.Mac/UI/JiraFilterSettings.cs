using Avalonia.Controls;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private static readonly HashSet<string> BuiltInFilters = new(StringComparer.OrdinalIgnoreCase)
    {
        "project", "issuetype", "status", "fixVersions", "customfield_10108", "assignee", "customfield_10205", "customfield_10302"
    };

    private void RenderJiraFilterSettings()
    {
        var rules = JiraFieldPreferences.Load(false);
        var fields = new ComboBox { PlaceholderText = "选择 Jira 字段", Width = 240 };
        var list = new StackPanel { Spacing = 6 };
        void Render()
        {
            list.Children.Clear();
            foreach (var rule in rules.Values.Where(rule => rule.Filter && !BuiltInFilters.Contains(rule.Id)).ToArray())
            {
                var value = new TextBox { Text = rule.DefaultValue.Replace('\n', ','), Width = 225, Watermark = "默认值，多项用逗号分隔" };
                list.Children.Add(Card(Row(Text(rule.Name), value, Button("保存默认值", () =>
                {
                    rules[rule.Id] = rule with { DefaultValue = string.Join("\n", Values(value)) };
                    JiraFieldPreferences.Save(false, rules);
                    SettingsFeedback("已保存。重新打开 Jira 任务页后生效。");
                }), Button("移除", () =>
                {
                    rules[rule.Id] = rule with { Filter = false };
                    JiraFieldPreferences.Save(false, rules);
                    Render();
                }))));
            }
        }

        _settingsBody.Children.Add(Row(ActionButton("读取字段目录", async () =>
        {
            fields.ItemsSource = (await Jira().FieldCatalog(_lifetime.Token))
                .Where(field => !BuiltInFilters.Contains(field.Id)).OrderBy(field => field.Name).ToArray();
        }), fields, Button("添加筛选字段", () =>
        {
            if (fields.SelectedItem is not JiraCatalogField field) return;
            rules[field.Id] = new(field.Id, field.Name, field.Type, field.Clause, false, true, false,
                rules.GetValueOrDefault(field.Id)?.DefaultValue ?? "");
            JiraFieldPreferences.Save(false, rules);
            Render();
        })));
        _settingsBody.Children.Add(list);
        AddSettingsNote("高级字段会加入 Jira 任务的基础筛选。完整 JQL 模式使用你输入的查询。");
        Render();
    }
}
