using System.IO;
using System.Text;
using System.Text.Json;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;
internal static class ExportNotificationChecks
{
    public static async Task RunAsync(string cases,string badFile,string output)
    {
        Directory.CreateDirectory(output);var log=new StringBuilder();
        void Assert(bool value,string label){log.AppendLine((value?"PASS ":"FAIL ")+label);File.WriteAllText(Path.Combine(output,"notification-checks.txt"),log.ToString());if(!value)throw new InvalidOperationException(label);}
        var invoice=JsonSerializer.Deserialize<List<Invoice>>(File.ReadAllText(cases))!.First(i=>i.Amount>0);
        var vm=new MainViewModel();int issues=0,completed=0,failed=0;vm.IssuesChanged+=()=>issues++;vm.ExportCompleted+=(_,_)=>completed++;vm.ExportFailed+=_=>failed++;
        try
        {
            vm.Year=int.Parse(invoice.Date[..4]);vm.Month=int.Parse(invoice.Date.Substring(5,2));
            await vm.ImportAsync([invoice.Path,badFile]);
            Assert(issues>0&&vm.Issues.Count>0,"导入有问题票时仍发出异常提示");
            Assert(vm.SelectedCount==1&&vm.Invoices.Last().Status=="识别失败"&&!vm.Invoices.Last().IsIncluded,"问题票禁选且正常票可导出");
            int before=issues,kept=vm.Issues.Count;string target=Path.Combine(output,"successful.xlsx");
            await vm.ExportAsync(target);
            Assert(completed==1&&File.Exists(target)&&vm.LastExportPath==target,"含禁选问题票的任务仍可成功导出正常票");
            Assert(issues==before,"导出成功不再次触发旧异常弹窗");
            Assert(vm.Issues.Count==kept,"旧异常保留在异常详情供主动查看");
            vm.Settings.Office="unsupported";await vm.ExportAsync(Path.Combine(output,"failed.xlsx"));
            Assert(completed==1&&failed==1&&issues==before&&vm.Issues.Count>kept,"真正导出失败单独提示，不通知旧异常列表");
        }
        finally{await vm.ShutdownAsync();}
    }
}
