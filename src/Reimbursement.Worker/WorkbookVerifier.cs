using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;

internal static class WorkbookVerifier
{
    public static void VerifySettlement(OfficeJob job,WorkerResult result)
    {
        var ctx=job.Context!;
        if(result.Summary?.Context!=ctx || result.Month!=job.Month || result.Summary.FilePayable!=ctx.Payable(job.ExportMode))
            throw new InvalidDataException("生成后的报销月份、对冲记录或本文件应付款与任务不一致");
        var expected=job.ExportMode=="invoiced"?[]:job.NoInvoices!;
        var restored=result.NoInvoicePayments!;
        if(restored.Count!=expected.Count || expected.Any(n=>!restored.Any(x=>x with{Path=n.Path}==n)))
            throw new InvalidDataException("生成后无票明细与请求不一致");
        var invoices=job.ExportMode=="uninvoiced"?[]:job.All;
        if(invoices.Count!=result.Invoices!.Count || invoices.Any(i=>!result.Invoices.Any(x=>
            x.Sha256==i.Sha256 && x.Purpose==i.Purpose && InvoiceValues.From(x)==InvoiceValues.From(i))))
            throw new InvalidDataException("生成后的发票数量、用途、字段或原件摘要不一致");
        if(invoices.Count>0)Check(job);
    }
    // 金额判等统一调用 BusinessRules.MoneyEquals：按分四舍五入（AwayFromZero）后精确比较，替代原本地 epsilon 容差实现
    public static object Check(OfficeJob job)
    {
        var monthly=job.All.Where(i=>i.Purpose==InvoicePurposes.Monthly).ToList();
        int monthDays=DateTime.DaysInMonth(int.Parse(job.Month[..4]),int.Parse(job.Month[5..]));
        var found=WorkbookPackage.ExtractKnown(job.Target,job.All,Path.Combine(job.Assets,"提取校验"));
        SelfTests.Assert(found.Count==job.All.Count&&found.Select(x=>x.Sha256).Order().SequenceEqual(job.All.Select(x=>x.Sha256).Order()),"全部原 PDF 字节与数量一致");
        var p=WorkbookPackage.Read(job.Target);var sheet=WorkbookPackage.SheetPart(p,"已开票");var cells=WorkbookPackage.Cells(p,sheet);
        var noteColumn = cells.Single(x => System.Text.RegularExpressions.Regex.IsMatch(x.Key, @"^[A-Z]+1$") && x.Value == "备注").Key[..^1];
        foreach (var corrected in job.All.Where(i => i.Correction != null))
            SelfTests.Assert(cells.GetValueOrDefault(noteColumn + InvoiceLayout.Row(corrected,monthDays), "").Replace("人工修改[", "人工纠正[").Contains("人工纠正[" + corrected.Number + "]：" + corrected.Correction!.Edit.Reason), "人工纠正原因写入对应日期备注");
        var correctionRecords = RecognitionWorkbookCorrections.Read(p);
        SelfTests.Assert(correctionRecords.Count == job.All.Count(i => i.Correction != null), "人工纠正记录数量保留");
        foreach (var invoice in job.All.Where(i => i.Correction != null))
            SelfTests.Assert(correctionRecords.TryGetValue(invoice.Sha256, out var audit) && JsonSerializer.Serialize(audit) == JsonSerializer.Serialize(invoice.Correction), "人工纠正原值、改值和原因完整保留");
        var xml=WorkbookPackage.Xml(p[sheet]);var ns=WorkbookPackage.M;int days=DateTime.DaysInMonth(int.Parse(job.Month[..4]),int.Parse(job.Month[5..]));
        SelfTests.Assert(cells["A1"].Contains("时间")&&cells["B1"].Contains("住宿"),"正式模板表头");
        SelfTests.Assert(cells["A"+(days+2)]=="总计","总计行位置");
        var cellXml=xml.Descendants(ns+"c").ToDictionary(x=>x.Attribute("r")!.Value);
        string[] cats=["住宿费","车辆费","交通票据","其他费用"];
        for(int day=1;day<=days;day++)
        {
            var date=DateTime.FromOADate(double.Parse(cells["A"+(day+1)],CultureInfo.InvariantCulture));
            SelfTests.Assert(date.ToString("yyyy-MM-dd")==job.Month+$"-{day:00}","日期行完整");
            decimal sum=0;
            for(int i=0;i<4;i++)
            {
                var key=WorkbookPackage.Column(i+2)+(day+1);decimal actual=string.IsNullOrEmpty(cells.GetValueOrDefault(key))?0:decimal.Parse(cells[key],CultureInfo.InvariantCulture);
                var expected=monthly.Where(x=>x.Date==date.ToString("yyyy-MM-dd")&&x.Category==cats[i]).Sum(x=>x.Amount);
                SelfTests.Assert(BusinessRules.MoneyEquals(actual,expected),"每日分类金额: "+key);sum+=expected;
            }
            var f="F"+(day+1);SelfTests.Assert(WorkbookPackage.FormulaAt(cellXml,f)==$"SUM(B{day+1}:E{day+1})","每日小计公式");
            SelfTests.Assert(BusinessRules.MoneyEquals(decimal.Parse(cells[f],CultureInfo.InvariantCulture),sum),"每日小计缓存");
        }
        for(int col=2;col<=6;col++)
        {
            var letter=WorkbookPackage.Column(col);var key=letter+(days+2);
            SelfTests.Assert(WorkbookPackage.FormulaAt(cellXml,key)==$"SUM({letter}2:{letter}{days+1})","总计 SUM 公式: "+key);
            var expected=col==6?monthly.Sum(x=>x.Amount):monthly.Where(x=>x.Category==cats[col-2]).Sum(x=>x.Amount);
            SelfTests.Assert(BusinessRules.MoneyEquals(decimal.Parse(cells[key],CultureInfo.InvariantCulture),expected),"月度分类合计: "+key);
        }
        int payableRow=days+(job.Context!.Substitute>job.Context.Unbilled?6:4);
        SelfTests.Assert(cells["E"+payableRow]=="应付款" &&
            BusinessRules.MoneyEquals(decimal.Parse(cells["F"+payableRow],CultureInfo.InvariantCulture),job.Context.Payable("invoiced")),"有票应付款");
        var pane=xml.Descendants(ns+"pane").Single();
        SelfTests.Assert(((string?)pane.Attribute("state") is "frozen" or "frozenSplit") && (string?)pane.Attribute("ySplit")=="1" && ((string?)pane.Attribute("xSplit") is null or "0"),"只冻结第一行标题");
        var sourcePackage=WorkbookPackage.Read(job.Source);
        foreach(var collection in new[]{"fonts","fills","borders","cellStyleXfs","cellXfs"})
        {
            var before=WorkbookPackage.Xml(sourcePackage["xl/styles.xml"]).Root!.Element(ns+collection)?.Elements().ToArray()??[];
            var after=WorkbookPackage.Xml(p["xl/styles.xml"]).Root!.Element(ns+collection)?.Elements().ToArray()??[];
            SelfTests.Assert(before.Length<=after.Length&&before.Select((x,i)=>System.Xml.Linq.XNode.DeepEquals(x,after[i])).All(x=>x),"原样式资源前缀保留: "+collection);
        }
        var note=cells.Single(x=>x.Key.EndsWith('1')&&x.Value=="备注").Key[..^1];
        bool hasNote=cells.GetValueOrDefault(note+"2")=="技术验证备注：首日保留";
        if(job.SetTestNote||!job.NewWorkbook&&WorkbookPackage.TrySheetPart(sourcePackage,"已开票") is string prior && WorkbookPackage.Cells(sourcePackage,prior).Values.Contains("技术验证备注：首日保留"))
        {
            SelfTests.Assert(hasNote&&cells[note+(days+2)]=="技术验证备注：总计保留","备注随扩列/追加保留");
            var styles=WorkbookPackage.Xml(p["xl/styles.xml"]);var styleIndex=int.Parse(cellXml[note+"2"].Attribute("s")!.Value);
            var xf=styles.Root!.Element(ns+"cellXfs")!.Elements().ElementAt(styleIndex);var fontIndex=int.Parse(xf.Attribute("fontId")!.Value);
            SelfTests.Assert(styles.Root.Element(ns+"fonts")!.Elements().ElementAt(fontIndex).Element(ns+"b")!=null,"备注粗体格式保留");
        }
        // Locate each object's name through the worksheet's DrawingML relation.
        var rels=p.ContainsKey(WorkbookPackage.RelPart(sheet))?WorkbookPackage.Xml(p[WorkbookPackage.RelPart(sheet)]).Root!.Elements().ToDictionary(x=>x.Attribute("Id")!.Value,x=>x.Attribute("Target")!.Value):new Dictionary<string,string>();
        string Resolve(string target)=>new Uri(new Uri("https://xlsx.local/"+sheet),target).AbsolutePath.TrimStart('/');
        var drawingId=xml.Root!.Element(ns+"drawing")?.Attribute(WorkbookPackage.R+"id")?.Value;
        var names=new Dictionary<string,string>();
        if(drawingId!=null)
            foreach(var element in WorkbookPackage.Xml(p[Resolve(rels[drawingId])]).Descendants().Where(x=>x.Name.LocalName=="cNvPr"))
                names[element.Attribute("id")!.Value]=element.Attribute("name")!.Value;
        var imageErrors=new List<double>();
        foreach(var obj in xml.Descendants(ns+"oleObject").Where(x=>x.Element(ns+"objectPr")!=null))
        {
            var id=obj.Attribute("shapeId")!.Value;
            SelfTests.Assert(names.ContainsKey(id)&&names[id].StartsWith("PDF_"),"附件身份在原生对象图中保留");
            var invoice=job.All.Single(x=>"PDF_"+x.Identity==names[id]);var prop=obj.Element(ns+"objectPr")!;
            var image=Resolve(rels[prop.Attribute(WorkbookPackage.R+"id")!.Value]);var data=p[image];
            int fw=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(32))-BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24));
            int fh=BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(36))-BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(28));
            var temp=Path.Combine(job.Assets,"提取校验",invoice.Identity+".emf");File.WriteAllBytes(temp,data);
            using var expected=Preview.Canvas(Path.Combine(job.Assets,invoice.Sha256+".png"),720,(int)Math.Round(720d*fh/fw));
            imageErrors.Add(Preview.Check(temp,expected));
            var anchor=prop.Element(ns+"anchor")!;var from=anchor.Elements().First(x=>x.Name.LocalName=="from");
            var to=anchor.Elements().First(x=>x.Name.LocalName=="to");
            int Value(System.Xml.Linq.XElement parent,string name)=>int.Parse(parent.Elements().First(x=>x.Name.LocalName==name).Value);
            SelfTests.Assert(Value(from,"row")==InvoiceLayout.Row(invoice,days)-1,"附件日期锚点正确");
            if(invoice.Purpose==InvoicePurposes.Substitute)
            {
                var substitutes=job.All.Where(i=>i.Purpose==InvoicePurposes.Substitute).OrderBy(i=>i.Identity,StringComparer.Ordinal).ToArray();
                SelfTests.Assert(Value(from,"col")==6+Array.FindIndex(substitutes,i=>i.Identity==invoice.Identity),"替票从G列逐格排列");
            }
            // Each preview is deliberately contained within one cell.
            SelfTests.Assert(Value(from,"row")==Value(to,"row")&&Value(from,"col")==Value(to,"col"),"附件未跨格覆盖");
            double width=(Value(to,"colOff")-Value(from,"colOff"))/12700d,height=(Value(to,"rowOff")-Value(from,"rowOff"))/12700d;
            SelfTests.Assert(Math.Abs(width-fw*72/2540d)<.15&&Math.Abs(height-fh*72/2540d)<.15,"EMF 物理尺寸与对象锚点一致");
        }
        return new{passed=true,count=found.Count,total=job.Context.Payable("invoiced"),days,onlyBilledSheet=job.ExportMode=="invoiced",originalStyleResourcesPreserved=true,notePreserved=hasNote,previewMeanErrors=imageErrors};
    }
}
