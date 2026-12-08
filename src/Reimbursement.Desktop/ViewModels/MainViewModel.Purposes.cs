using Reimbursement.Desktop.Models;

namespace Reimbursement.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private string _activePurpose = InvoicePurposes.Monthly;
    private readonly Dictionary<string, string> _purposeSelections = [];
    public string ActivePurpose
    {
        get => _activePurpose;
        set
        {
            if (!InvoicePurposes.IsValid(value) || value == _activePurpose) return;
            if (IsCorrecting) { BlockCorrectionSwitch(); return; }
            if (SelectedInvoice != null) _purposeSelections[_activePurpose] = SelectedInvoice.RowId;
            _activePurpose = value;
            VisibleInvoices.Refresh();
            SelectedInvoice = VisibleInvoices.Cast<InvoiceRow>().FirstOrDefault(r => r.RowId == _purposeSelections.GetValueOrDefault(value))
                ?? VisibleInvoices.Cast<InvoiceRow>().FirstOrDefault();
            Refresh();
        }
    }
    public bool IsSubstitute => ActivePurpose == InvoicePurposes.Substitute;
    public int PurposeIndex { get => IsSubstitute ? 1 : 0; set => ActivePurpose = value == 1 ? InvoicePurposes.Substitute : InvoicePurposes.Monthly; }
    public bool ShowCategoryFilter => !IsSubstitute;
    public bool CanSwitchPurpose => !IsCorrecting;
    public bool IsPurposeEmpty => !Invoices.Any(r=>r.Purpose==ActivePurpose);
    public string BuyerColumnHeader => IsSubstitute ? "购买方" : "费用 / 购买方";
    public string ImportButtonText => IsSubstitute ? "导入替票" : "导入发票";
    public string ListTitle => IsSubstitute ? "公司替票" : "月度报销";
    public string CorrectionHint => IsSubstitute ? "公司替票仅识别失败时允许人工纠正；正常住宿替票不可修改。" : "异常票可纠正字段；正常住宿票可确认入住日期。历史票不可修改。";
    public decimal MonthlyAmount => Invoices.Where(r => r.IsIncluded && r.Purpose == InvoicePurposes.Monthly).Sum(r => r.Amount);
    public decimal SubstituteAmount => Invoices.Where(r => r.IsIncluded && r.Purpose == InvoicePurposes.Substitute).Sum(r => r.Amount);
    public string BreakdownText => $"月度报销 ¥{MonthlyAmount:N2}　公司替票 ¥{SubstituteAmount:N2}";
    public string EmptySideWarning => TotalCount == 0 ? "" : !Invoices.Any(r => r.IsIncluded && r.Purpose == InvoicePurposes.Monthly)
        ? "月度报销没有可导出的发票，请注意检查是否需要填写。确认无须填写后，可继续导出。"
        : !Invoices.Any(r => r.IsIncluded && r.Purpose == InvoicePurposes.Substitute)
        ? "公司替票没有可导出的发票，请注意检查是否需要填写。确认无须填写后，可继续导出。" : "";
    private bool IsVisibleRow(InvoiceRow row) => row.Purpose == ActivePurpose && (IsSubstitute || Category == "全部" || row.Category == Category);
}
