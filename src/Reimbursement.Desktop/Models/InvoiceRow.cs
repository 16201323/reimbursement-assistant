using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.Models;

public sealed class InvoiceRow : ObservableObject
{
    public string RowId { get; init; } = Guid.NewGuid().ToString("N");
    public Invoice? Data { get; init; }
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
    public bool CanRetry => !_retrying && !IsHistorical;
    public void SetRetrying(bool retrying) { _retrying = retrying; Notify(string.Empty); }
    public required string Explanation { get; set; }
    public string Source { get; init; } = "演示导入 / 发票样例";
    public decimal Amount { get; init; }
    public int Pages { get; init; } = 1;
    public bool IsHistorical { get; init; }
    public bool IsEligible => Status == "可纳入" && !IsHistorical;
    public bool IsDuplicate => Status == "重复发票";
    public bool IsBlocked => !IsHistorical && !IsEligible;
    public string InformationColor => "#172B40";
    public string InformationHeaderColor => IsBlocked ? StatusColor : "#172B40";
    public string KeyInformation => $"识别状态：{Kind}\n价税合计：{(Data is null && !InvoiceNumber.StartsWith("DEMO") ? "未识别" : AmountText)}\n发票号码：{InvoiceNumber}\n发票代码：{(string.IsNullOrEmpty(Data?.Code) ? "无 / 未识别" : Data.Code)}\n购买方：{Buyer}\n购买方税号：{(string.IsNullOrEmpty(Data?.TaxNumber) ? "未识别" : Data.TaxNumber)}\n归属日期：{DateText}（{DateSource}）\n开票日期：{Data?.IssueDate ?? "未识别"}\n费用类别：{Category}\nPDF 页数：{Pages}\n原始来源：{Source}";
    public string Kind => IsHistorical ? "历史保留" : Status;
    public string DateText => Date == DateTime.MinValue ? "未识别" : Date.ToString("yyyy-MM-dd");
    public string AmountText => $"¥{Amount:N2}";
    public string StatusColor => IsHistorical ? "#525E70" : Status == "可纳入" ? "#15754B" : Status == "非本月" ? "#946100" : "#B42318";
    private bool _included;
    public bool IsIncluded { get => IsHistorical || _included; set { if (IsEligible) Set(ref _included, value); } }
}
