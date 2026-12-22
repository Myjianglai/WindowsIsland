using System.Runtime.InteropServices;

namespace Island.Mac;

internal static class MacDisplayReadiness
{
    [DllImport("/System/Library/Frameworks/CoreVideo.framework/CoreVideo")]
    private static extern int CVDisplayLinkCreateWithActiveCGDisplays(out IntPtr link);
    [DllImport("/System/Library/Frameworks/CoreVideo.framework/CoreVideo")]
    private static extern void CVDisplayLinkRelease(IntPtr link);

    internal static bool WaitFor(Func<bool> probe, Action pause, int attempts)
    {
        for(int i=0;i<attempts;i++)
        {
            if(probe())return true;
            if(i+1<attempts)pause();
        }
        return false;
    }

    internal static bool Wait() => !OperatingSystem.IsMacOS() || WaitFor(() =>
    {
        int status=CVDisplayLinkCreateWithActiveCGDisplays(out var link);
        if(link!=IntPtr.Zero)CVDisplayLinkRelease(link);
        return status==0;
    },()=>Thread.Sleep(100),30);
}
