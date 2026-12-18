using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Island.App.Persistence;

namespace Island.App.UI;

internal sealed record WorkOptions(bool Calendar = false, bool Shortcut = true, bool Detect = true);

internal static class WorkMode
{
    const string FileName = "work-mode.bin";
    static WorkOptions Load()
    {
        try { return LocalDataStore.ReadProtected<WorkOptions>(FileName) ?? new(); }
        catch (Exception) { return new(); }
    }
    static WorkOptions options = Load();
    static AgendaEvent[] agenda = [];
    static DateTime refresh;
    static bool meeting;
    static string? client;
    static bool scanning;
    static DateTime nextScan;
    static DateTime lastSeen;
    internal static bool Manual { get; private set; }
    internal static bool Active => Manual || meeting || client != null;
    internal static string Label => client != null ? client + " · 会议勿扰" : meeting ? "日历会议勿扰" : Manual ? "工作模式" : "正常提醒";
    internal static event Action? Changed;
    internal static event Action<bool>? Transition;
    internal static Func<bool,bool>? Bind;
    internal static bool Registered { get; private set; }

    internal static void Start(Func<bool,bool> bind)
    {
        Bind = bind;
        Registered = options.Shortcut && bind(true);
        CalendarStore.Changed += Reload;
        Reload();
    }

    static void Reload()
    {
        refresh = default;
        Tick(DateTime.Now);
    }

    internal static bool IsBusy(AgendaEvent item, DateTime now) =>
        !item.AllDay && !item.Free && !item.Declined && item.Start <= now && item.End > now;

    internal static void Tick(DateTime now)
    {
        if (now >= refresh || now < refresh.AddMinutes(-1))
        {
            refresh = now.AddMinutes(1);
            agenda = options.Calendar ? CalendarStore.Events(now.Date, now.Date.AddDays(2)) : [];
        }
        Set(Manual, options.Calendar && agenda.Any(item => IsBusy(item, now)), options.Detect ? client : null);
        if (options.Detect && !scanning && (now >= nextScan || nextScan > now.AddSeconds(3))) Detect(now);
    }

    static async void Detect(DateTime now)
    {
        scanning = true;
        nextScan = now.AddSeconds(2);
        string? found = null;
        try { found = await System.Threading.Tasks.Task.Run(Providers.MeetingDetector.Detect); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Meeting detection: " + ex.GetType().Name); }
        finally { scanning = false; }
        if (!options.Detect) return;
        if (found != null) lastSeen = now;
        if (found != null || now - lastSeen >= TimeSpan.FromSeconds(4) || now < lastSeen) Set(Manual, meeting, found);
    }

    static void Set(bool manual, bool inMeeting, string? app)
    {
        if (Manual == manual && meeting == inMeeting && client == app) return;
        bool before = Active;
        Manual = manual;
        meeting = inMeeting;
        client = app;
        if (before != Active) Transition?.Invoke(Active);
        Changed?.Invoke();
    }

    internal static void Toggle() => Set(!Manual, meeting, client);

    internal static FrameworkElement Settings()
    {
        var panel = new StackPanel();
        var group = SettingsRows.Group(panel, "工作模式");
        var manual = new CheckBox();
        var detect = new CheckBox();
        var auto = new CheckBox();
        var shortcut = new CheckBox();
        var state = new TextBlock { Margin = new Thickness(14, 4, 14, 12), Foreground = SettingsRows.Accent,
            FontSize = 16, FontWeight = FontWeights.SemiBold };
        var note = new TextBlock { Margin = new Thickness(14, 8, 14, 14), Foreground = SettingsRows.Muted,
            TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
        group.Children.Add(state);
        group.Children.Add(SettingsRows.Row("手动开启工作模式", manual, true));
        group.Children.Add(SettingsRows.Row("自动检测电脑上的会议", detect, true));
        group.Children.Add(SettingsRows.Row("日历会议期间自动勿扰", auto, true));
        group.Children.Add(SettingsRows.Row("全局快捷键    Ctrl + Alt + M", shortcut, true));
        group.Children.Add(note);
        void Sync()
        {
            state.Text = Label;
            manual.IsChecked = Manual;
            detect.IsChecked = options.Detect;
            auto.IsChecked = options.Calendar;
            shortcut.IsChecked = options.Shortcut;
            note.Text = (options.Shortcut && !Registered ? "快捷键已被占用，可关闭后重新开启。\n" : "") +
                (options.Calendar && !CalendarStore.Sources.Any(s => !s.Hidden) ? "尚未添加可见日历，请在「日历」中添加订阅，或手动开启工作模式。\n" : "") +
                "根据会议窗口或麦克风使用状态识别企微、腾讯会议、钉钉、飞书、Zoom、Teams 和 Webex，不录音。语音通话也可能触发。\n日历勿扰仅匹配可见日历中的忙碌日程，排除全天、空闲和已取消的日程。\n" +
                "勿扰时暂停灵动岛弹窗和提示音，已启用来源的消息仍会保留。退出后只提醒新消息，不补发。\n" +
                "快捷键和托盘开关切换手动模式。手动模式仅本次运行有效。";
        }
        void Save(WorkOptions value)
        {
            try
            {
                LocalDataStore.WriteProtected(FileName, value);
                if (value.Shortcut != options.Shortcut)
                    Registered = Bind?.Invoke(value.Shortcut) == true && value.Shortcut;
                options = value;
                Reload();
                Changed?.Invoke();
            }
            catch (Exception ex) { Sync(); note.Text = "保存失败，" + ex.Message; }
        }
        manual.Click += (_, _) => Toggle();
        detect.Click += (_, _) => Save(options with { Detect = detect.IsChecked == true });
        auto.Click += (_, _) => Save(options with { Calendar = auto.IsChecked == true });
        shortcut.Click += (_, _) => Save(options with { Shortcut = shortcut.IsChecked == true });
        panel.Loaded += (_, _) => { Changed += Sync; Sync(); };
        panel.Unloaded += (_, _) => Changed -= Sync;
        Sync();
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
