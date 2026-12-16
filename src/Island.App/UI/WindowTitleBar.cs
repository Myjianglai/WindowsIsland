using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Island.App.UI;

internal static class WindowTitleBar
{
    private const int DarkMode = 20, CaptionColor = 35, TextColor = 36;

    internal static void Apply(Window window, Color background, Color foreground)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        bool contrast = SystemParameters.HighContrast;
        uint dark = !contrast && (background.R * 299 + background.G * 587 + background.B * 114 < 128000) ? 1u : 0u;
        int mode = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985) ? DarkMode : 19;
        DwmSetWindowAttribute(handle, mode, in dark, sizeof(uint));
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;

        static uint ColorRef(Color color) => (uint)(color.R | (color.G << 8) | (color.B << 16));
        uint caption = contrast ? uint.MaxValue : ColorRef(background);
        uint text = contrast ? uint.MaxValue : ColorRef(foreground);
        DwmSetWindowAttribute(handle, CaptionColor, in caption, sizeof(uint));
        DwmSetWindowAttribute(handle, TextColor, in text, sizeof(uint));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, in uint value, int size);
}
