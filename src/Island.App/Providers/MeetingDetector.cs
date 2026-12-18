using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Island.App.Providers;

internal static class MeetingDetector
{
    private const string Mic = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged";
    private static string? App(string process) => process.ToLowerInvariant() switch
    {
        "wwmapp" => "企微腾讯会议",
        "wemeetapp" or "wemeet" or "voovmeeting" => "腾讯会议",
        "wxwork" or "wxworkweb" => "企业微信",
        "dingtalk" or "dingmeeting" or "dingtalkmeeting" or "dingtalklauncher" => "钉钉",
        "feishu" or "lark" or "feishumeeting" or "larkmeeting" or "bytedancevc" => "飞书",
        "zoom" or "zoomhost" => "Zoom",
        "teams" or "ms-teams" => "Teams",
        "webex" or "ciscocollabhost" => "Webex",
        _ => null
    };

    internal static bool InCall(string title, string windowClass)
    {
        if (Regex.IsMatch(title, "加入会议|设置|预约会议|会议首页|会议预约|会议管理|会议记录|测试设备|会议大厅|等候室|会议邀请|音频测试|设备检测|会议号登录|会议详情|历史会议|会议列表|会前检测|会议已结束|会议结束|预览|邀请你|Join a meeting|Settings", RegexOptions.IgnoreCase)) return false;
        return windowClass is "ZPContentViewWndClass" or "ZPFloatVideoWindowClass" ||
            Regex.IsMatch(title, @"会议中|通话中|正在共享屏幕|正在共享桌面|^(腾讯会议|钉钉会议|飞书会议|视频会议|Zoom Meeting|VooV Meeting)\s*[-–—|：:（(]\s*\S|^(飞书会议|钉钉会议|视频会议|Zoom Meeting|Zoom 会议)$|[-–—|]\s*(飞书会议|钉钉会议|腾讯会议|Zoom Meeting)$|Meeting in progress", RegexOptions.IgnoreCase);
    }

    internal static string? Detect()
    {
        var apps = new Dictionary<uint,string>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try { if (App(p.ProcessName) is { } name) apps[(uint)p.Id] = name; }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        if (apps.Count == 0) return null;
        string? result = null;
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (!apps.TryGetValue(pid, out var app) || !IsWindowVisible(handle)) return true;
            var title = new StringBuilder(256);
            var cls = new StringBuilder(100);
            GetWindowText(handle, title, title.Capacity);
            GetClassName(handle, cls, cls.Capacity);
            if (!InCall(title.ToString(), cls.ToString())) return true;
            result = app;
            return false;
        }, IntPtr.Zero);
        if (result != null) return result;
        // Inspect Windows access metadata only. A stopped process or a stale entry cannot start quiet mode.
        using var mic = Registry.CurrentUser.OpenSubKey(Mic);
        if (mic == null) return null;
        foreach (var key in mic.GetSubKeyNames())
        {
            var path = key.Replace('#', '\\');
            if (App(Path.GetFileNameWithoutExtension(path)) is not { } name || !apps.ContainsValue(name)) continue;
            using var details = mic.OpenSubKey(key);
            if (details?.GetValue("LastUsedTimeStart") is not long start || start <= 0 ||
                details.GetValue("LastUsedTimeStop") is not long stop || stop >= start) continue;
            foreach (var (pid, app) in apps)
            {
                if (app != name) continue;
                try
                {
                    using var process = Process.GetProcessById((int)pid);
                    if (process.StartTime.ToFileTime() <= start && string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                        return name;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return null;
    }

    private delegate bool Callback(IntPtr window, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
}
