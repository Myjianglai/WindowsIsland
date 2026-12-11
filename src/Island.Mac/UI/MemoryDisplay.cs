using Avalonia.Controls;
using Avalonia.Media;

namespace Island.Mac;

internal sealed partial class IslandWindow
{
    private MemorySnapshot? _memorySnapshot;
    private TextBlock _memoryDetails = Muted("等待采样", 10);
    private TextBlock _memoryHealth = Muted("", 11);

    private void RefreshMemory()
    {
        try { _memorySnapshot = MemoryMonitor.Sample(); ApplyMemorySnapshot(); }
        catch (Exception error) when (error is IOException or PlatformNotSupportedException)
        {
            _memoryValue.Text = "暂不可用";
            _homeMemory.Text = "—";
            _memoryDetails.Text = _memorySnapshot is { } previous ? $"上次成功 {previous.SampledAt:HH:mm:ss}" : "内存读取失败";
            _memoryHealth.Text = "等待下次采样";
        }
    }

    private void ApplyMemorySnapshot()
    {
        if (_memorySnapshot is not { } sample) return;
        _memoryValue.FontSize = 20;
        _memoryValue.Text = $"{sample.Used / (double)(1UL << 30):0.0} / {sample.Total / (double)(1UL << 30):0} GiB";
        _memoryDetails.Text = $"已用估算 {sample.UsedPercent:0.0}%\n可回收缓存 {MemorySnapshot.Size(sample.Cached)}\n压缩 {MemorySnapshot.Size(sample.Compressed)}";
        _memoryHealth.Text = $"压力{sample.PressureText} · 交换 {(sample.Swap is { } swap ? MemorySnapshot.Size(swap) : "未知")}\n{sample.SampledAt:HH:mm:ss} 更新";
        _memoryHealth.Foreground = new SolidColorBrush(Color.Parse(sample.Pressure switch { 1 => "#60C989", 2 => "#E9C858", 4 => "#F36575", _ => "#A5A8B1" }));
        _homeMemory.Text = $"{sample.UsedPercent:0.0}%";
        ToolTip.SetTip(_memoryValue, "已用估算 = 总内存 − 空闲页 − 可回收缓存。缓存包含文件页和可清除页，可能与活动监视器口径略有差异；每秒读取系统计数。");
    }
}
