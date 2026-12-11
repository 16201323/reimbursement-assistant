using System.Text.RegularExpressions;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 无票导入的图片分类：采用「黑名单拦截 + 降级放行」策略。
/// 仅命中明确非账单信号（发票/铁路客票、账单列表/交易记录）才拦截；
/// 其余一律放行——命中账单强信号的自动预填日期/金额/类别，未命中的预填留空由用户核对，
/// 避免账单格式层出不穷而把正常账单拦死导致员工无法报销。
/// 纯函数，离线可单测；输入约定为 OCR 原始文本（内部会去空白后匹配）。
/// </summary>
internal static class PaymentBillClassifier
{
    /// <summary>账单详情页强信号：命中则自动预填可信度高（不影响放行，仅作提取信心参考）。</summary>
    private static readonly string[] AcceptSignals = ["支付时间", "账单详情", "商户全称", "收款方全称", "转账时间", "交易时间"];

    /// <summary>发票/铁路客票强信号：命中即拦截。</summary>
    private static readonly string[] InvoiceSignals =
        ["增值税", "铁路", "电子客票", "发票号码", "购买方", "销售方", "纳税人识别号", "价税合计", "电子发票", "客票号"];

    /// <summary>
    /// 账单列表/交易记录信号：命中即拦截（非单笔付款详情，如美团/微信账单列表条目）。
    /// 注意：「全部账单」不能放这里——正常详情页顶部也有「全部账单」入口，会误伤正常账单。
    /// 只保留详情页不会出现的纯列表标题词；无明确信号的列表条目降级放行由人工核对。
    /// </summary>
    private static readonly string[] ListSignals = ["交易列表", "账单列表", "账单明细"];

    /// <summary>是否命中账单强信号（用于判断自动预填的可信度，不影响放行判定）。</summary>
    public static bool HasStrongSignal(string? ocrText)
    {
        if (string.IsNullOrEmpty(ocrText)) return false;
        var text = Regex.Replace(ocrText, @"\s+", "");
        foreach (var sig in AcceptSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <param name="ocrText">OCR 原始文本（可含空白）</param>
    /// <returns>Accepted=是否放行；Reason=拒绝原因（放行时为 null）</returns>
    public static (bool Accepted, string? Reason) Classify(string? ocrText)
    {
        var text = string.IsNullOrEmpty(ocrText) ? "" : Regex.Replace(ocrText, @"\s+", "");
        if (text.Length == 0) return (true, null); // 空文本降级放行：可能截图画质问题，由用户手动核对

        // 黑名单：仅明确的非账单才拦截
        foreach (var inv in InvoiceSignals)
            if (text.Contains(inv, StringComparison.Ordinal))
                return (false, "疑似发票/铁路客票截图");
        foreach (var lst in ListSignals)
            if (text.Contains(lst, StringComparison.Ordinal))
                return (false, "疑似账单列表/交易记录（非单笔付款详情）");

        // 其余一律降级放行：命中强信号则自动预填更可靠，未命中则预填可能为空，用户核对补全
        return (true, null);
    }
}
