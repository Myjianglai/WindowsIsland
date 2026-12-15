using HidSharp;
using Island.App.Providers;
using Island.Core.Events;

namespace Island.Mac;

internal static class MacLogitech
{
    public static async Task<List<DeviceBattery>> ReadAsync()
    {
        var batteries = new List<DeviceBattery>();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(24));
        foreach (var receiver in DeviceList.Local.GetHidDevices(0x046D))
        {
            if (receiver.ProductID is not (0xC548 or 0xC52B or 0xC532)) continue;
            int input = receiver.GetMaxInputReportLength(), output = receiver.GetMaxOutputReportLength();
            if (input < 20 || output < 20 || !receiver.GetReportDescriptor().OutputReports.Any(report => report.ReportID == 0x11)) continue;
            if (!receiver.TryOpen(out var stream)) continue;
            using (stream)
            {
                stream.ReadTimeout = stream.WriteTimeout = 1200;
                var kind = receiver.ProductID == 0xC548 ? "Logi Bolt" : "Logitech Unifying";
                try { await LogitechBattery.ReadReceiver(stream, input, 20, kind, batteries, limit.Token); }
                catch (OperationCanceledException) when (limit.IsCancellationRequested) { break; }
            }
        }
        return batteries;
    }
}
