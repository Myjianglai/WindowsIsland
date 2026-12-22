using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static Island.App.UI.SettingsRows;

namespace Island.App.UI;

internal sealed partial class PluginSettingsPage
{
    private void CityEditor(StackPanel panel, PluginItem item)
    {
        var cities = item.Cities;
        var presets = WeatherCity.Presets(item.Info).ToArray();
        panel.Children.Add(SettingsCards.Note("首个城市用于收起条和天气预报。点击星标切换主城市，移除所有城市后暂停刷新。"));
        var input = new TextBox { MaxLength = 80, Height = 34, Padding = new Thickness(8, 4, 8, 4) };
        AutomationProperties.SetName(input, "搜索城市");
        var hint = Text("输入城市名，如杭州或 Tokyo", Muted, 12, 9);
        hint.IsHitTestVisible = false;
        var field = new Grid { Children = { input, hint } };
        var results = new StackPanel();
        var status = SettingsCards.Note("");
        status.Visibility = Visibility.Collapsed;
        void Notify(string message)
        {
            status.Text = message;
            status.Visibility = message == "" ? Visibility.Collapsed : Visibility.Visible;
        }
        void Save(WeatherCity[] next) => Run(() => Catalog.Configure(item, item.State with { Cities = next }));
        Border CityRow(WeatherCity city, bool candidate)
        {
            var row = new DockPanel();
            bool primary = cities.FirstOrDefault() == city;
            void Button(string label, string description, Action click, bool enabled = true)
            {
                var b = ActionButton(label, click, true);
                b.IsEnabled = enabled;
                b.ToolTip = description;
                AutomationProperties.SetName(b, description);
                b.Foreground = primary ? Accent : Ink;
                b.Padding = new Thickness(9, 4, 9, 4);
                b.VerticalAlignment = VerticalAlignment.Center;
                SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            if (candidate)
            {
                bool saved = cities.Any(city.Near);
                Button(saved ? "已添加" : "＋ 添加", $"添加 {city.Name}", () => Save([.. cities, city]), !saved);
            }
            else
            {
                var rest = cities.Where(c => c != city).ToArray();
                Button("×", $"移除 {city.Name}", () => Save(rest));
                Button(primary ? "★" : "☆", primary ? "当前主城市" : $"将 {city.Name} 设为主城市",
                    () => Save([city, .. rest]), !primary);
                if (primary)
                {
                    var badge = Badge("主城市");
                    badge.VerticalAlignment = VerticalAlignment.Center;
                    SetDock(badge, Dock.Right);
                    row.Children.Add(badge);
                }
            }
            var coords = $"{city.Latitude:F3}, {city.Longitude:F3}";
            var detail = city.Region == "" ? coords : city.Region;
            row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center,
                Children = { Text(city.Name, Ink, 14, bold:true), Text(detail) } });
            var card = Box(row, 9);
            card.ToolTip = $"{city.Name} · {detail}\n{coords}";
            card.Padding = new Thickness(12, 7, 5, 7);
            card.Background = candidate ? Selection : Field;
            card.Margin = new Thickness(0, 0, 0, 5);
            return card;
        }
        CancellationTokenSource? pending = null;
        async Task Lookup(bool locate)
        {
            pending?.Cancel();
            results.Children.Clear();
            var name = input.Text.Trim();
            if (!locate && name == "")
            {
                Notify("常用城市");
                foreach (var city in presets) results.Children.Add(CityRow(city, true));
                return;
            }
            using var request = new CancellationTokenSource();
            pending = request;
            Notify(locate ? "正在定位…" : "正在搜索…");
            var matches = locate ? [] : WeatherLookup.Local(name).ToList();
            foreach (var city in matches) results.Children.Add(CityRow(city, true));
            if (matches.Count > 0) Notify("本地匹配，正在补充在线结果…");
            try
            {
                var found = await WeatherLookup.Find(locate ? null : name, request.Token);
                if (request.IsCancellationRequested) return;
                foreach (var city in found.Where(c => !matches.Any(c.Near))) results.Children.Add(CityRow(city, true));
                Notify(results.Children.Count > 0 ? locate ? "IP 定位仅供参考，请确认后添加" : "请选择城市，注意区分同名地区"
                    : locate ? "未能定位，请手动搜索城市。" : "没有找到城市，请尝试拼音或英文名。");
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (HttpRequestException)
            {
                if (!request.IsCancellationRequested)
                    Notify(matches.Count > 0 ? "已显示本地匹配，在线服务暂不可用。" : locate ? "定位服务不可用，请手动搜索。" : "在线搜索失败，清空输入后点击搜索可查看常用城市。");
            }
            finally { if (pending == request) pending = null; }
        }
        var search = ActionButton("搜索", () => _ = Lookup(false));
        var locate = ActionButton("◎ 定位", () => _ = Lookup(true));
        foreach (var button in new[] { locate, search })
        {
            SetDock(button, Dock.Right);
            button.Margin = new Thickness(7, 0, 0, 0);
        }
        input.TextChanged += (_, _) =>
        {
            pending?.Cancel();
            results.Children.Clear();
            Notify("");
            hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Lookup(false); } };
        input.Unloaded += (_, _) => pending?.Cancel();
        var label = Text("添加城市", Ink, 14);
        label.Margin = new Thickness(0, 0, 12, 0);
        var bar = new DockPanel { Margin = new Thickness(0, 9, 0, 7), Children = { locate, search, label, field } };
        bar.SizeChanged += (_, e) => label.Visibility = e.NewSize.Width < 440 ? Visibility.Collapsed : Visibility.Visible;
        panel.Children.Add(bar);
        var note = SettingsCards.Note("本地地名来自 GeoNames（CC BY 4.0），在线搜索使用 Open-Meteo 和 Photon。点击定位后，ipwho.is 或 get.geojs.io 会根据公网 IP 估算城市。");
        note.Margin = new Thickness(0, 0, 0, 9);
        panel.Children.Add(note);
        panel.Children.Add(status);
        panel.Children.Add(results);
        foreach (var city in cities) panel.Children.Add(CityRow(city, false));
    }
}
