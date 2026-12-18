using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using Microsoft.Win32;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed class StorageSettings : StackPanel
{
    readonly TextBlock status = Note("");
    readonly TextBlock destination = Note("");
    readonly TextBlock configSize = Note("");
    readonly TextBlock proofSize = Note("");
    readonly TextBlock proofPath = Note("");
    readonly Button cancel;
    static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = SettingsRows.Muted, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    static Button ActionButton(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), MinHeight = 32, Padding = new Thickness(13, 5, 13, 5) };
        button.Click += (_, _) => { try { action(); } catch (Exception ex) { MessageBox.Show(ex.Message, "本地存储"); } };
        return button;
    }
    static string Size(long bytes) => bytes >= 1048576 ? $"{bytes / 1048576d:F1} MB" : $"{bytes / 1024d:F1} KB";
    static DockPanel Strip(UIElement left, UIElement right)
    {
        var row = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right); row.Children.Add(left);
        return row;
    }
    void Card(string title, string icon, string hint, TextBlock path, TextBlock usage, Action choose, bool proofs)
    {
        var panel = new StackPanel();
        var heading = Note(title);
        heading.FontSize = 16; heading.FontWeight = FontWeights.SemiBold; heading.Foreground = SettingsRows.Ink;
        var label = new StackPanel { Orientation = Orientation.Horizontal };
        label.Children.Add(SettingsRows.Icon(icon, SettingsRows.Accent));
        label.Children.Add(heading);
        panel.Children.Add(Strip(label, usage));
        var help = Note(hint); help.Margin = new Thickness(24, 5, 0, 14);
        panel.Children.Add(help);
        path.Foreground = SettingsRows.Ink;
        path.TextWrapping = TextWrapping.NoWrap; path.TextTrimming = TextTrimming.CharacterEllipsis;
        path.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("Text") { Source = path });
        var line = new DockPanel();
        line.Children.Add(SettingsRows.Icon("\uE8B7", SettingsRows.Muted)); line.Children.Add(path);
        var field = new Border { Background = SettingsRows.Field, CornerRadius = new CornerRadius(7), Padding = new Thickness(11, 6, 11, 6), Child = line };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ActionButton("打开", () => {
            Directory.CreateDirectory(path.Text);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path.Text) { UseShellExecute = true });
        }));
        var change = ActionButton(proofs ? "更换并移动" : "更换位置", choose);
        change.Background = SettingsRows.Selection; change.Foreground = SettingsRows.Accent;
        buttons.Children.Add(change);
        panel.Children.Add(Strip(field, buttons));
        if (!proofs)
        {
            var pending = Strip(destination, cancel);
            pending.Margin = new Thickness(0, 10, 0, 0);
            pending.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = cancel });
            panel.Children.Add(pending);
        }
        Children.Add(new Border { Background = SettingsRows.Surface, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(18, 15, 18, 16), Margin = new Thickness(0, 0, 0, 14), Child = panel });
    }
    internal StorageSettings()
    {
        cancel = ActionButton("取消迁移", () => { IslandStorage.Schedule(""); Update(); });
        Card("报销凭证", "\uE8A5", $"按报销月份归档，例如 {DateTime.Today:yyyyMM}。更换位置会移动已有凭证，立即生效。", proofPath, proofSize, () => Choose(true), true);
        Card("配置与缓存", "\uE713", "包含账号、加密凭据和报销索引。重启后迁移，Agent 钩子位置不变。", Note(LocalDataStore.DirectoryPath), configSize, () => Choose(false), false);
        var clean = SettingsRows.Group(this, "空间清理");
        clean.Children.Add(SettingsRows.Row("报销凭证与记录", ActionButton("按年月清理", ShowPeriods), true));
        clean.Children.Add(periods);
        clean.Children.Add(SettingsRows.Row("未关联的凭证", ActionButton("检查并清理", () => Clean(false)), true));
        clean.Children.Add(SettingsRows.Row("配置迁移后校验一致的旧副本", ActionButton("检查并清理", () => Clean(true)), true));
        var info = Note("按年月清理会删除所选月份的全部凭证和本地记录。仅清理未关联凭证不会影响报销记录。");
        info.Margin = new Thickness(14, 5, 14, 14); clean.Children.Add(info);
        status.Margin = new Thickness(4, 0, 4, 8); status.Foreground = SettingsRows.Accent;
        Children.Add(status); Loaded += (_, _) => Update();
    }
    async void Choose(bool proofs)
    {
        try
        {
            var current = proofs ? Reimbursement.ProofRoot : LocalDataStore.DirectoryPath;
            var name = proofs ? "IslandReceipts" : "WindowsIsland";
            var picker = new OpenFolderDialog { Title = "选择保存位置，将在其中创建 " + name, InitialDirectory = Path.GetDirectoryName(current) };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            var target = Path.GetFileName(picker.FolderName).Equals(name, StringComparison.OrdinalIgnoreCase) ? picker.FolderName : Path.Combine(picker.FolderName, name);
            if (IslandStorage.Same(current, target)) { status.Text = "已在使用该目录。"; return; }
            var prompt = proofs ? "将所有月份的凭证移动到以下目录，校验成功后删除原件。账号和邮箱设置保持不变。" :
                "下次启动时迁移配置与缓存。默认目录下的凭证随配置迁移，单独设置的凭证目录保持不变。";
            if (MessageBox.Show(Window.GetWindow(this), prompt + "\n\n" + target + "\n\n请选择仅本人可访问的位置。", "确认更换位置", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
            if (!proofs) { IslandStorage.Schedule(target); Update(); return; }
            IsEnabled = false; status.Text = "正在复制并校验凭证…";
            var retained = await Reimbursement.MoveProofs(target);
            Update(); status.Text = retained == 0 ? "凭证目录已更新。" : $"已切换目录，原位置有 {retained} 个文件未能移除。";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { IsEnabled = true; }
    }
    async void Update()
    {
        try
        {
            periods.Visibility = Visibility.Collapsed;
            var pending = IslandStorage.Pending;
            destination.Text = "重启后迁移到  " + pending;
            cancel.Visibility = pending == "" ? Visibility.Collapsed : Visibility.Visible;
            status.Text = Reimbursement.StorageError == "" ? IslandStorage.Status : Reimbursement.StorageError;
            var root = proofPath.Text = Reimbursement.ProofRoot;
            var sizes = await Task.Run(() => {
                var files = ProofStorage.Files(root).ToList();
                var bytes = files.Sum(f => f.Length);
                return (count: files.Count, bytes, config: IslandStorage.Usage() - (IslandStorage.Same(root, IslandStorage.Claims(LocalDataStore.DirectoryPath)) ? bytes : 0));
            });
            if (root != proofPath.Text) return;
            proofSize.Text = $"{sizes.count} 个文件   ·   {Size(sizes.bytes)}";
            configSize.Text = Size(sizes.config);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    readonly StackPanel periods = new() { Margin = new Thickness(14, 0, 14, 12), Visibility = Visibility.Collapsed };
    void ShowPeriods()
    {
        if (periods.Visibility == Visibility.Visible) { periods.Visibility = Visibility.Collapsed; return; }
        var plan = Reimbursement.CleanupPlan();
        if (plan.Entries.Length == 0) { status.Text = "暂无可清理的报销记录。"; return; }
        periods.Children.Clear();
        var keys = plan.Entries.Select(e => e.Month).Distinct().OrderDescending().ToArray();
        var selected = new HashSet<string>();
        var choices = new List<(Button button, string[] keys, string title)>();
        var summary = Note("");
        var delete = ActionButton("清理所选", Confirm);
        void Refresh()
        {
            foreach (var (button, keys, title) in choices)
            {
                bool on = keys.All(selected.Contains);
                button.Background = on ? SettingsRows.Selection : SettingsRows.Field;
                button.Foreground = on ? SettingsRows.Accent : SettingsRows.Ink;
                button.Content = on ? "✓ " + title : title;
            }
            delete.IsEnabled = selected.Count > 0;
            var rows = plan.Entries.Where(e => selected.Contains(e.Month)).ToArray();
            summary.Text = selected.Count == 0 ? "选择年份或月份，可多选" :
                $"{rows.Count(x => x.Record != "")} 条记录  ·  {rows.Count(x => x.File != "")} 个文件  ·  {Size(rows.Sum(x => x.Bytes))}";
        }
        Button Choice(string title, string[] keys)
        {
            var button = ActionButton(title, () =>
            {
                if (keys.All(selected.Contains)) selected.ExceptWith(keys); else selected.UnionWith(keys);
                Refresh();
            });
            choices.Add((button, keys, title));
            button.Margin = new Thickness(0, 0, 7, 6);
            return button;
        }
        void Confirm()
        {
            var scope = selected.Count == keys.Length ? "全部月份及未归档凭证" : string.Join("、", selected.Order());
            if (MessageBox.Show(Window.GetWindow(this), $"永久删除 {scope} 的本地凭证、提交记录和回复？\n\n{summary.Text}\n\n已提交和未提交的记录都会删除，无法撤销。邮箱和平台设置会保留。", "清理报销记录", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            periods.Visibility = Visibility.Collapsed;
            var retained = Reimbursement.DeleteProofs(plan, selected);
            Update();
            status.Text = retained == 0 ? "已清理所选报销记录和凭证。" : $"记录已清理，{retained} 个文件被占用，请稍后清理未关联凭证。";
        }
        var top = new WrapPanel();
        top.Children.Add(Choice("全部", keys));
        if (keys.Contains(ProofCleanup.Loose)) top.Children.Add(Choice("未归档", [ProofCleanup.Loose]));
        periods.Children.Add(top);
        foreach (var year in keys.Where(k => k != ProofCleanup.Loose).GroupBy(k => k[..4]))
        {
            var row = new WrapPanel();
            row.Children.Add(Choice(year.Key + " 全年", year.ToArray()));
            foreach (var key in year.Reverse()) row.Children.Add(Choice(key[4..] + " 月", [key]));
            periods.Children.Add(row);
        }
        periods.Children.Add(Strip(summary, delete));
        periods.Visibility = Visibility.Visible;
        Refresh();
    }


    async void Clean(bool old)
    {
        IsEnabled = false;
        try
        {
            async Task<List<FileInfo>> Candidates() => old ? await Task.Run(IslandStorage.Duplicates) : Reimbursement.UnusedFiles();
            var files = await Candidates();
            if (files.Count == 0) { status.Text = "没有可安全清理的文件。"; return; }
            if (MessageBox.Show($"将永久清理 {files.Count} 个{(old ? "旧副本" : "未关联凭证")}，共 {Size(files.Sum(f => f.Length))}。确认继续？", "空间清理", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var names = files.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (var file in await Candidates())
            {
                if (!names.Contains(file.FullName)) continue;
                if (!old) ProofStorage.Verify(file.FullName);
                file.Delete(); count++;
            }
            Update(); status.Text = $"已清理 {count} 个文件。";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { IsEnabled = true; }
    }
}
