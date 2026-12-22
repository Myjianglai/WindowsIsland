using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Island.App.Persistence;
using Island.Core.Events;

namespace Island.App.UI;

internal sealed partial class QuotaDashboard : StackPanel
{
    static QuotaSnapshot data = new([]);
    static IslandPreferences prefs = new();
    static DateTime updated;
    static event Action? Changed;
    internal static Action? AddAccount;
    internal static void Publish(QuotaSnapshot snapshot, IslandPreferences preferences)
    {
        if (!ReferenceEquals(data, snapshot)) updated = DateTime.Now;
        data = snapshot;
        prefs = preferences;
        Changed?.Invoke();
    }

    readonly UniformGrid totals = new() { Columns = 4, Margin = new Thickness(-4, 0, -4, 0) };
    readonly StackPanel rows = new();
    readonly TextBox query = new() { Width = 124, Height = 30, Padding = new Thickness(9, 0, 5, 0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ComboBox filter = new() { ItemsSource = new[] { "全部状态", "额度紧张", "待配置", "已固定" }, SelectedIndex = 0, Width = 108, Margin = new Thickness(6, 0, 6, 0) };
    Guid? expanded;
    bool fullDetails;
    readonly Button sync = new();
    readonly TextBlock hint = Text("搜索 Agent", 12);
    readonly List<(TextBlock Label, DateTimeOffset Reset)> clocks = [];
    int days = 7;
    bool small, narrow, wide;
    public event Action<bool>? EditingChanged;
    internal bool Editing { get; private set; }
    internal void Release()
    {
        if (!Editing) return;
        Editing = false;
        filter.IsDropDownOpen = false;
        EditingChanged?.Invoke(false);
    }

    internal QuotaDashboard(Action refresh, Action add)
    {
        SettingsRows.RegisterTheme(Resources);
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/SettingsChrome.xaml", UriKind.Relative) });
        Margin = new Thickness(2, 0, 6, 6);
        var plus = new Button { Content = "＋  添加 Agent", Background = SettingsRows.Accent, Foreground = SettingsRows.Canvas,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(7,0,0,0) };
        plus.Click += (_, _) => add();
        sync.ToolTip = "重新读取额度";
        sync.Click += (_, _) => { sync.Content = "刷新中…"; refresh(); };
        var title = Text("Agent 额度总览", 22, SettingsRows.Ink, true);
        var lead = Text("按各平台独立周期展示额度与余额", 12);
        lead.Margin = new Thickness(0, 7, 0, 0);
        var header = Pair(new StackPanel { Children = { title, lead } }, Line(sync, plus));
        header.Margin = new Thickness(0,0,0,14);
        Children.Add(header);
        Children.Add(totals);
        hint.Margin = new Thickness(28,0,0,0);
        hint.IsHitTestVisible = false;
        query.MaxLength = 64;
        System.Windows.Automation.AutomationProperties.SetName(query, "搜索 Agent");
        query.BorderThickness = new Thickness(0);
        query.Background = Brushes.Transparent;
        query.Padding = new Thickness(27,0,4,0);
        var lens = SettingsRows.Icon("\uE721", SettingsRows.Muted);
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        lens.FontSize = 13;
        lens.IsHitTestVisible = false;
        lens.Margin = new Thickness(9,0,0,0);
        var search = Card(new Grid { Children = { query, lens, hint } });
        search.Margin = new Thickness(0);
        search.CornerRadius = new CornerRadius(6);
        query.TextChanged += (_, _) => { hint.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; List(); };
        filter.SelectionChanged += (_, _) => List();
        void FocusInput(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (Editing) return;
            Editing = true;
            EditingChanged?.Invoke(true);
        }
        query.PreviewMouseDown += FocusInput;
        filter.PreviewMouseDown += FocusInput;
        filter.DropDownClosed += (_, _) => { if (!query.IsKeyboardFocusWithin) Release(); };
        var period = SettingsRows.Choices(1, i => { days = new[] {1,7,30}[i]; List(); }, "24小时", "7天", "30天");
        period.Width = 188;
        foreach (RadioButton option in ((UniformGrid)period.Child).Children) option.Padding = new Thickness(3,5,3,5);
        period.ToolTip = "切换展开卡片的历史趋势范围";
        var filters = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Children = { search, filter, period } };
        var caption = Text("Agent 额度",16,SettingsRows.Ink,true);
        var toolbar = new DockPanel { Margin = new Thickness(0,14,0,9), Children = { caption, filters } };
        filters.HorizontalAlignment = HorizontalAlignment.Right;
        Children.Add(toolbar);
        Children.Add(rows);
        SizeChanged += (_, e) =>
        {
            var w = e.NewSize.Width;
            caption.Visibility = w < 555 ? Visibility.Collapsed : Visibility.Visible;
            lead.Visibility = w < 555 ? Visibility.Collapsed : Visibility.Visible;
            title.FontSize = w < 555 ? 16 : 22;
            totals.Columns = w < 515 ? 2 : 4;
            if (small == (w < 740) && narrow == (w < 575) && wide == (w >= 825)) return;
            wide = w >= 825;
            small = w < 740;
            narrow = w < 575;
            Render();
        };
        Loaded += (_, _) => { Changed += Render; Render(); };
        Unloaded += (_, _) => { Changed -= Render; Release(); };
        Render();
    }

    static TextBlock Text(string value, double size, Brush? brush = null, bool bold = false) => new()
    {
        Text = value, ToolTip = value, FontSize = size, Foreground = brush ?? SettingsRows.Muted,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };
    static DockPanel Pair(UIElement left, UIElement right)
    {
        DockPanel.SetDock(right, Dock.Right);
        return new DockPanel { Children = { right, left } };

    }
    static StackPanel Line(params UIElement[] children)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in children) line.Children.Add(item);
        return line;
    }
    static Border Card(UIElement content) => new() { Child = content, Background = SettingsRows.Surface,
        BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(0,0,0,8) };
    static QuotaMetric? MainMetric(QuotaAccountStatus a) => a.Metrics?.OrderByDescending(m => m.Used).FirstOrDefault();
    static double? Used(QuotaAccountStatus a) => MainMetric(a)?.Used ??
        (a.Balances?.FirstOrDefault() is { Reference: > 0 } b ? 100 - b.RemainingPercent : null);
    static bool Known(QuotaAccountStatus a) => a.Tokens?.Count > 0 || Used(a) != null || a.Balances?.Count > 0 || a.Service == "WorkBuddy" && a.Summary != "未知";
    static bool Low(QuotaAccountStatus a) => Used(a) >= 80 || a.Balances is { Count: > 0 } b && b.All(x => x.Amount <= 0);
    static Brush Tone(string key) => SettingsRows.Brush(key switch { "Orange" => "#EDAA70", "Green" => "#59C89E", "Purple" => "#B299F5", _ => "#78B4ED" });
    void Render()
    {
        var refresh = PanelIcons.Refresh();
        refresh.Stroke = SettingsRows.Muted;
        refresh.Width = refresh.Height = 13;
        refresh.Margin = new Thickness(0,0,7,0);
        sync.Content = Line(refresh, Text(updated == default ? "刷新" : $"{updated:HH:mm} 更新",12,SettingsRows.Ink));
        var list = data.Accounts;
        var ratios = list.Select(MainMetric).Where(m => m?.Used != null).Select(m => m!.Used!.Value).ToArray();
        var cny = list.SelectMany(a => a.Balances ?? []).Where(b => b.Currency == "CNY").ToArray();
        totals.Children.Clear();
        void Add(string title, string value, string detail, string glyph, Brush tint)
        {
            var icon = SettingsRows.Icon(glyph, tint);
            icon.Width = 18;
            var number = Text(value, small ? 19 : 24, SettingsRows.Ink, true);
            number.Margin = new Thickness(0,6,0,4);
            var card = Card(new StackPanel { Children = { Pair(Text(title,12),icon),number,Text(detail,11) } });
            card.Padding = new Thickness(small ? 10 : 15, small ? 9 : 14, small ? 10 : 15, small ? 9 : 14);
            card.Margin = new Thickness(4,0,4,4);
            totals.Children.Add(card);
        }
        Add("Agent 账号",list.Count.ToString("00"), $"{list.Count(Known)} 个有用量数据","\uE716",SettingsRows.Accent);
        Add("平均使用率",ratios.Length > 0 ? $"{ratios.Average():0.#}%" : "—","每账号取最高用量占比","\uE9D9",Tone("Blue"));
        Add("API 余额",cny.Length == 0 ? "—" : $"¥ {cny.Sum(b => b.Amount):N2}", "仅统计人民币余额","\uE8C7",Tone("Purple"));
        Add("额度紧张",list.Count(Low).ToString("00"),"已用 ≥ 80% 或耗尽","\uE7BA",Tone("Orange"));
        List();
    }

    internal void Tick()
    {
        foreach (var (label, reset) in clocks) label.Text = QuotaDisplay.ResetCountdown(reset, DateTimeOffset.UtcNow);
    }

    void List()
    {
        rows.Children.Clear();
        clocks.Clear();
        foreach (var a in data.Accounts)
        {
            if (!(a.Service + " " + a.Name).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase) &&
                a.Tokens?.Any(t => t.Model.Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)) != true) continue;
            if (filter.SelectedIndex switch { 1 => !Low(a), 2 => Known(a), 3 => !a.Pinned, _ => false }) continue;
            var metric = MainMetric(a);
            rows.Children.Add(Account(a, metric));
        }
        if (rows.Children.Count == 0)
        {
            var empty = Text(data.Accounts.Count == 0 ? "还没有额度账号，点击「添加 Agent」开始配置。" :
                "没有匹配的账号，请调整搜索或筛选条件。", 14);
            empty.Margin = new Thickness(16,24,16,24);
            rows.Children.Add(Card(empty));
        }
    }

    FrameworkElement Account(QuotaAccountStatus a, QuotaMetric? metric)
    {
        bool open = expanded == a.Id;
        var balance = a.Balances?.FirstOrDefault();
        bool remaining = balance != null || prefs.ShowRemaining;
        double? value = balance != null ? balance.Reference > 0 ? balance.RemainingPercent : null : QuotaDisplay.Value(metric?.Used, remaining);
        bool showUsedBalance = wide && open && balance is { Reference: > 0 };
        if (showUsedBalance) value = 100 - balance!.RemainingPercent;
        var color = Tone(a.Color);
        var model = a.Tokens?.FirstOrDefault()?.Model;
        var status = !Known(a) ? "待配置" : Low(a) ? "额度紧张" : balance != null ? "正常" : model != null ? "本机" : a.Details.Contains("手动记录") ? "手动" : a.Details.Contains("本地 JSON") ? "本地" : "正常";
        var badge = Text("●  " + status, 11, !Known(a) ? SettingsRows.Muted : Low(a) ? Tone("Orange") : Tone("Green"));
        if (narrow) badge.Visibility = Visibility.Collapsed;
        badge.Margin = new Thickness(6,0,4,0);
        var name = Text(a.Name, small ? 14 : 16, SettingsRows.Ink, true);
        var sub = a.Details.FirstOrDefault(x => x.StartsWith("套餐 ")) ?? (a.Service switch
        {
            "Custom" => "自定义 Agent", "DeepSeek" => "API 余额", "WorkBuddy" => "会话积分", "Cursor" => "本机登录状态",
            _ => a.Name == a.Service ? metric?.Label ?? "暂无额度数据" : a.Service
        });
        if (model != null && balance == null)
        {
            var count = a.Tokens!.Select(t => t.Model).Distinct().Count();
            sub = count > 1 ? $"{count} 个模型 · 最近 {model}" : model;
        }
        if (a.Pinned && !narrow) sub += " · 已固定";
        var identity = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center,
            Children = { QuotaBrand.Icon(a.Service,small ? 32 : 42),new StackPanel { Children = { Pair(name,badge), Text(sub,12) } } } };
        var usage = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8,0,12,0) };
        if (value.HasValue)
        {
            int size = small ? 48 : 62;
            var ring = new Grid { Width = size, Height = size, Margin = new Thickness(0,0,small ? 7 : 12,0) };
            ring.Children.Add(new Ellipse { Stroke = SettingsRows.Rule, StrokeThickness = 4 });
            if (value > 0)
            {
                var canvas = new Canvas();
                canvas.Children.Add(new Path { Data = QuotaDisplay.Arc(size/2d,size/2d-2,Math.Clamp(value.Value/100,0,1)),
                    Stroke = color, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                ring.Children.Add(canvas);
            }
            var center = Text($"{value:0}%",small ? 11 : 13,SettingsRows.Ink,true);
            center.HorizontalAlignment = HorizontalAlignment.Center;
            ring.Children.Add(center);
            usage.Children.Add(ring);
        }
        else if (wide)
        {
            var glyph = SettingsRows.Icon(model != null || a.Service == "WorkBuddy" ? "\uE9D9" : "\uE946",color);
            glyph.FontSize = 24;
            glyph.Width = 74;
            glyph.TextAlignment = TextAlignment.Center;
            usage.Children.Add(glyph);
        }
        var caption = balance != null ? "余额 · 相对历史最高" : metric?.Label ?? (a.Service == "WorkBuddy" ? "积分用量" : "额度状态");
        var amount = balance != null ? $"{balance.Amount:0.00##} {balance.Currency}" : metric != null ? QuotaDisplay.Describe(value,remaining) : a.Summary;
        var now = DateTimeOffset.Now;
        var period = days == 1 ? "近 24 小时" : $"近 {days} 天";
        StackPanel? wallet = null;
        if (balance != null)
        {
            var spent = DeepSeekUsage.Spending(a.History?.GetValueOrDefault(balance.Currency) ?? [], now.AddDays(-days), now);
            var available = Text($"{balance.Amount:0.00}",14,SettingsRows.Ink,true);
            available.ToolTip = $"{balance.Amount:0.00####} {balance.Currency}";
            var expense = Text(spent == null ? "—" : balance.Currency == "CNY" ? $"¥ {spent:0.00}" : $"{spent:0.00} {balance.Currency}",14,SettingsRows.Ink,true);
            expense.ToolTip = spent == null ? "等待更多余额记录" : $"{period}按余额下降估算 {DeepSeekUsage.Money(spent,balance.Currency)}，已包含本账户的 Claude Code 调用";
            var balanceLabel = Text("剩余额度",11);
            var expenseLabel = Text("预估花费",11);
            balanceLabel.Width = expenseLabel.Width = 53;
            var currency = Text(balance.Currency,10);
            currency.Margin = new Thickness(3,0,0,0);
            var top = new DockPanel { Children = { balanceLabel,Line(available,currency) } };
            top.Margin = new Thickness(0,0,0,4);
            wallet = new StackPanel { VerticalAlignment = VerticalAlignment.Center,
                Children = { top, new DockPanel { Children = { expenseLabel,expense } } } };
            caption = "余额占比";
            amount = "相对历史最高";
            if (showUsedBalance)
            {
                caption = "已用 / 本机最高余额";
                amount = $"{Math.Max(0,balance.Reference-balance.Amount):0.00} / {balance.Reference:0.##} {balance.Currency}";
            }
            else if (model != null)
            {
                var calls = a.Tokens!.Where(t=>t.At >= now.AddDays(-days)).ToArray();
                caption = "Claude Code · " + period;
                amount = QuotaDisplay.TokenCount(calls.Sum(t=>t.Input+t.Output)) + " Token";
            }
        }
        if (model != null && balance == null && value == null)
        {
            var count = a.Tokens!.Where(t => t.At >= DateTimeOffset.Now.AddDays(-days)).Sum(t=>t.Input+t.Output);
            caption = days == 1 ? "近 24 小时 · 本机" : $"近 {days} 天 · 本机";
            amount = QuotaDisplay.TokenCount(count) + " Token";
        }
        var numbers = !wide && wallet != null ? wallet : new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(caption,11), Text(amount,14,SettingsRows.Ink,true) } };
        if (value != null && (showUsedBalance || prefs.ExpandedQuotaChart == QuotaChartStyle.ProgressBar))
        {
            var fill = new Border { Background = color, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = SettingsRows.Rule, Child = fill, Margin = new Thickness(0,6,0,0) };
            track.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * Math.Clamp(value.Value/100,0,1);
            numbers.Children.Add(track);
        }
        usage.Children.Add(numbers);
        var next = metric?.Reset;
        var first = next != null ? QuotaDisplay.ResetDate(next,prefs.Use24HourClock) : balance != null ? "余额制" : a.Details.FirstOrDefault() ?? "暂无重置时间";
        var second = next is { } at ? QuotaDisplay.ResetCountdown(at,DateTimeOffset.Now) : balance != null ? "无重置周期" : a.Details.Skip(1).FirstOrDefault() ?? "查看详情";
        if (model != null && next == null && balance == null)
        {
            first = a.Service == "DeepSeek" ? "来自 Claude Code" : "最近使用";
            second = a.Tokens![0].At.LocalDateTime.ToString("MM/dd HH:mm");
        }
        if (model != null && a.Service == "DeepSeek" && balance == null)
        {
            var calls = a.Tokens!.Where(t=>t.At >= now.AddDays(-days)).ToArray();
            first = "Claude Code · " + QuotaDisplay.TokenCount(calls.Sum(t=>t.Input+t.Output)) + " Token";
            second = "预估 " + DeepSeekUsage.Money(DeepSeekUsage.Estimate(calls));
        }
        if (balance != null)
        {
            first = period;
            second = small ? "无重置周期" : "余额制 · 无重置周期";
        }
        var time = Text(second,12,SettingsRows.Ink,true);
        time.Margin = new Thickness(0,2,0,0);
        var timingText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(first,11),time } };
        UIElement timingContent = timingText;
        if (balance != null)
        {
            var clock = SettingsRows.Icon("\uE823",Tone("Purple"));
            clock.Width = clock.FontSize = 14;
            clock.VerticalAlignment = VerticalAlignment.Center;
            clock.Margin = new Thickness(0,0,9,0);
            timingContent = new DockPanel { Children = { clock, timingText } };
        }
        if (next != null) clocks.Add((time,next.Value));
        var timing = new Border { Height = 44, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1,0,0,0), Padding = new Thickness(12,2,0,2),
            VerticalAlignment = VerticalAlignment.Center, Child = timingContent };
        var main = new Grid { MinHeight = small ? 50 : open && wide ? 78 : 62 };
        var widths = wide ? new[] { 1.18,1.12,.86,.84 } : narrow ? new[] { 1.31,1.06,.90 } : new[] { 1.05,1.32,.90 };
        foreach (double width in widths) main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width,GridUnitType.Star) });
        main.Children.Add(identity);
        Grid.SetColumn(usage,1);
        main.Children.Add(usage);
        if (narrow) Grid.SetColumnSpan(usage,2);
        else
        {
            if (wide)
            {
                var remainingValue = metric?.Used is { } used ? $"{Math.Max(0,100-used):0.#}%" : "—";
                var info = a.Remaining ?? remainingValue;
                bool modelInfo = model != null && balance == null && metric == null;
                if (modelInfo) info = $"{a.Tokens!.Select(t=>t.Model).Distinct().Count()} 个";
                var left = new Border { Height = 44, BorderThickness = new Thickness(1,0,0,0), BorderBrush = SettingsRows.Rule, Padding = new Thickness(14,0,4,0),
                    VerticalAlignment = VerticalAlignment.Center, Child = wallet ?? new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(modelInfo ? "近 30 天模型" : "剩余额度",11),Text(info,14,SettingsRows.Ink,true) } } };
                Grid.SetColumn(left,2);
                main.Children.Add(left);
            }
            Grid.SetColumn(timing,wide ? 3 : 2);
            main.Children.Add(timing);
        }
        var toggle = new Button { Content = open ? "⌃" : "⌄", Width = 26, Padding = new Thickness(0), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Foreground = SettingsRows.Muted, ToolTip = open ? "收起详情" : "展开详情" };
        var arrow = new Path { Data = Geometry.Parse(open ? "M0,5 L5,0 10,5" : "M0,0 L5,5 10,0"), StrokeThickness = 1.4, Stroke = SettingsRows.Muted };
        toggle.Content = arrow;
        var header = Pair(main,toggle);
        header.Cursor = System.Windows.Input.Cursors.Hand;
        header.Background = Brushes.Transparent;
        void Toggle()
        {
            fullDetails = false;
            expanded = open ? null : a.Id;
            List();
            if (!open && rows.Children.OfType<Border>().FirstOrDefault(x => Equals(x.Tag,a.Id)) is { } selected)
                selected.Dispatcher.BeginInvoke(new Action(() => selected.BringIntoView()),System.Windows.Threading.DispatcherPriority.Loaded);
        }
        toggle.Click += (_,_) => Toggle();
        header.MouseLeftButtonUp += (_,e) => { e.Handled = true; Toggle(); };
        var stack = new StackPanel { Children = { header } };
        if (open) stack.Children.Add(Expanded(a,metric,color));
        var card = Card(stack);
        card.Tag = a.Id;
        if (open) card.BorderBrush = new SolidColorBrush(((SolidColorBrush)color).Color) { Opacity = .65 };
        card.Padding = new Thickness(small ? 10 : 16,small ? 10 : 16,small ? 8 : 13,small ? 10 : 16);
        return card;
    }
}
