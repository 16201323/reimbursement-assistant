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
    // 合法报销单 = OOXML xlsx 可打开 + 含"已开票"工作表 + 能找到内嵌 OLE 附件。
    // 不校验日期连续性、金额勾稽、重复等（与 ReadHistory 严格模式区分）。
    private static bool IsValidReimbursement(string path, out string reason)
    {
        try
        {
            var p = WorkbookPackage.Read(path);                  // 非 OOXML zip 会抛异常
            var sheet = WorkbookPackage.SheetPart(p, "已开票"); // 无"已开票"工作表会抛异常
            var xml = WorkbookPackage.Xml(p[sheet]);
            if (!xml.Descendants(WorkbookPackage.M + "oleObject").Any())
            { reason = "已开票表中无内嵌附件"; return false; }
            reason = ""; return true;
        }
        catch { reason = "不是合法报销单（需为 .xlsx 且含已开票表）"; return false; }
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
                    if (IsValidReimbursement(entry.Path, out var reason))
                    {
                        var dest = UniquePath(r.WorkDirectory, Path.GetFileName(entry.Path));
                        File.Copy(entry.Path, dest);
                        result.Add(new DiscoveredFile(dest, entry.Origin, entry.Sources, Invoices.Hash(File.ReadAllBytes(dest))));
                    }
                    else { errors.Add(new ImportProblem(entry.Origin, reason, entry.Path)); }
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
                        catch (Exception ex) { errors.Add(new ImportProblem(entry.Origin + " → " + originalName, ex.Message, entry.Path)); }
                    }
                }
                // 非 xlsx 且非压缩包的文件静默跳过（图片/Word 等无关文件属正常夹带）
            }
            catch (Exception ex) { errors.Add(new ImportProblem(entry.Origin, ex.Message, entry.Path)); }
        }
        return new WorkerResult(Files: result, Errors: errors, Target: $"扫描到 {result.Count} 个合法报销单");
    }

    // ===== finance-extract：提取某报销单内嵌 PDF =====
    // 复用 ReadHistory 的提取循环与去重逻辑，但剥离所有日期/金额勾稽；按 InvoiceLayout.Anchor 的行列排序输出。
    private static WorkerResult FinanceExtract(WorkerRequest r)
    {
        var xlsx = r.File ?? throw new InvalidDataException("未指定报销单");
        var p = WorkbookPackage.Read(xlsx);
        var sheet = WorkbookPackage.SheetPart(p, "已开票");
        var xml = WorkbookPackage.Xml(p[sheet]);
        var rels = WorkbookPackage.Xml(p[WorkbookPackage.RelPart(sheet)]).Root!.Elements()
            .ToDictionary(e => e.Attribute("Id")!.Value, e => e.Attribute("Target")!.Value);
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
            var part = new Uri(new Uri("https://xlsx.local/" + sheet), rels[id]).AbsolutePath.TrimStart('/');
            if (!part.StartsWith("xl/embeddings/", StringComparison.Ordinal)) throw new InvalidDataException("不支持外部附件");
            var storageFile = Path.Combine(r.WorkDirectory, Guid.NewGuid() + ".bin");
            File.WriteAllBytes(storageFile, p[part]);
            var bytes = ReadOlePdf(storageFile);                 // 复用：从 Ole10Native 包提取 PDF 字节
            var pos = InvoiceLayout.Anchor(p, sheet, obj);       // 复用：定位附件在表格中的行列
            items.Add((bytes, pos.Row, pos.Column));
            try { File.Delete(storageFile); } catch { }          // 临时 .bin 用完即清，避免工作目录残留
        }
        if (items.Count == 0) throw new InvalidDataException("该报销单没有可提取的 PDF 原件");
        // 排序：行升序 → 同行列升序，与报销单表格阅读顺序一致（上→下、左→右）
        var ordered = items.OrderBy(x => x.Row).ThenBy(x => x.Col).ToList();
        var files = new List<DiscoveredFile>();
        for (int i = 0; i < ordered.Count; i++)
        {
            var path = Path.Combine(r.WorkDirectory, $"extract_{i + 1:0000}.pdf");
            File.WriteAllBytes(path, ordered[i].Bytes);
            files.Add(new DiscoveredFile(path, Path.GetFileName(xlsx), [$"R{ordered[i].Row}C{ordered[i].Col}"], Invoices.Hash(ordered[i].Bytes)));
        }
        return new WorkerResult(Files: files, Target: $"提取 {files.Count} 张 PDF");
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
            catch (Exception ex) { errors.Add(new ImportProblem(Path.GetFileName(inputs[i]), ex.Message, inputs[i])); }
        }
        return new WorkerResult(Invoices: invoices, Errors: errors, Target: $"成功 {invoices.Count} / 失败 {errors.Count}");
    }

    // ===== finance-export：导出 PDF 到指定文件夹 =====
    // Inputs：已按行列排序的 PDF 路径；Invoices：识别结果（按 PDF 路径匹配发票号）；Target：目标文件夹。
    // 命名规则：{序号}_{发票号}.pdf；识别失败无发票号的用 {序号}_未知.pdf。每单一个文件夹由 UI 层保证。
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
            var number = inv != null && !string.IsNullOrWhiteSpace(inv.Number) ? inv.Number : "未知";
            var safeNumber = string.Join("_", number.Split(Path.GetInvalidFileNameChars())); // 发票号清理为合法文件名
            var dest = UniquePath(targetDir, $"{i + 1}_{safeNumber}.pdf");
            File.Copy(inputs[i], dest, overwrite: true);
            files.Add(new DiscoveredFile(dest, Path.GetFileName(dest), []));
        }
        return new WorkerResult(Files: files, Target: $"导出 {files.Count} 个文件");
    }
}
