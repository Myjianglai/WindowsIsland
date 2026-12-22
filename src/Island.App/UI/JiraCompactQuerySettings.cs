using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed record JiraCompactQuerySettings(JiraHoursQuery Query, bool Rotate, Dictionary<string, int> Badges)
{
    private const string File = "jira-compact-queries.bin";
    public static JiraCompactQuerySettings? Load(string user) =>
        LocalDataStore.ReadProtected<Dictionary<string, JiraCompactQuerySettings>>(File)?
            .GetValueOrDefault(user.ToUpperInvariant());

    private void Save(string user)
    {
        var all = LocalDataStore.ReadProtected<Dictionary<string, JiraCompactQuerySettings>>(File) ?? new();
        all[user.ToUpperInvariant()] = this;
        LocalDataStore.WriteProtected(File, all);
        JiraSettlementSettings.NotifyChanged();
    }

    public static FrameworkElement Build(string user, JiraLoadingPanel loading)
    {
        var saved = Load(user);
        var items = (saved?.Query.Items ?? []).ToList();
        var badges = new Dictionary<string, int>(saved?.Badges ?? new());
        var expanded = new HashSet<string>();
        var rotate = new CheckBox { IsChecked = saved?.Rotate ?? false };
        var favourites = new ComboBox { DisplayMemberPath = "Name" };
        var loadFavourites = new Button { Content = "读取 Jira 收藏" };
        var list = new StackPanel();
        var feedback = SettingsCards.Note("");
        var panel = new StackPanel();
        var favouritePicker = new DockPanel { Children = { loadFavourites, favourites } };
        DockPanel.SetDock(loadFavourites, Dock.Right);
        loadFavourites.Margin = new Thickness(8, 0, 0, 0);
        var favouriteLabel = SettingsCards.Note("Jira 收藏过滤器");
        favouriteLabel.Margin = new Thickness(0, 0, 0, 5);
        System.Windows.Automation.AutomationProperties.SetName(favourites, "Jira 收藏过滤器");
        panel.Children.Add(favouriteLabel);
        panel.Children.Add(favouritePicker);
        var rotation = SettingsRows.Row("轮换显示 · 每 5 秒切换两项", rotate, grouped: true);
        rotation.Margin = new Thickness(0, 12, 0, 4);
        panel.Children.Add(rotation);
        loadFavourites.Click += async (_, _) =>
        {
            loadFavourites.IsEnabled = false;
            try
            {
                var account = JiraCredentials.Load();
                if (account?.Username != user) throw new InvalidOperationException("Jira 账号已切换，请重新打开设置。");
                using var operation = loading.Begin("正在读取 Jira", "加载收藏过滤器");
                var filters = await new JiraClient(account).FavouriteFilters();
                favourites.ItemsSource = filters;
                feedback.Text = filters.Length == 0 ? "Jira 没有可用的收藏过滤器。" : "选择收藏后，可导入到任一指标。";
            }
            catch (Exception error) { feedback.Text = error.Message; }
            finally { loadFavourites.IsEnabled = true; }
        };
        Button Button(string caption, Action action)
        {
            var button = new Button { Content = caption, Margin = new Thickness(0, 0, 6, 6) };
            button.Click += (_, _) => action();
            return button;
        }

        void Render()
        {
            list.Children.Clear();
            if (items.Count == 0)
            {
                var empty = SettingsCards.Note("新增指标，或载入默认工时指标后编辑。");
                empty.Margin = new Thickness(0, 2, 0, 12);
                list.Children.Add(empty);
            }
            for (int index = 0; index < items.Count; index++)
            {
                int i = index;
                var item = items[i];
                var name = new TextBox { Text = item.Name, MaxLength = 30 };
                var jql = new TextBox { Text = item.Jql, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                    MinHeight = 70, MaxHeight = 160, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    FontFamily = new System.Windows.Media.FontFamily("Consolas, Microsoft YaHei UI") };
                var field = new ComboBox { ItemsSource = JiraHourMetric.FieldNames, SelectedIndex = Array.IndexOf(JiraHourMetric.Fields, item.Field) };
                var show = new CheckBox { IsChecked = item.ShowInCompact };
                var badge = new ComboBox { ItemsSource = new[] { "自动图标", "已完成", "计划", "实际", "无图标" },
                    SelectedIndex = badges.GetValueOrDefault(item.Id) };
                name.TextChanged += (_, _) => items[i] = items[i] with { Name = name.Text };
                jql.TextChanged += (_, _) => items[i] = items[i] with { Jql = jql.Text };
                field.SelectionChanged += (_, _) => { if (field.SelectedIndex >= 0) items[i] = items[i] with { Field = JiraHourMetric.Fields[field.SelectedIndex] }; };
                show.Click += (_, _) => items[i] = items[i] with { ShowInCompact = show.IsChecked == true };
                badge.SelectionChanged += (_, _) => badges[item.Id] = badge.SelectedIndex;
                void Move(int offset)
                {
                    int target = i + offset;
                    if (target < 0 || target >= items.Count) return;
                    (items[i], items[target]) = (items[target], items[i]);
                    Render();
                }
                var up = Button("上移", () => Move(-1));
                up.IsEnabled = i > 0;
                var down = Button("下移", () => Move(1));
                down.IsEnabled = i + 1 < items.Count;
                var remove = Button("删除", () => { items.RemoveAt(i); badges.Remove(item.Id); expanded.Remove(item.Id); Render(); });
                var reference = new TextBox { ToolTip = "可填 Jira 过滤器链接或 ID，也可使用上方选中的收藏。" };
                var import = new Button { Content = "导入过滤器", Margin = new Thickness(8, 0, 0, 0) };
                var referenceRow = new DockPanel { Children = { import, reference } };
                DockPanel.SetDock(import, Dock.Right);
                var referenceLabel = SettingsCards.Note("过滤器链接或 ID");
                referenceLabel.Margin = new Thickness(0, 0, 0, 5);
                System.Windows.Automation.AutomationProperties.SetName(reference, "过滤器链接或 ID");
                var title = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = SettingsRows.Ink,
                    TextTrimming = TextTrimming.CharacterEllipsis };
                title.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBox.Text)) { Source = name });
                var editor = new Expander { Header = title, IsExpanded = expanded.Contains(item.Id), Content = new StackPanel { Children =
                {
                    SettingsCards.Field("指标名称", name),
                    SettingsCards.FieldColumns(SettingsCards.Field("统计字段", field), SettingsCards.Field("收起图标", badge)),
                    SettingsCards.Field("JQL 查询", jql), referenceLabel, referenceRow,
                    SettingsRows.Row("在收起条显示", show, grouped: true),
                    new WrapPanel { Children = { up, down, remove } }
                } } };
                editor.SetResourceReference(FrameworkElement.StyleProperty, "JiraDisclosure");
                editor.Expanded += (_, e) => { if (ReferenceEquals(e.OriginalSource, editor)) expanded.Add(item.Id); };
                editor.Collapsed += (_, e) => { if (ReferenceEquals(e.OriginalSource, editor)) expanded.Remove(item.Id); };
                var card = new Border { Background = SettingsRows.Canvas, BorderBrush = SettingsRows.Rule,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 12, 7),
                    Margin = new Thickness(0, 0, 0, 8), Child = editor };
                import.Click += async (_, _) =>
                {
                    import.IsEnabled = false;
                    try
                    {
                        var account = JiraCredentials.Load();
                        if (account?.Username != user) throw new InvalidOperationException("Jira 账号已切换，请重新打开设置。");
                        string input = reference.Text.Trim();
                        if (input.Length == 0 && favourites.SelectedItem is JiraSavedFilter savedFilter) input = savedFilter.Id;
                        using var operation = loading.Begin("正在导入过滤器", "读取 Jira 查询条件");
                        var filter = await new JiraClient(account).SavedFilter(input);
                        if (list.Children.Contains(card)) jql.Text = filter.Jql;
                    }
                    catch (Exception error) { feedback.Text = error.Message; }
                    finally { import.IsEnabled = true; }
                };
                list.Children.Add(card);
            }
        }

        panel.Children.Add(new WrapPanel { Children = {
            Button("新增指标", () =>
            {
                var item = new JiraHourMetric(Guid.NewGuid().ToString("N"), "新指标", "");
                items.Add(item);
                expanded.Add(item.Id);
                Render();
            }),
            Button("载入默认指标", () => { items = JiraHoursQuery.Default.Items!.ToList(); badges.Clear(); expanded.Clear(); Render(); })
        } });
        panel.Children.Add(list);
        var save = SettingsCards.PrimaryButton("验证并保存指标");
        save.Click += async (_, _) =>
        {
            panel.IsEnabled = false;
            feedback.Text = "正在验证 Jira 查询…";
            try
            {
                var account = JiraCredentials.Load();
                if (account?.Username != user) throw new InvalidOperationException("Jira 账号已切换，请重新打开设置。");
                var query = new JiraHoursQuery("", "", items.Select(item => item with { Name = item.Name.Trim(), Jql = item.Jql.Trim() }).ToArray());
                query.Validate();
                var client = new JiraClient(account);
                using var operation = loading.Begin("正在验证 Jira 查询", "检查指标配置");
                foreach (var item in query.Items!)
                {
                    operation.Report($"验证「{item.Name}」");
                    await client.ValidateQuery(item.Jql, System.Threading.CancellationToken.None);
                }
                if (JiraCredentials.Load()?.Username != user) throw new InvalidOperationException("Jira 账号已切换，请重新打开设置。");
                new JiraCompactQuerySettings(query, rotate.IsChecked == true, new(badges)).Save(user);
                feedback.Text = "已保存。在「收起样式 → 显示内容」关闭三段式月度工时后显示自定义指标。";
            }
            catch (Exception error) { feedback.Text = error.Message; }
            finally { panel.IsEnabled = true; }
        };
        panel.Children.Add(SettingsCards.FormFooter(save, feedback));
        Render();
        var header = SettingsCards.SectionHeader("自定义收起指标", "关闭三段式月度工时后显示。", Island.Core.SettingsIconPaths.FilterIcon);
        header.Margin = new Thickness(0);
        var disclosure = new Expander { Header = header, Content = panel };
        disclosure.SetResourceReference(FrameworkElement.StyleProperty, "JiraDisclosure");
        return SettingsCards.Card(disclosure);
    }
}
