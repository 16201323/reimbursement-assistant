using System.Globalization;
using System.Text.RegularExpressions;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 从付款账单 OCR 文本中提取「支付日期、金额、费用类别」。
/// 纯函数，离线可单测。针对 WinRT OCR 的真实输出做了容错：
///   - 金额：负号常被读成「一」，小数点常被读成「．」/「·」；要求恰好两位小数，
///     天然避开订单号/交易号这类无小数点的长整数。
///   - 日期：兼容「2026-12-09」（连字符常被读成「一」）与「2026年12月5日」（月/日可不补零）。
///   - 类别：按商户名关键词映射，未命中返回空串（即「默认不选」）。
/// </summary>
internal static class PaymentInfoExtractor
{
    public sealed record Extracted(DateTime? Date, decimal? Amount, string Category, string Note);

    // 金额：前导引号可为 - / − / 一 / ¥；整数部分 1~6 位；小数分隔符可为 . / ． / ·；恰好两位小数。
    private static readonly Regex AmountRx = new(@"[-−一¥]\s*(\d{1,6})\s*[.．·]\s*(\d{2})", RegexOptions.Compiled);
    // 日期 A：2026-12-09（连字符常被 OCR 读成「一」）
    private static readonly Regex DateDashRx = new(@"(\d{4})[-−一](\d{1,2})[-−一](\d{1,2})", RegexOptions.Compiled);
    // 日期 B：2026年12月5日（月份/日期不补零）
    private static readonly Regex DateCnRx = new(@"(\d{4})年(\d{1,2})月(\d{1,2})日", RegexOptions.Compiled);

    // 商户关键词 → 费用类别，按优先级顺序匹配（先命中先得）。未命中 → 空串（默认不选）。
    private static readonly (string Keyword, string Category)[] CategoryRules =
    {
        // 住宿
        ("酒店", "住宿费"), ("宾馆", "住宿费"), ("旅馆", "住宿费"), ("客栈", "住宿费"), ("民宿", "住宿费"), ("住宿", "住宿费"), ("旅舍", "住宿费"),
        // 车辆
        ("石化", "车辆费"), ("石油", "车辆费"), ("加油", "车辆费"), ("能源", "车辆费"), ("充电", "车辆费"), ("停车", "车辆费"), ("洗车", "车辆费"), ("汽修", "车辆费"), ("保养", "车辆费"), ("轮胎", "车辆费"),
        // 交通
        ("滴滴", "交通票据"), ("打车", "交通票据"), ("出租", "交通票据"), ("地铁", "交通票据"), ("公交", "交通票据"), ("高铁", "交通票据"), ("火车", "交通票据"), ("机票", "交通票据"), ("航空", "交通票据"), ("出行", "交通票据"), ("铁路", "交通票据"), ("12306", "交通票据"), ("顺风车", "交通票据"), ("拼车", "交通票据"), ("代驾", "交通票据"),
        // 购物/餐饮 → 其他费用
        ("零食", "其他费用"), ("百货", "其他费用"), ("超市", "其他费用"), ("商店", "其他费用"), ("便利", "其他费用"), ("购物", "其他费用"), ("商贸", "其他费用"), ("市场", "其他费用"),
        ("餐饮", "其他费用"), ("餐厅", "其他费用"), ("饭店", "其他费用"), ("美团", "其他费用"), ("饿了么", "其他费用"), ("拼多多", "其他费用"), ("淘宝", "其他费用"), ("京东", "其他费用"),
        ("奶茶", "其他费用"), ("咖啡", "其他费用"), ("小吃", "其他费用"),
        // 劳务/物流类：备注里常出现这些词（如「潍坊卸车费」）
        ("卸车", "其他费用"), ("装卸", "其他费用"), ("搬运", "其他费用"), ("快递", "其他费用"), ("物流", "其他费用"), ("运费", "其他费用"),
    };

    // 备注提取：从「付款方留言/付款方备注/备注」标签后取值，到下一个已知字段标签截止。
    private static readonly string[] NoteLabels = ["付款方留言", "付款方备注", "备注"];
    private static readonly string[] NoteStopLabels = ["收款方", "转账时间", "支付时间", "交易时间", "商户", "当前状态", "支付方式", "付款方式"];

    public static Extracted Extract(string? ocrText)
    {
        var text = string.IsNullOrEmpty(ocrText) ? "" : Regex.Replace(ocrText, @"\s+", "");
        if (text.Length == 0) return new Extracted(null, null, "", "");
        return new Extracted(FindDate(text), FindAmount(text), FindCategory(text), FindNote(text));
    }

    /// <summary>优先取「支付时间/转账时间/交易时间」之后出现的日期（更可能是本笔交易时间），找不到再回退全文。</summary>
    private static DateTime? FindDate(string text)
    {
        // 取最先出现的时间锚点位置；微信账单详情页是「转账时间」，支付宝等可能是「交易时间」
        var start = -1;
        foreach (var anchor in new[] { "支付时间", "转账时间", "交易时间" })
        {
            var i = text.IndexOf(anchor, StringComparison.Ordinal);
            if (i >= 0 && (start < 0 || i < start)) start = i;
        }
        if (start < 0) start = 0;
        foreach (var rx in new[] { DateCnRx, DateDashRx })
        {
            var m = rx.Match(text, start);
            if (m.Success && TryParseDate(m, out var dt)) return dt;
        }
        foreach (var rx in new[] { DateCnRx, DateDashRx })
        {
            var m = rx.Match(text);
            if (m.Success && TryParseDate(m, out var dt)) return dt;
        }
        return null;
    }

    private static bool TryParseDate(Match m, out DateTime dt)
    {
        dt = default;
        if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)) return false;
        if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mo)) return false;
        if (!int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d)) return false;
        if (y < 2000 || y > 2100 || mo < 1 || mo > 12 || d < 1 || d > 31) return false;
        try { dt = new DateTime(y, mo, d); return true; } catch { return false; }
    }

    /// <summary>取第一个带两位小数的金额（账单里通常只有一笔交易金额），返回绝对值。</summary>
    private static decimal? FindAmount(string text)
    {
        var m = AmountRx.Match(text);
        if (!m.Success) return null;
        var raw = m.Groups[1].Value + "." + m.Groups[2].Value;
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? Math.Abs(v) : null;
    }

    private static string FindCategory(string text)
    {
        foreach (var (kw, cat) in CategoryRules)
            if (text.Contains(kw, StringComparison.Ordinal)) return cat;
        return ""; // 没命中：默认不选
    }

    /// <summary>
    /// 提取付款方留言/备注内容：既参与消费类别判断（备注文字也在 OCR 全文里被 FindCategory 扫描），
    /// 也透传到无票行的备注列。取第一个备注标签后到下一个已知字段标签之间的文本，截断 40 字防 OCR 串扰。
    /// </summary>
    private static string FindNote(string text)
    {
        foreach (var label in NoteLabels)
        {
            var idx = text.IndexOf(label, StringComparison.Ordinal);
            if (idx < 0) continue;
            var start = idx + label.Length;
            var end = text.Length;
            foreach (var stop in NoteStopLabels)
            {
                var s = text.IndexOf(stop, start, StringComparison.Ordinal);
                if (s >= 0 && s < end) end = s;
            }
            var note = text.Substring(start, Math.Min(end - start, 40)).Trim();
            if (!string.IsNullOrEmpty(note)) return note;
        }
        return "";
    }
}
