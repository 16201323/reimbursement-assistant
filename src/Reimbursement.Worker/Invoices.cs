using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

internal record InputPdf(string Path, string Origin, string Sha256);
internal record ImportError(string Origin,string Error);
internal static class Invoices
{
    public static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    public static (List<InputPdf>,List<ImportError>) Discover(string source,string output)
    {
        Directory.CreateDirectory(output); var found=new List<InputPdf>();var errors=new List<ImportError>();
        // The queue avoids recursion-stack overflow. Internal paths are never used as extraction paths.
        var queue=new Queue<(string Origin,byte[] Bytes)>();
        foreach(var file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal))
        {
            try{queue.Enqueue((Path.GetRelativePath(source,file),File.ReadAllBytes(file)));}
            catch(Exception ex){errors.Add(new(file,ex.Message));}
        }
        while(queue.TryDequeue(out var entry))
        {
            try
            {
                var ext=Path.GetExtension(entry.Origin).ToLowerInvariant();
                if(ext==".zip")
                {
                    using var zip=new ZipArchive(new MemoryStream(entry.Bytes),ZipArchiveMode.Read);
                    foreach(var item in zip.Entries.Where(x=>x.Name.Length>0).OrderBy(x=>x.FullName,StringComparer.Ordinal))
                    {
                        using var stream=item.Open();using var memory=new MemoryStream();stream.CopyTo(memory);
                        queue.Enqueue((entry.Origin+" → "+item.FullName,memory.ToArray()));
                    }
                }
                else if(ext==".pdf")
                {
                    var path=Path.Combine(output,$"invoice_{found.Count+1:0000}.pdf");File.WriteAllBytes(path,entry.Bytes);
                    found.Add(new(path,entry.Origin,Hash(entry.Bytes)));
                }
                // OFD is outside the agreed PDF scope; record discovery separately in report.
            }
            catch(Exception ex){errors.Add(new(entry.Origin,ex.GetType().Name+": "+ex.Message));}
        }
        return(found,errors);
    }
    public static List<string> LayoutRows(UglyToad.PdfPig.Content.Page page)
    {
        var rows=new List<List<UglyToad.PdfPig.Content.Letter>>();
        foreach(var letter in page.Letters.OrderByDescending(x=>x.StartBaseLine.Y))
        {
            var row=rows.LastOrDefault(x=>Math.Abs(x[0].StartBaseLine.Y-letter.StartBaseLine.Y)<=2.2);
            if(row==null)rows.Add([letter]);else row.Add(letter);
        }
        return rows.Select(row=>string.Concat(row.OrderBy(x=>x.StartBaseLine.X).Select(x=>x.Value))).ToList();
    }
    static string Clean(string text)=>Regex.Replace(text,@"[ \t\u3000]+","");
    static string Iso(Match m)=>$"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value):00}-{int.Parse(m.Groups[3].Value):00}";
    public static Invoice Parse(InputPdf input)
    {
        using var pdf=PdfDocument.Open(input.Path);
        var raw=string.Join("\n",pdf.GetPages().Select(p=>ContentOrderTextExtractor.GetText(p)));
        var layout=string.Join("\n",pdf.GetPages().SelectMany(LayoutRows));
        var text=Clean(layout); var rawClean=Clean(raw);
        // Do not collapse line breaks: adjacent numeric fields must not merge.
        var numbers=Regex.Matches(rawClean,@"(?<!\d)\d{20}(?!\d)").Select(m=>m.Value).Distinct().ToArray();
        if(numbers.Length>1)throw new InvalidDataException("含多张发票：识别到不同发票号，禁止勾选");
        string code = "";
        if (numbers.Length == 0)
        {
            var oldNumbers = Regex.Matches(rawClean, @"发票号码[:：]?\s*(\d{8,12})(?!\d)").Select(m => m.Groups[1].Value).Distinct().ToArray();
            var codes = Regex.Matches(rawClean, @"发票代码[:：]?\s*(\d{10,12})(?!\d)").Select(m => m.Groups[1].Value).Distinct().ToArray();
            if (oldNumbers.Length != 1 || codes.Length != 1) throw new InvalidDataException("发票号码或代码无法可靠识别");
            numbers = oldNumbers; code = codes[0];
        }
        if (Regex.IsMatch(rawClean, "红字发票|作废|USD|HKD|美元|港币|欧元", RegexOptions.IgnoreCase)) throw new InvalidDataException("红字、作废或非人民币票据不可纳入");
        var english=text.Contains("TECHNICAL TEST INVOICE")||text.Contains("TECHNICALTESTINVOICE");
        var issueMatch=Regex.Match(text,@"开票日期[:：]?(\d{4})年(\d{1,2})月(\d{1,2})日");
        if(!issueMatch.Success)issueMatch=Regex.Match(rawClean,@"开票日期[:：]?\s*(\d{4})年(\d{1,2})月(\d{1,2})日");
        string issue=issueMatch.Success?Iso(issueMatch):"";
        if(english)issue=Regex.Match(raw,@"IssueDate:\s*(\d{4}-\d{2}-\d{2})").Groups[1].Value;
        if(issue.Length==0)throw new InvalidDataException("开票日期缺失");
        // Stamp glyphs overlap the visual title, so spatial rows alone can interleave it.
        var railway=rawClean.Contains("铁路电子客票")||text.Contains("电子客票号");
        var category=text.Contains("住宿服务")?"住宿费":
            Regex.IsMatch(text,"加油|停车|过路|通行费|汽油|柴油")?"车辆费":
            railway||text.Contains("交通运输服务")?"交通票据":"其他费用";
        string actual="",dateSource="开票日期回退";
        if(railway)
        {
            // In railway layouts the issue date is labeled, while the journey date is not.
            var withoutIssue=Regex.Replace(text,@"开票日期[:：]?\d{4}年\d{1,2}月\d{1,2}日","");
            var dates=Regex.Matches(withoutIssue,@"(\d{4})年(\d{1,2})月(\d{1,2})日").Select(Iso).Distinct().ToArray();
            if(dates.Length==1){actual=dates[0];dateSource="乘车日期";}
        }
        else
        {
            var dates=Regex.Matches(raw,@"(?<!\d)\d{4}-\d{2}-\d{2}(?!\d)").Select(m=>m.Value).Distinct().ToArray();
            if(rawClean.Contains("出行日期")&&dates.Length==1){actual=dates[0];dateSource="实际出行日期";}
            var stay=Regex.Match(text,@"(?:入住日期|入住时间|消费日期)[:：]?(\d{4})[-年](\d{1,2})[-月](\d{1,2})日?");
            if(stay.Success){actual=Iso(stay);dateSource=category=="住宿费"?"入住日期":"消费日期";}
        }
        string amountText="";
        if(railway)
        {
            var amounts=Regex.Matches(text,@"[¥￥]\s*(\d+(?:,\d{3})*\.\d{2})");
            if(amounts.Count==1)amountText=amounts[0].Groups[1].Value;
        }
        else
        {
            // Prefer the spatially reconstructed small-total label; never use last currency amount.
            var amount=Regex.Match(text,@"小写[)）][:：]?[¥￥]?(\d+(?:,\d{3})*\.\d{2})");
            if(amount.Success)amountText=amount.Groups[1].Value;
        }
        string buyer="";
        if(railway)buyer=Regex.Match(text,@"购买方名称[:：](.+?)统一社会信用代码").Groups[1].Value;
        else
        {
            var page=pdf.GetPage(1);
            // Reconstruct only the left half of a normal invoice to avoid merging seller and buyer.
            var leftRows=LayoutRowsFromLetters(page.Letters.Where(x=>x.StartBaseLine.X<page.Width*.5));
            var left=Clean(string.Join("\n",leftRows));
            var match=Regex.Match(left,@"名称[:：]([^\r\n]+)");
            if(match.Success)buyer=match.Groups[1].Value.Trim();
        }
        if(english)
        {
            category=Regex.Match(raw,@"Category:\s*([^\r\n]+)").Groups[1].Value.Trim();
            category=category switch{"Hotel"=>"住宿费","Vehicle"=>"车辆费","Transport"=>"交通票据",_=>"其他费用"};
            actual=Regex.Match(raw,@"ConsumeDate:\s*(\d{4}-\d{2}-\d{2})").Groups[1].Value;
            amountText=Regex.Match(raw,@"Total:\s*(\d+\.\d{2})").Groups[1].Value;
            buyer=Regex.Match(raw,@"Buyer:\s*([^\r\n]+)").Groups[1].Value.Trim();dateSource="合成票消费日期";
        }
        if(!decimal.TryParse(amountText.Replace(",",""),NumberStyles.Number,CultureInfo.InvariantCulture,out var total)||total<=0)
            throw new InvalidDataException("价税合计无法可靠定位或非正金额");
        if(string.IsNullOrWhiteSpace(buyer))throw new InvalidDataException("购买方名称缺失");
        DateTime.ParseExact(actual.Length>0?actual:issue,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        var buyerText = railway ? text : Clean(string.Join("\n", LayoutRowsFromLetters(pdf.GetPage(1).Letters.Where(x => x.StartBaseLine.X < pdf.GetPage(1).Width * .5))));
        var tax = Regex.Match(buyerText, @"(?:统一社会信用代码|纳税人识别号)[:：]?\s*([A-Z0-9]{15,20})(?![A-Z0-9])").Groups[1].Value;
        return new(input.Path,input.Origin,input.Sha256,numbers[0],issue,actual.Length>0?actual:issue,dateSource,category,total,buyer,pdf.NumberOfPages,"",tax,code);
    }
    static List<string> LayoutRowsFromLetters(IEnumerable<UglyToad.PdfPig.Content.Letter> letters)
    {
        var groups=new List<List<UglyToad.PdfPig.Content.Letter>>();
        foreach(var letter in letters.OrderByDescending(x=>x.StartBaseLine.Y))
        {var row=groups.LastOrDefault(x=>Math.Abs(x[0].StartBaseLine.Y-letter.StartBaseLine.Y)<=2.2);if(row==null)groups.Add([letter]);else row.Add(letter);}
        return groups.Select(row=>string.Concat(row.OrderBy(x=>x.StartBaseLine.X).Select(x=>x.Value))).ToList();
    }
}
