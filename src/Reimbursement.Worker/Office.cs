using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

internal record OfficeJob(string Kind,string Source,string Target,string Month,List<Invoice> All,List<string> NewNumbers,string Assets,bool NewWorkbook,bool Patch=true,bool SetTestNote=false,bool SaveOnly=false,string? TypographySource=null,List<NoInvoicePayment>? NoInvoices=null,string ExportMode="all",SettlementContext? Context=null);
internal static class Office
{
    [DllImport("ole32.dll",PreserveSig=false)] static extern void CoCreateInstance(in Guid clsid,IntPtr outer,uint context,in Guid iid,[MarshalAs(UnmanagedType.IDispatch)]out object instance);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    static readonly string[] Categories=["住宿费","车辆费","交通票据","其他费用"];
    public static object Export(OfficeJob job)
    {
        var monthly=job.All.Where(i=>i.Purpose==InvoicePurposes.Monthly).ToList();
        var substitutes=job.All.Where(i=>i.Purpose==InvoicePurposes.Substitute).OrderBy(i=>i.Identity,StringComparer.Ordinal).ToArray();
        var watch=Stopwatch.StartNew();var existingPids=Process.GetProcesses().Select(p=>p.Id).ToHashSet();
        var clsid=new Guid(job.Kind=="excel"?"00024500-0000-0000-C000-000000000046":"45540001-5750-5300-4B49-4E47534F4655");
        CoCreateInstance(clsid,IntPtr.Zero,4u|(job.Kind=="excel"?0x80000u:0x40000u),new Guid("00020400-0000-0000-C000-000000000046"),out var instance);
        dynamic app=instance;dynamic? book=null;var snapshots=new List<object>();uint officePid=0;
        try
        {
            app.Visible=false;app.DisplayAlerts=false;
            try{GetWindowThreadProcessId(new IntPtr((int)app.Hwnd),out officePid);}
            catch{ /* Some WPS versions omit Hwnd; do not guess or kill unrelated processes. */ }
            long officeStarted=0;try{if(officePid!=0)using(var process=Process.GetProcessById((int)officePid))officeStarted=process.StartTime.ToUniversalTime().Ticks;}catch(ArgumentException){}
            Console.WriteLine(JsonSerializer.Serialize(new{type="office",pid=officePid,started=officeStarted,owned=officePid!=0&&!existingPids.Contains((int)officePid)}));
            if(officePid!=0&&!existingPids.Contains((int)officePid))Program.OwnedOffice[(int)officePid]=officeStarted;
            book=app.Workbooks.Open(Path.GetFullPath(job.Source),0,true);
            // 追加单页历史时，只从正式模板复制缺失页，原页（含备注）仍保留。
            bool HasSheet(string name)
            {
                for(int j=1;j<=book.Worksheets.Count;j++)if((string)book.Worksheets[j].Name==name)return true;
                return false;
            }
            bool addedInvoice=false;
            if(!job.SaveOnly)
            {
                foreach(var name in new[]{"已开票","未开票"})
                {
                    if(HasSheet(name) || name=="已开票" && job.ExportMode=="uninvoiced" || name=="未开票" && job.ExportMode=="invoiced")continue;
                    if(!File.Exists(job.TypographySource))throw new InvalidDataException($"历史缺少{name}页，未找到补页模板");
                    dynamic template=app.Workbooks.Open(Path.GetFullPath(job.TypographySource!),0,true);
                    try
                    {
                        if(name=="已开票"){template.Worksheets[name].Copy(book.Sheets[1]);addedInvoice=true;}
                        else template.Worksheets[name].Copy(Type.Missing,book.Sheets[book.Sheets.Count]);
                    }
                    finally{template.Close(false);}
                }
            }
            // 按导出模式获取将要写入的 sheet 引用：invoiced 写已开票、uninvoiced 写未开票、all 两个都写
            dynamic? s = job.ExportMode!="uninvoiced" ? book.Worksheets["已开票"] : null;
            dynamic? sNo = job.ExportMode!="invoiced" ? book.Worksheets["未开票"] : null;
            if(!job.SaveOnly)
            {
                // 按导出模式保留 sheet：invoiced 只留已开票、uninvoiced 只留未开票、all 两个都留
                string? keepOnly = job.ExportMode switch { "invoiced"=>"已开票", "uninvoiced"=>"未开票", _=>null };
                for(int i=(int)book.Sheets.Count;i>=1;i--)
                    if(keepOnly!=null && Convert.ToString(book.Sheets[i].Name)!=keepOnly) book.Sheets[i].Delete();
            }
            else
            {
                // SaveOnly：保持原有行为——只保留已开票，未开票由 PreserveUntouchedSheet 从源恢复
                for(int i=(int)book.Sheets.Count;i>=1;i--)if(Convert.ToString(book.Sheets[i].Name)!="已开票")book.Sheets[i].Delete();
            }
            if(job.SaveOnly)
            {
                int objectCount=s!.OLEObjects().Count;book.SaveAs(Path.GetFullPath(job.Target),51);book.Close(false);book=null;
                WorkbookPackage.PreserveUntouchedSheet(job.Source,job.Target,retainOtherSheet:job.SaveOnly);
                return new{job.Kind,job.Target,count=objectCount,saveOnly=true,totalSeconds=watch.Elapsed.TotalSeconds};
            }
            // 公共计算：已开票/未开票写入共用的月份天数与对冲金额（无票仅计已确认记录）
            var month=DateTime.ParseExact(job.Month+"-01","yyyy-MM-dd",CultureInfo.InvariantCulture);int days=DateTime.DaysInMonth(month.Year,month.Month);
            decimal noInvoiceTotal = job.NoInvoices?.Where(n => n.Confirmed).Sum(n => n.Amount) ?? 0m;
            decimal substituteTotal = substitutes.Sum(i => i.Amount);
            bool overSubstitute = substituteTotal > noInvoiceTotal;
            // 外层变量：已开票写入块内赋值，return 语句与未开票块共用；uninvoiced 模式保持默认值
            decimal total = 0m;var presentations=new List<(Invoice,float,float)>();var noInvPreviews=new List<(string Path,float Width,float Height)>();int addedColumns=0,noteColumn=0;
            if(s!=null)
            {
                if(!Convert.ToString(s.Cells[1,1].Value2)!.Contains("时间")||!Convert.ToString(s.Cells[1,2].Value2)!.Contains("住宿"))
                    throw new InvalidDataException("已开票表头不符合正式模板");
                int previousDays=0;for(int row=2;row<40;row++){if(Convert.ToString(s.Cells[row,1].Value2)=="总计")break;previousDays++;}
                if(previousDays is <28 or >31)throw new InvalidDataException("历史日期区或总计无法确定");
                if(!job.NewWorkbook && !addedInvoice)
                {
                    string rawDate = Convert.ToString(s.Cells[2,1].Value2, CultureInfo.InvariantCulture)!;
                    var history=rawDate.Length==8 && DateTime.TryParseExact(rawDate,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsedDate) ? parsedDate : DateTime.FromOADate(Convert.ToDouble(s.Cells[2,1].Value2));
                    if(history.Year!=month.Year||history.Month!=month.Month)throw new InvalidDataException("历史月份与追加月份不符");
                }
                if(days>previousDays)s.Rows[$"{previousDays+2}:{days+1}"].Insert();
                if(days<previousDays)s.Rows[$"{days+2}:{previousDays+1}"].Delete();
                for(int day=1;day<=days;day++){s.Cells[day+1,1].Value2=month.AddDays(day-1).ToOADate();s.Cells[day+1,1].NumberFormat="yyyymmdd";}
                s.Cells[days+2,1].Value2="总计";
                // 先清空尾部区域旧内容（追加场景可能残留上一次的超额行/旧应发），再写入
                s.Range[$"A{days+3}:F{days+6}"].Interior.Pattern = -4142;
                s.Range[$"E{days+3}:F{days+6}"].ClearContents();
                // Row days+3 新开票：始终写原始上传替票合计
                s.Cells[days+3, 5].Value2 = "新开票";
                s.Cells[days+3, 6].Value2 = (double)decimal.Round(substituteTotal, 2, MidpointRounding.AwayFromZero);
                if (overSubstitute)
                {
                    // 超额布局：未开票金额(days+4) + 新开票可付金额(days+5=有效替票) + 应付款(days+6=月度+有效替票)
                    s.Cells[days+4, 5].Value2 = "未开票金额";
                    s.Cells[days+4, 6].Value2 = (double)decimal.Round(noInvoiceTotal, 2, MidpointRounding.AwayFromZero);
                    s.Cells[days+5, 5].Value2 = "新开票可付金额";
                    s.Cells[days+5, 6].Value2 = (double)decimal.Round(AmountMath.EffectiveSubstitute(substituteTotal, noInvoiceTotal), 2, MidpointRounding.AwayFromZero);
                    s.Cells[days+6, 5].Value2 = "应付款";
                    s.Cells[days+6, 6].Value2 = (double)decimal.Round(AmountMath.InvoicedPayable(monthly.Sum(i => i.Amount),substituteTotal,noInvoiceTotal), 2, MidpointRounding.AwayFromZero);
                    s.Range[$"F{days+3}:F{days+6}"].NumberFormat = "0.00";
                    s.Rows[days+3].RowHeight = 80; s.Rows[days+4].RowHeight = 40; s.Rows[days+5].RowHeight = 40; s.Rows[days+6].RowHeight = 40;
                }
                else
                {
                    // 非超额（替票≤无票）：替票全部有效，保持两行布局；文案由原"应发"统一为"应付款"，公式不变（回归保护金额行为）
                    s.Cells[days+4, 5].Value2 = "应付款";
                    s.Cells[days+4, 6].Formula = $"=SUM(F{days+2}:F{days+3})";
                    s.Range[$"F{days+3}:F{days+4}"].NumberFormat = "0.00";
                    s.Rows[days+3].RowHeight = 80; s.Rows[days+4].RowHeight = 40;
                }
                var starts=new int[4];var sizes=new int[4];var headers=new string[4];int next=7;
                for(int i=0;i<4;i++)
                {
                    starts[i]=next;sizes[i]=(int)s.Cells[1,next].MergeArea.Columns.Count;headers[i]=Convert.ToString(s.Cells[1,next].Value2)??"";
                    next+=sizes[i];
                }
                noteColumn=next;if(!Convert.ToString(s.Cells[1,noteColumn].Value2)!.Contains("备注"))throw new InvalidDataException("备注表头未找到");
                if(job.SetTestNote){s.Cells[2,noteColumn].Value2="技术验证备注：首日保留";s.Cells[2,noteColumn].Font.Bold=true;s.Cells[days+2,noteColumn].Value2="技术验证备注：总计保留";}
                var noteBefore=new List<(int Row,string Value,string Bold)>();
                for(int row=2;row<=days+6;row++)noteBefore.Add((row,Convert.ToString(s.Cells[row,noteColumn].Formula)??"",Convert.ToString(s.Cells[row,noteColumn].Font.Bold)??""));
                for(int i=0;i<4;i++)s.Range[s.Cells[1,starts[i]],s.Cells[1,starts[i]+sizes[i]-1]].UnMerge();
                addedColumns=0;
                for(int i=0;i<4;i++)
                {
                    int needed=monthly.Where(x=>x.Category==Categories[i]).GroupBy(x=>x.Date).Select(x=>x.Count()).DefaultIfEmpty(0).Max();
                    if(i==3)needed=Math.Max(needed,substitutes.Length-(sizes[0]+sizes[1]+sizes[2]));
                    if(needed>sizes[i])
                    {
                        int delta=needed-sizes[i],at=starts[i]+sizes[i];
                        for(int n=0;n<delta;n++)s.Columns[at].Insert();
                        sizes[i]+=delta;addedColumns+=delta;for(int j=i+1;j<4;j++)starts[j]+=delta;noteColumn+=delta;
                    }
                }
                for(int i=0;i<4;i++)
                {
                    dynamic area=s.Range[s.Cells[1,starts[i]],s.Cells[1,starts[i]+sizes[i]-1]];area.Merge();s.Cells[1,starts[i]].Value2=headers[i];
                }
                foreach(var note in noteBefore)
                    if((Convert.ToString(s.Cells[note.Row,noteColumn].Formula)??"")!=note.Value||(Convert.ToString(s.Cells[note.Row,noteColumn].Font.Bold)??"")!=note.Bold)
                        throw new InvalidDataException("扩列后备注内容/公式/粗体变化");
                s.Range[s.Cells[days+3,7],s.Cells[days+3,noteColumn-1]].UnMerge();
                s.Range[s.Cells[days+3,7],s.Cells[days+3,noteColumn-1]].ClearContents();
                s.Cells[days+3,noteColumn].WrapText=true;
                s.Range[$"B2:E{days+1}"].ClearContents();
                foreach(var group in monthly.GroupBy(x=>(x.Date,x.Category)))
                {
                    var date=DateTime.ParseExact(group.Key.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture);
                    if(date.Year!=month.Year||date.Month!=month.Month)throw new InvalidDataException("非本月发票不可导出");
                    int col=Array.IndexOf(Categories,group.Key.Category)+2;if(col<2)throw new InvalidDataException("未知类别");
                    // 金融口径写入边界：COM Value2 只接受 double，先按分四舍五入（AwayFromZero）再转换，
                    // 避免 decimal→double 的尾差进入单元格，保证每日分类金额与票面合计精确到分一致
                    s.Cells[date.Day+1,col].Value2=(double)decimal.Round(group.Sum(x=>x.Amount),2,MidpointRounding.AwayFromZero);
                }
                for(int row=2;row<=days+1;row++){s.Cells[row,6].Formula=$"=SUM(B{row}:E{row})";s.Rows[row].RowHeight=80;s.Cells[row,noteColumn].WrapText=true;}
                for(int col=2;col<=6;col++){var letter=WorkbookPackage.Column(col);s.Cells[days+2,col].Formula=$"=SUM({letter}2:{letter}{days+1})";}
                s.Range[$"B2:F{days+2}"].NumberFormat="0.00";
                // 在新文件里重建已开票附件，允许接收没有本程序对象名称的合法历史表；原文件只读。
                dynamic priorObjects = s.OLEObjects();
                for (int i=(int)priorObjects.Count;i>=1;i--) priorObjects.Item(i).Delete();
                foreach(var invoice in job.All)
                {
                    dynamic objects=s.OLEObjects();dynamic cell=s.Cells[InvoiceLayout.Row(invoice,days),invoice.Purpose==InvoicePurposes.Substitute?7:starts[Array.IndexOf(Categories,invoice.Category)]];
                    dynamic obj=objects.Add(Type.Missing,invoice.Path,false,true,Type.Missing,Type.Missing,"PDF "+invoice.Identity,(double)cell.Left,(double)cell.Top,85d,41d);
                    obj.Name="PDF_"+invoice.Identity;
                }
                dynamic allObjects=s.OLEObjects();if((int)allObjects.Count!=job.All.Count)throw new InvalidDataException("附件数量不一致");
                // Map by persistent object name, not list position, after column insertion and app reopening.
                for(int i=1;i<=(int)allObjects.Count;i++)
                {
                    dynamic obj=allObjects.Item(i);string name=obj.Name;
                    var invoice=job.All.Single(x=>name=="PDF_"+x.Identity);int groupIndex=Array.IndexOf(Categories,invoice.Category);
                    var siblings=invoice.Purpose==InvoicePurposes.Substitute?substitutes:monthly.Where(x=>x.Date==invoice.Date&&x.Category==invoice.Category).OrderBy(x=>x.Identity,StringComparer.Ordinal).ToArray();
                    int offset=Array.FindIndex(siblings,x=>x.Identity==invoice.Identity);dynamic cell=s.Cells[InvoiceLayout.Row(invoice,days),(invoice.Purpose==InvoicePurposes.Substitute?7:starts[groupIndex])+offset];
                    obj.ShapeRange.LockAspectRatio=0;
                    obj.Width=Math.Max(10,Math.Min(110,(double)cell.Width-8));obj.Height=52;
                    obj.Left=(double)cell.Left+((double)cell.Width-(double)obj.Width)/2;
                    obj.Top=(double)cell.Top+((double)cell.Height-(double)obj.Height)/2;obj.Placement=2;// xlMoveAndSize：对象随单元格移动并调整大小，用户拉宽/拉高单元格时预览图自适应
                    double dx=(double)obj.Left+(double)obj.Width/2-((double)cell.Left+(double)cell.Width/2),dy=(double)obj.Top+(double)obj.Height/2-((double)cell.Top+(double)cell.Height/2);
                    if(Math.Abs(dx)>.6||Math.Abs(dy)>.6)throw new InvalidDataException($"附件中心误差过大 {dx},{dy}");
                    presentations.Add((invoice,(float)(double)obj.Width,(float)(double)obj.Height));snapshots.Add(new{invoice.Identity,dx,dy,row=InvoiceLayout.Row(invoice,days),col=(invoice.Purpose==InvoicePurposes.Substitute?7:starts[groupIndex])+offset});
                }
                app.Calculate();total=Convert.ToDecimal(s.Cells[days+2,6].Value2);
                // 总计勾稽改用金融口径分级判等：双方按分舍入后精确比较，消除 Excel SUM 的浮点尾差；相差一分及以上仍拒绝
                if(!BusinessRules.MoneyEquals(total,monthly.Sum(x=>x.Amount)))throw new InvalidDataException("原件金额与月度汇总不一致");
                WriteContext(s,noteColumn,job.Context);
                s.Activate();app.ActiveWindow.FreezePanes=false;app.ActiveWindow.SplitColumn=0;app.ActiveWindow.SplitRow=1;app.ActiveWindow.FreezePanes=true;app.ActiveWindow.ScrollRow=1;app.ActiveWindow.Zoom=65;s.Range["A1"].Select();
            }
            if(sNo!=null)
            {
                WriteNoInvoiceSheet(sNo,job,month,days,noInvoiceTotal,substituteTotal,snapshots,noInvPreviews);
                if(s==null)total=noInvoiceTotal; // 仅导出未开票时，返回的 total 反映未开票总计
            }
            app.Calculate();
            book.SaveAs(Path.GetFullPath(job.Target),51);
            book.Close(false);book=null;app.Quit();
            double officeSeconds=watch.Elapsed.TotalSeconds;
            WorkbookPackage.PreserveUntouchedSheet(job.Source,job.Target,retainOtherSheet:job.SaveOnly);
            if(job.Patch&&s!=null)WorkbookPackage.PatchPreviews(job.Target,presentations,job.Assets);
            // 未开票截图预览后处理：把 OLE 默认图标显示缓存替换为截图预览 EMF（原件仍在 embeddings 供回读）。
            // 不依赖已开票 sheet（s），仅未开票模式也能生成预览；job.Patch 关闭时与已开票一致保留默认图标。
            if(job.Patch&&noInvPreviews.Count>0)WorkbookPackage.PatchNoInvoicePreviews(job.Target,noInvPreviews);
            WorkbookPackage.RestoreTypography(job.TypographySource??job.Source,job.Target,!job.NewWorkbook);
            WorkbookPackage.FreezeHeader(job.Target);
            return new{job.Kind,job.Target,count=job.All.Count,total,days,addedColumns,noteColumn,officeSeconds,totalSeconds=watch.Elapsed.TotalSeconds,placements=snapshots};
        }
        finally
        {
            if(book!=null){try{book.Close(false);}catch{}}
            try{app.Quit();}catch{}Marshal.FinalReleaseComObject(instance);
        }
    }

