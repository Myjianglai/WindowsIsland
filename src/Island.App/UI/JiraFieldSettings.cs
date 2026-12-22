using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed class JiraFieldSettings : StackPanel
{
    private const string DemandInput = "island-demand-key";

    public static readonly string[] BuiltInCreate = ["summary", "customfield_10204", "customfield_12914",
        "customfield_19100", "fixVersions", "customfield_10108", "customfield_10109", "customfield_10202", "description", "customfield_10302",
        "customfield_10205", "customfield_10300", "customfield_10110", "customfield_10200", "customfield_16100",
        "customfield_20800", "customfield_20900"];
    public static readonly string[] BuiltInFilters = ["project", "issuetype", "status", "fixVersions", "customfield_10108",
        "assignee", "customfield_10205", "customfield_10302"];

    private readonly bool _create;
    private readonly Dictionary<string, JiraFieldRule> _rules;
    private readonly JiraChoiceBox _field = Choice();
    private readonly JiraChoiceBox _project = Choice();
    private readonly JiraChoiceBox _type = Choice();
    private readonly JiraChoiceBox _selectDefault = Choice();
    private readonly TextBox _textDefault = new();
    private readonly DatePicker _dateDefault = new() { MinHeight = 35 };
    private readonly TextBox _timeDefault = new() { Width = 92, ToolTip = "24 小时制，例如 14:30" };
    private readonly CheckBox _visible = new();
    private readonly CheckBox _filter = new();
    private readonly CheckBox _required = new() { Content = "要求填写" };
    private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, Foreground = SettingsRows.Muted };
    private readonly Button _save = JiraSettings.ActionButton("保存此字段配置", "\uE74E");
    private readonly Button _restore = JiraSettings.ActionButton("恢复此字段默认设置", "\uE72C");
    private readonly TextBlock _capabilities = new() { TextWrapping = TextWrapping.Wrap, Foreground = SettingsRows.Muted };
    private readonly StackPanel _editor = new();
    private readonly DockPanel _dateEditor = new();
    private readonly TextBlock _editorTitle = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = SettingsRows.Ink };
    private readonly TextBlock _editorNotice = new() { Foreground = SettingsRows.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly List<(FieldGroup Group, StackPanel Active, StackPanel Addition, JiraChoiceBox Picker, Button Add)> _groups = [];
    private readonly Dictionary<(FieldGroup Group, string Id), (StackPanel Row, Button Edit, string Label)> _fieldRows = [];
    private readonly Border _editorCard;
    private readonly FrameworkElement _visibleRow;
    private readonly FrameworkElement _filterRow;
    private readonly FrameworkElement _requiredRow;
    private readonly TextBlock _defaultLabel = new() { Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 0, 6) };
    private JiraCatalogField[] _catalog = [];
    private FieldGroup? _adding;
    private FieldGroup? _editingGroup;
    private bool _editorExpanded;
    private JsonNode? _metadata;
    private int _version;
    private int _contextVersion;
    private int _userVersion;
    private bool _loading;

    private enum FieldGroup { Create, Filter, Column }

    private readonly JiraLoadingPanel _loadingPanel;

    public JiraFieldSettings(bool creation, JiraLoadingPanel loadingPanel)
    {
        _loadingPanel = loadingPanel;
        _create = creation;
        _rules = JiraFieldPreferences.Load(creation);
        IslandTheme.Apply(Resources, IslandPreferences.Load());
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative) });
        _visible.Content = creation ? "在建单表单显示" : "在任务表格显示为列";
        _filter.Content = "在任务列表显示为筛选条件";
        _filter.Visibility = creation ? Visibility.Collapsed : Visibility.Visible;
        _project.ItemsSource = new[] { "HB", "HDCS" };
        _type.ItemsSource = JiraCreateView.IssueTypes;
        _project.SelectedIndex = _type.SelectedIndex = 0;
        var refresh = JiraSettings.ActionButton("读取 Jira 字段", "\uE72C");
        refresh.Click += async (_, _) =>
        {
            using var loading = _loadingPanel.Begin("正在读取 Jira", "刷新字段目录和可选值");
            await Refresh();
        };
        var context = new StackPanel();
        context.Children.Add(Line("字段目录", refresh));
        context.Children.Add(Line("选项参考项目", _project));
        if (creation) context.Children.Add(Line("选项参考问题类型", _type));
        _notice.Margin = new Thickness(0, 6, 0, 0);
        context.Children.Add(_notice);
        Children.Add(Card(context));
        if (creation) AddGroup(FieldGroup.Create, "建单界面的字段");
        else
        {
            AddGroup(FieldGroup.Filter, "任务列表的筛选条件");
            AddGroup(FieldGroup.Column, "任务列表的表格字段");
        }

        _editor.Children.Add(_editorTitle);
        _capabilities.Margin = new Thickness(0, 5, 0, 8);
        _editor.Children.Add(_capabilities);
        _visibleRow = Line(creation ? "在建单表单显示" : "显示为表格列", _visible);
        _filterRow = Line("显示为筛选条件", _filter);
        _requiredRow = Line(creation ? "建单时必填" : "查询时必填", _required);
        _editor.Children.Add(_visibleRow);
        _editor.Children.Add(_filterRow);
        _editor.Children.Add(_requiredRow);
        StyleInput(_textDefault);
        StyleInput(_timeDefault);
        _timeDefault.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_timeDefault, Dock.Right);
        _dateEditor.Children.Add(_timeDefault);
        _dateEditor.Children.Add(_dateDefault);
        AutomationProperties.SetName(_dateDefault, "默认日期");
        AutomationProperties.SetName(_timeDefault, "默认时间");
        AutomationProperties.SetName(_selectDefault, "默认选项");
        AutomationProperties.SetName(_textDefault, "默认值");
        var defaultRow = new StackPanel { Margin = new Thickness(0, 9, 0, 10) };
        defaultRow.Children.Add(_defaultLabel);
        defaultRow.Children.Add(new Grid { Children = { _textDefault, _selectDefault, _dateEditor } });
        _editor.Children.Add(defaultRow);
        _save.Margin = new Thickness(0, 0, 8, 0);
        var close = JiraSettings.ActionButton("完成", "\uE73E");
        close.Margin = new Thickness(8, 0, 0, 0);
        close.Click += (_, _) =>
        {
            _editorExpanded = false;
            PlaceEditor();
        };
        _editor.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _save, _restore, close } });
        _editor.Children.Add(_editorNotice);
        _editorCard = Card(_editor);
        _editorCard.Margin = new Thickness(0, 5, 0, 8);
        _editorCard.Background = SettingsRows.Canvas;
        _editor.Visibility = Visibility.Collapsed;
        _save.Click += (_, _) => Save();
        _restore.Click += async (_, _) =>
        {
            if (_field.SelectedItem is not JiraCatalogField field) return;
            if (_create) _rules.Remove(field.Id);
            else
            {
                var rule = CurrentRule(field);
                _rules[field.Id] = _editingGroup == FieldGroup.Column
                    ? rule with { Visible = DefaultColumns.Contains(field.Id), ColumnDefaultValue = null }
                    : rule with { Filter = BuiltInFilters.Contains(field.Id), Required = false, DefaultValue = "", HasFilterDefault = false };
            }
            _adding = null;
            Persist();
            await ApplySelectedField();
        };
        _project.SelectionChanged += async (_, _) => { if (!_project.IsFiltering && _project.SelectedItem is not null) await UpdateContext(); };
        _type.SelectionChanged += async (_, _) => { if (!_type.IsFiltering && _type.SelectedItem is not null) await UpdateContext(); };
        _selectDefault.QueryChanged += async query =>
        {
            if (_field.SelectedItem is not JiraCatalogField field || field.Type is not ("user" or "array:user")) return;
            int current = ++_userVersion;
            if (query.Length == 0) return;
            await Task.Delay(240);
            if (current != _userVersion) return;
            try
            {
                var options = await new JiraClient().TaskUsers(field.Id, query);
                if (current == _userVersion) _selectDefault.ItemsSource = options;
            }
            catch (Exception ex) { if (current == _userVersion) _notice.Text = ex.Message; }
        };
        Loaded += async (_, _) => { if (_field.Items.Count == 0) await Refresh(); };
        UpdateButtons(false);
        RenderGroups();
    }

    private void AddGroup(FieldGroup group, string title)
    {
        var contents = new StackPanel();
        contents.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 0, 9) });
        var active = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        contents.Children.Add(active);
        var addition = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
        addition.Children.Add(new TextBlock { Text = "新增字段", Foreground = SettingsRows.Ink,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        var picker = Choice();
        picker.MinWidth = 0;
        picker.ToolTip = "输入字段名称或 ID 搜索";
        AutomationProperties.SetName(picker, "搜索可添加的" + title);
        var add = JiraSettings.ActionButton("添加字段", "\uE710");
        add.Margin = new Thickness(8, 0, 0, 0);
        add.IsEnabled = false;
        DockPanel.SetDock(add, Dock.Right);
        addition.Children.Add(new DockPanel { Children = { add, picker } });
        contents.Children.Add(addition);
        picker.SelectionChanged += (_, _) => add.IsEnabled = picker.SelectedItem is JiraCatalogField;
        add.Click += async (_, _) =>
        {
            if (picker.SelectedItem is JiraCatalogField field)
                await Edit(field, group, adding: true);
        };
        _groups.Add((group, active, addition, picker, add));
        Children.Add(Card(contents));
    }

    private async Task Edit(JiraCatalogField field, FieldGroup group, bool adding)
    {
        if (!adding && _adding is null && _editingGroup == group &&
            _field.SelectedItem is JiraCatalogField current && current.Id == field.Id)
        {
            _editorExpanded = !_editorExpanded;
            PlaceEditor();
            if (_editorExpanded) ScrollToEditor();
            return;
        }
        _editingGroup = group;
        _adding = adding ? group : null;
        _editorExpanded = true;
        _field.SelectedItem = field;
        var apply = ApplySelectedField();
        PlaceEditor();
        ScrollToEditor();
        await apply;
    }

    private void ScrollToEditor() =>
        Dispatcher.BeginInvoke(() => _editorCard.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);

    private void RenderGroups()
    {
        var fields = _catalog.ToDictionary(field => field.Id);
        DetachEditor();
        _fieldRows.Clear();
        foreach (var (group, active, _, picker, add) in _groups)
        {
            active.Children.Clear();
            active.Children.Add(FieldRow("已有字段", group == FieldGroup.Column ? "空值显示" : "默认值",
                group == FieldGroup.Column ? "状态" : "填写要求", null));
            var ids = group switch
            {
                FieldGroup.Create => (_type.SelectedItem switch
                    {
                        string type when JiraClient.IsSubtaskType(type) => new[] { "issuetype", "project", "parent" },
                        "Bug" => new[] { "issuetype", "project" },
                        _ => new[] { "issuetype", "project", DemandInput }
                    }).Concat(BuiltInCreate)
                    .Concat((_metadata?["fields"] as JsonObject)?.Where(field => field.Value?["required"]?.GetValue<bool>() == true)
                        .Select(field => field.Key) ?? []),
                FieldGroup.Filter => BuiltInFilters,
                _ => DefaultColumns
            };
            var activeIds = ids.Concat(_rules.Keys).Distinct().Where(id => IsIncluded(group, id)).ToHashSet();
            foreach (var id in ids.Concat(_rules.Keys).Distinct().Where(activeIds.Contains))
            {
                var field = fields.GetValueOrDefault(id);
                var rule = _rules.GetValueOrDefault(id);
                var label = group == FieldGroup.Create && CreateLabels.TryGetValue(id, out var formLabel)
                    ? formLabel : field?.Name ?? rule?.Name ?? FieldNames.GetValueOrDefault(id) ?? id;
                bool required = rule?.Required == true || (group == FieldGroup.Create &&
                    (id is "project" or "issuetype" or DemandInput or "parent" ||
                     _metadata?["fields"]?[id]?["required"]?.GetValue<bool>() == true));
                string requirement = group == FieldGroup.Column ? "显示中" : required ? "必填" : "选填";
                string defaultValue = FieldDefault(group, id, rule);
                var edit = JiraSettings.ActionButton("编辑", "\uE70F");
                edit.HorizontalAlignment = HorizontalAlignment.Right;
                edit.VerticalAlignment = VerticalAlignment.Center;
                edit.IsEnabled = field is not null;
                edit.Click += async (_, _) => { if (field is not null) await Edit(field, group, adding: false); };
                var row = new StackPanel { Children = { FieldRow(label, defaultValue, requirement, edit) } };
                _fieldRows[(group, id)] = (row, edit, label);
                active.Children.Add(row);
            }
            if (activeIds.Count == 0)
                active.Children.Add(new TextBlock { Text = "尚未添加字段", Foreground = SettingsRows.Muted });
            picker.ResetInput();
            picker.ItemsSource = _catalog.Where(field => !activeIds.Contains(field.Id) &&
                (group != FieldGroup.Filter || field.Clause.Length > 0) &&
                (group != FieldGroup.Create || _metadata?["fields"]?[field.Id] is not null)).ToArray();
            add.IsEnabled = false;
        }
        PlaceEditor();
    }

    private void DetachEditor()
    {
        if (_editorCard?.Parent is Panel oldParent) oldParent.Children.Remove(_editorCard);
    }

    private void PlaceEditor()
    {
        DetachEditor();
        foreach (var (key, row) in _fieldRows)
        {
            bool open = _editorExpanded && _adding is null && key.Group == _editingGroup &&
                _field.SelectedItem is JiraCatalogField active && key.Id == active.Id;
            var text = open ? "收起" : "编辑";
            JiraSettings.SetButtonLabel(row.Edit, text, open ? "\uE70E" : "\uE70F", $"{text} {row.Label}");
            row.Edit.ToolTip = $"{text} {row.Label}";
            row.Edit.Background = open ? SettingsRows.Selection : SettingsRows.Hover;
        }
        if (!_editorExpanded || _editingGroup is not { } group || _field.SelectedItem is not JiraCatalogField field) return;
        if (_adding is null && _fieldRows.TryGetValue((group, field.Id), out var rowHost))
            rowHost.Row.Children.Add(_editorCard);
        else
            _groups.First(item => item.Group == group).Addition.Children.Add(_editorCard);
    }

    private string FieldDefault(FieldGroup group, string id, JiraFieldRule? rule)
    {
        if (group == FieldGroup.Column) return string.IsNullOrWhiteSpace(rule?.ColumnDefaultValue) ? "—" : rule.ColumnDefaultValue;
        if (rule?.DefaultValue is { Length: > 0 } value)
        {
            var option = JiraClient.Items(_metadata?["fields"]?[id]?["allowedValues"])
                .FirstOrDefault(entry => JiraClient.Text(entry["id"]) == value);
            return option is null ? value : JiraClient.Text(option["value"] ?? option["name"]);
        }
        if (group == FieldGroup.Filter) return id == "customfield_10108" && (rule is null || rule.HasFilterDefault == false)
            ? "当前 Jira 登录账号" : "—";
        return id switch
        {
            "issuetype" => "开发",
            "customfield_19100" => JiraCreateView.DefaultProduct,
            "customfield_10108" or "customfield_10202" => "当前 Jira 登录账号",
            "customfield_16100" => "否",
            "summary" or "customfield_10204" or "customfield_12914" => "从需求单带出",
            "description" => "自动填入需求链接",
            "customfield_20800" => "0",
            "customfield_20900" => "未使用",
            "project" when JiraClient.IsSubtaskType(_type.SelectedItem as string) => "从主任务带出",
            "project" => JiraCreateView.DefaultProject,
            _ => "—"
        };
    }

    private static FrameworkElement FieldRow(string label, string value, string requirement, Button? edit)
    {
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        AddText(label, 0, edit is null ? SettingsRows.Muted : SettingsRows.Ink);
        AddText(value, 1, SettingsRows.Muted);
        if (requirement == "显示中")
        {
            var pill = DisplayedPill(requirement);
            Grid.SetColumn(pill, 2);
            columns.Children.Add(pill);
        }
        else
        {
            var requirementText = AddText(requirement, 2, SettingsRows.Muted);
            if (requirement == "必填") requirementText.SetResourceReference(TextBlock.ForegroundProperty, "JiraRequiredText");
            if (requirement == "选填") requirementText.SetResourceReference(TextBlock.ForegroundProperty, "JiraActionBlue");
        }
        if (edit is not null)
        {
            Grid.SetColumn(edit, 3);
            columns.Children.Add(edit);
        }
        return new Border { Child = columns, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 4, 0, 4), MinHeight = 32 };

        TextBlock AddText(string text, int column, System.Windows.Media.Brush brush)
        {
            var block = new TextBlock { Text = text, Foreground = brush, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = edit is null ? FontWeights.SemiBold : FontWeights.Normal, ToolTip = text,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            Grid.SetColumn(block, column);
            columns.Children.Add(block);
            return block;
        }
    }

    private static Border DisplayedPill(string text)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6,
            Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "JiraPositiveText");
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "JiraPositiveText");
        var pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 3, 8, 3),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, label } } };
        pill.SetResourceReference(Border.BackgroundProperty, "JiraPositiveFill");
        return pill;
    }

    private bool IsIncluded(FieldGroup group, string id)
    {
        var rule = _rules.GetValueOrDefault(id);
        return group switch
        {
            FieldGroup.Create => id is "project" or "issuetype" or DemandInput ||
                (id == "parent" && JiraClient.IsSubtaskType(_type.SelectedItem as string)) ||
                (BuiltInCreate.Contains(id) || _metadata?["fields"]?[id] is not null) &&
                (rule?.Visible ?? (BuiltInCreate.Contains(id) || _metadata?["fields"]?[id]?["required"]?.GetValue<bool>() == true)),
            FieldGroup.Filter => rule?.Filter ?? BuiltInFilters.Contains(id),
            _ => rule?.Visible ?? DefaultColumns.Contains(id)
        };
    }

    private static Border Card(FrameworkElement content) => new()
    {
        Child = content, Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule,
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(13, 11, 13, 12),
        Margin = new Thickness(0, 0, 0, 11)
    };

    private static FrameworkElement Line(string text, FrameworkElement control)
    {
        var label = new TextBlock { Text = text, Foreground = SettingsRows.Ink, Margin = new Thickness(0, 0, 10, 0),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (control is CheckBox check) SettingsRows.StyleToggle(check, text);
        else AutomationProperties.SetName(control, text);
        DockPanel.SetDock(control, Dock.Right);
        return new Border { BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 5, 0, 6), Child = new DockPanel { Children = { control, label } } };
    }

    private static void StyleInput(TextBox input)
    {
        input.MinHeight = 35;
        input.Padding = new Thickness(9, 4, 9, 4);
        input.Background = SettingsRows.Field;
        input.BorderBrush = SettingsRows.Rule;
        input.Foreground = SettingsRows.Ink;
        input.CaretBrush = SettingsRows.Accent;
    }

    private async Task Refresh()
    {
        if (_loading) return;
        _loading = true;
        _notice.Text = "正在读取 Jira 字段…";
        try
        {
            var client = new JiraClient();
            var catalog = await client.FieldCatalog();
            _catalog = AddCoreFields(catalog);
            if (!_create)
            {
                var selectedProject = ReferenceProject;
                var projects = await client.TaskFilterOptions("project");
                _project.ItemsSource = projects;
                _project.SelectedItem = projects.FirstOrDefault(option => option.Id == selectedProject) ?? projects.FirstOrDefault();
            }
            var selectedId = (_field.SelectedItem as JiraCatalogField)?.Id;
            _field.ItemsSource = _catalog;
            if (selectedId is not null) _field.SelectedItem = _catalog.FirstOrDefault(field => field.Id == selectedId);
            _notice.Text = $"已读取 {catalog.Length} 个字段。";
            await UpdateContext();
        }
        catch (Exception ex) { _notice.Text = ex.Message; }
        finally { _loading = false; RenderGroups(); }
    }

    private JiraCatalogField[] AddCoreFields(JiraCatalogField[] catalog)
    {
        JiraCatalogField[] core = [new("key", "任务单号", "issuekey", "key"), new("parent", "父任务", "issuelink", "parent")];
        if (_create) core = [..core, new(DemandInput, CreateLabels[DemandInput], "workflow", "")];
        return catalog.Concat(core.Where(field => !catalog.Any(item => item.Id == field.Id)))
            .OrderBy(field => field.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private async Task UpdateContext()
    {
        int version = ++_contextVersion;
        try
        {
            _metadata = null;
            if (_create && ReferenceProject is string project && _type.SelectedItem is string type)
            {
                using var loading = _loading ? null : _loadingPanel.Begin("正在读取 Jira", $"加载 {project} 的{type}字段");
                var metadata = await new JiraClient().Metadata(project, type);
                if (version != _contextVersion) return;
                _metadata = metadata;
            }
            RenderGroups();
            await ApplySelectedField();
        }
        catch (Exception ex)
        {
            if (version != _contextVersion) return;
            RenderGroups();
            _notice.Text = ex.Message;
        }
    }

    private async Task ApplySelectedField()
    {
        int version = ++_version;
        ++_userVersion;
        _editorNotice.Text = "";
        UpdateButtons(false);
        _selectDefault.Visibility = Visibility.Collapsed;
        _textDefault.Visibility = Visibility.Visible;
        _dateEditor.Visibility = Visibility.Collapsed;
        if (_field.SelectedItem is not JiraCatalogField field)
        {
            _editor.Visibility = Visibility.Collapsed;
            return;
        }
        _editor.Visibility = Visibility.Visible;
        bool editingColumn = _editingGroup == FieldGroup.Column;
        bool editingFilter = _editingGroup == FieldGroup.Filter;
        _visibleRow.Visibility = editingFilter ? Visibility.Collapsed : Visibility.Visible;
        _filterRow.Visibility = editingFilter ? Visibility.Visible : Visibility.Collapsed;
        _requiredRow.Visibility = editingColumn ? Visibility.Collapsed : Visibility.Visible;
        _defaultLabel.Text = editingColumn ? "Jira 字段为空时显示" : "默认值";
        string label = _create && CreateLabels.TryGetValue(field.Id, out var formLabel) ? formLabel : field.Name;
        _editorTitle.Text = (_adding is null ? "" : "添加 · ") + label;
        var fieldMeta = _metadata?["fields"]?[field.Id];
        bool serverRequired = fieldMeta?["required"]?.GetValue<bool>() == true;
        bool fixedCreate = _create && field.Id is "project" or "issuetype" or "parent" or DemandInput;
        bool workflow = _create && field.Id is "parent" or DemandInput;
        bool canFilter = field.Clause.Length > 0;
        _rules.TryGetValue(field.Id, out var rule);
        string defaultValue = editingColumn ? rule?.ColumnDefaultValue ?? "" : rule?.DefaultValue ?? "";
        _visible.IsChecked = fixedCreate || _adding is FieldGroup.Create or FieldGroup.Column ||
            (rule?.Visible ?? (_create ? IsIncluded(FieldGroup.Create, field.Id) : DefaultColumns.Contains(field.Id)));
        _filter.IsChecked = _adding == FieldGroup.Filter || (rule?.Filter ?? BuiltInFilters.Contains(field.Id));
        _required.IsChecked = workflow || serverRequired || rule?.Required == true;
        _visible.IsEnabled = !fixedCreate;
        _filter.IsEnabled = canFilter;
        _required.IsEnabled = !workflow && !serverRequired && (_create || canFilter);
        _capabilities.Text = field.Id switch
        {
            DemandInput => "用于读取 PH 或 PRP 的需求信息，并在创建后关联需求。",
            "parent" when workflow => "输入 HB 或 HDCS 主任务单号后，自动确定子任务所属项目。",
            _ => fixedCreate ? "此字段用于确定建单范围，可以设默认值。"
            : _create && fieldMeta is null ? "当前参考项目和问题类型的创建表单没有此字段。"
            : serverRequired ? "Jira 要求此字段必填。隐藏时需提供可用默认值。"
            : !_create && !canFilter ? "Jira 未开放这个字段的查询，仍可显示为列。" : ""
        };
        if (workflow)
        {
            _textDefault.Visibility = Visibility.Collapsed;
            return;
        }
        _textDefault.Text = defaultValue;
        if (field.Type is "date" or "datetime")
        {
            _textDefault.Visibility = Visibility.Collapsed;
            _dateEditor.Visibility = Visibility.Visible;
            var parsed = DateTime.TryParse(defaultValue, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date);
            _dateDefault.SelectedDate = parsed ? date.Date : null;
            _timeDefault.Text = parsed ? date.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            _timeDefault.Visibility = field.Type == "datetime" ? Visibility.Visible : Visibility.Collapsed;
        }
        _selectDefault.ItemsSource = null;
        _selectDefault.ResetInput();
        try
        {
            var pending = field.Type is "date" or "datetime" ? null : DefaultOptions(field, fieldMeta);
            using var loading = pending is { IsCompleted: false } && !_loading
                ? _loadingPanel.Begin("正在读取 Jira", $"加载「{label}」的可选值") : null;
            var options = pending is null ? null : await pending;
            if (version != _version) return;
            if (options is not null)
            {
                _textDefault.Visibility = Visibility.Collapsed;
                _selectDefault.Visibility = Visibility.Visible;
                var values = options.ToList();
                if (defaultValue.Length > 0 && !values.Any(x => x.Id == defaultValue))
                    values.Insert(0, new JiraOption(defaultValue, defaultValue));
                _selectDefault.ItemsSource = values;
                _selectDefault.SelectedItem = values.FirstOrDefault(x => x.Id == defaultValue);
            }
        }
        catch (Exception ex) { if (version == _version) _editorNotice.Text = ex.Message; }
        if (version == _version) UpdateButtons(true);
    }

    private async Task<JiraOption[]?> DefaultOptions(JiraCatalogField field, JsonNode? meta)
    {
        if (field.Type is "user" or "array:user") return [];
        var values = JiraClient.Items(meta?["allowedValues"]).Select(value =>
        {
            var label = JiraClient.Text(value["value"] ?? value["name"]);
            return new JiraOption(_create ? JiraClient.Text(value["id"] ?? value["value"] ?? value["name"]) : label, label);
        }).Where(x => x.Id.Length > 0).ToArray();
        if (values.Length > 0 && field.Id is not ("project" or "issuetype")) return values;
        if (_create && field.Id is "project" or "issuetype")
            return (field.Id == "project" ? new[] { "HB", "HDCS" } : JiraCreateView.IssueTypes)
                .Select(value => new JiraOption(value, value)).ToArray();
        if (field.Id is "project" or "issuetype" or "status" or "priority" or "resolution")
            return await new JiraClient().TaskFilterOptions(field.Id);
        if (field.Id == "fixVersions" && ReferenceProject is string project)
            return await new JiraClient().TaskVersions(project);
        if (field.Id == "customfield_19100" && _metadata is not null && meta is not null)
        {
            var projectId = JiraClient.Text(JiraClient.Items(_metadata["fields"]?["project"]?["allowedValues"]).FirstOrDefault()?["id"]);
            var id = JiraClient.Text(_metadata["id"]);
            return (await new JiraClient().StandardProducts(projectId, id)).Select(x => new JiraOption(x, x)).ToArray();
        }
        if (!_create && ReferenceProject is string context)
        {
            var metadata = await new JiraClient().Metadata(context, "开发");
            if (field.Id == "customfield_19100" && metadata["fields"]?[field.Id] is not null)
            {
                var projectId = JiraClient.Text(JiraClient.Items(metadata["fields"]?["project"]?["allowedValues"]).FirstOrDefault()?["id"]);
                return (await new JiraClient().StandardProducts(projectId, JiraClient.Text(metadata["id"])))
                    .Select(value => new JiraOption(value, value)).ToArray();
            }
            return JiraClient.Items(metadata["fields"]?[field.Id]?["allowedValues"])
                .Select(value => JiraClient.Text(value["value"] ?? value["name"])).Where(value => value.Length > 0)
                .Select(value => new JiraOption(value, value)).ToArray() is { Length: > 0 } found ? found : null;
        }
        return null;
    }

    private void Save()
    {
        if (_field.SelectedItem is not JiraCatalogField field) return;
        var value = _selectDefault.Visibility == Visibility.Visible
            ? (_selectDefault.SelectedItem as JiraOption)?.Id ?? "" : _textDefault.Text.Trim();
        if (_dateEditor.Visibility == Visibility.Visible)
        {
            value = "";
            if (_dateDefault.SelectedDate is { } date)
            {
                if (_timeDefault.Visibility == Visibility.Visible)
                {
                    if (!TimeOnly.TryParseExact(_timeDefault.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    {
                        _editorNotice.Text = "请输入有效的 24 小时时间，例如 14:30。";
                        return;
                    }
                    var moment = new DateTimeOffset(date.Date.Add(time.ToTimeSpan()));
                    value = moment.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
                }
                else value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        if (_create && _required.IsChecked == true && _visible.IsChecked != true && value.Length == 0)
        {
            _editorNotice.Text = "隐藏必填字段前，请先设置默认值。";
            return;
        }
        var rule = CurrentRule(field);
        _rules[field.Id] = _editingGroup switch
        {
            FieldGroup.Column => rule with { Visible = _visible.IsChecked == true, ColumnDefaultValue = value },
            FieldGroup.Filter => rule with { Filter = _filter.IsEnabled && _filter.IsChecked == true,
                Required = _required.IsChecked == true, DefaultValue = value, HasFilterDefault = true },
            _ => rule with { Visible = _visible.IsChecked == true, Required = _required.IsChecked == true, DefaultValue = value }
        };
        _adding = null;
        Persist();
        _editorTitle.Text = field.Name;
    }

    private JiraFieldRule CurrentRule(JiraCatalogField field) => _rules.GetValueOrDefault(field.Id) ??
        new JiraFieldRule(field.Id, field.Name, field.Type, field.Clause,
            _create ? IsIncluded(FieldGroup.Create, field.Id) : DefaultColumns.Contains(field.Id),
            !_create && BuiltInFilters.Contains(field.Id), false, "", HasFilterDefault: false);

    private void Persist()
    {
        try
        {
            JiraFieldPreferences.Save(_create, _rules);
            RenderGroups();
            _editorNotice.Text = "字段配置已保存。";
        }
        catch (Exception ex) { _editorNotice.Text = ex.Message; }
    }

    private void UpdateButtons(bool enabled) => _save.IsEnabled = _restore.IsEnabled = enabled;

    private string? ReferenceProject => _project.SelectedItem switch
    {
        JiraOption option => option.Id,
        string key => key,
        _ => null
    };

    private static JiraChoiceBox Choice()
    {
        var box = new JiraChoiceBox { MinWidth = 235 };
        box.SetResourceReference(StyleProperty, "JiraComboBoxStyle");
        return box;
    }

    public static readonly string[] DefaultColumns = ["key", "summary", "status", "customfield_10300", "customfield_10301",
        "customfield_10110", "customfield_10106", "assignee", "customfield_10108", "customfield_10109", "fixVersions",
        "customfield_10302", "customfield_10205", "project", "issuetype", "customfield_10202", "customfield_10200", "customfield_10107"];

    private static readonly Dictionary<string, string> FieldNames = new()
    {
        ["key"] = "任务单号", ["project"] = "项目", ["issuetype"] = "问题类型", ["parent"] = "父任务",
        ["summary"] = "主题", ["status"] = "状态", ["description"] = "描述", ["assignee"] = "经办人",
        ["customfield_10204"] = "客户项目", ["customfield_12914"] = "需求来源部门", ["customfield_19100"] = "标准产品",
        ["fixVersions"] = "解决版本", ["customfield_10108"] = "开发人", ["customfield_10109"] = "测试人",
        ["customfield_10202"] = "设计人", ["customfield_10302"] = "计划设计完成时间", ["customfield_10205"] = "计划开发完成时间",
        ["customfield_10300"] = "计划设计工时", ["customfield_10301"] = "实际设计工时", ["customfield_10110"] = "计划开发工时",
        ["customfield_10106"] = "实际开发工时", ["customfield_10200"] = "计划测试工时", ["customfield_10107"] = "实际测试工时",
        ["customfield_16100"] = "预排期", ["customfield_20800"] = "AI 工时", ["customfield_20900"] = "AI 模式"
    };

    private static readonly Dictionary<string, string> CreateLabels = new()
    {
        ["issuetype"] = "任务类型", ["project"] = "目标项目", ["parent"] = "主任务单号（HB / HDCS）",
        [DemandInput] = "需求单号（PH / PRP）",
        ["customfield_10108"] = "开发人", ["customfield_10109"] = "测试人",
        ["customfield_10202"] = "设计人", ["fixVersions"] = "解决版本",
        ["customfield_20800"] = "AI 工时", ["customfield_20900"] = "AI 模式"
    };
}
