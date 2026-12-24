using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed partial class JiraTasksView
{
    private static void ConfirmOnEnter(Control field, Action confirm)
    {
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Handled || e.Key != Key.Enter || e.IsRepeat || Keyboard.Modifiers != ModifierKeys.None) return;
            // Keep WPF's built-in selection handling while the dropdown or calendar is open.
            if (field is ComboBox { IsDropDownOpen: true } or DatePicker { IsDropDownOpen: true }) return;
            e.Handled = true;
            if (field is DatePicker date && date.Template?.FindName("PART_TextBox", date) is DatePickerTextBox editor)
            {
                var text = editor.Text.Trim();
                if (text.Length == 0) date.SelectedDate = null;
                else if (DateTime.TryParse(text, date.Language.GetSpecificCulture(), System.Globalization.DateTimeStyles.None, out var parsed)
                    && !(parsed.Date < date.DisplayDateStart || parsed.Date > date.DisplayDateEnd))
                    date.SelectedDate = parsed.Date;
                else
                {
                    editor.SelectAll();
                    MessageBox.Show("请填写有效的日期并检查日期范围。", "日期无效");
                    return;
                }
            }
            confirm();
        };
    }

    private static Popup ReleasePopup(FrameworkElement target, UIElement content, double width)
    {
        var frame = Card(content, 5);
        frame.Width = width;
        frame.SetResourceReference(Border.BackgroundProperty, "ReleaseFlyout");
        frame.SetResourceReference(Border.BorderBrushProperty, "ReleaseOutline");
        var popup = new Popup
        {
            Child = frame, PlacementTarget = target, Placement = PlacementMode.Bottom, VerticalOffset = 5,
            StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade
        };
        target.Unloaded += (_, _) => popup.IsOpen = false;
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            popup.IsOpen = false;
            target.Focus();
            e.Handled = true;
        };
        return popup;
    }

    private static string[] ReleasePeople(string value) =>
        value.Split(['\n', ';', '；', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private sealed class ReleasePeoplePicker
    {
        private readonly TextBox _field;
        private readonly WrapPanel _chips = new();
        private readonly List<string> _selected = [];
        private readonly Action _changed;
        public string Value => string.Join("\n", _selected.Concat(ReleasePeople(_field.Text)).Distinct(StringComparer.OrdinalIgnoreCase));

        public ReleasePeoplePicker(TextBox field, string fieldId, bool multiple, Action changed)
        {
            _field = field;
            _changed = changed;
            if (multiple)
            {
                field.Tag = "搜索并添加多人";
                field.ToolTip = "输入姓名或账号，选择后可继续添加。点击已选人员可移除。";
                ((StackPanel)field.Parent).Children.Add(new ScrollViewer { Content = _chips, MaxHeight = 84,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            }
            BindReleaseUser(field, fieldId, label =>
            {
                if (multiple)
                {
                    Add(label);
                    field.Clear();
                }
                else field.Text = label;
            });
        }

        private void Add(string label)
        {
            if (_selected.Contains(label, StringComparer.OrdinalIgnoreCase)) return;
            _selected.Add(label);
            var chip = Button(label + "  ×");
            chip.Margin = new Thickness(0, 4, 4, 0);
            chip.Padding = new Thickness(7, 2, 7, 2);
            chip.Height = 26;
            chip.FontSize = 11;
            chip.ToolTip = "移除 " + label;
            chip.Click += (_, _) =>
            {
                _selected.Remove(label);
                _chips.Children.Remove(chip);
                _changed();
            };
            _chips.Children.Add(chip);
        }

        public void Restore(string value)
        {
            if (_chips.Parent == null) { _field.Text = value; return; }
            _chips.Children.Clear();
            _selected.Clear();
            _field.Clear();
            foreach (var label in ReleasePeople(value)) Add(label);
        }
    }

    private static void BindReleaseUser(TextBox field, string fieldId, Action<string> select)
    {
        var panel = new StackPanel();
        var popup = ReleasePopup(field, Scroll(panel), 248);
        popup.Child.SetValue(MaxHeightProperty, 245d);
        CancellationTokenSource? pending = null;
        bool selecting = false;
        field.Unloaded += (_, _) => pending?.Cancel();
        field.PreviewKeyDown += (_, e) =>
        {
            if (!popup.IsOpen) return;
            if (e.Key == Key.Enter && panel.Children.Count > 0 && panel.Children[0] is Button match)
            {
                e.Handled = true;
                match.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return;
            }
            if (e.Key == Key.Down && panel.Children.Count > 0 && panel.Children[0] is Button first)
            {
                first.Focus();
                e.Handled = true;
            }
            if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; }
        };
        field.TextChanged += async (_, _) =>
        {
            pending?.Cancel();
            popup.IsOpen = false;
            string query = field.Text.Trim();
            if (selecting || !field.IsKeyboardFocused || query.Length == 0) return;
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                await Task.Delay(300, request.Token);
                var options = await new JiraClient().TaskUsers(fieldId, query, request.Token);
                if (request.IsCancellationRequested || !field.IsKeyboardFocused || !field.IsVisible) return;
                panel.Children.Clear();
                foreach (var user in options.Where(o => o.Id.Length > 0).DistinctBy(o => o.Id).Take(30))
                {
                    var button = Command(user.Label, () =>
                    {
                        selecting = true;
                        select(user.Label);
                        selecting = false;
                        field.Focus();
                        field.CaretIndex = field.Text.Length;
                    });
                    button.SetResourceReference(StyleProperty, "ReleaseMenuRow");
                    button.Content = ReleaseText(user.Label);
                    panel.Children.Add(button);
                }
                if (panel.Children.Count == 0) panel.Children.Add(DashboardText("未找到 Jira 用户，可继续输入", 11));
                popup.IsOpen = true;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!request.IsCancellationRequested && field.IsVisible && field.IsKeyboardFocused)
                {
                    panel.Children.Clear();
                    panel.Children.Add(DashboardText("读取 Jira 用户失败，可手动输入账号", 11));
                    field.ToolTip = ex.Message;
                    popup.IsOpen = true;
                }
            }
            finally { if (pending == request) pending = null; }
        };
    }

    private static void BindReleaseVersions(ComboBox versions, Func<IEnumerable<string>> projects,
        Func<IEnumerable<string>> fallback)
    {
        CancellationTokenSource? pending = null;
        versions.Unloaded += (_, _) => pending?.Cancel();
        versions.DropDownOpened += async (_, _) =>
        {
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            var names = new HashSet<string>(fallback());
            int failed = 0;
            try
            {
                var client = new JiraClient();
                foreach (var key in projects().Distinct().ToArray())
                {
                    try
                    {
                        var items = await client.ReleaseVersions(key, request.Token);
                        names.UnionWith(items.Select(v => v.Name));
                    }
                    catch (Exception) when (!request.IsCancellationRequested) { failed++; }
                    request.Token.ThrowIfCancellationRequested();
                }
                if (!versions.IsDropDownOpen) return;
                var selected = versions.SelectedIndex > 0 ? versions.SelectedItem as string : null;
                if (selected != null) names.Add(selected);
                versions.ItemsSource = names.Order().Prepend("全部版本").ToArray();
                versions.SelectedItem = selected ?? "全部版本";
                versions.ToolTip = failed > 0 ? "部分项目读取失败，已保留已知版本" : "选择 Jira 解决版本";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) { versions.ToolTip = ex.Message; }
            finally { if (pending == request) pending = null; }
        };
    }
}
