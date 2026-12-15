using Island.App.Persistence;
using Island.Core.Work;
using System.Text.Json;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
    Console.WriteLine($"PASS {name}");
}
var start = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(8));
var task = new TodoItem(Guid.NewGuid(), "任务 A", null, 0);
var measured = task.Begin(start).Pause(start.AddMinutes(10)).Begin(start.AddMinutes(30)).Pause(start.AddMinutes(45));
Check(measured.Elapsed(start.AddHours(2)) == TimeSpan.FromMinutes(25), "暂停期间不计时，继续后累计");
Check(measured.Sessions.Length == 2, "保留每段工时");
Check(task.Begin(start).Begin(start.AddMinutes(1)).Sessions.Length == 1, "重复开始不覆盖或新增时间段");
Check(task.Begin(start).Pause(start.AddMinutes(-1)).Elapsed(start) == TimeSpan.Zero, "时钟回退不产生负数");
var legacy = task with { StartedAt = start, EndedAt = start.AddMinutes(35) };
Check(legacy.Elapsed(start) == TimeSpan.FromMinutes(35), "旧单段工时兼容");
Check(legacy.Begin(start.AddHours(1)).Pause(start.AddHours(2)).Elapsed(start) == TimeSpan.FromMinutes(95), "旧数据继续计时保留原工时");
var zone = TimeZoneInfo.CreateCustomTimeZone("Test+8", TimeSpan.FromHours(8), "Test+8", "Test+8");
// Explicit offsets keep these tests independent of the host timezone.
WorkSession[] midnight = [new(new DateTimeOffset(2026,12,7,23,30,0,TimeSpan.FromHours(8)), new DateTimeOffset(2026,12,8,0,30,0,TimeSpan.FromHours(8)))];
Check(WorkTime.OnDay(midnight, new DateOnly(2026,12,7), start, zone) == TimeSpan.FromMinutes(30), "跨午夜前一天汇总");
Check(WorkTime.OnDay(midnight, new DateOnly(2026,12,8), start, zone) == TimeSpan.FromMinutes(30), "跨午夜后一天汇总");
var ny = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
WorkSession[] dst = [new(new DateTimeOffset(2026,3,8,0,0,0,TimeSpan.FromHours(-5)), new DateTimeOffset(2026,3,9,0,0,0,TimeSpan.FromHours(-4)))];
Check(WorkTime.OnDay(dst, new DateOnly(2026,3,8), start, ny) == TimeSpan.FromHours(23), "夏令时按实际时长计费");
Check(WorkTime.Format(TimeSpan.FromHours(25.5)) == "25:30:00", "超过24小时正确显示");
var store = new TodoStore("test");
var taskB = task with { Id = Guid.NewGuid(), Title = "任务 B" };
Check(store.Save([task, taskB]), "保存待办");
Check(store.ToggleTimer(task.Id, start) && store.ToggleTimer(taskB.Id, start.AddMinutes(10)), "切换任务");
Check(store.Items.Count(item => item.IsTiming) == 1 && store.Items[0].Elapsed(start.AddHours(1)) == TimeSpan.FromMinutes(10), "切换时自动暂停其他任务");
LocalDataStore.FailWrites = true;
var snapshot = store.Items;
Check(!store.ToggleTimer(task.Id, start.AddMinutes(11)) && ReferenceEquals(snapshot, store.Items), "写入失败不改变计时状态");
LocalDataStore.FailWrites = false;
Check(store.Tick(start.AddMinutes(10).AddSeconds(15)), "保存心跳");
LocalDataStore.FailWrites = true;
var failedRecovery = new TodoStore("test");
Check(!failedRecovery.Items.Any(item => item.IsTiming), "恢复写入失败仍保持暂停");
LocalDataStore.FailWrites = false;
var recovered = new TodoStore("test");
Check(!recovered.Items.Any(item => item.IsTiming) && recovered.Items[1].Elapsed(start.AddHours(2)) == TimeSpan.FromSeconds(15), "重启只恢复到最后心跳并暂停");
store.Tick(start.AddHours(3));
Check(!store.Items.Any(item => item.IsTiming) && store.Items[1].Elapsed(start.AddHours(3)) == TimeSpan.FromSeconds(15), "休眠间隔不计入工时");
store.ToggleTimer(taskB.Id, start.AddHours(4));
store.Tick(start.AddHours(3));
Check(!store.Items.Any(item => item.IsTiming), "心跳时钟回退自动暂停");
var now = DateTimeOffset.Now;
store.ToggleTimer(task.Id, now.AddMinutes(-5));
store.Save(store.Items.Select(item => item.Id == task.Id ? item with { CompletedAt = now } : item).ToArray());
Check(!store.Items[0].IsTiming && store.Items[0].Elapsed(now).TotalMinutes >= 15, "完成自动停止并保留累计工时");
Check(!store.ToggleTimer(task.Id, now), "已完成任务不能直接开始计时");
store.ToggleTimer(taskB.Id, start);
store.StopTimers(start.AddHours(2));
Check(!store.Items.Any(item => item.IsTiming) && store.Items[1].Sessions.Last().End == start,
    "休眠后立即退出不计入离线时间");
var previewStore = new TodoStore("merged-preview");
var yesterday = DateOnly.FromDateTime(now.LocalDateTime).AddDays(-1);
var overdue = task with { PlannedDay = yesterday };
var baselineDay = yesterday.AddDays(1);
var carried = overdue.CarryTo(baselineDay).CarryTo(baselineDay.AddDays(2));
Check(carried.PlannedDay == baselineDay.AddDays(2) && carried.CarriedFrom == yesterday,
    "多次顺延保留最初计划日期");
