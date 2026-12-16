using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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

    public JiraMultiFilter(string label, string hint)
    {
        Margin = new Thickness(0, 0, 8, 9);
        var caption = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) };
        caption.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Ink);
        Children.Add(caption);
        _picker.ToolTip = hint;
        _picker.Tag = hint;
        _picker.ItemsSource = Array.Empty<JiraOption>();
        _picker.SetResourceReference(StyleProperty, "JiraFormChoice");
        AutomationProperties.SetName(_picker, label + "多选");
        _picker.MinHeight = 34;
        Children.Add(_picker);
        _selectedScroll = new ScrollViewer
        {
            Content = _chips,
            MaxHeight = 58,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed
        };
        Children.Add(_selectedScroll);
        _notice.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        Children.Add(_notice);
        _picker.QueryChanged += text => QueryChanged?.Invoke(text);
        _picker.SelectionChanged += (_, _) =>
        {
            if (_picker.IsFiltering || _picker.SelectedItem is not JiraOption option) return;
            Add(option);
            _picker.Dispatcher.BeginInvoke(_picker.ResetInput);
        };
    }

    public void Options(IEnumerable<JiraOption> options) => _picker.ItemsSource = options.ToArray();

    public void Notice(string message)
    {
        _notice.Text = message;
        _notice.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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
            _selected.Remove(option);
            _chips.Children.Remove(chip);
            _selectedScroll.Visibility = _selected.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            SelectionChanged?.Invoke();
        };
        _chips.Children.Add(chip);
        _selectedScroll.Visibility = Visibility.Visible;
        SelectionChanged?.Invoke();
    }

    public void Clear()
    {
        _picker.ResetInput();
        if (_selected.Count == 0) return;
        _selected.Clear();
        _chips.Children.Clear();
        _selectedScroll.Visibility = Visibility.Collapsed;
        SelectionChanged?.Invoke();
    }
}
