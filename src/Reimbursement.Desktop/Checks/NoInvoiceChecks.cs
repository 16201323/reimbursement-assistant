using System.Reflection;
using System.Text;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.Models;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 无票报销（付款截图）自检：重点覆盖乱序/空态防御——模仿不按顺序点任何按钮的用户，
/// 断言程序不崩溃且状态收敛正确。纯进程内 VM 状态检查，不依赖 Worker/Excel/真实图片。
/// </summary>
internal static class NoInvoiceChecks
{
    public static (int Failures, string Text) Run(Func<MainViewModel> create)
    {
        var output = new StringBuilder();
        var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        // 构造一条无票行（StoredPath 留空：预览会走 File.Exists 失败分支显示提示，不会崩溃）
        static NoInvoiceRow Row(decimal amount, bool confirmed = false, string category = "交通票据", int day = 1)
            => new() { Sha256 = Guid.NewGuid().ToString("N"), StoredPath = "", Origin = "test.png", Date = new DateTime(2026, 1, day), Category = category, Amount = amount, Confirmed = confirmed };

        Check("无票空态：页签可见但列表为空且不可导出", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.IsNoInvoice && vm.ShowNoInvoiceList && !vm.ShowInvoiceList, "页签可见性错误");
            Expect(vm.IsNoInvoiceEmpty && vm.NoInvoiceTotalCount == 0 && vm.ConfirmedNoInvoiceCount == 0, "空态统计错误");
            Expect(!vm.HasNoInvoiceSelected && !vm.CanExport, "空态不应有选中或允许导出");
            Expect(vm.ImportButtonText == "导入截图" && vm.ListTitle == "无票报销", "页签字样错误");
            Expect(!vm.ShowCategoryFilter, "无票页签不应显示发票类别筛选");
        });

        Check("未确认无票不计入合计、不进入导出集合、不可导出", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(100)); vm.NoInvoicePayments.Add(Row(50));
            Expect(vm.ConfirmedNoInvoiceAmount == 0 && vm.ConfirmedNoInvoiceCount == 0, "未确认被计入合计");
            Expect(vm.BuildNoInvoicePayments().Count == 0, "未确认进入导出集合");
            Expect(!vm.CanExport, "纯未确认无票允许导出");
            Expect(vm.NoInvoiceAmount == 0, "未确认污染无票合计");
        });

        Check("确认/取消切换驱动合计与导出可用性", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var r = Row(88.50m); vm.NoInvoicePayments.Add(r);
            Expect(vm.NoInvoiceAmount == 0, "初始未确认应不计入");
            vm.ConfirmNoInvoiceCommand.Execute(r);
            Expect(vm.ConfirmedNoInvoiceCount == 1 && BusinessRules.MoneyEquals(vm.NoInvoiceAmount, 88.50m), "确认后合计未更新");
            Expect(vm.CanExport, "已确认无票应可导出");
            vm.ConfirmNoInvoiceCommand.Execute(r);
            Expect(vm.ConfirmedNoInvoiceCount == 0 && vm.NoInvoiceAmount == 0, "取消确认后合计未归零");
            Expect(!vm.CanExport, "取消确认后不应可导出");
        });

        Check("金额拒绝负数并归零，改回正数即时生效", () =>
        {
            var vm = create(); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var r = Row(30, true); vm.NoInvoicePayments.Add(r);
            r.Amount = -50;
            Expect(r.Amount == 0 && vm.NoInvoiceAmount == 0, "负数金额未被拦截为 0");
            r.Amount = 20;
            Expect(BusinessRules.MoneyEquals(vm.NoInvoiceAmount, 20m), "改回正数未生效");
        });

        Check("删除行不误删他行，删空自动收敛选中/预览/导出", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var a = Row(10, true); var b = Row(20, true);
            vm.NoInvoicePayments.Add(a); vm.NoInvoicePayments.Add(b);
            vm.SelectedNoInvoice = a; vm.RemoveNoInvoiceCommand.Execute(a);
            Expect(!vm.NoInvoicePayments.Contains(a) && vm.NoInvoiceTotalCount == 1, "删除未移除指定行");
            Expect(vm.NoInvoicePayments.Contains(b), "误删其他行");
            Expect(BusinessRules.MoneyEquals(vm.NoInvoiceAmount, 20m), "删除后合计未重算");
            vm.RemoveNoInvoiceCommand.Execute(b);
            Expect(vm.NoInvoiceTotalCount == 0 && vm.SelectedNoInvoice == null && vm.IsNoInvoiceEmpty, "删空未收敛");
            Expect(!vm.CanExport, "删空后仍可导出");
        });

        Check("全部确认/全部取消作用于无票集合", () =>
        {
            var vm = create(); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(1)); vm.NoInvoicePayments.Add(Row(2)); vm.NoInvoicePayments.Add(Row(3, false));
            vm.SelectAllNoInvoiceCommand.Execute(null);
            Expect(vm.ConfirmedNoInvoiceCount == 3, "全部确认未全选");
            vm.ClearNoInvoiceCommand.Execute(null);
            Expect(vm.ConfirmedNoInvoiceCount == 0, "全部取消未清空");
        });

        Check("空态下所有无票命令不崩溃且不改状态", () =>
        {
            var vm = create(); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.ConfirmNoInvoiceCommand.Execute(null);
            vm.RemoveNoInvoiceCommand.Execute(null);
            vm.SelectAllNoInvoiceCommand.Execute(null);
            vm.ClearNoInvoiceCommand.Execute(null);
            Expect(vm.NoInvoiceTotalCount == 0 && vm.ConfirmedNoInvoiceCount == 0, "空态命令改变了状态");
        });

        Check("有票页签的类别筛选不串台滤光无票行", () =>
        {
            var vm = create();
            vm.NoInvoicePayments.Add(Row(10, true, "交通票据"));
            vm.NoInvoicePayments.Add(Row(20, true, "住宿费"));
            vm.ActivePurpose = InvoicePurposes.Monthly; vm.Category = "住宿费"; // 有票页签设筛选
            vm.ActivePurpose = InvoicePurposes.NoInvoice;                      // 切无票应重置为全部
            Expect(vm.Category == "全部", "切无票未重置类别筛选");
            Expect(vm.VisibleNoInvoicePayments.Cast<object>().Count() == 2, "有票筛选滤光了无票行");
        });

        Check("导出集合仅含已确认记录", () =>
        {
            var vm = create();
            vm.NoInvoicePayments.Add(Row(10, true, "交通票据", 5));
            vm.NoInvoicePayments.Add(Row(20, false, "住宿费", 1));
            vm.NoInvoicePayments.Add(Row(30, true, "其他费用", 3));
            var built = vm.BuildNoInvoicePayments();
            Expect(built.Count == 2, "未确认进入导出集合");
            Expect(built.All(p => p.Confirmed), "导出集合含未确认记录");
            Expect(BusinessRules.MoneyEquals(built.Sum(p => p.Amount), 40m), "导出金额合计错误");
        });

        Check("页签反复切换不崩溃且保留无票确认状态", () =>
        {
            var vm = create();
            vm.NoInvoicePayments.Add(Row(15, true));
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.SelectedNoInvoice != null, "切无票未选中首行");
            vm.ActivePurpose = InvoicePurposes.Monthly;
            vm.ActivePurpose = InvoicePurposes.Substitute;
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.SelectedNoInvoice != null, "切回无票未恢复选中");
            Expect(vm.ConfirmedNoInvoiceCount == 1, "切换页签丢失无票确认状态");
        });

        Check("总应付恒等于有票加无票，底部汇总含无票与总应付段", () =>
        {
            var vm = create(); vm.LoadScenario("处理完成");
            var monthly = vm.MonthlyAmount;
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(123.45m, true));
            Expect(BusinessRules.MoneyEquals(vm.TotalPayableAmount, monthly + 123.45m), "总应付未等于有票+无票");
            Expect(vm.BreakdownText.Contains("无票") && vm.BreakdownText.Contains("总应付"), "底部汇总缺无票/总应付段");
        });

        Check("乱序操作不崩溃且最终状态收敛（模拟搞事情的用户）", () =>
        {
            var vm = create(); vm.LoadScenario("空列表");
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.ConfirmNoInvoiceCommand.Execute(null);   // 空态点确认
            vm.ActivePurpose = InvoicePurposes.Monthly;
            vm.Category = "住宿费";                      // 有票页签设筛选
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var r = Row(77, true); vm.NoInvoicePayments.Add(r);
            vm.ActivePurpose = InvoicePurposes.Substitute; vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.RemoveNoInvoiceCommand.Execute(r);        // 删除刚加的行
            vm.SelectAllNoInvoiceCommand.Execute(null);  // 空集合全选
            vm.ClearNoInvoiceCommand.Execute(null);      // 空集合取消
            vm.RemoveNoInvoiceCommand.Execute(null);     // 空选中删除
            Expect(vm.NoInvoiceTotalCount == 0 && vm.ConfirmedNoInvoiceCount == 0 && !vm.CanExport, "乱序后状态未收敛");
            Expect(vm.Category == "全部", "乱序切换后类别筛选未重置");
        });

        Check("确认前置：日期/类别/金额缺任一项即不可确认，齐全后方可确认", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var r = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "t.png", Date = new DateTime(2026, 1, 1), Category = "交通票据", Amount = 0 };
            vm.NoInvoicePayments.Add(r);
            Expect(!r.IsReadyToConfirm, "金额为 0 应判定未就绪");
            Expect(!vm.ConfirmNoInvoiceCommand.CanExecute(r), "金额为 0 的行不应允许确认");
            vm.ConfirmNoInvoiceCommand.Execute(r);    // Execute 内部先过 CanExecute，未就绪不应确认
            Expect(!r.Confirmed, "未就绪行被确认");
            r.Amount = 12; Expect(r.IsReadyToConfirm && vm.ConfirmNoInvoiceCommand.CanExecute(r), "补齐金额后应可确认");
            r.Date = DateTime.MinValue; Expect(!r.IsReadyToConfirm, "未填日期应判定未就绪");
            r.Date = new DateTime(2026, 1, 2); Expect(r.IsReadyToConfirm, "填日期后应就绪");
            r.Category = "   "; Expect(!r.IsReadyToConfirm, "类别空白应判定未就绪");
            r.Category = "住宿费"; Expect(r.IsReadyToConfirm, "补类别后应就绪");
        });

        Check("切换页签（进/出无票）时清空右侧预览，避免无票截图串台到有票/替票", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var prop = typeof(MainViewModel).GetProperty("PreviewImage");
            Expect(prop != null, "找不到 PreviewImage 属性");
            // 用反射注入一张非空预览图，模拟在无票页签已选中截图的状态
            prop!.SetValue(vm, new BitmapImage());
            Expect(vm.PreviewImage != null, "前置：预览未成功置位");
            vm.ActivePurpose = InvoicePurposes.Monthly;      // 切出无票 → 必须清空
            Expect(vm.PreviewImage == null, "切到有票页签未清空预览");
            prop.SetValue(vm, new BitmapImage());
            vm.ActivePurpose = InvoicePurposes.NoInvoice;    // 切回无票，无真实截图时预览应收敛为空
            Expect(vm.PreviewImage == null, "切回无票未收敛预览");
        });

        return (failures, output.ToString());
    }
}
