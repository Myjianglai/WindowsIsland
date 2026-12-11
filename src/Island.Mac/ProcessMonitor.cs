using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Island.Mac;

internal enum ProcessSortField { Cpu, Memory }
internal sealed record ProcessReading(int Id, string Name, DateTime? StartedAt, TimeSpan? CpuTime, long ResidentBytes);
internal sealed record ProcessUsage(int Id, string Name, double? Cpu, long ResidentBytes);

/// <summary>Two-sample CPU usage, normalized to the whole machine like the Windows provider.</summary>
internal sealed class ProcessMonitor
{
    private Dictionary<int, ProcessReading> _previous = [];
    private long? _sampledAt;

    public ProcessUsage[] Sample()
    {
        var readings = new List<ProcessReading>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == 0) continue;
                    string name = process.ProcessName;
                    long memory = process.WorkingSet64;
                    TimeSpan? cpu = null;
                    DateTime? started = null;
                    try { started = process.StartTime; cpu = process.TotalProcessorTime; }
                    catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException) { }
                    readings.Add(new(process.Id, name, started, cpu, memory));
                }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        long now = Stopwatch.GetTimestamp();
        TimeSpan elapsed = _sampledAt is { } previous ? Stopwatch.GetElapsedTime(previous, now) : TimeSpan.Zero;
        var result = Calculate(_previous, readings, elapsed, Environment.ProcessorCount);
        _previous = readings.ToDictionary(reading => reading.Id);
        _sampledAt = now;
        return result;
    }

    internal static ProcessUsage[] Calculate(IReadOnlyDictionary<int, ProcessReading> previous,
        IEnumerable<ProcessReading> current, TimeSpan elapsed, int processors) => current.Select(reading =>
    {
        double? usage = null;
        if (elapsed > TimeSpan.Zero && processors > 0 && reading.StartedAt is not null && reading.CpuTime is { } cpu
            && previous.TryGetValue(reading.Id, out var prior) && prior.Name == reading.Name
            && prior.StartedAt == reading.StartedAt && prior.CpuTime is { } old && cpu >= old)
            usage = Math.Clamp((cpu - old).TotalSeconds * 100 / (elapsed.TotalSeconds * processors), 0, 100);
        return new ProcessUsage(reading.Id, reading.Name, usage, Math.Max(0, reading.ResidentBytes));
    }).ToArray();

    internal static ProcessUsage[] Rank(IEnumerable<ProcessUsage> processes, ProcessSortField field, bool descending, int count = 8)
    {
        // Unknown CPU readings stay at the end in both directions, never masquerading as 0%.
        var rows = processes.OrderBy(reading => field == ProcessSortField.Cpu && reading.Cpu is null);
        var ranked = field == ProcessSortField.Cpu
            ? descending ? rows.ThenByDescending(reading => reading.Cpu) : rows.ThenBy(reading => reading.Cpu)
            : descending ? rows.ThenByDescending(reading => reading.ResidentBytes) : rows.ThenBy(reading => reading.ResidentBytes);
        return ranked.ThenBy(reading => reading.Name, StringComparer.OrdinalIgnoreCase).ThenBy(reading => reading.Id).Take(count).ToArray();
    }

    internal static string FormatMemory(long bytes) => bytes >= 1024L * 1024 * 1024
        ? (bytes / (1024d * 1024 * 1024)).ToString("0.00", CultureInfo.InvariantCulture) + " GiB"
        : (Math.Max(0, bytes) / (1024d * 1024)).ToString("0", CultureInfo.InvariantCulture) + " MiB";
}
