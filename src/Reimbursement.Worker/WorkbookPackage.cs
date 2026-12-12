using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.Json;
using System.Xml.Linq;

[ComImport,Guid("0000000B-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IStorageRead
{
    void CreateStream([MarshalAs(UnmanagedType.LPWStr)]string name,uint mode,uint r1,uint r2,out IStream stream);
    void OpenStream([MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr reserved,uint mode,uint r2,out IStream stream);
}
internal static class WorkbookPackage
{
    public static readonly XNamespace M="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static readonly XNamespace R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    [DllImport("ole32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void StgOpenStorage(string name,IntPtr priority,uint mode,IntPtr exclude,uint reserved,out IStorageRead storage);
    public static Dictionary<string,byte[]> Read(string path)
    {using var z=ZipFile.OpenRead(path);return z.Entries.ToDictionary(x=>x.FullName,x=>{using var s=x.Open();using var m=new MemoryStream();s.CopyTo(m);return m.ToArray();});}
    public static XDocument Xml(byte[] bytes){using var s=new MemoryStream(bytes);return XDocument.Load(s);}
    // 导出后处理（替换预览/还原字体/保留未开票页/写纠正记录等）把临时 zip 覆盖回目标文件，
    // 但 Excel COM 刚 SaveAs/Close 后文件句柄可能尚未释放，File.Move 覆盖会偶发 UnauthorizedAccessException
    // （或 IOException），导致整次导出失败、目标文件未落盘。对「目标被占用」类异常做有限次退避重试。
    internal static void MoveOverwriteWithRetry(string source,string target)
    {
        for(int attempt=0;attempt<8;attempt++)
        {
            try{File.Move(source,target,true);return;}
            catch(UnauthorizedAccessException) when(attempt<7){System.Threading.Thread.Sleep(300+attempt*200);}
            catch(IOException) when(attempt<7){System.Threading.Thread.Sleep(300+attempt*200);}
        }
    }
    public static string SheetPart(Dictionary<string,byte[]> p,string name)
    {
        var id=Xml(p["xl/workbook.xml"]).Descendants(M+"sheet").Single(s=>(string?)s.Attribute("name")==name).Attribute(R+"id")!.Value;
        var target=Xml(p["xl/_rels/workbook.xml.rels"]).Root!.Elements().Single(x=>(string?)x.Attribute("Id")==id).Attribute("Target")!.Value;
        return Resolve("xl/workbook.xml",target);
    }
    // 防御性获取 sheet 部件名：sheet 不存在时返回 null（SheetPart 内部用 Single 会抛异常）。
    // 导出未开票模式时目标文件不含「已开票」页，后处理步骤须据此跳过，避免崩溃。
    public static string? TrySheetPart(Dictionary<string,byte[]> p,string name)
    {
        try{return SheetPart(p,name);}catch{return null;}
    }
    // 读取未开票 sheet 的 CW_NOPAY: 前缀单元格，拼接去前缀后反序列化为无票记录列表。
    // 无页或无记录时由调用方判断旧版。损坏的记录必须显式报错。
    public const string NoInvoicePrefix="CW_NOPAY:";
    internal static bool IsNoInvoiceMeta(KeyValuePair<string,string> cell) =>
        cell.Value.StartsWith(NoInvoicePrefix,StringComparison.Ordinal) &&
        System.Text.RegularExpressions.Regex.IsMatch(cell.Key,@"^[A-Z]+1$");
    public static List<NoInvoicePayment>? ReadNoInvoiceMeta(Dictionary<string,byte[]> p)
    {
        var sheet=TrySheetPart(p,"未开票");if(sheet==null)return null;
        var pieces=Cells(p,sheet).Where(IsNoInvoiceMeta)
            .OrderBy(kv=>kv.Key.Length).ThenBy(kv=>kv.Key,StringComparer.Ordinal).ToArray();
        if(pieces.Length==0)return null;
        var raw=string.Concat(pieces.Select(kv=>kv.Value[NoInvoicePrefix.Length..]));
        try{return JsonSerializer.Deserialize<List<NoInvoicePayment>>(raw) ?? throw new InvalidDataException("无票明细为空，无法核验");}
        catch(JsonException ex){throw new InvalidDataException("无票明细数据损坏，请从原任务重新导出",ex);}
    }
    public const string ContextPrefix="CW_SETTLE:";
    public static SettlementContext? Context(Dictionary<string,string> cells)
    {
        var rows=cells.Where(k=>k.Value.StartsWith(ContextPrefix,StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(k.Key,@"^[A-Z]+1$")).ToArray();
        if(rows.Length==0)return null;
        try
        {
            if(rows.Length!=1)throw new InvalidDataException("对冲记录重复");
            var data=JsonSerializer.Deserialize<SettlementContext>(rows[0].Value[ContextPrefix.Length..])
                ?? throw new InvalidDataException("对冲记录为空");
            data.Validate();
            return data;
        }
        catch(JsonException ex){throw new InvalidDataException("对冲记录损坏，请重新导出",ex);}
    }
    static string Resolve(string part,string target)=>new Uri(new Uri("https://xlsx.local/"+part),target).AbsolutePath.TrimStart('/');
    public static string RelPart(string sheet)=>Path.GetDirectoryName(sheet)!.Replace('\\','/')+"/_rels/"+Path.GetFileName(sheet)+".rels";
    public static Dictionary<string,string> Cells(Dictionary<string,byte[]> p,string sheet)
    {
        var strings=p.ContainsKey("xl/sharedStrings.xml")?Xml(p["xl/sharedStrings.xml"]).Descendants(M+"si").Select(x=>string.Concat(x.Descendants(M+"t").Select(t=>t.Value))).ToArray():[];
        return Xml(p[sheet]).Descendants(M+"c").ToDictionary(x=>x.Attribute("r")!.Value,x=>
        {var v=x.Element(M+"v")?.Value??"";return (string?)x.Attribute("t")=="s"?strings[int.Parse(v)]: (string?)x.Attribute("t")=="inlineStr"?string.Concat(x.Descendants(M+"t").Select(t=>t.Value)):v;});
    }
    public static string OtherSheetFingerprint(string path)
    {
        var p=Read(path);var part=SheetPart(p,"未开票");var xml=Xml(p[part]);var cells=Cells(p,part);
        // Compare original content, formulas, style indices, merges and explicit dimensions.
        // This is a structured template comparison, not a universal Office round-trip proof.
        var normalized=new {
            cells=xml.Descendants(M+"c").Select(c=>new{r=(string?)c.Attribute("r"),value=cells[(string)c.Attribute("r")!],formula=c.Element(M+"f")?.Value??"",style=(string?)c.Attribute("s")??"0"}).OrderBy(c=>c.r).ToArray(),
            merges=xml.Descendants(M+"mergeCell").Select(x=>(string?)x.Attribute("ref")).OrderBy(x=>x).ToArray(),
            rows=xml.Descendants(M+"row").Select(x=>new{r=(string?)x.Attribute("r"),height=(string?)x.Attribute("ht")??"default",hidden=(string?)x.Attribute("hidden")??"0"}).ToArray(),
            cols=xml.Descendants(M+"col").Select(x=>new{min=(string?)x.Attribute("min"),max=(string?)x.Attribute("max"),width=(string?)x.Attribute("width"),hidden=(string?)x.Attribute("hidden")??"0"}).ToArray()
        };
        var canonical=JsonSerializer.SerializeToUtf8Bytes(normalized,Program.Json);
        var diagnostics=Path.Combine(Program.Root,"CSharp全流程验证","未开票快照");Directory.CreateDirectory(diagnostics);
        File.WriteAllBytes(Path.Combine(diagnostics,Path.GetFileName(path)+".json"),canonical);
        return Invoices.Hash(canonical);
    }
    public static List<Invoice> ExtractKnown(string workbook,List<Invoice> catalog,string output)
    {
        Directory.CreateDirectory(output);var p=Read(workbook);var found=new List<Invoice>();
        int index=0;
        var sheet=SheetPart(p,"已开票");var xml=Xml(p[sheet]);
        var rels=Xml(p[RelPart(sheet)]).Root!.Elements().ToDictionary(x=>x.Attribute("Id")!.Value,x=>x.Attribute("Target")!.Value);
        var ids=xml.Descendants(M+"oleObject").GroupBy(x=>(string?)x.Attribute("shapeId")??x.Attribute(R+"id")!.Value).Select(g=>g.First().Attribute(R+"id")!.Value);
        foreach(var id in ids)
        {
            var entry=Resolve(sheet,rels[id]);var file=Path.Combine(output,$"storage_{index++}.bin");File.WriteAllBytes(file,p[entry]);
            var bytes=WorkerOperations.ReadOlePdf(file);var hash=Invoices.Hash(bytes);
            var matches=catalog.Where(x=>x.Sha256==hash).ToArray();
            if(matches.Length!=1)throw new InvalidDataException("嵌入原件摘要与输入不匹配");
            found.Add(matches[0]);
        }
        return found;
    }
    public static void PatchPreviews(string file,List<(Invoice Invoice,float Width,float Height)> objects,string assets)
    {
        if(objects.Count==0)return;
        var p=Read(file);var sheet=TrySheetPart(p,"已开票");if(sheet==null)return;var xml=Xml(p[sheet]);
        var rels=Xml(p[RelPart(sheet)]).Root!.Elements().ToDictionary(x=>x.Attribute("Id")!.Value,x=>x.Attribute("Target")!.Value);
        var props=xml.Descendants(M+"oleObject").Elements(M+"objectPr").ToArray();
        if(props.Length!=objects.Count)throw new InvalidDataException("OLE 显示缓存数量与对象数不一致");
        for(int i=0;i<props.Length;i++)
        {
            var (invoice,width,height)=objects[i];var png=Path.Combine(assets,invoice.Sha256+".png");
            var emf=Path.Combine(assets,invoice.Sha256+$"_{width:F2}_{height:F2}.emf");
            Preview.Emf(png,emf,width,height);
            var image=Resolve(sheet,rels[props[i].Attribute(R+"id")!.Value]);
            if(!image.EndsWith(".emf"))throw new InvalidDataException("原生附件显示资源不是 EMF");
            p[image]=File.ReadAllBytes(emf);props[i].SetAttributeValue("autoPict","0");props[i].SetAttributeValue("defaultSize","0");
        }
        using(var ms=new MemoryStream()){xml.Save(ms);p[sheet]=ms.ToArray();}
        XNamespace x="urn:schemas-microsoft-com:office:excel";
        foreach(var key in rels.Values.Select(value=>Resolve(sheet,value)).Where(k=>k.EndsWith(".vml")).Distinct().ToArray())
        {
            var vml=Xml(p[key]);foreach(var client in vml.Descendants(x+"ClientData"))
            {var auto=client.Element(x+"AutoPict");if(auto==null){auto=new XElement(x+"AutoPict");client.Add(auto);}auto.Value="False";}
            using var ms=new MemoryStream();vml.Save(ms);p[key]=ms.ToArray();
        }
        var temp=file+".patching";
        using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))foreach(var entry in p)
        {using var stream=zip.CreateEntry(entry.Key,CompressionLevel.Optimal).Open();stream.Write(entry.Value);}
        MoveOverwriteWithRetry(temp,file);
    }
    /// <summary>
    /// 未开票截图预览后处理（镜像 PatchPreviews）：
    /// OLE 嵌入时 DisplayAsIcon=true 只生成默认图标显示缓存，这里把每个 OLE 对象 objectPr
    /// 关联的 .emf 显示缓存替换为原始截图的预览 EMF，使单元格内显示图片小预览而非附件图标。
    /// 原件仍保留在 xl/embeddings 供回读端按原件摘要匹配；对象按嵌入顺序与入参一一对应。
    /// 单张图片生成失败（截图损坏等）抛异常由上层兜底，避免静默产出空预览。
    /// </summary>
    public static void PatchNoInvoicePreviews(string file,List<(string Path,float Width,float Height)> objects)
    {
        if(objects.Count==0)return;
        var p=Read(file);var sheet=TrySheetPart(p,"未开票");if(sheet==null)return;var xml=Xml(p[sheet]);
        var rels=Xml(p[RelPart(sheet)]).Root!.Elements().ToDictionary(x=>x.Attribute("Id")!.Value,x=>x.Attribute("Target")!.Value);
        var props=xml.Descendants(M+"oleObject").Elements(M+"objectPr").ToArray();
        if(props.Length!=objects.Count)throw new InvalidDataException("未开票 OLE 显示缓存数量与图片数不一致");
        for(int i=0;i<props.Length;i++)
        {
            var (path,width,height)=objects[i];
            var emf=Path.Combine(Path.GetTempPath(),$"nopay_preview_{Guid.NewGuid():N}.emf");
            try
            {
                Preview.Emf(path,emf,width,height);
                var image=Resolve(sheet,rels[props[i].Attribute(R+"id")!.Value]);
                if(!image.EndsWith(".emf"))throw new InvalidDataException("未开票附件显示资源不是 EMF");
                p[image]=File.ReadAllBytes(emf);props[i].SetAttributeValue("autoPict","0");props[i].SetAttributeValue("defaultSize","0");
            }
            finally{if(File.Exists(emf))File.Delete(emf);}
        }
        using(var ms=new MemoryStream()){xml.Save(ms);p[sheet]=ms.ToArray();}
        XNamespace x="urn:schemas-microsoft-com:office:excel";
        foreach(var key in rels.Values.Select(value=>Resolve(sheet,value)).Where(k=>k.EndsWith(".vml")).Distinct().ToArray())
        {
            var vml=Xml(p[key]);foreach(var client in vml.Descendants(x+"ClientData"))
            {var auto=client.Element(x+"AutoPict");if(auto==null){auto=new XElement(x+"AutoPict");client.Add(auto);}auto.Value="False";}
            using var ms=new MemoryStream();vml.Save(ms);p[key]=ms.ToArray();
        }
        var temp=file+".patching";
        using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))foreach(var entry in p)
        {using var stream=zip.CreateEntry(entry.Key,CompressionLevel.Optimal).Open();stream.Write(entry.Value);}
        MoveOverwriteWithRetry(temp,file);
    }
    public static void RestoreTypography(string source,string target,bool preserveNotes=false)
    {
        var before=Read(source);var after=Read(target);
        var sourceSheet=TrySheetPart(before,"已开票");var targetSheet=TrySheetPart(after,"已开票");
        // 防御性：未开票导出模式无「已开票」页，直接跳过字体还原，不阻断导出。
        if(sourceSheet==null||targetSheet==null)return;
        var original=Xml(before[sourceSheet]);var saved=Xml(after[targetSheet]);
        var sourceValues=Cells(before,sourceSheet);var targetValues=Cells(after,targetSheet);
        int Total(Dictionary<string,string> values)=>int.Parse(values.Single(x=>x.Value=="总计"&&System.Text.RegularExpressions.Regex.IsMatch(x.Key,@"^A\d+$")).Key[1..]);
        int oldTotal=Total(sourceValues),newTotal=Total(targetValues);
        var originalCells=original.Descendants(M+"c").ToDictionary(c=>(string)c.Attribute("r")!);
        var oldStyles=Xml(before["xl/styles.xml"]);var newStyles=Xml(after["xl/styles.xml"]);
        var sourceFonts=oldStyles.Root!.Element(M+"fonts")!.Elements().ToArray();var sourceXfs=oldStyles.Root.Element(M+"cellXfs")!.Elements().ToArray();
        var fonts=newStyles.Root!.Element(M+"fonts")!;var xfs=newStyles.Root.Element(M+"cellXfs")!;
        var existingXfs=xfs.Elements().ToArray();var cache=new Dictionary<(int,int),int>();
        int Number(string column){int n=0;foreach(var c in column)n=n*26+c-'A'+1;return n;}
        var sourceHeaders=sourceValues.Where(x=>System.Text.RegularExpressions.Regex.IsMatch(x.Key,@"^[A-Z]+1$")&&x.Value.Length>0&&Number(x.Key[..^1])>=7).OrderBy(x=>Number(x.Key[..^1])).ToArray();
        var targetHeaders=targetValues.Where(x=>System.Text.RegularExpressions.Regex.IsMatch(x.Key,@"^[A-Z]+1$")&&x.Value.Length>0&&Number(x.Key[..^1])>=7).OrderBy(x=>Number(x.Key[..^1])).ToArray();
        foreach(var cell in saved.Descendants(M+"c"))
        {
            var address=(string)cell.Attribute("r")!;var match=System.Text.RegularExpressions.Regex.Match(address,@"^([A-Z]+)(\d+)$");int col=Number(match.Groups[1].Value),row=int.Parse(match.Groups[2].Value);
            if(preserveNotes&&targetHeaders.Any(h=>h.Value.Contains("备注")&&Number(h.Key[..^1])<=col))continue;
            int sourceRow=row>newTotal?row-newTotal+oldTotal:row==newTotal?oldTotal:row==1?1:Math.Min(row,oldTotal-1),sourceCol=col;
            if(col>=7)
            {
                var head=targetHeaders.LastOrDefault(h=>Number(h.Key[..^1])<=col);
                var index=Array.FindIndex(sourceHeaders,h=>h.Value==head.Value);
                if(index<0)continue;
                int start=Number(sourceHeaders[index].Key[..^1]),end=index+1<sourceHeaders.Length?Number(sourceHeaders[index+1].Key[..^1])-1:start;
                sourceCol=Math.Min(end,start+col-Number(head.Key[..^1]));
            }
            if(!originalCells.TryGetValue(Column(sourceCol)+sourceRow,out var originalCell))continue;
            int fontId=int.Parse(sourceXfs[int.Parse((string?)originalCell.Attribute("s")??"0")].Attribute("fontId")!.Value);
            int styleId=int.Parse((string?)cell.Attribute("s")??"0");
            if(!cache.TryGetValue((styleId,fontId),out var replacement))
            {
                var font=sourceFonts[fontId];var list=fonts.Elements().ToList();int mapped=list.FindIndex(f=>XNode.DeepEquals(f,font));if(mapped<0){mapped=list.Count;fonts.Add(new XElement(font));}
                var style=new XElement(existingXfs[styleId]);style.SetAttributeValue("fontId",mapped);style.SetAttributeValue("applyFont",1);
                replacement=xfs.Elements().Count();xfs.Add(style);cache[(styleId,fontId)]=replacement;
            }
            cell.SetAttributeValue("s",replacement);
        }
        fonts.SetAttributeValue("count",fonts.Elements().Count());xfs.SetAttributeValue("count",xfs.Elements().Count());
        void Put(string part,XDocument xml){using var ms=new MemoryStream();xml.Save(ms);after[part]=ms.ToArray();}
        Put("xl/styles.xml",newStyles);Put(targetSheet,saved);
        var temp=target+".typography";try{using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))foreach(var entry in after){using var stream=zip.CreateEntry(entry.Key).Open();stream.Write(entry.Value);}MoveOverwriteWithRetry(temp,target);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static string Column(int col){var result="";while(col>0){col--;result=(char)('A'+col%26)+result;col/=26;}return result;}
    public static string FormulaAt(Dictionary<string,XElement> cells,string key)
    {
        var formula=cells[key].Element(M+"f")!;if(formula.Value.Length>0)return formula.Value;
        var shared=formula.Attribute("si")?.Value;
        var origin=cells.Single(x=>x.Value.Element(M+"f") is XElement f&&f.Attribute("si")?.Value==shared&&f.Value.Length>0);
        (int Col,int Row) Address(string value)
        {var m=System.Text.RegularExpressions.Regex.Match(value,@"([A-Z]+)(\d+)");int col=0;foreach(var c in m.Groups[1].Value)col=col*26+c-'A'+1;return(col,int.Parse(m.Groups[2].Value));}
        var a=Address(origin.Key);var b=Address(key);
        return System.Text.RegularExpressions.Regex.Replace(origin.Value.Element(M+"f")!.Value,@"(\$?)([A-Z]{1,3})(\$?)(\d+)",m=>
        {var r=Address(m.Groups[2].Value+m.Groups[4].Value);return m.Groups[1].Value+Column(r.Col+(m.Groups[1].Value=="$"?0:b.Col-a.Col))+m.Groups[3].Value+(r.Row+(m.Groups[3].Value=="$"?0:b.Row-a.Row));});
    }

    public static void FreezeHeader(string target)
    {
        var package=Read(target);var part=TrySheetPart(package,"已开票");if(part==null)return;var xml=Xml(package[part]);
        var views=xml.Root!.Element(M+"sheetViews");
        if(views==null){views=new XElement(M+"sheetViews",new XElement(M+"sheetView",new XAttribute("workbookViewId",0)));var dimension=xml.Root.Element(M+"dimension");if(dimension!=null)dimension.AddAfterSelf(views);else xml.Root.AddFirst(views);}
        foreach(var view in views.Elements(M+"sheetView"))
        {
            view.Elements(M+"pane").Remove();view.Elements(M+"selection").Remove();
            view.AddFirst(new XElement(M+"pane",new XAttribute("ySplit",1),new XAttribute("topLeftCell","A2"),new XAttribute("activePane","bottomLeft"),new XAttribute("state","frozen")),
                new XElement(M+"selection",new XAttribute("pane","bottomLeft"),new XAttribute("activeCell","A2"),new XAttribute("sqref","A2")));
        }
        using(var stream=new MemoryStream()){xml.Save(stream);package[part]=stream.ToArray();}
        var temp=target+"."+Guid.NewGuid()+".views";
        try{using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))foreach(var entry in package){using var stream=zip.CreateEntry(entry.Key,CompressionLevel.Optimal).Open();stream.Write(entry.Value);}MoveOverwriteWithRetry(temp,target);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void PreserveUntouchedSheet(string source,string target,bool retainOtherSheet=true)
    {
        var original=Read(source);var saved=Read(target);var before=Xml(original["xl/styles.xml"]);var after=Xml(saved["xl/styles.xml"]);
        // Office normalizes untouched column widths and renumbers styles on SaveAs.
        // Keep original style/string tables as a prefix; rebase the changed sheet onto them.
        int[] Merge(string name,Func<XElement,XElement>? convert=null)
        {
            var baseList=before.Root!.Element(M+name);if(baseList==null){baseList=new XElement(M+name);before.Root.Add(baseList);}
            var map=new List<int>();
            foreach(var item in after.Root!.Element(M+name)?.Elements()??[])
            {
                var clone=convert==null?new XElement(item):convert(new XElement(item));
                var elements=baseList.Elements().ToList();int index=elements.FindIndex(x=>XNode.DeepEquals(x,clone));
                if(index<0){index=elements.Count;baseList.Add(clone);}map.Add(index);
            }
            baseList.SetAttributeValue("count",baseList.Elements().Count());return map.ToArray();
        }
        var font=Merge("fonts");var fill=Merge("fills");var border=Merge("borders");
        var formats=before.Root!.Element(M+"numFmts");if(formats==null){formats=new XElement(M+"numFmts",new XAttribute("count",0));before.Root.AddFirst(formats);}
        var numberMap=new Dictionary<int,int>();
        foreach(var format in after.Root!.Element(M+"numFmts")?.Elements()??[])
        {
            int oldId=int.Parse(format.Attribute("numFmtId")!.Value);var code=format.Attribute("formatCode")!.Value;
            var match=formats.Elements().FirstOrDefault(x=>(string?)x.Attribute("formatCode")==code);
            if(match==null){int id=Math.Max(164,formats.Elements().Select(x=>int.Parse(x.Attribute("numFmtId")!.Value)+1).DefaultIfEmpty(164).Max());match=new XElement(format);match.SetAttributeValue("numFmtId",id);formats.Add(match);}
            numberMap[oldId]=int.Parse(match.Attribute("numFmtId")!.Value);
        }
        formats.SetAttributeValue("count",formats.Elements().Count());
        XElement Rebase(XElement element)
        {
            foreach(var (attribute,map) in new[]{("fontId",font),("fillId",fill),("borderId",border)})
                if(element.Attribute(attribute)!=null)element.SetAttributeValue(attribute,map[int.Parse(element.Attribute(attribute)!.Value)]);
            if(element.Attribute("numFmtId")!=null&&numberMap.TryGetValue(int.Parse(element.Attribute("numFmtId")!.Value),out var id))element.SetAttributeValue("numFmtId",id);
            return element;
        }
        var bases=Merge("cellStyleXfs",Rebase);
        var styles=Merge("cellXfs",x=>{Rebase(x);if(x.Attribute("xfId")!=null)x.SetAttributeValue("xfId",bases[int.Parse(x.Attribute("xfId")!.Value)]);return x;});
        var sourceStrings=retainOtherSheet&&original.ContainsKey("xl/sharedStrings.xml")?Xml(original["xl/sharedStrings.xml"]):new XDocument(new XElement(M+"sst"));
        var targetStrings=saved.ContainsKey("xl/sharedStrings.xml")?Xml(saved["xl/sharedStrings.xml"]):new XDocument(new XElement(M+"sst"));
        var stringMap=new List<int>();
        foreach(var item in targetStrings.Root!.Elements())
        {var list=sourceStrings.Root!.Elements().ToList();int index=list.FindIndex(x=>XNode.DeepEquals(x,item));if(index<0){index=list.Count;sourceStrings.Root.Add(new XElement(item));}stringMap.Add(index);}
        sourceStrings.Root!.SetAttributeValue("uniqueCount",sourceStrings.Root.Elements().Count());sourceStrings.Root.SetAttributeValue("count",sourceStrings.Root.Elements().Count());
        void Put(string name,XDocument xml){using var ms=new MemoryStream();xml.Save(ms);saved[name]=ms.ToArray();}
        Put("xl/styles.xml",before);Put("xl/sharedStrings.xml",sourceStrings);
        // styles.xml 已用源模板作前缀重建，COM 写入页的样式索引整体偏移，需逐页重映射：单元格 s、列 style、共享字符串 t=s。
        void RemapStyleRefs(string sheetName)
        {
            var part=TrySheetPart(saved,sheetName);
            if(part==null)return; // 防御性：目标无此页时跳过，不阻断导出
            var xml=Xml(saved[part]);
            foreach(var element in xml.Descendants())
            {
                if(element.Attribute("s")!=null)element.SetAttributeValue("s",styles[int.Parse(element.Attribute("s")!.Value)]);
                if(element.Name==M+"col"&&element.Attribute("style")!=null)element.SetAttributeValue("style",styles[int.Parse(element.Attribute("style")!.Value)]);
                if(element.Name==M+"c"&&(string?)element.Attribute("t")=="s")element.Element(M+"v")!.Value=stringMap[int.Parse(element.Element(M+"v")!.Value)].ToString();
            }
            Put(part,xml);
        }
        RemapStyleRefs("已开票");
        // 未开票页由 COM 写入数据（日期/金额/图片/备注），同样需要重映射，否则日期格式、填充色等会因索引错位错乱。
        // retainOtherSheet=true 时该页已被下方模板原件覆盖（saved[targetPart]=original[sourcePart]），其索引天然对齐重建后的 styles.xml，故仅在未覆盖时处理。
        if(!retainOtherSheet) RemapStyleRefs("未开票");
        if(retainOtherSheet)
        {
        var sourcePart=SheetPart(original,"未开票");var targetPart=SheetPart(saved,"未开票");saved[targetPart]=original[sourcePart];
        // 为未开票页克隆独立资源关系图；使用不冲突的新路径，避免覆盖已开票页的图片或对象。
        var types=Xml(saved["[Content_Types].xml"]);var originalTypes=Xml(original["[Content_Types].xml"]);
        var copied=new Dictionary<string,string>();var prefix="xl/retained/"+Guid.NewGuid().ToString("N")+"/";
        void CloneRelations(string from,string to)
        {
            var sourceRel=RelPart(from);var targetRel=RelPart(to);
            if(!original.TryGetValue(sourceRel,out var relBytes)){saved.Remove(targetRel);return;}
            var relations=Xml(relBytes);
            foreach(var rel in relations.Root!.Elements())
            {
                if((string?)rel.Attribute("TargetMode")=="External")continue;
                var resolved=Resolve(from,rel.Attribute("Target")!.Value);
                if(!original.ContainsKey(resolved))throw new InvalidDataException("未开票页依赖资源缺失："+resolved);
                if(!copied.TryGetValue(resolved,out var dest))
                {
                    dest=prefix+copied.Count+"_"+Path.GetFileName(resolved);copied.Add(resolved,dest);saved[dest]=original[resolved];
                    var definition=originalTypes.Root!.Elements().FirstOrDefault(x=>(string?)x.Attribute("PartName")=="/"+resolved);
                    if(definition!=null){var clone=new XElement(definition);clone.SetAttributeValue("PartName","/"+dest);types.Root!.Add(clone);}
                    CloneRelations(resolved,dest);
                }
                rel.SetAttributeValue("Target","/"+dest);
            }
            Put(targetRel,relations);
        }
        foreach(var definition in originalTypes.Root!.Elements().Where(x=>x.Name.LocalName=="Default"))
            if(!types.Root!.Elements().Any(x=>x.Name.LocalName=="Default"&&(string?)x.Attribute("Extension")== (string?)definition.Attribute("Extension")))types.Root.Add(new XElement(definition));
        CloneRelations(sourcePart,targetPart);Put("[Content_Types].xml",types);
        }
        var temp=target+".preserving";if(File.Exists(temp))File.Delete(temp);
        using(var zip=ZipFile.Open(temp,ZipArchiveMode.Create))foreach(var item in saved){using var s=zip.CreateEntry(item.Key,CompressionLevel.Optimal).Open();s.Write(item.Value);}
        MoveOverwriteWithRetry(temp,target);
    }
}
