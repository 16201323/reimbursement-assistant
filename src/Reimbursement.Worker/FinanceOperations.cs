using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using SharpCompress.Common;
using SharpCompress.Readers;

// 财务专用 Worker 操作：与主流程 WorkerOperations 同 partial 类，通过 Mode 字符串分发。
// 设计原则：尽量复用现有能力（WorkbookPackage 读 xlsx、ReadOlePdf 提取内嵌 PDF、
// InvoiceLayout.Anchor 行列定位、Invoices.Parse 识别、ArchiveFormats 解压判定），
// 仅剥离 ReadHistory 的严格日期/金额勾稽——财务导入的是本程序已导出的合规报销单。
internal static partial class WorkerOperations
{
    // ===== 宽松合法性判定 =====
    // 合法报销单 = OOXML xlsx 可打开 + 含「已开票」或「未开票」任一工作表。
    // 不再强制要求已开票 sheet 含内嵌 OLE 附件：兼容纯无票单（无已开票页）、空表、
    // 以及附件提取失败后重导入的场景。附件有无由后续 finance-extract 按需处理，不在 scan 阶段阻断。
    // 不校验日期连续性、金额勾稽、重复等（与 ReadHistory 严格模式区分）。
    // 分层给出失败原因，避免把“文件被占用 / 缺工作表”笼统吞成一句误导提示。
    private static bool IsValidReimbursement(string path, out string reason, out bool hasInvoiced, out bool hasNoInvoice)
    {
        hasInvoiced = false; hasNoInvoice = false;
        Dictionary<string, byte[]> p;
        try { p = WorkbookPackage.Read(path); }                       // 非 OOXML / 损坏 / 占用未在拷贝阶段解决
        catch (Exception ex) { reason = "不是合法报销单：文件无法打开（需为 .xlsx）——" + ex.Message; return false; }
        hasInvoiced = WorkbookPackage.TrySheetPart(p, "已开票") is not null;
        hasNoInvoice = WorkbookPackage.TrySheetPart(p, "未开票") is not null;
        if (!hasInvoiced && !hasNoInvoice)
        { reason = "不是合法报销单：缺少「已开票」或「未开票」工作表"; return false; }
        reason = ""; return true;
    }

