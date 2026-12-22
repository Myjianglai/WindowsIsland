using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Island.App.UI;

internal sealed class JiraLoadingPanel : Grid
{
    private readonly Border _content = new();
    private readonly Border _mask = new()
    {
        Visibility = Visibility.Collapsed, Cursor = Cursors.Wait,
        Background = new SolidColorBrush(Color.FromArgb(96, 0, 0, 0))
    };
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold,
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detail = new() { FontSize = 13, Margin = new Thickness(0, 6, 0, 16),
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly List<Operation> _active = [];

    public JiraLoadingPanel(bool settings = false)
    {
        var progress = new ProgressBar { IsIndeterminate = true, Height = 4, BorderThickness = new Thickness(0) };
        progress.SetResourceReference(Control.ForegroundProperty, settings ? "SettingsAccent" : IslandTheme.Accent);
        progress.SetResourceReference(Control.BackgroundProperty, settings ? "SettingsRule" : IslandTheme.Edge);
        _title.SetResourceReference(TextBlock.ForegroundProperty, settings ? "SettingsInk" : IslandTheme.Ink);
        _detail.SetResourceReference(TextBlock.ForegroundProperty, settings ? "SettingsMuted" : IslandTheme.Muted);
        var card = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Width = 264, Padding = new Thickness(22, 18, 22, 20), CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { _title, _detail, progress } }
        };
        card.SetResourceReference(Border.BackgroundProperty, settings ? "SettingsSurface" : IslandTheme.BackgroundColor);
        card.SetResourceReference(Border.BorderBrushProperty, settings ? "SettingsRule" : IslandTheme.Edge);
        _mask.Child = card;
        Children.Add(_content);
        Children.Add(_mask);
    }

    public JiraLoadingPanel Wrap(UIElement content)
    {
        _content.Child = content;
        return this;
    }

    public Operation Begin(string title, string detail)
    {
        var operation = new Operation(this, title, detail);
        _active.Add(operation);
        Refresh();
        return operation;
    }

    private void Refresh()
    {
        _content.IsEnabled = _active.Count == 0;
        _mask.Visibility = _active.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_active.Count == 0) return;
        _title.Text = _active[^1].Title;
        _detail.Text = _active[^1].Detail;
    }

    // Nested field requests may finish out of order. Only the last completion can unlock the panel.
    internal sealed class Operation(JiraLoadingPanel panel, string title, string detail) : IDisposable
    {
        public string Title { get; } = title;
        public string Detail { get; private set; } = detail;
        public void Report(string message) { Detail = message; panel.Refresh(); }
        public void Dispose() { if (panel._active.Remove(this)) panel.Refresh(); }
    }
}