var planned = overdue with { PlannedDay = baselineDay.AddDays(3) };
Check(planned.NextPlannedDay(baselineDay) == baselineDay.AddDays(3) &&
      (planned with { CompletedAt = now }).NextPlannedDay(baselineDay) is null,
    "计划列表保留未来未完成任务");
var recurring = task with { Reminder = new DateTimeOffset(baselineDay.ToDateTime(TimeOnly.MinValue)),
    Weekly = 1 << (int)baselineDay.DayOfWeek };
Check(recurring.NextPlannedDay(baselineDay) == baselineDay.AddDays(7), "每周重复计算下一次计划日");
var withDeadline = planned with { Deadline = baselineDay };
Check(!withDeadline.DeadlinePassed(baselineDay) && withDeadline.DeadlinePassed(baselineDay.AddDays(1)) &&
      withDeadline.ScheduledDay(baselineDay) == planned.ScheduledDay(baselineDay) && !withDeadline.IsDue(now),
    "截止日独立于计划日期和提醒，当天不算超期");
Check(!(overdue with { Archived = true, CompletedAt = now }).AppearsOn(yesterday, baselineDay, false),
    "归档任务从活跃待办移出");
NotesStore.Save("原笔记内容");
var migratedNotes = NotesStore.LoadCollection();
Check(migratedNotes.Length == 1 && migratedNotes[0].Text == "原笔记内容" &&
      NotesStore.LoadCollection()[0].Id == migratedNotes[0].Id, "旧笔记迁移后保留内容且不重复导入");
NotesStore.SaveCollection([migratedNotes[0] with { Pinned = true }, new(Guid.NewGuid(), "第二条", "内容", now)]);
Check(NotesStore.LoadCollection() is [{ Pinned: true }, { Title: "第二条" }], "多条笔记与置顶状态可读回");
NotesStore.SaveCollection([]);
Check(NotesStore.LoadCollection().Length == 0, "删除全部笔记后不会重新导入旧笔记");
previewStore.Save([overdue]);
Check(previewStore.GetPreview(now, false) is null && previewStore.GetPreview(now, true)?.Text.Contains("1") == true,
    "今日预览遵守未完成顺延开关");
previewStore.ToggleTimer(overdue.Id, now);
Check(previewStore.GetPreview(now, false)?.Text.StartsWith("计时") == true,
    "即使关闭顺延，当前实际计时仍优先展示");
var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");
try
{
    TodoSubtask[] steps = [new(Guid.NewGuid(), "检查结果", true), new(Guid.NewGuid(), "记录结果")];
    TodoSpreadsheet.Export(file, [measured with { Priority = "高优先级", Color = "红色", CarriedFrom = yesterday,
        Project = "交付", Archived = true, CompletedAt = now, Deadline = baselineDay, Note = "第一行\n第二行", Subtasks = steps }, legacy]);
    var imported = TodoSpreadsheet.Import(file);
    Check(imported[0].Sessions.Length == 2 && imported[0].Elapsed(start) == TimeSpan.FromMinutes(25), "Excel 往返保留分段累计工时");
    Check(imported[0].Priority == "高优先级" && imported[0].Color == "红色", "Excel 保留优先级与颜色");
    Check(imported[0].CarriedFrom == yesterday && imported[1].CarriedFrom is null, "Excel 保留顺延前日期并兼容空值");
    Check(imported[0].Project == "交付" && imported[0].Archived && imported[1].Project is null, "Excel 保留项目与归档状态");
    Check(imported[0].Deadline == baselineDay && imported[0].Note == "第一行\n第二行" &&
          imported[0].Subtasks?.SequenceEqual(steps) == true && imported[1].Subtasks is null,
        "Excel 保留截止日、备注与子任务状态，并兼容原有记录");
    Check(imported[1].Elapsed(start) == TimeSpan.FromMinutes(35), "Excel 旧单段数据兼容");
    TodoSpreadsheet.Export(file, [task.Begin(now.AddMinutes(-1))]);
    Check(!TodoSpreadsheet.Import(file)[0].IsTiming, "Excel 导入不会启动计时");
    using (var book = new ClosedXML.Excel.XLWorkbook(file))
    {
        book.Worksheet(1).Cell(2,12).Value = "invalid json";
        book.Save();
    }
    bool rejected = false;
    try { TodoSpreadsheet.Import(file); } catch (InvalidDataException) { rejected = true; }
    Check(rejected, "拒绝损坏的工时明细");
}
finally { File.Delete(file); }
Console.WriteLine($"{checks} checks passed.");

namespace Island.App.Persistence
{
    // Isolated serialized storage: no test reads or writes the user's real todo file.
    internal static class LocalDataStore
    {
        private static readonly Dictionary<string, byte[]> Files = [];
        public static string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), $"island-test-{Guid.NewGuid()}");
        public static bool FailWrites;
        public static T? ReadProtected<T>(string file) => Files.TryGetValue(file, out var bytes) ? JsonSerializer.Deserialize<T>(bytes) : default;
        public static void WriteProtected<T>(string file, T value)
        {
            if (FailWrites) throw new IOException("simulated write failure");
            Files[file] = JsonSerializer.SerializeToUtf8Bytes(value);
        }
    }
}
