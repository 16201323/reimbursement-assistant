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
    private readonly Window? _dialogOwner;
    internal Window DialogOwner => _dialogOwner ?? throw new InvalidOperationException("财务窗口尚未就绪");
    private readonly System.Diagnostics.Stopwatch _elapsed = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    public string ElapsedText => $"{_elapsed.Elapsed.TotalSeconds:0} 秒";
    public string SelectionSummary => $"已选 {Reimbursements.Count(r => r.IsSelected && r.CanOperate)} 份 / 共 {Reimbursements.Where(r => r.IsSelected && r.CanOperate).Sum(r => r.PdfCount)} 张 PDF";
    private void RefreshSelection()
    {
        Notify(nameof(SelectionSummary)); Notify(nameof(ReimbursementCount));
        ExportSelectedCommand.NotifyCanExecuteChanged(); ExportAllSelectedCommand.NotifyCanExecuteChanged();
        PrintSelectedCommand.NotifyCanExecuteChanged(); PrintInvoicesSelectedCommand.NotifyCanExecuteChanged(); PrintShotsSelectedCommand.NotifyCanExecuteChanged();
    }
    // 已导入报销单的规范化完整原始路径集合：跨次导入按路径+文件名去重，同一文件不重复入列表
    private readonly HashSet<string> _importedKeys = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<FinanceReimbursementRow> Reimbursements { get; } = [];
    public ObservableCollection<FinanceInvoiceRow> Invoices { get; } = [];
    public ObservableCollection<FinanceShotRow> Shots { get; } = [];       // Task 5：无票截图明细（右侧截图页签）
    public int ReimbursementCount => Reimbursements.Count;
    public bool DetailEmpty => Invoices.Count == 0;
    // Task 5：右侧标签页显隐，由选中行形态决定（scan 阶段 Source 已标注 HasInvoiced/HasNoInvoice）
    public bool ShowInvoiceTab => SelectedReimbursement?.HasInvoiced ?? false;
    public bool ShowShotTab => SelectedReimbursement?.HasNoInvoice ?? false;
    public bool ShowBothTabs => ShowInvoiceTab && ShowShotTab;
    // 右侧空状态：仅无选中行（或选中行无任何明细形态）时显示，避免纯无票单误显示「暂无发票」
    public bool DetailPanelEmpty => SelectedReimbursement is null || (!ShowInvoiceTab && !ShowShotTab);
    public string? SelectedReimbursementName => SelectedReimbursement?.FileName;

    public FinanceViewModel(Window? dialogOwner = null)
    {
        _dialogOwner = dialogOwner;
        _taskDirectory = LocalFiles.NewTaskDirectory();
        _timer.Tick += (_, _) => Notify(nameof(ElapsedText));
        ImportFilesCommand = new RelayCommand(async _ => await SafeCommandAsync(PickAndImportFilesAsync), _ => !IsBusy);
        ImportFolderCommand = new RelayCommand(async _ => await SafeCommandAsync(PickAndImportFolderAsync), _ => !IsBusy);
        SelectAllCommand = new RelayCommand(_ => { foreach (var r in Reimbursements) if (r.CanOperate) r.IsSelected = true; });
        ClearSelectionCommand = new RelayCommand(_ => { foreach (var r in Reimbursements) r.IsSelected = false; });
        ExportSelectedCommand = new RelayCommand(async _ => await SafeCommandAsync(ExportSelectedAsync), _ => !IsBusy && Reimbursements.Any(r => r.IsSelected && r.CanOperate));
        PrintSelectedCommand = new RelayCommand(async _ => await SafeCommandAsync(PrintSelectedAsync), _ => !IsBusy && Reimbursements.Any(r => r.IsSelected && r.CanOperate));
        PrintInvoicesSelectedCommand = new RelayCommand(async _ => await SafeCommandAsync(PrintInvoicesSelectedAsync), _ => !IsBusy && Reimbursements.Any(r => r.IsSelected && r.CanOperate));
        PrintShotsSelectedCommand = new RelayCommand(async _ => await SafeCommandAsync(PrintShotsSelectedAsync), _ => !IsBusy && Reimbursements.Any(r => r.IsSelected && r.CanOperate));
        RecognizeCommand = new RelayCommand(async p => await SafeCommandAsync(() => RecognizeRowAsync(p as FinanceReimbursementRow)), p => !IsBusy && p is FinanceReimbursementRow { CanOperate: true });
        ExportRowCommand = new RelayCommand(async p => await SafeCommandAsync(() => ExportRowAsync(p as FinanceReimbursementRow)), p => !IsBusy && p is FinanceReimbursementRow { CanOperate: true });
        PrintRowCommand = new RelayCommand(async p => await SafeCommandAsync(() => PrintRowAsync(p as FinanceReimbursementRow)), p => !IsBusy && p is FinanceReimbursementRow { CanOperate: true });
        PreviewInvoiceCommand = new RelayCommand(p => PreviewRequested?.Invoke(p as FinanceInvoiceRow));
        ExportInvoiceCommand = new RelayCommand(async p => await SafeCommandAsync(() => PickAndExportInvoiceAsync(p as FinanceInvoiceRow)), p => !IsBusy && p is FinanceInvoiceRow { CanPreview: true });
        PrintInvoiceCommand = new RelayCommand(p => { if (p is FinanceInvoiceRow row) InvoicePrintRequested?.Invoke(row); }, p => !IsBusy && p is FinanceInvoiceRow { CanPreview: true });
        PreviewShotCommand = new RelayCommand(p => ShotPreviewRequested?.Invoke(p as FinanceShotRow), p => !IsBusy && p is FinanceShotRow { CanPreview: true });
        // Task 7：截图导出——单张（截图明细行操作列）与批量（工具栏，对所选报销单）
        ExportShotCommand = new RelayCommand(async p => await SafeCommandAsync(() => PickAndExportShotAsync(p as FinanceShotRow)), p => !IsBusy && p is FinanceShotRow { CanPreview: true });
        ExportShotsSelectedCommand = new RelayCommand(async _ => await SafeCommandAsync(ExportShotsSelectedAsync), _ => !IsBusy && Reimbursements.Any(r => r.IsSelected && r.CanOperate));
        ExportAllSelectedCommand = new RelayCommand(async _ => await SafeCommandAsync(ExportAllSelectedAsync), _ => !IsBusy && Reimbursements.Any(r => r.IsSelected && r.CanOperate));
        CancelCommand = new RelayCommand(_ => _operation?.Cancel(), _ => IsBusy);
        Reimbursements.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (FinanceReimbursementRow row in e.NewItems)
                row.PropertyChanged += (_, _) => RefreshSelection();
            RefreshSelection();
        };
        Invoices.CollectionChanged += (_, _) => Notify(nameof(DetailEmpty));
    }

    private async Task SafeCommandAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { End("已取消"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); LocalFiles.Log("财务操作失败", ex); End("操作失败"); }
    }

    // ===== 命令 =====
    public RelayCommand ImportFilesCommand { get; }
    public RelayCommand ImportFolderCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand ExportSelectedCommand { get; }
    public RelayCommand PrintSelectedCommand { get; }
    public RelayCommand PrintInvoicesSelectedCommand { get; }   // UI 优化：批量打印仅发票（范围锁定）
    public RelayCommand PrintShotsSelectedCommand { get; }      // UI 优化：批量打印仅截图（范围锁定）
    public RelayCommand RecognizeCommand { get; }
    public RelayCommand ExportRowCommand { get; }
    public RelayCommand PrintRowCommand { get; }
    public RelayCommand PreviewInvoiceCommand { get; }
    public RelayCommand ExportInvoiceCommand { get; }
    public RelayCommand PrintInvoiceCommand { get; }
    public RelayCommand PreviewShotCommand { get; }   // Task 5：预览单张无票截图
    public RelayCommand ExportShotCommand { get; }          // Task 7：导出单张无票截图
    public RelayCommand ExportShotsSelectedCommand { get; } // Task 7：批量导出所选报销单的无票截图
    public RelayCommand ExportAllSelectedCommand { get; }   // UI 优化：批量导出发票+截图（同一目标下分建子文件夹）
    public RelayCommand CancelCommand { get; }

    public event Action<FinanceInvoiceRow?>? PreviewRequested;
    public event Action<List<FinanceReimbursementRow>, PrintRange>? PrintDialogRequested;   // UI 优化：第二参数为预设打印范围（批量打印按钮直选）
    public event Action<FinanceInvoiceRow>? InvoicePrintRequested;
    public event Action<FinanceShotRow>? ShotPreviewRequested;   // Task 5：截图预览请求（窗口层订阅弹图片预览）
    public event Action<string>? WarningRequested;

    // ===== 状态 =====
    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) { Notify(nameof(CanImport)); ExportSelectedCommand.NotifyCanExecuteChanged(); ExportAllSelectedCommand.NotifyCanExecuteChanged(); PrintSelectedCommand.NotifyCanExecuteChanged(); PrintInvoicesSelectedCommand.NotifyCanExecuteChanged(); PrintShotsSelectedCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged(); } } }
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

            }
        }
    }

    private void Begin(string stage)
    {
        _operation?.Dispose(); _operation = new();
        _elapsed.Restart(); _timer.Start(); Notify(nameof(ElapsedText));
        IsBusy = true; IsIndeterminate = true; Progress = 0; Status = stage; Notice = "";
    }
    private void End(string status)
    {
        _elapsed.Stop(); _timer.Stop(); Notify(nameof(ElapsedText));
        IsBusy = false; IsIndeterminate = false; Progress = 0; Status = status;
        TotalPdfCount = Reimbursements.Sum(r => r.PdfCount); RefreshSelection();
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
            result = await _worker.RunAsync(request, _operation!.Token, WorkerProgress);
        }
        catch (OperationCanceledException) { End("已取消"); throw; }
        catch (AggregateException ae) { error = ae.Flatten().InnerExceptions.FirstOrDefault(); }
        catch (Exception ex) { error = ex; }
        End(error == null ? "处理完成" : "处理失败");
        if (error != null) { Notice = UserMessage.From(error); LocalFiles.Log("财务处理失败", error); throw error; }
        return result!;
    }

    // ===== 导入（扫描）=====
    public Task PickAndImportFilesAsync() => PickAndImportAsync(false);
    public Task PickAndImportFolderAsync() => PickAndImportAsync(true);
    private async Task PickAndImportAsync(bool folders)
    {
        if (IsBusy) return;
        try
        {
            var paths = NativeImportDialog.Select(DialogOwner, folders, finance: true);
            if (paths.Length > 0) await ImportAsync(paths);
        }
        catch (Exception ex) { Notice = UserMessage.From(ex); LocalFiles.Log("财务文件选择失败", ex); }
    }
    public async Task ImportAsync(string[] inputs)
    {
        if (IsBusy || inputs.Length == 0) return;
        try
        {
            // 去重：直接挑选的文件在扫描前即可按完整路径过滤掉已导入项；
            // 文件夹内容未知，留到扫描后用 Worker 回传的原始路径过滤。本次重复挑选也一并去重。
            int preSkipped = 0;
            var toScan = new List<string>();
            var seenThisBatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in inputs)
            {
                if (!File.Exists(input) && !Directory.Exists(input)) continue;
                if (Directory.Exists(input)) { toScan.Add(input); continue; }
                var key = NormalizeKey(input);
                if (_importedKeys.Contains(key) || !seenThisBatch.Add(key)) { preSkipped++; continue; }
                toScan.Add(input);
            }
            if (toScan.Count == 0)
            {
                Notice = preSkipped > 0 ? $"所选文件均已导入，已跳过 {preSkipped} 个。" : "没有可导入的文件。";
                return;
            }

            var result = await RunAsync(new WorkerRequest("finance-scan", _taskDirectory, Inputs: [.. toScan]));
            int dupSkipped = 0;
            foreach (var file in result.Files ?? [])
            {
                // Worker 在 Sources 末尾回传了该报销单在磁盘上的原始完整路径
                var key = NormalizeKey(file.Sources?.LastOrDefault() ?? file.Path);
                if (!_importedKeys.Add(key)) { dupSkipped++; continue; } // 已导入（跨次或本次），跳过
                var importedRow = new FinanceReimbursementRow { Source = file, FileName = Path.GetFileName(file.Origin), SourceDetail = file.Origin, Status = "合法", StatusColor = "#6AD4CE", CanOperate = true };
                Reimbursements.Add(importedRow);
                await ExtractRowAsync(importedRow);
            }
            foreach (var err in result.Errors ?? [])
            {
                var occupied = err.Message.StartsWith("文件被其它程序占用", StringComparison.Ordinal);
                Reimbursements.Add(new FinanceReimbursementRow { FileName = Path.GetFileName(err.Origin), SourceDetail = err.Message, Status = occupied ? "文件占用" : "导入失败", StatusColor = occupied ? "#E0A83C" : "#D9534F", CanOperate = false });
            }
            var valid = (result.Files?.Count ?? 0) - dupSkipped; var invalid = (result.Errors?.Count ?? 0);
            var skipTotal = preSkipped + dupSkipped;
            Notice = $"扫描完成：已导入 {valid} 份，未导入 {invalid} 份" + (skipTotal > 0 ? $"，已跳过重复 {skipTotal} 份。" : "。");
            End($"扫描完成：共 {valid + invalid} 项");
            var occupiedFiles = (result.Errors ?? []).Where(e => e.Message.StartsWith("文件被其它程序占用", StringComparison.Ordinal)).ToList();
            if (occupiedFiles.Count > 0) WarningRequested?.Invoke("以下报销单暂时被独占，未进行发票识别。请在 Excel/WPS 中关闭后重新导入：\n" + string.Join("\n", occupiedFiles.Select(e => e.Origin)));
        }
        catch (OperationCanceledException) { End("已取消扫描"); }
        catch (Exception) { End("扫描失败，请查看提示"); }
    }

    // 规范化为绝对完整路径并去除末尾分隔符，作为按“路径+文件名”去重的键（路径不区分大小写，与 Windows 一致）
    private static string NormalizeKey(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return path; }
    }

    // ===== 提取内嵌 PDF（懒加载，选中时触发一次）=====
    public async Task ExtractRowAsync(FinanceReimbursementRow? row)
    {
        if (row is not { CanOperate: true, Source: not null } || row.ExtractedPdfs != null) return;
        try
        {
            // 调 finance-summarize：一次 worker 往返同时拿到提取结果（Files，含 PDF+截图分类）与金额汇总（Summary）
            var result = await RunAsync(new WorkerRequest("finance-summarize", _taskDirectory) { File = row.Source.Path });
            row.ExtractedPdfs = result.Files ?? [];
            // PDF 数只计非截图（Kind != Shot）；截图数单独入 ShotCount 列（Task 2/4）
            row.PdfCount = row.ExtractedPdfs.Count(f => f.Kind != FinanceFileKinds.Shot);
            row.ShotCount = row.ExtractedPdfs.Count(f => f.Kind == FinanceFileKinds.Shot);
            row.Summary = result.Summary;
            row.NoInvoiceMeta = result.NoInvoicePayments;   // 无票元数据（供右侧截图明细匹配）
            TotalPdfCount = Reimbursements.Sum(r => r.PdfCount); RefreshSelection();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { row.Status = "提取失败"; row.SourceDetail = ex.Message; row.StatusColor = "#D9534F"; row.CanOperate = false; }
    }

    // ===== 识别（提取 + 识别）=====
    public async Task RecognizeRowAsync(FinanceReimbursementRow? row)
    {
        if (IsBusy || row is not { CanOperate: true, Source: not null }) return;
        try
        {
            await ExtractRowAsync(row);
            if (row.ExtractedPdfs is not { Count: > 0 }) { Notice = "该报销单未提取到内嵌发票 PDF。"; return; }
            // 识别只喂 PDF（Kind != Shot）；截图不是 PDF，送入会识别失败（Task 2 引入截图后修正）
            var inputs = row.ExtractedPdfs.Where(f => f.Kind != FinanceFileKinds.Shot).Select(f => f.Path).ToArray();
            var result = await RunAsync(new WorkerRequest("finance-recognize", _taskDirectory, Inputs: inputs));
            row.RecognizedInvoices = result.Invoices ?? [];
            row.RecognizeErrors = result.Errors ?? [];
            row.PdfCount = row.ExtractedPdfs.Count(f => f.Kind != FinanceFileKinds.Shot);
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
    // 选中行切换时调用：按形态刷新标签页显隐，填充发票明细（识别后）与无票截图明细（提取后）。
    private void LoadDetail(FinanceReimbursementRow? row)
    {
        Invoices.Clear();
        Shots.Clear();
        // 标签页显隐随选中行形态切换（纯有票 / 纯无票 / 两者都有）；row 为 null 时全部隐藏
        Notify(nameof(ShowInvoiceTab)); Notify(nameof(ShowShotTab)); Notify(nameof(ShowBothTabs)); Notify(nameof(DetailPanelEmpty));
        if (row is null) return;
        // 无票截图明细：提取后（NoInvoiceMeta + ExtractedPdfs）即可填充，无需等识别完成
        if (row.HasNoInvoice && row.NoInvoiceMeta is { Count: > 0 })
        {
            var shots = row.ExtractedPdfs?.Where(f => f.Kind == FinanceFileKinds.Shot).ToList() ?? [];
            int sIdx = 0;
            foreach (var meta in row.NoInvoiceMeta)
            {
                sIdx++;
                // 按 Sha256 匹配提取到的截图（忽略大小写）；匹配不到 → FinanceShotRow.From 标记为「截图异常」
                var shot = !string.IsNullOrEmpty(meta.Sha256)
                    ? shots.FirstOrDefault(s => string.Equals(s.Sha256, meta.Sha256, StringComparison.OrdinalIgnoreCase))
                    : null;
                Shots.Add(FinanceShotRow.From(sIdx, meta, shot));
            }
        }
        // 发票明细：仅识别后填充；过滤 Kind=Shot 截图，避免截图混入发票列表（Task 2 引入截图后的修正）
        if (row is not { IsRecognized: true, ExtractedPdfs: not null }) return;
        int idx = 0;
        foreach (var pdf in row.ExtractedPdfs.Where(f => f.Kind != FinanceFileKinds.Shot))
        {
            idx++;
            var inv = row.RecognizedInvoices?.FirstOrDefault(i => string.Equals(i.Path, pdf.Path, StringComparison.OrdinalIgnoreCase));
            var err = row.RecognizeErrors?.FirstOrDefault(e => string.Equals(e.Path, pdf.Path, StringComparison.OrdinalIgnoreCase));
            if (inv != null) Invoices.Add(FinanceInvoiceRow.Success(idx, inv));
            else if (err != null) Invoices.Add(FinanceInvoiceRow.Fail(idx, err));
            else Invoices.Add(FinanceInvoiceRow.Unknown(idx, pdf.Path));
            Invoices[^1].PdfSha256 = pdf.Sha256;
            Invoices[^1].ExportName = FinancePdfNames.Format(idx, pdf.FinanceMetadata);
        }
    }

    // ===== 导出 =====
    private async Task PickAndExportInvoiceAsync(FinanceInvoiceRow? row)
    {
        if (IsBusy || row is not { CanPreview: true }) return;
        var picker = new Microsoft.Win32.SaveFileDialog { Title = "导出此张发票 PDF", Filter = "PDF 发票|*.pdf", DefaultExt = ".pdf", AddExtension = true, FileName = InvoiceExportName(row), OverwritePrompt = true };
        if (picker.ShowDialog(DialogOwner) == true) await ExportInvoiceToAsync(row, picker.FileName);
    }

    internal static string InvoiceExportName(FinanceInvoiceRow row)
        => row.ExportName.Length > 0 ? row.ExportName : FinancePdfNames.Format(row.Index, new FinanceInvoiceMetadata(row.SourceInvoice?.Number ?? "", "", row.SourceInvoice?.Amount));

    internal async Task ExportInvoiceToAsync(FinanceInvoiceRow row, string target)
    {
        if (IsBusy || row.PdfPath == null) return;
        Begin("导出单张发票 PDF");
        var token = _operation!.Token;
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (string.Equals(Path.GetFullPath(row.PdfPath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("导出位置不能覆盖缓存原件，请选择其它位置。");
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var bytes = File.ReadAllBytes(row.PdfPath);
                if (string.IsNullOrEmpty(row.PdfSha256) || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) != row.PdfSha256)
                    throw new InvalidDataException("PDF 缓存校验失败，请重新导入报销单。");
                File.WriteAllBytes(temporary, bytes);
                token.ThrowIfCancellationRequested();
                File.Move(temporary, target, true);
            }, token);
            Notice = "已导出此张发票 PDF：" + target;
            End("导出完成");
        }
        catch (OperationCanceledException) { End("已取消导出"); throw; }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("导出失败"); throw; }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public async Task ExportRowAsync(FinanceReimbursementRow? row)
    {
        if (IsBusy || row is not { CanOperate: true }) return;
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择导出目标文件夹" };
        if (picker.ShowDialog(DialogOwner) != true) return;
        await ExportRowsToAsync([row], picker.FolderName);
    }
    public async Task ExportSelectedAsync()
    {
        if (IsBusy) return;
        var rows = Reimbursements.Where(r => r.IsSelected && r.CanOperate).ToList();
        if (rows.Count == 0) { Notice = "请先勾选合法的报销单。"; return; }
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择导出发票目标文件夹（每份报销单下将建「发票」子文件夹）" };
        if (picker.ShowDialog(DialogOwner) != true) return;
        Begin("导出发票");
        try { var n = await ExportInvoicesToAsync(rows, picker.FolderName); Notice = n > 0 ? $"已导出 {n} 份报销单的发票到：{picker.FolderName}" : "所选报销单未提取到发票。"; End("导出完成"); }
        catch (OperationCanceledException) { End("已取消导出"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("导出失败，请查看提示"); }
    }
    // 测试入口：导出发票到目标目录（不弹选择器），目录结构 目标/报销单名/发票；保持签名供 FinanceWorkflowChecks 复用
    internal async Task ExportRowsToAsync(List<FinanceReimbursementRow> rows, string targetRoot)
    {
        try { await ExportInvoicesToAsync(rows, targetRoot); End("导出完成"); }
        catch (OperationCanceledException) { End("已取消导出"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("导出失败，请查看提示"); }
    }
    // 底层：把各行的发票（排除 Kind=Shot 截图，修截图被当 PDF 导出的 bug）导出到 目标/报销单名/发票；纯无票单跳过。返回成功导出份数。
    private async Task<int> ExportInvoicesToAsync(List<FinanceReimbursementRow> rows, string targetRoot)
    {
        int exported = 0;
        foreach (var row in rows)
        {
            if (row.ExtractedPdfs == null) await ExtractRowAsync(row);
            if (row.ExtractedPdfs is not { Count: > 0 }) throw new InvalidDataException("该报销单未能提取 PDF");
            var invoiceFiles = row.ExtractedPdfs.Where(f => f.Kind != FinanceFileKinds.Shot).ToList();
            if (invoiceFiles.Count == 0) continue;   // 纯无票单无发票可导，跳过
            var target = UniqueSubfolder(targetRoot, row.FileName, "发票");
            Directory.CreateDirectory(target);
            foreach (var pdf in invoiceFiles)
                if (InvoicesHash(pdf.Path) != pdf.Sha256) throw new InvalidDataException("PDF 缓存校验失败，请重新导入报销单");
            var inputs = invoiceFiles.Select(f => f.Path).ToArray();
            await RunAsync(new WorkerRequest("finance-export", _taskDirectory, Inputs: inputs) { Invoices = row.RecognizedInvoices, Target = target });
            exported++;
        }
        return exported;
    }
    private static string InvoicesHash(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "报销单" : name;
    }
    // 纯函数：导出子目录路径 = 目标根目录 / 报销单名(去扩展+清洗非法字符) / 类型文件夹(发票/截图)；可测，不触碰文件系统
    internal static string BuildExportSubfolder(string targetRoot, string rowFileName, string kindFolder)
        => Path.Combine(targetRoot, SanitizeFileName(Path.GetFileNameWithoutExtension(rowFileName)), kindFolder);
    // 在目标目录下为报销单建唯一子文件夹：目标/报销单名/类型；若「报销单名」文件夹已存在则加 _2 后缀（防覆盖同名报销单）
    private static string UniqueSubfolder(string targetRoot, string rowFileName, string kindFolder)
    {
        var target = BuildExportSubfolder(targetRoot, rowFileName, kindFolder);
        var rowBase = Path.GetDirectoryName(target)!;       // 目标/报销单名
        var leaf = Path.GetFileName(target);                 // 发票 / 截图
        var rowFolder = rowBase;
        for (int suffix = 2; Directory.Exists(rowFolder) || File.Exists(rowFolder); suffix++) rowFolder = rowBase + "_" + suffix;
        return Path.Combine(rowFolder, leaf);
    }

    // ===== Task 7：截图导出 =====
    // 纯函数：从提取文件中筛选 Kind=Shot 的截图，保持原顺序；供批量导出与测试复用，不触碰文件 IO。
    internal static List<(string sourcePath, string sha256)> CollectShots(IEnumerable<DiscoveredFile> files)
        => files.Where(f => f.Kind == FinanceFileKinds.Shot)
                .Select(f => (f.Path, f.Sha256))
                .ToList();

    // 纯函数：单张截图导出建议文件名（不含目录）。格式：{报销单名}_截图{序号}_{日期}.{原扩展名}；非法字符替换为下划线。
    internal static string ShotSuggestedName(FinanceShotRow shot, string rowFileName)
    {
        var ext = Path.GetExtension(shot.ImagePath ?? "");
        if (string.IsNullOrEmpty(ext)) ext = ".png";
        var baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(rowFileName));
        var date = string.IsNullOrEmpty(shot.Date) || shot.Date == "—" ? "无日期" : shot.Date;
        return SanitizeFileName($"{baseName}_截图{shot.Index}_{date}") + ext;
    }

    // 单张截图导出：弹保存对话框选目标路径；导出前校验缓存文件 hash 与 meta 一致（防篡改），再复制。
    private async Task PickAndExportShotAsync(FinanceShotRow? shot)
    {
        if (shot is not { CanPreview: true }) return;
        var ext = Path.GetExtension(shot.ImagePath!);
        if (string.IsNullOrEmpty(ext)) ext = ".png";
        var filter = ext.TrimStart('.').ToUpperInvariant() switch
        {
            "PNG" => "PNG 图片|*.png",
            "JPG" or "JPEG" => "JPEG 图片|*.jpg;*.jpeg",
            "BMP" => "BMP 图片|*.bmp",
            "GIF" => "GIF 图片|*.gif",
            _ => "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
        };
        // 建议文件名用所属报销单名：截图明细来自当前选中行（VM.Shots 由 SelectedReimbursement 填充）
        var ownerRow = SelectedReimbursement;
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出此张截图",
            Filter = filter,
            DefaultExt = ext,
            AddExtension = true,
            FileName = ShotSuggestedName(shot, ownerRow?.FileName ?? "报销单.xlsx"),
            OverwritePrompt = true,
        };
        if (picker.ShowDialog(DialogOwner) != true) return;
        await Task.Run(() =>
        {
            var actual = InvoicesHash(shot.ImagePath!);
            if (!string.Equals(actual, shot.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("截图缓存校验失败，文件可能被篡改，请重新导入报销单");
            File.Copy(shot.ImagePath!, picker.FileName, overwrite: true);
        });
        Notice = "已导出截图：" + picker.FileName;
    }

    // 批量导出所选报销单的全部无票截图：每份报销单下建「截图」子文件夹，文件名复用 ShotSuggestedName。
    private async Task ExportShotsSelectedAsync()
    {
        var rows = Reimbursements.Where(r => r.IsSelected && r.CanOperate).ToList();
        if (rows.Count == 0) { Notice = "请先勾选报销单。"; return; }
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择截图导出目标文件夹（每份报销单下将建「截图」子文件夹）" };
        if (picker.ShowDialog(DialogOwner) != true) return;
        Begin("导出截图");
        try { var n = await ExportShotsToAsync(rows, picker.FolderName); Notice = n > 0 ? $"已导出 {n} 张截图到：{picker.FolderName}" : "所选报销单未提取到无票截图。"; End("导出完成"); }
        catch (OperationCanceledException) { End("已取消导出"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("导出失败，请查看提示"); }
    }
    // 批量导出发票和截图（同一目标目录）：每份报销单下分别建「发票」「截图」子文件夹。
    private async Task ExportAllSelectedAsync()
    {
        var rows = Reimbursements.Where(r => r.IsSelected && r.CanOperate).ToList();
        if (rows.Count == 0) { Notice = "请先勾选合法的报销单。"; return; }
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择导出目标文件夹（发票与截图将分别放入每份报销单的子文件夹）" };
        if (picker.ShowDialog(DialogOwner) != true) return;
        Begin("导出");
        try
        {
            var inv = await ExportInvoicesToAsync(rows, picker.FolderName);
            var shots = await ExportShotsToAsync(rows, picker.FolderName);
            Notice = $"已导出发票 {inv} 份、截图 {shots} 张到：{picker.FolderName}";
            End("导出完成");
        }
        catch (OperationCanceledException) { End("已取消导出"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("导出失败，请查看提示"); }
    }
    // 底层：把各行的无票截图导出到 目标/报销单名/截图；返回导出截图张数。不弹选择器、不管理 Begin/End。
    private async Task<int> ExportShotsToAsync(List<FinanceReimbursementRow> rows, string targetRoot)
    {
        int total = 0;
        foreach (var row in rows)
        {
            if (row.ExtractedPdfs == null) await ExtractRowAsync(row);
            var shots = CollectShots(row.ExtractedPdfs ?? []);
            if (shots.Count == 0) continue;
            var sub = UniqueSubfolder(targetRoot, row.FileName, "截图");
            Directory.CreateDirectory(sub);
            var metaList = row.NoInvoiceMeta ?? [];
            foreach (var (src, sha) in shots)
            {
                if (!File.Exists(src)) throw new InvalidDataException("截图缓存缺失，请重新导入报销单");
                // 防篡改：导出前逐张校验缓存文件实际 hash 与 meta 记录一致
                if (!string.IsNullOrEmpty(sha) &&
                    !string.Equals(InvoicesHash(src), sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("截图缓存校验失败，文件可能被篡改，请重新导入报销单");
                // 用 meta 构造 FinanceShotRow 复用建议名（序号与右侧明细一致：meta 列表索引 +1）
                var meta = metaList.FirstOrDefault(m => string.Equals(m.Sha256, sha, StringComparison.OrdinalIgnoreCase));
                int idx = meta != null ? metaList.IndexOf(meta) + 1 : shots.IndexOf((src, sha)) + 1;
                var name = meta != null
                    ? ShotSuggestedName(new FinanceShotRow { Index = idx, Date = meta.Date, ImagePath = src }, row.FileName)
                    : Path.GetFileName(src);
                File.Copy(src, Path.Combine(sub, name), overwrite: true);
                total++;
            }
        }
        return total;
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
        // Task 6：纯无票单只有截图也应允许打印，故按「含任意提取文件」判断而非仅 PDF
        if (!Reimbursements.Any(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 })) { Notice = "请先勾选含发票或截图的报销单。"; return; }
        PrintDialogRequested?.Invoke(Reimbursements.Where(r => r.IsSelected && r.CanOperate).ToList(), PrintRange.All);
    }
    // 兼容旧调用（仅发票 PDF）：转混合打印重载，截图列表为空、范围默认全部。
    // UI 优化：批量打印入口分别预设范围（发票/截图），对话框范围锁定；PrintSelectedAsync 走默认全部
    public Task PrintInvoicesSelectedAsync() => RequestPrintDialog(PrintRange.InvoicesOnly);
    public Task PrintShotsSelectedAsync() => RequestPrintDialog(PrintRange.ShotsOnly);
    private Task RequestPrintDialog(PrintRange range)
    {
        if (IsBusy) return Task.CompletedTask;
        if (!Reimbursements.Any(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 })) { Notice = "请先勾选含发票或截图的报销单。"; return Task.CompletedTask; }
        PrintDialogRequested?.Invoke(Reimbursements.Where(r => r.IsSelected && r.CanOperate).ToList(), range);
        return Task.CompletedTask;
    }
    public Task RunPrintAsync(List<string> paths, string? printer, int copies)
        => RunPrintAsync(paths, [], printer, new PrintOptions(Copies: copies));

    // Task 6：发票 PDF + 无票截图混合打印，参数由 PrintOptions（范围/排版/方向/单双面/份数）控制；进度回写状态栏。
    public async Task RunPrintAsync(List<string> pdfPaths, List<string> shotPaths, string? printer, PrintOptions options)
    {
        pdfPaths ??= []; shotPaths ??= [];
        if (IsBusy || (pdfPaths.Count == 0 && shotPaths.Count == 0)) return;
        Begin("打印");
        var progress = new Progress<(int done, int total)>(p => Application.Current.Dispatcher.Invoke(() =>
        {
            Status = $"打印 {p.done}/{p.total}"; IsIndeterminate = false;
            Progress = p.total > 0 ? p.done * 100d / p.total : 0;
        }));
        try
        {
            var printedPages = await Task.Run(() => PrintService.PrintAsync(pdfPaths, shotPaths, printer, options, progress, _operation!.Token), _operation!.Token);
            Notice = $"已提交 {printedPages} 页到「{printer ?? "默认打印机"}」。";
            End("打印完成");
        }
        catch (OperationCanceledException) { End("已取消打印"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("打印失败"); }
    }
    public async Task PrintRowAsync(FinanceReimbursementRow? row)
    {
        if (IsBusy || row?.ExtractedPdfs is not { Count: > 0 }) return;
        PrintDialogRequested?.Invoke([row], PrintRange.All);
        await Task.CompletedTask;
    }

    // 窗口关闭时清理：取消操作、删除本 VM 拥有的任务目录（仅删除本目录，不动主窗口任务）。
    public async Task ShutdownAsync()
    {
        _operation?.Cancel();
        _timer.Stop();
        await Task.CompletedTask;
        try { Directory.Delete(_taskDirectory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // 多税率展示实际档位，税额为各行合计。
    public static string SummarizeTaxRate(Invoice inv)
    {
        var items = inv.Recognition?.Items;
        if (items is not { Length: > 0 }) return "—";
        var rates = items.Select(i => i.TaxTreatment).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToArray();
        return rates.Length switch { 0 => "—", 1 => rates[0], _ => string.Join(" / ", rates) };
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
    // ===== Task 4：金额汇总（finance-summarize）与截图数展示 =====
    // Summary 懒加载：提取后由 summarize 填充；null 表示尚未汇总（金额列显示 —）。
    private FinanceSummary? _summary;
    public FinanceSummary? Summary
    {
        get => _summary;
        set
        {
            if (Set(ref _summary, value))
            {
                // 金额相关显示属性全部依赖 Summary，统一刷新
                Notify(nameof(HasDiscrepancy)); Notify(nameof(InvoicedText)); Notify(nameof(NoInvoiceText));
                Notify(nameof(SubstituteText)); Notify(nameof(VoidSubstituteText)); Notify(nameof(TotalPayableText));
            }
        }
    }
    // 形态标志：来源 DiscoveredFile 在 scan 时已标注（Task 1），纯无票时 HasInvoiced=false
    public bool HasInvoiced => Source?.HasInvoiced ?? false;
    public bool HasNoInvoice => Source?.HasNoInvoice ?? false;
    // 替票：提取后从 ExtractedPdfs 的 Kind=Substitute 判断（scan 阶段未知，提取后才显现）
    public bool HasSubstitute => ExtractedPdfs?.Any(f => f.Kind == FinanceFileKinds.Substitute) ?? false;
    // 存在篡改差异时高亮（总应付前景色变红）
    public bool HasDiscrepancy => _summary?.Discrepancies.Count > 0;
    // 截图数：提取后从 ExtractedPdfs 中 Kind=Shot 的条目统计（Task 2）
    private int _shotCount;
    public int ShotCount { get => _shotCount; set { if (Set(ref _shotCount, value)) Notify(nameof(ShotCountText)); } }
    public string ShotCountText => _shotCount > 0 ? _shotCount.ToString() : "—";
    // 形态合并标签：有票/无票/替票 按需拼接，如「有票+无票+替票」；全无则显示 —
    public string FormLabel
    {
        get
        {
            var parts = new List<string>();
            if (HasInvoiced) parts.Add("有票");
            if (HasNoInvoice) parts.Add("无票");
            if (HasSubstitute) parts.Add("替票");
            return parts.Count == 0 ? "—" : string.Join("+", parts);
        }
    }
    public string FormLabelColor => "#6AD4CE";
    // 行展开区是否展开（点击行切换：点一下展开，再点同一行收起）
    private bool _isDetailsExpanded;
    public bool IsDetailsExpanded { get => _isDetailsExpanded; set => Set(ref _isDetailsExpanded, value); }
    // 金额文本：0 或无汇总显示 —（纯无票时 有票/替票/作废替票 自然为 —）
    public string InvoicedText => _summary?.InvoicedAmount is > 0 ? _summary.InvoicedAmount.ToString("N2") : "—";
    public string NoInvoiceText => _summary?.NoInvoiceAmount is > 0 ? _summary.NoInvoiceAmount.ToString("N2") : "—";
    public string SubstituteText => _summary?.SubstituteAmount is > 0 ? _summary.SubstituteAmount.ToString("N2") : "—";
    public string VoidSubstituteText => _summary?.VoidSubstitute is > 0 ? _summary.VoidSubstitute.ToString("N2") : "—";
    public string TotalPayableText => _summary is not null ? _summary.TotalPayable.ToString("N2") : "—";
    // 提取文件（发票/替票/截图）；设置后刷新替票标志与形态标签
    private List<DiscoveredFile>? _extractedPdfs;
    public List<DiscoveredFile>? ExtractedPdfs
    {
        get => _extractedPdfs;
        set
        {
            if (Set(ref _extractedPdfs, value))
            {
                Notify(nameof(HasSubstitute));
                Notify(nameof(FormLabel));
                Notify(nameof(FormLabelColor));
            }
        }
    }
    // Task 5：未开票 sheet 的无票付款元数据（CW_NOPAY JSON 回读，来自 finance-summarize），供右侧截图明细按 Sha256 匹配
    public List<NoInvoicePayment>? NoInvoiceMeta { get; set; }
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
    public string PdfSha256 { get; set; } = "";
    public string ExportName { get; set; } = "";
    public bool CanPreview => !string.IsNullOrEmpty(PdfPath);
    public Invoice? SourceInvoice { get; init; }

    public static FinanceInvoiceRow Success(int index, Invoice inv) => new()
    {
        Index = index,
        Number = string.IsNullOrEmpty(inv.Number) ? "（无发票号）" : inv.Number,
        Kind = ShortKind(inv.Recognition?.Kind),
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
    internal static string ShortKind(string? kind)
        => kind?.Contains("铁路") == true ? "铁路" : kind?.Contains("专用") == true ? "专票" : kind?.Contains("普通") == true ? "普票" : "其他";
    public static FinanceInvoiceRow Unknown(int index, string origin) => new()
    {
        Index = index, Number = Path.GetFileName(origin), Kind = "—",
        TaxRate = "—", TaxAmountText = "—", AmountText = "—", IssueDate = "—",
        Status = "未识别", StatusColor = "#B1C1CF", PdfPath = origin,
    };
}

// ===== Task 5：右侧「无票截图明细」行 =====
// 数据来源：未开票 sheet 的 CW_NOPAY 元数据（NoInvoicePayment）按 Sha256 匹配提取到的截图（DiscoveredFile, Kind=Shot）。
// 状态规则：meta 记录的 Sha256 能在提取截图中找到 → 已验证（绿）；找不到/被替换/无记录 → 截图异常（红）。
public sealed class FinanceShotRow : ObservableObject
{
    public int Index { get; init; }
    public string Date { get; init; } = "—";          // 付款日期（来自 meta）
    public string Category { get; init; } = "—";       // 费用类别（来自 meta）
    public string AmountText { get; init; } = "—";     // 金额（来自 meta，按当前文化格式化）
    public string Status { get; init; } = "";          // 已验证 / 截图异常
    public string StatusColor { get; init; } = "#B1C1CF";
    public string? ImagePath { get; init; }            // 提取截图的缓存路径（匹配到时非空）
    public string Sha256 { get; init; } = "";          // meta 记录的截图 hash（防篡改比对依据）
    public bool IsSuspicious { get; init; }            // 截图异常标记（驱动列表高亮）
    public bool CanPreview => !string.IsNullOrEmpty(ImagePath) && File.Exists(ImagePath);

    // 工厂：meta 一条 + 匹配到的截图文件（未匹配传 null）
    public static FinanceShotRow From(int index, NoInvoicePayment meta, DiscoveredFile? shot)
    {
        bool hashMatch = shot is not null
            && !string.IsNullOrEmpty(meta.Sha256)
            && string.Equals(meta.Sha256, shot.Sha256, StringComparison.OrdinalIgnoreCase);
        return new FinanceShotRow
        {
            Index = index,
            Date = string.IsNullOrEmpty(meta.Date) ? "—" : meta.Date,
            Category = string.IsNullOrEmpty(meta.Category) ? "—" : meta.Category,
            AmountText = meta.Amount.ToString("N2"),
            Sha256 = meta.Sha256 ?? "",
            ImagePath = shot?.Path,
            Status = hashMatch ? "已验证" : "截图异常",
            StatusColor = hashMatch ? "#6AD4CE" : "#D9534F",
            IsSuspicious = !hashMatch,
        };
    }
}
