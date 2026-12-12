using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// 只把本页原件与已确认记录作为计算依据。另页不存在时明确标识对冲金额来自任务记录。
internal static class SettlementReview
{
    private static readonly string[] Categories=["住宿费","车辆费","交通票据","其他费用"];
    private sealed record Entry(string Date,string Category,decimal Amount,string Path,bool Substitute=false);
    private sealed record Sheet(string Name, Dictionary<string,string> Values, Dictionary<string,XElement> Cells)
    {
        public string Get(string key)=>Values.GetValueOrDefault(key,"").Trim();
        public DateTime DateAt(int row)
        {
            var value=Get("A"+row);
            if(DateTime.TryParseExact(value,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))return date;
            if(double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n) && n>0 && n<2958466 && n==Math.Floor(n))
                return DateTime.FromOADate(n);
            throw new InvalidDataException($"{Name} A{row} 日期无效");
        }
        public int[] AttachmentColumns()
        {
            var headers=Values.Where(k=>Regex.IsMatch(k.Key,@"^[A-Z]+1$") && k.Value.Length!=0)
                .Select(k=>(Column:k.Key[..^1].Aggregate(0,(n,c)=>n*26+c-'A'+1),k.Value))
                .Where(k=>k.Column>=7).OrderBy(k=>k.Column).Take(5).ToArray();
            if(headers.Length!=5 || headers[4].Value!="备注")throw new InvalidDataException($"{Name} 附件或备注表头缺失");
            return headers.Select(h=>h.Column).ToArray();
        }
    }
    public static WorkerResult CheckForFinance(Dictionary<string,byte[]> package, List<DiscoveredFile> files,
        List<Invoice> invoices, List<ImportProblem> errors, List<string> issues)
    {
        var differences = new List<FinanceDiscrepancy>();
        var screenshotIssues = new List<string>();
        List<NoInvoicePayment>? payments = null;
        var billedPart = WorkbookPackage.TrySheetPart(package, "已开票");
        var unbilledPart = WorkbookPackage.TrySheetPart(package, "未开票");
        var shots = files.Count(f => f.Kind == FinanceFileKinds.Shot);
        var embeddedShots = shots + errors.Count(e => e.Purpose == FinanceFileKinds.Shot);
        var invoiced = invoices.Where(i => i.Purpose == InvoicePurposes.Monthly).Sum(i => i.Amount);
        var substitute = invoices.Where(i => i.Purpose == InvoicePurposes.Substitute).Sum(i => i.Amount);
        decimal unbilled = 0;
        bool hasNoInvoiceAmount = false;
        bool full = billedPart != null && unbilledPart != null;
        bool PdfsReadable(string kind) => !errors.Any(e => e.Purpose == kind ||
            (e.Purpose == "" && e.Origin.StartsWith("已开票", StringComparison.Ordinal)));
        int? billedTotal = FinanceTotalRow.Find(package);
        bool hasInvoiceAmount = billedTotal.HasValue && PdfsReadable(FinanceFileKinds.Invoice);
        bool hasSubstituteAmount = billedTotal.HasValue && PdfsReadable(FinanceFileKinds.Substitute);
        decimal? sheetInvoiced = null, sheetSubstitute = null, sheetInvoicedPayable = null, sheetUnbilled = null;
        decimal? sheetUnbilledPayable = null, sheetEffectiveSubstitute = null;
        string? billedPayableField = null, unbilledPayableField = null;

        var mode = full ? "all" : billedPart != null ? "invoiced" : "uninvoiced";
        var billedCells = billedPart == null ? null : WorkbookPackage.Cells(package, billedPart);
        var unbilledCells = unbilledPart == null ? null : WorkbookPackage.Cells(package, unbilledPart);
        string? month = null;
        SettlementContext? context = null;
        try
        {
            var primaryCells = billedCells ?? unbilledCells
                ?? throw new InvalidDataException("报销单缺少工作表");
            month = new Sheet(billedCells != null ? "已开票" : "未开票", primaryCells, [])
                .DateAt(2).ToString("yyyy-MM", CultureInfo.InvariantCulture);
            if (full && new Sheet("未开票", unbilledCells!, []).DateAt(2)
                .ToString("yyyy-MM", CultureInfo.InvariantCulture) != month)
                issues.Add("两页报销月份不一致");

            var billedContext = billedCells == null ? null : WorkbookPackage.Context(billedCells);
            var unbilledContext = unbilledCells == null ? null : WorkbookPackage.Context(unbilledCells);
            if (full && billedContext != unbilledContext)
                issues.Add("两页任务编号或对冲记录不一致，请重新导出");
            context = billedContext ?? unbilledContext;
            if (context != null && (context.Mode != mode || context.Month != month))
                issues.Add("工作表范围或报销月与对冲记录不符");
            if (full && context == null)
                issues.Add("双页报销单缺少对冲记录，请人工复核或重新导出");
        }
        catch (InvalidDataException ex)
        {
            issues.Add(ex.Message);
        }

        decimal? ReadAmount(Dictionary<string,string> cells, string cell, string field)
        {
            if (!decimal.TryParse(cells.GetValueOrDefault(cell), NumberStyles.Float, CultureInfo.InvariantCulture, out var actual))
            {
                issues.Add(field + "缺失或无法读取金额");
                return null;
            }
            var rounded = decimal.Round(actual, 2, MidpointRounding.AwayFromZero);
            if (Math.Abs(actual - rounded) > 0.00000001m)
                issues.Add(field + "金额超过两位小数");
            return rounded;
        }

        void Compare(string field, decimal? actual, decimal? expected)
        {
            if (actual is decimal a && expected is decimal e && a != e)
                differences.Add(new(field, a, e, a - e));
        }

        decimal? ReadFooter(Dictionary<string,string> cells, string sheet, bool payable, out string? field)
        {
            var labels = cells.Where(c => payable
                ? Regex.IsMatch(c.Key, @"^E\d+$") && c.Value.Trim() is "应付款" or "应发"
                : Regex.IsMatch(c.Key, @"^A\d+$") && c.Value.Trim() == "总计").Take(2).ToArray();
            var caption = payable ? "应付款" : "总计";
            field = null;
            if (labels.Length != 1)
            {
                // Early billed-only workbooks omitted the payable row.
                if (labels.Length != 0 || !payable || full)
                    issues.Add($"{sheet}页缺少唯一的「{caption}」行");
                return null;
            }
            var cell = "F" + labels[0].Key[1..];
            field = $"{sheet} {cell} {caption}";
            return ReadAmount(cells, cell, field);
        }

        if (billedPart != null)
        {
            var cells = billedCells!;
            if (billedTotal is not int total)
                issues.Add("已开票页缺少唯一的「总计」行，无法区分正式发票与替票区域");
            else
            {
                var invoiceField = $"已开票 F{total} 总计（正式发票）";
                sheetInvoiced = ReadAmount(cells, $"F{total}", invoiceField);
                Compare(invoiceField, sheetInvoiced, hasInvoiceAmount ? invoiced : null);
                int row = total + 1;
                if (cells.GetValueOrDefault($"E{row}")?.Trim() == "新开票")
                {
                    var substituteField = $"已开票 F{row} 新开票（替票）";
                    sheetSubstitute = ReadAmount(cells, $"F{row}", substituteField);
                    Compare(substituteField, sheetSubstitute, hasSubstituteAmount ? substitute : null);
                }
                else if (substitute != 0 || files.Any(f => f.Kind == FinanceFileKinds.Substitute) || cells.ContainsKey($"F{row}"))
                    issues.Add($"已开票 E{row} 新开票行缺失");
                else sheetSubstitute = 0;
                sheetInvoicedPayable = ReadFooter(cells, "已开票", true, out billedPayableField);
                var effectiveRow = row + 2;
                if (cells.GetValueOrDefault($"E{effectiveRow}")?.Trim() == "新开票可付金额")
                    sheetEffectiveSubstitute = ReadAmount(cells, $"F{effectiveRow}", $"已开票 F{effectiveRow} 新开票可付金额");
            }
        }

        if (unbilledPart != null)
        {
            var cells = unbilledCells!;
            sheetUnbilled = ReadFooter(cells, "未开票", false, out var unbilledTotalField);
            sheetUnbilledPayable = ReadFooter(cells, "未开票", true, out unbilledPayableField);
            try
            {
                var records = WorkbookPackage.ReadNoInvoiceMeta(package)
                    ?? throw new InvalidDataException("未开票页缺少从 AX1 开始的无票明细");
                var shotsByHash = files.Where(f => f.Kind == FinanceFileKinds.Shot)
                    .GroupBy(f => f.Sha256, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => new Queue<DiscoveredFile>(g), StringComparer.OrdinalIgnoreCase);
                payments = [];
                bool amountsReadable = true;
                for (int i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    if (record == null)
                    {
                        issues.Add($"未开票第 {i + 1} 笔付款记录为空");
                        amountsReadable = false;
                        continue;
                    }
                    if (!record.Confirmed || !AmountMath.IsPayment(record.Amount))
                    {
                        var reason = !record.Confirmed ? "未确认" : "金额须大于零且最多两位小数";
                        issues.Add($"未开票第 {i + 1} 笔付款记录{reason}（{record.Date} {record.Category} ¥{record.Amount}）");
                        amountsReadable = false;
                    }
                    if (!string.IsNullOrWhiteSpace(record.Sha256) && shotsByHash.TryGetValue(record.Sha256, out var candidates)
                        && candidates.TryDequeue(out var shot))
                    {
                        payments.Add(record with { Path = shot.Path });
                    }
                    else
                    {
                        payments.Add(record with { Path = "" });
                        screenshotIssues.Add($"未开票第 {i + 1} 笔付款记录没有匹配的截图（{record.Date} {record.Category} ¥{record.Amount:N2}）");
                    }
                }
                foreach (var extra in shotsByHash.Values.SelectMany(queue => queue))
                    screenshotIssues.Add($"未开票 {extra.Sources.FirstOrDefault() ?? Path.GetFileName(extra.Path)} 的截图未关联付款记录");
                if (embeddedShots != records.Count)
                    screenshotIssues.Add($"无票截图数量不符：JSON 记录 {records.Count} 张，实际嵌入 {embeddedShots} 张");
                if (month != null && amountsReadable)
                {
                    try { AmountMath.ValidatePayments(records, month); }
                    catch (InvalidDataException ex)
                    {
                        issues.Add(ex.Message);
                        amountsReadable = false;
                    }
                }
                if (amountsReadable && month != null)
                {
                    unbilled = records.Sum(p => p.Amount);
                    hasNoInvoiceAmount = true;
                }
                if (unbilledTotalField != null && amountsReadable && screenshotIssues.Count == 0)
                    Compare(unbilledTotalField, sheetUnbilled, unbilled);
            }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException)
            {
                issues.Add(ex.Message);
            }
        }

        bool hasVerifiedUnbilled = hasNoInvoiceAmount && screenshotIssues.Count == 0;
        bool canOffset = full && hasSubstituteAmount && hasVerifiedUnbilled;
        decimal? voidSubstitute = canOffset ? AmountMath.VoidSubstitute(substitute, unbilled) : null;
        decimal? billedPayable = canOffset && hasInvoiceAmount ? AmountMath.InvoicedPayable(invoiced, substitute, unbilled) : null;
        decimal? unbilledPayable = canOffset ? AmountMath.NoInvoicePayable(substitute, unbilled) : null;
        decimal? calculatedTotal = full && hasInvoiceAmount && hasVerifiedUnbilled ? AmountMath.TotalPayable(invoiced, unbilled) : null;
        decimal? sheetVoidSubstitute = full && sheetSubstitute is >= 0m && sheetUnbilled is >= 0m
            ? sheetSubstitute - (sheetEffectiveSubstitute ?? Math.Min(sheetSubstitute.Value, sheetUnbilled.Value))
            : null;
        if (billedPayableField != null) Compare(billedPayableField, sheetInvoicedPayable, billedPayable);
        if (unbilledPayableField != null) Compare(unbilledPayableField, sheetUnbilledPayable, unbilledPayable);
        if (unbilledCells != null)
        {
            var labels = unbilledCells.Where(c => Regex.IsMatch(c.Key, @"^E\d+$") &&
                c.Value.Trim() == "新开票").Take(2).ToArray();
            if (labels.Length == 1)
            {
                var cell = "F" + labels[0].Key[1..];
                var field = $"未开票 {cell} 新开票";
                var actual = ReadAmount(unbilledCells, cell, field);
                decimal? expected = canOffset && context != null
                    ? context.Version == SettlementContext.LegacyVersion
                        ? AmountMath.EffectiveSubstitute(substitute, unbilled)
                        : substitute
                    : null;
                Compare(field, actual, expected);
            }
            else if (full || labels.Length > 1)
                issues.Add("未开票页缺少唯一的「新开票」行");
        }
        Compare("表内替票无效金额（按表内金额推算）", sheetVoidSubstitute, voidSubstitute);
        var comparison = new FinanceAmountComparison(
            new(sheetInvoiced, sheetSubstitute, sheetInvoicedPayable, sheetUnbilled, sheetVoidSubstitute,
                sheetUnbilledPayable, sheetInvoicedPayable + sheetUnbilledPayable),
            new(hasInvoiceAmount ? invoiced : null, hasSubstituteAmount ? substitute : null, billedPayable,
                hasVerifiedUnbilled ? unbilled : null, voidSubstitute, unbilledPayable, calculatedTotal));
        bool complete = issues.Count + errors.Count + screenshotIssues.Count + differences.Count == 0;
        decimal? payable = full && complete ? AmountMath.TotalPayable(invoiced, unbilled) : null;
        var summary = new FinanceSummary(invoiced, substitute, unbilled,
            hasSubstituteAmount && hasNoInvoiceAmount ? AmountMath.VoidSubstitute(substitute, unbilled) : 0,
            payable, differences, screenshotIssues,
            FilePayable: full ? payable : complete ? sheetInvoicedPayable ?? sheetUnbilledPayable : null, Issues: issues,
            RecognizedCount: invoices.Count, PdfCount: files.Count - shots +
                errors.Count(e => e.Path == null && e.Origin.StartsWith("已开票", StringComparison.Ordinal)), Partial: !full,
            HasNoInvoiceAmount: hasNoInvoiceAmount, HasInvoiceAmount: hasInvoiceAmount, HasSubstituteAmount: hasSubstituteAmount,
            AmountComparison: comparison);
        return new(Invoices: invoices, Files: files, Errors: errors, NoInvoicePayments: payments, Summary: summary);
    }

    public static WorkerResult Check(Dictionary<string,byte[]> package,List<DiscoveredFile> files,List<Invoice> invoices,
        List<ImportProblem> errors,List<string> issues)
    {
        Sheet? Read(string name)
        {
            var part=WorkbookPackage.TrySheetPart(package,name);
            if(part==null)return null;
            return new(name,WorkbookPackage.Cells(package,part),WorkbookPackage.Xml(package[part])
                .Descendants(WorkbookPackage.M+"c").ToDictionary(e=>(string)e.Attribute("r")!));
        }
        var billed=Read("已开票");
        var unbilled=Read("未开票");
        var shots=files.Where(f=>f.Kind==FinanceFileKinds.Shot).ToList();
        var shotIssues=new List<string>();
        var differences=new List<FinanceDiscrepancy>();
        var payments=new List<NoInvoicePayment>();
        if(billed==null && unbilled==null)throw new InvalidDataException("报销单缺少工作表");
        string month="";
        try{month=(billed??unbilled)!.DateAt(2).ToString("yyyy-MM",CultureInfo.InvariantCulture);}
        catch(InvalidDataException ex){issues.Add(ex.Message);}
        SettlementContext? ctx=null;
        string mode=billed==null?"uninvoiced":unbilled==null?"invoiced":"all";
        try
        {
            var a=billed==null?null:WorkbookPackage.Context(billed.Values);
            var b=unbilled==null?null:WorkbookPackage.Context(unbilled.Values);
            if(mode=="all" && a!=b)throw new InvalidDataException("两页任务编号或对冲记录不一致");
            ctx=a??b;
            if(ctx!=null && (ctx.Mode!=mode || ctx.Month!=month))throw new InvalidDataException("工作表范围或报销月与对冲记录不符");
        }
        catch(Exception ex){issues.Add(ex.Message);ctx=null;}
        if(unbilled!=null)
        {
            try
            {
                var meta=WorkbookPackage.ReadNoInvoiceMeta(package);
                // 早期双页模板附带未使用的空白页，其日期可能是模板月。
                if(meta==null && ctx==null && billed!=null && shots.Count==0 &&
                    !unbilled.Values.Any(k=>k.Value=="新开票" || Regex.IsMatch(k.Key,@"^[B-F]\d+$") &&
                        decimal.TryParse(k.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n) && n!=0))
                    unbilled=null;
                else
                {
                    if(meta==null)throw new InvalidDataException("未开票页缺少无票明细，无法核算");
                    AmountMath.ValidatePayments(meta,month);
                    var unmapped=shots.ToList();
                    foreach(var pay in meta)
                    {
                        var shot=unmapped.FirstOrDefault(x=>x.Sha256.Equals(pay.Sha256,StringComparison.OrdinalIgnoreCase));
                        if(shot==null)shotIssues.Add($"截图缺失或与原记录不符：{pay.Date} {pay.Category} {pay.Amount:N2} 元");
                        else unmapped.Remove(shot);
                        payments.Add(pay with{Path=shot?.Path??""});
                    }
                    foreach(var extra in unmapped)shotIssues.Add("存在多余或未匹配截图："+extra.Sources[0]);
                }
            }
            catch(Exception ex){issues.Add(ex.Message);}
        }
        if(invoices.Any(i=>!i.Date.StartsWith(month+"-",StringComparison.Ordinal)))issues.Add("发票归属日期不在报销月内");
        if(invoices.Select(i=>BusinessRules.Normalize(i.Buyer)+"/"+BusinessRules.Normalize(i.TaxNumber)).Distinct().Count()>1
            || ctx?.Company!=null && invoices.Any(i=>BusinessRules.Normalize(i.Buyer)!=BusinessRules.Normalize(ctx.Company)))
            issues.Add("发票购买方与报销任务或其他发票不一致");
        decimal normal=billed==null?ctx?.Invoiced??0:invoices.Where(i=>i.Purpose==InvoicePurposes.Monthly).Sum(i=>i.Amount);
        decimal sub=billed==null?ctx?.Substitute??0:invoices.Where(i=>i.Purpose==InvoicePurposes.Substitute).Sum(i=>i.Amount);
        decimal no=unbilled==null?ctx?.Unbilled??0:payments.Sum(n=>n.Amount);
        if(ctx!=null && (normal!=ctx.Invoiced || sub!=ctx.Substitute || no!=ctx.Unbilled))issues.Add("对冲记录与本页原件或无票明细不符");
        var amounts=new SettlementContext(ctx?.Version??SettlementContext.LegacyVersion,ctx?.TaskId??"",mode,month,normal,sub,no,ctx?.Company);
        bool missingOffset=ctx==null && (billed==null || unbilled==null && sub>0);
        if(missingOffset)issues.Add("旧版单页缺少另一页的对冲依据，请核对完整报销单");
        void Verify(Sheet sheet,List<Entry> entries)
        {
            try{VerifySheet(sheet,entries,files,amounts,ctx!=null,missingOffset,differences,issues);}
            catch(Exception ex){issues.Add($"{sheet.Name} 未完成核验：{ex.Message}");}
        }
        if(billed!=null)Verify(billed,invoices.Select(i=>new Entry(i.Date,i.Category,i.Amount,i.Path,i.Purpose==InvoicePurposes.Substitute)).ToList());
        if(unbilled!=null)Verify(unbilled,payments.Select(n=>new Entry(n.Date,n.Category,n.Amount,n.Path)).ToList());
        bool complete=issues.Count+errors.Count+shotIssues.Count==0;
        var summary=new FinanceSummary(normal,sub,no,AmountMath.VoidSubstitute(sub,no),complete?amounts.Payable("all"):null,differences,shotIssues,
            complete?amounts.Payable(mode):null,ctx,issues.Distinct().ToList(),invoices.Count,files.Count-shots.Count+errors.Count(e=>e.Path==null && e.Origin.StartsWith("已开票")),mode!="all");
        return new(Invoices:invoices,Files:files,Month:month,Errors:errors,NoInvoicePayments:payments,Summary:summary,
            Target:!complete?"核算未完成，请检查异常":differences.Count>0?$"金额差异 {differences.Count} 项":$"本文件应付 {summary.FilePayable:N2}");
    }

    private static void VerifySheet(Sheet sheet,List<Entry> entries,List<DiscoveredFile> files,SettlementContext amounts,
        bool current,bool missingOffset,List<FinanceDiscrepancy> diff,List<string> issues)
    {
        var first=sheet.DateAt(2);
        int days=DateTime.DaysInMonth(first.Year,first.Month),total=days+2;
        string prefix=sheet.Name+" ";
        if(!sheet.Get("A1").Contains("时间") || !sheet.Get("B1").Contains("住宿") || sheet.Get("A"+total)!="总计"
            || sheet.Values.Count(k=>Regex.IsMatch(k.Key,@"^A\d+$") && k.Value.Trim()=="总计")!=1)
            throw new InvalidDataException($"表头或总计位置异常，应在 A{total} 找到唯一总计");
        void Compare(string cell,string label,decimal expected,string? formula=null,bool allowBlank=false)
        {
            string raw=sheet.Get(cell),field=prefix+cell+" "+label;
            if(raw=="" && allowBlank && expected==0 && sheet.Cells.GetValueOrDefault(cell)?.Element(WorkbookPackage.M+"f")==null)return;
            if(!decimal.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var value))
            {issues.Add(field+" 缺失或非金额，未核验");return;}
            // 仅允许工作簿浮点表示噪声，分以下的实际编辑仍报错。
            decimal cents=decimal.Round(value,2,MidpointRounding.AwayFromZero);
            if(Math.Abs(value-cents)>0.00000001m)issues.Add(field+" 金额超过两位小数");
            if(cents!=expected)diff.Add(new(field,cents,expected,cents-expected));
            bool hasFormula=sheet.Cells[cell].Element(WorkbookPackage.M+"f")!=null;
            if(hasFormula && (formula==null || WorkbookPackage.FormulaAt(sheet.Cells,cell).Replace("$","").ToUpperInvariant()!=formula)
                || !hasFormula && current && formula!=null)
                issues.Add(field+" 公式缺失或与模板不符");
        }
        var regular=entries.Where(e=>!e.Substitute).ToList();
        for(int day=1;day<=days;day++)
        {
            int row=day+1;
            string date=amounts.Month+$"-{day:00}";
            if(sheet.DateAt(row).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)!=date)issues.Add(prefix+"A"+row+" 日期不连续或跨月");
            var daily=regular.Where(x=>x.Date==date).ToList();
            for(int i=0;i<4;i++)
                Compare(WorkbookPackage.Column(i+2)+row,Categories[i],daily.Where(e=>e.Category==Categories[i]).Sum(e=>e.Amount),allowBlank:true);
            Compare("F"+row,"每日小计",daily.Sum(e=>e.Amount),$"SUM(B{row}:E{row})");
        }
        for(int i=0;i<=4;i++)
        {
            string col=WorkbookPackage.Column(i+2);
            Compare(col+total,i==4?"总计":Categories[i]+"合计",regular.Where(e=>i==4 || e.Category==Categories[i]).Sum(e=>e.Amount),$"SUM({col}2:{col}{total-1})");
        }
        var columns=sheet.AttachmentColumns();
        var positions=new HashSet<string>();
        foreach(var entry in entries.Where(e=>e.Path!=""))
        {
            string location=files.Single(f=>f.Path==entry.Path).Sources[0];
            int index=Array.IndexOf(Categories,entry.Category);
            int row=entry.Substitute?total+1:int.Parse(entry.Date[^2..])+1;
            int col=int.Parse(location.Split('C')[1]);
            if(!positions.Add(location) || location!=$"R{row}C{col}" || col<7 || col>=columns[4] ||
                !entry.Substitute && (index<0 || col<columns[index] || col>=columns[index+1]))
                issues.Add(prefix+location+" 原件所在行或类别与明细不一致");
        }
        bool invoice=sheet.Name=="已开票";
        int footer=total+1;
        if(sheet.Get("E"+footer)!="新开票")
        {
            if(current || amounts.Substitute!=0 || !invoice || sheet.Get("E"+(footer+1))!="")issues.Add(prefix+"E"+footer+" 新开票行缺失");
            return;
        }
        if(missingOffset && !invoice)return;
        Compare("F"+footer,"新开票",invoice?amounts.Substitute:amounts.UnbilledSubstituteDisplay());
        if(missingOffset)return;
        int payable=footer+1;
        bool over=invoice && amounts.Substitute>amounts.Unbilled;
        if(invoice && sheet.Get("E"+payable)=="未开票金额")
        {
            Compare("F"+payable,"未开票金额",amounts.Unbilled);
            if(sheet.Get("E"+(payable+1))!="新开票可付金额")issues.Add(prefix+"有效替票标签缺失");
            Compare("F"+(payable+1),"有效替票",AmountMath.EffectiveSubstitute(amounts.Substitute,amounts.Unbilled));
            payable+=2;
        }
        else if(over)issues.Add(prefix+"替票超额，缺少无票上限和有效替票行");
        if(sheet.Get("E"+payable) is not ("应付款" or "应发"))issues.Add(prefix+"E"+payable+" 应付款行缺失");
        Compare("F"+payable,"应付款",amounts.Payable(invoice?"invoiced":"uninvoiced"),
            invoice && payable==footer+1?$"SUM(F{total}:F{footer})":null);
    }
}
