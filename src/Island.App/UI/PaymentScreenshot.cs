using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Island.App.UI;

internal static class PaymentScreenshot
{
    internal record struct Line(string Text, double X, double CenterY, double Height);

    // null means this is not a payment page. Zero requests another OCR pass or manual review.
    internal static decimal? Read(IEnumerable<Line> lines, out bool review)
    {
        review = false;
        var ordered = lines.OrderBy(l => l.CenterY).ToArray();
        if (ordered.Length == 0) return null;
        var rows = new List<Line>();
        // Windows OCR often returns separate columns, with labels far from their values in result.Text.
        for (int i = 0; i < ordered.Length;)
        {
            var first = ordered[i++];
            int start = i - 1;
            while (i < ordered.Length && ordered[i].CenterY - first.CenterY < first.Height * .45) i++;
            var parts = ordered[start..i];
            var text = string.Concat(parts.OrderBy(l => l.X).Select(l => l.Text)).Normalize(System.Text.NormalizationForm.FormKC);
            text = Regex.Replace(text, @"\s", "").Replace('·', '.').Replace('。', '.');
            rows.Add(first with { Text = text, Height = parts.Max(l => l.Height) });
        }

        var page = string.Join("\n", rows.Select(l => l.Text));
        if (page.Contains("价税合计") || page.Contains("发票号码")) return null;
        if (Regex.IsMatch(page, "支付失败|交易关闭|待付款|已全额退款|已退款|退款成功|已退还|转账失败|付款失败|交易失败"))
        {
            review = true;
            return 0;
        }
        if (!Regex.IsMatch(page, "支付|付款|账单详情|交易成功|交易时间|交易金额|转账|已收款|已收钱|扣款|实付|消费|余额|人民币入账|Paidsuccessfully|AmountPaid|TotalPaid", RegexOptions.IgnoreCase))
            return null;

        bool foreign = Regex.IsMatch(page, @"USD|\$|EUR|€|GBP|£|JPY|日元|HKD|港币", RegexOptions.IgnoreCase);
        var bodyHeight = rows.Select(l => l.Height).Order().ElementAt((rows.Count - 1) / 2);
        var candidates = new List<(int Rank, decimal Amount)>();
        foreach (var row in rows)
        {
            var match = Regex.Match(row.Text,
                @"^(?<label>实际支付|实际付款|实付金额|实付款|实付|人民币入账|人民币金额|扣款金额|付款金额|支付金额|转账金额|交易金额|消费金额|支付成功|付款成功|交易成功|AmountPaid|TotalPaid)?[:：]?" +
                @"(?<currency>人民币|CNY|RMB|¥)?(?<minus>[-一−—–])?(?<currency>人民币|CNY|RMB|¥)?(?<amount>(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]{1,8})(?:[.,][0-9]{1,2})?)(?<unit>元|CNY|RMB)?[?]?$",
                RegexOptions.IgnoreCase);
            if (!match.Success) continue;
            var label = match.Groups["label"].Value;
            bool yuan = match.Groups["currency"].Success || match.Groups["unit"].Success || label.StartsWith("人民币");
            bool debit = match.Groups["minus"].Success;
            bool prominent = row.Height >= bodyHeight * 1.2;
            if (foreign && !yuan) continue;
            if (foreign && match.Groups["currency"].Value == "¥" && !debit && !page.Contains("原交易金额") && !label.StartsWith("人民币")) continue;
            var value = match.Groups["amount"].Value;
            value = Regex.Replace(value, @",(?=[0-9]{1,2}$)", ".");
            value = value.Replace(",", "");
            if (label == "" && !yuan && (!value.Contains('.') || (!debit && !prominent))) continue;
            if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount >= 100000000) continue;

            int rank = Regex.IsMatch(label, "^(实|人民币|扣款|AmountPaid|TotalPaid)", RegexOptions.IgnoreCase) ? 4
                : prominent ? 3 : label != "" ? 2 : 1;
            candidates.Add((rank, amount));
        }
        if (candidates.Count == 0) return 0;
        var top = candidates.Max(x => x.Rank);
        var amounts = candidates.Where(x => x.Rank == top).Select(x => x.Amount).Distinct().ToArray();
        review = amounts.Length != 1 || amounts[0] == 0;
        return review ? 0 : amounts[0];
    }
}
