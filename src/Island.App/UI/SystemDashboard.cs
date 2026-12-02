using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed class SystemDashboard : Grid
{
    private readonly TextBlock _cpu = ExpandedTabs.Label("—", 27);
    private readonly UniformGrid _cores = new() { Rows = 1, Height = 54, Margin = new Thickness(0, 7, 0, 10) };
    private readonly TextBlock _memory = ExpandedTabs.Label("—", 14);
    private readonly ProgressBar _memoryBar = new() { Height = 5, Minimum = 0, Maximum = 100, Margin = new Thickness(7, 0, 0, 0) };
    private readonly TextBlock _download = ExpandedTabs.Label("↓ —", 13);
    private readonly TextBlock _upload = ExpandedTabs.Label("↑ —", 13);
    private readonly TextBlock _battery = ExpandedTabs.Label("", 13, IslandTheme.Muted);
    private readonly TextBlock _empty = ExpandedTabs.Label("在「设置 → 数据源」启用系统监控", 12, IslandTheme.Muted);
    private readonly StackPanel _ranking = new();
    private readonly Button _cpuSort = ExpandedTabs.MakeButton("CPU");
    private readonly Button _memorySort = ExpandedTabs.MakeButton("内存");
    private readonly Brush _blue = new SolidColorBrush(Color.FromRgb(62, 145, 249));
    private readonly Brush _cyan = new SolidColorBrush(Color.FromRgb(67, 201, 200));
    private SystemMetrics? _latest;
    private bool _byMemory;

    public SystemDashboard()
    {
        Margin = new Thickness(5, 6, 3, 0);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });

        var left = new StackPanel { Margin = new Thickness(12, 8, 12, 12) };
        left.Children.Add(Heading("系统资源"));
        var readings = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var cpuHeading = new StackPanel { Orientation = Orientation.Horizontal };
        cpuHeading.Children.Add(Badge("C", _blue));
        _cpu.FontWeight = FontWeights.SemiBold;
        _cpu.Margin = new Thickness(8, 0, 6, 0);
        cpuHeading.Children.Add(_cpu);
        var cpuName = ExpandedTabs.Label("CPU", 13, IslandTheme.Muted);
        cpuName.VerticalAlignment = VerticalAlignment.Center;
        cpuHeading.Children.Add(cpuName);
        left.Children.Add(cpuHeading);
        left.Children.Add(_cores);

        var memoryLine = new DockPanel();
        memoryLine.Children.Add(Badge("M", _cyan));
        _memory.Margin = new Thickness(7, 0, 0, 0);
        _memory.VerticalAlignment = VerticalAlignment.Center;
        memoryLine.Children.Add(_memory);
        _memoryBar.VerticalAlignment = VerticalAlignment.Center;
        _memoryBar.Foreground = _cyan;
        _memoryBar.SetResourceReference(ProgressBar.BackgroundProperty, IslandTheme.Edge);
        _memoryBar.SetResourceReference(StyleProperty, "QuotaProgress");
        memoryLine.Children.Add(_memoryBar);
        left.Children.Add(memoryLine);

        var network = new UniformGrid { Columns = 2, Margin = new Thickness(0, 13, 0, 0), Children = { _download, _upload } };
        left.Children.Add(network);
        _battery.Margin = new Thickness(0, 10, 0, 0);
        left.Children.Add(_battery);
        left.Children.Add(_empty);

        var sort = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 0, 7), Children = { _cpuSort, _memorySort } };
        _cpuSort.Click += (_, _) => SortByMemory(false);
        _memorySort.Click += (_, _) => SortByMemory(true);
        var scroll = new ScrollViewer { Content = _ranking,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        System.Windows.Automation.AutomationProperties.SetName(scroll, "系统进程列表");
        var processHeader = new DockPanel();
        DockPanel.SetDock(sort, Dock.Right);
        processHeader.Children.Add(sort);
        processHeader.Children.Add(Heading("进程排行"));
        DockPanel.SetDock(processHeader, Dock.Top);
        var right = new DockPanel { Margin = new Thickness(12, 8, 12, 0), Children = { processHeader, scroll } };
        Children.Add(readings);
        Children.Add(right);
        SizeChanged += (_, e) =>
        {
            bool stacked = e.NewSize.Width < 590;
            ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(42, GridUnitType.Star);
            RowDefinitions[0].Height = stacked
                ? new GridLength(Math.Clamp(e.NewSize.Height * .55, 0, 200))
                : new GridLength(1, GridUnitType.Star);
            RowDefinitions[1].Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            SetColumn(right, stacked ? 0 : 1);
            SetRow(right, stacked ? 1 : 0);
            readings.Margin = stacked ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 4, 0);
            network.Columns = e.NewSize.Width < 440 ? 1 : 2;
            _cores.Height = Math.Clamp(e.NewSize.Height * (stacked ? .14 : .22), 28, 76);
            UpdateCoreBars(_latest?.Cores ?? []);
        };
        SortByMemory(false);
    }

    private static TextBlock Heading(string title)
    {
        var heading = ExpandedTabs.Label(title, 16);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 0, 9);
        heading.VerticalAlignment = VerticalAlignment.Center;
        return heading;
    }

    private static Border Badge(string text, Brush brush, double size = 22)
    {
        var letter = ExpandedTabs.Label(text, 11);
        letter.Foreground = brush;
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        letter.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Child = letter, Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            BorderThickness = new Thickness(1), BorderBrush = brush, VerticalAlignment = VerticalAlignment.Center };
    }

    public void Update(SystemMetrics? metrics)
    {
        _latest = metrics;
        _empty.Visibility = metrics is null ? Visibility.Visible : Visibility.Collapsed;
        _cpu.Text = metrics?.Cpu is { } cpu ? $"{cpu:0}%" : "—";
        var cores = metrics?.Cores ?? [];
        if (_cores.Children.Count != cores.Count)
        {
            _cores.Children.Clear();
            for (int index = 0; index < cores.Count; index++)
            {
                var fill = new Border { Background = _blue, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom };
                var track = new Border { Child = fill, Margin = new Thickness(0, 0, 3, 0), CornerRadius = new CornerRadius(3) };
                track.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
                _cores.Children.Add(track);
            }
        }
        UpdateCoreBars(cores);
        _memory.Text = metrics?.MemoryUsedBytes is { } used && metrics.MemoryTotalBytes is { } total
            ? $"{Bytes(used)} / {Bytes(total)}" : "内存 —";
        _memoryBar.Value = metrics?.Memory ?? 0;
        _download.Text = $"↓ {Rate(metrics?.Download)} · 本次 {Bytes(metrics?.DownloadTotal)}";
        _upload.Text = $"↑ {Rate(metrics?.Upload)} · 本次 {Bytes(metrics?.UploadTotal)}";
        _battery.Text = metrics?.BatteryPercent is { } percent ? $"电脑电量 {percent}%{(metrics.Charging ? " · 充电中" : "")}" : "";
        RefreshRanking();
    }

    private void UpdateCoreBars(System.Collections.Generic.IReadOnlyList<double> cores)
    {
        for (int index = 0; index < cores.Count; index++)
        {
            var track = (Border)_cores.Children[index];
            ((Border)track.Child).Height = Math.Clamp(_cores.Height * cores[index] / 100, 2, _cores.Height);
            track.ToolTip = $"逻辑处理器 {index + 1} · {cores[index]:0.#}%";
        }
    }

    private void SortByMemory(bool byMemory)
    {
        _byMemory = byMemory;
        _cpuSort.SetResourceReference(Control.BackgroundProperty, byMemory ? IslandTheme.Surface : IslandTheme.Tile);
        _memorySort.SetResourceReference(Control.BackgroundProperty, byMemory ? IslandTheme.Tile : IslandTheme.Surface);
        RefreshRanking();
    }

    private void RefreshRanking()
    {
        _ranking.Children.Clear();
        var entries = _latest?.Processes ?? [];
        var ranked = _byMemory ? entries.OrderByDescending(p => p.MemoryBytes)
            : entries.Where(p => p.Cpu.HasValue).OrderByDescending(p => p.Cpu);
        foreach (var process in ranked.Take(24))
        {
            var score = ExpandedTabs.Label(_byMemory ? Bytes(process.MemoryBytes) : $"{process.Cpu:0.#}%", 13);
            DockPanel.SetDock(score, Dock.Right);
            score.VerticalAlignment = VerticalAlignment.Center;
            score.Margin = new Thickness(8, 0, 2, 0);
            var name = ExpandedTabs.Label(process.Name, 13);
            name.Margin = new Thickness(7, 0, 0, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            var badge = Badge(string.IsNullOrWhiteSpace(process.Name) ? "?" : process.Name[..1].ToUpperInvariant(), _blue, 21);
            DockPanel.SetDock(badge, Dock.Left);
            _ranking.Children.Add(new DockPanel { Height = 30, ToolTip = process.Name, Children = { score, badge, name } });
        }
        if (_ranking.Children.Count == 0)
            _ranking.Children.Add(ExpandedTabs.Label("暂无进程读数", 12, IslandTheme.Muted));
    }

    private static string Rate(double? bytes) => bytes is null ? "—" : Bytes(bytes) + "/s";
    private static string Bytes(double? amount) => amount switch
    {
        >= 1073741824 => $"{amount / 1073741824:0.#} GB",
        >= 1048576 => $"{amount / 1048576:0.#} MB",
        >= 1024 => $"{amount / 1024:0.#} KB",
        { } bytes => $"{bytes:0} B", _ => "—"
    };
}
