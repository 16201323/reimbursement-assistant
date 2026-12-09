using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.ViewModels;

// 财务专用「报销单处理」视图模型：调用 Worker 的 finance-scan / extract / recognize / export 模式。
// 与 MainViewModel 复用同一 WorkerClient 调度、进度回调与 Begin/End 状态机，但不耦合主窗口任务。
// 发票明细表按用户要求展示：发票号、类型、税率、税额、价税合计、开票日期、状态、预览。
public sealed class FinanceViewModel : ObservableObject
{
    private readonly WorkerClient _worker = new();
    private readonly string _taskDirectory;
    private CancellationTokenSource? _operation;

    public ObservableCollection<FinanceReimbursementRow> Reimbursements { get; } = [];
    public ObservableCollection<FinanceInvoiceRow> Invoices { get; } = [];
    public int ReimbursementCount => Reimbursements.Count;
    public bool DetailEmpty => Invoices.Count == 0;
    public string? SelectedReimbursementName => SelectedReimbursement?.FileName;

    public FinanceViewModel()
    {
        _taskDirectory = LocalFiles.NewTaskDirectory();
        ImportFilesCommand = new RelayCommand(async _ => await PickAndImportFilesAsync());
        ImportFolderCommand = new RelayCommand(async _ => await PickAndImportFolderAsync());
        SelectAllCommand = new RelayCommand(_ => { foreach (var r in Reimbursements) if (r.CanOperate) r.IsSelected = true; });
        ClearSelectionCommand = new RelayCommand(_ => { foreach (var r in Reimbursements) r.IsSelected = false; });
        ExportSelectedCommand = new RelayCommand(async _ => await ExportSelectedAsync(), _ => Reimbursements.Any(r => r.IsSelected && r.IsRecognized));
        PrintSelectedCommand = new RelayCommand(async _ => await PrintSelectedAsync(), _ => Reimbursements.Any(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 }));
        RecognizeCommand = new RelayCommand(async p => await RecognizeRowAsync(p as FinanceReimbursementRow));
        ExportRowCommand = new RelayCommand(async p => await ExportRowAsync(p as FinanceReimbursementRow));
        PrintRowCommand = new RelayCommand(async p => await PrintRowAsync(p as FinanceReimbursementRow));
        PreviewInvoiceCommand = new RelayCommand(p => PreviewRequested?.Invoke(p as FinanceInvoiceRow));
        CancelCommand = new RelayCommand(_ => _operation?.Cancel(), _ => IsBusy);
        Reimbursements.CollectionChanged += (_, _) => Notify(nameof(ReimbursementCount));
        Invoices.CollectionChanged += (_, _) => Notify(nameof(DetailEmpty));
    }

    // ===== 命令 =====
    public RelayCommand ImportFilesCommand { get; }
    public RelayCommand ImportFolderCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand ExportSelectedCommand { get; }
    public RelayCommand PrintSelectedCommand { get; }
    public RelayCommand RecognizeCommand { get; }
    public RelayCommand ExportRowCommand { get; }
    public RelayCommand PrintRowCommand { get; }
    public RelayCommand PreviewInvoiceCommand { get; }
    public RelayCommand CancelCommand { get; }

    public event Action<FinanceInvoiceRow?>? PreviewRequested;
    public event Action? PrintDialogRequested;

    // ===== 状态 =====
    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) { Notify(nameof(CanImport)); ExportSelectedCommand.NotifyCanExecuteChanged(); PrintSelectedCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged(); } } }
    public bool CanImport => !IsBusy;
    private bool _isIndeterminate;
    public bool IsIndeterminate { get => _isIndeterminate; private set => Set(ref _isIndeterminate, value); }
    private double _progress;
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    private string _status = "导入报销单开始处理";
    public string Status { get => _status; private set => Set(ref _status, value); }
    private string _notice = "";
    public string Notice { get => _notice; private set { if (Set(ref _notice, value)) Notify(nameof(HasNotice)); } }
    public bool HasNotice => !string.IsNullOrEmpty(_notice);
    private int _totalPdfCount;
    public int TotalPdfCount { get => _totalPdfCount; private set => Set(ref _totalPdfCount, value); }

    private FinanceReimbursementRow? _selected;
    public FinanceReimbursementRow? SelectedReimbursement
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                Notify(nameof(SelectedReimbursementName));
                LoadDetail(value);
                // 选中合法报销单时懒加载提取（仅取内嵌 PDF 数量，不识别），便于左侧显示张数
                if (value is { CanOperate: true } row && row.ExtractedPdfs == null && !IsBusy)
                    _ = ExtractRowAsync(row);
            }
        }
    }

    private void Begin(string stage)
    {
        _operation?.Dispose(); _operation = new();
        IsBusy = true; IsIndeterminate = true; Progress = 0; Status = stage; Notice = "";
    }
    private void End(string status)
    {
        IsBusy = false; IsIndeterminate = false; Progress = 0; Status = status;
        TotalPdfCount = Reimbursements.Sum(r => r.PdfCount);
    }
    private void WorkerProgress(string stage, int done, int total) => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
    {
        Status = total > 0 ? $"{stage} {done}/{total}" : $"{stage} · 已发现 {done}";
        IsIndeterminate = total == 0;
        Progress = total > 0 ? done * 100d / total : 0;
    }));

    // Worker 调用统一封装：管理取消令牌、进度与异常中文化。
    private async Task<WorkerResult> RunAsync(WorkerRequest request)
    {
        Begin(request.Mode switch
        {
            "finance-scan" => "扫描报销单",
            "finance-extract" => "提取内嵌发票",
            "finance-recognize" => "识别发票",
            "finance-export" => "导出 PDF",
            _ => request.Mode,
        });
        Exception? error = null; WorkerResult? result = null;
        try
        {
            result = await _worker.RunAsync(request, _operation!.Token, WorkerProgress).WaitAsync(_operation.Token);
        }
        catch (OperationCanceledException) { }
        catch (AggregateException ae) { error = ae.Flatten().InnerExceptions.FirstOrDefault(); }
        catch (Exception ex) { error = ex; }
        End(error == null ? "处理完成" : "处理失败");
        if (error != null) { Notice = UserMessage.From(error); LocalFiles.Log("财务处理失败", error); throw error; }
        return result!;
    }

    // ===== 导入（扫描）=====
    public async Task PickAndImportFilesAsync()
    {
        if (IsBusy) return;
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择报销单（xlsx）或压缩包（zip / rar）",
            Filter = "报销单与压缩包|*.xlsx;*.zip;*.rar|Excel 报销单|*.xlsx|压缩包|*.zip;*.rar|所有文件|*.*",
            Multiselect = true, CheckFileExists = true,
        };
        if (picker.ShowDialog(Application.Current.MainWindow) != true) return;
        await ImportAsync(picker.FileNames);
    }
    public async Task PickAndImportFolderAsync()
    {
        if (IsBusy) return;
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择包含报销单的文件夹" };
        if (picker.ShowDialog(Application.Current.MainWindow) != true) return;
        await ImportAsync([picker.FolderName]);
    }
    public async Task ImportAsync(string[] inputs)
    {
        if (IsBusy || inputs.Length == 0) return;
        try
        {
            var result = await RunAsync(new WorkerRequest("finance-scan", _taskDirectory, Inputs: inputs));
            foreach (var file in result.Files ?? [])
                Reimbursements.Add(new FinanceReimbursementRow { Source = file, FileName = Path.GetFileName(file.Origin), Status = "合法", StatusColor = "#6AD4CE", CanOperate = true });
            foreach (var err in result.Errors ?? [])
                Reimbursements.Add(new FinanceReimbursementRow { FileName = Path.GetFileName(err.Origin), SourceDetail = err.Message, Status = "异常", StatusColor = "#D9534F", CanOperate = false });
            var valid = (result.Files?.Count ?? 0); var invalid = (result.Errors?.Count ?? 0);
            Notice = $"扫描完成：合法报销单 {valid} 份，异常 {invalid} 份。";
            End($"扫描完成：共 {valid + invalid} 项");
        }
        catch (OperationCanceledException) { End("已取消扫描"); }
        catch (Exception) { End("扫描失败，请查看提示"); }
    }

    // ===== 提取内嵌 PDF（懒加载，选中时触发一次）=====
    public async Task ExtractRowAsync(FinanceReimbursementRow? row)
    {
        if (row is not { CanOperate: true, Source: not null } || row.ExtractedPdfs != null) return;
        try
        {
            var result = await RunAsync(new WorkerRequest("finance-extract", _taskDirectory) { File = row.Source.Path });
            row.ExtractedPdfs = result.Files ?? [];
            row.PdfCount = row.ExtractedPdfs.Count;
            TotalPdfCount = Reimbursements.Sum(r => r.PdfCount);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { row.Status = "提取失败"; row.StatusColor = "#D9534F"; }
    }

    // ===== 识别（提取 + 识别）=====
    public async Task RecognizeRowAsync(FinanceReimbursementRow? row)
    {
        if (IsBusy || row is not { CanOperate: true, Source: not null }) return;
        try
        {
            await ExtractRowAsync(row);
            if (row.ExtractedPdfs is not { Count: > 0 }) { Notice = "该报销单未提取到内嵌发票 PDF。"; return; }
            var inputs = row.ExtractedPdfs.Select(f => f.Path).ToArray();
            var result = await RunAsync(new WorkerRequest("finance-recognize", _taskDirectory, Inputs: inputs));
            row.RecognizedInvoices = result.Invoices ?? [];
            row.RecognizeErrors = result.Errors ?? [];
            row.PdfCount = row.ExtractedPdfs.Count;
            var ok = row.RecognizedInvoices.Count; var fail = row.RecognizeErrors.Count;
            row.IsRecognized = true;
            row.Status = fail == 0 ? $"已识别 {ok} 张" : $"识别 {ok} 成功 / {fail} 失败";
            row.StatusColor = fail == 0 ? "#6AD4CE" : "#E0A83C";
            if (SelectedReimbursement == row) LoadDetail(row);
            ExportSelectedCommand.NotifyCanExecuteChanged();
            Notice = $"「{row.FileName}」识别完成：成功 {ok} 张，失败 {fail} 张。";
        }
        catch (OperationCanceledException) { End("已取消识别"); }
        catch (Exception) { End("识别失败，请查看提示"); }
    }

    // ===== 右侧明细表 =====
    private void LoadDetail(FinanceReimbursementRow? row)
    {
        Invoices.Clear();
        if (row is not { IsRecognized: true, ExtractedPdfs: not null }) return;
        var idx = 0;
        foreach (var pdf in row.ExtractedPdfs)
        {
            idx++;
            var inv = row.RecognizedInvoices?.FirstOrDefault(i => string.Equals(i.Path, pdf.Path, StringComparison.OrdinalIgnoreCase));
            var err = row.RecognizeErrors?.FirstOrDefault(e => string.Equals(e.Path, pdf.Path, StringComparison.OrdinalIgnoreCase));
            if (inv != null) Invoices.Add(FinanceInvoiceRow.Success(idx, inv));
            else if (err != null) Invoices.Add(FinanceInvoiceRow.Fail(idx, err));
            else Invoices.Add(FinanceInvoiceRow.Unknown(idx, pdf.Origin));
        }
    }

    // ===== 导出 =====
    public async Task ExportRowAsync(FinanceReimbursementRow? row)
    {
        if (IsBusy || row is not { CanOperate: true, IsRecognized: true, ExtractedPdfs: { Count: > 0 } }) return;
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择导出目标文件夹" };
        if (picker.ShowDialog(Application.Current.MainWindow) != true) return;
        await ExportRowsToAsync([row], picker.FolderName);
    }
    public async Task ExportSelectedAsync()
    {
        var rows = Reimbursements.Where(r => r.IsSelected && r.IsRecognized && r.ExtractedPdfs is { Count: > 0 }).ToList();
        if (rows.Count == 0) { Notice = "请先勾选已识别的报销单。"; return; }
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择导出目标文件夹（每份报销单将建独立子文件夹）" };
        if (picker.ShowDialog(Application.Current.MainWindow) != true) return;
        await ExportRowsToAsync(rows, picker.FolderName);
    }
    private async Task ExportRowsToAsync(List<FinanceReimbursementRow> rows, string targetRoot)
    {
        try
        {
            foreach (var row in rows)
            {
                _operation?.Token.ThrowIfCancellationRequested();
                var sub = Path.Combine(targetRoot, SanitizeFileName(Path.GetFileNameWithoutExtension(row.FileName)));
                Directory.CreateDirectory(sub);
                var inputs = row.ExtractedPdfs!.Select(f => f.Path).ToArray();
                await RunAsync(new WorkerRequest("finance-export", _taskDirectory, Inputs: inputs) { Invoices = row.RecognizedInvoices, Target = sub });
            }
            Notice = $"已导出 {rows.Count} 份报销单到：{targetRoot}";
            End("导出完成");
            try { LocalFiles.Open(targetRoot, true); } catch (Exception) { }
        }
        catch (OperationCanceledException) { End("已取消导出"); }
        catch (Exception) { End("导出失败，请查看提示"); }
    }
    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "报销单" : name;
    }

    // ===== 打印（由 PrintService 完成；批量通过 PrintDialogRequested 让窗口弹选打印机对话框）=====
    public List<string> SelectedPdfPaths() => Reimbursements
        .Where(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 })
        .SelectMany(r => r.ExtractedPdfs!.Select(f => f.Path))
        .ToList();
    public int SelectedReimbursementCountForPrint() => Reimbursements.Count(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 });

    public async Task PrintSelectedAsync()
    {
        if (IsBusy) return;
        if (SelectedPdfPaths().Count == 0) { Notice = "请先勾选含发票 PDF 的报销单。"; return; }
        PrintDialogRequested?.Invoke();
    }
    // 窗口层在用户确认打印机 / 份数后调用：打印进度回写到状态栏。
    public async Task RunPrintAsync(List<string> paths, string? printer, int copies)
    {
        if (IsBusy || paths.Count == 0) return;
        Begin("打印发票");
        var progress = new Progress<(int done, int total)>(p => Application.Current.Dispatcher.Invoke(() =>
        {
            Status = $"打印 {p.done}/{p.total}"; IsIndeterminate = false;
            Progress = p.total > 0 ? p.done * 100d / p.total : 0;
        }));
        try
        {
            await PrintService.PrintAsync(paths, printer, copies, progress, _operation!.Token);
            Notice = $"已发送 {paths.Count} 张到「{printer ?? "默认打印机"}」。";
            End("打印完成");
        }
        catch (OperationCanceledException) { End("已取消打印"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("打印失败"); }
    }
    public async Task PrintRowAsync(FinanceReimbursementRow? row)
    {
        if (IsBusy || row?.ExtractedPdfs is not { Count: > 0 }) return;
        await RunPrintAsync(row.ExtractedPdfs.Select(f => f.Path).ToList(), null, 1);
    }

    // 窗口关闭时清理：取消操作、删除本 VM 拥有的任务目录（仅删除本目录，不动主窗口任务）。
    public async Task ShutdownAsync()
    {
        _operation?.Cancel();
        try { await WorkerClient.StopAllAsync(); } catch (Exception) { }
        try { Directory.Delete(_taskDirectory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // 税率 / 税额聚合：发票可能含多个明细行，税率取众数（多档显示「多档」），税额为各行合计。
    public static string SummarizeTaxRate(Invoice inv)
    {
        var items = inv.Recognition?.Items;
        if (items is not { Length: > 0 }) return "—";
        var rates = items.Select(i => i.TaxTreatment).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToArray();
        return rates.Length switch { 0 => "—", 1 => rates[0], _ => "多档" };
    }
    public static string SummarizeTaxAmount(Invoice inv)
    {
        var items = inv.Recognition?.Items;
        if (items is not { Length: > 0 }) return "—";
        if (!items.Any(i => i.TaxAmount.HasValue)) return "—";
        return items.Sum(i => i.TaxAmount ?? 0m).ToString("N2");
    }
}

// 左侧报销单行
public sealed class FinanceReimbursementRow : ObservableObject
{
    public DiscoveredFile? Source { get; init; }
    private string _fileName = "";
    public string FileName { get => _fileName; set => Set(ref _fileName, value); }
    private string _sourceDetail = "";
    public string SourceDetail { get => _sourceDetail; set => Set(ref _sourceDetail, value); }
    private int _pdfCount;
    public int PdfCount { get => _pdfCount; set { if (Set(ref _pdfCount, value)) Notify(nameof(PdfCountText)); } }
    public string PdfCountText => _pdfCount > 0 ? _pdfCount.ToString() : "—";
    private string _status = "";
    public string Status { get => _status; set => Set(ref _status, value); }
    private string _statusColor = "#B1C1CF";
    public string StatusColor { get => _statusColor; set => Set(ref _statusColor, value); }
    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    private bool _canOperate;
    public bool CanOperate { get => _canOperate; set => Set(ref _canOperate, value); }
    private bool _isRecognized;
    public bool IsRecognized { get => _isRecognized; set => Set(ref _isRecognized, value); }
    public List<DiscoveredFile>? ExtractedPdfs { get; set; }
    public List<Invoice>? RecognizedInvoices { get; set; }
    public List<ImportProblem>? RecognizeErrors { get; set; }
}

// 右侧发票明细行：含用户要求的税率 / 税额 / 价税合计
public sealed class FinanceInvoiceRow : ObservableObject
{
    public int Index { get; init; }
    public string Number { get; init; } = "";
    public string Kind { get; init; } = "";
    public string TaxRate { get; init; } = "—";
    public string TaxAmountText { get; init; } = "—";
    public string AmountText { get; init; } = "—";
    public string IssueDate { get; init; } = "—";
    public string Status { get; init; } = "";
    public string StatusColor { get; init; } = "#B1C1CF";
    public string? PdfPath { get; init; }
    public bool CanPreview => !string.IsNullOrEmpty(PdfPath);
    public Invoice? SourceInvoice { get; init; }

    public static FinanceInvoiceRow Success(int index, Invoice inv) => new()
    {
        Index = index,
        Number = string.IsNullOrEmpty(inv.Number) ? "（无发票号）" : inv.Number,
        Kind = inv.Recognition?.Kind ?? inv.Category ?? "—",
        TaxRate = FinanceViewModel.SummarizeTaxRate(inv),
        TaxAmountText = FinanceViewModel.SummarizeTaxAmount(inv),
        AmountText = inv.Amount.ToString("N2"),
        IssueDate = string.IsNullOrEmpty(inv.IssueDate) ? "—" : inv.IssueDate,
        Status = "成功",
        StatusColor = "#6AD4CE",
        PdfPath = inv.Path,
        SourceInvoice = inv,
    };
    public static FinanceInvoiceRow Fail(int index, ImportProblem err) => new()
    {
        Index = index,
        Number = Path.GetFileName(err.Origin),
        Kind = "—", TaxRate = "—", TaxAmountText = "—", AmountText = "—", IssueDate = "—",
        Status = err.Message, StatusColor = "#D9534F", PdfPath = err.Path,
    };
    public static FinanceInvoiceRow Unknown(int index, string origin) => new()
    {
        Index = index, Number = Path.GetFileName(origin), Kind = "—",
        TaxRate = "—", TaxAmountText = "—", AmountText = "—", IssueDate = "—",
        Status = "未识别", StatusColor = "#B1C1CF", PdfPath = origin,
    };
}
