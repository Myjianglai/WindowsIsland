using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Island.App.Persistence;
using Island.App.Providers;
using Island.Core.Events;
using Island.Core.Work;
using Microsoft.Win32;

namespace Island.App.UI;

internal sealed partial class TodoView : Grid
{
    private sealed record DayChoice(DateTime Day, string Caption);
    private readonly TodoStore _store;
    private readonly HashSet<Guid> _remindedWithoutSave = [];
    private readonly TextBlock _counter = ExpandedTabs.Label("0/0", 35);
    private readonly TextBlock _status = ExpandedTabs.Label("", 11, IslandTheme.Muted);
    private readonly Border _card = new();
    private readonly StackPanel _leftActions = new();
    private readonly ContentControl _reminderOptions = new();
    private readonly ProgressBar _progress = new() { Width = 95, Height = 5, Minimum = 0, Maximum = 1,
        Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(Button Button, string Name, string Icon)> _tabs = [];
    private readonly Button _excel = ExpandedTabs.MakeButton("");
    private readonly Button _sortButton = ExpandedTabs.MakeButton("手动  ▾");
    private readonly TextBlock _workSummary = ExpandedTabs.Label("", 11, IslandTheme.Muted);
    private readonly List<(Guid Id, TextBlock Label, string Title)> _workLabels = [];
    private readonly List<(TextBlock Label, DateTimeOffset Due)> _deadlineLabels = [];
    private int _mode;
    private bool _showCompleted;
    private Action? _resetQuickAdd;
    private FrameworkElement? _editorSurface;
    private bool _editorHasFocus;
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private Popup? _datePicker;
    public bool IsDatePickerOpen => _datePicker?.IsOpen == true;
    private DateTime _today = DateTime.Today;
    private DateTime _day = DateTime.Today;
    private readonly HashSet<(Guid, DateTimeOffset)> _pomodoroAlerts = [];
    private readonly WrapPanel _navigation = new() { Orientation = Orientation.Horizontal };
    public event Action<bool>? EditingChanged;
    public event Action? ItemsChanged;
    public event Action<DateTime>? DaySelected;
    public bool IsEditing { get; private set; }
    public bool HoldsKeyboard => IsEditing && (_editorSurface is null || _editorHasFocus);

    public void ReleaseEditorFocus(bool outsideWindow = false)
    {
        var editor = _editorSurface;
        if (editor is null || !_editorHasFocus ||
            (!outsideWindow && (editor.IsMouseOver || _reminderOptions.IsMouseOver))) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!ReferenceEquals(_editorSurface, editor) || !_editorHasFocus) return;
            if (ReferenceEquals(editor, _composer)) { SetEditing(false); Render(); return; }
            if (ReferenceEquals(editor, _detailEditor)) { SetEditing(false); return; }
            if (editor is TextBox { Text.Length: 0 } && _resetQuickAdd is not null)
            {
                CancelEditing();
                return;
            }
            _editorHasFocus = false;
            if (editor.IsKeyboardFocusWithin) Keyboard.ClearFocus();
            EditingChanged?.Invoke(false);
        }));
    }

    private void TrackEditor(FrameworkElement editor, bool resumeEditing = false)
    {
        _editorSurface = editor;
        editor.PreviewMouseDown += (_, _) =>
        {
            if (resumeEditing && !IsEditing)
            {
                _editorSurface = editor;
                SetEditing(true);
                return;
            }
            if (!ReferenceEquals(_editorSurface, editor) || _editorHasFocus) return;
            if (!IsEditing) return;
            _editorHasFocus = true;
            EditingChanged?.Invoke(true);
        };
    }
    internal string? ActiveTimer => _store.Items.FirstOrDefault(item=>item.IsTiming)?.Title;
    public void StopTimers() => _store.StopTimers(DateTimeOffset.Now);
    public TodoPreview? GetPreview(DateTimeOffset now) => _store.GetPreview(now, ActivityPanel.Options.CarryTodo);

    public TodoView(TodoStore? store = null)
    {
        _store = store ?? new TodoStore();
        ActivityPanel.SettingsChanged += () => { if (!IsEditing && _mode != 1) Render(); };
        Margin = new Thickness(8, 5, 5, 7);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        var left = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var header = new DockPanel();
        var navigation = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left, Child = _navigation };
        navigation.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        foreach (var (caption, glyph) in new (string, string)[]
        {
            ("今天", "\uE9D5"), ("笔记", "\uE70F"), ("日历", "\uE787"), ("计划", "\uE916"), ("归档", "\uE7B8")
        })
        {
            int index = _tabs.Count;
            var button = ExpandedTabs.MakeButton("");
            button.SetResourceReference(StyleProperty, "IslandPillButton");
            button.Padding = new Thickness(9, 4, 9, 4);
            button.Margin = new Thickness(0, 0, 2, 0);
            button.ToolTip = caption;
            System.Windows.Automation.AutomationProperties.SetName(button, caption);
            button.Click += (_, _) =>
            {
                if (index == 0)
                {
                    _day = _today;
                    _month = new DateTime(_today.Year, _today.Month, 1);
                }
                SelectMode(index);
            };
            _tabs.Add((button, caption, glyph));
            if (index != 2) _navigation.Children.Add(button);
        }
        _counter.FontSize = 13;
        _counter.VerticalAlignment = VerticalAlignment.Center;
        _counter.FontWeight = FontWeights.Bold;
        _progress.SetResourceReference(Control.ForegroundProperty, IslandTheme.Accent);
        var completion = new StackPanel { Orientation = Orientation.Horizontal, Children = { _progress, _counter } };
        _excel.Content = "⋯";
        _excel.SetResourceReference(StyleProperty, "IslandPillButton");
        _excel.Margin = new Thickness(8, 0, 0, 0);
        _excel.ToolTip = "待办操作";
        AutomationProperties.SetName(_excel, "待办操作");
        _sortButton.SetResourceReference(StyleProperty, "IslandPillButton");
        _sortButton.Margin = new Thickness(10, 0, 0, 0);
        ConfigureSorting(_sortButton);
        completion.Children.Add(_sortButton);
        completion.Children.Add(_excel);
        DockPanel.SetDock(completion, Dock.Right);
        header.Children.Add(completion);
        header.Children.Add(navigation);
        left.Children.Add(header);
        var actions = new DockPanel { MinHeight = 38, Margin = new Thickness(0, 7, 0, 0) };
        var bar = WorkCard(actions, new Thickness(7, 3, 7, 3));
        _leftActions.Children.Add(bar);
        _leftActions.Children.Add(_projectChips);
        try { _projects = LocalDataStore.ReadProtected<string[]>("todo-projects.bin") ?? []; }
        catch (Exception) { }
        var import = new MenuItem { Header = "从 Excel 导入到全部待办", Icon = Glyph("\uE896") };
        var export = new MenuItem { Header = "将全部待办导出到 Excel", Icon = Glyph("\uE898") };
        var detailed = new MenuItem { Header = "添加待办并设置详情" };
        detailed.Click += (_, _) => OpenEditor(null, reminder: false);
        import.Click += async (_, _) => await TransferExcelAsync(import: true);
        export.Click += async (_, _) => await TransferExcelAsync(import: false);
        var calendar = new MenuItem { Header = "打开待办日历" };
        calendar.Click += (_, _) => SelectMode(2);
        var archive = new MenuItem { Header = "归档今天已完成的任务" };
        archive.Click += (_, _) => ArchiveCompleted();
        var menu = ActivityPanel.ReaderMenu(_excel);
        foreach (var entry in new[] { detailed, calendar, archive, import, export }) menu.Items.Add(entry);
        _excel.Click += (_, _) => menu.IsOpen = true;
        var selectedDate = ExpandedTabs.MakeButton("");
        selectedDate.SetResourceReference(StyleProperty, "IslandPillButton");
        selectedDate.Margin = new Thickness(6, 0, 0, 0);
        var dateCaption = ExpandedTabs.Label("今天", 12);
        selectedDate.Content = IconCaption("\uE787", dateCaption);
        System.Windows.Automation.AutomationProperties.SetName(selectedDate, "选择待办日期");
        selectedDate.Click += (_, _) => OpenDatePicker(selectedDate);
        DockPanel.SetDock(selectedDate, Dock.Right);
        actions.Children.Add(selectedDate);
        _composerProject.SetResourceReference(StyleProperty, "IslandPillButton");
        _composerProject.Margin = new Thickness(6, 0, 0, 0);
        ConfigureComposerProjects();
        DockPanel.SetDock(_composerProject, Dock.Right);
        actions.Children.Add(_composerProject);
        actions.Children.Add(BuildComposer());
        LayoutUpdated += (_, _) =>
        {
            string date = _day == _today ? "今天" : $"{_day:MM-dd}";
            if (dateCaption.Text != date) dateCaption.Text = date;
        };
        left.Children.Add(_leftActions);
        left.Children.Add(_reminderOptions);
        _status.Margin = new Thickness(0, 2, 0, 0);
        left.Children.Add(_workSummary);
        left.Children.Add(_status);
        Children.Add(left);
        SetRow(_card, 1);
        Children.Add(_card);
        SelectMode(0);
    }

    private async Task TransferExcelAsync(bool import)
    {
        if (IsEditing) return;
        if (_store.ReadError is { } error)
        {
            _status.Text = error;
            return;
        }
        const string filter = "Excel 工作簿 (*.xlsx)|*.xlsx";
        SetEditing(true);
        try
        {
            var owner = Window.GetWindow(this);
            if (import)
            {
                var dialog = new OpenFileDialog { Title = "从 Excel 导入到全部待办", Filter = filter, CheckFileExists = true };
                if (dialog.ShowDialog(owner) != true) return;
                var imported = await Task.Run(() => TodoSpreadsheet.Import(dialog.FileName));
                var merged = TodoSpreadsheet.Merge(_store.Items, imported);
                int added = merged.Length - _store.Items.Count;
                if (added == 0 || Commit(merged))
                    _status.Text = $"导入 {added} 项，跳过 {imported.Length - added} 项";
            }
            else
            {
                var dialog = new SaveFileDialog { Title = "导出全部待办", Filter = filter, DefaultExt = ".xlsx",
                    AddExtension = true, FileName = "灵动岛待办.xlsx" };
                if (dialog.ShowDialog(owner) != true) return;
                var snapshot = _store.Items;
                await Task.Run(() => TodoSpreadsheet.Export(dialog.FileName, snapshot));
                _status.Text = $"已导出 {snapshot.Count} 项";
            }
        }
        catch (InvalidDataException ex) { _status.Text = ex.Message; }
        catch (Exception) { _status.Text = import ? "无法读取该 Excel 文件" : "无法保存 Excel 文件"; }
        finally
        {
            string feedback = _status.Text;
            SetEditing(false);
            Render();
            if (!string.IsNullOrEmpty(feedback)) _status.Text = feedback;
        }
    }

    public void CheckReminders(DateTimeOffset now, Func<IslandEvent, bool> publish)
    {
        var activeBefore = _store.Items.FirstOrDefault(item => item.IsTiming)?.Id;
        if (!_store.Tick(now)) _status.Text = "工时保存失败，请检查本机存储";
        if (activeBefore != _store.Items.FirstOrDefault(item => item.IsTiming)?.Id && !IsEditing) Render();
        RefreshWorkTime(now);
        if (now.LocalDateTime.Date != _today && !IsEditing)
        {
            var previousDay = _today;
            _today = now.LocalDateTime.Date;
            if (_month.Year == previousDay.Year && _month.Month == previousDay.Month)
                _month = new DateTime(_today.Year, _today.Month, 1);
            if (_day == previousDay) _day = _today;
            if (_mode != 1) Render();
        }
        if (ActivityPanel.Options.CarryTodo)
        {
            var today = DateOnly.FromDateTime(now.LocalDateTime);
            var items = _store.Items.Select(item => item.CarryTo(today)).ToArray();
            if (!items.SequenceEqual(_store.Items)) Commit(items);
        }
        if (ActivityPanel.Options.Pomodoro)
        {
            foreach (var item in _store.Items)
                if (item.StartedAt is { } start && item.EndedAt is null && !item.IsDone(now) &&
                    start.AddMinutes(ActivityPanel.Options.PomodoroMinutes) <= now && !_pomodoroAlerts.Contains((item.Id, start)) &&
                    publish(new IslandEvent("番茄钟", IslandEventType.Task, item.Title, "计时结束")))
                    _pomodoroAlerts.Add((item.Id, start));
        }
        foreach (var item in _store.Items.Where(item => item.IsDue(now)).ToArray())
        {
            if (_remindedWithoutSave.Contains(item.Id)) continue;
            var alert = new IslandEvent("待办清单", IslandEventType.Task, item.Title, "到提醒时间了");
            if (!publish(alert)) break;
            if (!_store.Save(_store.Items.Select(row => row.Id == item.Id ? row with { RemindedAt = now } : row).ToArray()))
            {
                _remindedWithoutSave.Add(item.Id);
                _status.Text = "提醒状态无法保存";
                break;
            }
        }
    }

    private void Render()
    {
        if (_tabs.Count > 3)
        {
            var today = DateOnly.FromDateTime(_today);
            _tabs[3].Button.Visibility = _mode == 3 || _store.Items.Any(item => item.NextPlannedDay(today).HasValue)
                ? Visibility.Visible : Visibility.Collapsed;
        }
        _workLabels.Clear();
        _deadlineLabels.Clear();
        RefreshWorkTime(DateTimeOffset.Now);
        _workSummary.Visibility = _mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (_mode == 1) return;
        _leftActions.Visibility = _mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_mode == 2) { ShowCalendar(); return; }
        if (_mode == 3) { ShowUpcoming(); return; }
        if (_mode == 4) { ShowArchive(); return; }
        RenderProjectChips();
        var items = ItemsOn(_day).Where(MatchesProject).ToArray();
        int done = items.Count(item => item.IsDone(new DateTimeOffset(_day)));
        _counter.ToolTip = _day.ToString("yyyy-MM-dd");
        _counter.Text = $"{done}/{items.Length} 已完成";
        _progress.Visibility = _counter.Visibility = items.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _progress.Value = items.Length == 0 ? 0 : done / (double)items.Length;
        _card.Child = RenderItems(items);
        _status.Text = _store.ReadError ?? "";
    }

    private void StartQuickAdd(ContentControl slot)
    {
        var previous = slot.Content;
        var input = new TextBox { MaxLength = 200, Padding = new Thickness(8, 6, 8, 6),
            ToolTip = "输入标题，按 Enter 添加，按 Esc 取消" };
        input.SetResourceReference(Control.BackgroundProperty, IslandTheme.Surface);
        input.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        input.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Accent);
        slot.Content = input;
        _resetQuickAdd = () => slot.Content = previous;
        TrackEditor(input);
        SetEditing(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => input.Focus()));
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CancelEditing(); return; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            string title = input.Text.Trim();
            if (title.Length == 0) return;
            if (Replace(new TodoItem(Guid.NewGuid(), title, null, 0, PlannedDay: DateOnly.FromDateTime(_day))))
                CancelEditing();
        };
    }

    internal bool AddCalendarTodo(DateTime day, string title) =>
        Replace(new TodoItem(Guid.NewGuid(), title, null, 0, PlannedDay: DateOnly.FromDateTime(day)));

    internal JiraTodoResult AddJiraTodo(JiraTaskRow task, DateOnly day)
    {
        string url = JiraClient.Site + "/browse/" + Uri.EscapeDataString(task.Key);
        var today = DateOnly.FromDateTime(DateTime.Today);
        bool carry = ActivityPanel.Options.CarryTodo;
        DateOnly DisplayDay(TodoItem item) => item.AppearsOn(today, today, carry) ? today : item.ScheduledDay(today);

        var existing = _store.Items.FirstOrDefault(item => string.Equals(item.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return new JiraTodoResult(false, true, DisplayDay(existing));

        string title = string.IsNullOrWhiteSpace(task.Summary) ? task.Key : $"{task.Key} · {task.Summary}";
        var item = new TodoItem(Guid.NewGuid(), title, null, 0, Url: url, PlannedDay: day);
        bool saved = Replace(item);
        return new JiraTodoResult(saved, false, saved ? DisplayDay(item) : null);
    }

    internal bool HasVisibleTodo(DateTime date) => ItemsOn(date).Length != 0;

    internal bool SetTodoCompleted(Guid id, bool completed)
    {
        var item = _store.Items.FirstOrDefault(candidate => candidate.Id == id);
        if (ActivityPanel.Options.CarryTodo) item = item?.CarryTo(DateOnly.FromDateTime(DateTime.Today));
        return item is not null && Replace(item with { CompletedAt = completed ? DateTimeOffset.Now : null });
    }

    internal FrameworkElement BuildCalendarTodoRow(TodoItem item, DateTime date)
    {
        bool done = item.IsDone(new DateTimeOffset(date));
        bool timing = item.IsTiming;
        var dock = new DockPanel { LastChildFill = true };
        var row = new Border { Child = dock, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(0, 2, 0, 2), BorderThickness = new Thickness(1) };
        row.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        row.SetResourceReference(Border.BackgroundProperty, IslandTheme.BackgroundColor);

        var check = ExpandedTabs.MakeFlatButton("");
        check.Padding = new Thickness(2);
        check.Margin = new Thickness(0, 0, 5, 0);
        check.ToolTip = done ? "取消完成" : "标记完成";
        if (item.Weekly != 0 && date.Date != _today)
        {
            check.IsEnabled = false;
            check.ToolTip = "重复待办在当天勾选";
        }
        System.Windows.Automation.AutomationProperties.SetName(check, check.ToolTip.ToString());
        var circle = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        circle.SetResourceReference(Border.BorderBrushProperty, done ? "AccountGreen" : IslandTheme.Muted);
        if (done)
        {
            circle.SetResourceReference(Border.BackgroundProperty, "AccountGreen");
            circle.Child = new TextBlock { Text = "✓", FontSize = 11, Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        check.Content = circle;
        check.Click += (_, _) => SetTodoCompleted(item.Id, !done);
        DockPanel.SetDock(check, Dock.Left);
        dock.Children.Add(check);

        Button ActionButton(string glyph, string name, Action<Button> action)
        {
            var button = ExpandedTabs.MakeFlatButton("");
            button.Content = Glyph(glyph);
            button.Padding = new Thickness(5, 3, 5, 3);
            button.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => action(button);
            DockPanel.SetDock(button, Dock.Right);
            dock.Children.Add(button);
            return button;
        }

        void Update(Func<TodoItem, TodoItem> change)
        {
            if (_store.Items.FirstOrDefault(candidate => candidate.Id == item.Id) is { } current) Replace(change(current));
        }

        ActionButton("\uE74D", "删除待办", _ => Commit(_store.Items.Where(candidate => candidate.Id != item.Id).ToArray()));
        if (TryHttpUrl(item.Url, out var link)) ActionButton("\uE8A7", "打开待办链接", _ => OpenUrl(link));
        if (!done || timing)
            ActionButton(timing ? "\uE71A" : "\uE768", timing ? "暂停计时" : "开始 / 继续计时", _ => ToggleTimer(item.Id));
        var flag = ActionButton("\uE7C1", "标记待办", button =>
        {
            var menu = new ContextMenu { PlacementTarget = button };
            void Add(string text, Action change, bool selected = false)
            {
                var entry = new MenuItem { Header = text, IsCheckable = selected, IsChecked = selected };
                entry.Click += (_, _) => change();
                menu.Items.Add(entry);
            }
            var picker = new DatePicker { SelectedDate = item.PlannedDay?.ToDateTime(TimeOnly.MinValue) ?? date, MinWidth = 145 };
            picker.SelectedDateChanged += (_, _) =>
            {
                if (picker.SelectedDate is not { } day) return;
                menu.IsOpen = false;
                Update(current => current with { PlannedDay = DateOnly.FromDateTime(day), CarriedFrom = null });
            };
            menu.Items.Add(new MenuItem { Header = new StackPanel { Children = { new TextBlock { Text = "计划日期" }, picker } },
                StaysOpenOnClick = true });
            menu.Items.Add(new Separator());
            foreach (string priority in new[] { "高优先级", "中优先级", "低优先级" })
                Add(priority, () => Update(current => current with { Priority = priority }), item.Priority == priority);
            Add("清除优先级", () => Update(current => current with { Priority = null }));
            menu.Items.Add(new Separator());
            foreach (var tag in CalendarTodoColors)
                Add(tag.Key, () => Update(current => current with { Color = tag.Key }), item.Color == tag.Key);
            Add("清除颜色", () => Update(current => current with { Color = null }));
            button.ContextMenu = menu;
            menu.IsOpen = true;
        });
        if (item.Priority is { } priorityLabel)
        {
            flag.ToolTip = priorityLabel;
            flag.Foreground = priorityLabel == "高优先级" ? SettingsRows.Brush("#F36575")
                : priorityLabel == "中优先级" ? SettingsRows.Brush("#E9C858") : SettingsRows.Muted;
        }

        var title = ExpandedTabs.Label(item.DurationMinutes is { } duration ? $"{item.Title} · {duration} 分钟" : item.Title,
            13, done ? IslandTheme.Muted : IslandTheme.Ink);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.ToolTip = item.Title;
        if (done) title.TextDecorations = TextDecorations.Strikethrough;
        ApplyTodoColor(title, item, done);
        var tracked = (item.Id, title, item.Title);
        _workLabels.Add(tracked);
        title.Unloaded += (_, _) => _workLabels.Remove(tracked);
        RefreshWorkTime(DateTimeOffset.Now);
        dock.Children.Add(title);
        return row;
    }

    private static readonly Dictionary<string, string> CalendarTodoColors = new()
    {
        ["红色"] = "#F36575", ["橙色"] = "#FFA75F", ["黄色"] = "#E9C858", ["绿色"] = "#60C989",
        ["蓝色"] = "#65AFF1", ["紫色"] = "#BBA0F5"
    };

    private static void ApplyTodoColor(TextBlock label, TodoItem item, bool done)
    {
        if (!done && item.Color is { } color && CalendarTodoColors.TryGetValue(color, out var brush))
            label.Foreground = SettingsRows.Brush(brush);
        if (item.Priority is { } priority) label.ToolTip = $"{item.Title} · {priority}";
    }

    internal TodoItem[] ItemsOn(DateTime date)
    {
        var day = DateOnly.FromDateTime(date);
        var today = DateOnly.FromDateTime(DateTime.Today);
        bool carry = ActivityPanel.Options.CarryTodo;
        return _store.Items.Where(item => item.AppearsOn(day, today, carry)).ToArray();
    }

    private FrameworkElement RenderItems(TodoItem[] items)
    {
        _detailEditor = null;
        if (items.Length == 0) return _mode == 0 ? TodayEmpty() : EmptyState("这一天还没有待办");

        var day = new DateTimeOffset(_day);
        var pending = Sorted(items.Where(item => !item.IsDone(day)));
        var completed = Sorted(items.Where(item => item.IsDone(day)));
        var sections = new StackPanel();
        if (pending.Length > 0)
        {
            sections.Children.Add(SectionHeading($"待完成  {pending.Length}"));
            sections.Children.Add(TaskRows(pending, completed: false));
        }
        if (completed.Length > 0)
        {
            var toggle = ExpandedTabs.MakeFlatButton($"{(_showCompleted ? "▾" : "▸")}  已完成  {completed.Length}");
            toggle.Margin = new Thickness(0, pending.Length > 0 ? 10 : 0, 0, 4);
            toggle.HorizontalAlignment = HorizontalAlignment.Left;
            toggle.Focusable = true;
            toggle.Click += (_, _) => { _showCompleted = !_showCompleted; Render(); };
            sections.Children.Add(toggle);
            if (_showCompleted) sections.Children.Add(TaskRows(completed, completed: true));
        }
        RefreshWorkTime(DateTimeOffset.Now);
        return new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private StackPanel TaskRows(TodoItem[] items, bool completed)
    {
        var rows = new StackPanel();
        for (int index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var mark = ExpandedTabs.MakeButton(completed ? "✓" : "○");
            mark.SetResourceReference(StyleProperty, "IslandPillButton");
            mark.SetResourceReference(Control.ForegroundProperty, completed ? "AccountGreen" : IslandTheme.Muted);
            mark.Width = mark.Height = 27;
            mark.Padding = new Thickness(0);
            mark.FontSize = 14;
            mark.ToolTip = completed ? "取消完成" : "标记完成";
            if (item.Weekly != 0 && _day != _today)
            {
                mark.IsEnabled = false;
                mark.ToolTip = "重复待办在当天勾选";
            }
            AutomationProperties.SetName(mark, mark.ToolTip + " " + item.Title);
            mark.Click += (_, _) => SetTodoCompleted(item.Id, !completed);
            DockPanel.SetDock(mark, Dock.Left);

            var grip = ExpandedTabs.MakeFlatButton("⠿");
            grip.Visibility = _sortMode == 0 ? Visibility.Visible : Visibility.Collapsed;
            grip.Width = 22;
            grip.Padding = new Thickness(0);
            grip.Margin = new Thickness(0, 0, 3, 0);
            grip.Cursor = Cursors.SizeAll;
            grip.ToolTip = "拖动排序";
            AutomationProperties.SetName(grip, $"调整「{item.Title}」的顺序");
            DockPanel.SetDock(grip, Dock.Left);

            bool expanded = _expandedTask == item.Id;
            var commands = RowActions(item, completed, expanded);
            DockPanel.SetDock(commands, Dock.Right);

            var title = ExpandedTabs.Label(item.Title, 15, completed ? IslandTheme.Muted : IslandTheme.Ink);
            title.FontWeight = FontWeights.Medium;
            if (completed) title.TextDecorations = TextDecorations.Strikethrough;
            ApplyTodoColor(title, item, completed);
            var meta = new WrapPanel();
            void Meta(string text, string color = IslandTheme.Muted)
            {
                var label = ExpandedTabs.Label(text, 11, color);
                label.Margin = new Thickness(0, 3, 10, 0);
                meta.Children.Add(label);
            }

            if (!completed && item.CarriedFrom is { } origin && origin < DateOnly.FromDateTime(_day))
                Meta($"从 {origin:MM-dd} 顺延");
            else if (!completed && item.Weekly == 0 && _day < _today && item.Reminder is null && item.Deadline is null)
                Meta("已过计划日", IslandTheme.Alert);
            if (!completed && item.Reminder is { } reminder)
            {
                var due = item.Weekly == 0 ? reminder : new DateTimeOffset(_day + reminder.LocalDateTime.TimeOfDay);
                var deadline = ExpandedTabs.Label("", 11, IslandTheme.Muted);
                deadline.Margin = new Thickness(0, 3, 10, 0);
                meta.Children.Add(deadline);
                _deadlineLabels.Add((deadline, due));
            }
            if (!completed && item.Weekly != 0) Meta("每周重复");
            if (!completed && item.Deadline is { } date)
                Meta(item.DeadlinePassed(DateOnly.FromDateTime(_today)) ? $"截止已过 · {date:MM-dd}" : $"截止 {date:MM-dd}",
                    item.DeadlinePassed(DateOnly.FromDateTime(_today)) ? IslandTheme.Alert : IslandTheme.Muted);
            if (item.Subtasks is { Length: > 0 } subtasks)
                Meta($"子任务 {subtasks.Count(subtask => subtask.Done)}/{subtasks.Length}");
            if (!string.IsNullOrWhiteSpace(item.Priority)) Meta(item.Priority);
            if (!string.IsNullOrWhiteSpace(item.Project)) Meta(item.Project);
            if (item.Sessions.Length > 0)
            {
                var elapsed = ExpandedTabs.Label("", 11, item.IsTiming ? IslandTheme.Accent : IslandTheme.Muted);
                elapsed.Margin = new Thickness(0, 3, 10, 0);
                meta.Children.Add(elapsed);
                _workLabels.Add((item.Id, elapsed, ""));
            }

            var body = ExpandedTabs.MakeFlatButton("");
            body.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            body.Padding = new Thickness(7, 6, 7, 6);
            body.Margin = new Thickness(0);
            body.Content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, meta } };
            body.ToolTip = item.Title;
            body.Click += (_, _) => OpenEditor(item, reminder: false);
            var line = new DockPanel { MinHeight = 39, Children = { grip, mark, commands, body } };
            var contents = new StackPanel { Children = { line } };
            if (expanded) contents.Children.Add(TaskDetails(item));
            var row = new Border { Margin = new Thickness(0, 0, 0, 3), Child = contents };
            void ShowActions() => commands.Opacity = row.IsMouseOver || row.IsKeyboardFocusWithin || expanded || item.IsTiming ? 1 : 0;
            row.MouseEnter += (_, _) => ShowActions();
            row.MouseLeave += (_, _) => ShowActions();
            row.IsKeyboardFocusWithinChanged += (_, _) => ShowActions();
            ShowActions();
            row.SetResourceReference(StyleProperty, "TodoListRow");
            var marker = TryFindResource(IslandTheme.Accent) as Brush ?? Brushes.DodgerBlue;
            AnimatedRowDrag.Attach(row, grip, (from, to) =>
            {
                var reordered = _store.Items.ToList();
                int source = reordered.FindIndex(candidate => candidate.Id == items[from].Id);
                int target = reordered.FindIndex(candidate => candidate.Id == items[to].Id);
                if (source < 0 || target < 0) return;
                var moved = reordered[source];
                reordered.RemoveAt(source);
                reordered.Insert(target, moved);
                Commit(reordered.ToArray());
            }, marker);
            rows.Children.Add(row);
        }
        return rows;
    }

    private void ShowUpcoming()
    {
        var today = DateOnly.FromDateTime(_today);
        var upcoming = _store.Items.Select(item => (Item: item, Day: item.NextPlannedDay(today)))
            .Where(entry => entry.Day.HasValue).OrderBy(entry => entry.Day).GroupBy(entry => entry.Day!.Value).ToArray();
        if (upcoming.Length == 0) { _card.Child = EmptyState("暂无后续计划"); return; }

        var sections = new StackPanel();
        foreach (var group in upcoming)
        {
            var day = group.Key.ToDateTime(TimeOnly.MinValue);
            sections.Children.Add(SectionHeading($"{day:M月d日 ddd} · {group.Count()} 项"));
            foreach (var entry in group)
            {
                var row = ExpandedTabs.MakeFlatButton("");
                row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Padding = new Thickness(8, 6, 8, 6);
                row.Focusable = true;
                var title = ExpandedTabs.Label(entry.Item.Title, 14);
                title.FontWeight = FontWeights.Medium;
                var sub = ExpandedTabs.Label(entry.Item.Weekly == 0 ? "打开该日待办" : "重复任务 · 下次计划", 11, IslandTheme.Muted);
                row.Content = new StackPanel { Children = { title, sub } };
                row.Click += (_, _) => ShowDay(day);
                var card = new Border { Child = row, Margin = new Thickness(0, 0, 0, 3) };
                card.SetResourceReference(StyleProperty, "TodoListRow");
                sections.Children.Add(card);
            }
        }
        _card.Child = new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static TextBlock SectionHeading(string text)
    {
        var label = ExpandedTabs.Label(text, 12, IslandTheme.Muted);
        label.Margin = new Thickness(5, 7, 0, 6);
        label.FontWeight = FontWeights.SemiBold;
        return label;
    }

    private static FrameworkElement EmptyState(string message)
    {
        var empty = ExpandedTabs.Label(message, 14, IslandTheme.Muted);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Margin = new Thickness(0, 28, 0, 0);
        return empty;
    }

    public void CancelEditing()
    {
        if (_datePicker is { } picker) picker.IsOpen = false;
        if (!IsEditing) return;
        SetEditing(false);
        if (_mode == 1) { _leftActions.Visibility = Visibility.Collapsed; return; }
        Render();
    }

    private void OpenEditor(TodoItem? item, bool reminder)
    {
        if (IsEditing) SetEditing(false);
        var editor = new StackPanel();
        var text = new TextBox { Text = item?.Title ?? "", MaxLength = 200, Padding = new Thickness(6, 4, 6, 4),
            ToolTip = "要做点什么？回车保存", MinHeight = 27 };
        text.SetResourceReference(Control.BackgroundProperty, IslandTheme.Surface);
        text.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        text.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Accent);
        var prompt = ExpandedTabs.Label("要做点什么？回车保存", 12, IslandTheme.Muted);
        prompt.IsHitTestVisible = false;
        prompt.Margin = new Thickness(8, 0, 0, 0);
        prompt.VerticalAlignment = VerticalAlignment.Center;
        void UpdatePrompt() => prompt.Visibility = text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        text.TextChanged += (_, _) => UpdatePrompt();
        UpdatePrompt();
        editor.Children.Add(new Grid { Children = { text, prompt } });
        var url = new TextBox { Text = item?.Url ?? "", MaxLength = 2048, Padding = new Thickness(6, 4, 6, 4),
            ToolTip = "可选，填写 http 或 https 链接", MinHeight = 27, Margin = new Thickness(0, 5, 0, 0) };
        url.SetResourceReference(Control.BackgroundProperty, IslandTheme.Surface);
        url.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        url.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Accent);
        editor.Children.Add(url);
        var todayKey = DateOnly.FromDateTime(DateTime.Today);
        var plan = new DatePicker
        {
            SelectedDate = (ActivityPanel.Options.CarryTodo ? item?.CarryTo(todayKey) : item)?
                .ScheduledDay(todayKey).ToDateTime(TimeOnly.MinValue) ?? _day,
            Margin = new Thickness(0, 5, 0, 0)
        };
        System.Windows.Automation.AutomationProperties.SetName(plan, "计划日期");
        editor.Children.Add(new StackPanel { Orientation = Orientation.Horizontal,
            Children = { new Label { Content = "计划日期", Target = plan }, plan } });
        var when = item?.Reminder?.LocalDateTime ?? (_day == DateTime.Today ? DateTime.Now.AddMinutes(15) : _day.AddHours(9));
        var today = DateTime.Today;
        var options = Enumerable.Range(0, 366).Select(days => today.AddDays(days)).Append(when.Date).Distinct()
            .Order().Select(day => new DayChoice(day, (day - today).Days switch
            {
                0 => "今天", 1 => "明天", 2 => "后天", _ => day.ToString("M/d", CultureInfo.InvariantCulture)
            })).ToArray();
        var date = new ReminderWheel(options.Length, Array.FindIndex(options, option => option.Day == when.Date),
            index => options[index].Caption, "提醒日期", wrap: false);
        var hours = new ReminderWheel(24, when.Hour, ClockCaption, "小时", wrap: true);
        var minutes = new ReminderWheel(60, when.Minute, ClockCaption, "分钟", wrap: true);
        var time = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        foreach (var width in new[] { new GridLength(1.65, GridUnitType.Star), new GridLength(1, GridUnitType.Star),
                     GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            time.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var highlight = new Border { Height = 28, CornerRadius = new CornerRadius(7), VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false };
        highlight.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
        Grid.SetColumnSpan(highlight, 4);
        time.Children.Add(highlight);
        var separator = ExpandedTabs.Label(":", 17);
        separator.VerticalAlignment = VerticalAlignment.Center;
        foreach (var (control, column) in new (FrameworkElement, int)[] { (date, 0), (hours, 1), (separator, 2), (minutes, 3) })
        {
            Grid.SetColumn(control, column);
            time.Children.Add(control);
        }
        var days = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
        var repeat = new CheckBox[7];
        string[] week = ["一", "二", "三", "四", "五", "六", "日"];
        for (int index = 0; index < week.Length; index++)
        {
            int day = (index + 1) % 7;
            var box = new CheckBox { Content = week[index], IsChecked = ((item?.Weekly ?? 0) & (1 << day)) != 0,
                Margin = new Thickness(0, 0, 4, 0) };
            box.SetResourceReference(FrameworkElement.StyleProperty, "TodoRepeatDay");
            System.Windows.Automation.AutomationProperties.SetName(box, $"每周{week[index]}");
            box.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
            repeat[day] = box;
            days.Children.Add(box);
        }
        var addReminder = ExpandedTabs.MakeButton("设置提醒");
        var noReminder = ExpandedTabs.MakeButton("暂不提醒");
        var cancel = ExpandedTabs.MakeButton("取消");
        var save = ExpandedTabs.MakeButton("完成");
        noReminder.SetResourceReference(FrameworkElement.StyleProperty, "IslandCancelButton");
        cancel.SetResourceReference(FrameworkElement.StyleProperty, "IslandCancelButton");
        save.SetResourceReference(FrameworkElement.StyleProperty, "IslandConfirmButton");
        save.MinWidth = 62;
        var repeatPanel = new StackPanel
        {
            Margin = new Thickness(0, 7, 0, 0),
            Children = { ExpandedTabs.Label("每周重复", 11, IslandTheme.Muted), days, noReminder }
        };
        noReminder.HorizontalAlignment = HorizontalAlignment.Left;
        _reminderOptions.Content = repeatPanel;
        bool scheduled = reminder || item?.Reminder is not null;
        void ShowReminder(bool visible)
        {
            scheduled = visible;
            time.Visibility = repeatPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            _leftActions.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            addReminder.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        }
        addReminder.Click += (_, _) => ShowReminder(true);
        noReminder.Click += (_, _) => ShowReminder(false);
        cancel.Click += (_, _) => CancelEditing();
        editor.Children.Add(time);
        editor.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 3, 0, 0), Children = { addReminder, cancel, save } });
        ShowReminder(scheduled);
        void Save()
        {
            string title = text.Text.Trim();
            if (title.Length == 0) { _status.Text = "请输入待办内容"; return; }
            string? address = string.IsNullOrWhiteSpace(url.Text) ? null : url.Text.Trim();
            if (address is not null && !TryHttpUrl(address, out _))
            { _status.Text = "链接需以 http:// 或 https:// 开头"; return; }
            if (plan.SelectedDate is not { } plannedDay) { _status.Text = "请选择计划日期"; return; }
            int mask = 0;
            DateTimeOffset? alert = null;
            if (scheduled)
            {
                var at = options[date.SelectedIndex].Day.AddHours(hours.SelectedIndex).AddMinutes(minutes.SelectedIndex);
                if (TimeZoneInfo.Local.IsInvalidTime(at)) { _status.Text = "请选择可用的本地时间"; return; }
                alert = new DateTimeOffset(at);
                for (int index = 0; index < repeat.Length; index++)
                    if (repeat[index].IsChecked == true) mask |= 1 << index;
            }
            var current = _store.Items.FirstOrDefault(candidate => candidate.Id == item?.Id) ?? item;
            var planned = DateOnly.FromDateTime(plannedDay);
            var row = new TodoItem(item?.Id ?? Guid.NewGuid(), title, alert, mask, item?.CompletedAt,
                item is not null && item.Reminder == alert && item.Weekly == mask ? item.RemindedAt : null, address,
                current?.StartedAt, current?.EndedAt, planned, item?.Priority, item?.Color,
                current?.WorkSessions, current?.LastObservedAt,
                mask == 0 && current is not null && current.ScheduledDay(todayKey) == planned ? current.CarriedFrom : null,
                Project: current is null ? _draftProject : current.Project, Archived: current?.Archived == true,
                Deadline: current?.Deadline, Note: current?.Note, Subtasks: current?.Subtasks);
            if (Replace(row))
            {
                CancelEditing();
            }
        }
        save.Click += (_, _) => Save();
        editor.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { CancelEditing(); e.Handled = true; }
            else if (e.Key == Key.Enter && text.IsKeyboardFocusWithin) { Save(); e.Handled = true; }
        };
        _card.Child = editor;
        TrackEditor(editor);
        SetEditing(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsEditing && ReferenceEquals(_card.Child, editor)) { text.Focus(); text.CaretIndex = text.Text.Length; }
        }));
    }

    private static string ClockCaption(int value) => value.ToString("00", CultureInfo.InvariantCulture);

    private static TextBlock Glyph(string glyph) => new()
    {
        Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel IconCaption(string glyph, string caption) => IconCaption(glyph, ExpandedTabs.Label(caption, 12));

    private static StackPanel IconCaption(string glyph, TextBlock caption)
    {
        caption.Margin = new Thickness(5, 0, 0, 0);
        caption.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { Glyph(glyph), caption } };
    }

    private void SelectMode(int mode)
    {
        if (IsEditing) SetEditing(false);
        _mode = mode;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var (button, name, icon) = _tabs[i];
            button.Content = IconCaption(icon, name);
            if (mode == i)
            {
                button.SetResourceReference(Control.BackgroundProperty, IslandTheme.Edge);
            }
            else button.Background = Brushes.Transparent;
        }
        _workSummary.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
        _progress.Visibility = _counter.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        _sortButton.Visibility = mode == 0 ? Visibility.Visible : Visibility.Collapsed;
        _excel.Visibility = mode == 1 ? Visibility.Collapsed : Visibility.Visible;
        if (mode == 1) ShowNotes();
        else Render();
    }

    private FrameworkElement BuildMonth(DateTime displayed, Action<int> changeMonth, Action<DateTime> selectDate, bool picker,
        DateTime? selected = null)
    {
        var month = new DockPanel { LastChildFill = true };
        var monthHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        DockPanel.SetDock(monthHeader, Dock.Top);
        month.Children.Add(monthHeader);
        Button MonthAction(string caption, string tip, Action action, Dock dock)
        {
            var button = ExpandedTabs.MakeFlatButton(caption);
            button.ToolTip = tip;
            button.Click += (_, _) => action();
            DockPanel.SetDock(button, dock);
            monthHeader.Children.Add(button);
            return button;
        }
        MonthAction("‹", "上个月", () => changeMonth(-1), Dock.Left).IsEnabled = displayed.Year > 1 || displayed.Month > 1;
        if (!picker)
        {
            var today = MonthAction("", "回到今天", () => selectDate(DateTime.Today), Dock.Right);
            today.Content = IconCaption("\uE787", "今天");
        }
        MonthAction("›", "下个月", () => changeMonth(1), Dock.Right).IsEnabled = displayed.Year < 9999 || displayed.Month < 12;
        var caption = ExpandedTabs.Label(displayed.ToString("yyyy年M月", CultureInfo.InvariantCulture), 14);
        caption.FontWeight = FontWeights.SemiBold;
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.VerticalAlignment = VerticalAlignment.Center;
        monthHeader.Children.Add(caption);
        var grid = new UniformGrid { Columns = 7, Rows = 7 };
        foreach (var weekday in new[] { "一", "二", "三", "四", "五", "六", "日" })
        {
            var heading = ExpandedTabs.Label(weekday, 11, IslandTheme.Muted);
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            heading.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(heading);
        }
        int offset = ((int)displayed.DayOfWeek + 6) % 7;
        var holidayEvents = displayed.Year is 1 or 9999 ? Array.Empty<AgendaEvent>() :
            CalendarStore.Events(displayed.AddDays(-offset), displayed.AddDays(42 - offset));
        for (int i = 0; i < 42; i++)
        {
            int relative = i - offset;
            if (relative < 0 && displayed == DateTime.MinValue ||
                relative >= 31 && displayed.Year == 9999 && displayed.Month == 12)
            {
                grid.Children.Add(new Border());
                continue;
            }
            var date = displayed.AddDays(relative);
            var button = ExpandedTabs.MakeButton("");
            button.Background = Brushes.Transparent;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(2, 1, 2, 1);
            button.Click += (_, _) => selectDate(date);
            button.ToolTip = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            System.Windows.Automation.AutomationProperties.SetName(button, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            var number = ExpandedTabs.Label(date.Day.ToString(CultureInfo.InvariantCulture), 12,
                date.Month == displayed.Month ? IslandTheme.Ink : IslandTheme.Muted);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;
            if (date == (selected ?? _day))
            {
                number.Foreground = Brushes.Black;
                button.SetResourceReference(Control.BackgroundProperty, IslandTheme.Accent);
            }
            if (HasVisibleTodo(date))
            {
                var dateLabel = $"{date:yyyy-MM-dd} · 有待办";
                button.ToolTip = dateLabel;
                System.Windows.Automation.AutomationProperties.SetName(button, dateLabel);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Content = new Grid { Children = { number, TodoDateMarker(date == (selected ?? _day)) } };
            }
            else button.Content = number;
            if (CalendarStore.HolidayOn(date, holidayEvents) is { } holiday)
            {
                if (button.Content is not Grid header)
                {
                    button.Content = null;
                    header = new Grid { Children = { number } };
                    button.Content = header;
                }
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                header.Children.Add(CalendarAgenda.HolidayBadge(holiday, date == (selected ?? _day)));
                button.ToolTip += " · " + holiday.Description;
                AutomationProperties.SetName(button, button.ToolTip.ToString());
            }
            grid.Children.Add(button);
        }
        month.Children.Add(grid);
        return month;
    }

    internal static FrameworkElement TodoDateMarker(bool selected)
    {
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 5, Height = 5, Margin = new Thickness(0, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false
        };
        if (selected) dot.Fill = SettingsRows.Brush("#164739");
        else dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, IslandTheme.CalendarAccent);
        return dot;
    }

    private void OpenDatePicker(Button anchor, Action<DateTime>? selectDeadline = null, DateTime? selection = null)
    {
        if (_datePicker is { IsOpen: true } open) { open.IsOpen = false; return; }
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Custom, StaysOpen = false,
            AllowsTransparency = true };
        popup.CustomPopupPlacementCallback = (size, target, _) =>
        [
            new CustomPopupPlacement(new Point(target.Width - size.Width, target.Height + 4), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(target.Width - size.Width, -size.Height - 4), PopupPrimaryAxis.Horizontal)
        ];
        var contents = new DockPanel();
        var footer = new UniformGrid { Rows = 1, Margin = new Thickness(0, 7, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        contents.Children.Add(footer);
        void Choose(DateTime day) { popup.IsOpen = false; (selectDeadline ?? SelectDay)(day); }
        var today = DateTime.Today;
        foreach (var (label, day) in new[] { ("今天", today), ("明天", today.AddDays(1)),
            ("下周一", today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7)) })
        {
            var shortcut = WorkspaceButton(label, $"选择{label}");
            shortcut.Click += (_, _) => Choose(day);
            footer.Children.Add(shortcut);
        }
        var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        contents.Children.Add(body);
        var start = selection ?? _day;
        var displayed = new DateTime(start.Year, start.Month, 1);
        void RefreshMonth() => body.Content = BuildMonth(displayed, offset =>
        {
            displayed = displayed.AddMonths(offset);
            RefreshMonth();
        }, Choose, picker: true, selected: selection);
        RefreshMonth();
        var frame = WorkCard(contents, new Thickness(10));
        frame.Width = 310;
        frame.Height = 320;
        popup.Child = frame;
        popup.Closed += (_, _) => { if (ReferenceEquals(_datePicker, popup)) _datePicker = null; };
        _datePicker = popup;
        popup.IsOpen = true;
    }

    private void ShowCalendar()
    {
        _leftActions.Visibility = Visibility.Collapsed;
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56, GridUnitType.Star) });
        var month = BuildMonth(_month, offset => { _month = _month.AddMonths(offset); Render(); }, SelectDay, picker: false);
        var calendar = new Border { Child = month, Padding = new Thickness(8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        calendar.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        calendar.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        layout.Children.Add(calendar);

        var items = ItemsOn(_day);
        int done = items.Count(item => item.IsDone(new DateTimeOffset(_day)));
        var sidebar = new DockPanel { Margin = new Thickness(12, 0, 0, 0) };
        SetColumn(sidebar, 1);
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var ratio = ExpandedTabs.Label($"{done}/{items.Length} 已完成", 11, IslandTheme.Muted);
        DockPanel.SetDock(ratio, Dock.Right);
        title.Children.Add(ratio);
        var dayTitle = ExpandedTabs.Label(_day == DateTime.Today ? "今天" : _day.ToString("M月d日"), 19);
        dayTitle.FontWeight = FontWeights.SemiBold;
        title.Children.Add(new StackPanel { Children = { dayTitle,
            ExpandedTabs.Label(_day.ToString("yyyy年M月d日dddd", CultureInfo.GetCultureInfo("zh-CN")), 11, IslandTheme.Muted) } });
        DockPanel.SetDock(title, Dock.Top);
        sidebar.Children.Add(title);
        var add = ExpandedTabs.MakeButton("＋   添加待办");
        add.HorizontalContentAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 0, 0, 6);
        var quickAdd = new ContentControl { Content = add, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        add.Click += (_, _) => StartQuickAdd(quickAdd);
        DockPanel.SetDock(quickAdd, Dock.Top);
        sidebar.Children.Add(quickAdd);
        sidebar.Children.Add(RenderItems(items));
        layout.Children.Add(sidebar);
        _card.Child = layout;
    }

    private void SelectDay(DateTime date)
    {
        ShowDay(date);
        DaySelected?.Invoke(date.Date);
    }

    internal void ShowDay(DateTime date)
    {
        _day = date.Date;
        _month = new DateTime(date.Year, date.Month, 1);
        if (_mode == 3) SelectMode(0);
        else Render();
    }


    private static bool TryHttpUrl(string? value, out Uri target) =>
        Uri.TryCreate(value, UriKind.Absolute, out target!) &&
        (target.Scheme == Uri.UriSchemeHttp || target.Scheme == Uri.UriSchemeHttps);

    private void OpenUrl(Uri target)
    {
        try { Process.Start(new ProcessStartInfo(target.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception) { _status.Text = "无法打开链接"; }
    }

    private void ToggleTimer(Guid id)
    {
        if (!_store.ToggleTimer(id, DateTimeOffset.Now)) { _status.Text = "无法保存工时"; return; }
        if (!IsEditing) Render();
        ItemsChanged?.Invoke();
    }

    private void RefreshWorkTime(DateTimeOffset now)
    {
        _workSummary.Text = $"{_day:MM-dd} 实际工时 {WorkTime.Format(_store.WorkedOn(DateOnly.FromDateTime(_day), now))}";
        _workSummary.ToolTip = "按实际计时日期汇总；暂停不计时。关闭应用或休眠后自动暂停，返回后请继续计时。";
        foreach (var (id, label, title) in _workLabels)
            if (_store.Items.FirstOrDefault(item => item.Id == id) is { } item)
            {
                string elapsed = item.Sessions.Length == 0 ? "" :
                    $"{(item.IsTiming ? "计时中 " : "累计 ")}{WorkTime.Format(item.Elapsed(now))}";
                label.Text = title.Length == 0 ? elapsed : elapsed.Length == 0 ? title : $"{title} · {elapsed}";
            }
        foreach (var (label, due) in _deadlineLabels)
        {
            bool overdue = due <= now && _day <= _today;
            label.Text = overdue ? $"逾期 · {due.LocalDateTime:MM-dd HH:mm}"
                : $"提醒 {due.LocalDateTime:MM-dd HH:mm}";
            label.SetResourceReference(TextBlock.ForegroundProperty, overdue ? IslandTheme.Alert : IslandTheme.Muted);
        }
    }

    private bool Replace(TodoItem item) => Commit(_store.Items.Any(row => row.Id == item.Id)
        ? _store.Items.Select(row => row.Id == item.Id ? item : row).ToArray() : _store.Items.Append(item).ToArray());

    private bool Commit(TodoItem[] items, bool refresh = true)
    {
        if (ActivityPanel.Options.CarryTodo)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            items = items.Select(item => item.CarryTo(today)).ToArray();
        }
        if (!_store.Save(items))
        {
            _status.Text = "无法保存待办";
            return false;
        }
        if (refresh && !IsEditing) Render();
        ItemsChanged?.Invoke();
        return true;
    }

    private void SetEditing(bool editing)
    {
        if (IsEditing == editing) return;
        bool heldKeyboard = HoldsKeyboard;
        IsEditing = editing;
        _editorHasFocus = editing;
        if (!editing)
        {
            if (_editorSurface?.IsKeyboardFocusWithin == true) Keyboard.ClearFocus();
            _editorSurface = null;
            _resetQuickAdd?.Invoke();
            _resetQuickAdd = null;
            _reminderOptions.Content = null;
            _leftActions.Visibility = Visibility.Visible;
        }
        if (editing || heldKeyboard) EditingChanged?.Invoke(editing);
    }
}
