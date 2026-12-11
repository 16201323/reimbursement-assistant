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
        var queue = new Queue<(string Path, string Origin, string[] Sources, HashSet<string> Ancestors)>();
        var sources = r.Inputs ?? (r.File != null ? [r.File] : []);
        foreach (var path in sources) queue.Enqueue((Path.GetFullPath(path), Path.GetFileName(path), [], []));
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
                        queue.Enqueue((child, Path.Combine(entry.Origin, Path.GetFileName(child)), entry.Sources, entry.Ancestors));
                    }
                }
                else if (Path.GetExtension(entry.Path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    // 先抗占用拷贝到工作目录：源文件被 WPS/Excel 以读锁打开时也能读，
                    // 独占锁则由 TryCopyResilient 给出明确“占用”提示，不再误报成“不是合法报销单”。
                    var dest = UniquePath(r.WorkDirectory, Path.GetFileName(entry.Path));
                    if (!TryCopyResilient(entry.Path, dest, out var copyReason))
                    { errors.Add(new ImportProblem(entry.Origin, copyReason, entry.Path, ProblemSeverity.Error)); continue; }
                    if (!IsValidReimbursement(dest, out var reason, out var hasInvoiced, out var hasNoInvoice))
                    {
                        try { File.Delete(dest); } catch { }
                        errors.Add(new ImportProblem(entry.Origin, reason, entry.Path));
                        continue;
                    }
                    // Sources 末尾追加该报销单在磁盘上的原始完整路径，供 UI 层按路径+文件名去重；
                    // 同时标注形态（HasInvoiced/HasNoInvoice），供 UI 判断展示发票明细/截图明细/两者标签页。
                    result.Add(new DiscoveredFile(dest, entry.Origin, [.. entry.Sources, entry.Path], Invoices.Hash(File.ReadAllBytes(dest)), HasInvoiced: hasInvoiced, HasNoInvoice: hasNoInvoice));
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
                    while (reader.MoveToNextEntry())
                    {
                        var item = reader.Entry; if (item.IsDirectory) continue;
                        var fallback = Path.GetFileNameWithoutExtension(entry.Origin);
                        var originalName = string.IsNullOrEmpty(item.Key) ? fallback : item.Key;
                        try
                        {
                            if (item.IsEncrypted) throw new InvalidDataException("加密压缩包暂不支持，请先解密");
                            var name = originalName.Replace('\\', '/');
                            if (name.StartsWith('/') || name.Split('/').Contains("..") || name.Contains(':')) throw new InvalidDataException("压缩条目路径越界");
                            var dest = Path.Combine(r.WorkDirectory, Guid.NewGuid().ToString("N") + Path.GetExtension(name));
                            using (var input = reader.OpenEntryStream()) using (var output = File.Create(dest)) { input.CopyTo(output); }
                            queue.Enqueue((dest, entry.Origin + " → " + name, [.. entry.Sources, entry.Path], ancestors));
                        }
                        catch (Exception ex) { errors.Add(new ImportProblem(entry.Origin + " → " + originalName, ex.Message, entry.Path, ProblemSeverity.Error)); }
                    }
                }
                // 非 xlsx 且非压缩包的文件静默跳过（图片/Word 等无关文件属正常夹带）
            }
            catch (Exception ex) { errors.Add(new ImportProblem(entry.Origin, ex.Message, entry.Path, ProblemSeverity.Error)); }
        }
        return new WorkerResult(Files: result, Errors: errors, Target: $"扫描到 {result.Count} 个合法报销单");
    }

    // ===== finance-extract：提取某报销单内嵌 PDF =====
    // 复用 ReadHistory 的提取循环与去重逻辑，但剥离所有日期/金额勾稽；按 InvoiceLayout.Anchor 的行列排序输出。
    private static WorkerResult FinanceExtract(WorkerRequest r)
    {
        var xlsx = r.File ?? throw new InvalidDataException("未指定报销单");
        var p = WorkbookPackage.Read(xlsx);
        // 替票分类基线：总计行及以上=正常有票，以下=替票；无总计行时全部按正常有票处理（不标替票）
        var totalRow = FinanceTotalRow.Find(p);
        // 已开票页可能不存在（真正纯无票单）或为空表（无 rels 部件）：invSheet/rels/xml 置空，使下方提取循环自然跳过，不崩不抛
        var invSheet = WorkbookPackage.TrySheetPart(p, "已开票");
        var invRelPart = invSheet is not null ? WorkbookPackage.RelPart(invSheet) : null;
        var rels = invRelPart is not null && p.ContainsKey(invRelPart)
            ? WorkbookPackage.Xml(p[invRelPart]).Root!.Elements().ToDictionary(e => e.Attribute("Id")!.Value, e => e.Attribute("Target")!.Value)
            : new Dictionary<string, string>();
        var xml = invSheet is not null ? WorkbookPackage.Xml(p[invSheet]) : new System.Xml.Linq.XDocument();
        var ns = WorkbookPackage.M;
        var items = new List<(byte[] Bytes, int Row, int Col)>();
        int index = 0;
        // 与 ReadHistory 一致：AlternateContent 可为同一 shapeId 同时存 Choice/Fallback，按 shapeId 去重并优先取含 objectPr 的分支
        foreach (var obj in xml.Descendants(ns + "oleObject")
            .GroupBy(o => (string?)o.Attribute("shapeId") ?? o.Attribute(WorkbookPackage.R + "id")!.Value)
            .Select(g => g.OrderByDescending(o => o.Element(ns + "objectPr") != null).First()))
        {
            Program.Progress("提取内嵌 PDF", index++);
            var id = obj.Attribute(WorkbookPackage.R + "id")?.Value ?? throw new InvalidDataException("附件不是可提取的嵌入原件");
            if (!rels.TryGetValue(id, out var target)) continue;
            var part = new Uri(new Uri("https://xlsx.local/" + invSheet!), target).AbsolutePath.TrimStart('/');
            if (!part.StartsWith("xl/embeddings/", StringComparison.Ordinal)) throw new InvalidDataException("不支持外部附件");
            var storageFile = Path.Combine(r.WorkDirectory, Guid.NewGuid() + ".bin");
            File.WriteAllBytes(storageFile, p[part]);
            var bytes = ReadOlePdf(storageFile);                 // 复用：从 Ole10Native 包提取 PDF 字节
            var pos = InvoiceLayout.Anchor(p, invSheet!, obj);    // 定位附件在表格中的行列
            items.Add((bytes, pos.Row, pos.Column));
            try { File.Delete(storageFile); } catch { }          // 临时 .bin 用完即清，避免工作目录残留
        }
        // 无 PDF 不立即报错：可能是纯无票单，下方截图提取仍可能产出明细；两者皆空才在末尾报错
        // 排序：行升序 → 同行列升序，与报销单表格阅读顺序一致（上→下、左→右）
        var ordered = items.OrderBy(x => x.Row).ThenBy(x => x.Col).ToList();
        var files = new List<DiscoveredFile>();
        var extractDirectory = Path.Combine(r.WorkDirectory, "pdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extractDirectory);
        for (int i = 0; i < ordered.Count; i++)
        {
            var path = Path.Combine(extractDirectory, $"extract_{i + 1:0000}.pdf");
            File.WriteAllBytes(path, ordered[i].Bytes);
            // 按总计行分界打标：行号 > 总计行 → 替票；否则正常有票（无总计行时全部按正常有票，不标替票）
            var kind = totalRow is int tr && ordered[i].Row > tr ? FinanceFileKinds.Substitute : FinanceFileKinds.Invoice;
            files.Add(new DiscoveredFile(path, Path.GetFileName(xlsx), [$"R{ordered[i].Row}C{ordered[i].Col}"], Invoices.Hash(ordered[i].Bytes), FinancePdfNames.Read(path), Kind: kind));
        }
        // ---- 未开票 sheet：提取内嵌截图（Kind=Shot，Sha256 供 Task3 防篡改校验）。无未开票页/无截图时跳过，单张失败不阻断 ----
        var noSheet = WorkbookPackage.TrySheetPart(p, "未开票");
        if (noSheet is not null)
        {
            var noRelPart = WorkbookPackage.RelPart(noSheet);
            if (p.ContainsKey(noRelPart))
            {
                var noXml = WorkbookPackage.Xml(p[noSheet]);
                var noRels = WorkbookPackage.Xml(p[noRelPart]).Root!.Elements().ToDictionary(e => e.Attribute("Id")!.Value, e => e.Attribute("Target")!.Value);
                int shotSeq = 0;
                foreach (var obj in noXml.Descendants(ns + "oleObject")
                    .GroupBy(o => (string?)o.Attribute("shapeId") ?? o.Attribute(WorkbookPackage.R + "id")!.Value)
                    .Select(g => g.OrderByDescending(o => o.Element(ns + "objectPr") != null).First()))
                {
                    var sid = obj.Attribute(WorkbookPackage.R + "id")?.Value;
                    if (sid is null || !noRels.TryGetValue(sid, out var sTarget)) continue;
                    var sPart = new Uri(new Uri("https://xlsx.local/" + noSheet), sTarget).AbsolutePath.TrimStart('/');
                    if (!sPart.StartsWith("xl/embeddings/", StringComparison.Ordinal) || !p.ContainsKey(sPart)) continue;
                    var sStorage = Path.Combine(r.WorkDirectory, Guid.NewGuid() + ".bin");
                    File.WriteAllBytes(sStorage, p[sPart]);
                    (byte[]? Image, string Ext) sRes;
                    try { sRes = ReadOleImage(sStorage); }
                    finally { try { File.Delete(sStorage); } catch { } }
                    if (sRes.Image is null) continue;                 // 非图片附件跳过
                    var sPos = InvoiceLayout.Anchor(p, noSheet, obj);
                    var sPath = Path.Combine(extractDirectory, $"extract_shot_{++shotSeq:0000}.{sRes.Ext}");
                    File.WriteAllBytes(sPath, sRes.Image);
                    files.Add(new DiscoveredFile(sPath, Path.GetFileName(xlsx), [$"R{sPos.Row}C{sPos.Column}"], Invoices.Hash(sRes.Image), Kind: FinanceFileKinds.Shot));
                }
            }
        }
        if (files.Count == 0) throw new InvalidDataException("该报销单没有可提取的 PDF 或截图");
        return new WorkerResult(Files: files, Target: $"提取 {files.Count} 项明细");
    }

    // ===== finance-summarize：金额重算 + 差异对比 + 截图校验 =====
    // 防篡改核心：金额全部来自票面（Invoices.Parse 读 PDF）与 CW_NOPAY JSON，绝不读 xlsx 单元格填报值；
    // 单元格值仅用于 Discrepancies 差异对比（用户篡改单元格金额时被抓出）。
    // 单张发票识别失败、单元格定位失败均不阻断汇总（失败的票不计入、读不到的单元格跳过）。
    private static WorkerResult FinanceSummarize(WorkerRequest r)
    {
        var file = r.File ?? throw new InvalidDataException("未指定报销单文件");
        var p = WorkbookPackage.Read(file);
        // 1. 复用 finance-extract：一次性拿到分类后的 PDF（Invoice/Substitute）与截图（Shot 带 Sha256），
        //    避免重复解析 xlsx。extract 把 PDF/截图写到 WorkDirectory 临时目录，Files 携带路径+hash+位置+Kind。
        var ext = FinanceExtract(new WorkerRequest("finance-extract", r.WorkDirectory) { File = file });
        var files = ext.Files ?? new();
        // 2-3. 票面金额合计：按 Kind 分类，Invoices.Parse 读 PDF 票面；单张识别失败 catch 跳过（不用单元格兜底）
        decimal invoiced = 0m, substitute = 0m;
        foreach (var f in files)
        {
            if (f.Kind != FinanceFileKinds.Invoice && f.Kind != FinanceFileKinds.Substitute) continue;
            try
            {
                var inv = Invoices.Parse(new InputPdf(f.Path, f.Origin, f.Sha256));
                if (f.Kind == FinanceFileKinds.Invoice) invoiced += inv.Amount; else substitute += inv.Amount;
            }
            catch { /* 识别失败的发票不计入金额（防篡改：不能用单元格值回填） */ }
        }
        // 4. 无票合计：读未开票 sheet 的 CW_NOPAY JSON，仅 Confirmed 记录计入（与导出/汇总口径一致）
        var meta = WorkbookPackage.ReadNoInvoiceMeta(p);
        decimal noInvoice = meta?.Where(m => m.Confirmed).Sum(m => m.Amount) ?? 0m;
        // 5. 截图校验：meta 记录的每张截图 Sha256 必须在实际提取的截图里存在；缺失/被替换记入 ScreenshotIssues
        var shotHashes = files.Where(f => f.Kind == FinanceFileKinds.Shot).Select(f => f.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var screenshotIssues = new List<string>();
        if (meta is not null)
            foreach (var m in meta)
                if (!string.IsNullOrEmpty(m.Sha256) && !shotHashes.Contains(m.Sha256))
                    screenshotIssues.Add($"截图缺失或被篡改：{m.Origin}（记录 Sha256={m.Sha256}）");
        // 6. 金额口径组合（AmountMath 纯函数，与导出端 Office.cs 写入公式一致）
        decimal voidSub = AmountMath.VoidSubstitute(substitute, noInvoice);
        decimal total = AmountMath.TotalPayable(invoiced, noInvoice);
        // 7. 差异对比：扫 E 列标签 → 取同行 F 列填报值，与重算值精确比较（MoneyEquals，超 1 分即差异）。
        //    单元格定位失败/空值跳过该项，不报错。已开票与未开票分别在各自 sheet 内匹配。
        var discrepancies = new List<FinanceDiscrepancy>();
        void CheckCell(Dictionary<string, string> cells, string label, decimal recognized)
        {
            foreach (var kv in cells)
            {
                // key 形如 "E32"（列字母+行号）；只看 E 列标签，精确等于 label（避免「新开票」误匹配「新开票可付金额」）
                if (!kv.Key.StartsWith("E", StringComparison.OrdinalIgnoreCase)) continue;
                if ((kv.Value ?? "").Trim() != label) continue;
                var fKey = "F" + kv.Key[1..];
                if (decimal.TryParse(cells.GetValueOrDefault(fKey, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var cellVal)
                    && !BusinessRules.MoneyEquals(cellVal, recognized))
                    discrepancies.Add(new FinanceDiscrepancy(label, cellVal, recognized, cellVal - recognized));
                return; // 命中第一个精确匹配标签即返回
            }
        }
        var invSheet = WorkbookPackage.TrySheetPart(p, "已开票");
        if (invSheet is not null)
        {
            var cInv = WorkbookPackage.Cells(p, invSheet);
            CheckCell(cInv, "总计", invoiced);                                  // 正常发票合计
            CheckCell(cInv, "新开票", substitute);                               // 替票合计
            CheckCell(cInv, "应付款", AmountMath.InvoicedPayable(invoiced, substitute, noInvoice)); // 有票应付
        }
        var noSheet = WorkbookPackage.TrySheetPart(p, "未开票");
        if (noSheet is not null)
        {
            var cNo = WorkbookPackage.Cells(p, noSheet);
            CheckCell(cNo, "总计", noInvoice);                                   // 无票合计
            CheckCell(cNo, "应付款", AmountMath.NoInvoicePayable(substitute, noInvoice)); // 无票应付
        }
        // 8. 返回汇总；同时把提取结果（Files：分类 PDF+截图）与无票元数据（NoInvoicePayments：CW_NOPAY 回读）
        //    一并返回，供 Desktop 一次 worker 往返拿全：列表张数、金额汇总、右侧截图明细匹配都依赖这两份数据。
        var summary = new FinanceSummary(invoiced, substitute, noInvoice, voidSub, total, discrepancies, screenshotIssues);
        return new WorkerResult(Files: files, NoInvoicePayments: meta, Summary: summary, Target: $"汇总：总应付 {total:N2}，差异 {discrepancies.Count} 项，截图异常 {screenshotIssues.Count} 项");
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
            try
            {
                var bytes = File.ReadAllBytes(inputs[i]);
                var input = new InputPdf(inputs[i], Path.GetFileName(inputs[i]), Invoices.Hash(bytes));
                invoices.Add(Invoices.Parse(input));
            }
            catch (Exception ex) { errors.Add(new ImportProblem(Path.GetFileName(inputs[i]), ex.Message, inputs[i], ProblemSeverity.Error)); }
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
            File.Copy(inputs[i], dest, overwrite: true);
            files.Add(new DiscoveredFile(dest, Path.GetFileName(dest), []));
        }
        return new WorkerResult(Files: files, Target: $"导出 {files.Count} 个文件");
    }
}
