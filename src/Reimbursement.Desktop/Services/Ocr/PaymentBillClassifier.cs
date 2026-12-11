using System.Text.RegularExpressions;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 无票导入的图片分类：采用「黑名单拦截 + 降级放行」策略。
/// 仅命中明确非账单信号（发票/铁路客票、账单列表标题、交易列表/流水条目形态）才拦截；
/// 其余一律放行——命中账单强信号的自动预填日期/金额/类别，未命中的预填留空由用户核对，
/// 避免账单格式层出不穷而把正常账单拦死导致员工无法报销。
/// 被拦截项进入「读取与识别异常」弹框（黄色），员工可见、可手动补导，不会无声丢失。
/// 纯函数，离线可单测；输入约定为 OCR 原始文本（内部会去空白后匹配）。
/// </summary>
internal static class PaymentBillClassifier
{
    /// <summary>账单详情页强信号：命中则自动预填可信度高（不影响放行，仅作提取信心参考）。</summary>
    private static readonly string[] AcceptSignals = ["支付时间", "账单详情", "商户全称", "收款方全称", "转账时间", "交易时间"];

    /// <summary>
    /// 详情页字段标签：任一命中即视为「单笔付款详情页」，不触发列表条目拦截。
    /// 故意放宽（含「收款方」「支付方式」等常见标签），最大限度避免把真实账单误判为列表条目——
    /// 真实详情页几乎总带这些标签，而交易列表的单行条目（商户+日期+金额）不会带。
    /// </summary>
    private static readonly string[] DetailFieldSignals =
        ["支付时间", "转账时间", "交易时间", "账单详情", "商户全称", "收款方全称", "收款方",
         "收单机构", "交易单号", "商户单号", "转账单号", "支付方式", "当前状态", "付款方式", "商品说明", "付款方留言"];

    /// <summary>发票/铁路客票强信号：命中即拦截。</summary>
    private static readonly string[] InvoiceSignals =
        ["增值税", "铁路", "电子客票", "发票号码", "购买方", "销售方", "纳税人识别号", "价税合计", "电子发票", "客票号"];

    /// <summary>
    /// 账单列表/交易记录信号：命中即拦截（非单笔付款详情，如美团/微信账单列表条目）。
    /// 注意：「全部账单」不能放这里——正常详情页顶部也有「全部账单」入口，会误伤正常账单。
    /// 只保留详情页不会出现的纯列表标题词；无明确信号的列表条目降级放行由人工核对。
    /// </summary>
    private static readonly string[] ListSignals = ["交易列表", "账单列表", "账单明细"];

    /// <summary>
    /// 订单/列表页专属关键词：这些词只出现在「订单卡片 / 交易列表」页，绝不会出现在单笔付款详情页。
    /// 打车订单：起点/终点/下单时间/查看发票/呼叫返程/再来一单/特惠快车；
    /// 酒店/电商订单：再次预订/去评价/已成交/间·晚。
    /// 守住策略 B 底线：命中这些词但同时含任一详情页字段标签（支付时间/交易单号等）→ 视为真实账单，不拦。
    /// </summary>
    private static readonly string[] OrderListSignals =
        ["查看发票", "呼叫返程", "再来一单", "再次预订", "去评价", "起点", "终点", "下单时间",
         "已完成", "已成交", "特惠快车", "专车", "1间", "1晚"];

    /// <summary>
    /// 发票管理卡片信号：发票列表/发票管理页的单张发票卡片（如加油站「已开票 / 发票换开」卡）。
    /// 这类卡片只有商户+金额+开票状态，没有支付时间/收款方等付款详情字段，不是单笔付款详情。
    /// 守住策略 B 底线：同时含任一详情页字段标签（支付时间等）→ 视为真实账单，不拦。
    /// </summary>
    private static readonly string[] InvoiceCardSignals = ["已开票", "发票换开"];

