using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Island.App.Persistence;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private string[] _savedProjects = Load<string[]>("todo-projects.json") ?? [];
    private string _taskProject = "全部";
    private string _taskOrder = "手动";

    private TodoItem[] FilterTasks(TodoItem[] tasks)
    {
        var rows = tasks.Where(item => _taskProject == "全部" || (item.Project ?? "临时") == _taskProject);
        return (_taskOrder switch
        {
            "截止日" => rows.OrderBy(item => item.Deadline ?? DateOnly.MaxValue),
            "优先级" => rows.OrderBy(item => item.Priority switch { "高优先级" => 0, "中优先级" => 1, "低优先级" => 2, _ => 3 }),
            "提醒时间" => rows.OrderBy(item => item.Reminder ?? DateTimeOffset.MaxValue),
            _ => rows
        }).OrderBy(item => item.IsDone(new DateTimeOffset(_date))).ToArray();
    }

    private void TaskFilters()
    {
        string[] projects = ["全部", "临时", .. _savedProjects.Concat(_todo.Items.Select(item => item.Project).OfType<string>()).Append(_taskProject).Except(["全部","临时"])];
        var project = new ComboBox { ItemsSource = projects, SelectedItem = _taskProject };
        var sort = new ComboBox { ItemsSource = new[] { "手动", "截止日", "优先级", "提醒时间" }, SelectedItem = _taskOrder };
        project.SelectionChanged += (_, _) => { if (project.SelectedItem is string name && name != _taskProject) { _taskProject = name; ShowTodo(); } };
        sort.SelectionChanged += (_, _) => { if (sort.SelectedItem is string order && order != _taskOrder) { _taskOrder = order; ShowTodo(); } };
        var name = new TextBox { Watermark = "新项目", Width = 120, MaxLength = 60 };
        _body.Children.Add(Row(project, name, Flat("＋", () =>
        {
            if (name.Text?.Trim() is not { Length: > 0 } value || value is "全部" or "临时") return;
            _savedProjects = _savedProjects.Append(value).Distinct().ToArray();
            LocalDataStore.WriteProtected("todo-projects.json", _savedProjects);
            _taskProject = value;
            ShowTodo();
        }), sort, Flat("归档已完成", () =>
        {
            var ids = FilterTasks(TodosOn(_date)).Where(item => item.Weekly == 0 && item.IsDone(new DateTimeOffset(_date))).Select(item => item.Id).ToHashSet();
            SaveTodos(_todo.Items.Select(item => ids.Contains(item.Id) ? item with { Archived = true } : item).ToArray());
        })));
    }

    private void TaskCollection(bool archive)
    {
        _body.Children.Clear();
        _workLabels.Clear();
        _body.Children.Add(Flat("‹ 待办", ShowTodo));
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var task in _todo.Items.OrderBy(item => item.NextPlannedDay(today)))
        {
            if (archive && task.Archived)
                _body.Children.Add(Card(SettingRow(task.Title, Flat("恢复", () => ReplaceTodo(task with { Archived = false })))));
            if (!archive && task.NextPlannedDay(today) is { } date)
                _body.Children.Add(Card(SettingRow($"{date:yyyy-MM-dd}  {task.Title}", Flat("查看", () =>
                { _date = date.ToDateTime(TimeOnly.MinValue); _taskProject = "全部"; ShowTodo(); }))));
        }
        if (_body.Children.Count == 1) _body.Children.Add(Muted(archive ? "暂无归档" : "暂无已安排的待办"));
    }

    private void TaskDetails(Guid id)
    {
        _todoEditing = true;
        _body.Children.Clear();
        var item = _todo.Items.First(row => row.Id == id);
        void Update(Func<TodoItem, TodoItem> change, bool refresh = true)
        {
            if (!_todo.Save(_todo.Items.Select(row => row.Id == id ? change(row) : row).ToArray())) _status.Text = "待办保存失败";
            else if (refresh) TaskDetails(id);
        }
        _body.Children.Add(Row(Flat("‹ 返回", ShowTodo), Text(item.Title, 16)));
        foreach (var child in item.Subtasks ?? [])
        {
            var check = new CheckBox { Content = child.Title, IsChecked = child.Done };
            check.Click += (_, _) => Update(row => row with { Subtasks = row.Subtasks!.Select(entry =>
                entry.Id == child.Id ? entry with { Done = check.IsChecked == true } : entry).ToArray() });
            _body.Children.Add(Row(check, Flat("移除", () => Update(row => row with
                { Subtasks = row.Subtasks!.Where(entry => entry.Id != child.Id).ToArray() }))));
        }
        var draft = new TextBox { Watermark = "输入子任务，回车添加", Width = 320 };
        void Add()
        {
            if (draft.Text?.Trim() is { Length: > 0 } title)
                Update(row => row with { Subtasks = [.. row.Subtasks ?? [], new TodoSubtask(Guid.NewGuid(), title)] });
        }
        draft.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        _body.Children.Add(Row(draft, Primary("添加子任务", Add)));
        var note = new TextBox { Text = item.Note, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 130, Watermark = "备注" };
        note.TextChanged += (_, _) => Update(row => row with { Note = note.Text }, false);
        _body.Children.Add(note);
    }

    private void ShowNote()
    {
        _todoEditing = true;
        _body.Children.Clear();
        var notes = NotesStore.LoadCollection();
        if (!File.Exists(Path.Combine(LocalDataStore.DirectoryPath, "todo-notes.bin")) && Directory.Exists(LocalDataStore.DirectoryPath))
        {
            notes = Directory.EnumerateFiles(LocalDataStore.DirectoryPath, "note-????-??-??.json")
                .Select(path => new TodoNote(Guid.NewGuid(), Path.GetFileNameWithoutExtension(path)[5..],
                    LocalDataStore.ReadProtected<string>(Path.GetFileName(path)) ?? "", File.GetLastWriteTimeUtc(path)))
                .Where(note => note.Text.Length > 0).ToArray();
            NotesStore.SaveCollection(notes);
        }
        void Save(TodoNote note)
        {
            notes = notes.Where(entry => entry.Id != note.Id).Append(note).ToArray();
            NotesStore.SaveCollection(notes);
        }
        void Edit(TodoNote note)
        {
            _body.Children.Clear();
            var title = new TextBox { Text = note.Title, Watermark = "标题" };
            var body = new TextBox { Text = note.Text, Watermark = "正文", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 250 };
            void Update() => Save(note with { Title = title.Text ?? "", Text = body.Text ?? "", Updated = DateTimeOffset.Now });
            title.TextChanged += (_, _) => Update();
            body.TextChanged += (_, _) => Update();
            _body.Children.Add(Flat("‹ 笔记", ShowNote));
            _body.Children.Add(title);
            _body.Children.Add(body);
        }
        _body.Children.Add(Row(Flat("‹ 待办", ShowTodo), Primary("＋ 新建笔记", () => Edit(new TodoNote(Guid.NewGuid(), "", "", DateTimeOffset.Now)))));
        foreach (var note in notes.OrderByDescending(entry => entry.Pinned).ThenByDescending(entry => entry.Updated))
        {
            var remove = new Button { Content = "删除" };
            remove.Click += (_, _) =>
            {
                if (!Equals(remove.Content, "确认删除")) { remove.Content = "确认删除"; return; }
                NotesStore.SaveCollection(notes.Where(entry => entry.Id != note.Id).ToArray());
                ShowNote();
            };
            _body.Children.Add(Card(SettingRow($"{note.Updated:MM-dd HH:mm}   {note.Title}", Row(Flat("编辑", () => Edit(note)),
                Flat(note.Pinned ? "取消置顶" : "置顶", () => { Save(note with { Pinned = !note.Pinned }); ShowNote(); }), remove))));
        }
    }
}
