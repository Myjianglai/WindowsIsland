using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Island.Core.Events;
using Microsoft.Win32.SafeHandles;

namespace Island.App.Providers;

internal static partial class LogitechBattery
{
    public static async Task<List<DeviceBattery>> ReadAsync(CancellationToken token)
    {
        var devices = new List<DeviceBattery>();
        var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in ReceiverPaths())
        {
            using var handle = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out var preparsed)) continue;
            Caps caps;
            try { if (HidP_GetCaps(preparsed, out caps) < 0) continue; }
            finally { HidD_FreePreparsedData(preparsed); }
            if (caps.UsagePage != 0xFF00 || caps.Usage != 2 || caps.Input < 20 || caps.Output < 20) continue;
            string kind = path.Contains("pid_c548", StringComparison.OrdinalIgnoreCase) ? "Logi Bolt 接收器" : "罗技 Unifying 接收器";
            if (!touched.Add(kind)) continue;
            using var io = new FileStream(handle, FileAccess.ReadWrite, 1, isAsync: true);
            await ReadReceiver(io, caps.Input, caps.Output, kind, devices, token);
        }
        return devices;
    }

    private static IEnumerable<string> ReceiverPaths()
    {
        HidD_GetHidGuid(out Guid hid);
        var devices = SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (devices == new IntPtr(-1)) yield break;
        try
        {
            for (uint index = 0; ; index++)
            {
                var item = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref hid, index, ref item)) break;
                SetupDiGetDeviceInterfaceDetail(devices, ref item, IntPtr.Zero, 0, out int bytes, IntPtr.Zero);
                if (bytes <= 8 || bytes > 16384) continue;
                var detail = Marshal.AllocHGlobal(bytes);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(devices, ref item, detail, bytes, out _, IntPtr.Zero)) continue;
                    string? path = Marshal.PtrToStringUni(detail + 4);
                    if (path is not null && (path.Contains("vid_046d&pid_c548", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("vid_046d&pid_c52b", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("vid_046d&pid_c532", StringComparison.OrdinalIgnoreCase))) yield return path;
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(devices); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InterfaceData { public int Size; public Guid Class; public uint Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Caps { public ushort Usage, UsagePage, Input, Output; }
    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr data, out Caps caps);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr window, int flags);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, uint index, ref InterfaceData item);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData item, IntPtr detail, int detailSize,
        out int required, IntPtr info);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string path, uint access, int share, IntPtr security, int mode, uint flags, IntPtr template);
}
