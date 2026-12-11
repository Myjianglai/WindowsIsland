using Island.App.Persistence;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Island.Mac;

internal sealed record ProcessSortPreferences(ProcessSortField Field = ProcessSortField.Cpu, bool Descending = true);

internal sealed partial class IslandWindow
{
    private readonly ProcessMonitor _processMonitor = new();
    private ProcessUsage[] _processSnapshot = [];
    private ProcessSortPreferences _processSort = Load<ProcessSortPreferences>("process-sort.json") ?? new();
    private Button? _processCpuSort, _processMemorySort;
    private TextBlock? _processSortCaption;

    private Control ProcessTableHeader()
    {
        var grid = ProcessColumns(); grid.Margin = new Thickness(8, 0, 8, 0);
        var name = Muted("进程", 12); name.Margin = new Thickness(8, 0, 0, 0); grid.Children.Add(name);
        _processCpuSort = Flat("", () => ChangeProcessSort(ProcessSortField.Cpu));
        _processMemorySort = Flat("", () => ChangeProcessSort(ProcessSortField.Memory));
        ToolTip.SetTip(_processCpuSort, "占整机 CPU 的比例，100% 表示全部逻辑核心满载；点击切换升序 / 降序。");
        ToolTip.SetTip(_processMemorySort, "常驻物理内存 RSS，与活动监视器的内存口径可能不同；点击切换升序 / 降序。");
        Grid.SetColumn(_processCpuSort, 1); grid.Children.Add(_processCpuSort);
        Grid.SetColumn(_processMemorySort, 2); grid.Children.Add(_processMemorySort);
        _processCpuSort.HorizontalAlignment = _processMemorySort.HorizontalAlignment = HorizontalAlignment.Stretch;
        _processCpuSort.HorizontalContentAlignment = _processMemorySort.HorizontalContentAlignment = HorizontalAlignment.Right;
        return grid;
    }

    private static Grid ProcessColumns() => new() { ColumnDefinitions = new ColumnDefinitions("*,110,112") };

    private void ChangeProcessSort(ProcessSortField field)
    {
        _processSort = _processSort.Field == field ? _processSort with { Descending = !_processSort.Descending }
            : new ProcessSortPreferences(field, true);
        RenderProcesses();
        try { LocalDataStore.WriteProtected("process-sort.json", _processSort); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ReportError(error); }
    }

    private void RenderProcesses()
    {
        string Arrow(ProcessSortField field) => _processSort.Field == field ? _processSort.Descending ? " ↓" : " ↑" : "";
        if (_processCpuSort is not null)
        {
            _processCpuSort.Content = "CPU（整机）" + Arrow(ProcessSortField.Cpu);
            _processCpuSort.Classes.Set("selected", _processSort.Field == ProcessSortField.Cpu);
        }
        if (_processMemorySort is not null)
        {
            _processMemorySort.Content = "内存（RSS）" + Arrow(ProcessSortField.Memory);
            _processMemorySort.Classes.Set("selected", _processSort.Field == ProcessSortField.Memory);
        }
        if (_processSortCaption is not null)
            _processSortCaption.Text = $"{(_processSort.Field == ProcessSortField.Cpu ? "CPU" : "内存")} · {(_processSort.Descending ? "从高到低" : "从低到高")} · 前 8 项";
        _processRows.Children.Clear();
        foreach (var process in ProcessMonitor.Rank(_processSnapshot, _processSort.Field, _processSort.Descending))
        {
            var grid = ProcessColumns();
            var name = Text(process.Name); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(name, $"{process.Name} · PID {process.Id}"); grid.Children.Add(name);
            var cpu = Muted(process.Cpu is { } usage ? $"{usage:0.0}%" : "—");
            var memory = Muted(ProcessMonitor.FormatMemory(process.ResidentBytes));
            cpu.HorizontalAlignment = memory.HorizontalAlignment = HorizontalAlignment.Right;
            cpu.TextWrapping = memory.TextWrapping = TextWrapping.NoWrap;
            Grid.SetColumn(cpu, 1); grid.Children.Add(cpu); Grid.SetColumn(memory, 2); grid.Children.Add(memory);
            _processRows.Children.Add(Card(grid, outline: true));
        }
        if (_processSnapshot.Length == 0) _processRows.Children.Add(Muted("正在读取进程，CPU 需两次采样后显示。"));
    }
}
