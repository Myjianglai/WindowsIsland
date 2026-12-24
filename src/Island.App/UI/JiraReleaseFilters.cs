using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Island.App.UI;

internal sealed partial class JiraTasksView
{
    private static readonly string[] ReleaseTypes = ["开发", "sub-开发", "任务", "子任务", "bug", "改进"];

    private static string ReleaseType(string value) => value.Trim().ToLowerInvariant() switch
    {
        "task" => "任务",
        "sub-task" or "subtask" => "子任务",
        "improvement" => "改进",
        "缺陷" => "bug",
        var name => name
    };

    private sealed record ReleaseCriteria(string Search, string Project, string State, string Version,
        string Developer, string Tester, string[] Projects, string[] States, string[] Types,
        DateTime? From, DateTime? To, bool Soon)
    {
        public static readonly ReleaseCriteria Empty = new("", "", "", "", "", "", [], [], [], null, null, false);
        public bool HasPeople => !string.IsNullOrWhiteSpace(Developer) || !string.IsNullOrWhiteSpace(Tester);
        public ReleaseCriteria NormalizeStates()
        {
            static string Normalize(string value) => value switch
            {
                "未发版" or "状态未知" => "未发布",
                "已发版" => "已发布",
                _ => value
            };
            return this with { State = Normalize(State), States = States.Select(Normalize).Distinct().ToArray() };
        }

        public bool Includes(Batch batch)
        {
            var p = batch.Data;
            var from = Soon ? DateTime.Today : From;
            var to = Soon ? DateTime.Today.AddDays(7) : To;
            return (Project.Length == 0 || Project == p.Project)
                && (Version.Length == 0 || Version == p.Version)
                && (State.Length == 0 || State == batch.State)
                && (Projects.Length == 0 || Projects.Contains(p.Project))
                && (States.Length == 0 || States.Contains(batch.State))
                && (from == null || p.Publish >= from)
                && (to == null || p.Publish <= to);
        }
    }

    private sealed class ReleaseFilters
    {
        private readonly HashSet<string> _projects = [], _states = [], _types = [];
        private readonly StackPanel _projectList = new();
        private readonly UniformGrid _typeList = new() { Columns = 2 };
        public IEnumerable<string> Projects => _projects;
        private readonly ComboBox _typeChoice;
        private bool _syncingTypes;
        private readonly DatePicker _from = DateField("发版开始日期"), _to = DateField("发版结束日期");
        private readonly List<CheckBox> _stateOptions = [];
        private readonly StackPanel _quick = new() { Orientation = Orientation.Horizontal };
        private readonly Grid _sections = new();
        private readonly DockPanel _body = new();
        private readonly Border _pointer = new() { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(45),
            BorderThickness = new Thickness(1, 1, 0, 0), IsHitTestVisible = false };
        private readonly Button _trigger;
        private readonly HashSet<string> _knownProjects = [];
        private bool _soon;
        private bool _changing;
        public event Action? Changed;
        public event Action? Mine;
        public Grid Panel { get; } = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top };

