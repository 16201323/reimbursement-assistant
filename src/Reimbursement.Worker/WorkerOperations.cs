using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Xml.Linq;
using SharpCompress.Common;
using SharpCompress.Readers;

internal static partial class WorkerOperations
{
    public static WorkerResult Run(WorkerRequest request) => request.Mode switch
    {
        "discover" => Discover(request),
        "parse" => ParseFile(request),
        "inspect" => InspectFile(request),
        "correct" => CorrectFile(request),
        "preview" => Render(request),
        "history" => ReadHistory(request),
        "export" => Export(request),
        "test" => EngineChecks.Run(request),
        "apply-update" => ApplyUpdate(request),
        "finance-scan" => FinanceScan(request),
        "finance-extract" => FinanceExtract(request),
        "finance-recognize" => FinanceRecognize(request),
        "finance-export" => FinanceExport(request),
        _ => throw new InvalidDataException("未知处理任务")
    };
    private static WorkerResult ParseFile(WorkerRequest request)
    {
        using var stream=File.OpenRead(request.File!);var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        return new(Invoices:[Invoices.Parse(new(request.File!,request.Inputs?[0]??request.File!,hash))]);
    }
    private static InputPdf CorrectionInput(WorkerRequest request)
    {
        var path = request.File ?? throw new InvalidDataException("未选择发票原件");
        var hash = Invoices.Hash(File.ReadAllBytes(path));
        if (request.ExpectedHash != null && !hash.Equals(request.ExpectedHash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("PDF原件已变化，请重新打开纠正面板");
        return new(path, request.Inputs?.FirstOrDefault() ?? path, hash);
    }
    private static WorkerResult InspectFile(WorkerRequest request) => new(Draft: RecognitionCorrections.Inspect(CorrectionInput(request)));
    private static WorkerResult CorrectFile(WorkerRequest request)
    {
        if (string.IsNullOrEmpty(request.ExpectedHash)) throw new InvalidDataException("人工纠正缺少预览原件摘要，请重新打开纠正面板");
        return new(Invoices: [RecognitionCorrections.Apply(CorrectionInput(request), request.ManualEdit ?? throw new InvalidDataException("未提供人工纠正字段"), request.PreviousCorrection)]);
    }
    private static WorkerResult ApplyUpdate(WorkerRequest r)
    {
        if(r.ParentProcessId<=0||string.IsNullOrEmpty(r.File)||string.IsNullOrEmpty(r.Target))throw new InvalidDataException("更新安装参数无效");
        using(var payload=File.OpenRead(r.File))if(!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).Equals(r.ExpectedHash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("安装前包摘要已变化");
        try{using var parent=System.Diagnostics.Process.GetProcessById(r.ParentProcessId);if(!parent.WaitForExit(60000))throw new TimeoutException("原程序未退出，更新已取消");}catch(ArgumentException){}
        var target=Path.GetFullPath(r.Target);var backup=target+".previous";var next=target+".updating";
        bool replaced=false;System.Diagnostics.Process? started=null;
        try
        {
            File.Copy(r.File,next,true);
            using(var staged=File.OpenRead(next))if(!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(staged)).Equals(r.ExpectedHash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("替换前更新包摘要已变化");
            File.Replace(next,target,backup,true);
            replaced=true;
            var marker=Path.Combine(r.WorkDirectory,"probe-"+Guid.NewGuid()+".txt");
            var probeStart=new System.Diagnostics.ProcessStartInfo(target){UseShellExecute=false,CreateNoWindow=true};probeStart.ArgumentList.Add("--update-probe");probeStart.ArgumentList.Add(marker);
            using(var probe=System.Diagnostics.Process.Start(probeStart)??throw new IOException("更新包无法启动"))
            {
                if(!probe.WaitForExit(30000)){probe.Kill(true);probe.WaitForExit();throw new TimeoutException("更新包健康检查超时");}
                if(probe.ExitCode!=0||!File.Exists(marker))throw new InvalidDataException("更新包健康检查未通过");
            }
            var ready=Path.Combine(r.WorkDirectory,"ready-"+Guid.NewGuid()+".txt");
            var restart=new System.Diagnostics.ProcessStartInfo(target){UseShellExecute=false,CreateNoWindow=true};restart.ArgumentList.Add("--update-ready");restart.ArgumentList.Add(ready);
            started=System.Diagnostics.Process.Start(restart)??throw new IOException("更新版本无法重新启动");
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!File.Exists(ready)&&!started.HasExited&&watch.Elapsed<TimeSpan.FromSeconds(30))Thread.Sleep(100);
            if(!File.Exists(ready)||started.HasExited)throw new InvalidDataException("更新版本未能正常打开主窗口");
        }
        catch(Exception ex)
        {
            if(started!=null&&!started.HasExited){started.Kill(true);started.WaitForExit();}
            if(replaced&&File.Exists(backup))
            {
                File.Copy(backup,target,true);
            }
            var updateRoot=Path.GetFullPath(Path.Combine(SettingsStore.Root,"Updates"))+Path.DirectorySeparatorChar;
            if(Path.GetFullPath(r.WorkDirectory).StartsWith(updateRoot,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(r.WorkDirectory).StartsWith("Install-",StringComparison.Ordinal))
            {
                try{File.WriteAllText(Path.Combine(updateRoot,"last-install-failure.json"),System.Text.Json.JsonSerializer.Serialize(new{Error=ex.Message,Restored=replaced,Time=DateTimeOffset.UtcNow}));}catch(IOException){}
            }
            if(File.Exists(target))try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target){UseShellExecute=false,CreateNoWindow=true});}catch(System.ComponentModel.Win32Exception){}
            throw;
        }
        finally{started?.Dispose();if(File.Exists(next))try{File.Delete(next);}catch(IOException){}}
        return new(Target:target);
    }
    // discover 扫描的文件扩展名集合：默认仅 PDF（发票报销）；ImagesOnly=true 时切换为付款截图图片（无票报销）
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".heic"];
    private static bool IsScannable(string path, bool imagesOnly)
        => imagesOnly
            ? ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
            : Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
    private static WorkerResult Discover(WorkerRequest r)
    {
        var result = new List<DiscoveredFile>(); var errors = new List<ImportProblem>();
        var queue = new Queue<(string Path,string Origin,string[] Sources,HashSet<string> Ancestors)>();
        foreach (var path in r.Inputs ?? []) queue.Enqueue((Path.GetFullPath(path),Path.GetFileName(path),[],[]));
        var visitedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (queue.TryDequeue(out var entry))
        {
            Program.Progress("扫描与解压",result.Count);
            try
            {
                if (Directory.Exists(entry.Path))
                {
                    if (!visitedFolders.Add(entry.Path)) continue;
                    foreach (var child in Directory.EnumerateFileSystemEntries(entry.Path).Order(StringComparer.Ordinal))
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) { errors.Add(new(child,"跳过目录链接，避免循环",child)); continue; }
                        queue.Enqueue((child,Path.Combine(entry.Origin,Path.GetFileName(child)),entry.Sources,entry.Ancestors));
                    }
                }
                else if (IsScannable(entry.Path, r.ImagesOnly))
                {
                    using var input=File.OpenRead(entry.Path);
                    var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));
                    result.Add(new(entry.Path,entry.Origin,entry.Sources,hash));
                }
                else if (ArchiveFormats.Supports(entry.Path))
                {
                    using var hashStream = File.OpenRead(entry.Path);
                    var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(hashStream));
                    if (entry.Ancestors.Contains(hash)) throw new InvalidDataException("嵌套压缩包循环");
                    var ancestors = new HashSet<string>(entry.Ancestors) { hash };
                    using var reader=ReaderFactory.OpenReader(entry.Path,new SharpCompress.Readers.ReaderOptions());
                    if(reader.Type is not ArchiveType.Zip and not ArchiveType.Rar)throw new InvalidDataException("仅支持 ZIP 或 RAR 格式压缩包");
                    while(reader.MoveToNextEntry())
                    {
                        var item=reader.Entry;if(item.IsDirectory)continue;
                        var fallback=Path.GetFileNameWithoutExtension(entry.Origin);
                        var originalName=string.IsNullOrEmpty(item.Key)?fallback:item.Key;
                        try
                        {
                            if(item.IsEncrypted)throw new InvalidDataException("加密压缩包暂不支持，请先解密后导入");
                            var name = originalName.Replace('\\','/');
                            if (name.StartsWith('/') || name.Split('/').Contains("..") || name.Contains(':')) throw new InvalidDataException("压缩条目路径越界");
                            var dest = Path.Combine(r.WorkDirectory,Guid.NewGuid().ToString("N") + Path.GetExtension(name));
                            using (var input=reader.OpenEntryStream()) using (var output=File.Create(dest))
                            {
                                var buffer=new byte[131072];int read;long last=Environment.TickCount64;
                                while ((read=input.Read(buffer))>0) { output.Write(buffer,0,read);if(Environment.TickCount64-last>1000){Program.Progress("正在解压",result.Count);last=Environment.TickCount64;} }
                            }
                            queue.Enqueue((dest,entry.Origin+" → "+name,[..entry.Sources,entry.Path],ancestors));
                        }
                        catch(Exception ex){errors.Add(new(entry.Origin+" → "+originalName,ex.Message,entry.Path));}
                    }
                }
                // 非 PDF 且非压缩包的文件直接静默跳过：导入文件夹/压缩包中夹杂图片、Word 等无关文件属正常情况，
                // 不应作为"读取与识别异常"写入异常列表弹窗打扰用户（按需求确认后移除原"已跳过"报错）。
                // 若导入后一个 PDF 都没发现，主界面状态栏会显示"已处理 0 个 PDF"，用户仍可据此察觉导入无效。
            }
            catch(Exception ex){errors.Add(new(entry.Origin,ex.Message,entry.Path));}
        }
        return new(Files:result,Errors:errors);
    }
    private static WorkerResult Render(WorkerRequest r)
    {
        var file=Path.Combine(r.WorkDirectory,"page-"+Guid.NewGuid().ToString("N")+".png");
        Preview.Render(r.File!,file,r.Page-1);return new(PreviewPath:file);
    }
    private static WorkerResult Export(WorkerRequest r)
    {
        var all=r.Invoices ?? throw new InvalidDataException("没有导出发票");
        if(all.Count==0 || all.Select(i=>i.Identity).Distinct().Count()!=all.Count)throw new InvalidDataException("没有发票或包含重复发票");
        if(all.Any(i=>!InvoicePurposes.IsValid(i.Purpose)))throw new InvalidDataException("发票用途无效");
        var companies = SettingsStore.Load().Companies;
        var company = companies.SingleOrDefault(c => BusinessRules.Normalize(c.Name) == BusinessRules.Normalize(all[0].Buyer)
            && BusinessRules.Normalize(c.TaxNumber).Equals(BusinessRules.Normalize(all[0].TaxNumber), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("导出校验失败：购买方名称及税号未匹配公司配置");
        var verified = new List<Invoice>();
        foreach (var invoice in all)
        {
            if (BusinessRules.Validate(invoice, company, r.Month ?? "") != "可报销") throw new InvalidDataException("导出校验失败：发票必填字段、公司或月份不符合");
            var bytes = File.ReadAllBytes(invoice.Path); var hash = Invoices.Hash(bytes);
            if (!hash.Equals(invoice.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("导出校验失败：PDF原件已变化，请重新识别");
            var fresh = RecognitionCorrections.Revalidate(invoice);
            if (fresh.Identity != invoice.Identity || fresh.Amount != invoice.Amount || fresh.Category != invoice.Category || fresh.Date != invoice.Date || fresh.DateSource != invoice.DateSource
                || fresh.IssueDate != invoice.IssueDate || fresh.Buyer != invoice.Buyer || fresh.TaxNumber != invoice.TaxNumber || fresh.Pages != invoice.Pages)
                throw new InvalidDataException("导出校验失败：原件重新识别与当前字段不一致，请重新导入");
            if (BusinessRules.Validate(fresh, company, r.Month ?? "") != "可报销") throw new InvalidDataException("导出校验失败：原件未通过资格检查");
            verified.Add(fresh with { SourceFiles = invoice.SourceFiles, Purpose = invoice.Purpose });
        }
        all = verified;
        var assets=Path.Combine(r.WorkDirectory,"assets");Directory.CreateDirectory(assets);
        for(int i=0;i<all.Count;i++){Program.Progress("生成附件预览",i,all.Count);Preview.Render(all[i].Path,Path.Combine(assets,all[i].Sha256+".png"));}
        var kind=r.Office;
        if(kind=="auto")kind=Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\{00024500-0000-0000-C000-000000000046}\LocalServer32") is not null?"excel":"wps";
        if(kind is not ("excel" or "wps"))throw new InvalidDataException("办公软件设置无效");
        var job=new OfficeJob(kind,r.Source!,r.Target!,r.Month!,all,all.Select(i=>i.Identity).ToList(),assets,r.NewWorkbook,TypographySource:r.TypographySource,NoInvoices:r.NoInvoicePayments,ExportMode:r.ExportMode);
        Program.Progress("生成报销单",0,all.Count);Office.Export(job);
        RecognitionWorkbookCorrections.Write(job.Target, all);
        Program.Progress("回读核验",all.Count,all.Count);WorkbookVerifier.Check(job);
        return new(Target:r.Target);
    }
    public static WorkerResult ReadHistory(WorkerRequest r)
    {
        var p=WorkbookPackage.Read(r.File!);var sheet=WorkbookPackage.SheetPart(p,"已开票");var cells=WorkbookPackage.Cells(p,sheet);var ns=WorkbookPackage.M;
        if(!cells.GetValueOrDefault("A1","").Contains("时间") || !cells.GetValueOrDefault("B1","").Contains("住宿"))throw new InvalidDataException("历史报销单表头不匹配");
        var totalRows=cells.Where(k=>k.Value=="总计"&&k.Key.StartsWith('A')).ToArray();
        if(totalRows.Length!=1)throw new InvalidDataException("无法确定唯一总计行");
        int totalRow=int.Parse(totalRows[0].Key[1..]);
        DateTime DateAt(int row)
        {
            var raw=cells["A"+row];
            return raw.Length==8&&DateTime.TryParseExact(raw,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:DateTime.FromOADate(double.Parse(raw,CultureInfo.InvariantCulture));
        }
        var month=DateAt(2).ToString("yyyy-MM");int days=DateTime.DaysInMonth(DateAt(2).Year,DateAt(2).Month);
        if(totalRow!=days+2 || Enumerable.Range(1,days).Any(day=>DateAt(day+1).ToString("yyyy-MM-dd")!=month+$"-{day:00}"))throw new InvalidDataException("历史日期区不连续或跨月");
        var xml=WorkbookPackage.Xml(p[sheet]);var rels=WorkbookPackage.Xml(p[WorkbookPackage.RelPart(sheet)]).Root!.Elements().ToDictionary(e=>e.Attribute("Id")!.Value,e=>e.Attribute("Target")!.Value);
        var invoices=new List<Invoice>();int index=0;
        var corrections = RecognitionWorkbookCorrections.Read(p);
        // OOXML 的 AlternateContent 可为同一 shapeId 同时保存 Choice/Fallback，不能当作两份附件。
        foreach(var obj in xml.Descendants(ns+"oleObject").GroupBy(o=>(string?)o.Attribute("shapeId")??o.Attribute(WorkbookPackage.R+"id")!.Value).Select(g=>g.OrderByDescending(o=>o.Element(ns+"objectPr")!=null).First()))
        {
            Program.Progress("读取历史附件",index++);
            var id=obj.Attribute(WorkbookPackage.R+"id")?.Value??throw new InvalidDataException("附件不是可回读的嵌入原件");
            var part=new Uri(new Uri("https://xlsx.local/"+sheet),rels[id]).AbsolutePath.TrimStart('/');
            if(!part.StartsWith("xl/embeddings/",StringComparison.Ordinal))throw new InvalidDataException("不支持外部附件");
            var storageFile=Path.Combine(r.WorkDirectory,Guid.NewGuid()+".bin");File.WriteAllBytes(storageFile,p[part]);
            var bytes=ReadOlePdf(storageFile);var path=Path.Combine(r.WorkDirectory,Guid.NewGuid()+".pdf");File.WriteAllBytes(path,bytes);
            var hash = Invoices.Hash(bytes); var input = new InputPdf(path, Path.GetFileName(r.File)+" → 附件 "+index, hash);
            var position = InvoiceLayout.Anchor(p,sheet,obj);
            var noteAddress = cells.Single(x=>System.Text.RegularExpressions.Regex.IsMatch(x.Key,@"^[A-Z]+1$") && x.Value=="备注").Key[..^1];
            int noteCol=0;foreach(var letter in noteAddress)noteCol=noteCol*26+letter-'A'+1;
            if(position.Column<7 || position.Column>=noteCol)throw new InvalidDataException("历史附件不在附件单元格内");
            string purpose = position.Row>=2 && position.Row<=days+1 ? InvoicePurposes.Monthly
                : position.Row==totalRow+1 && cells.GetValueOrDefault("E"+(totalRow+1))=="新开票" ? InvoicePurposes.Substitute
                : throw new InvalidDataException("历史附件不在月度报销或公司替票行");
            var parsed = corrections.TryGetValue(hash, out var audit) ? RecognitionCorrections.Replay(input, audit) : Invoices.Parse(input);
            if(purpose==InvoicePurposes.Monthly && DateTime.Parse(parsed.Date).Day+1!=position.Row)throw new InvalidDataException("历史附件日期与所在行不一致");
            invoices.Add(parsed with {Purpose=purpose});
        }
        if(invoices.Count==0)throw new InvalidDataException("历史报销单没有可读取的 PDF 原件；图片式报销表不能追加");
        if (corrections.Keys.Except(invoices.Select(i => i.Sha256), StringComparer.OrdinalIgnoreCase).Any()) throw new InvalidDataException("人工纠正记录存在未对应的PDF原件");
        if(invoices.Select(i=>i.Identity).Distinct().Count()!=invoices.Count)throw new InvalidDataException("历史发票存在重复");
        if(invoices.Any(i=>!i.Date.StartsWith(month+"-",StringComparison.Ordinal)))throw new InvalidDataException("历史附件归属日期不在报销月份");
        string[] categories=["住宿费","车辆费","交通票据","其他费用"];
        decimal AmountAt(string key)
        {
            var raw=cells.GetValueOrDefault(key,"");
            if(raw.Length==0)return 0;
            if(!decimal.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var value))throw new InvalidDataException("历史金额无效："+key);
            return value;
        }
        // 历史金额勾稽统一按金融口径分级判等（BusinessRules.MoneyEquals）：双方按分四舍五入后精确比较，
        // 替代原 1e-8 容差；相差一分及以上仍拒绝，错误文案保持不变
        for(int day=1;day<=days;day++)for(int c=0;c<4;c++)
        {
            var amount=AmountAt(WorkbookPackage.Column(c+2)+(day+1));
            if(!BusinessRules.MoneyEquals(amount,invoices.Where(i=>i.Purpose==InvoicePurposes.Monthly&&i.Date==month+$"-{day:00}"&&i.Category==categories[c]).Sum(i=>i.Amount)))throw new InvalidDataException("历史每日金额与 PDF 不一致");
        }
        for(int day=1;day<=days;day++)
            if(!BusinessRules.MoneyEquals(AmountAt("F"+(day+1)),invoices.Where(i=>i.Purpose==InvoicePurposes.Monthly&&i.Date==month+$"-{day:00}").Sum(i=>i.Amount)))throw new InvalidDataException("历史每日小计与 PDF 不一致");
        for(int c=0;c<4;c++)
            if(!BusinessRules.MoneyEquals(AmountAt(WorkbookPackage.Column(c+2)+totalRow),invoices.Where(i=>i.Purpose==InvoicePurposes.Monthly&&i.Category==categories[c]).Sum(i=>i.Amount)))throw new InvalidDataException("历史月度分类合计与 PDF 不一致");
        if(!BusinessRules.MoneyEquals(AmountAt("F"+totalRow),invoices.Where(i=>i.Purpose==InvoicePurposes.Monthly).Sum(i=>i.Amount)))throw new InvalidDataException("历史总额与 PDF 不一致");
        bool hasSubstituteArea=cells.GetValueOrDefault("E"+(totalRow+1))=="新开票";
        if(hasSubstituteArea)
        {
            if(cells.GetValueOrDefault("E"+(totalRow+2))!="应发")throw new InvalidDataException("历史应发行缺失");
            if(!BusinessRules.MoneyEquals(AmountAt("F"+(totalRow+1)),invoices.Where(i=>i.Purpose==InvoicePurposes.Substitute).Sum(i=>i.Amount)))throw new InvalidDataException("历史替票金额与 PDF 不一致");
            if(!BusinessRules.MoneyEquals(AmountAt("F"+(totalRow+2)),invoices.Sum(i=>i.Amount)))throw new InvalidDataException("历史应发金额与 PDF 不一致");
            var cellNodes=xml.Descendants(ns+"c").ToDictionary(e=>e.Attribute("r")!.Value);
            if(WorkbookPackage.FormulaAt(cellNodes,"F"+(totalRow+2))!=$"SUM(F{totalRow}:F{totalRow+1})")throw new InvalidDataException("历史应发公式不一致");
        }
        return new(Invoices:invoices,Month:month);
    }
    [DllImport("ole32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    private static extern void StgOpenStorage(string name,IntPtr priority,uint mode,IntPtr exclude,uint reserved,out IStorageRead storage);
    internal static byte[] ReadOlePdf(string path)
    {
        StgOpenStorage(path,IntPtr.Zero,0x10,IntPtr.Zero,0,out var storage);IStream? stream=null;
        try
        {
            storage.OpenStream("\u0001Ole10Native",IntPtr.Zero,0x10,0,out stream);stream.Stat(out var stat,1);
            var data=new byte[checked((int)stat.cbSize)];stream.Read(data,data.Length,IntPtr.Zero);
            // Package 原生流在负载之前保存 DWORD 字节数，必须同时匹配长度、PDF 头尾；不按最后一个 EOF 猜测边界。
            var header=System.Text.Encoding.ASCII.GetBytes("%PDF-");int start=data.AsSpan().IndexOf(header);
            if(start<4)throw new InvalidDataException("附件不是 PDF 文件包");
            int length=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(start-4,4));
            if(length<=0 || length>data.Length-start)throw new InvalidDataException("PDF 原件长度无效");
            var payload=data.AsSpan(start,length);
            if(payload.LastIndexOf(System.Text.Encoding.ASCII.GetBytes("%%EOF"))<Math.Max(0,length-1024))throw new InvalidDataException("PDF 原件尾部缺失");
            return payload.ToArray();
        }
        finally{if(stream!=null)Marshal.ReleaseComObject(stream);Marshal.ReleaseComObject(storage);}
    }
}
