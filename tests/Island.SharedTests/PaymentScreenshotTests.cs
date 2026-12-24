using Island.App.UI;
using Line = Island.App.UI.PaymentScreenshot.Line;

internal static class PaymentScreenshotTests
{
    internal static void Run(Action<bool, string> check)
    {
        static decimal? Read(params Line[] lines) => PaymentScreenshot.Read(lines, out _);
        check(Read(new("跨境支付", 0, 10, 20), new("一 ¥ 1 1 8 · 87", 0, 80, 60),
            new("余额 ¥ 4.40", 0, 140, 20), new("原交易金额 -2,860.00(JPY)", 0, 200, 20)) == 118.87m, "银行卡优先人民币扣款");
        check(Read(new("订单金额", 0, 200, 20), new("立减", 0, 250, 20), new("一 1 9 ． 1 3", 50, 60, 50),
            new("交易成功", 50, 120, 20), new("19.64", 100, 201, 20), new("-0.51", 100, 251, 20)) == 19.13m, "分栏账单排除优惠和原价");
        check(Read(new("一 17 · 50", 50, 50, 60), new("支付成功", 0, 500, 20)) == 17.50m, "微信支付状态远离金额");
        check(Read(new("对方已收钱", 0, 200, 20), new("−111.00", 0, 50, 50)) == 111m, "转账支出");
        check(Read(new("已收款", 0, 20, 20), new("￥111．00", 0, 100, 60)) == 111m, "转账收款页");
        check(Read(new("实付", 0, 100, 20), new("CNY 1,234.56", 100, 101, 20), new("¥1350.00", 0, 30, 40)) == 1234.56m, "实付标签优先");
        check(Read(new("支付成功", 0, 20, 20), new("余额", 0, 100, 20), new("¥4.40", 200, 102, 20)) == 0, "不单取余额");
        check(Read(new("转账时间", 0, 20, 20), new("一11t00", 0, 100, 50), new("487", 0, 250, 20)) == 0, "模糊数字不猜金额");
        check(Read(new("支付成功", 0, 20, 20), new("-29.99", 0, 100, 50), new("USD", 0, 200, 20)) == 0, "外币不能作为人民币");
        check(Read(new("支付失败", 0, 20, 20), new("¥30.00", 0, 100, 50)) == 0, "未支付不填金额");
        check(PaymentScreenshot.Read([new("账单详情", 0, 20, 20), new("-10.00", 0, 100, 50),
            new("-20.00", 0, 200, 50)], out var review) == 0 && review, "多笔支出留待核对");
        check(Read(new("价税合计", 0, 20, 20), new("¥10.00", 0, 100, 20)) == null, "发票沿用原解析");
    }
}