        public ReleaseFilters(Button trigger, IEnumerable<string> projects, ComboBox typeChoice, FrameworkElement extra)
        {
            _trigger = trigger;
            AddProjects(projects);
            var states = new StackPanel();
            foreach (string state in ReleaseStates) Option(states, state, _states);
            _typeChoice = typeChoice;
            foreach (var type in ReleaseTypes) Option(_typeList, type, _types);
            _typeChoice.SelectionChanged += (_, _) =>
            {
                if (_syncingTypes) return;
                _types.Clear();
                if (_typeChoice.SelectedIndex > 0) _types.Add((string)_typeChoice.SelectedItem);
                foreach (CheckBox box in _typeList.Children) box.IsChecked = _types.Contains((string)box.Content);
                _typeChoice.Tag = "全部类型";
                Notify();
            };
            var dates = new Grid { Margin = new Thickness(0, 3, 8, 7) };
            dates.ColumnDefinitions.Add(new ColumnDefinition());
            dates.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(23) });
            dates.ColumnDefinitions.Add(new ColumnDefinition());
            var separator = ReleaseText("至", Muted, 11);
            separator.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(separator, 1);
            Grid.SetColumn(_to, 2);
            dates.Children.Add(_from);
            dates.Children.Add(separator);
            dates.Children.Add(_to);
            _from.SelectedDateChanged += (_, _) => { _to.DisplayDateStart = _from.SelectedDate; if (!_changing) _soon = false; Notify(); };
            _to.SelectedDateChanged += (_, _) => { _from.DisplayDateEnd = _to.SelectedDate; if (!_changing) _soon = false; Notify(); };
            Quick("我的", () => Mine?.Invoke(), "切换到我的任务");
            Quick("逾期", () => Preset(false), "仅显示已过期的版本");
            Quick("即将发版", () => Preset(true), "今天起 7 天内尚未发布的版本");
            var heading = new DockPanel { Margin = new Thickness(23, 16, 20, 10) };
            var close = Command("×", () => SetOpen(false));
            close.SetResourceReference(StyleProperty, "ReleasePillButton");
            close.FontSize = 19;
            close.Width = 24;
            close.SetResourceReference(Control.ForegroundProperty, IslandTheme.Muted);
            SetDock(close, Dock.Right);
            heading.Children.Add(close);
            heading.Children.Add(ReleaseText("筛选版本", IslandTheme.Ink, 16, true));
            SetDock(heading, Dock.Top);
            _body.Children.Add(heading);
            _sections.Margin = new Thickness(8, 0, 8, 0);
            _sections.ColumnDefinitions.Add(new ColumnDefinition());
            _sections.ColumnDefinitions.Add(new ColumnDefinition());
            _sections.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _sections.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Section(0, 0, "项目", Options(_projectList));
            Section(0, 1, "版本状态", states);
            Section(1, 0, "版本类型", _typeList);
            Section(1, 1, "日期范围", new StackPanel { Children = { dates, _quick } });
            SetDock(_sections, Dock.Top);
            _body.Children.Add(_sections);
            extra.Margin = new Thickness(24, 4, 24, 18);
            _body.Children.Add(extra);
            var frame = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 9, 0, 0), Child = Scroll(_body) };
            foreach (var surface in new[] { frame, _pointer })
            {
                surface.SetResourceReference(Border.BackgroundProperty, "ReleaseFlyout");
                surface.SetResourceReference(Border.BorderBrushProperty, "ReleaseOutline");
                Panel.Children.Add(surface);
            }
            trigger.Click += (_, _) => SetOpen(Panel.Visibility != Visibility.Visible);
        }

        public void BindConfirmation(Action confirm)
        {
            ConfirmOnEnter(_from, confirm);
            ConfirmOnEnter(_to, confirm);
        }

        public void Attach(JiraTasksView view, Grid root)
        {
            root.Children.Add(Panel);
            void Position()
            {
                if (Panel.Visibility != Visibility.Visible || !_trigger.IsArrangeValid) return;
                var point = _trigger.TranslatePoint(new Point(_trigger.ActualWidth / 2, _trigger.ActualHeight), root);
                double width = Math.Min(670, root.ActualWidth);
                double left = Math.Clamp(point.X - 290, 0, root.ActualWidth - width);
                Panel.Width = width;
                Panel.Margin = new Thickness(left, point.Y, 0, 0);
                _pointer.Margin = new Thickness(Math.Max(0, point.X - left - 6), 3, 0, 0);
            }
            void Outside(object sender, MouseButtonEventArgs e)
            {
                if (!Panel.IsMouseOver && !_trigger.IsMouseOver) SetOpen(false);
            }
            void Escape(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape || Panel.Visibility != Visibility.Visible) return;
                SetOpen(false);
                _trigger.Focus();
                e.Handled = true;
            }
            root.Loaded += (_, _) => { view.PreviewMouseDown += Outside; view.PreviewKeyDown += Escape; };
            root.Unloaded += (_, _) => { view.PreviewMouseDown -= Outside; view.PreviewKeyDown -= Escape; };
            root.SizeChanged += (_, _) => root.Dispatcher.InvokeAsync(Position, System.Windows.Threading.DispatcherPriority.Loaded);
            _trigger.Click += (_, _) => Position();
        }

        private void SetOpen(bool open)
        {
            Panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            _trigger.SetResourceReference(Control.BackgroundProperty, open ? "ReleaseActive" : "ReleaseRow");
            _trigger.SetResourceReference(Control.BorderBrushProperty, open || Active ? AccentBlue : Edge);
        }

        private static DatePicker DateField(string hint)
        {
            var field = new DatePicker { ToolTip = hint, Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN") };
            field.SetResourceReference(StyleProperty, "ReleaseDate");
            return field;
        }

        private void Section(int row, int column, string title, FrameworkElement content)
        {
            var toggle = Button("");
            toggle.SetResourceReference(StyleProperty, "ReleaseHeading");
            toggle.Margin = new Thickness(0);
            toggle.Height = 24;
            var arrow = (System.Windows.Shapes.Path)Glyph("M1 5 L5 1 L9 5");
            arrow.Width = 9;
            arrow.Height = 6;
            arrow.HorizontalAlignment = HorizontalAlignment.Right;
            var heading = new Grid { Children = { ReleaseText(title, IslandTheme.Ink, 12, true), arrow } };
            toggle.Content = heading;
            toggle.Click += (_, _) =>
            {
                bool show = content.Visibility == Visibility.Collapsed;
                content.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                arrow.RenderTransformOrigin = new Point(.5, .5);
                arrow.RenderTransform = new RotateTransform(show ? 0 : 180);
            };
            var group = new StackPanel { Margin = new Thickness(16, 10, 16, 10), Children = { toggle, content } };
            content.Margin = new Thickness(0, 6, 0, 0);
            var cell = new Border { Child = group, BorderThickness = new Thickness(column, row, 0, 0) };
            cell.SetResourceReference(Border.BorderBrushProperty, Edge);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            _sections.Children.Add(cell);
        }

        private static ScrollViewer Options(StackPanel panel)
        {
            var scroll = Scroll(panel);
            scroll.MaxHeight = 140;
            return scroll;
        }

        public void AddProjects(IEnumerable<string> projects)
        {
            foreach (string project in projects.Where(p => p.Length > 0))
                if (_knownProjects.Add(project)) Option(_projectList, project, _projects);
        }

        private void Option(Panel list, string name, HashSet<string> selected)
        {
            var box = new CheckBox { Content = name, ToolTip = name };
            box.SetResourceReference(StyleProperty, "ReleaseOption");
            box.Click += (_, _) =>
            {
                if (box.IsChecked == true) selected.Add(name); else selected.Remove(name);
                if (selected == _states) _soon = false;
                if (selected == _types)
                {
                    SyncTypes();
                }
                Notify();
            };
            if (selected == _states) _stateOptions.Add(box);
            list.Children.Add(box);
        }

        private void Quick(string label, Action click, string hint)
        {
            var button = Command(label, click);
            button.SetResourceReference(StyleProperty, "JiraTaskAction");
            button.SetResourceReference(Control.BackgroundProperty, "ReleaseRow");
            button.SetResourceReference(Control.BorderBrushProperty, "ReleaseOutline");
            button.MinHeight = 27;
            button.SetResourceReference(Control.ForegroundProperty, IslandTheme.Muted);
            button.FontSize = 11;
            button.FontWeight = FontWeights.Normal;
            button.Padding = new Thickness(9, 0, 9, 0);
            button.ToolTip = hint;
            _quick.Children.Add(button);
        }

        private void Preset(bool soon)
        {
            bool clear = soon ? _soon : _states.SetEquals(["已过期"]);
            _changing = true;
            _from.SelectedDate = _to.SelectedDate = null;
            _states.Clear();
            _soon = soon && !clear;
            if (!clear)
            {
                _states.Add(soon ? "未发布" : "已过期");
                if (soon) { _from.SelectedDate = DateTime.Today; _to.SelectedDate = DateTime.Today.AddDays(7); }
            }
            foreach (var box in _stateOptions) box.IsChecked = _states.Contains((string)box.Content);
            _changing = false;
            Notify();
        }

        private bool Active => _projects.Count + _states.Count + _types.Count > 0 || _from.SelectedDate != null || _to.SelectedDate != null;
        private void Notify()
        {
            if (_changing) return;
            SetOpen(Panel.Visibility == Visibility.Visible);
            Changed?.Invoke();
        }

        private void SyncTypes()
        {
            _syncingTypes = true;
            _typeChoice.Tag = _types.Count > 1 ? $"已选 {_types.Count} 种" : "全部类型";
            _typeChoice.SelectedIndex = _types.Count switch
            {
                0 => 0,
                1 => _typeChoice.Items.IndexOf(_types.First()),
                _ => -1
            };
            _syncingTypes = false;
        }

        public ReleaseCriteria Capture(string search, string project, string state, string version,
            string developer, string tester) => new(search, project, state, version, developer, tester,
                _projects.ToArray(), _states.ToArray(), _types.ToArray(), _from.SelectedDate, _to.SelectedDate, _soon);

        public void Restore(ReleaseCriteria saved)
        {
            _changing = true;
            AddProjects(saved.Projects);
            static void Select(HashSet<string> selected, string[] values, IEnumerable<CheckBox> boxes)
            {
                selected.Clear();
                selected.UnionWith(values);
                foreach (var box in boxes) box.IsChecked = selected.Contains((string)box.Content);
            }
            Select(_projects, saved.Projects, _projectList.Children.Cast<CheckBox>());
            Select(_states, saved.States, _stateOptions);
            Select(_types, saved.Types, _typeList.Children.Cast<CheckBox>());
            SyncTypes();
            _from.SelectedDate = _to.SelectedDate = null;
            _soon = saved.Soon;
            _from.SelectedDate = _soon ? DateTime.Today : saved.From;
            _to.SelectedDate = _soon ? DateTime.Today.AddDays(7) : saved.To;
            _changing = false;
            SetOpen(false);
        }
    }
}
