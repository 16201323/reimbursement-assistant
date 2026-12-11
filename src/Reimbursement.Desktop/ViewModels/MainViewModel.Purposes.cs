using Reimbursement.Desktop.Models;

namespace Reimbursement.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private string _activePurpose = InvoicePurposes.Monthly;
    private readonly Dictionary<string, string> _purposeSelections = [];
    // 无票合计（仅计已确认记录）；数据源由无票页签逻辑（Task 8）在确认状态变化时调 UpdateNoInvoiceAmount 刷新
    private decimal _noInvoiceAmount;
    public string ActivePurpose
    {
        get => _activePurpose;
        set
        {
            // UI 三态页签都合法；切到无票时不允许落在纠正态，且会保存当前页签选中行
            if (!InvoicePurposes.IsValidUiPurpose(value) || value == _activePurpose) return;
            if (IsCorrecting) { BlockCorrectionSwitch(); return; }
            if (SelectedInvoice != null) _purposeSelections[_activePurpose] = SelectedInvoice.RowId;
            // 预览属性 PreviewImage 由无票截图与发票 PDF 共用：切进/切出无票页签时必须先清空，
            // 否则上一页签的截图会串台显示到替票/有票页签（InvoicePreview 直接渲染 PreviewImage）。
            // 有票↔替票之间不清空，保留 PDF 预览缓存复用（见 PreviewPerformanceChecks 热切换断言）。
            bool leavingNoInvoice = _activePurpose == InvoicePurposes.NoInvoice;
            _activePurpose = value;
            if (leavingNoInvoice || value == InvoicePurposes.NoInvoice)
            {
                PreviewImage = null;
                PreviewMessage = value == InvoicePurposes.NoInvoice
                    ? (HasNoInvoice ? "选择截图以查看原件" : "暂无截图，导入后可预览")
                    : "选择发票以查看原件";
                Notify(nameof(PreviewImage));
            }
            // 切到无票页签时：复位无票侧独立筛选为全部（有票 Category 保留不被清，两页签筛选互不串台），并恢复无票选中行
            if (value == InvoicePurposes.NoInvoice) { NoInvoiceCategory = "全部"; SelectedNoInvoice = NoInvoicePayments.FirstOrDefault(); }
            VisibleInvoices.Refresh();
            // 无票页签不显示发票列表，SelectedInvoice 置空由可见集合为空自然驱动
            SelectedInvoice = VisibleInvoices.Cast<InvoiceRow>().FirstOrDefault(r => r.RowId == _purposeSelections.GetValueOrDefault(value))
                ?? VisibleInvoices.Cast<InvoiceRow>().FirstOrDefault();
            Refresh();
        }
    }
    public bool IsSubstitute => ActivePurpose == InvoicePurposes.Substitute;
    public bool IsNoInvoice => ActivePurpose == InvoicePurposes.NoInvoice;
    // 页签索引三态：0=有票报销(Monthly) 1=替票(Substitute) 2=无票报销(NoInvoice)，与 XAML TabItem 顺序一一对应
    public int PurposeIndex
    {
        get => ActivePurpose switch { InvoicePurposes.Substitute => 1, InvoicePurposes.NoInvoice => 2, _ => 0 };
        set => ActivePurpose = value switch { 1 => InvoicePurposes.Substitute, 2 => InvoicePurposes.NoInvoice, _ => InvoicePurposes.Monthly };
    }
    public bool ShowCategoryFilter => !IsSubstitute && !IsNoInvoice;          // 有票页签显示「发票费用类别」筛选下拉
    public bool ShowNoInvoiceCategoryFilter => IsNoInvoice;                    // 无票页签显示独立的「费用类别」筛选下拉
    public bool CanSwitchPurpose => !IsCorrecting;
    public bool IsPurposeEmpty => !IsNoInvoice && !Invoices.Any(r => r.Purpose == ActivePurpose);
    public string BuyerColumnHeader => IsSubstitute ? "购买方" : "费用 / 购买方";
    public string ImportButtonText => IsNoInvoice ? "导入截图" : IsSubstitute ? "导入替票" : "导入发票";
    // 列表标题栏页签显示名：与主界面 MainWindow.xaml 三个 Tab Header 保持一致（有票报销 / 替票 / 无票报销）
    public string ListTitle => IsNoInvoice ? "无票报销" : IsSubstitute ? "替票" : "有票报销";
    public string CorrectionHint => IsSubstitute ? "替票仅识别失败时允许人工纠正；正常住宿替票不可修改。" : "异常票可纠正字段；正常住宿票可确认入住日期。历史票不可修改。";
    public decimal MonthlyAmount => Invoices.Where(r => r.IsIncluded && r.Purpose == InvoicePurposes.Monthly).Sum(r => r.Amount);
    public decimal SubstituteAmount => Invoices.Where(r => r.IsIncluded && r.Purpose == InvoicePurposes.Substitute).Sum(r => r.Amount);
    public decimal NoInvoiceAmount => _noInvoiceAmount;
    // 替票无效金额 = 替票超出无票的部分（作废）；仅当替票>无票时为正
    public decimal VoidSubstituteAmount => AmountMath.VoidSubstitute(SubstituteAmount, NoInvoiceAmount);
    // 总应付 = 有票 + 无票（替票只 redistributes，不改变总额）
    public decimal TotalPayableAmount => AmountMath.TotalPayable(MonthlyAmount, NoInvoiceAmount);
    // 底部大字「应发金额」与 BreakdownText 的「总应付」同口径（月度有票 + 无票）。
    // 原 TotalAmount/TotalCount 仅计发票，纯无票场景会显示 ¥0.00，故这里单独暴露含无票的口径供底部栏绑定。
    public string PayableText => $"¥{TotalPayableAmount:N2}";
    public int PayableCount => TotalCount + IncludedNoInvoiceCount;
    public string PayableLabel => $"应发金额 · {PayableCount} 项";
    // 底部汇总：有票 / 无票 / 替票 / [替票无效] / 总应付；替票无效仅在超额时展示，否则省略
    public string BreakdownText
    {
        get
        {
            var parts = new List<string>
            {
                $"有票报销 ¥{MonthlyAmount:N2}",
                $"无票报销 ¥{NoInvoiceAmount:N2}",
                $"替票 ¥{SubstituteAmount:N2}"
            };
            if (SubstituteAmount > NoInvoiceAmount) parts.Add($"替票无效 ¥{VoidSubstituteAmount:N2}");
            parts.Add($"总应付 ¥{TotalPayableAmount:N2}");
            return string.Join("　｜　", parts);
        }
    }
    // 导出前单侧空提醒：页签显示名与主界面一致（有票报销 / 替票）
    public string EmptySideWarning => TotalCount == 0 ? "" : !Invoices.Any(r => r.IsIncluded && r.Purpose == InvoicePurposes.Monthly)
        ? "有票报销没有可导出的发票，请注意检查是否需要填写。确认无须填写后，可继续导出。"
        : !Invoices.Any(r => r.IsIncluded && r.Purpose == InvoicePurposes.Substitute)
        ? "替票没有可导出的发票，请注意检查是否需要填写。确认无须填写后，可继续导出。" : "";
    // 无票页签不显示发票列表：任何发票行在该页签下都不可见（无票列表由 Task 8 的独立 DataGrid 承载）
    private bool IsVisibleRow(InvoiceRow row) => !IsNoInvoice && row.Purpose == ActivePurpose && (IsSubstitute || Category == "全部" || row.Category == Category);
    // 由无票页签逻辑在集合/确认状态变化时调用，刷新无票合计与底部汇总
    internal void UpdateNoInvoiceAmount(decimal value) { _noInvoiceAmount = value; Refresh(); }

    // 页签显示名（异常弹窗用）：空串视为「通用」（跨页签异常，如导出失败）
    public static string PurposeLabel(string? purpose) => purpose switch
    {
        // 显示名与主界面 MainWindow.xaml 三个 Tab Header 保持一致：有票报销 / 替票 / 无票报销
        InvoicePurposes.Monthly => "有票报销",
        InvoicePurposes.Substitute => "替票",
        InvoicePurposes.NoInvoice => "无票报销",
        _ => "通用"
    };
    // 页签分组/筛选的固定顺序：月度 → 替票 → 无票 → 通用
    public static readonly string[] PurposeOrder = [InvoicePurposes.Monthly, InvoicePurposes.Substitute, InvoicePurposes.NoInvoice, ""];

    // 异常弹窗「定位」：按异常所属页签切到对应列表并选中该文件；匹配不到行也至少切到对应页签，方便核对。
    public void FocusProblem(ImportProblem p)
    {
        if (p.Purpose == InvoicePurposes.NoInvoice)
        {
            ActivePurpose = InvoicePurposes.NoInvoice;
            if (!string.IsNullOrEmpty(p.Path))
            {
                var row = NoInvoicePayments.FirstOrDefault(r =>
                    string.Equals(r.StoredPath, p.Path, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Origin, p.Path, StringComparison.OrdinalIgnoreCase));
                if (row != null) SelectedNoInvoice = row;
            }
            return;
        }
        if (p.Purpose == InvoicePurposes.Monthly || p.Purpose == InvoicePurposes.Substitute)
        {
            ActivePurpose = p.Purpose;
            if (!string.IsNullOrEmpty(p.Path))
            {
                var row = Invoices.FirstOrDefault(r =>
                    string.Equals(r.OriginalPath, p.Path, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Source, p.Path, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.FileName, p.Path, StringComparison.OrdinalIgnoreCase));
                if (row != null) SelectedInvoice = row;
            }
        }
    }
}
