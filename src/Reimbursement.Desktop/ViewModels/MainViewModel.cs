using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Models;

namespace Reimbursement.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public ObservableCollection<InvoiceRow> Invoices { get; } = [];
    public ICollectionView VisibleInvoices { get; }
    public UpdateViewModel Update { get; }
    public string[] Categories { get; } = ["全部", "住宿费", "车辆费", "交通票据", "其他费用"];
    // 无票页签费用类别筛选下拉源：在无票允许类别（NoInvoiceCategories，编辑表单用、不含「全部」）前补「全部」，
    // 与有票侧 Categories 内容一致，但语义独立——避免与有票筛选共用状态导致切页签串台。
    public string[] NoInvoiceFilterCategories { get; } = ["全部", "住宿费", "车辆费", "交通票据", "其他费用"];
    public string[] Scenarios { get; } = ["空列表", "处理中", "处理完成", "追加模式", "导出成功"];
    public int[] Years { get; } = Enumerable.Range(DateTime.Today.Year - 5, 11).ToArray();
    public int[] Months { get; } = Enumerable.Range(1, 12).ToArray();
    public ObservableCollection<string> Companies { get; } = [];
    private string _company = "诚纬公司（演示）";
    public string Company { get => _company; set { if (CanChangeCompany && Set(ref _company, value)) { if (!IsDemo) Revalidate(); } } }
    public bool CanChangeCompany => !_taskLocked && !IsBusy && !IsCorrecting && !IsAppend && IsEmpty;
    public string CompanyHint => CanChangeCompany ? "导入前可选择公司" : IsAppend ? "历史公司已锁定" : "已导入，公司锁定";
    private int _year = DateTime.Today.Year, _month = DateTime.Today.Month;
    public int Year { get => _year; set { if (CanChangeMonth && Set(ref _year, value)) { if(!IsDemo)Revalidate(); Refresh(); } } }
    public int Month { get => _month; set { if (CanChangeMonth && Set(ref _month, value)) { if(!IsDemo)Revalidate(); Refresh(); } } }
    private string _category = "全部";
    // 有票页签的费用类别筛选值（替票不按类别筛，但共用此属性以保留有票切回时的选择）；
    // 无票列表不再用它筛选（改用独立的 NoInvoiceCategory），故 setter 只刷新发票可见集合。
    public string Category { get => _category; set { if (Set(ref _category, value)) { VisibleInvoices.Refresh(); Notify(nameof(VisibleCountText)); } } }
    // 无票页签独立的费用类别筛选值：与有票 Category 隔离，切页签互不串台；仅刷新无票可见集合
    private string _noInvoiceCategory = "全部";
    public string NoInvoiceCategory { get => _noInvoiceCategory; set { if (Set(ref _noInvoiceCategory, value)) { VisibleNoInvoicePayments?.Refresh(); } } }
    private string _scenario = "处理完成";
    public string Scenario { get => _scenario; set { if (Set(ref _scenario, value)) LoadScenario(value); } }
    private InvoiceRow? _selected;
    public InvoiceRow? SelectedInvoice { get => _selected; set { if (IsCorrecting && value?.RowId != _editingInvoice?.RowId) { if (value != null) BlockCorrectionSwitch(); else Notify(nameof(SelectedInvoice)); return; } if (Set(ref _selected, value)) { _page = 1; _zoom = .75; Refresh(); if(!IsDemo)_ = LoadPreviewAsync(); } } }
    public bool IsAppend { get; private set; }
    public bool IsBusy { get; private set; }
    private bool _cancelling, _exported;
    private InvoiceRow? _retryingInvoice;
    private int _retryTicks;
    private int _elapsed, _progress;
    private string _notice = "";
    public string Notice { get => _notice; set { if (Set(ref _notice, value)) Notify(nameof(HasNotice)); } }
    public bool HasNotice => !string.IsNullOrEmpty(Notice);
    public bool IsEmpty => Invoices.Count == 0 && !HasNoInvoice;
    public bool HasInvoice => SelectedInvoice is not null;
    public bool CanChangeMonth => !_taskLocked && !IsBusy && !IsCorrecting && !IsAppend && (IsEmpty || !HasNoInvoice && Invoices.All(i => i.Status == "非本月"));
    public string MonthHint => CanChangeMonth ? "导入前可选择报销月份" : IsAppend ? "月份来自历史报销单，始终锁定" : "已导入，月份锁定";
    // 方案A：统计不再区分历史/本次——历史票与普通票同等计入已选与合计。
    public int SelectedCount => Invoices.Count(i => i.IsIncluded);
    public decimal SelectedAmount => Invoices.Where(i => i.IsIncluded).Sum(i => i.Amount);
    public int HistoryCount => Invoices.Count(i => i.IsHistorical);
    public decimal HistoryAmount => Invoices.Where(i => i.IsHistorical).Sum(i => i.Amount);
    public decimal TotalAmount => Invoices.Where(i => i.IsIncluded).Sum(i => i.Amount);
    public int TotalCount => Invoices.Count(i => i.IsIncluded);
    public int EligibleCount => Invoices.Count(i => i.IsEligible);
    public int ExcludedCount => Invoices.Count(i => !i.IsIncluded);
    public int ProblemCount => Invoices.Count(i => !i.IsEligible);
    public string VisibleCountText => $"显示 {VisibleInvoices.Cast<object>().Count()} / {Invoices.Count(r => r.Purpose == ActivePurpose)} 张";
    // 异常入口角标：数量用于主界面「异常详情」按钮上的红色徽章，>0 时显示
    public int IssueCount => Issues.Count;
    public bool HasIssues => Issues.Count > 0;
    public string TotalText => $"¥{TotalAmount:N2}";
    // 底部全局汇总口径与右侧「应发金额」(PayableCount=TotalCount+IncludedNoInvoiceCount) 一致：发票 + 无票合并计数。
    // 原仅计 Invoices，纯无票场景三项全 0（用户反馈：选中 3 张无票截图，底部仍显示已选 0 张）。
    // 不动 SelectedCount/EligibleCount/ExcludedCount——导出 Notice(Runtime.cs) 与多处测试依赖其「仅发票」语义；
    // 无票侧直接取 NoInvoicePayments 对应计数：已选=IsIncluded，可报销=IsEligible，未选择=!IsIncluded，与发票同口径。
    public string SummaryText =>
        $"已选 {SelectedCount + IncludedNoInvoiceCount} 项　·　可报销 {EligibleCount + NoInvoicePayments.Count(r => r.IsEligible)} 项　·　未选择 {ExcludedCount + NoInvoicePayments.Count(r => !r.IsIncluded)} 项";
    public string TotalLabel => $"应发金额 · {TotalCount} 张";
    private bool _taskLocked;
    public void LockTask() { _taskLocked=true; Refresh(); }
    public string ExportButtonText => IsAppend ? "导出新版本" : "导出报销单";
    public string TaskMonthText => $"{Year}年{Month}月";
    public string TaskModeText => IsAppend ? "继续整理" : "新建报销单";
    public string HistoryPath => _historyFile;
    public bool HasHistoryPath => IsAppend && !string.IsNullOrEmpty(_historyFile);
    public bool CanNavigateAway => !IsBusy && !IsCorrecting && !IsPreviewBusy && !Update.IsDownloading;
    public string NavigationHint => IsBusy ? "正在处理任务，请等待完成，或取消处理并等待结算后再操作。" : IsPreviewBusy ? "正在加载PDF预览，请稍候。" : Update.IsDownloading ? "正在下载更新，请等待完成或取消下载后再操作。" : HasUnexportedContent ? "当前有未导出的内容，操作前将确认是否放弃。" : "返回启动页重新选择公司、年月或历史报销单。";
    // 有票已选 或 无票已纳入 任一满足即可导出；空状态（两者皆无）禁用导出按钮，防御空导出
    public bool CanExport => !IsBusy && !IsCorrecting && PendingNoInvoiceCount == 0 && (TotalCount > 0 || IncludedNoInvoiceCount > 0);
    public bool CanAttemptExport => IsCorrecting || CanExport;
    public string ExportHint => IsCorrecting ? CorrectionBlockedMessage : PendingNoInvoiceCount > 0
        ? $"还有 {PendingNoInvoiceCount} 笔无票截图待确认，请确认后再导出报销单"
        : "主按钮导出全部；右侧箭头选择已开票 / 未开票 / 全部";
    public bool CanImport => !IsBusy && !IsCorrecting;
    public bool CanRemove => !IsBusy && !IsCorrecting && SelectedInvoice is not null;
    public bool HasUnexportedContent => !_exported && !IsEmpty;
    public bool CanInstallUpdate => Update.IsReady && !IsBusy && !IsPreviewBusy && !HasUnexportedContent;
    public string InstallHint => !Update.IsReady ? "下载安装包并校验通过后才可安装。" : IsBusy ? "正在处理任务；更新已保留，处理结束后再安装。" : HasUnexportedContent ? "还有未导出的任务内容；请先导出当前任务，或移除未导出的票据，再主动安装。" : "可以安装，下一步将再次确认退出并更新。";
    public string TaskStatus => !IsDemo ? RuntimeStatus : IsBusy ? _cancelling ? "正在停止处理并结算结果…" : $"正在识别 {_progress} / 24 张（演示）" : IsEmpty ? "等待导入发票" : _exported ? "导出演示完成 · 未生成实际文件" : $"处理完成 · {ProblemCount} 张需留意";
    public double Progress => IsDemo ? _progress / 24d * 100 : RuntimeProgress;
    public string ElapsedText => "已用时 " + TimeSpan.FromSeconds(_elapsed).ToString("mm':'ss");
    private int _page = 1;
    private double _zoom = .75;
    public int Page { get => _page; set { if (Set(ref _page, Math.Clamp(value, 1, SelectedInvoice?.Pages ?? 1))) { Refresh(); if(!IsDemo)_=LoadPreviewAsync(); } } }
    public double Zoom { get => _zoom; set { if (Set(ref _zoom, Math.Clamp(value, .02, 2.5))) { Notify(nameof(ZoomText)); } } }
    public string ZoomText => $"{Zoom:P0}";
    public string PageText => $"{Page} / {SelectedInvoice?.Pages ?? 1}";
    public string ModeTitle => "报销单批量代填助手";
    public RelayCommand NewCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand AppendCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand RetryCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand ExplainCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public MainViewModel(bool demo = false)
    {
        IsDemo = demo; Update = new UpdateViewModel(demo);
        VisibleInvoices = CollectionViewSource.GetDefaultView(Invoices);
        VisibleInvoices.Filter = item => item is InvoiceRow row && IsVisibleRow(row);
        InitializeNoInvoice();
        // 异常集合变化时刷新入口角标（数量与可见性）
        Issues.CollectionChanged += (_, _) => { Notify(nameof(IssueCount)); Notify(nameof(HasIssues)); };
        NewCommand = new(_ => RequestNew(), _ => !IsBusy && !IsCorrecting);
        ImportCommand = new(p => { if(!IsDemo){ImportRequested?.Invoke(p as string);return;} LoadScenario("处理中"); Notice = "导入演示已启动，没有读取任何实际文件。"; }, _ => CanImport);
        AppendCommand = new(_ => { if(IsDemo)LoadScenario("追加模式");else AppendRequested?.Invoke(); }, _ => !IsBusy && !IsCorrecting);
        SelectAllCommand = new(_ => SelectAll(), _ => !IsBusy && !IsEmpty);
        ClearCommand = new(_ => ClearSelection(), _ => !IsBusy && !IsEmpty);
        RemoveCommand = new(p => { var row=p as InvoiceRow??SelectedInvoice; if(row!=null)RemoveConfirmationRequested?.Invoke(row); }, p => !IsBusy && !IsCorrecting && (p as InvoiceRow??SelectedInvoice) is { } row && Invoices.Contains(row));
        RetryCommand = new(p => { if(IsDemo)RetryInvoice(p as InvoiceRow ?? SelectedInvoice);else _=RetryRealAsync(p as InvoiceRow ?? SelectedInvoice); }, p => !IsBusy && !IsCorrecting && (p as InvoiceRow ?? SelectedInvoice) is { CanRetry: true });
        CancelCommand = new(_ => CancelProcessing(), _ => IsBusy && !_cancelling);
        // 主按钮无参默认导出全部；下拉项通过 CommandParameter 传入 invoiced/uninvoiced/all
        ExportCommand = new(p =>
        {
            if (IsCorrecting) { BlockCorrectionSwitch(); return; }
            if (IsDemo) ExportDemo();
            else ExportRequested?.Invoke(p as string ?? "all");
        }, p => IsCorrecting || CanExport && (p as string != "invoiced" || TotalCount > 0)
            && (p as string != "uninvoiced" || IncludedNoInvoiceCount > 0));
        ExplainCommand = new(p => Notice = $"演示：{p ?? "查看文件"}。未访问实际文件或目录。");
        ZoomInCommand = new(_ => Zoom += .1, _ => CanPreviewZoom);
        ZoomOutCommand = new(_ => Zoom -= .1, _ => CanPreviewZoom);
        PreviousPageCommand = new(_ => Page--, _ => HasInvoice && Page > 1);
        NextPageCommand = new(_ => Page++, _ => HasInvoice && Page < SelectedInvoice!.Pages);
        Update.PropertyChanged += (_, _) => { Notify(nameof(CanInstallUpdate)); Notify(nameof(InstallHint)); Notify(nameof(CanNavigateAway)); Notify(nameof(NavigationHint)); };
        if(IsDemo){Companies.Add("诚纬公司（演示）");Companies.Add("另一家公司（演示）");LoadScenario("处理完成");}else InitializeReal();
    }
    public event Action? NewTaskConfirmationRequested;
    private void RequestNew() { if (IsCorrecting) { Notice = "请先保存或取消人工纠正。"; return; } if (HasUnexportedContent) NewTaskConfirmationRequested?.Invoke(); else NewTask(); }
    public void NewTask() { _taskLocked=false; if(IsDemo)LoadScenario("空列表");else ResetReal(); }
    private void Refresh() { Notify(string.Empty); CommandManager.InvalidateRequerySuggested(); }
    public void LoadScenario(string scenario)
    {
        foreach (var row in Invoices) row.PropertyChanged -= RowChanged;
        Invoices.Clear(); _selected = null; _activePurpose=InvoicePurposes.Monthly; _purposeSelections.Clear(); _scenario = scenario; _category = "全部";
        IsAppend = scenario == "追加模式"; IsBusy = scenario == "处理中"; _cancelling = false; _retryingInvoice = null; _exported = scenario == "导出成功";
        _elapsed = IsBusy ? 12 : 0; _progress = IsBusy ? 16 : 24;
        if (scenario != "空列表") foreach (var row in DemoData.Create(Year, Month, IsAppend)) { row.PropertyChanged += RowChanged; Invoices.Add(row); }
        _selected = Invoices.FirstOrDefault(); _page = 1; _zoom = .75;
        Notice = _exported ? "演示导出成功：原型未生成 xlsx，也未调用 Excel / WPS。" : "";
        VisibleInvoices.Refresh(); Refresh();
    }
    private void RowChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(InvoiceRow.IsIncluded)) { _exported = false; Refresh(); } }
    public void SelectAll() { foreach (var row in Invoices.Where(IsVisibleRow)) row.IsIncluded = true; Refresh(); }
    public void ClearSelection() { foreach (var row in Invoices.Where(IsVisibleRow)) row.IsIncluded = false; Refresh(); }
    public event Action<InvoiceRow>? RemoveConfirmationRequested;
    public void RemoveInvoice(InvoiceRow row) { if(!IsBusy&&Invoices.Contains(row)){SelectedInvoice=row;RemoveSelected();} }
    public void RemoveSelected()
    {
        if (!CanRemove || SelectedInvoice is not { } row) return;
        row.PropertyChanged -= RowChanged; Invoices.Remove(row);
        SelectedInvoice = VisibleInvoices.Cast<InvoiceRow>().FirstOrDefault(r => r != row);
        _exported = false; Notice = "已从演示任务移除，没有删除任何原文件。"; Refresh();
        if(!IsDemo){PruneLedger();Notice="已从本任务移除，原文件保留。";Refresh();}
    }
    public void CancelProcessing() { if (IsBusy) { _cancelling = true; if(!IsDemo)RuntimeStatus="正在停止处理并结算结果…";_operation?.Cancel(); Refresh(); } }
    private void RetryInvoice(InvoiceRow? row)
    {
        if (IsBusy || row?.CanRetry != true) return;
        _retryingInvoice = row; _retryTicks = 0; row.SetRetrying(true);
        IsBusy = true; _elapsed = 0; _progress = 0;
        Notice = "仅重新识别这一张；其他票据与勾选保持不变（当前仍为演示适配器）。";
        Refresh();
    }
    public void Tick()
    {
        if(!IsDemo){if(IsBusy){_elapsed++;Refresh();}return;}
        Update.Tick();
        if (!IsBusy) return;
        _elapsed++;
        if (_retryingInvoice is { } retry)
        {
            if (_cancelling || ++_retryTicks >= 2)
            {
                retry.SetRetrying(false); _retryingInvoice = null; IsBusy = false; _cancelling = false;
                Notice = "本轮只验证重识别交互，真实解析引擎尚未接入，未将失败票伪报为识别成功。";
            }
            Refresh(); return;
        }
        if (_cancelling) { IsBusy = false; _cancelling = false; Notice = "已取消演示处理并完成结算，保留已完成的演示票据。"; }
        else if (++_progress >= 24) { IsBusy = false; Notice = "演示识别完成；4 张异常票保留禁选，不影响其他可用票。"; }
        Refresh();
    }
    public void ExportDemo() { if (!CanExport) return; _exported = true; Notice = $"演示导出成功：{TotalCount} 张，合计 {TotalText}。未写入实际文件。"; Refresh(); }
}