    // 列表条目形态检测用正则：金额（与 Extractor 同口径，恰好两位小数）；
    // 日期兼容无年份的「M月D日」——交易列表行常省略年份（如「11月24日」）。
    private static readonly Regex AmountRx = new(@"[-−一¥]\s*(\d{1,6})\s*[.．·]\s*(\d{2})", RegexOptions.Compiled);
    private static readonly Regex DateCnRx = new(@"(\d{4})年(\d{1,2})月(\d{1,2})日", RegexOptions.Compiled);
    private static readonly Regex DateShortRx = new(@"(\d{1,2})月(\d{1,2})日", RegexOptions.Compiled);

    /// <summary>
    /// 判定是否为「交易列表/账单流水条目」形态：文本较短、有金额、有日期，但完全没有详情页字段标签。
    /// 典型如美团/微信账单列表里裁出的单行（商户+日期+金额，无支付时间/收款方/支付方式等）。
    /// 守住策略 B 底线：只要出现任一个详情页字段标签就不拦；缺日期/缺金额也不拦（降级放行人工核对）。
    /// </summary>
    private static bool LooksLikeListEntry(string text)
    {
        if (text.Length >= 70) return false; // 详情页内容多，列表条目通常很短
        foreach (var sig in DetailFieldSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return false; // 有详情页标签 → 不是列表条目
        if (!AmountRx.IsMatch(text)) return false; // 没金额 → 不拦
        return DateCnRx.IsMatch(text) || DateShortRx.IsMatch(text); // 有金额+有日期+无详情标签+短 → 列表条目
    }

    /// <summary>
    /// 判定是否为「订单卡片 / 交易列表」页（非单笔付款详情）：
    /// ① 命中订单/列表专属关键词（打车起点终点、酒店再次预订等）；或
    /// ② 一张图里出现 ≥2 笔金额——单笔付款详情只有一笔金额，多笔必是列表。
    /// 守住策略 B 底线：只要含任一详情页字段标签就不拦（真实账单可能有「已优惠/实付」两笔金额，但必带支付时间等标签）。
    /// </summary>
    private static bool LooksLikeOrderOrList(string text)
    {
        foreach (var sig in DetailFieldSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return false; // 有详情页标签 → 真实账单，不拦
        foreach (var sig in OrderListSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return true;
        return AmountRx.Matches(text).Count >= 2; // ≥2 笔金额 → 交易列表
    }

    /// <summary>
    /// 判定是否为「发票管理卡片」（非单笔付款详情）：命中已开票/发票换开等发票卡片专属词。
    /// 守住策略 B 底线：只要含任一详情页字段标签就不拦
    /// （真实账单详情页底部偶尔会显示开票状态，但必带支付时间/收款方等标签，安全网兜住）。
    /// </summary>
    private static bool LooksLikeInvoiceCard(string text)
    {
        foreach (var sig in DetailFieldSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return false; // 有详情页标签 → 真实账单，不拦
        foreach (var sig in InvoiceCardSignals)
            if (text.Contains(sig, StringComparison.Ordinal)) return true;
        return false;
    }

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
        // 形态判定：交易列表/流水条目（有金额有日期但无任何详情页字段标签）→ 拦截（黄色，异常弹框可见，可手动补导）
        if (LooksLikeListEntry(text))
            return (false, "疑似交易列表/账单流水条目（非单笔付款详情，请到单笔付款详情页截图）");
        // 形态判定：订单卡片 / 多笔交易列表（含订单专属关键词，或一张图 ≥2 笔金额）→ 拦截（黄色）
        if (LooksLikeOrderOrList(text))
            return (false, "疑似订单/交易列表页（非单笔付款详情，请到单笔付款详情页截图）");
        // 形态判定：发票管理卡片（已开票/发票换开，只有商户+金额+开票状态）→ 拦截（黄色）
        if (LooksLikeInvoiceCard(text))
            return (false, "疑似发票管理卡片（非单笔付款详情，请到付款详情页截图）");

        // 其余一律降级放行：命中强信号则自动预填更可靠，未命中则预填可能为空，用户核对补全
        return (true, null);
    }
}