    // 抗占用拷贝：以 FileShare.ReadWrite|Delete 打开源文件并重试，容忍 WPS/Excel 的读取锁；
    // 被独占（FileShare.None，常见于 WPS 正在保存）时给出明确“文件被占用”提示，
    // 避免上层把共享冲突误判成“不是合法报销单”。
    private static bool TryCopyResilient(string source, string dest, out string reason)
    {
        bool ownsDestination = false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("源报销单与缓存路径不能相同");
                using var dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                ownsDestination = true;
                src.CopyTo(dst);
                reason = ""; return true;
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 && attempt < 2) { System.Threading.Thread.Sleep(150); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                reason = "文件被其它程序占用，请先在 Excel/WPS 中关闭该文件后再导入";
                try { if (ownsDestination && File.Exists(dest)) File.Delete(dest); } catch { }
                return false;
            }
            catch (Exception ex)
            {
                reason = "无法读取文件：" + ex.Message;
                try { if (ownsDestination && File.Exists(dest)) File.Delete(dest); } catch { }
                return false;
            }
        }
        reason = "文件被其它程序占用，请先在 Excel/WPS 中关闭该文件后再导入";
        try { if (ownsDestination && File.Exists(dest)) File.Delete(dest); } catch { }
        return false;
    }

    // 在指定目录下生成不重名的文件路径：原名存在时依次追加 _2、_3 …
    private static string UniquePath(string dir, string fileName)
    {
        var dest = Path.Combine(dir, fileName);
        if (!File.Exists(dest)) return dest;
        var name = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name}_{i}{ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    // ===== finance-scan：扫描报销单 =====
    // 输入 Inputs：任意 xlsx / zip / rar / 文件夹；递归解压，返回所有合法报销单（复制到工作目录，不移动原文件）。
    // 不合法文件记入 Errors 供 UI 展示，不中断扫描。
    private static WorkerResult FinanceScan(WorkerRequest r)
    {
        var result = new List<DiscoveredFile>(); var errors = new List<ImportProblem>();
        var queue = new Queue<(string Path, string Origin, string[] Sources, HashSet<string> Ancestors, string Identity)>();
        var sources = r.Inputs ?? (r.File != null ? [r.File] : []);
        foreach (var path in sources)
        {
            var full = Path.GetFullPath(path);
            queue.Enqueue((full, Path.GetFileName(path), [], [], full));
        }
        var visitedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (queue.TryDequeue(out var entry))
        {
            Program.Progress("扫描报销单", result.Count);
            try
            {
                if (Directory.Exists(entry.Path))
                {
                    if (!visitedFolders.Add(entry.Path)) continue;
                    foreach (var child in Directory.EnumerateFileSystemEntries(entry.Path).Order(StringComparer.Ordinal))
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue; // 跳过目录链接，避免循环
                        queue.Enqueue((child, Path.Combine(entry.Origin, Path.GetFileName(child)), entry.Sources, entry.Ancestors, child));
                    }
                }
                else if (Path.GetExtension(entry.Path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsOfficeTemporaryFile(entry.Path)) continue;
                    // 先抗占用拷贝到工作目录：源文件被 WPS/Excel 以读锁打开时也能读，
                    // 独占锁则由 TryCopyResilient 给出明确“占用”提示，不再误报成“不是合法报销单”。
                    var dest = UniquePath(r.WorkDirectory, Path.GetFileName(entry.Path));
                    if (!TryCopyResilient(entry.Path, dest, out var copyReason))
                    { errors.Add(new ImportProblem(entry.Origin, copyReason, entry.Path, ProblemSeverity.Error, SourceIdentity: entry.Identity)); continue; }
                    if (!IsValidReimbursement(dest, out var reason, out var hasInvoiced, out var hasNoInvoice))
                    {
                        try { File.Delete(dest); } catch { }
                        errors.Add(new ImportProblem(entry.Origin, reason, entry.Path, SourceIdentity: entry.Identity));
                        continue;
                    }
                    using var snapshot = File.OpenRead(dest);
                    result.Add(new DiscoveredFile(dest, entry.Origin, [.. entry.Sources, entry.Path],
                        Convert.ToHexString(SHA256.HashData(snapshot)), HasInvoiced: hasInvoiced,
                        HasNoInvoice: hasNoInvoice, SourceIdentity: entry.Identity));
                }
                else if (ArchiveFormats.Supports(entry.Path))
                {
                    // 解压框架与 Discover 一致：仅 zip/rar，防嵌套循环、防路径越界、防加密包
                    using var hashStream = File.OpenRead(entry.Path);
                    var hash = Convert.ToHexString(SHA256.HashData(hashStream));
                    if (entry.Ancestors.Contains(hash)) throw new InvalidDataException("嵌套压缩包循环");
                    var ancestors = new HashSet<string>(entry.Ancestors) { hash };
                    using var reader = ReaderFactory.OpenReader(entry.Path, new SharpCompress.Readers.ReaderOptions());
                    if (reader.Type is not ArchiveType.Zip and not ArchiveType.Rar) throw new InvalidDataException("仅支持 ZIP 或 RAR 格式压缩包");
                    var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
                    while (reader.MoveToNextEntry())
                    {
                        var item = reader.Entry; if (item.IsDirectory) continue;
                        var fallback = Path.GetFileNameWithoutExtension(entry.Origin);
                        var originalName = string.IsNullOrEmpty(item.Key) ? fallback : item.Key;
                        var name = originalName.Replace('\\', '/');
                        if (IsOfficeTemporaryFile(name)) continue;
                        int sequence = occurrences.GetValueOrDefault(name) + 1;
                        occurrences[name] = sequence;
                        // 编码条目名以保留归档内的大小写，并隔开多个嵌套层级。
                        var identity = entry.Identity + "|" + Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(name)) + ":" + sequence;
                        try
                        {
                            if (item.IsEncrypted) throw new InvalidDataException("加密压缩包暂不支持，请先解密");
                            if (name.StartsWith('/') || name.Split('/').Contains("..") || name.Contains(':')) throw new InvalidDataException("压缩条目路径越界");
                            var dest = Path.Combine(r.WorkDirectory, Guid.NewGuid().ToString("N") + Path.GetExtension(name));
                            using (var input = reader.OpenEntryStream()) using (var output = File.Create(dest)) { input.CopyTo(output); }
                            queue.Enqueue((dest, entry.Origin + " → " + name, [.. entry.Sources, entry.Path], ancestors, identity));
                        }
                        catch (Exception ex) { errors.Add(new ImportProblem(entry.Origin + " → " + originalName, ex.Message, entry.Path, ProblemSeverity.Error, SourceIdentity: identity)); }
                    }
                }
                // 非 xlsx 且非压缩包的文件静默跳过（图片/Word 等无关文件属正常夹带）
            }
            catch (Exception ex) { errors.Add(new ImportProblem(entry.Origin, ex.Message, entry.Path, ProblemSeverity.Error, SourceIdentity: entry.Identity)); }
        }
        return new WorkerResult(Files: result, Errors: errors, Target: $"扫描到 {result.Count} 个合法报销单");
    }

    private static bool IsOfficeTemporaryFile(string path) =>
        Path.GetFileName(path).StartsWith("~$", StringComparison.Ordinal);

    private static WorkerResult FinanceExtract(WorkerRequest r)
        => ExtractAttachments(r,WorkbookPackage.Read(r.File!));

    private static WorkerResult ExtractAttachments(WorkerRequest r,Dictionary<string,byte[]> package)
    {
        var files=new List<DiscoveredFile>();
        var errors=new List<ImportProblem>();
        var folder=Directory.CreateDirectory(Path.Combine(r.WorkDirectory,"attachments-"+Guid.NewGuid().ToString("N"))).FullName;
        var total=FinanceTotalRow.Find(package);
        foreach(var name in new[]{"已开票","未开票"})
        {
            var sheet=WorkbookPackage.TrySheetPart(package,name);
            if(sheet==null)continue;
            var shots=name=="未开票";
            var rels=package.TryGetValue(WorkbookPackage.RelPart(sheet),out var part)
                ? WorkbookPackage.Xml(part).Root!.Elements().ToDictionary(e=>(string)e.Attribute("Id")!,e=>(string)e.Attribute("Target")!)
                : new Dictionary<string,string>();
            var objects=WorkbookPackage.Xml(package[sheet]).Descendants(WorkbookPackage.M+"oleObject")
                .GroupBy(o=>(string?)o.Attribute("shapeId")??(string?)o.Attribute(WorkbookPackage.R+"id"))
                .Select(g=>g.OrderByDescending(o=>o.Element(WorkbookPackage.M+"objectPr")!=null).First());
            var items=new List<(int Row,int Col,string Path,string Hash)>();
            int index=0;
            foreach(var obj in objects)
            {
                Program.Progress("提取"+name+"原件",++index);
                var storage=Path.Combine(folder,Guid.NewGuid()+".bin");
                string kind = shots ? FinanceFileKinds.Shot : "";
                string location = name + $"第 {index} 个附件";
                try
                {
                    var pos = InvoiceLayout.Anchor(package, sheet, obj);
                    if (!shots && total is int t)
                        kind = pos.Row > t ? FinanceFileKinds.Substitute : FinanceFileKinds.Invoice;
                    location += $" R{pos.Row}C{pos.Column}";
                    var id=(string?)obj.Attribute(WorkbookPackage.R+"id");
                    if(id==null||!rels.TryGetValue(id,out var target))throw new InvalidDataException("嵌入原件关联缺失");
                    var key=new Uri(new Uri("https://xlsx.local/"+sheet),target).AbsolutePath.TrimStart('/');
                    if(!key.StartsWith("xl/embeddings/",StringComparison.Ordinal)||!package.TryGetValue(key,out var bytes))
                        throw new InvalidDataException("未找到嵌入的原件");
                    File.WriteAllBytes(storage,bytes);
                    var (content,ext)=shots?ReadOleImage(storage):(ReadOlePdf(storage),"pdf");
                    if(content==null)throw new InvalidDataException("无法读取截图原件");
                    var path=Path.Combine(folder,$"{(shots?"shot":"invoice")}_{index:0000}.{ext}");
                    File.WriteAllBytes(path,content);
                    items.Add((pos.Row,pos.Column,path,Invoices.Hash(content)));
                }
                catch(Exception ex){errors.Add(new(location,"附件提取失败："+ex.Message,Severity:ProblemSeverity.Error,Purpose:kind));}
                finally{try{File.Delete(storage);}catch(IOException){}}
            }
            foreach(var item in items.OrderBy(x=>x.Row).ThenBy(x=>x.Col))
            {
                var kind=shots?FinanceFileKinds.Shot:total is int t && item.Row>t?FinanceFileKinds.Substitute:FinanceFileKinds.Invoice;
                files.Add(new(item.Path,Path.GetFileName(r.File)!,[$"R{item.Row}C{item.Col}"],item.Hash,
                    shots?null:FinancePdfNames.Read(item.Path),kind));
            }
        }
        if(files.Count==0 && r.Mode=="finance-extract")
            throw new InvalidDataException(errors.FirstOrDefault()?.Message??"该报销单没有可提取的 PDF 或截图");
        return new(Files:files,Errors:errors,Target:$"提取 {files.Count} 项明细");
    }

    private static WorkerResult FinanceSummarize(WorkerRequest r)
    {
        var package=WorkbookPackage.Read(r.File!);
        var attachments=ExtractAttachments(r,package);
        var files=attachments.Files!;
        var errors=attachments.Errors!;
        var issues=new List<string>();
        var invoices=new List<Invoice>();
        Dictionary<string,InvoiceCorrectionAudit> corrections=[];
        try{corrections=RecognitionWorkbookCorrections.Read(package);}
        catch(Exception ex){issues.Add("人工纠正记录无法核对："+ex.Message);}
        foreach(var f in files.Where(f=>f.Kind!=FinanceFileKinds.Shot))
        {
            Program.Progress("核对发票原件",invoices.Count);
            var input=new InputPdf(f.Path,f.Origin+" → "+f.Sources[0],f.Sha256);
            try
            {
                var invoice=corrections.TryGetValue(f.Sha256,out var audit)
                    ? RecognitionCorrections.Replay(input,audit):Invoices.Parse(input);
                invoices.Add(invoice with{Purpose=f.Kind==FinanceFileKinds.Substitute?InvoicePurposes.Substitute:InvoicePurposes.Monthly});
            }
            catch(Exception ex)
            {
                var partial = ex is InvalidDataException ? RecognitionInvoices.TryInspectPartial(input) : null;
                errors.Add(new("已开票 " + f.Sources[0],"PDF 识别失败：" + ex.Message,f.Path,ProblemSeverity.Error,f.Kind,PartialInvoice: partial));
            }
        }
        if(corrections.Keys.Except(invoices.Select(i=>i.Sha256),StringComparer.OrdinalIgnoreCase).Any())
            issues.Add("人工纠正记录未能与原件一一对应");
        if(files.Count==0)issues.Add("没有可核验的发票或截图原件");
        if (r.Mode == "finance-summarize")
            return SettlementReview.CheckForFinance(package, files, invoices, errors, issues);

        if(invoices.GroupBy(i=>i.Identity).Any(g=>g.Count()>1))issues.Add("发票号码重复，请核对是否重复报销");
        return SettlementReview.Check(package,files,invoices,errors,issues);
    }

    // ===== finance-recognize：批量识别 PDF =====
    // Inputs：PDF 路径列表；每张独立识别，成功加入 Invoices，失败记入 Errors（含原因），不中断整批。
    // 失败票在 UI 中只显示不可修改、标注原因、可预览（PDF 原件仍在）。
    private static WorkerResult FinanceRecognize(WorkerRequest r)
    {
        var inputs = r.Inputs ?? throw new InvalidDataException("未提供待识别 PDF");
        var invoices = new List<Invoice>();
        var errors = new List<ImportProblem>();
        for (int i = 0; i < inputs.Length; i++)
        {
            Program.Progress("识别发票", i, inputs.Length);
            InputPdf? input = null;
            try
            {
                var bytes = File.ReadAllBytes(inputs[i]);
                input = new InputPdf(inputs[i], Path.GetFileName(inputs[i]), Invoices.Hash(bytes));
                invoices.Add(Invoices.Parse(input));
            }
            catch (Exception ex)
            {
                var partial = ex is InvalidDataException && input != null ? RecognitionInvoices.TryInspectPartial(input) : null;
                errors.Add(new(Path.GetFileName(inputs[i]), ex.Message, inputs[i], ProblemSeverity.Error, PartialInvoice: partial));
            }
        }
        return new WorkerResult(Invoices: invoices, Errors: errors, Target: $"成功 {invoices.Count} / 失败 {errors.Count}");
    }

    // ===== finance-export：导出 PDF 到指定文件夹 =====
    // Inputs：已按行列排序的 PDF 路径；Invoices：识别结果（按 PDF 路径匹配发票号）；Target：目标文件夹。
    // 命名规则：序号_发票号码_销方名称_总金额.pdf，单票与批量同源；缺失字段明确标未知。
    private static WorkerResult FinanceExport(WorkerRequest r)
    {
        var inputs = r.Inputs ?? throw new InvalidDataException("未提供待导出 PDF");
        var invoices = r.Invoices ?? [];
        var targetDir = r.Target ?? throw new InvalidDataException("未指定导出目录");
        Directory.CreateDirectory(targetDir);
        var files = new List<DiscoveredFile>();
        for (int i = 0; i < inputs.Length; i++)
        {
            Program.Progress("导出 PDF", i, inputs.Length);
            var inv = invoices.FirstOrDefault(x => string.Equals(x.Path, inputs[i], StringComparison.OrdinalIgnoreCase));
            var dest = UniquePath(targetDir, FinancePdfNames.Format(i + 1, FinancePdfNames.Read(inputs[i], inv)));
            var pending = dest + "." + Guid.NewGuid().ToString("N") + ".finance-download.tmp";
            try
            {
                File.Copy(inputs[i], pending);
                File.Move(pending, dest);
            }
            finally
            {
                try { File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            files.Add(new DiscoveredFile(dest, Path.GetFileName(dest), []));
        }
        return new WorkerResult(Files: files, Target: $"导出 {files.Count} 个文件");
    }
}
