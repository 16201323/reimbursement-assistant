using System.Text.RegularExpressions;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 无票导入的图片白名单闸门：只有「微信/支付宝付款账单详情」截图才放行进入无票报销。
/// 判定依据是账单详情页的强信号词（如「支付时间」），其余一律拦截——
/// 包括发票/铁路客票，以及美团/微信账单列表条目这类非账单详情截图。
/// 纯函数，离线可单测；输入约定为 OCR 原始文本（内部会去空白后匹配）。
/// </summary>
internal static class PaymentBillClassifier
{
    /// <summary>账单详情页强信号：任一命中即视为有效付款账单，放行。</summary>
    private static readonly string[] AcceptSignals = ["支付时间", "账单详情", "商户全称", "收款方全称"];

    /// <summary>发票/铁路客票强信号：不放行时若命中，给出「疑似发票」的拒绝原因，方便用户理解。</summary>
    private static readonly string[] InvoiceSignals =
        ["增值税", "铁路", "电子客票", "发票号码", "购买方", "销售方", "纳税人识别号", "价税合计", "电子发票", "客票号"];

    /// <param name="ocrText">OCR 原始文本（可含空白）</param>
    /// <returns>Accepted=是否放行；Reason=拒绝原因（放行时为 null）</returns>
    public static (bool Accepted, string? Reason) Classify(string? ocrText)
    {
        var text = string.IsNullOrEmpty(ocrText) ? "" : Regex.Replace(ocrText, @"\s+", "");
        if (text.Length == 0) return (false, "无法识别截图内容");

        // 白名单：命中账单详情信号即放行
        foreach (var sig in AcceptSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return (true, null);

        // 不放行：尽量给具体原因，异常名单里用户能看懂为什么被拦
        foreach (var inv in InvoiceSignals)
            if (text.Contains(inv, StringComparison.Ordinal))
                return (false, "疑似发票/铁路客票截图");

        return (false, "非微信/支付宝付款账单截图");
    }
}
