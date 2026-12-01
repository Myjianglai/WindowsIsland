using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Island.App.UI;
using Island.Core.Events;

namespace Island.App.Providers;

internal sealed class ChatWindowAlerts : IDisposable
{
    private const int ShellFlash = 0x8006;
    private const int WindowActivated = 4;
    private const int RudeWindowActivated = 0x8004;
    private readonly HwndSource _window;
    private readonly IslandEventBus _events;
    private readonly uint _message = RegisterWindowMessage("SHELLHOOK");
    private readonly MessageSources _sources;
    private readonly Action<string, long> _syncRead;

    public ChatWindowAlerts(HwndSource window, IslandEventBus events, MessageSources sources, Action<string, long> syncRead)
    {
        _window = window;
        _events = events;
        _sources = sources;
        _syncRead = syncRead;
        if (_message != 0 && RegisterShellHookWindow(_window.Handle)) _window.AddHook(Handle);
    }

    private IntPtr Handle(IntPtr window, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
    {
        var options = ActivityPanel.Options;
        long code = wparam.ToInt64();
        if (!options.Messages || message != _message || code is not (ShellFlash or WindowActivated or RudeWindowActivated))
            return IntPtr.Zero;
        long boundary = Stopwatch.GetTimestamp();
        GetWindowThreadProcessId(lparam, out uint pid);
        if (pid == 0) return IntPtr.Zero;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            string? source = ChatSources.FromProcess(process.ProcessName)?.Name;
            if (source is null || !ActivityPanel.ChannelEnabled(source)) return IntPtr.Zero;
            if (code == ShellFlash) _sources.PublishChatAlert(_events, source, "有新提醒", null, fromFlash: true);
            else _syncRead(source, boundary);
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_window.IsDisposed) return;
        _window.RemoveHook(Handle);
        DeregisterShellHookWindow(_window.Handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool RegisterShellHookWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool DeregisterShellHookWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
