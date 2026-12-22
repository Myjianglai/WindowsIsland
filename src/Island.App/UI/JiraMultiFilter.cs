using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Island.App.Providers;

namespace Island.App.UI;

internal sealed class JiraMultiFilter : StackPanel
{
    private readonly List<JiraOption> _selected = [];
    private readonly JiraChoiceBox _picker = new();
    private readonly WrapPanel _chips = new();
    private readonly ScrollViewer _selectedScroll;
    private readonly TextBlock _notice = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    public event Action? SelectionChanged;
    public event Action<string>? QueryChanged;
    public string[] Values => _selected.Select(item => item.Id).ToArray();
    public string? SelectedLabel => _selected.FirstOrDefault()?.Label;
    public bool HasPendingInput => _picker.SelectedItem is null && !string.IsNullOrWhiteSpace(_picker.Text);

    public IReadOnlyList<JiraOption> Selected => _selected;
    public ScrollViewer Selections => _selectedScroll;
    private Action? _refreshSummary;
    public void ShowUserLabel(JiraOption user)
    {
        if (_selected.Count != 1 || !string.Equals(_selected[0].Id, user.Id, StringComparison.OrdinalIgnoreCase)) return;
        if (_buttons.TryGetValue(_selected[0], out var chip))
            chip.Content = user.Label + "  ×";
        _displayUser = user;
        _refreshSummary?.Invoke();
    }
    private JiraOption? _displayUser;

