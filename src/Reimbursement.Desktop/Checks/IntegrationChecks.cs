using System.IO;
using System.Text;
using System.Text.Json;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class IntegrationChecks
{
    public static async Task<string> RunAsync(string catalogPath)
    {
        var catalog=JsonSerializer.Deserialize<List<Invoice>>(File.ReadAllText(catalogPath))!;
        var group=catalog.GroupBy(i=>(i.Buyer,Month:i.Date[..7])).OrderByDescending(g=>g.Count()).First();
        var originals=group.Take(2).ToArray();var vm=new MainViewModel();
        vm.Settings.Companies.Clear();vm.Settings.Companies.Add(new(originals[0].Buyer,originals[0].TaxNumber.Length>0?originals[0].TaxNumber:"000000000000000000"));vm.ReloadCompanies();
        vm.Year=int.Parse(group.Key.Month[..4]);vm.Month=int.Parse(group.Key.Month[5..]);
        var output=new StringBuilder();void Assert(bool value,string text){if(!value)throw new InvalidOperationException(text);output.AppendLine("PASS "+text);}
        await vm.ImportAsync(originals.Select(i=>i.Path).ToArray());
        Assert(vm.Invoices.Count==originals.Length&&!vm.IsBusy,"真实工作进程导入结束");
        Assert(vm.SelectedCount==originals.Length&&vm.TotalAmount==originals.Sum(i=>i.Amount),"正常票默认勾选及真实金额");
        Assert(!vm.CanChangeCompany&&!vm.CanChangeMonth,"真实导入锁定公司和月份");
        await vm.ImportAsync([originals[0].Path]);
        Assert(vm.Invoices.Last().Status=="重复发票"&&!vm.Invoices.Last().IsIncluded,"连续导入重复票禁选");
        var sum=vm.TotalAmount;vm.Category="住宿费";Assert(vm.TotalAmount==sum,"真实列表筛选不改变金额");vm.Category="全部";
        vm.SelectedInvoice=vm.Invoices[0];vm.RemoveSelected();
        Assert(vm.Invoices.Last().Status=="重复发票"&&!vm.Invoices.Last().IsIncluded,"首张移除后副本不转正");
        await vm.ShutdownAsync();return output.ToString();
    }
}
