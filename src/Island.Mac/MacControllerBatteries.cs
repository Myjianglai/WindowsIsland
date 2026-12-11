using System.Runtime.InteropServices;

namespace Island.Mac;

internal static class MacControllerBatteries
{
    private const string Objc = "/usr/lib/libobjc.A.dylib";
    private static bool _loaded;

    public static (string Name, string Level)[] Read()
    {
        if (!OperatingSystem.IsMacOS()) return [];
        if (!_loaded)
        {
            if (!NativeLibrary.TryLoad("/System/Library/Frameworks/GameController.framework/GameController", out _))
                return [];
            _loaded = true;
        }

        var controllers = Send(objc_getClass("GCController"), sel_registerName("controllers"));
        int count = (int)Math.Min(Send(controllers, sel_registerName("count")).ToInt64(), 32);
        var result = new List<(string, string)>();
        for (int i = 0; i < count; i++)
        {
            var controller = At(controllers, sel_registerName("objectAtIndex:"), (nuint)i);
            var battery = Send(controller, sel_registerName("battery"));
            if (battery == IntPtr.Zero) continue;
            float level = ReadFloat(battery, sel_registerName("batteryLevel"));
            var name = Send(controller, sel_registerName("vendorName"));
            string title = Marshal.PtrToStringUTF8(Send(name, sel_registerName("UTF8String"))) ?? "手柄";
            result.Add((title, float.IsFinite(level) && level is >= 0 and <= 1 ? $"{level:P0}" : "电量未知"));
        }
        return result.ToArray();
    }

    [DllImport(Objc)] private static extern IntPtr objc_getClass(string name);
    [DllImport(Objc)] private static extern IntPtr sel_registerName(string name);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] private static extern IntPtr At(IntPtr target, IntPtr selector, nuint index);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] private static extern float ReadFloat(IntPtr target, IntPtr selector);
}
