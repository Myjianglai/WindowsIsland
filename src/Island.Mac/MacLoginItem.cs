using System.Runtime.InteropServices;

namespace Island.Mac;

internal static class MacLoginItem
{
    private const string Objc = "/usr/lib/libobjc.A.dylib";
    private static bool _loaded;

    public static bool Available => OperatingSystem.IsMacOSVersionAtLeast(13) &&
        Environment.ProcessPath?.Contains(".app/Contents/MacOS/", StringComparison.Ordinal) == true;

    private static IntPtr Service()
    {
        if (!Available) throw new InvalidOperationException("请从打包的 Island.app 启动后再设置登录自启。");
        if (!_loaded)
        {
            NativeLibrary.Load("/System/Library/Frameworks/ServiceManagement.framework/ServiceManagement");
            _loaded = true;
        }
        var service = Send(objc_getClass("SMAppService"), sel_registerName("mainAppService"));
        return service != IntPtr.Zero ? service : throw new IOException("无法获取 macOS 登录项服务。");
    }

    public static string Status() => Send(Service(), sel_registerName("status")).ToInt64() switch
    {
        1 => "已启用",
        2 => "等待系统批准",
        3 => "系统找不到应用",
        _ => "未启用"
    };

    public static void SetEnabled(bool enabled)
    {
        var service = Service();
        string selector = enabled ? "registerAndReturnError:" : "unregisterAndReturnError:";
        if (!Modify(service, sel_registerName(selector), out _))
            throw new IOException("系统未能更改登录项，请在系统设置 → 通用 → 登录项与扩展中检查。");
    }

    [DllImport(Objc)] private static extern IntPtr objc_getClass(string name);
    [DllImport(Objc)] private static extern IntPtr sel_registerName(string name);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector);
    [DllImport(Objc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool Modify(IntPtr target, IntPtr selector, out IntPtr error);
}
