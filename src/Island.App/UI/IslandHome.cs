using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Island.App.Persistence;
using Island.App.Providers;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed record HomeHabits(DateTime Day, int Water, DateTime[] CheckIns, int FocusMinutes = 0, int WaterGoal = 8);

internal sealed class IslandHome : Viewbox
{
    internal const double BoardWidth = 930;
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
    private readonly TextBlock _date = Label(15, "#FFAB70"), _clock = Label(54);
    private readonly TextBlock _todo = Label(17), _habits = Label(13);
    public HomeCountdown Countdown { get; } = new();
    private readonly TextBlock _year = Label(34), _yearLeft = Label(13);
    private readonly TextBlock _battery = Label(26), _power = Label(13);
    private readonly TextBlock _down = Label(15, "#60DCC9"), _up = Label(15, "#BCA1FF");
    private readonly TextBlock _water = Label(25, "#63CBEE");
    private readonly TextBlock _remaining = Label(26);
    private readonly ProgressBar _batteryBar = Bar("#54CF82");
    private readonly TextBlock _yearHeading = Label(13);
    private readonly UniformGrid _yearSegments = new() { Columns = 12, Margin = new Thickness(0, 4, 0, 5) };
    private readonly Path _focusArc = new() { Stroke = Brush("#FFA24E"), StrokeThickness = 4,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Path _cpu = new() { Stroke = Brush("#60DCC9"), StrokeThickness = 5, StrokeEndLineCap = PenLineCap.Round },
        _memory = new() { Stroke = Brush("#BD92FF"), StrokeThickness = 5, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock _cpuValue = Label(15), _memoryValue = Label(15);
    private readonly Polyline _trend = new() { Stroke = Brush("#60DCC9"), StrokeThickness = 2 };
    private readonly double[] _rates = new double[12];
    private readonly TextBlock _jiraStatus = Label(11), _completed = Label(15, "#64DCA2"),
        _planned = Label(15, "#63CBEE"), _due = Label(15);
    private readonly Border _jiraTile;

    internal void ShowHours(JiraHomeHours hours)
    {
        _jiraStatus.Text = hours.Status;
        _completed.Text = hours.Completed;
        _planned.Text = hours.Planned;
        _due.Text = hours.Due;
        _jiraTile.ToolTip = (hours.Hint + "\n点击查看 Jira 任务列表").Trim();
    }

    private readonly Button _waterMinus = ExpandedTabs.MakeFlatButton("−");
    private readonly Border _waterFill = new() { Background = Brush("#408BA8"), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Button _focus = ExpandedTabs.MakeFlatButton("▶");
    private DateTime _displayDay;
    private bool _use24Hours = true;
    private TodoPreview? _currentTodo;
    private DateTimeOffset? _focusEnd;
    private TimeSpan _focusLeft = TimeSpan.FromMinutes(25);
    private HomeHabits _state = Load();

    private readonly Grid _board = new() { Height = 310 };
    private readonly Dictionary<HomeCard, Border> _tiles = new();
    private readonly Action<PluginItem> _openWeather;
    private HomeSlot[]? _layout;

    public IslandHome(Action openTodo, Action openSystem, Action openDevices, Action openJira, Action<PluginItem> openWeather)
    {
        Stretch = Stretch.Uniform;
        StretchDirection = StretchDirection.DownOnly;
        _openWeather = openWeather;
        _board.RowDefinitions.Add(new RowDefinition());
        _board.RowDefinitions.Add(new RowDefinition());

        var clock = new DockPanel();
        var note = ExpandedTabs.MakeFlatButton("");
        note.Padding = new Thickness(0);
        note.HorizontalContentAlignment = HorizontalAlignment.Left;
        _todo.SetResourceReference(TextBlock.ForegroundProperty, "IslandTask");
        _habits.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        _habits.FontWeight = FontWeights.Normal;
        note.Content = Stack(_todo, _habits);
        System.Windows.Automation.AutomationProperties.SetName(note, "打开今日待办");
        note.Click += (_, _) => openTodo();
        DockPanel.SetDock(note, Dock.Bottom);
        var claims = Reimbursement.HomeEntry();
        DockPanel.SetDock(claims, Dock.Bottom);
        clock.Children.Add(note);
        clock.Children.Add(claims);
        clock.Children.Add(Stack(_date, _clock));
        Add(HomeCard.Clock, Tile(clock));
        var weather = Tile(new Grid());
        weather.Padding = new Thickness(0);
        Add(HomeCard.Weather, weather);

        Add(HomeCard.System, Card("▦", "系统状态", new UniformGrid { Columns = 2,
            Children = { Meter("CPU", _cpuValue, _cpu), Meter("内存", _memoryValue, _memory) } }, openSystem));
        Add(HomeCard.Countdown, Tile(Countdown));
        var focusRing = new Grid { Width = 105, Height = 105, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        focusRing.Children.Add(new Viewbox { Child = new Grid { Width = 43, Height = 43, Children =
        {
            new Ellipse { Width = 42, Height = 42, Stroke = Brush("#594027"), StrokeThickness = 4 },
            _focusArc
        } } });
        var focusControls = Stack(_remaining, _focus);
        focusControls.VerticalAlignment = VerticalAlignment.Center;
        focusRing.Children.Add(focusControls);
        _remaining.HorizontalAlignment = HorizontalAlignment.Center;
        RoundButton(_focus, "#594027", "#FFA24E");
        _focus.HorizontalAlignment = HorizontalAlignment.Center;
        _focus.Click += (_, _) =>
        {
            var now = DateTimeOffset.Now;
            if (_focusEnd is { } end)
            {
                _focusLeft = end > now ? end - now : TimeSpan.Zero;
                _focusEnd = null;
            }
            else
            {
                if (_focusLeft <= TimeSpan.Zero) _focusLeft = TimeSpan.FromMinutes(25);
                _focusEnd = now + _focusLeft;
            }
            Tick(now.LocalDateTime, _use24Hours, _currentTodo);
        };
        Add(HomeCard.Focus, Tile(focusRing));
        _yearHeading.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        _yearLeft.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        Add(HomeCard.Year, Tile(Stack(_yearHeading, _year, _yearSegments, _yearLeft)));
        Add(HomeCard.Battery, Card("▰", "电池", Stack(_battery, _batteryBar, _power), openDevices));
        var graph = new Canvas { Width = 111, Height = 26, Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        graph.Children.Add(_trend);
        Add(HomeCard.Network, Card("⌁", "网速", Stack(_down, _up, graph)));
        var jira = ExpandedTabs.MakeFlatButton("");
        jira.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        jira.Cursor = System.Windows.Input.Cursors.Hand;
        jira.Click += (_, _) => openJira();
        System.Windows.Automation.AutomationProperties.SetName(jira, "查看 Jira 任务列表");
        jira.Content = Stack(StatusHeader("Jira 工时", _jiraStatus),
            StatusHeader("已完成", _completed), StatusHeader("已分配", _planned), StatusHeader("应结算", _due));
        _jiraTile = Tile(jira);
        jira.Margin = new Thickness(0);
        jira.Padding = _jiraTile.Padding;
        _jiraTile.Padding = new Thickness(0);
        Add(HomeCard.Jira, _jiraTile);
        ShowHours(JiraHomeHours.Create(null, null, JiraSettlementPeriod.At(DateTime.Now), 0, null, false));
        var water = ExpandedTabs.MakeFlatButton("＋");
        RoundButton(water, "#254452", "#78D5F3");
        RoundButton(_waterMinus, "#303238", "#EAEDF3");
        water.ToolTip = "记录一杯水";
        water.Click += (_, _) => ChangeWater(1);
        _waterMinus.ToolTip = "撤销一杯水";
        _waterMinus.Click += (_, _) => ChangeWater(-1);
        var goal = ExpandedTabs.MakeFlatButton("");
        goal.Content = _water;
        goal.ToolTip = "点击调整每日目标";
        goal.Padding = new Thickness(1);
        _water.FontSize = 13;
        _water.TextDecorations = TextDecorations.Underline;
        var goalMenu = new ContextMenu { Placement = PlacementMode.Bottom, StaysOpen = false, MinWidth = 104 };
        goalMenu.SetResourceReference(StyleProperty, "MessageReaderMenu");
        goalMenu.SetResourceReference(Control.BackgroundProperty, IslandTheme.MessagePanel);
        goalMenu.SetResourceReference(Control.BorderBrushProperty, IslandTheme.Edge);
        goalMenu.SetResourceReference(Control.ForegroundProperty, IslandTheme.Ink);
        goal.ContextMenu = goalMenu;
        foreach (int count in Enumerable.Range(1, 20))
        {
            var item = new MenuItem { Header = $"{count} 杯", Tag = count, IsCheckable = true };
            item.SetResourceReference(StyleProperty, "MessageMenuItem");
            item.Click += (_, _) =>
            {
                Save(_state with { WaterGoal = count });
                ShowHabits(DateTime.Today);
            };
            goalMenu.Items.Add(item);
        }
        goal.Click += (_, _) =>
        {
            foreach (MenuItem item in goalMenu.Items) item.IsChecked = (int)item.Tag == WaterGoal;
            goalMenu.PlacementTarget = goal;
            goalMenu.IsOpen = true;
        };
        var glass = new Border { Width = 33, Height = 47, CornerRadius = new CornerRadius(6),
            BorderBrush = Brush("#459DBB"), BorderThickness = new Thickness(2), Padding = new Thickness(3),
            Child = _waterFill, Margin = new Thickness(0, 0, 8, 0) };
        var waterControls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0),
            Children = { glass, Stack(water, _waterMinus) } };
        Add(HomeCard.Water, Tile(Stack(StatusHeader("♧  喝水", goal), waterControls)));
        Child = _board;
        Update(null);
        Tick(DateTime.Now, true, null);

        void Add(HomeCard id, Border tile)
        {
            _tiles.Add(id, tile);
            _board.Children.Add(tile);
        }
    }

    internal void ArrangeCards(HomeCardPreference[] preferences)
    {
        var weather = PluginCatalog.Current.Active.FirstOrDefault(item => WeatherCity.Supports(item.Info));
        var layout = HomeLayout.Arrange(preferences, weather != null);
        _tiles[HomeCard.Weather].Child = weather != null && layout.Any(x => x.Card == HomeCard.Weather)
            ? WeatherHomeCard.Build(weather, _openWeather) : null;
        if (_layout != null && _layout.SequenceEqual(layout)) return;
        _layout = layout;
        if (layout.Length == 0)
        {
            Child = ExpandedTabs.Label("在「设置 → 主页卡片」中选择要显示的内容", 15, IslandTheme.Muted);
            return;
        }
        if (Child != _board) Child = _board;
        int columns = layout.Max(x => x.Column + x.Width);
        _board.Width = BoardWidth;
        _board.ColumnDefinitions.Clear();
        for (int i = 0; i < columns; i++) _board.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (card, tile) in _tiles)
            tile.Visibility = layout.Any(x => x.Card == card) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var slot in layout)
        {
            var tile = _tiles[slot.Card];
            Grid.SetColumn(tile, slot.Column);
            Grid.SetRow(tile, slot.Row);
            Grid.SetColumnSpan(tile, slot.Width);
            Grid.SetRowSpan(tile, slot.Height);
        }
    }

    public void Tick(DateTime now, bool use24Hours, TodoPreview? todo)
    {
        _use24Hours = use24Hours;
        _currentTodo = todo;
        _clock.Text = now.ToString(use24Hours ? "HH:mm" : "h:mm", Chinese);
        if (_displayDay != now.Date)
        {
            _displayDay = now.Date;
            _date.Text = now.ToString("M月d日dddd", Chinese);
            Countdown.Tick(now.Date);
            int total = DateTime.IsLeapYear(now.Year) ? 366 : 365;
            int elapsed = now.DayOfYear - 1;
            _yearHeading.Text = $"⌛  {now.Year}";
            _year.Text = $"{100 * elapsed / total}%";
            _yearLeft.Text = $"还剩 {total - elapsed} 天";
            _yearSegments.Children.Clear();
            for (int month = 1; month <= 12; month++)
            {
                var segment = new Border { Height = 9, Margin = new Thickness(1), CornerRadius = new CornerRadius(2) };
                if (month <= now.Month) segment.Background = Brush(month == now.Month ? "#FFD65B" : "#A9AAAD");
                else segment.SetResourceReference(Border.BackgroundProperty, IslandTheme.Edge);
                _yearSegments.Children.Add(segment);
            }
            ShowHabits(now.Date);
        }
        _todo.Text = todo?.Text ?? "查看今天的待办";
        if (_focusEnd is { } end)
        {
            _focusLeft = end - new DateTimeOffset(now);
            if (_focusLeft <= TimeSpan.Zero)
            {
                _focusLeft = TimeSpan.Zero;
                _focusEnd = null;
                Save(_state with { Day = now.Date, Water = _state.Day == now.Date ? _state.Water : 0,
                    FocusMinutes = (_state.Day == now.Date ? _state.FocusMinutes : 0) + 25 });
                ShowHabits(now.Date);
                if (!WorkMode.Active) System.Media.SystemSounds.Asterisk.Play();
            }
        }
        _remaining.Text = TimeSpan.FromSeconds(Math.Ceiling(_focusLeft.TotalSeconds)).ToString(@"mm\:ss");
        double progress = Math.Clamp(100 * (1 - _focusLeft.TotalMinutes / 25), 0, 100);
        _focusArc.Data = MeterArc(progress);
        _focus.Content = _focusEnd.HasValue ? "Ⅱ" : "▷";
        _focus.ToolTip = _focusEnd.HasValue ? "暂停专注" : "开始专注";
    }

    public void Update(SystemMetrics? metrics)
    {
        _cpu.Data = MeterArc(metrics?.Cpu ?? 0);
        _memory.Data = MeterArc(metrics?.Memory ?? 0);
        _cpuValue.Text = metrics?.Cpu is { } cpu ? $"{cpu:0}" : "—";
        _memoryValue.Text = metrics?.Memory is { } memory ? $"{memory}" : "—";
        _battery.Text = metrics?.BatteryPercent is { } percent ? $"{percent}%" : "—";
        _batteryBar.Value = metrics?.BatteryPercent ?? 0;
        _power.Text = metrics?.BatteryPercent switch { null => "暂无电池读数", 100 => "已充满",
            _ => metrics.Charging ? "充电中" : "使用电池" };
        _down.Text = $"↓ {Rate(metrics?.Download)}";
        _up.Text = $"↑ {Rate(metrics?.Upload)}";
        Array.Copy(_rates, 1, _rates, 0, _rates.Length - 1);
        _rates[^1] = Math.Max(0, metrics?.Download ?? 0);
        var maximum = Math.Max(1, _rates.Max());
        _trend.Points = new PointCollection(_rates.Select((rate, index) => new Point(index * 10, 25 - rate / maximum * 23)));
    }

    private void ShowHabits(DateTime day)
    {
        int water = _state.Day == day ? _state.Water : 0;
        _water.Text = $"{water}/{WaterGoal}";
        _waterMinus.IsEnabled = water > 0;
        _waterFill.Height = Math.Clamp(water, 0, WaterGoal) * 37d / WaterGoal;
        _habits.Text = $"已专注 {(_state.Day == day ? _state.FocusMinutes : 0)}m · 喝了 {water} 杯水";
    }

    private int WaterGoal => _state.WaterGoal is >= 1 and <= 20 ? _state.WaterGoal : 8;

    private void ChangeWater(int amount)
    {
        var day = DateTime.Today;
        int water = _state.Day == day ? _state.Water : 0;
        Save(_state with { Day = day, Water = Math.Max(0, water + amount),
            FocusMinutes = _state.Day == day ? _state.FocusMinutes : 0 });
        ShowHabits(day);
    }

    private static HomeHabits Load()
    {
        try { return LocalDataStore.ReadProtected<HomeHabits>("home-habits.bin") ?? new(DateTime.Today, 0, []); }
        catch (Exception) { return new(DateTime.Today, 0, []); }
    }

    private void Save(HomeHabits state)
    {
        _state = state;
        try { LocalDataStore.WriteProtected("home-habits.bin", state); }
        catch (Exception) { }
    }

    private static string Rate(double? value) => value switch
    {
        >= 1048576 => $"{value / 1048576:0.#} MB/s", >= 1024 => $"{value / 1024:0.#} KB/s", { } rate => $"{rate:0} B/s", _ => "—"
    };

    private static Border Card(string icon, string title, FrameworkElement content, Action? open = null)
    {
        var heading = Label(13);
        heading.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Muted);
        heading.Text = $"{icon}  {title}";
        var column = Stack(heading, content);
        content.Margin = new Thickness(0, 8, 0, 0);
        if (open is null) return Tile(column);
        var button = ExpandedTabs.MakeFlatButton("");
        button.Content = column;
        button.Padding = button.Margin = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Click += (_, _) => open();
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        return Tile(button);
    }

