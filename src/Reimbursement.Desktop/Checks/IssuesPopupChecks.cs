using System.IO;
using System.Text;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 异常弹窗触发逻辑自检：核心回归点——「只有本次操作新增了异常数据才弹出异常详情窗」。
/// 旧异常按设计保留在列表供手动查看，因此一次成功、未产生新异常的操作结束时，
/// 不应因列表非空而重弹弹窗。纯进程内 VM 状态检查，通过内部测试缝驱动 Begin→End，不依赖 Worker/真实文件。
/// </summary>
internal static class IssuesPopupChecks
{
    public static (int Failures, string Text) Run()
    {
        var output = new StringBuilder();
        var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

        Check("旧异常存在时，无新异常的操作结束不重弹异常窗", () =>
        {
            var vm = new MainViewModel();
            try
            {
                int raised = 0; vm.IssuesChanged += () => raised++;
                // 种入一条旧异常：模拟上次操作遗留、保留在列表供手动查看（ExportNotificationChecks 断言旧异常保留）
                vm.Report(new InvalidOperationException("旧异常"));
                Expect(raised == 1 && vm.Issues.Count == 1, "种入旧异常未触发通知或未入列表");
                int before = raised, kept = vm.Issues.Count;
                // 模拟一次成功、未产生任何新异常的操作结束（导入成功 / 重试成功 / 读历史成功等）
                vm.BeginForTest("测试操作");
                vm.EndForTest("操作完成");
                Expect(raised == before, $"无新异常却重弹了异常窗（通知次数 {before}→{raised}）");
                Expect(vm.Issues.Count == kept, "旧异常被意外清空或增减");
            }
            finally { vm.ShutdownAsync().GetAwaiter().GetResult(); }
        });

        Check("操作期间新增异常时仍弹出异常窗且入列表", () =>
        {
            var vm = new MainViewModel();
            try
            {
                int raised = 0; vm.IssuesChanged += () => raised++;
                vm.BeginForTest("测试操作");
                // 模拟操作中识别失败新增一条异常（与 ImportAsync 识别失败同路径：Issues.Add + 立即通知）
                vm.Report(new InvalidOperationException("本次识别失败"));
                int afterReport = raised;
                vm.EndForTest("操作完成");
                Expect(afterReport >= 1, "新增异常未立即通知");
                Expect(raised >= afterReport, "End 抑制了新增异常的通知");
                Expect(vm.Issues.Count == 1, "新增异常未入列表");
            }
            finally { vm.ShutdownAsync().GetAwaiter().GetResult(); }
        });

        Check("识别失败与含多张发票定级为错误级", () =>
        {
            // 与 InvoiceRow 行颜色（红色严重异常）、Contracts 注释（Error=发票识别失败/文件异常）对齐：
            // 识别失败、含多张发票必须是错误级；非付款账单按设计保持警告级（员工可核对的拦截警示）。
            Expect(ProblemSeverityRules.ForRecognition("识别失败：PDF文字层无法读取") == ProblemSeverity.Error, "识别失败应为错误级");
            Expect(ProblemSeverityRules.ForRecognition("识别失败：含多张发票：发现多个完整独立票面及各自身份") == ProblemSeverity.Error, "含多张发票应为错误级");
            Expect(ProblemSeverityRules.ForRecognition("非付款账单") == ProblemSeverity.Warning, "非付款账单应保持警告级");
        });

        Check("Report 任务级失败异常定级为错误级", () =>
        {
            var vm = new MainViewModel();
            try
            {
                // Report 覆盖打开文件失败、导入/重试/读历史整体异常等文件/操作级失败，按设计应为错误级而非警告级
                vm.Report(new FileNotFoundException());
                Expect(vm.Issues.Count >= 1, "Report 未写入异常列表");
                Expect(vm.Issues.Last().Severity == ProblemSeverity.Error, "Report 路径异常应为错误级");
            }
            finally { vm.ShutdownAsync().GetAwaiter().GetResult(); }
        });

        output.AppendLine($"RESULT: {4 - failures}/4 passed");
        return (failures, output.ToString());
    }
}
