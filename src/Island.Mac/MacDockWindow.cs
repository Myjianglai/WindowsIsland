using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace Island.Mac;

internal static class MacDockWindow
{
    private const string ObjC="/usr/lib/libobjc.A.dylib";
    private const string Graphics="/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public double X,Y,Width,Height; }
    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern IntPtr Object(IntPtr target,IntPtr selector);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern nuint Count(IntPtr target,IntPtr selector);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern IntPtr At(IntPtr target,IntPtr selector,nuint index);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern void Flag(IntPtr target,IntPtr selector,[MarshalAs(UnmanagedType.I1)]bool value);
    [DllImport(ObjC,EntryPoint="objc_msgSend")][return:MarshalAs(UnmanagedType.I1)] private static extern bool Bool(IntPtr target,IntPtr selector);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern void Void(IntPtr target,IntPtr selector);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern void Level(IntPtr target,IntPtr selector,nint value);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern void Pointer(IntPtr target,IntPtr selector,IntPtr value);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern void Number(IntPtr target,IntPtr selector,double value);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern void SetRect(IntPtr target,IntPtr selector,NativeRect value);
    [DllImport(ObjC,EntryPoint="objc_msgSend")] private static extern NativeRect Frame(IntPtr target,IntPtr selector);
    [DllImport(ObjC,EntryPoint="objc_msgSend_stret")] private static extern void FrameX64(out NativeRect frame,IntPtr target,IntPtr selector);
    [DllImport(Graphics)] private static extern uint CGMainDisplayID();
    [DllImport(Graphics)] private static extern NativeRect CGDisplayBounds(uint display);
    [DllImport(Graphics)] private static extern IntPtr CGPathCreateMutable();
    [DllImport(Graphics)] private static extern void CGPathMoveToPoint(IntPtr path,IntPtr matrix,double x,double y);
    [DllImport(Graphics)] private static extern void CGPathAddLineToPoint(IntPtr path,IntPtr matrix,double x,double y);
    [DllImport(Graphics)] private static extern void CGPathAddCurveToPoint(IntPtr path,IntPtr matrix,double a,double b,double c,double d,double x,double y);
    [DllImport(Graphics)] private static extern void CGPathCloseSubpath(IntPtr path);
    [DllImport(Graphics)] private static extern void CGPathRelease(IntPtr path);
    private sealed class ShapeState { public IntPtr Layer,Mask; }
    private static readonly ConditionalWeakTable<Window,ShapeState> Shapes=new();

    private static NativeRect Rectangle(IntPtr target,string selector)
    {
        if(RuntimeInformation.ProcessArchitecture==Architecture.X64){FrameX64(out var frame,target,sel_registerName(selector));return frame;}
        return Frame(target,sel_registerName(selector));
    }

    internal static double TopInset(Window window,Avalonia.Platform.Screen screen)
    {
        if(!OperatingSystem.IsMacOS() || window.TryGetPlatformHandle()?.HandleDescriptor!="NSWindow")return 0;
        var screens=Object(objc_getClass("NSScreen"),sel_registerName("screens"));
        double mainHeight=CGDisplayBounds(CGMainDisplayID()).Height;
        for(nuint i=0;i<Count(screens,sel_registerName("count"));i++)
        {
            var item=At(screens,sel_registerName("objectAtIndex:"),i);
            var frame=Rectangle(item,"frame");
            if(Math.Abs(frame.X-screen.Bounds.X)>.5 || Math.Abs(mainHeight-frame.Y-frame.Height-screen.Bounds.Y)>.5)continue;
            var insets=Rectangle(item,"safeAreaInsets");
            return double.IsFinite(insets.X)?Math.Clamp(insets.X,0,128):0;
        }
        return 0;
    }

    internal static nuint WindowNumber(Window window) => window.TryGetPlatformHandle() is {HandleDescriptor:"NSWindow"} handle
        ? Count(handle.Handle,sel_registerName("windowNumber")) : 0;

