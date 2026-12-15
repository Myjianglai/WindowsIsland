using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed partial class TodoView
{
    private TodoNote[] _notes = [];

    private void ShowNotes()
    {
        _leftActions.Visibility = Visibility.Collapsed;
        _status.Text = "";
        try { _notes = NotesStore.LoadCollection(); }
        catch (Exception) { _card.Child = EmptyState("无法读取笔记"); return; }

        var add = WorkspaceButton("＋  新建笔记", "新建笔记");
        add.HorizontalContentAlignment = HorizontalAlignment.Left;
        add.MinHeight = 34;
        add.Margin = new Thickness(0, 0, 0, 9);
        add.Click += (_, _) =>
        {
            var note = new TodoNote(Guid.NewGuid(), "", "", DateTimeOffset.Now);
            if (SaveNotes(_notes.Append(note).ToArray())) EditNote(note);
        };
        var list = new StackPanel();
        foreach (var note in _notes.OrderByDescending(note => note.Pinned).ThenByDescending(note => note.Updated))
        {
            var open = ExpandedTabs.MakeFlatButton("");
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            open.Padding = new Thickness(4, 4, 4, 4);
            open.Focusable = true;
            var title = ExpandedTabs.Label(NoteTitle(note), 14);
            title.FontWeight = FontWeights.SemiBold;
            string preview = note.Text.ReplaceLineEndings(" ").Trim();
            if (preview.Length > 160) preview = preview[..160] + "…";
            var summary = ExpandedTabs.Label($"{note.Updated.LocalDateTime:MM-dd HH:mm}  {preview}", 12, IslandTheme.Muted);
            summary.Margin = new Thickness(0, 4, 0, 0);
            open.Content = new StackPanel { Children = { title, summary } };
            open.Click += (_, _) => EditNote(note);
            var actions = NoteActions(note, ShowNotes, ShowNotes);
            DockPanel.SetDock(actions, Dock.Right);
            var row = WorkCard(new DockPanel { Children = { actions, open } }, new Thickness(8, 5, 8, 5));
            row.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(row);
        }
        DockPanel.SetDock(add, Dock.Top);
        _card.Child = new DockPanel { Children = { add, new ScrollViewer { Content = list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto } } };
    }

    private void EditNote(TodoNote note)
    {
        if (IsEditing) SetEditing(false);
        _leftActions.Visibility = Visibility.Collapsed;
        var back = WorkspaceButton("‹  返回笔记", "返回笔记列表");
        back.Click += (_, _) => { SetEditing(false); ShowNotes(); };
        var actions = NoteActions(note, () =>
        {
            SetEditing(false);
            var current = _notes.FirstOrDefault(entry => entry.Id == note.Id);
            if (current is not null) EditNote(current);
        }, () => { SetEditing(false); ShowNotes(); });
        DockPanel.SetDock(actions, Dock.Right);
        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 7), Children = { actions, back } };

        var title = new TextBox { Text = note.Title, MaxLength = 120, FontWeight = FontWeights.SemiBold };
        var content = new TextBox { Text = note.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
        StyleWorkInput(title);
        StyleWorkInput(content);
        content.Padding = new Thickness(10);
        content.FontSize = 15;
        AutomationProperties.SetName(title, "笔记标题");
        AutomationProperties.SetName(content, "笔记正文");
        var hint = ExpandedTabs.Label("笔记标题", 14, IslandTheme.Muted);
        hint.IsHitTestVisible = false;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(9, 0, 0, 0);
        hint.Visibility = title.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var titleRow = new Grid { Margin = new Thickness(0, 0, 0, 6), Children = { title, hint } };

        void SaveDraft()
        {
            hint.Visibility = title.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            SaveNotes(_notes.Select(item => item.Id == note.Id ? item with
                { Title = title.Text, Text = content.Text, Updated = DateTimeOffset.Now } : item).ToArray());
        }
        title.TextChanged += (_, _) => SaveDraft();
        content.TextChanged += (_, _) => SaveDraft();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(titleRow, Dock.Top);
        var editor = new DockPanel { Children = { header, titleRow, content } };
        _card.Child = editor;
        TrackEditor(editor, resumeEditing: true);
        SetEditing(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (title.IsVisible) (note.Title.Length == 0 ? title : content).Focus();
        }));
    }

    private StackPanel NoteActions(TodoNote note, Action refresh, Action removed)
    {
        var pin = WorkspaceButton(note.Pinned ? "取消置顶" : "置顶", note.Pinned ? "取消置顶笔记" : "置顶笔记");
        pin.Click += (_, _) =>
        {
            if (SaveNotes(_notes.Select(entry => entry.Id == note.Id ? entry with { Pinned = !entry.Pinned } : entry).ToArray()))
                refresh();
        };
        var delete = WorkspaceButton("删除", "删除笔记");
        var menu = ActivityPanel.ReaderMenu(delete);
        var confirm = new MenuItem { Header = "删除这条笔记" };
        confirm.Click += (_, _) =>
        {
            if (SaveNotes(_notes.Where(entry => entry.Id != note.Id).ToArray())) removed();
        };
        menu.Items.Add(confirm);
        delete.Click += (_, _) => menu.IsOpen = true;
        return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { pin, delete } };
    }

    private bool SaveNotes(TodoNote[] notes)
    {
        try { NotesStore.SaveCollection(notes); _notes = notes; _status.Text = ""; return true; }
        catch (Exception) { _status.Text = "笔记保存失败"; return false; }
    }

    private static string NoteTitle(TodoNote note) =>
        string.IsNullOrWhiteSpace(note.Title) ? "未命名笔记" : note.Title;
}
