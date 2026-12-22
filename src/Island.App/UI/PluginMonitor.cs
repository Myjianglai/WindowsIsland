using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Queue<(DateTime Time, double Mb)> _history = new();
    private DateTime _last;
    private TimeSpan _cpu;

    private void SampleMemory()
    {
        if (_section != 4) return;
        _cards.Children.Clear();
        using var host = Process.GetCurrentProcess();
        var now = DateTime.UtcNow;
        double main = host.WorkingSet64 / 1048576d;
        var cpu = host.TotalProcessorTime;
        double seconds = (now - _last).TotalSeconds;
        var usage = _last == default || seconds <= 0 ? "采样中" :
            $"{Math.Clamp((cpu - _cpu).TotalSeconds / seconds / Environment.ProcessorCount, 0, 1):P1}";
        _cpu = cpu;
        _last = now;
        var memory = new Dictionary<PluginItem,double>();
        foreach (var item in Catalog.All)
        {
            if (item.Worker is not int id) continue;
            try
            {
                using var child = Process.GetProcessById(id);
                if (child.ProcessName == host.ProcessName) memory[item] = child.WorkingSet64 / 1048576d;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        double engine = memory.Values.Sum(), total = main + engine;
        while (_history.TryPeek(out var point) && (now - point.Time).TotalSeconds > 120) _history.Dequeue();
        _history.Enqueue((now, total));
        var top = new StackPanel();
        top.Children.Add(Text("Island 内存占用", Ink, 16, bold:true));
        top.Children.Add(Text("主程序与渲染子进程的工作集  ·  每 2 秒采样"));
        var warning = Catalog.Active.Count(i => i.Error != null);
        var status = Box(Text(warning > 0 ? $"{warning} 个插件需要处理" : "未检测到插件错误", warning > 0 ? Ink : Green, 14, bold:true), 9);
        status.Background = new SolidColorBrush(Color.FromArgb(22, 84, 211, 158));
        status.Margin = new Thickness(0,12,0,14);
        status.Padding = new Thickness(12);
        top.Children.Add(status);
        var gauge = new Grid { Width = 148, Height = 148, Margin = new Thickness(0,0,15,0) };
        var ring = new Ellipse { Stroke = Accent, StrokeThickness = 7 };
        gauge.Children.Add(ring);
        if (engine > 0)
        {
            double length = Math.PI * 141 / 7;
            gauge.Children.Add(new Ellipse { Stroke = Green, StrokeThickness = 7, StrokeDashArray = new DoubleCollection { length * engine / total, length } });
        }
        var number = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { Text("总内存"), Text($"{total:F1} MB", Ink, 19, bold:true), Text("主程序 CPU " + usage, size:11) } };
        foreach (FrameworkElement label in number.Children) label.HorizontalAlignment = HorizontalAlignment.Center;
        gauge.Children.Add(number);
        var graph = new Grid { Height = 88, ClipToBounds = true, Margin = new Thickness(6) };
        for (int i=1; i<5; i++) graph.Children.Add(new Border { Height=1, Background=Rule,
            VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(0,i*17,0,0) });
        var samples = _history.ToArray();
        var curve = new Polyline { Stroke = Green, StrokeThickness = 2 };
        var marker = new Ellipse { Fill=Green, Width=7, Height=7, HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Top };
        graph.Children.Add(curve);
        graph.Children.Add(marker);
        graph.SizeChanged += (_, _) =>
        {
            double max = samples.Max(s => s.Mb) * 1.25;
            curve.Points = new PointCollection(samples.Select(s => new Point(
                4 + Math.Max(0,graph.ActualWidth-8) * (1 - (now-s.Time).TotalSeconds / 120), 84 - 80 * s.Mb / max)));
            var last = curve.Points[^1];
            marker.Margin = new Thickness(last.X - 3, last.Y - 3, 0, 0);
        };
        var chart = Box(new StackPanel { Margin = new Thickness(12), Children = { Text("最近 2 分钟", Ink, bold:true), graph } });
        chart.Background = Field;
        Border MemoryCard(string name, double value, Brush color, string caption)
        {
            var split = new Grid { Height = 4, Background = Track, Margin = new Thickness(0,8,0,8) };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(total - value, GridUnitType.Star) });
            split.Children.Add(new Border { Background = color, CornerRadius = new CornerRadius(2) });
            var tile = Box(new StackPanel { Children = { Text(name, Muted, 13, bold:true),
                Text($"{value:F1} MB", Ink, 19, bold:true), split, Text(caption, size:12) } }, 9);
            tile.Background = Field;
            tile.Padding = new Thickness(12);
            return tile;
        }
        var stats = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0,8,0,0),
            Children = { MemoryCard("主程序", main, Accent, "CPU  " + usage),
                MemoryCard("插件引擎", engine, Green, memory.Count == 0 ? "按需启动" : $"{memory.Count} 个渲染进程") } };
        ((Border)stats.Children[0]).Margin = new Thickness(0,0,6,0);
        stats.SizeChanged += (_, e) => stats.Columns = e.NewSize.Width < 300 ? 1 : 2;
        top.Children.Add(new DockPanel { Children = { gauge, new StackPanel { Children = { chart, stats } } } });
        _cards.Children.Add(SettingsCards.Card(top));
        var modules = new StackPanel();
        modules.Children.Add(Text($"已安装插件  ·  {Catalog.All.Count()}", Ink, 15, bold:true));
        modules.Children.Add(SettingsCards.Note("脚本按需启动，执行完立即退出。短任务可能在两次采样之间完成。"));
        foreach (var item in Catalog.All)
        {
            var state = !item.State.Enabled ? "已停用" : item.Error != null ? "需处理" : item.Request == null ? "待机" : "刷新中";
            var size = memory.TryGetValue(item, out var mb) ? $"{mb:F1} MB" : "无常驻进程";
            modules.Children.Add(Row(item.Info.Name, ActionButton($"{state}    {size}    错误 {item.Errors} 次  ›", () => Detail(item, 2), true), true));
        }
        _cards.Children.Add(SettingsCards.Card(modules));
    }
}