    internal static void Place(Window window,PixelPoint point,CornerRadius corners)
    {
        if(!OperatingSystem.IsMacOS() || window.TryGetPlatformHandle() is not { HandleDescriptor:"NSWindow" } handle)return;
        Flag(handle.Handle,sel_registerName("setHasShadow:"),false);
        Void(handle.Handle,sel_registerName("invalidateShadow"));
        Level(handle.Handle,sel_registerName("setLevel:"),window.Topmost?3:0);
        ApplyShape(window,corners);
    }

    // The native blur lives behind the Avalonia border and needs its own clip. Clipping only
    // the managed border leaves a rectangular NSVisualEffectView visible outside rounded corners.
    internal static void ApplyShape(Window window,CornerRadius corners)
    {
        if(!OperatingSystem.IsMacOS() || window.TryGetPlatformHandle() is not { HandleDescriptor:"NSWindow" } handle)return;
        // A CALayer mask clips the content, not NSWindow's backing color. Avalonia
        // changes that color when switching blur modes; keep the rounded exterior clear.
        Flag(handle.Handle,sel_registerName("setOpaque:"),false);
        Pointer(handle.Handle,sel_registerName("setBackgroundColor:"),Object(objc_getClass("NSColor"),sel_registerName("clearColor")));
        var view=Object(handle.Handle,sel_registerName("contentView"));
        Flag(view,sel_registerName("setWantsLayer:"),true);
        var layer=Object(view,sel_registerName("layer"));
        if(layer==IntPtr.Zero)return;
        var bounds=Rectangle(layer,"bounds");
        double w=bounds.Width,h=bounds.Height;if(w<=0||h<=0)return;
        var state=Shapes.GetValue(window,static _=>new ShapeState());
        var transaction=objc_getClass("CATransaction");Void(transaction,sel_registerName("begin"));
        Flag(transaction,sel_registerName("setDisableActions:"),true);
        IntPtr path=IntPtr.Zero;
        try
        {
            if(state.Layer!=layer || Object(layer,sel_registerName("mask"))!=state.Mask || state.Mask==IntPtr.Zero)
            {
                state.Mask=Object(objc_getClass("CAShapeLayer"),sel_registerName("layer"));state.Layer=layer;
                Pointer(layer,sel_registerName("setMask:"),state.Mask);
            }
            SetRect(state.Mask,sel_registerName("setFrame:"),new NativeRect{Width=w,Height=h});
            Number(state.Mask,sel_registerName("setContentsScale:"),window.RenderScaling);
            bool flipped=Bool(layer,sel_registerName("isGeometryFlipped"));
            double Clamp(double r)=>Math.Clamp(r,0,Math.Min(w,h)/2);
            double bl=Clamp(flipped?corners.TopLeft:corners.BottomLeft),br=Clamp(flipped?corners.TopRight:corners.BottomRight);
            double tl=Clamp(flipped?corners.BottomLeft:corners.TopLeft),tr=Clamp(flipped?corners.BottomRight:corners.TopRight);
            const double k=.5522847498307936;
            path=CGPathCreateMutable();
            CGPathMoveToPoint(path,IntPtr.Zero,bl,0);CGPathAddLineToPoint(path,IntPtr.Zero,w-br,0);
            CGPathAddCurveToPoint(path,IntPtr.Zero,w-br+k*br,0,w,br-k*br,w,br);
            CGPathAddLineToPoint(path,IntPtr.Zero,w,h-tr);CGPathAddCurveToPoint(path,IntPtr.Zero,w,h-tr+k*tr,w-tr+k*tr,h,w-tr,h);
            CGPathAddLineToPoint(path,IntPtr.Zero,tl,h);CGPathAddCurveToPoint(path,IntPtr.Zero,tl-k*tl,h,0,h-tl+k*tl,0,h-tl);
            CGPathAddLineToPoint(path,IntPtr.Zero,0,bl);CGPathAddCurveToPoint(path,IntPtr.Zero,0,bl-k*bl,bl-k*bl,0,bl,0);
            CGPathCloseSubpath(path);Pointer(state.Mask,sel_registerName("setPath:"),path);
        }
        finally{if(path!=IntPtr.Zero)CGPathRelease(path);Void(transaction,sel_registerName("commit"));}
    }
}
