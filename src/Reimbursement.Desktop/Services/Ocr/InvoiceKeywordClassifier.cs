using System.Text.RegularExpressions;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 纯函数：根据 OCR 文本判定一张图是否为发票/铁路客票类截图。
/// 不依赖 WinRT/引擎，离线可单测，是「无票页签拒收发票截图」的核心判定逻辑。
///
/// 设计要点（来自 2026-01 探针验证，73 张真实样本：12 张发票/客票全拦对、61 张付款截图 0 误拦）：
/// 1. WinRT OCR 输出中文常带空格（如「发 票 号 码」），匹配前必须去掉全部空白，否则全部失配。
/// 2. 只用「强信号词」，不用裸「发票」「客票」——网约车/加油站付款截图含「发票换开」会被裸词误拦。
/// 3. 多关键词冗余：个别词被 OCR 读错（如 image71「发票」→「锖票」）时，靠其它词仍能命中。
/// </summary>
internal static class InvoiceKeywordClassifier
{
    /// <summary>强信号词：命中任一即判定为发票/客票类，应从无票页签排除。</summary>
    public static readonly string[] StrongSignals =
    {
        "增值税", "铁路", "电子客票", "发票号码", "购买方", "销售方",
        "纳税人识别号", "价税合计", "电子发票", "客票号"
    };

    /// <summary>判定 OCR 文本是否像发票/铁路客票。返回是否命中及命中的关键词。</summary>
    public static (bool IsInvoiceLike, string[] Matched) Classify(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (false, Array.Empty<string>());
        // 去掉所有空白后再匹配，兼容 WinRT OCR 在中文之间插入空格的输出。
        var compact = Regex.Replace(text, @"\s+", "");
        var matched = StrongSignals.Where(k => compact.Contains(k, StringComparison.Ordinal)).ToArray();
        return (matched.Length > 0, matched);
    }
}
