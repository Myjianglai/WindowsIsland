using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Island.App.Persistence;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed partial class JiraTasksView
{
    private sealed class ReleaseEditor
    {
        private readonly Window _dialog;
        private readonly Plan? _current;
        private readonly DateTime? _jiraDate;
        private readonly Plan[] _plans;
        private readonly JiraTaskRow[] _rows;
        private readonly ComboBox _project = Choice("选择 Jira 项目");
        private readonly ComboBox _version = Choice("选择或输入版本号", true);
        private readonly ComboBox _customer = Choice("选择 Jira 客户");
        private readonly ComboBox _state = Choice("发版状态");
        private readonly TextBox _name = QueryInput("输入自定义项目名");
        private readonly TextBox _notes = QueryInput("补充本次版本的发布范围、风险或注意事项");
        private readonly TextBox _paste = QueryInput(
            "用逗号分隔各项，按回车换行录入下一个版本\n" +
            "1.0.0,2027-01-08,2027-01-06\n" +
            "1.1.0,2027-01-15,2027-01-13");
        private readonly DatePicker _accept = new(), _publish = new();
        private readonly TextBlock _message = ReleaseText("", Red, 11);
        private readonly CancellationTokenSource _lifetime = new();
        private CancellationTokenSource? _request;
        private JiraTaskRow.Release[] _versions = [];
        private bool _batch;
        public Plan[] Result { get; private set; } = [];
        public bool RemovePlan { get; private set; }

        private static ComboBox Choice(string hint, bool editable = false)
        {
            var box = QueryChoice(hint);
            box.DisplayMemberPath = "";
            box.IsEditable = editable;
            box.IsTextSearchEnabled = true;
            return box;
        }

        public ReleaseEditor(JiraTasksView view, Plan? current, Plan[] plans, JiraTaskRow[] rows, string? initial, DateTime? jiraDate)
        {
            _current = current;
            _jiraDate = jiraDate;
            _plans = plans;
            _rows = rows;
            var owner = Window.GetWindow(view);
            _dialog = new Window
            {
                Owner = owner, WindowStyle = WindowStyle.None, AllowsTransparency = true, ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = owner?.ActualWidth ?? 640, Height = owner?.ActualHeight ?? 740,
                Background = new SolidColorBrush(Color.FromArgb(148, 4, 8, 14)),
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), UseLayoutRounding = true,
                Title = current == null ? "新增版本" : "编辑版本"
            };
            IslandTheme.Apply(_dialog.Resources, IslandPreferences.Load());
            _dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/JiraChrome.xaml", UriKind.Relative) });
            var body = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
            var frame = Card(Scroll(body), 0);
            frame.Width = 490;
            frame.MaxHeight = Math.Max(260, _dialog.Height - 36);
            frame.VerticalAlignment = VerticalAlignment.Center;
            frame.HorizontalAlignment = HorizontalAlignment.Center;
            frame.CornerRadius = new CornerRadius(16);
            frame.SetResourceReference(Border.BorderBrushProperty, Edge);
            _dialog.Content = frame;

            var header = new DockPanel();
            var close = Command("×", _dialog.Close);
            close.FontSize = 20;
            close.IsCancel = true;
            close.Background = close.BorderBrush = Brushes.Transparent;
            close.Padding = new Thickness(5, 0, 5, 0);
            SetDock(close, Dock.Right);
            header.Children.Add(close);
            var heading = ReleaseText(_dialog.Title, IslandTheme.Ink, 19, true);
            heading.Margin = new Thickness(0, 0, 12, 0);
            SetDock(heading, Dock.Left);
            header.Children.Add(heading);
            var mode = Button("批量粘贴");
            mode.HorizontalAlignment = HorizontalAlignment.Left;
            mode.Padding = new Thickness(9, 3, 9, 3);
            mode.MinHeight = 28;
            mode.SetResourceReference(Control.BackgroundProperty, "ReleaseActive");
            if (current == null) header.Children.Add(mode);
            body.Children.Add(header);

            FrameworkElement Field(string label, Control input, bool required = false)
            {
                var title = ReleaseText(label, IslandTheme.Ink, 12, true);
                if (required)
                {
                    var star = new System.Windows.Documents.Run(" *");
                    star.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, Red);
                    title.Inlines.Add(star);
                }
                title.Margin = new Thickness(0, 0, 0, 7);
                input.Height = 39;
                input.MinWidth = 0;
                input.SetResourceReference(Control.BackgroundProperty, IslandTheme.BackgroundColor);
                input.SetResourceReference(Control.BorderBrushProperty, Edge);
                return new StackPanel { Margin = new Thickness(0, 16, 0, 0), Children = { title, input } };
            }
            Grid Pair(FrameworkElement left, FrameworkElement right)
            {
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(right, 2);
                line.Children.Add(left);
                line.Children.Add(right);
                body.Children.Add(line);
                return line;
            }

            _project.DisplayMemberPath = nameof(JiraOption.Label);
            _project.SelectedValuePath = nameof(JiraOption.Id);
            _state.ItemsSource = ReleaseStates;
            _state.SelectedIndex = current?.Released == true ? 1 : current?.Expired == true ? 2 : 0;
            foreach (var date in new[] { _accept, _publish })
            {
                date.SetResourceReference(StyleProperty, "ReleaseDate");
                date.Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN");
                date.FontSize = 12;
            }
            _accept.SelectedDate = current?.Acceptance;
            _publish.SelectedDate = current?.Publish ?? jiraDate;
            if (_state.SelectedIndex == 0 && _publish.SelectedDate < DateTime.Today) _state.SelectedIndex = 2;
            _publish.SelectedDateChanged += (_, _) =>
            {
                if (_state.SelectedIndex != 1) _state.SelectedIndex = _publish.SelectedDate < DateTime.Today ? 2 : 0;
            };
            _name.Text = current?.ProjectName ?? "";
            _notes.Text = current?.Description ?? "";
            if (current != null)
            {
                _project.ItemsSource = new[] { new JiraOption(current.Project, current.Project) };
                _project.SelectedIndex = 0;
                _version.Text = current.Version;
                if (current.Customer.Length > 0)
                {
                    _customer.ItemsSource = new[] { current.Customer };
                    _customer.SelectedIndex = 0;
                }
            }
            _project.IsEnabled = current == null;
            _version.IsEnabled = false;
            var number = Field("版本号", _version, true);
            Pair(Field("所属项目", _project, true), number);
            body.Children.Add(Field("客户", _customer));
            body.Children.Add(Field("项目名", _name, current == null));
            var dates = Pair(Field("交付验收日期", _accept), Field("发版日期", _publish, current == null));
            var status = Field("发版状态", _state);
            body.Children.Add(status);
            var batch = Field("版本号、发版日期、交付验收日期（后两列日期格式 yyyy-MM-dd）", _paste);
            body.Children.Add(batch);
            batch.Visibility = Visibility.Collapsed;
            body.Children.Add(Field("版本说明", _notes));
            foreach (var text in new[] { _notes, _paste })
            {
                text.SetResourceReference(StyleProperty, "ReleaseNotes");
                text.AcceptsReturn = true;
                text.TextWrapping = TextWrapping.Wrap;
                text.VerticalContentAlignment = VerticalAlignment.Top;
                text.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                text.Height = 86;
                text.Padding = new Thickness(11, 9, 11, 9);
            }
            var hint = DashboardText("超过发版日期仍未发布时，状态自动变为「已过期」。", 12);
            hint.Margin = new Thickness(0, 14, 0, 3);
            body.Children.Add(hint);
            _message.TextWrapping = TextWrapping.Wrap;
            _message.TextTrimming = TextTrimming.None;
            _message.MinHeight = 18;
            body.Children.Add(_message);
            var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var separator = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
            separator.SetResourceReference(Border.BorderBrushProperty, Edge);
            body.Children.Add(separator);
            var save = Command(current == null ? "创建版本" : "保存", Submit, true);
            foreach (var input in new Control[] { _project, _version, _customer, _name, _state, _accept, _publish })
                ConfirmOnEnter(input, () =>
                {
                    save.Focus();
                    Submit();
                });
            save.Margin = new Thickness(0);
            SetDock(save, Dock.Right);
            footer.Children.Add(save);
            var cancel = Command("取消", _dialog.Close);
            SetDock(cancel, Dock.Right);
            footer.Children.Add(cancel);
            if (current != null)
            {
                var delete = Command("删除版本", DeleteVersion);
                delete.HorizontalAlignment = HorizontalAlignment.Left;
                delete.SetResourceReference(Control.ForegroundProperty, Red);
                delete.Background = Brushes.Transparent;
                delete.SetResourceReference(Control.BorderBrushProperty, "ReleaseOutline");
                footer.Children.Add(delete);
            }
            else footer.Children.Add(DashboardText("仅保存本机排期，不修改 Jira", 11));
            mode.Click += (_, _) =>
            {
                _batch = !_batch;
                mode.Content = _batch ? "单个新增" : "批量粘贴";
                batch.Visibility = _batch ? Visibility.Visible : Visibility.Collapsed;
                number.Visibility = dates.Visibility = _batch ? Visibility.Collapsed : Visibility.Visible;
                save.Content = _batch ? "批量创建" : "创建版本";
                if (_batch) _paste.Focus();
            };
            _project.SelectionChanged += async (_, _) => { if (_project.SelectedValue is string key) await LoadProject(key); };
            _version.SelectionChanged += (_, _) =>
            {
                if (_current != null || _version.SelectedItem is not string value) return;
                var release = _versions.FirstOrDefault(v => v.Name == value);
                _publish.SelectedDate = DateTime.TryParse(release?.Date, out var date) ? date.Date : null;
                _state.SelectedIndex = release?.Released == true ? 1 : _publish.SelectedDate < DateTime.Today ? 2 : 0;
            };
            _dialog.Loaded += async (_, _) =>
            {
                if (current == null) await LoadProjects(initial);
                else await LoadProject(current.Project);
            };
            _dialog.Closed += (_, _) => _lifetime.Cancel();
        }

        public bool ShowEditor()
        {
            var content = _dialog.Owner?.Content as UIElement;
            var old = content?.Effect;
            try
            {
                if (content != null) content.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 5 };
                return _dialog.ShowDialog() == true;
            }
            finally
            {
                if (content != null) content.Effect = old;
                _lifetime.Dispose();
            }
        }

        private async Task LoadProjects(string? initial)
        {
            var keys = _rows.Select(t => t.Project).Concat(_plans.Select(p => p.Project)).Distinct().ToArray();
            JiraOption[] options = [];
            _message.Text = "正在读取 Jira 项目…";
            try { options = await new JiraClient().TaskFilterOptions("project", _lifetime.Token); }
            catch (Exception ex) { _project.ToolTip = ex.Message; }
            if (_lifetime.IsCancellationRequested) return;
            var choices = options.Concat(keys.Select(k => new JiraOption(k, k))).DistinctBy(p => p.Id).ToArray();
            _project.ItemsSource = choices;
            _message.Text = options.Length == 0 ? "项目列表不可用，已尝试使用当前工单中的项目。" : "";
            _project.SelectedValue = initial ?? (keys.Length == 1 ? keys[0] : choices.Length == 1 ? choices[0].Id : null);
        }

        private async Task LoadProject(string key)
        {
            _request?.Cancel();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _request = request;
            _versions = [];
            _version.ItemsSource = null;
            _version.Text = _current?.Version ?? "";
            _version.IsEnabled = false;
            if (_current == null) { _publish.SelectedDate = null; _state.SelectedIndex = 0; }
            if (_current == null) _customer.ItemsSource = null;
            _message.Text = "正在读取 Jira 版本和客户…";
            var rows = _rows.Where(t => t.Project == key).ToArray();
            var versions = rows.SelectMany(t => t.Releases).DistinctBy(v => v.Name).ToArray();
            var customers = rows.Select(t => t.Extra.GetValueOrDefault("customfield_10204") ?? "");
            var warnings = new List<string>();
            try
            {
                var client = new JiraClient();
                async Task LoadVersions()
                {
                    try { versions = (await client.ReleaseVersions(key, request.Token)).Concat(versions).DistinctBy(v => v.Name).ToArray(); }
                    catch (Exception) { warnings.Add("版本"); }
                }
                async Task LoadCustomers()
                {
                    try { customers = (await client.ReleaseCustomers(key, request.Token)).Concat(customers); }
                    catch (Exception) { warnings.Add("客户"); }
                }
                await Task.WhenAll(LoadVersions(), LoadCustomers());
                if (request.IsCancellationRequested) return;
                _versions = versions;
                _version.ItemsSource = versions.Select(v => v.Name).OrderDescending().ToArray();
                _version.Text = _current?.Version ?? "";
                var labels = customers.Append(_current?.Customer ?? "").Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().Order().ToArray();
                _customer.ItemsSource = labels;
                _customer.SelectedItem = _current?.Customer ?? (labels.Length == 1 ? labels[0] : null);
                _message.Text = warnings.Count == 0 ? "" : $"Jira {string.Join("、", warnings)}加载失败，已使用当前工单中的选项。";
            }
            catch (Exception ex) { if (!request.IsCancellationRequested) _message.Text = ex.Message; }
            finally
            {
                if (_request == request)
                {
                    _request = null;
                    _version.IsEnabled = _current == null;
                }
            }
        }

        private void DeleteVersion()
        {
            if (_current == null || MessageBox.Show(_dialog, $"确定删除本机版本「{_current.Project} · {_current.Version}」及其排期和说明？\nJira 版本和工单将保留。", "删除版本",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            RemovePlan = true;
            Result = [_current];
            _dialog.DialogResult = true;
        }

        private void Submit()
        {
            if (_current == null && string.IsNullOrWhiteSpace(_name.Text))
            {
                _message.Text = "请填写项目名。";
                _name.Focus();
                return;
            }
            if (_project.SelectedValue is not string key) { _message.Text = "请选择所属项目。"; return; }
            if (_request != null) { _message.Text = "请等候版本和客户加载完成。"; return; }
            var items = new List<Plan>();
            bool released = _state.SelectedIndex == 1;
            void Add(string number, DateTime? accept, DateTime? publish)
            {
                if (number.Length == 0) throw new FormatException("请填写版本号。");
                if (_current == null && publish == null) throw new FormatException("请填写发版日期。");
                if (accept > publish) throw new FormatException("交付验收日期不能晚于发版日期。");
                if (_current == null && _plans.Concat(items).Any(p => p.Project == key && p.Version == number))
                    throw new FormatException($"版本 {number} 已有本机排期，请直接编辑。");
                bool manualExpiry = _state.SelectedIndex == 2 && !(publish < DateTime.Today);
                if (_current != null && _current.Publish == null && publish == _jiraDate) publish = null;
                items.Add(new Plan(key, number, _customer.SelectedItem as string ?? _current?.Customer ?? "", accept, publish, released,
                    _name.Text.Trim(), _notes.Text.Trim(), manualExpiry));
            }
            try
            {
                if (_batch)
                {
                    foreach (var line in _paste.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var parts = line.Split(['\t', ',', '，'], StringSplitOptions.TrimEntries);
                        if (parts.Length < 2 || !DateTime.TryParse(parts[1], out var publish)) throw new FormatException("请按每行一个版本填写版本号和发版日期。");
                        DateTime? accept = null;
                        if (parts.Length > 2 && parts[2].Length > 0) accept = DateTime.Parse(parts[2]).Date;
                        Add(parts[0], accept, publish.Date);
                    }
                    if (items.Count == 0) throw new FormatException("请粘贴版本信息。");
                }
                else Add(_version.Text.Trim(), _accept.SelectedDate, _publish.SelectedDate);
            }
            catch (FormatException ex) { _message.Text = ex.Message; return; }
            Result = items.ToArray();
            _dialog.DialogResult = true;
        }
    }
}
