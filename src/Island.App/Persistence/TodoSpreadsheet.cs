using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Island.Core.Work;
using ClosedXML.Excel;

namespace Island.App.Persistence;

internal static class TodoSpreadsheet
{
    private static readonly string[] Headers = ["标题", "提醒时间", "每周重复", "完成时间", "ID", "已提醒时间", "URL", "开始时间", "结束时间", "分钟数", "计划日期", "工时明细", "优先级", "颜色", "原计划日期", "项目", "归档", "截止日", "备注", "子任务"];
    private static readonly string[] Days = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];

    public static void Export(string path, IReadOnlyList<TodoItem> items)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("待办");
        for (int i = 0; i < Headers.Length; i++)
            sheet.Cell(1, i + 1).Value = Headers[i];
        var header = sheet.Range(1, 1, 1, Headers.Length);
        header.Style.Font.SetBold();
        header.Style.Fill.SetBackgroundColor(XLColor.LightBlue);
        sheet.SheetView.FreezeRows(1);
        sheet.Column(1).Width = 38;
        sheet.Columns(2, Headers.Length).Width = 34;
        sheet.Column(10).Width = 12;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            int row = i + 2;
            sheet.Cell(row, 1).Value = item.Title;
            sheet.Cell(row, 2).Value = item.Reminder?.ToString("o") ?? "";
            sheet.Cell(row, 3).Value = string.Join("、", Days.Where((day, index) => (item.Weekly & (1 << index)) != 0));
            sheet.Cell(row, 4).Value = item.CompletedAt?.ToString("o") ?? "";
            sheet.Cell(row, 5).Value = item.Id.ToString();
            sheet.Cell(row, 6).Value = item.RemindedAt?.ToString("o") ?? "";
            sheet.Cell(row, 7).Value = item.Url ?? "";
            sheet.Cell(row, 8).Value = item.StartedAt?.ToString("o") ?? "";
            sheet.Cell(row, 9).Value = item.EndedAt?.ToString("o") ?? "";
            if (item.DurationMinutes is { } minutes) sheet.Cell(row, 10).Value = minutes;
            sheet.Cell(row, 11).Value = item.PlannedDay?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            // Export a stopped snapshot: imported work never starts billing automatically.
            sheet.Cell(row, 12).Value = JsonSerializer.Serialize(item.Pause(DateTimeOffset.Now).Sessions);
            sheet.Cell(row, 13).Value = item.Priority ?? "";
            sheet.Cell(row, 14).Value = item.Color ?? "";
            sheet.Cell(row, 15).Value = item.CarriedFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            sheet.Cell(row, 16).Value = item.Project ?? "";
            sheet.Cell(row, 17).Value = item.Archived ? "是" : "";
            sheet.Cell(row, 18).Value = item.Deadline?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            sheet.Cell(row, 19).Value = item.Note ?? "";
            if (item.Subtasks is { Length: > 0 } subtasks)
                sheet.Cell(row, 20).Value = JsonSerializer.Serialize(subtasks);
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".xlsx";
        try
        {
            book.SaveAs(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public static TodoItem[] Import(string path)
    {
        using var input = File.OpenRead(path);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
        {
            if (zip.Entries.Count > 1000 || zip.Entries.Sum(entry => entry.Length) > 64 * 1024 * 1024)
                throw new InvalidDataException("Excel 文件超出允许的大小。");
        }
        input.Position = 0;
        using var book = new XLWorkbook(input);
        var sheet = book.Worksheets.FirstOrDefault() ?? throw new InvalidDataException("文件没有工作表。");
        var columns = sheet.Row(1).CellsUsed()
            .Where(cell => !cell.HasFormula && Headers.Contains(cell.GetString().Trim()))
            .GroupBy(cell => cell.GetString().Trim()).ToDictionary(group => group.Key, group => group.First().Address.ColumnNumber);
        if (!columns.ContainsKey(Headers[0]))
            throw new InvalidDataException("第一行需要有「标题」列。可先导出一份模板。");
        var items = new List<TodoItem>();
        foreach (var row in sheet.RowsUsed().Where(row => row.RowNumber() > 1))
        {
            if (items.Count >= 10000) throw new InvalidDataException("一次最多导入 10000 项。");
            IXLCell? Cell(int index)
            {
                if (!columns.TryGetValue(Headers[index], out int col)) return null;
                var cell = row.Cell(col);
                if (cell.HasFormula) throw new InvalidDataException($"第 {row.RowNumber()} 行的待办字段需要填写实际值。");
                return cell;
            }
            var title = Cell(0)?.GetString().Trim();
            if (string.IsNullOrWhiteSpace(title)) continue;
            var days = (Cell(2)?.GetString() ?? "").Split(['、', ',', '，', ' '],
                StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            int weekly = 0;
            foreach (var day in days)
            {
                int index = Array.IndexOf(Days, day);
                if (index < 0) throw new InvalidDataException($"第 {row.RowNumber()} 行的重复日应填写周一、周二等。");
                weekly |= 1 << index;
            }
            var reminder = Date(Cell(1), row.RowNumber());
            if (weekly != 0 && reminder is null)
                throw new InvalidDataException($"第 {row.RowNumber()} 行设置了重复日，请填写提醒时间。");
            var completed = Date(Cell(3), row.RowNumber());
            var id = Guid.TryParse(Cell(4)?.GetString(), out var value) && value != Guid.Empty ? value : Guid.NewGuid();
            items.Add(new TodoItem(id, title, reminder, weekly, completed, Date(Cell(5), row.RowNumber()),
                Cell(6)?.GetString().Trim() is { Length: > 0 } url ? url : null,
                Date(Cell(7), row.RowNumber()), Date(Cell(8), row.RowNumber()),
                Date(Cell(10), row.RowNumber()) is { } planned ? DateOnly.FromDateTime(planned.DateTime) : null,
                Cell(12)?.GetString() is { Length: > 0 } priority ? priority : null,
                Cell(13)?.GetString() is { Length: > 0 } color ? color : null,
                ReadSessions(Cell(11), row.RowNumber()),
                CarriedFrom: Date(Cell(14), row.RowNumber()) is { } origin ? DateOnly.FromDateTime(origin.DateTime) : null,
                Project: Cell(15)?.GetString().Trim() is { Length: > 0 } project ? project : null,
                Archived: completed.HasValue && weekly == 0 && Cell(16)?.GetString().Trim() == "是",
                Deadline: Date(Cell(17), row.RowNumber()) is { } due ? DateOnly.FromDateTime(due.DateTime) : null,
                Note: Cell(18)?.GetString() is { Length: > 0 } note ? note : null,
                Subtasks: ReadSubtasks(Cell(19), row.RowNumber())));
        }
        return items.Select(item => item.IsTiming ? item.Pause(item.StartedAt ?? DateTimeOffset.Now) : item).ToArray();
    }

    public static TodoItem[] Merge(IReadOnlyList<TodoItem> existing, IReadOnlyList<TodoItem> imported)
    {
        var ids = existing.Select(item => item.Id).ToHashSet();
        var tasks = existing.Select(Identity).ToHashSet();
        return existing.Concat(imported.Where(item => ids.Add(item.Id) && tasks.Add(Identity(item)))).ToArray();
    }

    private static (string Title, DateTimeOffset? Reminder, int Weekly, DateTimeOffset? Completed, string? Url, DateOnly? Day, string? Project) Identity(TodoItem item) =>
        (item.Title, item.Reminder, item.Weekly, item.CompletedAt, item.Url, item.PlannedDay, item.Project?.ToUpperInvariant());

    private static WorkSession[]? ReadSessions(IXLCell? cell, int row)
    {
        if (cell is null || cell.IsEmpty()) return null;
        try
        {
            var sessions = JsonSerializer.Deserialize<WorkSession[]>(cell.GetString());
            if (sessions is null || sessions.Length > 10000 || sessions.Any(session =>
                session is null || session.End is null || session.End < session.Start))
                throw new InvalidDataException($"第 {row} 行的工时明细无效，应包含已结束的时间段。");
            var ordered = sessions.OrderBy(session => session.Start).ToArray();
            for (int i = 1; i < ordered.Length; i++)
                if (ordered[i].Start < ordered[i - 1].End)
                    throw new InvalidDataException($"第 {row} 行的工时明细有重叠。");
            return ordered;
        }
        catch (JsonException) { throw new InvalidDataException($"第 {row} 行的工时明细格式无效。"); }
    }

    private static TodoSubtask[]? ReadSubtasks(IXLCell? cell, int row)
    {
        if (cell is null || cell.IsEmpty()) return null;
        try
        {
            var tasks = JsonSerializer.Deserialize<TodoSubtask[]>(cell.GetString());
            if (tasks is not null && tasks.All(task => task is not null && task.Id != Guid.Empty &&
                !string.IsNullOrWhiteSpace(task.Title)) && tasks.Select(task => task.Id).Distinct().Count() == tasks.Length)
                return tasks;
        }
        catch (JsonException) { }
        throw new InvalidDataException($"第 {row} 行的子任务格式无效。");
    }

    private static DateTimeOffset? Date(IXLCell? cell, int row)
    {
        if (cell is null || cell.IsEmpty()) return null;
        if (cell.DataType == XLDataType.DateTime)
        {
            var date = cell.GetDateTime();
            if (!TimeZoneInfo.Local.IsInvalidTime(date)) return new DateTimeOffset(date);
        }
        else if (DateTimeOffset.TryParse(cell.GetString(), CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var time))
            return time;
        throw new InvalidDataException($"第 {row} 行的时间格式无效，请使用日期和时间。");
    }
}
