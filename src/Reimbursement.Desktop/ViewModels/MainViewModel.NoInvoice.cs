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
    public bool ShowNoInvoiceList => IsNoInvoice;                 // 无票列表/预览面板可见性
    public bool HasNoInvoice => NoInvoicePayments.Count > 0;
    // 仅在无票页签且无记录时显示空态引导；其它页签即使无票集合为空也不显示（避免越界串台）
    public bool IsNoInvoiceEmpty => IsNoInvoice && NoInvoicePayments.Count == 0;
    public bool HasNoInvoiceSelected => SelectedNoInvoice is not null;
    public bool CanPreviewZoom => HasInvoice || HasNoInvoiceSelected;
    // 仅「已确认且月份匹配」记录计入合计与导出；跨月行即便已确认也不计入（Worker 端有同名兜底校验，这里提前过滤避免导出时报错）
    public decimal ConfirmedNoInvoiceAmount => NoInvoicePayments.Where(r => r.Confirmed && r.IsMonthMatch).Sum(r => r.Amount);
    public int ConfirmedNoInvoiceCount => NoInvoicePayments.Count(r => r.Confirmed && r.IsMonthMatch);
    public int NoInvoiceTotalCount => NoInvoicePayments.Count;
    // 无票页签工具栏计数文案（仅计已确认参与对冲）
    public string NoInvoiceCountText => $"无票 {NoInvoiceTotalCount} 笔 · 已确认 {ConfirmedNoInvoiceCount} 笔 · ¥{ConfirmedNoInvoiceAmount:N2}";

    public RelayCommand ConfirmNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand RemoveNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand SelectAllNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand ClearNoInvoiceCommand { get; private set; } = null!;
    public RelayCommand OpenNoInvoiceImageCommand { get; private set; } = null!;

    private void InitializeNoInvoice()
    {
        VisibleNoInvoicePayments = CollectionViewSource.GetDefaultView(NoInvoicePayments);
        VisibleNoInvoicePayments.Filter = o => o is NoInvoiceRow r && (Category == "全部" || r.Category == Category);
        NoInvoicePayments.CollectionChanged += NoInvoicePayments_CollectionChanged;
        ConfirmNoInvoiceCommand = new(p =>
        {
            var row = p as NoInvoiceRow ?? SelectedNoInvoice;
            if (row != null && NoInvoicePayments.Contains(row)) { row.Confirmed = !row.Confirmed; OnNoInvoiceChanged(); }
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
            // 仅确认「月份匹配且三项齐全」的行：跨月/未填齐的截图不能批量计入报销，保持待确认或月份不符由员工处理
            foreach (var r in NoInvoicePayments) if (r.IsReadyToConfirm && r.CanToggleConfirmed) r.Confirmed = true;
            OnNoInvoiceChanged();
        }, _ => !IsBusy && HasNoInvoice);
        ClearNoInvoiceCommand = new(_ => { foreach (var r in NoInvoicePayments) r.Confirmed = false; OnNoInvoiceChanged(); }, _ => !IsBusy && HasNoInvoice);
        OpenNoInvoiceImageCommand = new(p =>
        {
            var row = p as NoInvoiceRow ?? SelectedNoInvoice;
            try { LocalFiles.Open(row?.StoredPath, false); } catch (Exception ex) { Report(ex, row?.StoredPath); }
        });
    }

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
        UpdateNoInvoiceAmount(ConfirmedNoInvoiceAmount);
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
    // 供导出（Task 9）与历史回写（Task 10）使用：仅取「已确认且月份匹配」记录，映射为契约 NoInvoicePayment
    public List<NoInvoicePayment> BuildNoInvoicePayments()
        => NoInvoicePayments.Where(r => r.Confirmed && r.IsMonthMatch)
            // 已确认且本月的行类别必然有效（确认门控 IsReadyToConfirm 要求类别非空），故此处可安全断言非 null
            .Select(r => new NoInvoicePayment(r.StoredPath, r.Sha256, r.Date.ToString("yyyy-MM-dd"), r.Category!, r.Amount, true, r.Origin, string.IsNullOrEmpty(r.Note) ? null : r.Note))
            .ToList();
    // 供历史回读恢复（Task 10）使用：用契约记录重建行，默认已确认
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
                Category = NoInvoiceCategories.Contains(p.Category) ? p.Category : "其他费用",
                Amount = p.Amount, Confirmed = p.Confirmed, Note = p.Note ?? ""
            };
            // 注入当前任务年月：若历史记录跨月，行模型会自动取消其确认态（与导入/改月同口径），不计入合计与导出
            row.TaskYear = Year; row.TaskMonth = Month;
            NoInvoicePayments.Add(row);
        }
        SelectedNoInvoice = NoInvoicePayments.FirstOrDefault();
        OnNoInvoiceChanged();
    }
}
