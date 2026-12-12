using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Reimbursement.Desktop.Models;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 无票报销「真实主窗口」UI 链路自检：直接操作 MainWindow 视觉树里的 ComboBox / 确认按钮，
/// 覆盖「预览选类别 → 行落库 → 表格刷新 → 确认按钮启用」整条端到端绑定路径。
/// 隔离 VM 自检（NoInvoiceChecks）只验证模型逻辑，此处补足真实视觉树（WPF-UI 主题/虚拟化/异步时序）下的回归。
/// </summary>
internal static class NoInvoiceUiChecks
{
    public static (int Failures, string Text) Run(MainWindow main)
    {
        var output = new StringBuilder();
        var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        void Pump() { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); }

        Check("真实窗口：预览选类别后行落库且确认按钮启用", () =>
        {
            var vm = main.Model;
            // 清场：移除所有无票行，从干净状态开始
            foreach (var r in vm.NoInvoicePayments.ToArray()) vm.RemoveNoInvoice(r);
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.IsNoInvoice, "未切到无票页签");
            // 模仿截图：前两行已确认有类别，第三行 OCR 未命中 → 类别留空
            var rowA = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "a.png", Date = new DateTime(2026, 11, 9), Category = "交通票据", Amount = 300m, Confirmed = true };
            var rowC = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "c.png", Date = new DateTime(2026, 12, 9), Category = null, Amount = 45m, Note = "建设银行储蓄卡(9949)" };
            vm.NoInvoicePayments.Add(rowA); vm.NoInvoicePayments.Add(rowC);
            vm.SelectedNoInvoice = rowA; Pump();
            Expect(ReferenceEquals(vm.SelectedNoInvoice, rowA), "未选中 rowA");

            // 从真实视觉树按 AutomationId 找到预览里的 ComboBox 与确认按钮
            var combo = FindByAutomationId(main, "NoInvoiceCategory") as ComboBox;
            Expect(combo != null, "找不到 NoInvoiceCategory ComboBox（视觉树未构建？）");
            var confirmBtn = FindByAutomationId(main, "NoInvoiceConfirm") as System.Windows.Controls.Primitives.ButtonBase;
            Expect(confirmBtn != null, "找不到 NoInvoiceConfirm 按钮");

            // 切到空类别行：ComboBox 不得残留/回写污染 rowC
            vm.SelectedNoInvoice = rowC; Pump();
            Expect(string.IsNullOrEmpty(rowC.Category), $"切到空类别行被污染，实际：[{rowC.Category}]");
            Expect(ReferenceEquals(vm.SelectedNoInvoice, rowC), "选中行不是 rowC");
            Expect(combo!.SelectedItem is null || Equals(combo.SelectedItem, ""), $"真实 ComboBox 切到空类别行后残留旧值：[{combo.SelectedItem}]");
            // 真实 ComboBox 选「其他费用」→ 触发与用户点击完全一致的 TwoWay 回写
            combo!.SelectedItem = "其他费用"; Pump();
            Expect(rowC.Category == "其他费用", $"真实 ComboBox 选类别未落库，实际：[{rowC.Category}]");
            Expect(rowC.IsReadyToConfirm, "落库后行应就绪");
            Expect(vm.ConfirmNoInvoiceCommand.CanExecute(null), "命令应可用");
            Expect(confirmBtn!.IsEnabled, "真实确认按钮应启用（命令可用态未刷新到按钮）");

            var exportButton = (FrameworkElement)main.FindName("ExportButton");
            Expect(!exportButton.IsEnabled && ToolTipService.GetShowOnDisabled(exportButton) &&
                exportButton.ToolTip is string hint && hint.Contains("还有 1 笔无票截图待确认"), "待确认时禁用导出按钮并保留悬停提示");
            Expect(!vm.ExportCommand.CanExecute("all") && !vm.ExportCommand.CanExecute("invoiced") &&
                !vm.ExportCommand.CanExecute("uninvoiced"), "待确认时所有导出范围均应禁用");
            vm.ActivePurpose = InvoicePurposes.Monthly;
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.SelectedNoInvoice = rowC;
            rowA.Date = rowC.Date;
            rowA.Amount = rowC.Amount;
            Pump();
            var duplicate = (TextBlock)main.FindName("NoInvoicePossibleDuplicatesText");
            var duplicatePanel = (FrameworkElement)main.FindName("NoInvoicePossibleDuplicatesPanel");
            Expect(duplicatePanel.Visibility == Visibility.Visible && duplicate.Text.Contains("疑似重复") && duplicate.Text.Contains("a.png"),
                "同日期同金额的截图应在右侧提示");
            vm.ConfirmNoInvoiceCommand.Execute(rowC);
            Expect(rowC.Confirmed && rowC.IsIncluded && vm.PendingNoInvoiceCount == 1, "疑似重复允许逐笔确认，其他截图仍待确认");
            rowA.AmountInput = "1.005";
            Pump();
            Expect(exportButton.IsEnabled && vm.PendingNoInvoiceCount == 0 && duplicatePanel.Visibility == Visibility.Collapsed,
                "异常金额禁选且不阻碍其他凭证导出");
        });

        return (failures, output.ToString());
    }

    // 在视觉树（含逻辑树回退）中按 AutomationProperties.AutomationId 查找元素
    private static DependencyObject? FindByAutomationId(DependencyObject? root, string id)
    {
        if (root is null) return null;
        if (System.Windows.Automation.AutomationProperties.GetAutomationId(root) == id) return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindByAutomationId(VisualTreeHelper.GetChild(root, i), id);
            if (found != null) return found;
        }
        return null;
    }
}
