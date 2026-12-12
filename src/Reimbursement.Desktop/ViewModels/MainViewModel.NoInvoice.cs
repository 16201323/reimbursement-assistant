using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;
using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Models;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.ViewModels;

/// <summary>
/// 无票报销（付款截图）相关状态与命令。无票记录与发票列表完全分离：
/// 不计入 Invoices，不参与发票识别/勾选，仅在「无票报销」页签展示与编辑。
/// </summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<NoInvoiceRow> NoInvoicePayments { get; } = [];
    public ICollectionView VisibleNoInvoicePayments { get; private set; } = null!;
    // 无票页签允许的费用类别（必须与 Worker Office.Categories 精确一致，否则导出抛「未知类别」）
    public IReadOnlyList<string> NoInvoiceCategories { get; } = ["住宿费", "车辆费", "交通票据", "其他费用"];
    private NoInvoiceRow? _selectedNoInvoice;
    public NoInvoiceRow? SelectedNoInvoice
    {
        get => _selectedNoInvoice;
        set { if (Set(ref _selectedNoInvoice, value)) { _page = 1; Refresh(); if (!IsDemo && IsNoInvoice) _ = LoadPreviewAsync(); } }
    }
    public bool ShowInvoiceList => !IsNoInvoice;                 // 发票列表/空态面板可见性
    public string NoInvoiceDuplicateNotice { get; private set; } = "";
    public bool ShowNoInvoiceDuplicateNotice => IsNoInvoice && NoInvoiceDuplicateNotice.Length > 0;
    public bool ShowNoInvoiceList => IsNoInvoice;                 // 无票列表/预览面板可见性
    public bool HasNoInvoice => NoInvoicePayments.Count > 0;
    // 仅在无票页签且无记录时显示空态引导；其它页签即使无票集合为空也不显示（避免越界串台）
    public bool IsNoInvoiceEmpty => IsNoInvoice && NoInvoicePayments.Count == 0;
    public bool HasNoInvoiceSelected => !IsBusy && SelectedNoInvoice is not null;
    public bool CanPreviewZoom => HasInvoice || HasNoInvoiceSelected;
    // 仅「已纳入」记录计入合计与导出。IsIncluded 不变量已保证纳入⇒已确认且本月且三项齐全，
    // 故此处无需再过滤月份；Worker 端仍保留「非本月不可导出」兜底校验作防御。
    public decimal IncludedNoInvoiceAmount => NoInvoicePayments.Where(r => r.IsIncluded && r.IsEligible).Sum(r => r.Amount);
    public int IncludedNoInvoiceCount => NoInvoicePayments.Count(r => r.IsIncluded && r.IsEligible);
    public int NoInvoiceTotalCount => NoInvoicePayments.Count;
    public int PendingNoInvoiceCount => NoInvoicePayments.Count(row => row.NeedsConfirmation);
    public string NoInvoicePossibleDuplicates
    {
        get
        {
            if (!IsNoInvoice || SelectedNoInvoice is not { } row || row.Date == DateTime.MinValue || row.Amount <= 0)
                return "";
            var matches = Invoices.Where(invoice => invoice.Date.Date == row.Date && invoice.Amount == row.Amount)
                .Select(invoice => $"{PurposeLabel(invoice.Purpose)} · {invoice.FileName} · {invoice.Kind}")
                .Concat(NoInvoicePayments.Where(other => other != row && other.Date == row.Date && other.Amount == row.Amount)
                    .Select(other => $"无票报销 · {other.Origin} · {other.StatusText}"))
                .ToArray();
            return matches.Length == 0 ? "" : $"疑似重复 · {row.Date:yyyy-MM-dd} · ¥{row.Amount:N2}\n"
                + string.Join("\n", matches) + "\n请核对是否为同一笔消费，核对无误后可确认。";
        }
    }
    public bool HasNoInvoicePossibleDuplicates => NoInvoicePossibleDuplicates.Length > 0;
    // 无票页签工具栏计数文案（仅计已纳入参与对冲）
    public string NoInvoiceCountText => $"无票 {NoInvoiceTotalCount} 笔 · 已选 {IncludedNoInvoiceCount} 笔 · ¥{IncludedNoInvoiceAmount:N2}";

    public RelayCommand ConfirmNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand RemoveNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand SelectAllNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand ClearNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand OpenNoInvoiceImageCommand { get; private set; } = null!;

    private void InitializeNoInvoice()
    {
        VisibleNoInvoicePayments = CollectionViewSource.GetDefaultView(NoInvoicePayments);
        // 无票列表按独立的 NoInvoiceCategory 筛选（与有票 Category 隔离，避免切页签串台滤光）
        VisibleNoInvoicePayments.Filter = o => o is NoInvoiceRow r && (NoInvoiceCategory == "全部" || r.Category == NoInvoiceCategory);
        // 默认按日期升序展示（同日记录保持导入顺序），避免列表按导入先后乱序（如 12-09、12-10、12-05）；
        // 未填写日期(Date==MinValue)的记录排在最前，便于员工先补全日期再确认。
        VisibleNoInvoicePayments.SortDescriptions.Add(new SortDescription(nameof(NoInvoiceRow.Date), ListSortDirection.Ascending));
        NoInvoicePayments.CollectionChanged += NoInvoicePayments_CollectionChanged;
        ConfirmNoInvoiceCommand = new(p =>
        {
            var row = p as NoInvoiceRow ?? SelectedNoInvoice;
            if (row != null && NoInvoicePayments.Contains(row)) row.Confirmed = !row.Confirmed;
        }, p =>
        {
            // 确认前置：非处理中/非纠正态；目标行存在；未确认行需日期/类别/金额三项齐全（已确认行始终可取消）
            if (IsBusy || IsCorrecting) return false;
            var row = p as NoInvoiceRow ?? SelectedNoInvoice;
            return row is not null && NoInvoicePayments.Contains(row) && row.CanToggleConfirmed;
        });
        RemoveNoInvoiceCommand = new(p =>
        {
            var row = p as NoInvoiceRow ?? SelectedNoInvoice;
            if (row != null) RemoveNoInvoice(row);
        }, _ => !IsBusy && !IsCorrecting);
        SelectAllNoInvoiceCommand = new(_ =>
        {
            foreach(var row in VisibleNoInvoicePayments.Cast<NoInvoiceRow>().Where(r=>r.IsEligible).ToArray())row.IsIncluded=true;
        }, _ => !IsBusy && HasNoInvoice);
        ClearNoInvoiceCommand = new(_ =>
        {
            foreach(var row in VisibleNoInvoicePayments.Cast<NoInvoiceRow>().ToArray())row.IsIncluded=false;
        }, _ => !IsBusy && HasNoInvoice);
        OpenNoInvoiceImageCommand = new(p =>
        {
            var row = p as NoInvoiceRow ?? SelectedNoInvoice;
            try { LocalFiles.Open(row?.StoredPath, false); } catch (Exception ex) { Report(ex, row?.StoredPath); }
        });
    }

    public void ConfirmAndAdvance()
    {
        if(IsBusy || IsCorrecting || SelectedNoInvoice is not { IsReadyToConfirm:true } row)return;
        var visible=VisibleNoInvoicePayments.Cast<NoInvoiceRow>().ToList();
        int pos=visible.IndexOf(row);
        row.Confirmed=true;
        SelectedNoInvoice=visible.Skip(pos+1).Concat(visible.Take(pos)).FirstOrDefault(r=>r.NeedsConfirmation)??row;
    }
    public string AllExportLabel=>$"全部 · {PayableCount} 项 · ¥{TotalPayableAmount:N2}";
    public string BilledExportLabel=>$"已开票 · {TotalCount} 张 · ¥{AmountMath.InvoicedPayable(MonthlyAmount,SubstituteAmount,NoInvoiceAmount):N2}";
    public string UnbilledExportLabel=>$"未开票 · {IncludedNoInvoiceCount} 笔 · ¥{AmountMath.NoInvoicePayable(SubstituteAmount,NoInvoiceAmount):N2}";

    private void NoInvoicePayments_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null) foreach (NoInvoiceRow r in e.NewItems) r.Changed += OnNoInvoiceRowChanged;
        if (e.OldItems != null) foreach (NoInvoiceRow r in e.OldItems) r.Changed -= OnNoInvoiceRowChanged;
        OnNoInvoiceChanged();
    }
    private void OnNoInvoiceRowChanged() => OnNoInvoiceChanged();
    // 集合或任一行字段变化：刷新无票合计（驱动底部汇总）、刷新类别筛选、刷新命令可用态
    private void OnNoInvoiceChanged()
    {
        _exported=false;
        UpdateNoInvoiceAmount(IncludedNoInvoiceAmount);
        VisibleNoInvoicePayments.Refresh();
        Refresh();
    }
    public void RemoveNoInvoice(NoInvoiceRow? row)
    {
        if (row is null || !NoInvoicePayments.Contains(row)) return;
        row.Changed -= OnNoInvoiceRowChanged;
        NoInvoicePayments.Remove(row);
        if (SelectedNoInvoice == row) SelectedNoInvoice = NoInvoicePayments.FirstOrDefault();
        _exported = false; Notice = "已从本任务移除该无票记录，原截图文件保留。"; OnNoInvoiceChanged();
    }
    // 供导出与历史回写使用：仅取「已纳入」记录（不变量保证已纳入⇒本月+已确认+三项齐），映射为契约 NoInvoicePayment。
    // 契约 Confirmed 字段沿用为「本条参与本次导出」标记（Worker 端按 n.Confirmed 筛选），故纳入行统一传 true。
    public List<NoInvoicePayment> BuildNoInvoicePayments()
        => NoInvoicePayments.Where(r => r.IsIncluded && r.IsEligible)
            // 已纳入且本月的行类别必然有效（纳入资格 IsEligible 要求类别非空），故此处可安全断言非 null
            .Select(r => new NoInvoicePayment(r.StoredPath, r.Sha256, r.Date.ToString("yyyy-MM-dd"), r.Category!, r.Amount, true, r.Origin, string.IsNullOrEmpty(r.Note) ? null : r.Note))
            .ToList();
    // 供历史回读恢复使用：用契约记录重建行。契约 Confirmed 表示「当时参与导出」，回读时同时恢复为已纳入与已确认，
    // 保证重新打开历史报销单后合计/导出与原文件一致；若注入当前任务年月后变跨月，行模型会自动取消其纳入态。
    public void LoadNoInvoicePayments(IEnumerable<NoInvoicePayment>? payments)
    {
        foreach (var r in NoInvoicePayments) r.Changed -= OnNoInvoiceRowChanged;
        NoInvoicePayments.Clear();
        if (payments is null) { OnNoInvoiceChanged(); return; }
        foreach (var p in payments)
        {
            var row = new NoInvoiceRow
            {
                Sha256 = p.Sha256, StoredPath = p.Path, Origin = p.Origin,
                Date = DateTime.TryParseExact(p.Date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue,
                Category = p.Category,
                Amount = p.Amount, Confirmed = p.Confirmed, Note = p.Note ?? ""
            };
            // 先注入任务年月，再恢复纳入：契约记录均为当时本月已确认导出的，注入任务月后仍本月则 IsEligible 成立、正常置位；
            // 若变跨月（非同月报销单），IsIncluded setter 因 !IsEligible 拒绝置位，保持未纳入，不计入合计与导出
            row.TaskYear = Year; row.TaskMonth = Month;
            row.IsIncluded = p.Confirmed;
            NoInvoicePayments.Add(row);
        }
        SelectedNoInvoice = NoInvoicePayments.FirstOrDefault();
        OnNoInvoiceChanged();
    }
}
