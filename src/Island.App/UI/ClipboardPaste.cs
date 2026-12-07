using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Island.App.UI;

internal static class ClipboardPaste
{
    public static void OpenNearPointer(Window window)
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        var source = (HwndSource)PresentationSource.FromVisual(window)!;
        var size = source.CompositionTarget.TransformToDevice.Transform(new Point(window.ActualWidth, window.ActualHeight));
        int x = Math.Clamp(cursor.X + 12, area.Left, Math.Max(area.Left, area.Right - (int)size.X));
        int y = Math.Clamp(cursor.Y + 12, area.Top, Math.Max(area.Top, area.Bottom - (int)size.Y));
        SetWindowPos(source.Handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
    }

    public static async Task<bool> ReturnAndPasteAsync(IntPtr target, bool paste)
    {
        if (target == IntPtr.Zero || !IsWindow(target)) return false;
        GetWindowThreadProcessId(target, out uint processId);
        if (paste && processId == Environment.ProcessId) return false;
        if (GetForegroundWindow() != target && !SetForegroundWindow(target)) return false;
        if (!paste) return true;

        uint sequence = GetClipboardSequenceNumber();
        for (int attempt = 0; attempt < 20 && Keyboard.Modifiers != ModifierKeys.None; attempt++)
            await Task.Delay(25);
        if (Keyboard.Modifiers != ModifierKeys.None || GetForegroundWindow() != target ||
            GetClipboardSequenceNumber() != sequence) return false;

        Input[] keys = [KeyInput(0x11), KeyInput('V'), KeyInput('V', up: true), KeyInput(0x11, up: true)];
        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) == keys.Length;
    }

    private static Input KeyInput(ushort key, bool up = false) => new()
    {
        Type = 1,
        Data = new InputData { Keyboard = new KeyboardInput { Key = key, Flags = up ? 2u : 0 } }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public IntPtr ExtraInfo;
    }

    // INPUT must have the native union size, which is determined by MOUSEINPUT.
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