    public JiraMultiFilter(string label, string hint, bool single = false, bool summary = false)
    {
        Margin = new Thickness(0, 0, 8, 9);
        var caption = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        Children.Add(caption);
        _picker.ToolTip = hint;
        _picker.Tag = hint;
        _picker.ItemsSource = Array.Empty<JiraOption>();
        _picker.SetResourceReference(StyleProperty, "JiraFormChoice");
        AutomationProperties.SetName(_picker, single ? label : label + "多选");
        _picker.MinHeight = 34;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _picker.IsDropDownOpen)
            {
                _pendingEnter = null;
                _picker.ResetInput();
                _picker.IsDropDownOpen = false;
                _refreshSummary?.Invoke();
                e.Handled = true;
                return;
            }
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None ||
                (!_picker.IsKeyboardFocusWithin && !_picker.IsDropDownOpen)) return;
            if (!e.IsRepeat) ConfirmInput();
            e.Handled = true;
        };
        _picker.LostKeyboardFocus += (_, _) =>
        {
            if (!_picker.IsKeyboardFocusWithin) _pendingEnter = null;
        };
        if (summary)
        {
            caption.FontWeight = FontWeights.Normal;
            caption.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
            caption.Margin = new Thickness(0,0,0,4);
            _picker.MinHeight = 36;
            var initials = new TextBlock { Foreground = System.Windows.Media.Brushes.White, FontSize = 10,
                FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var avatar = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(7),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(230,153,61)),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(9,0,0,0), IsHitTestVisible = false, Child = initials };
            Children.Add(new Grid { Children = { _picker, avatar } });
            void Refresh()
            {
                var show = single && _selected.Count > 0 && string.IsNullOrEmpty(_picker.Text);
                avatar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                _picker.Padding = new Thickness(show ? 38 : 10,4,27,4);
                if (show)
                {
                    var user = _displayUser != null && _displayUser.Id.Equals(_selected[0].Id, StringComparison.OrdinalIgnoreCase)
                        ? _displayUser : _selected[0];
                    initials.Text = user.Initials();
                    _picker.Tag = user.Label.Replace($" ({user.Id})", $" / {user.Id}");
                }
                else _picker.Tag = single || _selected.Count == 0 ? hint :
                    _selected.Count == 1 ? SelectedLabel : $"已选 {_selected.Count} 项";
                _picker.ToolTip = _selected.Count == 0 ? hint : string.Join("、", _selected.Select(x=>x.Label));
            }
            _refreshSummary = Refresh;
            SelectionChanged += Refresh;
            _picker.QueryChanged += _ => Refresh();
            Refresh();
        }
        else Children.Add(_picker);
        _selectedScroll = new ScrollViewer
        {
            Content = _chips,
            MaxHeight = 58,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed
        };
        if (!summary) Children.Add(_selectedScroll);
        _notice.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        Children.Add(_notice);
        _picker.QueryChanged += text =>
        {
            _pendingEnter = null;
            Notice("");
            QueryChanged?.Invoke(text);
        };
        bool committing = false;
        void CommitSelection()
        {
            if (committing || _picker.IsFiltering || _picker.SelectedItem is not JiraOption option) return;
            committing = true;
            _pendingEnter = null;
            Notice("");
            if (single)
                foreach (var previous in _selected.ToArray()) Remove(previous);
            Add(option);
            _picker.Dispatcher.BeginInvoke(() =>
            {
                _picker.ResetInput();
                committing = false;
                _refreshSummary?.Invoke();
            });
        }
        _picker.SelectionChanged += (_, _) =>
        {
            // Editable WPF combos move SelectedItem on every arrow key.
            if (!_picker.IsDropDownOpen) CommitSelection();
            else _picker.Dispatcher.BeginInvoke(() =>
            {
                if (!_picker.IsDropDownOpen) CommitSelection();
            });
        };
        _picker.DropDownClosed += (_, _) => CommitSelection();
    }

    private string? _pendingEnter;

    public void Options(IEnumerable<JiraOption> options)
    {
        _picker.ItemsSource = options.ToArray();
        if (_pendingEnter != null && _pendingEnter == _picker.Text.Trim() && _picker.IsKeyboardFocusWithin)
            ConfirmInput();
    }

    private void ConfirmInput()
    {
        string query = _picker.Text.Trim();
        if (!_picker.IsDropDownOpen && query.Length == 0) return;
        if (_picker.IsDropDownOpen && _picker.SelectedItem is JiraOption)
        {
            _picker.IsDropDownOpen = false;
            return;
        }
        var options = _picker.Items.Cast<JiraOption>().Where(o =>
            o.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            o.Id.Equals(query, StringComparison.OrdinalIgnoreCase));
        var match = options.FirstOrDefault(o => o.Id.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            o.Label.Equals(query, StringComparison.OrdinalIgnoreCase));
        if (_picker.IsDropDownOpen && Mouse.DirectlyOver is DependencyObject hovered &&
            ItemsControl.ContainerFromElement(_picker, hovered) is ComboBoxItem { IsHighlighted: true, Content: JiraOption item })
            match = item;
        match ??= options.FirstOrDefault();
        if (match == null)
        {
            _pendingEnter = query;
            Notice("暂无匹配选项，请检查关键词或等待加载。");
            return;
        }
        _picker.SelectedItem = match;
        _picker.IsDropDownOpen = false;
    }

    public void Notice(string message)
    {
        _notice.Text = message;
        _notice.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private readonly Dictionary<JiraOption, Button> _buttons = [];

    private void Remove(JiraOption option)
    {
        _selected.Remove(option);
        if (_buttons.Remove(option, out var chip)) _chips.Children.Remove(chip);
        _selectedScroll.Visibility = _selected.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Add(JiraOption option)
    {
        if (_selected.Any(item => string.Equals(item.Id, option.Id, StringComparison.OrdinalIgnoreCase))) return;
        _selected.Add(option);
        var chip = new Button
        {
            Content = new TextBlock { Text = option.Label + "  ×", TextWrapping = TextWrapping.Wrap },
            ToolTip = "移除 " + option.Label,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 4, 4, 0)
        };
        AutomationProperties.SetName(chip, "移除 " + option.Label);
        chip.Click += (_, _) =>
        {
            Remove(option);
            SelectionChanged?.Invoke();
        };
        _buttons.Add(option, chip);
        _chips.Children.Add(chip);
        _selectedScroll.Visibility = Visibility.Visible;
        SelectionChanged?.Invoke();
    }

    public void Clear()
    {
        _pendingEnter = null;
        Notice("");
        _picker.ResetInput();
        if (_selected.Count == 0) return;
        foreach (var option in _selected.ToArray()) Remove(option);
        _selectedScroll.Visibility = Visibility.Collapsed;
        SelectionChanged?.Invoke();
    }
}
