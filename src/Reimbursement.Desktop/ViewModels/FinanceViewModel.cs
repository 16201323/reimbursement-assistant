using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.ViewModels;

// 财务专用「报销单处理」视图模型：调用 Worker 的 finance-scan / extract / recognize / export 模式。
// 与 MainViewModel 复用同一 WorkerClient 调度、进度回调与 Begin/End 状态机，但不耦合主窗口任务。
// 发票明细表按用户要求展示：发票号、类型、税率、税额、价税合计、开票日期、状态、预览。
public sealed record FinanceComparisonCell(string Text, string Level = "", int Row = 0, int Column = 0);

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
    public string SelectionSummary
    {
        get
        {
            var rows = Reimbursements.Where(r => r.IsSelected && r.CanOperate).ToList();
            var files = rows.SelectMany(r => r.ExtractedPdfs ?? []).ToList();
            return $"已选 {rows.Count} 份 / 发票 {files.Count(f => f.Kind == FinanceFileKinds.Invoice)} / 替票 {files.Count(f => f.Kind == FinanceFileKinds.Substitute)} / 截图 {files.Count(f => f.Kind == FinanceFileKinds.Shot)}";
        }
    }

    private void RefreshSelection()
    {
        Notify(nameof(SelectionSummary)); Notify(nameof(ReimbursementCount));
        foreach (var command in _selectionCommands)
            command.NotifyCanExecuteChanged();
    }

    private readonly RelayCommand[] _selectionCommands;
    private readonly Dictionary<string, FinanceReimbursementRow> _rowsBySource = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<FinanceReimbursementRow> Reimbursements { get; } = [];
    public ObservableCollection<FinanceInvoiceRow> Invoices { get; } = [];
    public ObservableCollection<FinanceInvoiceRow> Substitutes { get; } = [];
    public ObservableCollection<FinanceShotRow> Shots { get; } = [];       // Task 5：无票截图明细（右侧截图页签）
    public int ReimbursementCount => Reimbursements.Count;
    public bool ShowInvoiceTab => Invoices.Count > 0;
    public bool ShowSubstituteTab => Substitutes.Count > 0;
    public bool ShowShotTab => SelectedReimbursement?.HasNoInvoice == true;
    public int DetailTabIndex => ShowInvoiceTab ? 0 : ShowSubstituteTab ? 1 : ShowShotTab ? 2 : -1;
    public bool DetailPanelEmpty => DetailTabIndex < 0;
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
        ExportSelectedCommand = CreateExportCommand(FinanceFileKinds.Invoice);
        ExportSubstitutesSelectedCommand = CreateExportCommand(FinanceFileKinds.Substitute);
        ExportShotsSelectedCommand = CreateExportCommand(FinanceFileKinds.Shot);
        ExportAllSelectedCommand = CreateExportCommand(null);
        PrintSelectedCommand = CreatePrintCommand(PrintRange.All);
        PrintInvoicesSelectedCommand = CreatePrintCommand(PrintRange.InvoicesOnly);
        PrintSubstitutesSelectedCommand = CreatePrintCommand(PrintRange.SubstitutesOnly);
        PrintShotsSelectedCommand = CreatePrintCommand(PrintRange.ShotsOnly);
        RemoveReimbursementCommand = new RelayCommand(
            p => { if (p is FinanceReimbursementRow row) RemoveReimbursement(row); },
            p => !IsBusy && p is FinanceReimbursementRow);
        PreviewInvoiceCommand = new RelayCommand(p => PreviewRequested?.Invoke(p as FinanceInvoiceRow));
        ExportInvoiceCommand = new RelayCommand(async p => await SafeCommandAsync(() => PickAndExportInvoiceAsync(p as FinanceInvoiceRow)), p => !IsBusy && p is FinanceInvoiceRow { CanPreview: true });
        PrintInvoiceCommand = new RelayCommand(p => { if (p is FinanceInvoiceRow row) InvoicePrintRequested?.Invoke(row); }, p => !IsBusy && p is FinanceInvoiceRow { CanPreview: true });
        PreviewShotCommand = new RelayCommand(p => { if(p is FinanceShotRow shot)ShotPreviewRequested?.Invoke(shot); }, p => !IsBusy && p is FinanceShotRow { CanPreview: true });
        // Task 7：截图导出——单张（截图明细行操作列）与批量（工具栏，对所选报销单）
        ExportShotCommand = new RelayCommand(async p => await SafeCommandAsync(() => PickAndExportShotAsync(p as FinanceShotRow)), p => !IsBusy && p is FinanceShotRow { CanPreview: true });
        CancelCommand = new RelayCommand(_ => _operation?.Cancel(), _ => IsBusy);
        _selectionCommands = [ExportSelectedCommand, ExportSubstitutesSelectedCommand, ExportShotsSelectedCommand,
            ExportAllSelectedCommand, PrintSelectedCommand, PrintInvoicesSelectedCommand,
            PrintSubstitutesSelectedCommand, PrintShotsSelectedCommand];
        Reimbursements.CollectionChanged += (_, e) =>
        {
            if (e.OldItems != null)
                foreach (FinanceReimbursementRow row in e.OldItems) row.PropertyChanged -= OnRowPropertyChanged;
            if (e.NewItems != null)
                foreach (FinanceReimbursementRow row in e.NewItems) row.PropertyChanged += OnRowPropertyChanged;
            RefreshSelection();
        };
    }

    private void OnRowPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FinanceReimbursementRow.IsSelected) or nameof(FinanceReimbursementRow.CanOperate)
            or nameof(FinanceReimbursementRow.ExtractedPdfs))
            RefreshSelection();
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
    public RelayCommand PrintSubstitutesSelectedCommand { get; }
    public RelayCommand PrintShotsSelectedCommand { get; }      // UI 优化：批量打印仅截图（范围锁定）
    public RelayCommand RemoveReimbursementCommand { get; }
    public RelayCommand PreviewInvoiceCommand { get; }
    public RelayCommand ExportInvoiceCommand { get; }
    public RelayCommand PrintInvoiceCommand { get; }
    public RelayCommand PreviewShotCommand { get; }   // Task 5：预览单张无票截图
    public RelayCommand ExportShotCommand { get; }          // Task 7：导出单张无票截图
    public RelayCommand ExportSubstitutesSelectedCommand { get; }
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
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            Notify(nameof(CanImport));
            foreach (var command in _selectionCommands)
                command.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
            RemoveReimbursementCommand.NotifyCanExecuteChanged();
        }
    }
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
                foreach (var row in Reimbursements)
                    row.IsDetailsExpanded = row == value;
                Notify(nameof(SelectedReimbursementName));
                LoadDetail(value);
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
        if(IsBusy)return await _worker.RunAsync(request,_operation!.Token,WorkerProgress);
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
            var toScan = inputs.Where(input => File.Exists(input) || Directory.Exists(input))
                .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (toScan.Length == 0)
            {
                Notice = "没有可导入的文件。";
                return;
            }
            Begin("扫描并校核报销单");
            var result = await RunAsync(new WorkerRequest("finance-scan", _taskDirectory, Inputs: toScan));
            int added = 0, updated = 0, skipped = 0;
            foreach (var file in result.Files ?? [])
            {
                _operation!.Token.ThrowIfCancellationRequested();
                var key = file.SourceIdentity ?? file.Sources.LastOrDefault() ?? file.Path;
                if (_rowsBySource.TryGetValue(key, out var previous) &&
                    previous.Source?.Sha256 == file.Sha256 && previous.Summary != null)
                {
                    try { File.Delete(file.Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    skipped++;
                    continue;
                }
                var row = new FinanceReimbursementRow
                {
                    Source = file, FileName = Path.GetFileName(file.Origin), SourceDetail = file.Origin,
                    Status = "校核中", StatusColor = "#EDC389", CanOperate = true,
                };
                await ExtractRowAsync(row);
                _operation.Token.ThrowIfCancellationRequested();
                if (PublishImport(key, row)) updated++;
                else added++;
            }
            foreach (var error in result.Errors ?? [])
            {
                var key = error.SourceIdentity ?? error.Path ?? error.Origin;
                PublishImport(key, new FinanceReimbursementRow
                {
                    FileName = Path.GetFileName(error.Origin), SourceDetail = error.Origin,
                    ImportIssue = error.Message, Status = "不合规", StatusColor = "#FF9C86",
                });
            }
            var invalid = result.Errors?.Count ?? 0;
            Notice = $"扫描完成，新增 {added} 份，重新校核 {updated} 份，跳过内容相同的 {skipped} 份，导入异常 {invalid} 份。";
            End($"扫描完成：共 {added + updated + skipped + invalid} 项");
            var occupiedFiles = (result.Errors ?? []).Where(e => e.Message.StartsWith("文件被其它程序占用", StringComparison.Ordinal)).ToList();
            if (occupiedFiles.Count > 0) WarningRequested?.Invoke("以下报销单暂时被独占，未进行发票识别。请在 Excel/WPS 中关闭后重新导入：\n" + string.Join("\n", occupiedFiles.Select(e => e.Origin)));
        }
        catch (OperationCanceledException) { End("已取消扫描"); }
        catch (Exception ex) { Notice=UserMessage.From(ex); End("扫描失败，请查看提示"); }
    }

    private bool PublishImport(string key, FinanceReimbursementRow row)
    {
        if (_rowsBySource.TryGetValue(key, out var previous))
        {
            int index = Reimbursements.IndexOf(previous);
            if (index >= 0)
            {
                bool selected = SelectedReimbursement == previous;
                bool expanded = previous.IsDetailsExpanded;
                row.IsSelected = previous.IsSelected && row.CanOperate;
                Reimbursements[index] = row;
                _rowsBySource[key] = row;
                if (selected)
                {
                    SelectedReimbursement = row;
                    row.IsDetailsExpanded = expanded;
                }
                return true;
            }
        }
        Reimbursements.Add(row);
        _rowsBySource[key] = row;
        return false;
    }

    private void RemoveReimbursement(FinanceReimbursementRow row)
    {
        if (IsBusy || !Reimbursements.Contains(row)) return;
        var sourceKey = _rowsBySource.FirstOrDefault(entry => ReferenceEquals(entry.Value, row)).Key;
        if (sourceKey != null) _rowsBySource.Remove(sourceKey);
        if (SelectedReimbursement == row) SelectedReimbursement = null;
        Reimbursements.Remove(row);
        TotalPdfCount = Reimbursements.Sum(item => item.PdfCount);
    }

    // 导入时一次提取、识别和计算。点击行只读已保存的结果。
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
            row.RecognizedInvoices=result.Invoices??[];
            row.RecognizeErrors=result.Errors??[];
            row.IsRecognized=true;
            row.NoInvoiceMeta = result.NoInvoicePayments;
            row.Summary = result.Summary;
            if (row.Summary is null) row.ImportIssue = "未返回校核结果，请重新导入报销单";
            row.Status = row.HasDiscrepancy || row.Summary is null ? "不合规" : "合规";
            row.StatusColor = row.Status == "合规" ? "#6AD4CE" : "#FF9C86";
            row.CanOperate=row.ExtractedPdfs.Count>0;
            if(SelectedReimbursement==row)LoadDetail(row);
            TotalPdfCount = Reimbursements.Sum(r => r.PdfCount); RefreshSelection();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            row.ImportIssue = "报销单校核失败：" + ex.Message;
            row.Status = "不合规";
            row.StatusColor = "#FF9C86";
            row.CanOperate = false;
        }
    }

    // ===== 右侧明细表 =====
    // 选中行切换时调用：按形态刷新标签页显隐，填充发票明细（识别后）与无票截图明细（提取后）。
    private void LoadDetail(FinanceReimbursementRow? row)
    {
        Invoices.Clear();
        Substitutes.Clear();
        Shots.Clear();
        if (row != null) PopulateDetail(row);
        Notify(nameof(ShowInvoiceTab));
        Notify(nameof(ShowSubstituteTab));
        Notify(nameof(ShowShotTab));
        Notify(nameof(DetailTabIndex));
        Notify(nameof(DetailPanelEmpty));
    }

    private void PopulateDetail(FinanceReimbursementRow row)
    {
        if (row.ExtractedPdfs == null) return;
        var metaByPath = (row.NoInvoiceMeta ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Path))
            .ToLookup(p => p.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var shot in row.ExtractedPdfs.Where(f => f.Kind == FinanceFileKinds.Shot))
        {
            var meta = metaByPath[shot.Path].FirstOrDefault(p =>
                string.Equals(p.Sha256, shot.Sha256, StringComparison.OrdinalIgnoreCase));
            Shots.Add(FinanceShotRow.From(Shots.Count + 1, shot, meta));
        }
        if (!row.IsRecognized) return;
        var invoicesByPath = (row.RecognizedInvoices ?? []).ToLookup(i => i.Path, StringComparer.OrdinalIgnoreCase);
        var errorsByPath = (row.RecognizeErrors ?? []).ToLookup(e => e.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var pdf in row.ExtractedPdfs.Where(f => f.Kind != FinanceFileKinds.Shot))
        {
            var details = pdf.Kind == FinanceFileKinds.Substitute ? Substitutes : Invoices;
            int idx = details.Count + 1;
            var inv = invoicesByPath[pdf.Path].FirstOrDefault();
            var err = errorsByPath[pdf.Path].FirstOrDefault();
            var detail = inv != null ? FinanceInvoiceRow.Success(idx, inv)
                : err != null ? FinanceInvoiceRow.Fail(idx, err) : FinanceInvoiceRow.Unknown(idx, pdf.Path);
            detail.PdfSha256 = pdf.Sha256;
            detail.ExportName = FinancePdfNames.Format(idx, pdf.FinanceMetadata);
            details.Add(detail);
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

    private RelayCommand CreateExportCommand(string? kind) => new(
        async _ => await SafeCommandAsync(() => PickExportFolderAsync(SelectedForExport(kind), kind)),
        _ => !IsBusy && SelectedForExport(kind).Count > 0);

    private List<FinanceReimbursementRow> SelectedForExport(string? kind) =>
        Reimbursements.Where(r => r.IsSelected && r.CanOperate &&
            r.ExtractedPdfs?.Any(f => kind == null || f.Kind == kind) == true).ToList();

    private async Task PickExportFolderAsync(List<FinanceReimbursementRow> rows, string? kind)
    {
        if (IsBusy || rows.Count == 0) return;
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = "选择凭证下载目标文件夹" };
        if (picker.ShowDialog(DialogOwner) == true)
            await ExportRowsToAsync(rows, picker.FolderName, kind);
    }

    internal async Task ExportRowsToAsync(List<FinanceReimbursementRow> rows, string targetRoot, string? kind = null)
    {
        Begin("下载报销凭证");
        var outputFolders = new List<string>();
        try
        {
            var (invoices, substitutes, shots) = await ExportTogetherAsync(rows, targetRoot, kind, outputFolders);
            Notice = $"已下载发票 {invoices} 张、替票 {substitutes} 张、截图 {shots} 张。";
            End("下载完成");
        }
        catch (OperationCanceledException)
        {
            var written = await Task.Run(() => CountCompletedDownloads(outputFolders));
            Notice = $"下载已取消，已写入 {written} 个文件。";
            End("已取消下载");
        }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("下载失败，请查看提示"); }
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

    internal static string ShotSuggestedName(int index, string? category, decimal? amount, string? imagePath)
    {
        var ext = Path.GetExtension(imagePath);
        if (string.IsNullOrEmpty(ext)) ext = ".png";
        var categoryName = string.IsNullOrWhiteSpace(category) || category == "—" ? "未知类别" : category.Trim();
        var amountText = amount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "未知金额";
        return SanitizeFileName($"{index}_{categoryName}_{amountText}") + ext;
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
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出此张截图",
            Filter = filter,
            DefaultExt = ext,
            AddExtension = true,
            FileName = ShotSuggestedName(shot.Index, shot.Category, shot.Amount, shot.ImagePath),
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

    internal async Task<(int Invoices, int Substitutes, int Shots)> ExportTogetherAsync(
        List<FinanceReimbursementRow> rows, string root, string? kind = null, List<string>? outputFolders = null)
    {
        int invoices = 0, substitutes = 0, shots = 0;
        var token = _operation?.Token ?? CancellationToken.None;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.ExtractedPdfs == null) await ExtractRowAsync(row);
            var files = row.ExtractedPdfs ?? [];
            var invoiceFiles = files.Where(f => f.Kind == FinanceFileKinds.Invoice && (kind == null || kind == f.Kind)).ToList();
            var substituteFiles = files.Where(f => f.Kind == FinanceFileKinds.Substitute && (kind == null || kind == f.Kind)).ToList();
            var shotFiles = kind == null || kind == FinanceFileKinds.Shot ? CollectShots(files) : [];
            if (invoiceFiles.Count + substituteFiles.Count + shotFiles.Count == 0) continue;

            var parent = Path.GetDirectoryName(UniqueSubfolder(root, row.FileName, "发票"))!;
            var invoiceFolder = Path.Combine(parent, "发票");
            var substituteFolder = Path.Combine(parent, "替票");
            if (invoiceFiles.Count > 0) outputFolders?.Add(invoiceFolder);
            invoices += await ExportPdfGroupAsync(row, invoiceFiles, invoiceFolder, token);
            if (substituteFiles.Count > 0) outputFolders?.Add(substituteFolder);
            substitutes += await ExportPdfGroupAsync(row, substituteFiles, substituteFolder, token);
            if (shotFiles.Count == 0) continue;

            var shotFolder = Path.Combine(parent, "截图");
            outputFolders?.Add(shotFolder);
            var recordsByPath = (row.NoInvoiceMeta ?? []).ToLookup(p => p.Path, StringComparer.OrdinalIgnoreCase);
            var names = shotFiles.Select((shot, index) =>
            {
                var record = recordsByPath[shot.sourcePath].FirstOrDefault();
                return ShotSuggestedName(index + 1, record?.Category, record?.Amount, shot.sourcePath);
            }).ToArray();
            shots += await Task.Run(() =>
            {
                Directory.CreateDirectory(shotFolder);
                for (int i = 0; i < shotFiles.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var (source, hash) = shotFiles[i];
                    VerifyDownloadSource(source, hash);
                    File.Copy(source, Path.Combine(shotFolder, names[i]), overwrite: false);
                }
                return shotFiles.Count;
            }, token);
        }
        return (invoices, substitutes, shots);
    }

    private static int CountCompletedDownloads(List<string> folders)
    {
        int count = 0;
        foreach (var folder in folders.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                if (!file.EndsWith(".finance-download.tmp", StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                    continue;
                }
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        return count;
    }

    private async Task<int> ExportPdfGroupAsync(FinanceReimbursementRow row, List<DiscoveredFile> files,
        string target, CancellationToken token)
    {
        if (files.Count == 0) return 0;
        await Task.Run(() =>
        {
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                VerifyDownloadSource(file.Path, file.Sha256);
            }
        }, token);
        await RunAsync(new WorkerRequest("finance-export", _taskDirectory, Inputs: files.Select(f => f.Path).ToArray())
            { Invoices = row.RecognizedInvoices, Target = target });
        return files.Count;
    }

    private static void VerifyDownloadSource(string path, string hash)
    {
        if (!string.Equals(InvoicesHash(path), hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("凭证缓存校验失败，请重新导入报销单。");
    }

    // ===== 打印（由 PrintService 完成；批量通过 PrintDialogRequested 让窗口弹选打印机对话框）=====
    public List<string> SelectedPdfPaths() => Reimbursements
        .Where(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 })
        .SelectMany(r => r.ExtractedPdfs!.Select(f => f.Path))
        .ToList();
    public int SelectedReimbursementCountForPrint() => Reimbursements.Count(r => r.IsSelected && r.ExtractedPdfs is { Count: > 0 });

    private RelayCommand CreatePrintCommand(PrintRange range) => new(
        _ => RequestPrintDialog(range),
        _ => !IsBusy && SelectedForPrint(range).Count > 0);

    private List<FinanceReimbursementRow> SelectedForPrint(PrintRange range) =>
        Reimbursements.Where(r => r.IsSelected && r.CanOperate &&
            r.ExtractedPdfs?.Any(f => PrintService.Includes(range, f)) == true).ToList();

    private void RequestPrintDialog(PrintRange range)
    {
        if (IsBusy) return;
        var rows = SelectedForPrint(range);
        if (rows.Count > 0) PrintDialogRequested?.Invoke(rows, range);
    }

    public Task RunPrintAsync(List<string> paths, string? printer, int copies)
        => RunPrintAsync(paths, [], printer, new PrintOptions(Copies: copies));

    // Task 6：发票 PDF + 无票截图混合打印，参数由 PrintOptions（范围/排版/方向/单双面/份数）控制；进度回写状态栏。
    public async Task RunPrintAsync(List<string> pdfPaths, List<string> shotPaths, string? printer, PrintOptions options,List<List<DiscoveredFile>>? groups=null)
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
            var printedPages = await Task.Run(() => PrintService.PrintAsync(pdfPaths, shotPaths, printer, options, progress, _operation!.Token,groups), _operation!.Token);
            Notice = printedPages>0?$"已提交 {printedPages} 页到「{printer ?? "默认打印机"}」。":"当前打印范围内没有凭证。";
            End("打印完成");
        }
        catch (OperationCanceledException) { End("已取消打印，已提交的页面无法撤回"); }
        catch (Exception ex) { Notice = UserMessage.From(ex); End("打印失败"); }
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
    public int PdfCount { get => _pdfCount; set => Set(ref _pdfCount, value); }
    private string _status = "";
    public string Status { get => _status; set => Set(ref _status, value); }
    private string _statusColor = "#B1C1CF";
    public string StatusColor { get => _statusColor; set => Set(ref _statusColor, value); }
    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    private bool _canOperate;
    public bool CanOperate
    {
        get => _canOperate;
        set
        {
            if (!Set(ref _canOperate, value)) return;
            Notify(nameof(ReviewDetail)); Notify(nameof(ReviewIssues)); Notify(nameof(AmountDifferences));
            Notify(nameof(HasReviewDetail));
        }
    }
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
                Notify(nameof(ReviewDetail)); Notify(nameof(ReviewIssues)); Notify(nameof(AmountDifferences)); Notify(nameof(HasReviewDetail)); Notify(nameof(HasDiscrepancy)); Notify(nameof(InvoicedText)); Notify(nameof(NoInvoiceText));
                Notify(nameof(SubstituteText)); Notify(nameof(VoidSubstituteText)); Notify(nameof(TotalPayableText));
                Notify(nameof(ShotCountText));
                Notify(nameof(ComparisonRows)); Notify(nameof(HasComparison)); Notify(nameof(PartialPayableText));
            }
        }
    }
    // 形态标志：来源 DiscoveredFile 在 scan 时已标注（Task 1），纯无票时 HasInvoiced=false
    public bool HasInvoiced => Source?.HasInvoiced ?? false;
    public bool HasNoInvoice => Source?.HasNoInvoice ?? false;
    // 替票：提取后从 ExtractedPdfs 的 Kind=Substitute 判断（scan 阶段未知，提取后才显现）
    public bool HasSubstitute => ExtractedPdfs?.Any(f => f.Kind == FinanceFileKinds.Substitute) ?? false;
    private string _importIssue = "";
    public string ImportIssue
    {
        get => _importIssue;
        set
        {
            if (!Set(ref _importIssue, value)) return;
            Notify(nameof(ReviewDetail)); Notify(nameof(ReviewIssues)); Notify(nameof(AmountDifferences));
            Notify(nameof(HasReviewDetail));
        }
    }

    public bool HasDiscrepancy => ImportIssue.Length > 0 || _summary?.Discrepancies.Count > 0 ||
        _summary?.Issues?.Count > 0 || _summary?.ScreenshotIssues.Count > 0 || RecognizeErrors?.Count > 0;
    public string ReviewDetail => string.Join("\n", new[] { ReviewIssues, AmountDifferences }
        .Where(message => message.Length > 0));
    public string ReviewIssues => string.Join("\n",
        new[] { ImportIssue }.Concat(_summary?.Issues ?? []).Concat(_summary?.ScreenshotIssues ?? [])
        .Concat((RecognizeErrors ?? []).Select(e => $"{EvidenceCaption(e.Purpose)}{e.Origin}　{e.Message}"))
        .Where(message => message.Length > 0));
    public string AmountDifferences => string.Join("\n", (_summary?.Discrepancies ?? [])
        .Select(d => $"{d.Field}　填报 {d.CellValue:N2}　重算 {d.RecognizedValue:N2}　差额 {d.Diff:+0.00;-0.00;0.00}"));

    private static string EvidenceCaption(string kind) => kind switch
    {
        FinanceFileKinds.Invoice => "正式发票 · ",
        FinanceFileKinds.Substitute => "替票 · ",
        FinanceFileKinds.Shot => "无票截图 · ",
        _ => "",
    };

    public bool HasReviewDetail => !string.IsNullOrEmpty(ReviewDetail);
    public string InvoiceCountText => CountText(FinanceFileKinds.Invoice, HasInvoiced);
    public string SubstituteCountText => CountText(FinanceFileKinds.Substitute, HasInvoiced);
    private string CountText(string kind, bool hasSheet) =>
        hasSheet && ExtractedPdfs != null ? ExtractedPdfs.Count(f => f.Kind == kind).ToString() : "—";
    // 截图数：提取后从 ExtractedPdfs 中 Kind=Shot 的条目统计（Task 2）
    private int _shotCount;
    public int ShotCount { get => _shotCount; set => Set(ref _shotCount, value); }
    public string ShotCountText => HasNoInvoice && ExtractedPdfs != null
        ? (ShotCount + (RecognizeErrors?.Count(e => e.Purpose == FinanceFileKinds.Shot) ?? 0)).ToString()
        : "—";
    // 按实际提取到的凭证显示有票、替票和无票。
    public string FormLabel
    {
        get
        {
            var parts = new List<string>();
            if (ExtractedPdfs?.Any(f => f.Kind == FinanceFileKinds.Invoice) == true) parts.Add("有票");
            if (HasSubstitute) parts.Add("替票");
            if (ExtractedPdfs?.Any(f => f.Kind == FinanceFileKinds.Shot) == true) parts.Add("无票");
            return parts.Count == 0 ? "—" : string.Join("+", parts);
        }
    }
    // 行展开区是否展开（点击行切换：点一下展开，再点同一行收起）
    private bool _isDetailsExpanded;
    public bool IsDetailsExpanded { get => _isDetailsExpanded; set => Set(ref _isDetailsExpanded, value); }
    public string InvoicedText => FormatAmount(HasInvoiced && _summary?.HasInvoiceAmount == true ? _summary.InvoicedAmount : null);
    public string NoInvoiceText => FormatAmount(HasNoInvoice && _summary?.HasNoInvoiceAmount == true ? _summary.NoInvoiceAmount : null);
    public string SubstituteText => FormatAmount(HasInvoiced && _summary?.HasSubstituteAmount == true ? _summary.SubstituteAmount : null);
    public string VoidSubstituteText => FormatAmount(HasInvoiced && HasNoInvoice &&
        _summary is { HasSubstituteAmount: true, HasNoInvoiceAmount: true } ? _summary.VoidSubstitute : null);
    public string TotalPayableText => FormatAmount(_summary?.TotalPayable);
    private static string FormatAmount(decimal? amount) => amount?.ToString("N2") ?? "—";
    public bool HasComparison => Summary?.AmountComparison is not null;
    public string? PartialPayableText => Summary is { Partial: true } summary
        ? $"本文件应付（表内） {FormatAmount(summary.AmountComparison is { Workbook: var book } ? book.InvoicedPayable ?? book.UnbilledPayable : summary.FilePayable)} · {(HasInvoiced ? "未开票" : "已开票")}页待核"
        : null;
    public IReadOnlyList<FinanceComparisonCell> ComparisonRows
    {
        get
        {
            if (Summary?.AmountComparison is not { Workbook: var workbook, Recomputed: var recomputed })
                return [];
            decimal?[] Values(FinanceAmounts amounts) => [
                amounts.Invoiced, amounts.Substitute, amounts.InvoicedPayable, amounts.Unbilled,
                amounts.VoidSubstitute, amounts.UnbilledPayable, amounts.TotalPayable
            ];
            var sheet = Values(workbook);
            var checkedValues = Values(recomputed);
            var rows = new List<FinanceComparisonCell>(24);
            rows.Add(new("报销单数据"));
            for (int i = 0; i < sheet.Length; i++)
            {
                var difference = sheet[i] - checkedValues[i];
                rows.Add(new(FormatAmount(sheet[i]), DifferenceLevel(difference, i == sheet.Length - 1)));
            }
            rows.Add(new("财务重算"));
            rows.AddRange(checkedValues.Select(amount => new FinanceComparisonCell(FormatAmount(amount))));
            rows.Add(new("差额"));
            for (int i = 0; i < sheet.Length; i++)
            {
                var difference = sheet[i] - checkedValues[i];
                rows.Add(new(difference?.ToString("+#,0.00;-#,0.00;0.00") ?? "—",
                    DifferenceLevel(difference, i == sheet.Length - 1)));
            }
            return rows.Select((cell, index) => cell with { Row = index / 8, Column = index % 8 }).ToArray();
        }
    }

    private static string DifferenceLevel(decimal? difference, bool total) =>
        difference is null or 0m ? "" : total ? "Total" : "Amount";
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
                Notify(nameof(InvoiceCountText));
                Notify(nameof(SubstituteCountText));
                Notify(nameof(ShotCountText));
                Notify(nameof(FormLabel));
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
        Status = inv.Correction==null?"成功":"人工纠正",
        StatusColor = "#6AD4CE",
        PdfPath = inv.Path,
        SourceInvoice = inv,
    };
    public static FinanceInvoiceRow Fail(int index, ImportProblem err) => new()
    {
        Index = index,
        Number = err.PartialInvoice?.Number ?? Path.GetFileName(err.Origin),
        Kind = err.PartialInvoice?.Kind is string kind ? ShortKind(kind) : "—",
        AmountText = err.PartialInvoice?.Amount is decimal amount ? $"{amount:N2}（待核对）" : "—",
        IssueDate = err.PartialInvoice?.IssueDate ?? "—",
        Status = err.Message, StatusColor = "#D9534F", PdfPath = err.Path,
    };
    internal static string ShortKind(string? kind)
        => kind?.Contains("退票费") == true ? "铁路退票费" : kind?.Contains("铁路") == true ? "铁路" :
            kind?.Contains("航空运输电子客票行程单") == true ? "航空行程单" :
            kind?.Contains("专用") == true ? "专票" : kind?.Contains("普通") == true ? "普票" : "其他";
    public static FinanceInvoiceRow Unknown(int index, string origin) => new()
    {
        Index = index, Number = Path.GetFileName(origin), Kind = "—",
        TaxRate = "—", TaxAmountText = "—", AmountText = "—", IssueDate = "—",
        Status = "未识别", StatusColor = "#B1C1CF", PdfPath = origin,
    };
}

