using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed class JiraCreateView : DockPanel
{
    internal static readonly string[] IssueTypes = ["开发", "Sub-开发", "Bug"];
    private readonly JiraChoiceBox _type = Choices(IssueTypes);
    private readonly JiraChoiceBox _project = Choices("HB", "HDCS");
    private readonly TextBox _key = Input();
    private readonly TextBox _subject = Input();
    private readonly TextBox _customer = Input();
    private readonly ComboBox _department = Choices();
    private readonly ComboBox _demand = Choices();
    private readonly ComboBox _aiMode = Choices();
    private readonly ComboBox _preschedule = Choices();
    private readonly TextBox _developer = Input();
    private readonly TextBox _tester = Input();
    private readonly TextBox _designer = Input();
    private readonly TextBox _versions = Input();
    private JiraOption[] _versionOptions = [];

    private readonly ComboBox _product = Choices();
    private readonly TextBox _aiHours = Input("0");
    private readonly TextBox _developmentHours = Input();
    private readonly TextBox _designHours = Input();
    private readonly TextBox _testHours = Input();
    private readonly TextBox _description = Input();
    private readonly DatePicker _designDate = DateInput();
    private readonly DatePicker _developmentDate = DateInput();
    private readonly TextBlock _status = Label("");
    private readonly Button _create = Button("创建并关联", primary: true);
    private readonly Button _open = Button("打开任务");
    private readonly Button _next = Button("新建下一单");
    private readonly StackPanel _body = new() { Margin = new Thickness(0, 0, 8, 0) };

    private string? _parentKey;
    private JsonNode? _parentFields;
    private string? _demandKey;
    private string? _issueType;
    private string? _created;
    private bool _linked;
    private bool _unknown;
    private bool _busy;
    private string _sourceDepartment = "";
    private string? _metadataProject;
    private JsonNode? _creationFields;
    private readonly Dictionary<string, (FrameworkElement Editor, FrameworkElement Container, string Label)> _configuredFields = [];
    private readonly StackPanel _additionalFields = new();
    private Dictionary<string, JiraFieldRule> _fieldRules = JiraFieldPreferences.Load(true);
    public bool HoldsKeyboard { get; private set; }
    public event Action<bool>? EditingChanged;
    private readonly TextBlock _source = Label("需求单号（PH / PRP）");
    private readonly TextBlock _link = Label("");
    private bool _wasBug;

    internal Button PopOut { get; } = Button("独立窗口 ↗");
    internal bool Detached { get; set; }

    public JiraCreateView()
    {
        _versions.AcceptsReturn = true;
        _versions.ToolTip = "填写 Jira 中的完整版本名称，每行一个";
        _description.AcceptsReturn = true;
        _description.TextWrapping = TextWrapping.Wrap;
        _description.MinHeight = 86;
        _key.Tag = "输入来源单号";
        _subject.Tag = "填写任务主题";
        _versions.Tag = "每行填写一个版本名称";
        _developer.Tag = _designer.Tag = _tester.Tag = "Jira 登录用户名";
        _description.VerticalContentAlignment = VerticalAlignment.Top;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative)
        });
        PreviewMouseDown += (_, _) =>
        {
            if (Detached || HoldsKeyboard) return;
            HoldsKeyboard = true;
            EditingChanged?.Invoke(true);
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        SetDock(PopOut, Dock.Right);
        header.Children.Add(PopOut);
        header.Children.Add(Label("Jira 建单", 20, title: true));
        SetDock(header, Dock.Top);
        Children.Add(header);

        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { _open, _next, _create } };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 0, 8, 0);
        footer.Children.Add(_status);
        _create.Click += async (_, _) => await Run(Submit);
        _open.Click += (_, _) =>
        {
            if (_created is not null)
                Process.Start(new ProcessStartInfo(JiraClient.Site + "/browse/" + _created) { UseShellExecute = true });
        };
        _next.Click += (_, _) => Reset();
        SetDock(footer, Dock.Bottom);
        Children.Add(footer);

        var load = Button("读取 Jira", primary: true);
        load.MinHeight = 36;
        DockPanel.SetDock(load, Dock.Right);
        load.Margin = new Thickness(8, 0, 0, 0);
        var sourceInput = new DockPanel { Children = { load, _key } };
        AutomationProperties.SetName(_key, "来源单号");
        load.Click += async (_, _) => await Run(ReadSource);
        _type.SelectionChanged += async (_, _) =>
        {
            if (_type.IsFiltering || _type.SelectedItem is null) return;
            if (_wasBug != IsBug)
            {
                foreach (var (_, entry) in _configuredFields)
                    PrefillFromParent(entry.Editor, null);
                _key.Clear();
                _wasBug = IsBug;
            }
            ResetSource();
            ClearMetadata();
            if (IsSubtask)
            {
                _project.SelectedIndex = -1;
                _status.Text = "读取 HB 或 HDCS 父任务后加载下拉选项。";
            }
            else if (!_busy && _project.SelectedItem is string)
            {
                await Run(async () => await LoadMetadata(new JiraClient()));
            }
            else
            {
                _status.Text = "选择目标项目后加载下拉选项。";
            }
        };
        _project.SelectionChanged += async (_, _) =>
        {
            if (_busy || IsSubtask || _project.IsFiltering || _project.SelectedItem is null) return;
            ClearMetadata();
            if (_project.SelectedItem is string) await Run(async () => await LoadMetadata(new JiraClient()));
        };
        _key.TextChanged += (_, _) => { if (!_busy) ResetSource(); };
        _demand.SelectionChanged += async (_, _) =>
        {
            if (!_busy && _demand.SelectedItem is string key)
                await Run(async () => await LoadDemand(new JiraClient(), key));
        };
        _demand.AddHandler(PreviewKeyDownEvent, new KeyEventHandler(async (_, e) =>
        {
            if (e.Key == Key.Enter && _demand.ItemsSource is string[] { Length: 0 })
            {
                e.Handled = true;
                await Run(async () => await LoadDemand(new JiraClient(), ParseKey(_demand.Text, "PH|PRP")));
            }
        }), handledEventsToo: true);
        _key.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await Run(ReadSource);
            }
        };
        _type.SelectedItem = _fieldRules.GetValueOrDefault("issuetype")?.DefaultValue;
        if (_type.SelectedIndex < 0) _type.SelectedIndex = 0;

        var body = _body;
        body.Children.Add(Section("建单信息", Row(Field("任务类型", _type), Field("目标项目", _project))));
        var sourceCard = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = new StackPanel { Children = { _source, sourceInput, _demand, _link } }
        };
        sourceCard.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        sourceCard.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        _source.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        _source.FontSize = 13;
        _source.FontWeight = FontWeights.SemiBold;
        body.Children.Add(sourceCard);
        _source.Margin = new Thickness(0, 0, 0, 6);
        _link.Margin = new Thickness(0, 4, 0, 0);
        _link.TextWrapping = TextWrapping.Wrap;
        _developer.ToolTip = _tester.ToolTip = _designer.ToolTip = "填写 Jira 登录用户名";
        body.Children.Add(Section("任务信息",
            BoundField("summary", "主题", _subject),
            Row(BoundField("customfield_10204", "客户项目", _customer), BoundField("customfield_12914", "需求来源部门", _department)),
            Row(BoundField("customfield_19100", "标准产品", _product), BoundField("fixVersions", "解决版本 · 每行一个", _versions)),
            Row(BoundField("customfield_10108", "开发人账号", _developer), BoundField("customfield_10109", "测试人账号", _tester)),
            BoundField("customfield_10202", "设计人账号", _designer),
            BoundField("description", "描述", _description)));
        body.Children.Add(Section("计划排期",
            Row(BoundField("customfield_10302", "计划设计完成时间", _designDate), BoundField("customfield_10205", "计划开发完成时间", _developmentDate)),
            Row(BoundField("customfield_10300", "计划设计工时", _designHours), BoundField("customfield_10110", "计划开发工时", _developmentHours)),
            Row(BoundField("customfield_10200", "计划测试工时", _testHours), BoundField("customfield_16100", "预排期", _preschedule))));
        body.Children.Add(Section("AI 使用",
            Row(BoundField("customfield_20800", "AI 工时", _aiHours), BoundField("customfield_20900", "AI 模式", _aiMode))));
        body.Children.Add(_additionalFields);
        Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        UpdateActions();
        ApplyFieldRules();
        Loaded += (_, _) =>
        {
            if (!IsSubtask) ApplyDefault("project", _project);
        };
        JiraFieldPreferences.Changed += creation =>
        {
            if (!creation) return;
            _fieldRules = JiraFieldPreferences.Load(true);
            ApplyFieldRules();
        };
    }

    private bool IsSubtask => _type.SelectedItem as string == "Sub-开发";
    private bool IsBug => _type.SelectedItem as string == "Bug";

    public void ReleaseKeyboard()
    {
        if (!HoldsKeyboard) return;
        HoldsKeyboard = false;
        EditingChanged?.Invoke(false);
    }

    private void ResetSource()
    {
        if (_parentFields is not null)
        {
            foreach (var (_, entry) in _configuredFields)
                PrefillFromParent(entry.Editor, null);
        }
        _parentFields = null;
        _parentKey = _demandKey = null;
        _sourceDepartment = "";
        _demand.ItemsSource = null;
        _demand.Visibility = Visibility.Collapsed;
        _source.Text = IsSubtask ? "父任务单号（HB / HDCS）" : "需求单号（PH / PRP）";
        _source.Visibility = _key.Visibility = IsBug ? Visibility.Collapsed : Visibility.Visible;
        _key.Tag = IsSubtask ? "输入 HB 或 HDCS 父任务单号" : "输入需求单号或粘贴 Jira 链接";
        _project.IsEnabled = !IsSubtask;
        _link.Text = "";
        UpdateActions();
    }

    private void ClearMetadata()
    {
        _issueType = null;
        _creationFields = null;
        _department.ItemsSource = _preschedule.ItemsSource = _aiMode.ItemsSource = _product.ItemsSource = null;
        ApplyFieldRules();
        UpdateActions();
    }

    private async Task ReadSource()
    {
        if (_type.SelectedItem is null) throw new InvalidOperationException("请先选择任务类型。");
        ResetSource();
        if (!IsSubtask && string.IsNullOrWhiteSpace(_key.Text) && _project.SelectedItem is string)
        {
            await LoadMetadata(new JiraClient());
            return;
        }
        string key = ParseKey(_key.Text, IsSubtask ? "HB|HDCS" : "PH|PRP");
        var client = new JiraClient();
        if (!IsSubtask)
        {
            await LoadDemand(client, key);
            return;
        }
        var parent = await client.Issue(key, allFields: true);
        var fields = parent["fields"]!;
        if (fields["issuetype"]?["subtask"]?.GetValue<bool>() == true)
            throw new InvalidOperationException("请填写普通任务单号作为父任务。");
        _parentKey = JiraClient.Text(parent["key"]);
        _parentFields = fields;
        _project.SelectedItem = JiraClient.Text(fields["project"]?["key"]);
        var demands = JiraClient.Items(fields["issuelinks"])
            .Where(link => JiraClient.Text(link["type"]?["id"]) == "10600")
            .Select(link => JiraClient.Text(link["inwardIssue"]?["key"]))
            .Where(x => Regex.IsMatch(x, @"\A(?:PH|PRP)-\d+\z")).Distinct().ToArray();
        await LoadMetadata(client);
        if (demands.Length == 1)
        {
            await LoadDemand(client, demands[0]);
            return;
        }
        _demand.Visibility = Visibility.Visible;
        _demand.ItemsSource = demands;
        _demand.Text = "";
        _link.Text = demands.Length > 0 ? "请选择要关联的需求单。" : "父任务没有可读取的需求关联。请输入 PH / PRP 单号后按 Enter。";
    }

    private async Task LoadDemand(JiraClient client, string key)
    {
        _demandKey = null;
        var issue = await client.Issue(key);
        var fields = issue["fields"]!;
        _demandKey = JiraClient.Text(issue["key"]);
        if (IsSubtask)
        {
            _link.Text = $"父任务 {_parentKey} · 实现以下需求 → {_demandKey}";
            _status.Text = "请确认从父任务带出的字段后提交。";
            return;
        }
        _subject.Text = JiraClient.Text(fields["summary"]);
        _customer.Text = JiraClient.Text(fields["customfield_10204"]);
        _sourceDepartment = JiraClient.Text(fields["customfield_12914"]?["value"]);
        _aiHours.Text = _fieldRules.GetValueOrDefault("customfield_20800")?.DefaultValue is { Length: > 0 } hours ? hours : "0";
        _description.Text = $"# 需求见\r\nhttp://jira6.app.hd123.cn/jira/browse/{_demandKey}";
        _link.Text = (_parentKey is null ? "" : $"父任务 {_parentKey} · ") + $"实现以下需求 → {_demandKey}";
        if (_project.SelectedItem is string) await LoadMetadata(client, useSourceDefaults: true);
        else
        {
            _department.SelectedIndex = _aiMode.SelectedIndex = -1;
            _status.Text = "需求已读取，请选择目标项目。";
        }
    }

    private async Task LoadMetadata(JiraClient client, bool useSourceDefaults = false)
    {
        if (_project.SelectedItem is not string project) return;
        string? department = !useSourceDefaults ? (_department.SelectedItem as JiraOption)?.Label : null;
        string? mode = !useSourceDefaults ? (_aiMode.SelectedItem as JiraOption)?.Label : null;
        string? preschedule = (_preschedule.SelectedItem as JiraOption)?.Label;
        var metadata = await client.Metadata(project, (string)_type.SelectedItem);
        var fields = metadata["fields"]!;
        _creationFields = fields;
        var typeId = JiraClient.Text(metadata["id"]);
        var projectId = JiraClient.Text(JiraClient.Items(fields["project"]?["allowedValues"]).FirstOrDefault()?["id"]);
        var product = _product.SelectedItem as string;
        bool sameProject = _metadataProject == project;
        if (_metadataProject != project)
        {
            _versions.Clear();
            _metadataProject = project;
        }
        _versionOptions = Options(fields, "fixVersions").ToArray();

        SetOptions(_department, Options(fields, "customfield_12914"), department ?? _sourceDepartment);
        SetOptions(_aiMode, Options(fields, "customfield_20900"),
            mode ?? _fieldRules.GetValueOrDefault("customfield_20900")?.DefaultValue ?? "未使用");
        SetOptions(_preschedule, Options(fields, "customfield_16100"), preschedule);
        _issueType = typeId;
        ApplyFieldRules();
        try
        {
            if (fields["customfield_19100"] is not null)
            {
                _product.ItemsSource = await client.StandardProducts(projectId, typeId);
                _product.SelectedItem = sameProject ? product : null;
                ApplyDefault("customfield_19100", _product);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            if (_product.Items.Count == 0)
            {
                PrefillParentFields();
                _status.Text = $"其他选项已加载。标准产品加载失败，请点「读取 Jira」重试。{ex.Message}";
                return;
            }
        }
        PrefillParentFields();
        _status.Text = IsBug ? "请填写 Bug 信息后提交。"
            : _demandKey is null ? "下拉选项已加载，请读取需求单。"
            : _customer.Text.Length == 0 || _department.SelectedItem is null
                ? "请补填或确认客户项目与需求来源部门。" : "请填写其余字段后提交。";
    }

    private static IEnumerable<JiraOption> Options(JsonNode fields, string id) =>
        JiraClient.Items(fields[id]?["allowedValues"])
            .Where(x => x["archived"]?.GetValue<bool>() != true)
            .Select(x => new JiraOption(JiraClient.Text(x["id"]), JiraClient.Text(x["value"] ?? x["name"])));

    private static void SetOptions(ComboBox box, IEnumerable<JiraOption> options, string? selected)
    {
        var choices = options.ToArray();
        box.ItemsSource = choices;
        box.SelectedItem = choices.FirstOrDefault(x => x.Label == selected || x.Id == selected);
    }

    private async Task Submit()
    {
        string? demandKey = _demandKey;
        if ((!IsBug && demandKey is null) || _unknown || _linked) return;
        var client = new JiraClient();
        bool retryLink = _created is not null;
        if (_created is null)
        {
            var fields = BuildFields();
            try { _created = await client.Create(fields); }
            catch (HttpRequestException ex) when (ex.StatusCode is not null && (int)ex.StatusCode < 500) { throw; }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith("Jira 拒绝请求", StringComparison.Ordinal)) { throw; }
            catch (Exception)
            {
                _unknown = true;
                _status.Text = "创建结果待确认，请先在 Jira 核对是否已生成任务。";
                return;
            }
        }
        if (demandKey is null)
        {
            _linked = true;
            _status.Text = $"已创建 {_created}。";
            return;
        }
        try
        {
            if (!retryLink || !await client.HasDemandLink(_created!, demandKey))
                await client.Link(_created!, demandKey);
            _linked = true;
            _status.Text = $"已创建 {_created}，已关联 {_demandKey}。";
        }
        catch (Exception ex)
        {
            _status.Text = $"已创建 {_created}，关联待确认。{ex.Message}";
        }
    }

    private FrameworkElement BoundField(string id, string label, FrameworkElement editor)
    {
        var container = editor is JiraMultiFilter ? editor : Field(label, editor);
        _configuredFields[id] = (editor, container, label);
        return container;
    }

    private void ApplyFieldRules()
    {
        foreach (var id in _configuredFields.Keys.Where(id => !JiraFieldSettings.BuiltInCreate.Contains(id)).ToArray())
            _configuredFields.Remove(id);
        _additionalFields.Children.Clear();
        if (_creationFields is JsonObject schema)
        {
            foreach (var field in schema)
            {
                if (_configuredFields.ContainsKey(field.Key) || field.Key is "project" or "issuetype" or "parent") continue;
                if (!(IsBug && field.Key is "priority" or "assignee" or "components" or "versions" or "labels" or "environment")
                    && !_fieldRules.ContainsKey(field.Key) && field.Value?["required"]?.GetValue<bool>() != true &&
                    !HasParentDefault(field.Key, field.Value)) continue;
                string label = JiraClient.Text(field.Value?["name"]);
                FrameworkElement editor;
                var options = Options(_creationFields, field.Key).ToArray();
                string kind = JiraClient.Text(field.Value?["schema"]?["type"]);
                if (kind == "array" && options.Length > 0)
                {
                    var picker = new JiraMultiFilter(label, "搜索并选择 Jira 选项");
                    picker.Options(options);
                    editor = picker;
                }
                else if (options.Length > 0)
                {
                    var picker = Choices();
                    picker.ItemsSource = options;
                    editor = picker;
                }
                else if (kind == "date") editor = DateInput();
                else editor = Input();
                _additionalFields.Children.Add(BoundField(field.Key, label, editor));
            }
        }
        foreach (var field in _configuredFields)
        {
            var (editor, container, label) = field.Value;
            var rule = _fieldRules.GetValueOrDefault(field.Key);
            container.Visibility = rule?.Visible == false || (IsBug && _creationFields?[field.Key] is null)
                ? Visibility.Collapsed : Visibility.Visible;
            bool required = _creationFields?[field.Key]?["required"]?.GetValue<bool>() == true || rule?.Required == true;
            if (container is StackPanel stack && stack.Children[0] is TextBlock caption)
            {
                caption.Text = label;
                if (required)
                {
                    var star = new System.Windows.Documents.Run("  *");
                    star.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "JiraRequiredText");
                    caption.Inlines.Add(star);
                }
                AutomationProperties.SetIsRequiredForForm(editor, required);
            }
            ApplyDefault(field.Key, editor);
        }
    }

    private void ApplyDefault(string id, FrameworkElement editor)
    {
        if (IsSubtask) return;
        if (_fieldRules.GetValueOrDefault(id) is not { DefaultValue.Length: > 0 } rule) return;
        bool hidden = !rule.Visible;
        switch (editor)
        {
            case JiraMultiFilter multi when hidden || multi.Values.Length == 0:
                if (hidden) multi.Clear();
                var option = _creationFields is null ? null : Options(_creationFields, id).FirstOrDefault(x => x.Id == rule.DefaultValue);
                if (option is not null) multi.Add(option);
                break;
            case TextBox text when hidden || string.IsNullOrWhiteSpace(text.Text):
                text.Text = id == "fixVersions"
                    ? _versionOptions.FirstOrDefault(x => x.Id == rule.DefaultValue)?.Label ?? rule.DefaultValue
                    : rule.DefaultValue;
                break;
            case DatePicker date when hidden || date.SelectedDate is null:
                if (DateTime.TryParse(rule.DefaultValue, CultureInfo.InvariantCulture, out var value)) date.SelectedDate = value;
                break;
            case ComboBox box when hidden || box.SelectedItem is null:
                box.SelectedItem = box.Items.Cast<object>().FirstOrDefault(item => item is JiraOption option
                    ? option.Id == rule.DefaultValue || option.Label == rule.DefaultValue
                    : string.Equals(item.ToString(), rule.DefaultValue, StringComparison.Ordinal));
                break;
        }
    }

    private bool HasParentDefault(string id, JsonNode? meta)
    {
        if (_parentFields?[id] is not { } value) return false;
        var schema = meta?["schema"];
        return JiraClient.Text(schema?["type"]) switch
        {
            "array" => value is JsonArray { Count: > 0 } &&
                JiraClient.Text(schema?["items"]) is "user" or "string" or "option" or "component" or "version",
            "string" or "number" or "date" or "datetime" or "user" or "option" or "priority" or "component" or "version" => true,
            _ => false
        };
    }

    private void PrefillParentFields()
    {
        if (_parentFields is null) return;
        foreach (var (id, entry) in _configuredFields)
        {
            var value = _creationFields?[id] is null ? null : _parentFields[id];
            var options = _creationFields is null ? [] : Options(_creationFields, id);
            bool isUser = JiraClient.Text(_creationFields?[id]?["schema"]?["type"]) == "user" ||
                JiraClient.Text(_creationFields?[id]?["schema"]?["items"]) == "user";
            PrefillFromParent(entry.Editor, value, options, isUser, id == "fixVersions");
        }
    }

    private static void PrefillFromParent(FrameworkElement editor, JsonNode? value,
        IEnumerable<JiraOption>? allowed = null, bool isUser = false, bool useVersionNames = false)
    {
        var options = allowed?.ToArray() ?? [];
        switch (editor)
        {
            case TextBox text:
                text.Text = value is JsonArray
                    ? string.Join(Environment.NewLine, JiraClient.Items(value)
                        .Select(item => useVersionNames && item is JsonObject version
                            ? JiraClient.Text(version["name"] ?? version["id"]) : InputValue(item))
                        .Where(item => item.Length > 0))
                    : InputValue(value);
                break;
            case DatePicker date:
                date.SelectedDate = DateTime.TryParse(JiraClient.Text(value), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day) ? day.Date : null;
                break;
            case ComboBox box:
                string selected = InputValue(value);
                string label = value is JsonObject obj ? JiraClient.Text(obj["value"] ?? obj["name"]) : selected;
                box.SelectedItem = box.Items.Cast<object>().FirstOrDefault(item => item is JiraOption option
                    ? option.Id == selected
                    : item is string name && (name == selected || name == label));
                break;
            case JiraMultiFilter multi:
                multi.Clear();
                foreach (var option in options.Where(option => JiraClient.Items(value).Any(item => InputValue(item) == option.Id)))
                    multi.Add(option);
                break;
        }

        string InputValue(JsonNode? node) => node switch
        {
            JsonObject obj when isUser => JiraClient.Text(obj["name"]),
            JsonObject obj => JiraClient.Text(obj["id"] ?? obj["name"] ?? obj["value"]),
            JsonValue => JiraClient.Text(node),
            _ => ""
        };
    }

    private Dictionary<string, object> BuildFields()
    {
        if (_issueType is null || _creationFields is null || _type.SelectedItem is null || _project.SelectedItem is not string project)
            throw new InvalidOperationException("请选择目标项目并读取 Jira 字段。");
        var fields = new Dictionary<string, object> { ["project"] = new { key = project }, ["issuetype"] = new { id = _issueType } };
        if (IsSubtask) fields["parent"] = new { key = _parentKey ?? throw new InvalidOperationException("请读取父任务。") };
        foreach (var (id, entry) in _configuredFields)
        {
            var meta = _creationFields[id];
            if (meta is null) continue;
            var rule = _fieldRules.GetValueOrDefault(id);
            bool required = meta["required"]?.GetValue<bool>() == true || rule?.Required == true;
            if (entry.Container.Visibility == Visibility.Collapsed)
            {
                if (!IsSubtask && !required && string.IsNullOrEmpty(rule?.DefaultValue)) continue;
                ApplyDefault(id, entry.Editor);
            }
            var value = ReadEditor(id, entry.Editor, entry.Label, meta, project);
            if (value is not null) fields[id] = value;
            else if (required)
                throw new InvalidOperationException(entry.Container.Visibility == Visibility.Collapsed
                    ? $"隐藏的必填字段「{entry.Label}」没有可用默认值，请在设置中检查。"
                    : $"请填写或选择「{entry.Label}」。");
        }
        return fields;
    }

    private object? ReadEditor(string id, FrameworkElement editor, string label, JsonNode meta, string project)
    {
        if (editor is JiraMultiFilter multi)
        {
            var values = multi.Values;
            if (values.Length == 0) return null;
            return JiraClient.Text(meta["schema"]?["items"]) switch
            {
                "user" => values.Select(value => new { name = value }).ToArray(),
                "string" => values,
                _ => values.Select(value => new { id = value }).ToArray()
            };
        }
        if (editor is DatePicker date)
        {
            if (date.SelectedDate is DateTime day) return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(date.Text)) throw new InvalidOperationException($"请选择有效的{label}。");
            return null;
        }
        if (editor is ComboBox choice)
        {
            string? selected = choice.SelectedItem switch { JiraOption option => option.Id, string text => text, _ => null };
            if (selected is null) return null;
            if (id == "customfield_19100") return selected;
            if (JiraClient.Text(meta["schema"]?["type"]) == "user") return new { name = selected };
            return new { id = selected };
        }
        if (editor is not TextBox input || input.Text.Trim() is not { Length: > 0 } value) return null;
        if (id == "fixVersions")
        {
            return value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(name =>
                {
                    var matches = _versionOptions.Where(option => option.Id == name ||
                        string.Equals(option.Label, name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (matches.Length != 1) throw new InvalidOperationException($"{project} 无法唯一匹配解决版本「{name}」。");
                    return new { id = matches[0].Id };
                }).ToArray();
        }
        string kind = JiraClient.Text(meta["schema"]?["type"]);
        string itemKind = JiraClient.Text(meta["schema"]?["items"]);
        return kind switch
        {
            "number" => Hours(input, label),
            "user" => new { name = value },
            "option" or "priority" or "component" or "version" => new { id = value },
            "array" when itemKind == "user" => Split(value).Select(x => new { name = x }).ToArray(),
            "array" when itemKind is "option" or "component" or "version" => Split(value).Select(x => new { id = x }).ToArray(),
            "array" when itemKind == "string" => Split(value),
            "string" => id == "description" ? input.Text : value,
            "datetime" => value,
            _ => throw new InvalidOperationException($"「{label}」的 Jira 字段格式暂不能在建单表单提交。")
        };

        static string[] Split(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string ParseKey(string input, string projects)
    {
        string key = input.Trim();
        if (key.StartsWith(JiraClient.Site + "/browse/", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(key, UriKind.Absolute, out var uri))
            key = uri.Segments.Last().Trim('/');
        key = key.ToUpperInvariant();
        return Regex.IsMatch(key, $@"\A(?:{projects})-\d+\z") ? key
            : throw new InvalidOperationException($"请输入有效的 {projects.Replace("|", " / ")} 单号。");
    }

    private static decimal Hours(TextBox input, string label) =>
        decimal.TryParse(input.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var value) && value >= 0
            ? value : throw new InvalidOperationException($"请输入有效的{label}。");

    private async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        _status.Text = "正在处理…";
        UpdateActions();
        try { await action(); }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { _busy = false; UpdateActions(); }
    }

    private void UpdateActions()
    {
        _body.IsEnabled = !_busy && _created is null && !_unknown;
        _create.Content = IsBug ? "创建 Bug" : _created is not null && !_linked ? "补建关联" : "创建并关联";
        _create.IsEnabled = !_busy && !_unknown && !_linked && (IsBug || _demandKey is not null) && _issueType is not null;
        _create.Visibility = _linked || _unknown ? Visibility.Collapsed : Visibility.Visible;
        _open.Visibility = _created is null ? Visibility.Collapsed : Visibility.Visible;
        _next.Visibility = _linked || _unknown ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reset()
    {
        if (_unknown && MessageBox.Show("请确认已在 Jira 核对上一笔创建结果。开始新建任务？", "Jira 建单",
            MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _created = null;
        _linked = _unknown = false;
        _status.Text = "";
        foreach (var box in new[] { _key, _subject, _customer, _developmentHours, _designHours, _testHours, _description })
            box.Clear();
        _aiHours.Text = "0";
        _designDate.SelectedDate = _developmentDate.SelectedDate = null;
        _versions.Clear();
        _department.SelectedIndex = _preschedule.SelectedIndex = _product.SelectedIndex = -1;
        _developer.Clear();
        _tester.Clear();
        _designer.Clear();
        ResetSource();
    }

    private static FrameworkElement Row(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static Border Section(string title, params FrameworkElement[] fields)
    {
        var heading = Label(title, 15, title: true);
        heading.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Accent);
        heading.Margin = new Thickness(0, 0, 0, 10);
        var content = new StackPanel { Children = { heading } };
        foreach (var field in fields) content.Children.Add(field);
        var card = new Border { Child = content, Padding = new Thickness(12, 10, 12, 4),
            Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        card.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return card;
    }

    private static FrameworkElement Field(string name, FrameworkElement control)
    {
        AutomationProperties.SetName(control, name);
        var label = Label(name, 13, title: true);
        label.Margin = new Thickness(0, 0, 0, 6);
        return new StackPanel { Margin = new Thickness(0, 0, 0, 9), Children = { label, control } };
    }

    private static TextBlock Label(string text, double size = 12, bool title = false)
    {
        var label = new TextBlock { Text = text, FontSize = size };
        if (title) label.FontWeight = FontWeights.SemiBold;
        label.SetResourceReference(TextBlock.ForegroundProperty, title ? IslandTheme.Ink : IslandTheme.Muted);
        return label;
    }

    private static TextBox Input(string text = "")
    {
        var input = new TextBox { Text = text };
        input.SetResourceReference(StyleProperty, "JiraFormInput");
        return input;
    }

    private static JiraChoiceBox Choices(params string[] options)
    {
        var choice = new JiraChoiceBox { ItemsSource = options, MaxDropDownHeight = 240,
            VerticalContentAlignment = VerticalAlignment.Center };
        choice.SetResourceReference(StyleProperty, "JiraFormChoice");
        return choice;
    }

    private static DatePicker DateInput()
    {
        var date = new DatePicker { SelectedDateFormat = DatePickerFormat.Short };
        date.SetResourceReference(StyleProperty, "JiraFormDate");
        return date;
    }

    private static Button Button(string text, bool primary = false)
    {
        var button = new Button { Content = text };
        button.SetResourceReference(StyleProperty, primary ? "JiraFormPrimaryAction" : "JiraFormAction");
        return button;
    }
}
