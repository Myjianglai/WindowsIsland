using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed partial class TodoView
{
    private readonly TextBox _composer = new();
    private readonly Button _composerProject = ExpandedTabs.MakeButton("临时");
    private readonly WrapPanel _projectChips = new() { Margin = new Thickness(0, 7, 0, 5) };
    private string[] _projects = [];
    private string? _projectFilter;
    private string? _draftProject;
    private int _sortMode;

    private string[] Projects() => _projects.Concat(_store.Items.Select(item => item.Project).OfType<string>())
        .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private bool MatchesProject(TodoItem item) => _projectFilter is null ||
        string.Equals(_projectFilter, item.Project ?? "", StringComparison.OrdinalIgnoreCase);

    private void ConfigureComposerProjects()
    {
        var menu = ActivityPanel.ReaderMenu(_composerProject);
        _composerProject.Click += (_, _) =>
        {
            menu.Items.Clear();
            foreach (var option in ProjectOptions(value =>
            {
                _draftProject = value;
                _composerProject.Content = value ?? "临时";
            })) menu.Items.Add(option);
            menu.IsOpen = true;
        };
    }

    private MenuItem[] ProjectOptions(Action<string?> selection) =>
        new string?[] { null }.Concat(Projects()).Select(name =>
        {
            var option = new MenuItem { Header = name ?? "临时" };
            option.Click += (_, _) => selection(name);
            return option;
        }).ToArray();

    private void PopulateProjectMenu(MenuItem menu, Action<string?> selection)
    {
        foreach (var option in ProjectOptions(selection)) menu.Items.Add(option);
    }

    private void RenderProjectChips()
    {
        _projectChips.Children.Clear();
        foreach (string? name in new string?[] { null, "" }.Concat(Projects()))
        {
            var chip = WorkspaceButton(name ?? "全部", name == "" ? "临时" : name ?? "全部项目");
            if (name == "") chip.Content = "临时";
            chip.MaxWidth = 132;
            bool selected = string.Equals(name, _projectFilter, StringComparison.OrdinalIgnoreCase);
            chip.SetResourceReference(Control.BackgroundProperty, selected ? IslandTheme.Tile : IslandTheme.MessagePanel);
            chip.SetResourceReference(Control.ForegroundProperty, selected ? IslandTheme.Accent : IslandTheme.Muted);
            chip.Click += (_, _) =>
            {
                _projectFilter = name;
                _draftProject = string.IsNullOrEmpty(name) ? null : name;
                _composerProject.Content = _draftProject ?? "临时";
                Render();
            };
            _projectChips.Children.Add(chip);
        }
        var add = WorkspaceButton("＋", "新建项目");
        add.Click += (_, _) =>
        {
            var field = new TextBox { Width = 135, MaxLength = 30 };
            StyleWorkInput(field);
            AutomationProperties.SetName(field, "项目名称，回车保存");
            field.ToolTip = "项目名称，回车保存";
            _projectChips.Children.Add(field);
            _projectChips.Children.Remove(add);
            TrackEditor(field, resumeEditing: true);
            SetEditing(true);
            field.Focus();
            field.PreviewKeyDown += (_, key) =>
            {
                if (key.Key == Key.Escape) { key.Handled = true; CancelEditing(); }
                if (key.Key != Key.Enter) return;
                key.Handled = true;
                string name = field.Text.Trim();
                if (name.Length == 0) return;
                string? existing = Projects().FirstOrDefault(value => value.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    var updated = _projects.Append(name).ToArray();
                    try { LocalDataStore.WriteProtected("todo-projects.bin", updated); _projects = updated; }
                    catch (Exception) { _status.Text = "无法保存项目"; return; }
                }
                _projectFilter = _draftProject = existing ?? name;
                _composerProject.Content = _draftProject;
                CancelEditing();
            };
        };
        _projectChips.Children.Add(add);
    }

    private FrameworkElement BuildComposer()
    {
        StyleWorkInput(_composer);
        _composer.Background = Brushes.Transparent;
        _composer.BorderThickness = new Thickness(0);
        _composer.VerticalContentAlignment = VerticalAlignment.Center;
        _composer.MaxLength = 200;
        AutomationProperties.SetName(_composer, "添加待办，回车保存");
        var placeholder = ExpandedTabs.Label("＋  添加待办，回车保存", 14, IslandTheme.Muted);
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(8, 0, 0, 0);
        placeholder.IsHitTestVisible = false;
        TrackEditor(_composer, resumeEditing: true);
        _composer.TextChanged += (_, _) => placeholder.Visibility = _composer.Text.Length > 0
            ? Visibility.Collapsed : Visibility.Visible;
        _composer.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { _composer.Clear(); CancelEditing(); return; }
            string title = _composer.Text.Trim();
            if (title.Length == 0) return;
            var day = DateOnly.FromDateTime(_day);
            if (Replace(new TodoItem(Guid.NewGuid(), title, null, 0, PlannedDay: day, Project: _draftProject)))
            {
                _composer.Clear();
                Render();
                if (_projectFilter is not null && !string.Equals(_projectFilter, _draftProject ?? "", StringComparison.OrdinalIgnoreCase))
                    _status.Text = $"已添加到「{_draftProject ?? "临时"}」";
            }
        };
        return new Grid { Children = { _composer, placeholder } };
    }

    private void ConfigureSorting(Button button)
    {
        var menu = ActivityPanel.ReaderMenu(button);
        foreach (var (label, value) in new[] { ("手动", 0), ("优先级", 1), ("提醒时间", 2) })
        {
            var option = new MenuItem { Header = label, IsCheckable = true };
            menu.Opened += (_, _) => option.IsChecked = value == _sortMode;
            option.Click += (_, _) => { _sortMode = value; button.Content = label + "  ▾"; Render(); };
            menu.Items.Add(option);
        }
        button.Click += (_, _) => menu.IsOpen = true;
    }

    private TodoItem[] Sorted(System.Collections.Generic.IEnumerable<TodoItem> items) => _sortMode switch
    {
        1 => items.OrderBy(item => item.Priority switch
            { "高优先级" => 0, "中优先级" => 1, "低优先级" => 2, _ => 3 }).ToArray(),
        2 => items.OrderBy(item => item.Reminder ?? DateTimeOffset.MaxValue).ToArray(),
        _ => items.ToArray()
    };

    private void ArchiveCompleted()
    {
        var ids = ItemsOn(_today).Where(item => item.Weekly == 0 && item.CompletedAt.HasValue)
            .Select(item => item.Id).ToHashSet();
        if (ids.Count == 0) { _status.Text = "今天没有可归档的已完成任务"; return; }
        if (Commit(_store.Items.Select(item => ids.Contains(item.Id) ? item with { Archived = true } : item).ToArray()))
            SelectMode(4);
    }

    private DateTime? _archiveDay;

    private void ShowArchive()
    {
        var archived = _store.Items.Where(item => item.CompletedAt is { } done && (item.Archived || done.LocalDateTime.Date < _today))
            .GroupBy(item => item.CompletedAt!.Value.LocalDateTime.Date).OrderByDescending(group => group.Key).ToArray();
        if (archived.Length == 0) { _card.Child = EmptyState("还没有归档记录"); return; }
        var rows = new StackPanel();
        if (_archiveDay is { } date && archived.FirstOrDefault(group => group.Key == date) is { } group)
        {
            var back = WorkspaceButton("‹  返回归档", "返回归档列表");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            back.Click += (_, _) => { _archiveDay = null; Render(); };
            rows.Children.Add(back);
            rows.Children.Add(SectionHeading(date.ToString("yyyy年M月d日")));
            foreach (var item in group)
            {
                var title = ExpandedTabs.Label(item.Title, 14);
                title.TextWrapping = TextWrapping.Wrap;
                var restore = WorkspaceButton("取消归档", "取消归档");
                restore.Visibility = item.Archived ? Visibility.Visible : Visibility.Collapsed;
                restore.Click += (_, _) => Replace(item with { Archived = false });
                DockPanel.SetDock(restore, Dock.Right);
                rows.Children.Add(WorkCard(new DockPanel { Children = { restore, title } }, new Thickness(10)));
            }
        }
        else
        {
            foreach (var bucket in archived)
            {
                var day = bucket.Key;
                var open = WorkspaceButton($"{day:yyyy年M月d日}  ·  {bucket.Count()} 项", "查看 " + day.ToString("yyyy-MM-dd"));
                open.HorizontalContentAlignment = HorizontalAlignment.Left;
                open.Click += (_, _) => { _archiveDay = day; Render(); };
                rows.Children.Add(open);
            }
        }
        _card.Child = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private FrameworkElement TodayEmpty()
    {
        bool today = _day == _today;
        var title = ExpandedTabs.Label(today ? "今天还没有待办" : "这一天还没有待办", 16);
        if (_projectFilter is not null) title.Text = "这个项目还没有待办";
        title.FontWeight = FontWeights.SemiBold;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var note = ExpandedTabs.Label("在上方输入任务，按回车添加", 12, IslandTheme.Muted);
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.Margin = new Thickness(0, 6, 0, 0);
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 25),
            Children = { title, note } };
    }

    private static Button WorkspaceButton(string label, string name)
    {
        var button = ExpandedTabs.MakeButton(label);
        button.Focusable = true;
        button.MinHeight = 28;
        button.Padding = new Thickness(9, 3, 9, 3);
        button.SetResourceReference(StyleProperty, "IslandPillButton");
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static Border WorkCard(UIElement child, Thickness padding)
    {
        var card = new Border { Child = child, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = padding };
        card.SetResourceReference(Border.BackgroundProperty, IslandTheme.MessagePanel);
        card.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return card;
    }

    private static void StyleWorkInput(TextBox box)
    {
        box.Padding = new Thickness(8, 5, 8, 5);
        box.FontSize = 14;
        box.SetResourceReference(Control.BackgroundProperty, IslandTheme.MessagePanel);
        box.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        box.SetResourceReference(TextBox.CaretBrushProperty, IslandTheme.Ink);
        box.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Edge);
        box.IsKeyboardFocusWithinChanged += (_, _) => box.SetResourceReference(Control.BorderBrushProperty,
            box.IsKeyboardFocusWithin ? IslandTheme.Accent : IslandTheme.Edge);
    }
}
