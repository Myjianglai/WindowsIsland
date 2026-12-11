using System.Globalization;
using System.Runtime.InteropServices;

namespace Island.Mac;

internal sealed record MemorySnapshot(ulong Total, ulong Used, ulong Cached, ulong Free, ulong Wired,
    ulong Compressed, ulong? Swap, int? Pressure, DateTimeOffset SampledAt)
{
    public double UsedPercent => Total > 0 ? 100d * Used / Total : 0;
    public string PressureText => Pressure switch { 1 => "正常", 2 => "偏高", 4 => "较高", _ => "未知" };
    public static string Size(ulong bytes) => bytes == 0 ? "0 B" : bytes >= 1UL << 30
        ? (bytes / (double)(1UL << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GiB"
        : (bytes / (double)(1UL << 20)).ToString("0", CultureInfo.InvariantCulture) + " MiB";

    internal static MemorySnapshot Calculate(ulong total, uint pageSize, ulong freePages, ulong filePages,
        ulong purgeablePages, ulong wiredPages, ulong compressedPages, ulong? swap, int? pressure, DateTimeOffset at)
    {
        if (total == 0 || pageSize == 0) throw new ArgumentOutOfRangeException(nameof(total));
        ulong Bytes(ulong pages) => (ulong)Math.Clamp((double)pages * pageSize, 0, total);
        var free = Bytes(freePages);
        // File-backed and purgeable pages are reclaimable estimates. Speculative pages are already in free_count.
        var cached = Math.Min(total - free, Bytes(filePages > ulong.MaxValue - purgeablePages ? ulong.MaxValue : filePages + purgeablePages));
        return new(total, total - free - cached, cached, free, Bytes(wiredPages), Bytes(compressedPages), swap, pressure, at);
    }
}

/// <summary>Read public Mach/sysctl counters without launching processes on each refresh.</summary>
internal static class MemoryMonitor
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private static readonly Lazy<uint> Host = new(MachHostSelf);
    public static MemorySnapshot Sample()
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        nuint length = sizeof(ulong);
        if (ReadTotal("hw.memsize", out ulong total, ref length, IntPtr.Zero, 0) != 0 || total == 0)
            throw new IOException("无法读取物理内存容量");
        if (HostPageSize(Host.Value, out uint pageSize) != 0) throw new IOException("无法读取内存页大小");
        // Request the public REV1 prefix supported by macOS 14+, not newer OS-specific tail fields.
        uint count = 38;
        var counters = new VmCounters();
        if (HostStatistics(Host.Value, 4, ref counters, ref count) != 0 || count < 38)
            throw new IOException("无法读取实时内存统计");
        length = sizeof(int);
        int? pressure = ReadPressure("kern.memorystatus_vm_pressure_level", out int level, ref length, IntPtr.Zero, 0) == 0 ? level : null;
        length = (nuint)Marshal.SizeOf<SwapUsage>();
        ulong? swap = ReadSwap("vm.swapusage", out var usage, ref length, IntPtr.Zero, 0) == 0 ? usage.Used : null;
        return MemorySnapshot.Calculate(total, pageSize, counters.Free, counters.External, counters.Purgeable,
            counters.Wired, counters.Compressor, swap, pressure, DateTimeOffset.Now);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VmCounters
    {
        public uint Free, Active, Inactive, Wired;
        public ulong ZeroFill, Reactivations, PageIns, PageOuts, Faults, CowFaults, Lookups, Hits, Purges;
        public uint Purgeable, Speculative;
        public ulong Decompressions, Compressions, SwapIns, SwapOuts;
        public uint Compressor, Throttled, External, Internal;
        public ulong Uncompressed, Swapped;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct SwapUsage { public ulong Total, Available, Used; public uint PageSize; public int Encrypted; }
    [DllImport(LibSystem, EntryPoint="mach_host_self")] private static extern uint MachHostSelf();
    [DllImport(LibSystem, EntryPoint="host_page_size")] private static extern int HostPageSize(uint host, out uint size);
    [DllImport(LibSystem, EntryPoint="host_statistics64")] private static extern int HostStatistics(uint host, int flavor, ref VmCounters data, ref uint count);
    [DllImport(LibSystem, EntryPoint="sysctlbyname")] private static extern int ReadTotal(string name, out ulong value, ref nuint size, IntPtr input, nuint inputSize);
    [DllImport(LibSystem, EntryPoint="sysctlbyname")] private static extern int ReadPressure(string name, out int value, ref nuint size, IntPtr input, nuint inputSize);
    [DllImport(LibSystem, EntryPoint="sysctlbyname")] private static extern int ReadSwap(string name, out SwapUsage value, ref nuint size, IntPtr input, nuint inputSize);
}
