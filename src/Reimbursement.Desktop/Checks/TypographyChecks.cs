using System.IO.Compression;
using System.Xml.Linq;

namespace Reimbursement.Desktop.Checks;

internal static class TypographyChecks
{
    internal static string Run()
    {
        var dir=Path.Combine(AppContext.BaseDirectory,"typography-check");Directory.CreateDirectory(dir);
        var source=Path.Combine(dir,"source.xlsx");var target=Path.Combine(dir,"target.xlsx");
        using(var input=typeof(TypographyChecks).Assembly.GetManifestResourceStream("DefaultTemplate.xlsx")!)using(var output=File.Create(source))input.CopyTo(output);
        var data=WorkbookPackage.Read(source);var ns=WorkbookPackage.M;
        var styles=WorkbookPackage.Xml(data["xl/styles.xml"]);
        foreach(var f in styles.Root!.Element(ns+"fonts")!.Elements()){f.Element(ns+"name")!.SetAttributeValue("val","Arial");f.Element(ns+"sz")!.SetAttributeValue("val","20");}
        using(var ms=new MemoryStream()){styles.Save(ms);data["xl/styles.xml"]=ms.ToArray();}
        using(var zip=ZipFile.Open(target,ZipArchiveMode.Create))foreach(var item in data){using var stream=zip.CreateEntry(item.Key).Open();stream.Write(item.Value);}
        try
        {
            var restore=typeof(WorkbookPackage).GetMethod("RestoreTypography")??throw new InvalidOperationException("缺少按模板恢复字体的处理");
            restore.Invoke(null,[source,target,false]);
            var original=WorkbookPackage.Read(source);var saved=WorkbookPackage.Read(target);
            Dictionary<string,string> Fonts(Dictionary<string,byte[]> p)
            {
                var st=WorkbookPackage.Xml(p["xl/styles.xml"]);var fonts=st.Root!.Element(ns+"fonts")!.Elements().ToArray();var xfs=st.Root.Element(ns+"cellXfs")!.Elements().ToArray();
                return WorkbookPackage.Xml(p[WorkbookPackage.SheetPart(p,"已开票")]).Descendants(ns+"c").ToDictionary(c=>(string)c.Attribute("r")!,c=>fonts[int.Parse(xfs[int.Parse((string?)c.Attribute("s")??"0")].Attribute("fontId")!.Value)].ToString(SaveOptions.DisableFormatting));
            }
            var a=Fonts(original);var b=Fonts(saved);
            if(a.Any(k=>b[k.Key]!=k.Value))throw new InvalidOperationException("模板字体未逐格恢复");
            var untouched=WorkbookPackage.SheetPart(original,"未开票");if(!original[untouched].SequenceEqual(saved[untouched]))throw new InvalidOperationException("未开票页被修改");
            return "PASS 人工篡改字体及字号后逐格恢复模板字体，未开票页原始字节保持一致\n";
        }
        finally{File.Delete(source);File.Delete(target);Directory.Delete(dir);}
    }
}
