using System.Diagnostics;
using System.Text.Json;

internal static class LongAmountChecks
{
    public static int Run(string original,string output)
    {
        Directory.CreateDirectory(output);var results=new List<object>();int failures=0;
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});Console.WriteLine("PASS "+name);}catch(Exception ex){failures++;results.Add(new{name,passed=false,error=ex.Message});Console.WriteLine("FAIL "+name+": "+ex.Message);}}
        Invoice Parse(string path)=>Invoices.Parse(new(path,Path.GetFileName(path),Invoices.Hash(File.ReadAllBytes(path))));
        void Expect(bool value,string message){if(!value)throw new Exception(message);}
        var script=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../make_long_amount_fixture.py"));
        var start=new ProcessStartInfo("python"){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add(script);start.ArgumentList.Add(output);
        using(var p=Process.Start(start)!){p.WaitForExit();if(p.ExitCode!=0)throw new Exception("长金额夹具生成失败");}
        Check("真实天津大学专票1185000元",()=>{var i=Parse(original);Expect(i.Amount==1185000m&&i.Number=="26122000000676181866"&&i.Buyer=="中国直升机设计研究所"&&i.Date=="2026-05-27","真实字段错误");Expect(i.Recognition!.Items.Sum(x=>x.Amount)==1150485.44m&&i.Recognition.Items.Sum(x=>x.TaxAmount??0)==34514.56m,"真实明细勾稽错误");});
        foreach(var (name,gross) in new[]{("million",1185000m),("long-body",1234567890123.45m),("long-tax",2234567890123.45m),("commas",1185000m),("small",103m)})
            Check(name,()=>
            {
                var path=Path.Combine(output,name+".pdf");
                try{Expect(Parse(path).Amount==gross,"金额被截断或误取单价");}
                catch
                {
                    var page=RecognitionDocument.Read(path).Pages[0];
                    var parsed=typeof(RecognitionInvoices).GetMethod("ParseGeneralPage",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,[page,null,true]);
                    File.WriteAllText(Path.Combine(output,name+"-diagnostic.json"),JsonSerializer.Serialize(parsed));throw;
                }
            });
        foreach(var name in new[]{"bad-gross","bad-item","bad-tax","extra-total","bad-precision","missing-total","overlap-unit-price"})
            Check(name,()=>{try{Parse(Path.Combine(output,name+".pdf"));}catch(InvalidDataException){return;}throw new Exception("错误放行异常金额或合计结构");});
        File.WriteAllText(Path.Combine(output,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));return failures==0?0:1;
    }
}