// 每张原件显示一行，付款信息来自匹配到的 JSON 记录。
public sealed class FinanceShotRow : ObservableObject
{
    public int Index { get; init; }
    public string Date { get; init; } = "—";          // 付款日期（来自 meta）
    public string Category { get; init; } = "—";       // 费用类别（来自 meta）
    public decimal? Amount { get; init; }
    public string AmountText => Amount?.ToString("N2") ?? "—";
    public string Status { get; init; } = "";          // 已验证 / 截图异常
    public string StatusColor { get; init; } = "#B1C1CF";
    public string? ImagePath { get; init; }            // 提取截图的缓存路径（匹配到时非空）
    public string Sha256 { get; init; } = "";          // meta 记录的截图 hash（防篡改比对依据）
    public bool IsSuspicious { get; init; }            // 截图异常标记（驱动列表高亮）
    public bool CanPreview => !string.IsNullOrEmpty(ImagePath) && File.Exists(ImagePath);

    // 工厂：meta 一条 + 匹配到的截图文件（未匹配传 null）
    public static FinanceShotRow From(int index, DiscoveredFile shot, NoInvoicePayment? meta) => new()
    {
        Index = index,
        Date = string.IsNullOrEmpty(meta?.Date) ? "—" : meta.Date,
        Category = string.IsNullOrEmpty(meta?.Category) ? "—" : meta.Category,
        Amount = meta?.Amount,
        Sha256 = shot.Sha256,
        ImagePath = shot.Path,
        Status = meta != null ? "已匹配" : "未关联付款记录",
        StatusColor = meta != null ? "#6AD4CE" : "#D9534F",
        IsSuspicious = meta == null,
    };
}
