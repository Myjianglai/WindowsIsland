using Avalonia.Controls;
using Avalonia.Platform;
using System.Runtime.InteropServices;

namespace Island.Mac;

internal sealed class MacWebPage : NativeControlHost
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendArg(IntPtr target, IntPtr selector, IntPtr arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr MakeString(IntPtr target, IntPtr selector, string value);
    private static readonly Lazy<IntPtr> WebKit = new(() => NativeLibrary.Load("/System/Library/Frameworks/WebKit.framework/WebKit"));

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _ = WebKit.Value;
        var view = Send(objc_getClass("WKWebView"), sel_registerName("new"));
        var text = MakeString(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), "https://www.xiaohongshu.com/explore");
        var url = SendArg(objc_getClass("NSURL"), sel_registerName("URLWithString:"), text);
        var request = SendArg(objc_getClass("NSURLRequest"), sel_registerName("requestWithURL:"), url);
        SendArg(view, sel_registerName("loadRequest:"), request);
        return new PlatformHandle(view, "NSView");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Send(control.Handle, sel_registerName("stopLoading"));
        Send(control.Handle, sel_registerName("release"));
    }
}
