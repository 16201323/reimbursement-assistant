using System.IO;
using System.Text;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;
internal static class DeduplicationChecks
{
    public static async Task RunAsync(string pdf,string output)
    {
        Directory.CreateDirectory(output);var log=new StringBuilder();
        void Assert(bool value,string label){log.AppendLine((value?"PASS ":"FAIL ")+label);File.WriteAllText(Path.Combine(output,"dedup-checks.txt"),log.ToString());if(!value)throw new InvalidOperationException(label);}
        var vm=new MainViewModel();
        try
        {
            vm.Year=2026;vm.Month=12;
            Assert(vm.Companies.Count==1&&!vm.Companies.Contains("中国直升机设计研究所"),"公司配置仅保留诚纬");
            await vm.ImportAsync([pdf]);var first=vm.SelectedInvoice!;
            Assert(first.Status=="识别失败","用户餐票首次仍识别失败");
            Assert(first.PartialData is { Amount: 85m, Number: { Length: 20 }, IssueDate: "2026-12-01", TaxNumber: null }
                && first.Data == null && !first.IsIncluded && vm.TotalAmount == 0m,
                "识别失败仍保留票号、日期和85元待核对金额，缺失税号留空且不计入报销");
            vm.ActivePurpose=InvoicePurposes.Substitute;await vm.ImportAsync([pdf]);var copy=vm.Invoices.Last();vm.SelectedInvoice=copy;
            Assert(copy.Status=="重复发票"&&!copy.IsIncluded,"识别失败PDF也跨页签立即判重复");
            vm.RetryCommand.Execute(copy);
            for(int i=0;i<1000 && vm.IsBusy;i++)await Task.Delay(10);
            copy=vm.Invoices.Single(r=>r.RowId==copy.RowId);vm.SelectedInvoice=copy;
            Assert(copy.Status=="重复发票","重复失败票重新识别也不能绕过查重");
            Assert(!vm.CanCorrect,"重复副本不可通过纠正取得资格");
            vm.LocateFirstCommand.Execute(null);Assert(vm.SelectedInvoice==first&&vm.ActivePurpose==InvoicePurposes.Monthly,"重复副本定位首次导入的失败记录");
            await vm.BeginCorrectionAsync();var f=vm.CorrectionForm!;f.Category="其他费用";f.TaxNumber="91340102MAKN8GLW7H";f.Reason="回归：补录原票税号与小类";
            await vm.SaveCorrectionAsync();Assert(vm.SelectedInvoice?.Status=="可报销"&&vm.MonthlyAmount==85&&vm.SubstituteAmount==0,"纠正首张后仅月度85元可报销");
            vm.ActivePurpose=InvoicePurposes.Substitute;await vm.ImportAsync([pdf]);
            Assert(vm.Invoices.Skip(1).All(r=>r.Status=="重复发票")&&vm.TotalAmount==85,"再导入不受纠正顺序影响且只计85一次");
            string alias=Path.Combine(output,"renamed.pdf");File.Copy(pdf,alias,true);await vm.ImportAsync([alias]);
            Assert(vm.Invoices.Last().Status=="重复发票","相同PDF改名仍全局查重");
            string variant=Path.Combine(output,"same-number.pdf");File.Copy(pdf,variant,true);await File.AppendAllTextAsync(variant,"\n");await vm.ImportAsync([variant]);vm.SelectedInvoice=vm.Invoices.Last();
            Assert(vm.SelectedInvoice.Status=="识别失败"&&vm.CanCorrect,"不同字节的同票文件先保留识别异常");
            await vm.BeginCorrectionAsync();f=vm.CorrectionForm!;f.Category="其他费用";f.TaxNumber="91340102MAKN8GLW7H";f.Reason="回归：同票号不同文件";await vm.SaveCorrectionAsync();
            Assert(vm.Invoices.Last().Status=="重复发票"&&vm.TotalAmount==85,"不同PDF纠正后由票号层查重");
            vm.RemoveInvoice(vm.Invoices[0]);Assert(vm.TotalAmount==0&&vm.Invoices.All(r=>r.Status=="重复发票"),"移除首张后重复项不自动转正");
            Assert(!vm.CanExport,"全部为重复票时不能导出");

            if (Environment.GetEnvironmentVariable("RAIL_REFUND_TEST_ZIP") is { Length: > 0 } refundZip)
            {
                vm.ActivePurpose = InvoicePurposes.Monthly;
                await vm.ImportAsync([refundZip]);
                var refund = vm.Invoices.Last();
                Assert(refund.Data is { Number: "26369234047000012421", Amount: 2m, Date: "2026-04-20", IssueDate: "2026-04-30",
                    DateSource: "原开车日期", Category: "交通票据" }, "真实ZIP直接导入，铁路退票费2元按原开车日期归属");
                Assert(refund.Status == "抬头不符" && refund.Explanation.Contains("购买方信息非当前公司")
                    && refund.Explanation.Contains("名称不一致") && refund.Explanation.Contains("税号不一致")
                    && !refund.IsIncluded && vm.TotalAmount == 0m, "非诚纬退票费保留识别结果，列出名称和税号差异且不计入报销");
            }
            if (Environment.GetEnvironmentVariable("LEGACY_AIR_TEST_DIR") is { Length: > 0 } airfareDirectory)
            {
                string[] filenames = ["订单14245376198电子报销凭证.pdf", "订单14250808582电子报销凭证.pdf"];
                vm.ActivePurpose = InvoicePurposes.Monthly;
                await vm.ImportAsync(filenames.Select(name => Path.Combine(airfareDirectory, name)).ToArray());
                var airfare = vm.Invoices.TakeLast(2).OrderBy(row => row.Amount).ToArray();
                Assert(airfare[0].Data is { Date: "2020-12-29", IssueDate: "2021-01-26", Amount: 450m, Category: "交通票据" }
                    && airfare[1].Data is { Date: "2020-12-30", IssueDate: "2021-01-26", Amount: 760m, Category: "交通票据" },
                    "两张旧版航空凭证按备注乘机日期及票面价税合计识别");
                Assert(airfare.All(row => row.Status == "抬头不符" && !row.IsIncluded) && vm.TotalAmount == 0m,
                    "两张旧版航空凭证购方非诚纬，纳入资格仍受购方校验约束");
            }
        }
        finally {await vm.ShutdownAsync();}
    }
}
