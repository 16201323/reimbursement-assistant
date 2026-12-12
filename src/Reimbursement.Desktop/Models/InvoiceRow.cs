using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.Models;

public sealed class InvoiceRow : ObservableObject
{
    public string Purpose { get; init; } = InvoicePurposes.Monthly;
    public string RowId { get; init; } = Guid.NewGuid().ToString("N");
    public Invoice? Data { get; init; }
    public PartialInvoice? PartialData { get; init; }
    public string PdfSha256 { get; init; } = "";
    public string RecognitionError { get; init; } = "";
    public string? OriginalPath { get; init; }
    public string[] SourceFiles { get; init; } = [];
    public string? FirstRowId { get; set; }
    public void SetState(string status, string reason)
    {
        var wasEligible = IsEligible; _status = status; Explanation = reason;
        if (!IsEligible) _included = false;
        else if (!wasEligible) _included = true;
        Notify(string.Empty);
    }
    public required string FileName { get; init; }
    public required string InvoiceNumber { get; init; }
    public required string Category { get; init; }
    public required string Buyer { get; init; }
    public required DateTime Date { get; init; }
    public required string DateSource { get; init; }
    private string _status = "";
    public required string Status { get => _retrying ? "重新识别中" : _status; init => _status = value; }
    private bool _retrying;
    public bool CanRetry => !_retrying;
    public void SetRetrying(bool retrying) { _retrying = retrying; Notify(string.Empty); }
    public required string Explanation { get; set; }
    public string Source { get; init; } = "演示导入 / 发票样例";
    public decimal Amount { get; init; }
    public int Pages { get; init; } = 1;
    // 方案A：IsHistorical 退化为纯来源标记（仅用于启动页统计"恢复了几张"），不再门控任何行为——
    // 载入的历史票与普通票同等对待：可报销、可勾选/取消、可移除、可重识别、可纠正。
    public bool IsHistorical { get; init; }
    public string DisplayStatus => Data?.Correction != null && Status == "可报销" ? "纠正/可报销" : Status;
    public bool IsEligible => Status == "可报销";
    public bool IsDuplicate => Status == "重复发票";
    public bool IsBlocked => !IsEligible;
    public string InformationColor => "#EAF1F7";
    public string InformationHeaderColor => IsBlocked ? StatusColor : "#EAF1F7";
    public string KeyInformation => $"识别状态：{Kind}{(PartialData != null ? "（以下已读字段待核对）" : "")}\n价税合计：{AmountText}\n发票号码：{InvoiceNumber}\n发票代码：{(Data?.Code is { Length: > 0 } code ? code : PartialData?.Code ?? "无 / 未识别")}\n购买方：{Buyer}\n购买方税号：{(Data?.TaxNumber is { Length: > 0 } tax ? tax : PartialData?.TaxNumber ?? "未识别")}\n归属日期：{DateText}（{DateSource}）\n开票日期：{Data?.IssueDate ?? PartialData?.IssueDate ?? "未识别"}\n费用类别：{Category}\n票面类型：{Data?.Recognition?.Kind ?? PartialData?.Kind ?? "未记录"}\n消费子类：{(Data?.Recognition?.Subtype is { Length: > 0 } subtype ? subtype : "未记录")}\nPDF 页数：{Pages}\n原始来源：{Source}" + (Data?.Correction is {} audit ? $"\n人工纠正时间：{audit.AppliedUtc}\n纠正原因：{audit.Edit.Reason}\n原识别日期：{audit.AutomaticValues?.Date ?? "未识别"}\n原识别类别：{audit.AutomaticValues?.Category ?? "未识别"}\n原购买方：{(string.IsNullOrWhiteSpace(audit.AutomaticValues?.Buyer) ? "未识别 / 缺失" : audit.AutomaticValues.Buyer)}\n原购买方税号：{(string.IsNullOrWhiteSpace(audit.AutomaticValues?.TaxNumber) ? "未识别 / 缺失" : audit.AutomaticValues.TaxNumber)}\n此前纠正次数：{audit.Revisions?.Length ?? 0}\n原识别异常：{audit.AutomaticError ?? "无"}" : "");
    public string Kind => DisplayStatus;
    public string DateText => Date == DateTime.MinValue ? "未识别" : Date.ToString("yyyy-MM-dd");
    public string AmountText => Data is null && PartialData?.Amount is null && Amount == 0 && !InvoiceNumber.StartsWith("DEMO")
        ? "未识别" : $"¥{Amount:N2}";
    // 状态颜色统一规则：可报销为青绿；识别失败、含多张发票属于读不到可用票面的严重异常，用红色；
    // 其余异常（金额异常、抬头/税号不符、非本月、重复发票、同号信息冲突等）统一用黄色警告。
    // 重新识别中是临时处理态，保持灰色中性，避免误报。
    // 除可报销外，其余状态都由 IsEligible 判定为禁选，颜色只表达严重程度，不改变勾选资格。
    public string StatusColor => Status switch
    {
        _ when Status == "重新识别中" => "#B1C1CF",
        "可报销" => "#6AD4CE",
        "识别失败" or "含多张发票" => "#FF6B75",
        _ => "#EDC389"
    };
    private bool _included;
    public bool IsIncluded { get => _included; set { if (IsEligible) Set(ref _included, value); } }
}