    private static StackPanel Stack(params UIElement[] elements)
    {
        var stack = new StackPanel();
        foreach (var element in elements) stack.Children.Add(element);
        return stack;
    }

    private static DockPanel StatusHeader(string title, FrameworkElement status)
    {
        var heading = ExpandedTabs.Label(title, 13, IslandTheme.Muted);
        heading.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(status, Dock.Right);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { status, heading } };
    }

    private static void RoundButton(Button button, string background, string foreground)
    {
        button.Width = button.Height = 27;
        button.MinWidth = button.MinHeight = 0;
        button.Foreground = Brush(foreground);
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BackgroundProperty, Brush(background));
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        face.AppendChild(content);
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = face };
    }

    private static Border Tile(UIElement child)
    {
        var tile = new Border { Child = child, Padding = new Thickness(12), Margin = new Thickness(4),
            CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1) };
        tile.SetResourceReference(Border.BackgroundProperty, IslandTheme.Tile);
        tile.SetResourceReference(Border.BorderBrushProperty, IslandTheme.Edge);
        return tile;
    }

    private static TextBlock Label(double size, string? color = null)
    {
        var text = ExpandedTabs.Label("", size);
        text.FontWeight = FontWeights.SemiBold;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        if (color is not null) text.Foreground = Brush(color);
        return text;
    }

    private static ProgressBar Bar(string color)
    {
        var bar = new ProgressBar { Maximum = 100, Height = 5, Foreground = Brush(color), Margin = new Thickness(0, 3, 0, 4) };
        bar.SetResourceReference(Control.BackgroundProperty, IslandTheme.Edge);
        bar.SetResourceReference(StyleProperty, "QuotaProgress");
        return bar;
    }

    private static Brush Brush(string color) => SettingsRows.Brush(color);

    private static FrameworkElement Meter(string caption, TextBlock value, Path arc)
    {
        var rim = new Ellipse { Width = 43, Height = 43, StrokeThickness = 5 };
        rim.SetResourceReference(Shape.StrokeProperty, IslandTheme.Edge);
        value.HorizontalAlignment = HorizontalAlignment.Center;
        value.VerticalAlignment = VerticalAlignment.Center;
        var dial = new Grid { Width = 43, Height = 43, Children = { rim, arc, value } };
        var label = ExpandedTabs.Label(caption, 11, IslandTheme.Muted);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return Stack(dial, label);
    }

    private static Geometry MeterArc(double percent)
    {
        if (percent <= 0) return Geometry.Empty;
        if (percent >= 100) return new EllipseGeometry(new Point(21.5, 21.5), 19, 19);
        double angle = percent * Math.PI / 50;
        var figure = new PathFigure { StartPoint = new Point(21.5, 2.5) };
        figure.Segments.Add(new ArcSegment(new Point(21.5 + Math.Sin(angle) * 19, 21.5 - Math.Cos(angle) * 19),
            new Size(19, 19), 0, percent > 50, SweepDirection.Clockwise, true));
        return new PathGeometry([figure]);
    }
}
