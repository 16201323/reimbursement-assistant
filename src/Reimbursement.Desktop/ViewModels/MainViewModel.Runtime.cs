using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Models;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.Services.Ocr;

namespace Reimbursement.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    public bool HistoryValidated { get; private set; }
    public bool IsDemo { get; }
    public ObservableCollection<ImportProblem> Issues { get; } = [];
    public AppSettings Settings { get; private set; } = new();
    public string RuntimeStatus { get; private set; } = "等待导入发票";
    public double RuntimeProgress { get; private set; }
    public bool IsIndeterminate { get; private set; }
    public ImageSource? PreviewImage { get; private set; }
    public bool IsPreviewBusy { get; private set; }
    public string PreviewMessage { get; private set; } = "选择发票以查看原件";
    public string? LastExportPath { get; private set; }
    internal string? LastExportSummary { get; private set; }
    public bool HasExport => LastExportPath != null;
    private string _taskDirectory = "", _historyFile = "";
    private readonly List<string> _ownedTaskDirectories = [];
    private readonly WorkerClient _worker = new();
    private readonly Dictionary<string,string> _firstRows = new();
    private readonly Dictionary<string,string> _firstFiles = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _operation, _previewOperation;
    private bool _shuttingDown;
    private int _issuesCountAtBegin;   // Begin 时的异常数快照；End 据此判定本次操作是否「新增」了异常，避免旧异常导致每次操作结束都重弹弹窗
    // 测试缝：无票截图导入前的 OCR 过滤器。生产用真实 WinRT 实现；单测可注入假过滤器驱动排除分支。
    internal Func<IReadOnlyList<string>, CancellationToken, Task<NoInvoiceImageGate.GateResult>>? NoInvoiceFilterOverride { get; set; }
    public event Action<string?>? ImportRequested;
    public event Action<string,TimeSpan>? ExportCompleted;
    public event Action? ExportStarted;
    public event Action<string>? ExportFailed;
    public event Action? AppendRequested, IssuesChanged;
    // ExportRequested 携带导出模式（invoiced/uninvoiced/all），由导出组合按钮的下拉项传入
    public event Action<string>? ExportRequested;
    public RelayCommand OpenFileCommand { get; private set; } = null!;
    public RelayCommand OpenFolderCommand { get; private set; } = null!;

    public RelayCommand LocateFirstCommand { get; private set; } = null!;
    public RelayCommand OpenExportCommand { get; private set; } = null!;
    private CompanyProfile CurrentCompany => Settings.Companies.FirstOrDefault(c=>c.Name==Company) ?? throw new InvalidDataException("请先配置公司名称与税号");
    private string MonthKey => $"{Year:D4}-{Month:D2}";
    private void InitializeReal()
    {
        try{Settings=SettingsStore.Load();}catch(Exception ex){Notice="配置读取失败，请检查公司配置。"+UserMessage.From(ex);LocalFiles.Log("读取配置",ex);}
        ReloadCompanies();ResetReal();
        OpenFileCommand=new(p=>OpenFile(p as InvoiceRow ?? SelectedInvoice,false));
        OpenFolderCommand=new(p=>OpenFile(p as InvoiceRow ?? SelectedInvoice,true));

        LocateFirstCommand=new(_=>{if(SelectedInvoice?.FirstRowId is not {} first)return;Category="全部";var target=Invoices.FirstOrDefault(i=>i.RowId==first);if(target!=null)ActivePurpose=target.Purpose;SelectedInvoice=target;if(SelectedInvoice is null)Notice="首张已移除；重复票不会自动转正。";});
        OpenExportCommand=new(p=>{try{LocalFiles.Open(LastExportPath,p as string=="folder");}catch(Exception ex){Report(ex);}},_=>LastExportPath!=null);
    }

    public void ReloadCompanies()
    {
        var previous=Company;Companies.Clear();foreach(var c in Settings.Companies)Companies.Add(c.Name);
        if(CanChangeCompany||string.IsNullOrEmpty(_company)||!Companies.Contains(_company))_company=Companies.Contains(previous)?previous:Companies.FirstOrDefault()??"";
        Refresh();
    }
    private string _taskId=Guid.NewGuid().ToString("N");
    public string? PartialHistoryWarning {get;private set;}
    private void ResetReal()
    {
        _taskId=Guid.NewGuid().ToString("N");PartialHistoryWarning=null;HistorySummary=null;NoInvoiceDuplicateNotice="";
        _previewOperation?.Cancel();_previewGeneration++;_previewCache.Clear();IsPreviewBusy=false;HistoryValidated=false;_taskDirectory=LocalFiles.NewTaskDirectory();_ownedTaskDirectories.Add(_taskDirectory);_historyFile="";
        SelectedNoInvoice=null;NoInvoicePayments.Clear();   // 新任务清空无票记录，合计自动归零
        foreach(var row in Invoices)row.PropertyChanged-=RowChanged;
        Invoices.Clear();Issues.Clear();_firstRows.Clear();_firstFiles.Clear();_purposeSelections.Clear();_activePurpose=InvoicePurposes.Monthly;_selected=null;_category="全部";_exported=false;IsAppend=false;IsBusy=false;_year=DateTime.Today.Year;_month=DateTime.Today.Month;
        PreviewImage=null;RuntimeStatus="等待导入发票";Notice="";LastExportPath=null;LastExportSummary=null;VisibleInvoices.Refresh();Refresh();
    }
    private void Begin(string stage, bool markDirty = true)
    {
        // 快照当前异常数：End 时仅当 Issues 比此快照多（本次操作新增了异常）才弹出异常窗；
        // 旧异常按设计保留在列表供手动查看，不应因列表非空而在每次成功操作后重弹。
        _issuesCountAtBegin = Issues.Count;
        _operation?.Dispose();_operation=new();IsBusy=true;_cancelling=false;_elapsed=0;if(markDirty)_exported=false;RuntimeStatus=stage;RuntimeProgress=0;Refresh();
    }
    private void End(string status,bool showExistingIssues=true)
    // showExistingIssues=false（导出路径）：永不通过 End 弹窗；true 时仅当本次操作新增了异常（Issues.Count > 快照）才弹窗，
    // 旧异常保留在列表但不重弹。导出失败改走 ExportFailed 错误对话框（ReportExportFailure 已显式传 false），保持一次失败不弹两窗。
    {IsBusy=false;_cancelling=false;IsIndeterminate=false;RuntimeStatus=status;Refresh();if(showExistingIssues&&Issues.Count>_issuesCountAtBegin&&!_shuttingDown)IssuesChanged?.Invoke();}
    // 测试缝：驱动一次 Begin→End，供 IssuesPopupChecks 验证「无新增异常不弹窗」。生产路径由各操作方法调用 Begin/End。
    internal void BeginForTest(string stage) => Begin(stage);
    internal void EndForTest(string status, bool showExistingIssues = true) => End(status, showExistingIssues);
    private void WorkerProgress(string stage,int done,int total) => Application.Current.Dispatcher.BeginInvoke(new Action(()=>
    {RuntimeStatus=total>0?$"{stage} {done}/{total}":$"{stage} · 已发现 {done} 个 PDF";IsIndeterminate=total==0;RuntimeProgress=total>0?done*100d/total:0;Refresh();}));
    public void Report(Exception ex,string? path=null)
    {
        // 原始异常只写入日志，界面统一展示中文友好提示，避免英文系统错误直接抛给用户。
        LocalFiles.Log("处理失败",ex);if(_shuttingDown)return;var message=UserMessage.From(ex);Notice=message;Issues.Add(new(path??"任务",message,path,ProblemSeverity.Error));IssuesChanged?.Invoke();
    }
    private static InvoiceRow From(Invoice? data,string path,string origin,string[] sources,string? error=null,bool historical=false,string? id=null,string purpose=InvoicePurposes.Monthly,string sha256="",PartialInvoice? partial=null) => new()
    {
        PdfSha256=data?.Sha256??sha256,RecognitionError=error??"",Purpose=data?.Purpose??purpose,RowId=id??Guid.NewGuid().ToString("N"),Data=data,PartialData=partial,OriginalPath=path,SourceFiles=sources,FileName=origin.Split('→').Last().Trim(),Source=origin,
        InvoiceNumber=data?.Number??partial?.Number??"未识别",Category=data?.Category??partial?.Category??"未识别",
        Buyer=data?.Buyer??partial?.Buyer??"未识别",
        Date=(data?.Date??partial?.Date) is string date?DateTime.ParseExact(date,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture):DateTime.MinValue,
        DateSource=data?.DateSource??partial?.DateSource??"未识别",Amount=data?.Amount??partial?.Amount??0,Pages=data?.Pages??partial?.Pages??1,
        Status=data is null?error?.Contains("含多张发票")==true?"含多张发票":"识别失败":"可报销",Explanation=error??"字段识别完成，原件未修改。",IsHistorical=historical
    };
    private void AddRow(InvoiceRow row){row.IsIncluded=row.IsEligible;row.PropertyChanged+=RowChanged;Invoices.Add(row);}
    private void PruneLedger()
    {
        foreach(var key in _firstRows.Keys.Where(k=>!Invoices.Any(r=>r.Data?.Identity==k)).ToArray())_firstRows.Remove(key);
        foreach(var key in _firstFiles.Keys.Where(k=>!Invoices.Any(r=>r.PdfSha256==k)).ToArray())_firstFiles.Remove(key);
        Revalidate();
    }
    private void Revalidate()
    {
        if(IsDemo||!Settings.Companies.Any(c=>c.Name==Company))return;
        foreach(var row in Invoices.Where(r=>r.PdfSha256.Length>0))_firstFiles.TryAdd(row.PdfSha256,row.RowId);
        var groups=Invoices.Where(r=>r.Data!=null).GroupBy(r=>r.Data!.Identity).ToDictionary(g=>g.Key,g=>g.ToArray());
        var conflicts=groups.ToDictionary(g=>g.Key,g=>g.Value.Select(r=>(r.Data!.Amount,r.Data.Date,Buyer:BusinessRules.Normalize(r.Data.Buyer))).Distinct().Skip(1).Any());
        foreach(var row in Invoices)
        {
            var fileFirst=row.PdfSha256.Length>0?_firstFiles[row.PdfSha256]:row.RowId;
            var invoice=row.Data;
            if(invoice==null)
            {
                if(fileFirst!=row.RowId)
                {
                    row.FirstRowId=fileFirst;
                    row.SetState("重复发票",DuplicateReason(fileFirst)+" 原始识别结果："+row.RecognitionError);
                }
                continue;
            }
            if(!_firstRows.TryGetValue(invoice.Identity,out var first)){first=fileFirst;_firstRows.Add(invoice.Identity,first);}
            row.FirstRowId=fileFirst!=row.RowId?fileFirst:first;
            bool conflict=conflicts[invoice.Identity];
            var status=conflict?"同号信息冲突":row.FirstRowId!=row.RowId?"重复发票":BusinessRules.Validate(invoice,CurrentCompany,MonthKey);
            var reason=status switch
            {
                "重复发票"=>DuplicateReason(row.FirstRowId!),
                "非本月"=>$"归属月份 {invoice.Date[..7]}，当前任务 {MonthKey}",
                "识别失败"=>BusinessRules.BuyerInformationIssue(invoice) ?? status,
                "抬头不符" or "税号不符"=>BusinessRules.DescribeBuyerMismatch(invoice,CurrentCompany),
                "可报销"=>"可报销本次报销；未进行联网真伪查验。",
                _=>status
            };
            if (invoice.Correction != null) reason = "人工纠正记录已应用。" + reason;
            row.SetState(status,reason);
            // 方案A：历史票校验异常时不再抛错中断，而是按正常状态显示（异常行可被取消选择/移除）。
        }
        VisibleInvoices.SortDescriptions.Clear();VisibleInvoices.SortDescriptions.Add(new(nameof(InvoiceRow.Date),System.ComponentModel.ListSortDirection.Ascending));VisibleInvoices.SortDescriptions.Add(new(nameof(InvoiceRow.Category),System.ComponentModel.ListSortDirection.Ascending));
        // 重判无票记录的月份归属：改月/改公司后，跨月行自动取消纳入、不计入合计与导出（与导入注入同口径；确认态不受影响）
        foreach (var r in NoInvoicePayments) { r.TaskYear = Year; r.TaskMonth = Month; }
        VisibleInvoices.Refresh();Refresh();
    }
    private string DuplicateReason(string first)
    {
        var owner=Invoices.FirstOrDefault(r=>r.RowId==first);
        return owner==null?"首张已移除。请移除该票的全部相关项后重新导入；重复票不会自动转正。"
            // 页签显示名与主界面一致：有票报销 / 替票
            : $"同一PDF或同票仅首张具有可选资格；首张位于{(owner.Purpose==InvoicePurposes.Monthly?"有票报销":"替票")}。请定位首张核对或纠正，副本不可报销。";
    }
    private async Task<InvoiceRow> RecognizeRowAsync(string path, string origin, string[] sources, string purpose,
        string sha256, string? id = null)
    {
        WorkerResult result;
        try
        {
            result = await _worker.RunAsync(new("parse", _taskDirectory, Inputs: [origin], File: path,
                IncludePartialInvoice: true), _operation!.Token);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            LocalFiles.Log("识别失败", ex);
            result = new(Errors: [new(origin, UserMessage.From(ex), path, ProblemSeverity.Error)]);
        }
        if (result.Invoices?.SingleOrDefault() is Invoice invoice)
            return From(invoice with { SourceFiles = sources, Purpose = purpose }, path, origin, sources, id: id);
        var message = UserMessage.FromText(result.Errors?.FirstOrDefault()?.Message ?? "识别失败：未返回发票识别结果");
        Issues.Add(new(origin, message, path, ProblemSeverityRules.ForRecognition(message), purpose));
        return From(null, path, origin, sources, message, id: id, purpose: purpose, sha256: sha256, partial: result.PartialInvoice);
    }

    public async Task ImportAsync(string[] paths)
    {
        if(IsBusy||IsCorrecting||paths.Length==0)return;
        try{_=CurrentCompany;}catch(Exception ex){Report(ex);return;}
        // 无票页签走截图导入：只扫描图片、不做 PDF 识别
        if(ActivePurpose==InvoicePurposes.NoInvoice){await ImportNoInvoiceAsync(paths);return;}
        var purpose=ActivePurpose;Begin("扫描文件");IsIndeterminate=true;var discovered=new List<DiscoveredFile>();int next=0;
        try
        {
            var found=await _worker.RunAsync(new("discover",_taskDirectory,Inputs:paths),_operation!.Token,WorkerProgress);
            discovered=found.Files??[];foreach(var error in found.Errors??[])Issues.Add(error with {Message=UserMessage.FromText(error.Message), Purpose=purpose});
            for(;next<discovered.Count;next++)
            {
                _operation.Token.ThrowIfCancellationRequested();var file=discovered[next];RuntimeStatus=$"识别 {next+1}/{discovered.Count}";IsIndeterminate=false;RuntimeProgress=next*100d/discovered.Count;Refresh();
                var row=await RecognizeRowAsync(file.Path,file.Origin,file.Sources,purpose,file.Sha256);
                AddRow(row);Revalidate();if(SelectedInvoice==null && row.Purpose==ActivePurpose)SelectedInvoice=row;
            }
            Notice=$"已处理 {discovered.Count} 个 PDF；{ProblemCount} 张不可报销。";End("导入完成");
        }
        catch(OperationCanceledException)
        {
            foreach(var file in discovered.Skip(next)){var row=From(null,file.Path,file.Origin,file.Sources,"已取消，未处理",purpose:purpose,sha256:file.Sha256);row.SetState("已取消","本次未识别，不纳入报销。可重新识别或移除。");AddRow(row);}
            Revalidate();End("已取消并完成结算；文件发现若未结束，数量未完整统计");
        }
        catch(Exception ex){Report(ex);End("导入未完成，请查看异常详情");}
    }
    // 无票截图导入：discover 仅扫描图片（ImagesOnly），不做识别；复制进任务目录，按 Sha256 去重，未确认不计入合计
    internal async Task ImportNoInvoiceAsync(string[] paths,bool manual=false)
    {
        NoInvoiceDuplicateNotice = "";
        Begin("扫描付款截图", markDirty:false); IsIndeterminate=true;
        try
        {
            var found=await _worker.RunAsync(new("discover",_taskDirectory,Inputs:paths,ImagesOnly:true),_operation!.Token,WorkerProgress);
            var discovered=found.Files??[];
            foreach(var error in found.Errors??[])Issues.Add(error with{Message=UserMessage.FromText(error.Message), Purpose=InvoicePurposes.NoInvoice});
            if(discovered.Count==0){Notice="未发现可导入的图片（支持 PNG/JPG/JPEG，可来自文件夹或 ZIP/RAR）。";End("未发现截图");return;}
            // 已在任务中的截图直接跳过，避免同一原图再次做 OCR 或被误判为非账单。
            var existingHashes = NoInvoicePayments.Select(row => row.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var newFiles = discovered.Where(file => !existingHashes.Contains(file.Sha256)).ToList();
            int skipped = discovered.Count - newFiles.Count;
            if (newFiles.Count == 0)
            {
                Notice = NoInvoiceDuplicateNotice = $"已跳过 {skipped} 张重复截图，未新增记录。";
                End("截图查重完成");
                return;
            }
            // 无票页签白名单：只有微信/支付宝付款账单详情截图才放行。discover 返回后、复制前批量 OCR：
            //   - 非账单（发票/客票/列表条目等）→ 不复制不入列表，记入 Issues 弹窗可见名单防误判丢图；
            //   - 账单 → 复用本次 OCR 提取日期/金额/类别预填进行，用户仍可修改并点「确认」。
            // OCR 引擎不可用或整体异常时降级：照常导入，日期和金额留空，类别用默认值。
            var imagePaths=newFiles.Select(f=>f.Path).Where(p=>!string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            NoInvoiceImageGate.GateResult gate;
            try
            {
                RuntimeStatus="识别截图内容";IsIndeterminate=true;Refresh();
                var filterFn=NoInvoiceFilterOverride??NoInvoiceImageGate.Shared.FilterAsync;
                gate=manual ? new(new(),false,"已转人工复核。") : await filterFn(imagePaths,_operation.Token);
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex)
            {
                LocalFiles.Log("无票截图识别失败",ex);
                gate=new NoInvoiceImageGate.GateResult(new Dictionary<string, NoInvoiceImageGate.ImageDecision>(StringComparer.OrdinalIgnoreCase),false,
                    "截图自动识别失败，已改为正常导入（请手动核对金额与日期）。");
            }
            var dir=Path.Combine(_taskDirectory,"NoInvoice");Directory.CreateDirectory(dir);
            int added=0,rejected=0;
            foreach(var file in newFiles)
            {
                _operation.Token.ThrowIfCancellationRequested();
                // 白名单闸门：未放行的图不复制不入列表，记入 Issues 可见名单
                if (existingHashes.Contains(file.Sha256)) { skipped++; continue; }
                gate.Decisions.TryGetValue(file.Path,out var decision);
                if(decision is { Accepted:false })
                {
                    rejected++;
                    var origin=string.IsNullOrEmpty(file.Origin)?Path.GetFileName(file.Path):file.Origin;
                    // 原因文案精简：非付款账单（发票/客票/列表/流水等被闸门拒收的图统一显示此项，避免冗长）
                    Issues.Add(new ImportProblem(origin,"非付款账单",file.Path,Purpose:InvoicePurposes.NoInvoice));
                    continue;
                }
                try
                {
                    // 复制到任务目录，原文件保留；同 Sha256 已存在则跳过避免重复行
                    var ext=Path.GetExtension(file.Path);
                    var dest=Path.Combine(dir,file.Sha256+ext);
                    if(!File.Exists(dest))File.Copy(file.Path,dest,true);
                    var category = string.IsNullOrWhiteSpace(decision?.Category)
                        ? PaymentInfoExtractor.DefaultCategory : decision.Category;
                    var row=new NoInvoiceRow
                    {
                        Sha256=file.Sha256,StoredPath=dest,Origin=file.Origin,
                        Prefilled=decision?.Date!=null || decision?.Amount!=null || category!=PaymentInfoExtractor.DefaultCategory,
                        Date=decision?.Date??DateTime.MinValue,
                        Category=category,
                        AmountInput=decision?.Amount?.ToString(System.Globalization.CultureInfo.InvariantCulture)??"",
                        // 备注（付款方留言等）既参与类别判断，也展示在备注列供核对
                        Note=decision?.Note??"",
                        Confirmed=false
                    };
                    // 注入当前任务年月，让行模型据此判定「月份不符」：跨月截图状态标红、不可纳入、不计入合计与导出（确认仍可手工点）
                    row.TaskYear=Year;row.TaskMonth=Month;
                    NoInvoicePayments.Add(row); added++;
                    existingHashes.Add(file.Sha256);
                    if(SelectedNoInvoice==null)SelectedNoInvoice=row;
                }
                catch(Exception ex){Issues.Add(new(file.Origin,"截图读取失败："+UserMessage.From(ex),file.Path,ProblemSeverity.Error,InvoicePurposes.NoInvoice));LocalFiles.Log("无票截图导入失败",ex);}
            }
            // 提示文案：被拦截清单已记入「读取与识别异常」弹框（黄色），底部 Notice 不再罗列文件名避免过长；
            // OCR 降级 → 说明未识别；否则原提示。
            string notice;
            if(rejected>0)
            {
                notice=skipped>0
                    ? $"已导入 {added} 张，跳过 {skipped} 张重复；自动排除 {rejected} 张非账单图片，详见「读取与识别异常」。已自动识别的金额/日期请到右侧核对，点「确认」后才会计入合计与导出。"
                    : $"已导入 {added} 张；自动排除 {rejected} 张非账单图片，详见「读取与识别异常」。已自动识别的金额/日期请到右侧核对，点「确认」后才会计入合计与导出。";
            }
            else if(!gate.EngineAvailable)
            {
                var degrade=gate.Notice??"OCR 不可用，未自动识别，已全部导入。";
                notice=skipped>0
                    ? $"已导入 {added} 张，跳过 {skipped} 张重复；{degrade}请手动核对金额与日期并点「确认」。"
                    : $"已导入 {added} 张；{degrade}请手动核对金额与日期并点「确认」。";
            }
            else
            {
                notice=skipped>0
                    ? $"已导入 {added} 张截图，跳过 {skipped} 张重复；已自动识别金额/日期，请到右侧核对并点「确认」后才会计入合计与导出。"
                    : $"已导入 {added} 张截图；已自动识别金额/日期，请到右侧核对并点「确认」后才会计入合计与导出。";
            }
            if (skipped > 0)
                NoInvoiceDuplicateNotice = $"已跳过 {skipped} 张重复截图，本次新增 {added} 张。";
            Notice=notice;
            End("截图导入完成");
        }
        catch(OperationCanceledException){End("已取消导入");}
        catch(Exception ex){Report(ex);End("截图导入未完成");}
    }
    private async Task RetryRealAsync(InvoiceRow? row)
    {
        if(IsBusy||IsCorrecting||row?.OriginalPath==null)return;var wasIncluded=row.IsIncluded;var wasEligible=row.IsEligible;Begin("重新识别一张发票");row.SetRetrying(true);
        try
        {
            var updated=await RecognizeRowAsync(row.OriginalPath,row.Source,row.SourceFiles,row.Purpose,row.PdfSha256,row.RowId);
            updated.IsIncluded = wasEligible ? wasIncluded : updated.IsEligible;
            var index=Invoices.IndexOf(row);row.PropertyChanged-=RowChanged;updated.PropertyChanged+=RowChanged;Invoices[index]=updated;Revalidate();if(wasEligible&&updated.IsEligible)updated.IsIncluded=wasIncluded;SelectedInvoice=updated;End("重新识别完成");
        }
        catch(Exception ex)
        {
            var message=ex is OperationCanceledException?"已取消重新识别":UserMessage.From(ex);
            var failed=From(null,row.OriginalPath,row.Source,row.SourceFiles,message,id:row.RowId,purpose:row.Purpose,sha256:row.PdfSha256,partial:row.PartialData);
            if(ex is OperationCanceledException)failed.SetState("已取消",message);
            var index=Invoices.IndexOf(row);row.PropertyChanged-=RowChanged;failed.PropertyChanged+=RowChanged;Invoices[index]=failed;
            Revalidate();SelectedInvoice=failed;
            if(ex is not OperationCanceledException)Report(ex,row.OriginalPath);End("重新识别结束");
        }
    }
    internal FinanceSummary? HistorySummary { get; private set; }

    public async Task ReadHistoryAsync(string path)
    {
        if(IsBusy)return;HistoryValidated=false;HistorySummary=null;Begin("读取历史报销单");
        try
        {
            var result=await _worker.RunAsync(new("history",_taskDirectory,File:path),_operation!.Token,WorkerProgress);
            if(!DateTime.TryParseExact(result.Month+"-01","yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var historyMonth))
                throw new InvalidDataException("无法确定历史报销月份");
            var context=result.Summary?.Context;
            var company=Settings.Companies.FirstOrDefault(c=>result.Invoices!.Count>0
                ? result.Invoices.All(i=>BusinessRules.Validate(i,c,result.Month!)=="可报销")
                : c.Name==(context?.Company??Company))??throw new InvalidDataException("历史购买方名称及税号未匹配公司配置，请检查公司及月份");
            _taskId=context?.TaskId??Guid.NewGuid().ToString("N");
            PartialHistoryWarning=result.Summary?.Partial==true
                ? $"单页历史仅恢复本页原件。再次导出将按当前所选凭证重新对冲，请补齐另一页凭证或使用完整报销单。"
                : null;
            NoInvoiceDuplicateNotice="";
            SelectedNoInvoice=null;NoInvoicePayments.Clear();   // 先清空，再从历史 result.NoInvoicePayments 恢复
            foreach(var row in Invoices)row.PropertyChanged-=RowChanged;Invoices.Clear();_firstRows.Clear();_firstFiles.Clear();Issues.Clear();
            _company=company.Name;_year=historyMonth.Year;_month=historyMonth.Month;IsAppend=true;_historyFile=path;_purposeSelections.Clear();_activePurpose=InvoicePurposes.Monthly;
            foreach(var invoice in result.Invoices!)AddRow(From(invoice,invoice.Path,invoice.Origin,[],historical:true));
            // 恢复无票记录到 UI：Worker 已从历史报销单 OLE 提取图片到任务目录并回填 Path；旧版无未开票 sheet 时返回 null，LoadNoInvoicePayments 已做 null 防御
            LoadNoInvoicePayments(result.NoInvoicePayments);
            HistorySummary = result.Summary;
            Revalidate();HistoryValidated=true;if(Invoices.Count==0)ActivePurpose=InvoicePurposes.NoInvoice;SelectedInvoice=Invoices.FirstOrDefault(r=>r.Purpose==ActivePurpose);Notice=PartialHistoryWarning??"历史原件及每日金额已校验，原报销单只读保留。";End("历史报销单已载入");
        }
        catch(Exception ex){Report(ex,path);End("历史报销单未载入");}
    }
    public async Task ExportAsync(string target, string mode = "all")
    {
        if (IsCorrecting) { BlockCorrectionSwitch(); return; }
        if(!CanExport)return;
        // 模式归一化：非法值一律按全部导出，防御命令参数被篡改或快捷键无参调用
        mode = mode is "invoiced" or "uninvoiced" or "all" ? mode : "all";
        if(!IsAppend && Path.GetFullPath(LocalFiles.Template()).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)){ReportExportFailure(new InvalidOperationException("不能覆盖只读模板，请另存结果"),target);return;}
        if(Invoices.Any(r=>r.OriginalPath!=null&&Path.GetFullPath(r.OriginalPath).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)) || IsAppend&&Path.GetFullPath(_historyFile).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase))
        {ReportExportFailure(new InvalidOperationException("不能覆盖原始发票或历史报销单，请另存为新文件"),target);return;}
        var selected=Invoices.Where(r=>r.IsIncluded).Select(r=>r.Data??throw new InvalidDataException("所选发票数据缺失")).ToList();
        // 仅已纳入无票参与对冲与导出；未纳入记录不计入（BuildNoInvoicePayments 已按 IsIncluded && IsMonthMatch 过滤）
        var noInvoices=BuildNoInvoicePayments();
        var screenshotRows = NoInvoicePayments.Where(row => row.IsIncluded && row.IsEligible).ToArray();
        var exportWatch=System.Diagnostics.Stopwatch.StartNew();
        string temp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!,"."+Guid.NewGuid().ToString("N")+".xlsx");
        Begin("核对截图原件", markDirty: false);IsIndeterminate=true;Refresh();
        bool published=false;
        try
        {
            ExportStarted?.Invoke();
            var excluded = await CheckScreenshotAttachmentsAsync(screenshotRows, _operation!.Token);
            foreach (var (row, reason) in excluded)
            {
                row.SetAttachmentProblem(reason);
                Issues.Add(new(row.Origin, reason, row.StoredPath, Purpose: InvoicePurposes.NoInvoice));
            }
            if (excluded.Count > 0)
            {
                var hashes = excluded.Select(item => item.Row.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase);
                noInvoices.RemoveAll(payment => hashes.Contains(payment.Sha256));
            }
            if (mode == "uninvoiced" && noInvoices.Count == 0 || mode == "invoiced" && selected.Count == 0
                || selected.Count == 0 && noInvoices.Count == 0)
                throw new InvalidDataException("所选导出范围没有可导出的凭证，请在列表查看禁选原因或切换导出范围。");

            decimal billed = selected.Where(invoice => invoice.Purpose == InvoicePurposes.Monthly).Sum(invoice => invoice.Amount);
            decimal substitute = selected.Where(invoice => invoice.Purpose == InvoicePurposes.Substitute).Sum(invoice => invoice.Amount);
            decimal unbilled = noInvoices.Sum(payment => payment.Amount);
            var payable = mode switch
            {
                "invoiced" => AmountMath.InvoicedPayable(billed, substitute, unbilled),
                "uninvoiced" => AmountMath.NoInvoicePayable(substitute, unbilled),
                _ => AmountMath.TotalPayable(billed, unbilled)
            };
            var exportDirectory=Path.Combine(_taskDirectory,"Exports",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(exportDirectory);
            var generated=Path.Combine(exportDirectory,"报销单.xlsx");
            await _worker.RunAsync(new("export",exportDirectory,Source:IsAppend?_historyFile:LocalFiles.Template(),Target:generated,Month:MonthKey,Office:Settings.Office,Invoices:selected,NewWorkbook:!IsAppend,NoInvoicePayments:noInvoices, ExportMode:mode, TypographySource:LocalFiles.Template(), TaskId:_taskId, Company:Company),_operation!.Token,WorkerProgress);
            RuntimeStatus="核验完成，正在保存报销单";Refresh();
            await using(var input=new FileStream(generated,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true))
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
            {await input.CopyToAsync(output,_operation.Token);await output.FlushAsync(_operation.Token);}
            _operation.Token.ThrowIfCancellationRequested();
            File.Move(temp,target,true);LastExportPath=target;
            _exported=!(mode=="invoiced" && noInvoices.Count>0 || mode=="uninvoiced" && selected.Count>0)
                && PendingNoInvoiceCount == 0 && selected.SequenceEqual(Invoices.Where(row => row.IsIncluded).Select(row => row.Data))
                && noInvoices.SequenceEqual(BuildNoInvoicePayments());
            var modeLabel=mode switch{"invoiced"=>"已开票报销单","uninvoiced"=>"未开票报销单",_=>"全部报销单"};
            LastExportSummary = $"本文件应付 ¥{payable:N2}。替票无效 ¥{AmountMath.VoidSubstitute(substitute, unbilled):N2}。"
                + (excluded.Count == 0 ? "" : $"{excluded.Count} 笔截图原件缺失或已变化，已排除，详见异常详情。")
                + (_exported ? "" : "当前任务仍有未导出内容。");
            Notice = $"已导出{modeLabel}，{LastExportSummary}";
            End("导出及原件核验完成",showExistingIssues:false);exportWatch.Stop();published=true;
        }
        catch(OperationCanceledException){End("已取消导出，原有文件未改动",showExistingIssues:false);}
        catch(Exception ex){ReportExportFailure(ex,target);}
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}}
        if(published)ExportCompleted?.Invoke(target,exportWatch.Elapsed);
    }
    private static async Task<List<(NoInvoiceRow Row, string Reason)>> CheckScreenshotAttachmentsAsync(
        NoInvoiceRow[] screenshots, CancellationToken token)
    {
        var excluded = new List<(NoInvoiceRow, string)>();
        foreach (var row in screenshots)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(row.StoredPath)) { excluded.Add((row, "截图缺失，请移除此行后重新导入")); continue; }
            try
            {
                await using var input = new FileStream(row.StoredPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
                var hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(input, token).ConfigureAwait(false));
                if (!hash.Equals(row.Sha256, StringComparison.OrdinalIgnoreCase)) excluded.Add((row, "截图已变化，请移除此行后重新导入"));
            }
            catch (IOException) { excluded.Add((row, "截图无法读取，请移除此行后重新导入")); }
            catch (UnauthorizedAccessException) { excluded.Add((row, "截图无法读取，请移除此行后重新导入")); }
        }
        return excluded;
    }
    private void ReportExportFailure(Exception ex,string target)
    {
        LocalFiles.Log("报销单导出失败",ex);if(_shuttingDown)return;
        var message=UserMessage.From(ex);Notice="报销单未能导出："+message;
        Issues.Add(new("本次报销单导出",message,target,Purpose:""));End("导出失败，未发布结果文件",showExistingIssues:false);
        ExportFailed?.Invoke("报销单未能导出，未生成新的成功文件。\n\n"+message);
    }
    private int _previewGeneration;
    private readonly PreviewImageCache _previewCache = new();
    private async Task LoadPreviewAsync()
    {
        // 无票页签直接加载磁盘截图原件，不经过 Worker 预览渲染
        if(IsNoInvoice){await LoadNoInvoicePreviewAsync();return;}
        _previewOperation?.Cancel();_previewOperation?.Dispose();_previewOperation=new();int generation=++_previewGeneration;
        var token=_previewOperation.Token;var row=SelectedInvoice;int page=Page;
        try
        {
            if(row?.OriginalPath==null||!File.Exists(row.OriginalPath)){PreviewImage=null;PreviewMessage="此条目尚无可打开的 PDF 原件";Notify(nameof(PreviewImage));return;}
            var key=PreviewImageCache.Key(row.OriginalPath,page);
            if(_previewCache.TryGet(key,out var cached))
            {PreviewImage=cached;PreviewMessage="";Notify(nameof(PreviewImage));return;}
            PreviewImage=null;PreviewMessage="正在渲染原件…";IsPreviewBusy=true;Notify(nameof(PreviewImage));Refresh();
            var result=await _worker.RunAsync(new("preview",_taskDirectory,File:row.OriginalPath,Page:page),token);
            if(generation!=_previewGeneration)return;
            var image=await Task.Run(()=>
            {
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(result.PreviewPath!);bitmap.EndInit();bitmap.Freeze();return bitmap;
            },token);
            if(generation!=_previewGeneration)return;
            if(PreviewImageCache.Key(row.OriginalPath,page)!=key){PreviewMessage="PDF原件已变化，请重新选择发票预览。";return;}
            _previewCache.Put(key,image);PreviewImage=image;Notify(nameof(PreviewImage));PreviewMessage="";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(generation==_previewGeneration){PreviewMessage="预览失败："+UserMessage.From(ex);LocalFiles.Log("预览失败",ex);}}
        finally{if(generation==_previewGeneration){IsPreviewBusy=false;Refresh();}}
    }
    // 无票截图预览：直接从任务目录加载图片原件（BitmapImage 缓存到内存后 Freeze，避免锁文件）
    private async Task LoadNoInvoicePreviewAsync()
    {
        _previewOperation?.Cancel();_previewOperation?.Dispose();_previewOperation=new();int generation=++_previewGeneration;var token=_previewOperation.Token;
        try
        {
            var row=SelectedNoInvoice;
            if(row==null||string.IsNullOrEmpty(row.StoredPath)||!File.Exists(row.StoredPath))
            {
                if (row is { StoredPath.Length: > 0 }) row.SetAttachmentProblem("截图缺失，请移除此行后重新导入");
                PreviewImage=null;PreviewMessage=row?.ExclusionReason??(HasNoInvoice?"选择截图以查看原件":"暂无截图，导入后可预览");
                Notify(nameof(PreviewImage));return;
            }
            var key=PreviewImageCache.Key(row.StoredPath,1);
            if(_previewCache.TryGet(key,out var cached)){PreviewImage=cached;PreviewMessage="";Notify(nameof(PreviewImage));return;}
            PreviewImage=null;PreviewMessage="正在加载截图…";IsPreviewBusy=true;Notify(nameof(PreviewImage));Refresh();
            var image=await Task.Run(()=>
            {
                var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(row.StoredPath);bitmap.EndInit();bitmap.Freeze();return bitmap;
            },token);
            if(generation!=_previewGeneration)return;
            if(PreviewImageCache.Key(row.StoredPath,1)!=key){PreviewMessage="截图已变化，请重新选择。";return;}
            _previewCache.Put(key,image);PreviewImage=image;Notify(nameof(PreviewImage));PreviewMessage="";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(generation==_previewGeneration){PreviewMessage="截图预览失败："+UserMessage.From(ex);LocalFiles.Log("截图预览失败",ex);}}
        finally{if(generation==_previewGeneration){IsPreviewBusy=false;Refresh();}}
    }
    private void OpenFile(InvoiceRow? row,bool folder){try{LocalFiles.Open(row?.OriginalPath,folder);}catch(Exception ex){Report(ex,row?.OriginalPath);}}
    public void Stop(){_operation?.Cancel();_previewOperation?.Cancel();}
    public async Task ShutdownAsync()
    {
        _shuttingDown=true;Stop();_previewCache.Clear();await WorkerClient.StopAllAsync();
        var root=Path.GetFullPath(Path.Combine(SettingsStore.Root,"Tasks"))+Path.DirectorySeparatorChar;
        foreach(var dir in _ownedTaskDirectories)
        {
            var path=Path.GetFullPath(dir);if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))continue;
            try{Directory.Delete(path,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    public async Task StartUpdateAsync()
    {
        if(!CanInstallUpdate||Update.DownloadedPackage==null)throw new InvalidOperationException("更新条件尚未满足");
        // 开发目录包含多文件时不可用单 EXE 替换；只允许对单文件发布版执行便携更新。
        if(!Services.WorkerClient.IsSingleFile)throw new InvalidOperationException("当前为开发目录，请使用单文件发布版执行更新");
        var targetPath=Environment.ProcessPath??throw new IOException("无法定位当前程序");
        if((File.GetAttributes(targetPath)&FileAttributes.ReadOnly)!=0)throw new IOException("当前程序为只读文件，不能在线替换");
        var permissionCheck=Path.Combine(Path.GetDirectoryName(targetPath)!,".update-check-"+Guid.NewGuid());
        try{using(File.Create(permissionCheck)){};}finally{if(File.Exists(permissionCheck))File.Delete(permissionCheck);}
        var request=new WorkerRequest("apply-update",_taskDirectory,File:Update.DownloadedPackage,Target:Environment.ProcessPath,ParentProcessId:Environment.ProcessId,ExpectedHash:Update.PackageHash);
        var installDirectory=Path.Combine(SettingsStore.Root,"Updates","Install-"+Guid.NewGuid());Directory.CreateDirectory(installDirectory);
        var file=Path.Combine(installDirectory,"install-update.json");await File.WriteAllTextAsync(file,System.Text.Json.JsonSerializer.Serialize(request with { WorkDirectory=installDirectory }));
        var exe=await Services.WorkerClient.UpdateHelperAsync();
        var start=Services.WorkerClient.WorkerStart(file,exe);
        _=System.Diagnostics.Process.Start(start)??throw new IOException("无法启动更新进程");
        Application.Current.Shutdown();
    }
}