    private static void WriteContext(dynamic sheet,int noteColumn,SettlementContext? context)
    {
        if(context==null)return;
        dynamic cell=sheet.Cells[1,noteColumn+1];
        string old=Convert.ToString(cell.Value2)??"";
        if(old.Length>0 && !old.StartsWith(WorkbookPackage.ContextPrefix,StringComparison.Ordinal))
            throw new InvalidDataException("备注右侧已有其他内容，不能覆盖。请使用正式模板");
        cell.Value2=WorkbookPackage.ContextPrefix+JsonSerializer.Serialize(context);
        cell.NumberFormat=";;;";
        cell.Font.Color=16777215;
    }

    /// <summary>
    /// 写入「未开票」sheet：按（日期,分类）汇总已确认无票金额，写当日小计/总计，
    /// 尾部写新开票（替票总额）与应付款（无票应付），并以 OLE 嵌入无票图片、
    /// 用 CW_NOPAY: 前缀 JSON 记录元数据（白字隐藏，超长拆分）。
    /// 图片、类别或月份异常均阻止发布。
    /// </summary>
    private static void WriteNoInvoiceSheet(dynamic sNo,OfficeJob job,DateTime month,int days,decimal noInvoiceTotal,decimal substituteTotal,List<object> snapshots,List<(string Path,float Width,float Height)> noInvPreviews)
    {
        var confirmed=(job.NoInvoices??new()).Where(n=>n.Confirmed)
            // 统一按「日期升序、同日 Sha256 升序」排序：使 meta（JSON 序列化）顺序与下方 OLE 嵌入顺序一致，
            // 回读端可按嵌入位置把图片匹配到记录（OLE 改用短名 NOPAY_<序号>，不再把 Sha256 放进对象名）
            .OrderBy(n=>n.Date).ThenBy(n=>n.Sha256,StringComparer.Ordinal).ToList();
        // 表头校验：模板未开票页与已开票结构一致
        if(!Convert.ToString(sNo.Cells[1,1].Value2)!.Contains("时间")||!Convert.ToString(sNo.Cells[1,2].Value2)!.Contains("住宿"))
            throw new InvalidDataException("未开票表头不符合正式模板");
        // 调整日期区行数与本月天数一致
        int previousDays=0;for(int row=2;row<40;row++){if(Convert.ToString(sNo.Cells[row,1].Value2)=="总计")break;previousDays++;}
        if(previousDays is <28 or >31)throw new InvalidDataException("未开票历史日期区或总计无法确定");
        if(days>previousDays)sNo.Rows[$"{previousDays+2}:{days+1}"].Insert();
        if(days<previousDays)sNo.Rows[$"{days+2}:{previousDays+1}"].Delete();
        for(int day=1;day<=days;day++){sNo.Cells[day+1,1].Value2=month.AddDays(day-1).ToOADate();sNo.Cells[day+1,1].NumberFormat="yyyymmdd";}
        sNo.Cells[days+2,1].Value2="总计";
        // 清空数据区与尾部旧内容
        sNo.Range[$"B2:E{days+1}"].ClearContents();
        sNo.Range[$"A{days+3}:F{days+6}"].Interior.Pattern=-4142;
        sNo.Range[$"E{days+3}:F{days+6}"].ClearContents();
        // 按（日期,分类）汇总已确认无票金额写入 B-E；列映射 B住宿费 C车辆费 D交通票据 E其他费用
        foreach(var group in confirmed.GroupBy(x=>(x.Date,x.Category)))
        {
            var date=DateTime.ParseExact(group.Key.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(date.Year!=month.Year||date.Month!=month.Month)throw new InvalidDataException("非本月无票记录不可导出");
            int col=Array.IndexOf(Categories,group.Key.Category)+2;if(col<2)throw new InvalidDataException("无票记录未知类别");
            sNo.Cells[date.Day+1,col].Value2=(double)decimal.Round(group.Sum(x=>x.Amount),2,MidpointRounding.AwayFromZero);
        }
        // F 列当日小计 + 各列总计
        for(int row=2;row<=days+1;row++)sNo.Cells[row,6].Formula=$"=SUM(B{row}:E{row})";
        for(int col=2;col<=6;col++){var letter=WorkbookPackage.Column(col);sNo.Cells[days+2,col].Formula=$"=SUM({letter}2:{letter}{days+1})";}
        sNo.Range[$"B2:F{days+2}"].NumberFormat="0.00";
        // 备注列：把当日已确认无票记录的「备注」（付款方留言等，来自截图识别）写入模板「备注」列（通常为 S 列），
        // 让打印出的报销单也能看到每笔用途说明；按表头「备注」定位列，找不到则跳过（兼容模板变体，不破坏布局）。
        // 旧明细的位置随扩列移动。扩列前按源文件的原地址清理旧分块。
        if(!job.NewWorkbook)
        {
            var package=WorkbookPackage.Read(job.Source);
            var original=WorkbookPackage.TrySheetPart(package,"未开票");
            if(original!=null)
                foreach(var cell in WorkbookPackage.Cells(package,original).Where(WorkbookPackage.IsNoInvoiceMeta))
                    sNo.Range[cell.Key].ClearContents();
        }
        var noStarts=new int[4];
        int noteCol=7;
        dynamic priorNo=sNo.OLEObjects();
        for(int i=(int)priorNo.Count;i>=1;i--)priorNo.Item(i).Delete();
        for(int i=0;i<4;i++)
        {
            noStarts[i]=noteCol;
            int size=(int)sNo.Cells[1,noteCol].MergeArea.Columns.Count;
            int needed=confirmed.Where(x=>x.Category==Categories[i]).GroupBy(x=>x.Date).Select(g=>g.Count()).DefaultIfEmpty().Max();
            if(needed>size)
            {
                sNo.Cells[1,noteCol].MergeArea.UnMerge();
                for(int j=size;j<needed;j++)sNo.Columns[noteCol+size].Insert();
                sNo.Range[sNo.Cells[1,noteCol],sNo.Cells[1,noteCol+needed-1]].Merge();
                size=needed;
            }
            noteCol+=size;
        }
        if(Convert.ToString(sNo.Cells[1,noteCol].Value2)!="备注")throw new InvalidDataException("未开票备注列无法定位");
        WriteContext(sNo,noteCol,job.Context);
        if (noteCol > 0)
        {
            // 对整个备注数据区统一设自动换行（即使某行暂无备注也保持换行属性，回写/打印时多行备注不溢出）；
            // ClearContents 只清内容不清格式，先清后设互不影响。
            var noteRange = sNo.Range[sNo.Cells[2, noteCol], sNo.Cells[days + 1, noteCol]];
            noteRange.ClearContents();
            noteRange.WrapText = true;
            foreach (var g in confirmed.GroupBy(n => n.Date).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var date = DateTime.ParseExact(g.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (date.Year != month.Year || date.Month != month.Month) continue;
                var notes = g.Select(x => x.Note).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).ToList();
                if (notes.Count == 0) continue;
                var cell = sNo.Cells[date.Day + 1, noteCol];
                cell.NumberFormat="@";
                cell.Value2 = string.Join("\n", notes);
            }
        }
        // 「新开票」显示替票总额。无票应付款仍按有效替票对冲。
        sNo.Cells[days+3,5].Value2="新开票";
        sNo.Cells[days+3,6].Value2=(double)(job.Context?.UnbilledSubstituteDisplay() ?? substituteTotal);
        sNo.Cells[days+4,5].Value2="应付款";
        // 注意参数顺序：NoInvoicePayable(substitute, noInvoice) = max(无票−替票, 0)；超额时替票>无票 → 无票应付为 0
        sNo.Cells[days+4,6].Value2=(double)decimal.Round(AmountMath.NoInvoicePayable(substituteTotal,noInvoiceTotal),2,MidpointRounding.AwayFromZero);
        sNo.Range[$"F{days+3}:F{days+4}"].NumberFormat="0.00";
        sNo.Rows[days+3].RowHeight=80;sNo.Rows[days+4].RowHeight=40;
        // JSON 元数据：序列化已确认无票记录，前缀 CW_NOPAY:，写数据区外单元格（AX 列起），字体白色隐藏；超 32767 拆分多格
        // 不向财务文件泄露本机临时绝对路径。历史按原件哈希恢复。
        var json=JsonSerializer.Serialize(confirmed.Select(n=>n with{Path=Path.GetFileName(n.Path)}));
        const int chunk=30000;
        int metaCol=Math.Max(50,noteCol+2);
        for(int i=0,written=0;written<json.Length;i++,written+=chunk)
        {
            string piece=WorkbookPackage.NoInvoicePrefix+json.Substring(written,Math.Min(chunk,json.Length-written));
            var cell=sNo.Cells[1,metaCol+i];cell.Value2=piece;cell.Font.Color=16777215; // 白字隐藏
        }
        int embedSeq=0; // 全局嵌入序号：保证 OLE 对象 Name 唯一，避免同图重复导入（同 Sha256）或空哈希时重名抛「不能设置 OLEObject 的 Name 属性」
        foreach(var g in confirmed.GroupBy(n=>n.Date).OrderBy(g=>g.Key,StringComparer.Ordinal))
        {
            var date=DateTime.ParseExact(g.Key,"yyyy-MM-dd",CultureInfo.InvariantCulture);int row=date.Day+1;
            var slotByCat=new int[4]; // 每个日期内按类别分别计数横向位置，不同日期互不复用（各在自己的日期行）
            foreach(var pay in g.OrderBy(x=>x.Sha256,StringComparer.Ordinal))
            {
                if(!File.Exists(pay.Path))throw new InvalidDataException($"截图缺失，请重新导入：{pay.Origin}");
                int catIdx=Array.IndexOf(Categories,pay.Category);
                int baseCol=catIdx>=0?noStarts[catIdx]:7; // 未知类别兜底放第 7 列，避免越界
                int slot=catIdx>=0?slotByCat[catIdx]++:0;
                dynamic cell=sNo.Cells[row,baseCol+slot];
                dynamic objs=sNo.OLEObjects();
                // 对象名用短名 NOPAY_<序号>：Excel COM 会拒绝设置含 64 位 Sha256 的长名（约 72 字符），
                // 抛「不能设置类 OLEObject 的 Name 属性」导致整个导出失败。短名由 embedSeq 保证唯一，
                // 回读端按嵌入顺序匹配 meta（meta 已与嵌入同序），旧版长名报销单仍按 Sha256 匹配兼容。
                string newName="NOPAY_"+embedSeq++;
                // DisplayAsIcon=true：截图作为 OLE 包对象嵌入（原件存 xl/embeddings 供回读端提取）。
                // PNG/JPG 无 OLE 服务器，true 仅生成默认图标显示缓存；随后 PatchNoInvoicePreviews
                // 把 objectPr 关联的 .emf 显示缓存替换为截图预览 EMF，单元格内即显示小预览图而非附件图标。
                // 镜像已开票页的居中适配逻辑，让小预览图在格内居中。
                dynamic obj=objs.Add(Type.Missing,pay.Path,false,true,Type.Missing,Type.Missing,newName,(double)cell.Left,(double)cell.Top,85d,52d);
                try{ if(Convert.ToString(obj.Name)!=newName) obj.Name=newName; }catch{ /* 命名失败不阻断导出，回读按顺序仍可匹配 */ }
                obj.ShapeRange.LockAspectRatio=0;
                obj.Width=Math.Max(10,Math.Min(80,(double)cell.Width-6));
                obj.Height=Math.Max(10,Math.Min(48,(double)cell.Height-6));
                obj.Left=(double)cell.Left+((double)cell.Width-(double)obj.Width)/2;
                obj.Top=(double)cell.Top+((double)cell.Height-(double)obj.Height)/2;
                obj.Placement=2;// xlMoveAndSize：预览图随单元格移动并调整大小
                // 记录（源图路径,显示宽,高），供 PatchNoInvoicePreviews 按嵌入顺序替换显示缓存；
                noInvPreviews.Add((pay.Path,(float)(double)obj.Width,(float)(double)obj.Height));
                snapshots.Add(new{pay.Sha256,row,col=baseCol+slot});
            }
        }
    }

    // 协议测试夹具：用 Excel COM 打开源文件并另存为目标，模拟外部应用交叉保存，
    // 验证 CW_NOPAY 元数据与 OLE 嵌入图片在重存后不丢（本机无 WPS，WPS 路径需手动验证）
    internal static void ResaveByExcel(string source,string target)
    {
        var clsid=new Guid("00024500-0000-0000-C000-000000000046");
        CoCreateInstance(clsid,IntPtr.Zero,4u|0x80000u,new Guid("00020400-0000-0000-C000-000000000046"),out var instance);
        dynamic app=instance;dynamic? book=null;uint officePid=0;
        var existingPids=Process.GetProcesses().Select(p=>p.Id).ToHashSet();
        try
        {
            app.Visible=false;app.DisplayAlerts=false;
            try{GetWindowThreadProcessId(new IntPtr((int)app.Hwnd),out officePid);}catch{}
            if(officePid!=0&&!existingPids.Contains((int)officePid)){long started=0;try{using var pr=Process.GetProcessById((int)officePid);started=pr.StartTime.ToUniversalTime().Ticks;}catch(ArgumentException){}Program.OwnedOffice[(int)officePid]=started;}
            book=app.Workbooks.Open(Path.GetFullPath(source),0,false);
            book.SaveAs(Path.GetFullPath(target),51); // 51 = xlOpenXMLWorkbook (.xlsx)
            book.Close(false);
        }
        finally
        {
            if(book!=null)try{Marshal.FinalReleaseComObject(book);}catch{}
            try{app.Quit();}catch{}
            Marshal.FinalReleaseComObject(instance);
        }
    }
}
