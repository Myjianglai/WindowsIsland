using System;
using System.Linq;
using ClosedXML.Excel;

namespace Island.App.Providers;

internal static class JiraMonthlyWorkbook
{
    internal static void Write(string file, string person, DateTime start, DateTime end,
        MonthlyWorkStandard standard, JiraMonthlyHoursRow[] rows)
    {
        var rate = standard.Completion(rows.Sum(row => row.Total))?.ToString("0.0%") ?? "—";
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("工时明细");
        sheet.Cell(1,1).Value = $"Jira 工时报表   ·   {person}   ·   {start:yyyy/MM/dd} 至 {end:yyyy/MM/dd}";
        sheet.Range("A1:I1").Merge().Style.Font.SetBold().Font.SetFontSize(15);
        sheet.Row(1).Height = 30;
        sheet.Cell(2,1).Value = $"工作日 {standard.Days} 天     每日 {standard.DailyHours} h     目标 {standard.Target} h     合计 {rows.Sum(row => row.Total):0.##} h     达成率 {rate}";
        sheet.Range("A2:I2").Merge();
        string[] titles = ["单号","类型","主题","状态","开发 (h)","设计 (h)","测试 (h)","合计 (h)","占比"];
        for (int i=0;i<titles.Length;i++) sheet.Cell(4,i+1).Value = titles[i];
        int n=4;
        foreach (var row in rows)
        {
            n++;
            sheet.Cell(n,1).Value=row.Key;
            sheet.Cell(n,2).Value=row.Type;
            sheet.Cell(n,3).Value=row.Summary;
            sheet.Cell(n,4).Value=row.Status;
            if (row.Development is decimal dev) sheet.Cell(n,5).Value=dev;
            if (row.Design is decimal design) sheet.Cell(n,6).Value=design;
            if (row.Test is decimal test) sheet.Cell(n,7).Value=test;
            sheet.Cell(n,8).Value=row.Total;
            sheet.Cell(n,9).Value=row.Share;
        }
        if (rows.Length > 0)
        {
            sheet.Cell(3,1).Value = $"计入合计：{rows[0].Included.Description}";
            sheet.Range("A3:I3").Merge();
        }
        sheet.Range(4,1,n,9).CreateTable();
        sheet.Columns(1,9).Width=16;
        sheet.Column(3).Width=60;
        sheet.Column(3).Style.Alignment.WrapText=true;
        sheet.Column(9).Style.NumberFormat.Format="0.0%";
        sheet.SheetView.FreezeRows(4);
        book.SaveAs(file);
    }
}
