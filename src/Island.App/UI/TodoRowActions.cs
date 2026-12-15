using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed partial class TodoView
{
    private Guid? _expandedTask;
    private FrameworkElement? _detailEditor;

    private const string FlagShape = "M4,15 V2 M4,3 C8,0 11,6 15,3 V10 C11,13 8,7 4,10";
    private const string PlayShape = "M4,2 L14,8 L4,14 Z";
    private const string PauseShape = "M4,3 V13 M11,3 V13";
    private const string ListShape = "M1,4 L3,6 L6,2 M8,4 H15 M1,11 L3,13 L6,9 M8,11 H15";
    private const string TrashShape = "M2,4 H14 M6,4 V2 H10 V4 M4,4 L5,14 H11 L12,4 M7,7 V11 M9,7 V11";

    private StackPanel RowActions(TodoItem item, bool completed, bool expanded)
    {
        var flag = RowAction(FlagShape, "待办属性", PriorityColor(item.Priority));
        ConfigureFlagMenu(flag, item);

        var timer = RowAction(item.IsTiming ? PauseShape : PlayShape,
            item.IsTiming ? "暂停计时" : item.Sessions.Length > 0 ? "继续计时" : "开始计时");
        timer.Visibility = !completed || item.IsTiming ? Visibility.Visible : Visibility.Collapsed;
        if (item.IsTiming && timer.Content is Path timerIcon)
            timerIcon.SetResourceReference(Shape.StrokeProperty, IslandTheme.Accent);
        timer.Click += (_, _) => ToggleTimer(item.Id);

        var details = RowAction(ListShape, expanded ? "收起子任务和备注" : "展开子任务和备注");
        if (expanded && details.Content is Path detailsIcon)
            detailsIcon.SetResourceReference(Shape.StrokeProperty, IslandTheme.Accent);
        details.Click += (_, _) =>
        {
            _expandedTask = expanded ? null : item.Id;
            if (IsEditing) SetEditing(false);
            Render();
        };

        var delete = RowAction(TrashShape, "删除任务");
        var confirm = ActivityPanel.ReaderMenu(delete);
        var remove = new MenuItem { Header = "确认删除任务" };
        remove.SetResourceReference(Control.ForegroundProperty, IslandTheme.Alert);
        remove.Click += (_, _) =>
        {
            if (IsEditing) SetEditing(false);
            if (Commit(_store.Items.Where(row => row.Id != item.Id).ToArray()) && _expandedTask == item.Id)
                _expandedTask = null;
        };
        confirm.Items.Add(remove);
        delete.Click += (_, _) => confirm.IsOpen = true;

        return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { flag, timer, details, delete } };
    }

    private void ConfigureFlagMenu(Button flag, TodoItem item)
    {
        var menu = ActivityPanel.ReaderMenu(flag);
        Section("截止日");
        Choice(item.Deadline is { } due ? $"更改截止日（{due:MM-dd}）" : "设置截止日…", () =>
            Dispatcher.InvokeAsync(() => OpenDatePicker(flag,
                day => UpdateTask(item.Id, row => row with { Deadline = DateOnly.FromDateTime(day) }),
                item.Deadline?.ToDateTime(TimeOnly.MinValue) ?? _today), DispatcherPriority.Input), Glyph("\uE787"));
        if (item.Deadline is not null) Choice("清除截止日", () => UpdateTask(item.Id, row => row with { Deadline = null }));

        Section("时间");
        Choice(item.Reminder is { } reminder ? $"更改提醒（{reminder.LocalDateTime:HH:mm}）" : "定在几点…", () =>
        {
            if (_store.Items.FirstOrDefault(row => row.Id == item.Id) is { } current) OpenEditor(current, reminder: true);
        }, Glyph("\uE823"));
        if (item.Reminder is not null)
            Choice("清除提醒及重复设置", () => UpdateTask(item.Id, row =>
                row with { PlannedDay = row.PlannedDay ?? row.ScheduledDay(DateOnly.FromDateTime(_today)),
                    Reminder = null, RemindedAt = null, Weekly = 0 }));

        Section("优先级");
        foreach (var priority in new[] { "高优先级", "中优先级", "低优先级" })
            Choice(priority, () => UpdateTask(item.Id, row => row with { Priority = priority }),
                DrawRowIcon(FlagShape, PriorityColor(priority)), item.Priority == priority);
        if (item.Priority is not null) Choice("清除优先级", () => UpdateTask(item.Id, row => row with { Priority = null }));

        Section("颜色");
        foreach (var (name, value) in CalendarTodoColors)
            Choice(name, () => UpdateTask(item.Id, row => row with { Color = name }),
                new Ellipse { Width = 8, Height = 8, Fill = SettingsRows.Brush(value) }, item.Color == name);
        if (item.Color is not null) Choice("清除颜色", () => UpdateTask(item.Id, row => row with { Color = null }));

        Section("其他");
        var projectMenu = new MenuItem { Header = "移动到项目" };
        PopulateProjectMenu(projectMenu, project => UpdateTask(item.Id, row => row with { Project = project }));
        menu.Items.Add(projectMenu);
        if (TryHttpUrl(item.Url, out var uri)) Choice("打开链接", () => OpenUrl(uri));
        flag.Click += (_, _) => menu.IsOpen = true;

        void Section(string label)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = label, IsEnabled = false, FontSize = 11, FontWeight = FontWeights.SemiBold });
        }

        void Choice(string label, Action action, FrameworkElement? icon = null, bool selected = false)
        {
            var entry = new MenuItem { Header = selected ? label + "  ✓" : label, Icon = icon };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }
    }

    private FrameworkElement TaskDetails(TodoItem item)
    {
        var panel = new StackPanel();
        _detailEditor = panel;
        panel.PreviewMouseDown += (_, args) =>
        {
            DependencyObject? element = args.OriginalSource as DependencyObject;
            while (element is Visual && element is not TextBox) element = VisualTreeHelper.GetParent(element);
            if (element is not TextBox) return;
            if (IsEditing && !ReferenceEquals(_editorSurface, panel)) SetEditing(false);
            _editorSurface = panel;
            if (IsEditing && !_editorHasFocus)
            {
                _editorHasFocus = true;
                EditingChanged?.Invoke(true);
            }
            else SetEditing(true);
        };

        foreach (var task in item.Subtasks ?? [])
        {
            var mark = new CheckBox { IsChecked = task.Done, Content = task.Title, VerticalAlignment = VerticalAlignment.Center };
            mark.SetResourceReference(Control.ForegroundProperty, task.Done ? IslandTheme.Muted : IslandTheme.Ink);
            mark.Click += (_, _) => UpdateTask(item.Id, row => row with
            {
                Subtasks = (row.Subtasks ?? []).Select(child => child.Id == task.Id ? child with { Done = mark.IsChecked == true } : child).ToArray()
            });
            var remove = RowAction(TrashShape, $"删除子任务「{task.Title}」");
            remove.Click += (_, _) => UpdateTask(item.Id, row => row with
                { Subtasks = (row.Subtasks ?? []).Where(child => child.Id != task.Id).ToArray() });
            DockPanel.SetDock(remove, Dock.Right);
            panel.Children.Add(new DockPanel { Children = { remove, mark } });
        }

        var draft = new TextBox { MaxLength = 120, ToolTip = "输入子任务，回车添加" };
        StyleWorkInput(draft);
        AutomationProperties.SetName(draft, "子任务名称");
        var add = WorkspaceButton("添加子任务", "添加子任务");
        void AddChild()
        {
            string title = draft.Text.Trim();
            if (title.Length == 0) { draft.Focus(); return; }
            var child = new TodoSubtask(Guid.NewGuid(), title);
            UpdateTask(item.Id, row => row with { Subtasks = (row.Subtasks ?? []).Append(child).ToArray() });
        }
        add.Click += (_, _) => AddChild();
        draft.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            AddChild();
        };
        DockPanel.SetDock(add, Dock.Right);
        panel.Children.Add(new DockPanel { Margin = new Thickness(0, 2, 0, 6), Children = { add, draft } });

        panel.Children.Add(ExpandedTabs.Label("备注", 12, IslandTheme.Muted));
        var note = new TextBox { Text = item.Note ?? "", MaxLength = 4000, MinHeight = 62, MaxHeight = 125,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        StyleWorkInput(note);
        AutomationProperties.SetName(note, "待办备注");
        note.TextChanged += (_, _) => UpdateTask(item.Id, row => row with { Note = note.Text }, refresh: false);
        panel.Children.Add(note);
        var card = WorkCard(panel, new Thickness(9));
        card.Margin = new Thickness(52, 0, 6, 7);
        return card;
    }

    private bool UpdateTask(Guid id, Func<TodoItem, TodoItem> update, bool refresh = true)
    {
        if (!_store.Items.Any(item => item.Id == id)) return false;
        if (refresh && IsEditing) SetEditing(false);
        return Commit(_store.Items.Select(item => item.Id == id ? update(item) : item).ToArray(), refresh);
    }

    private static Brush? PriorityColor(string? priority) => priority switch
    {
        "高优先级" => SettingsRows.Brush("#F37683"),
        "中优先级" => SettingsRows.Brush("#E9C858"),
        _ => null
    };

    private static Button RowAction(string shape, string name, Brush? ink = null)
    {
        var button = ExpandedTabs.MakeFlatButton("");
        button.Content = DrawRowIcon(shape, ink);
        button.Width = button.Height = 29;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(0, 0, 2, 0);
        button.Focusable = true;
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static Path DrawRowIcon(string shape, Brush? ink)
    {
        var icon = new Path { Data = Geometry.Parse(shape), Width = 15, Height = 15,
            Stretch = Stretch.Uniform, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
        if (ink is not null) icon.Stroke = ink;
        else icon.SetResourceReference(Shape.StrokeProperty, IslandTheme.Muted);
        return icon;
    }
}
