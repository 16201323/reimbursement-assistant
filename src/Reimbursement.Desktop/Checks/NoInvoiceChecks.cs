using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
        // 辅助构造：confirmed 同时设置 Confirmed（确认态）与 IsIncluded（纳入态），
        // 用于「已确认即已纳入」的存量场景；需专门验证解耦的用例会单独显式设置二者之一。
        static NoInvoiceRow Row(decimal amount, bool confirmed = false, string category = "交通票据", int day = 1)
            => new() { Sha256 = Guid.NewGuid().ToString("N"), StoredPath = "", Origin = "test.png", Date = new DateTime(2026, 1, day), Category = category, Amount = amount, Confirmed = confirmed, IsIncluded = confirmed };

        Check("无票空态：页签可见但列表为空且不可导出", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.IsNoInvoice && vm.ShowNoInvoiceList && !vm.ShowInvoiceList, "页签可见性错误");
            Expect(vm.IsNoInvoiceEmpty && vm.NoInvoiceTotalCount == 0 && vm.IncludedNoInvoiceCount == 0, "空态统计错误");
            Expect(!vm.HasNoInvoiceSelected && !vm.CanExport, "空态不应有选中或允许导出");
            Expect(vm.ImportButtonText == "导入截图" && vm.ListTitle == "无票报销", "页签字样错误");
            // 无票页签显示独立的费用类别筛选（ShowNoInvoiceCategoryFilter），而不是有票侧的发票类别筛选（ShowCategoryFilter）
            Expect(!vm.ShowCategoryFilter, "无票页签不应显示有票侧的发票类别筛选");
            Expect(vm.ShowNoInvoiceCategoryFilter, "无票页签应显示费用类别筛选");
        });

        Check("未纳入无票不计入合计、不进入导出集合、不可导出", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(100)); vm.NoInvoicePayments.Add(Row(50));
            Expect(vm.IncludedNoInvoiceAmount == 0 && vm.IncludedNoInvoiceCount == 0, "未纳入被计入合计");
            Expect(vm.BuildNoInvoicePayments().Count == 0, "未纳入进入导出集合");
            Expect(!vm.CanExport, "纯未纳入无票允许导出");
            Expect(vm.NoInvoiceAmount == 0, "未纳入污染无票合计");
        });

        Check("确认联动勾选：本月确认后计入合计与导出，取消确认归零，手动取消勾选保留确认", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            var r = Row(88.50m); vm.NoInvoicePayments.Add(r);   // 默认任务月未启用（0）→ 视为本月匹配
            Expect(vm.NoInvoiceAmount == 0, "初始未确认未纳入应不计入");
            // 点确认 → 联动勾选 → 合计与导出生效（新模型：确认即纳入本月就绪行）
            vm.ConfirmNoInvoiceCommand.Execute(r);
            Expect(r.Confirmed && r.IsIncluded, "点确认应联动勾选");
            Expect(vm.IncludedNoInvoiceCount == 1 && BusinessRules.MoneyEquals(vm.NoInvoiceAmount, 88.50m), "确认后合计未更新");
            Expect(vm.CanExport, "已确认无票应可导出");
            // 点取消确认 → 联动取消勾选 → 合计归零、不可导出
            vm.ConfirmNoInvoiceCommand.Execute(r);
            Expect(!r.Confirmed && !r.IsIncluded, "取消确认应联动取消勾选");
            Expect(vm.IncludedNoInvoiceCount == 0 && vm.NoInvoiceAmount == 0 && !vm.CanExport, "取消确认后合计未归零");
            // 重新确认后，手动取消勾选 → 仅取消本次纳入，确认态与「可报销」状态保留（与发票侧「可报销」≠「已选」同语义）
            r.Confirmed = true;
            Expect(r.IsIncluded && r.StatusText == "可报销", "重新确认应联动勾选并显示可报销");
            r.IsIncluded = false;
            Expect(!r.IsIncluded && r.Confirmed && r.StatusText == "可报销", "手动取消勾选只取消纳入，不取消确认（可报销状态保留）");
            // 点取消确认 → 才回到未确认态并联动取消勾选
            r.Confirmed = false;
            Expect(!r.Confirmed && !r.IsIncluded && r.StatusText == "待确认", "取消确认应联动取消勾选并回到待确认");
        });

        Check("底部应发金额含无票：纯无票已纳入时不为 ¥0.00，与总应付一致", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(88.50m, confirmed: true));
            vm.NoInvoicePayments.Add(Row(11.50m, confirmed: true));
            // 回归点：原 TotalAmount 仅计发票，纯无票场景底部显示 ¥0.00；PayableText/PayableLabel 必须含无票
            Expect(BusinessRules.MoneyEquals(vm.TotalPayableAmount, 100m), $"总应付应为 100，实际 {vm.TotalPayableAmount}");
            Expect(vm.PayableText == $"¥{100m:N2}", $"应发金额文案错误：{vm.PayableText}");
            Expect(vm.PayableCount == 2 && vm.PayableLabel == "应发金额 · 2 项", $"应发计数文案错误：{vm.PayableLabel}");
            // 未纳入不计入应发
            vm.NoInvoicePayments.Add(Row(999m, confirmed: false));
            Expect(BusinessRules.MoneyEquals(vm.TotalPayableAmount, 100m), "未纳入无票污染了应发金额");
            // 底部「已选/可报销/未选择」为全局汇总口径，必须含无票；原仅计发票，纯无票场景三项全 0（回归点）
            Expect(vm.SummaryText.Contains("已选 2 项") && vm.SummaryText.Contains("可报销 2 项") && vm.SummaryText.Contains("未选择 1 项"),
                $"底部统计漏算无票：{vm.SummaryText}");
        });

        Check("金额不允许超过两位小数，非法编辑撤销确认，纯无票保护未导出修改", () =>
        {
            var vm=create(); vm.LoadScenario("空列表"); vm.ActivePurpose=InvoicePurposes.NoInvoice;
            var r=Row(30,true); vm.NoInvoicePayments.Add(r);
            Expect(!vm.IsEmpty && vm.HasUnexportedContent,"未保护纯无票进度");
            foreach(string input in new[]{"-50","0","1.005","1.000","1,2","1e2","abc",""})
            {
                r.AmountInput=input; r.Confirmed=true;
                Expect(!r.IsIncluded && !r.Confirmed && !r.IsReadyToConfirm && vm.NoInvoiceAmount==0 && !vm.CanExport,"非法金额仍可确认 "+input);
                r.AmountInput="20.01"; r.Confirmed=true;
            }
            r.Category=null;
            Expect(!r.IsIncluded && !r.Confirmed && vm.BuildNoInvoicePayments().Count==0,"类别清空仍纳入");
            r.Category="住宿费"; r.Confirmed=true; vm.ExportDemo(); r.Note="补充说明";
            Expect(vm.HasUnexportedContent,"改备注后仍为已导出");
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

        Check("全部纳入/全部取消纳入作用于无票集合", () =>
        {
            var vm = create(); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(1)); vm.NoInvoicePayments.Add(Row(2)); vm.NoInvoicePayments.Add(Row(3, false));
            vm.SelectAllNoInvoiceCommand.Execute(null);
            Expect(vm.IncludedNoInvoiceCount == 0,"全选不能代替人工核对");
            vm.NoInvoicePayments[0].Category="住宿费";
            vm.NoInvoiceCategory="交通票据";
            vm.ConfirmNoInvoiceCommand.Execute(vm.NoInvoicePayments[1]);
            Expect(vm.IncludedNoInvoiceCount==1 && vm.PendingNoInvoiceCount==2 && !vm.CanExport,"逐笔确认或待确认数量有误");
            vm.ConfirmNoInvoiceCommand.Execute(vm.NoInvoicePayments[2]);
            Expect(vm.IncludedNoInvoiceCount==2 && vm.PendingNoInvoiceCount==1 && !vm.CanExport,"隐藏的待确认行仍应阻止导出");
            vm.NoInvoiceCategory="全部";
            vm.ConfirmNoInvoiceCommand.Execute(vm.NoInvoicePayments[0]);
            Expect(vm.IncludedNoInvoiceCount==3 && vm.CanExport,"逐笔核对后未恢复导出");
            vm.ClearNoInvoiceCommand.Execute(null);
            Expect(vm.IncludedNoInvoiceCount == 0, "全部取消纳入未清空");
        });

        Check("空态下所有无票命令不崩溃且不改状态", () =>
        {
            var vm = create(); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.ConfirmNoInvoiceCommand.Execute(null);
            vm.RemoveNoInvoiceCommand.Execute(null);
            vm.SelectAllNoInvoiceCommand.Execute(null);
            vm.ClearNoInvoiceCommand.Execute(null);
            Expect(vm.NoInvoiceTotalCount == 0 && vm.IncludedNoInvoiceCount == 0, "空态命令改变了状态");
        });

        Check("有票页签的类别筛选不串台滤光无票行（两页签筛选值相互独立）", () =>
        {
            var vm = create();
            vm.NoInvoicePayments.Add(Row(10, true, "交通票据"));
            vm.NoInvoicePayments.Add(Row(20, true, "住宿费"));
            vm.ActivePurpose = InvoicePurposes.Monthly; vm.Category = "住宿费"; // 有票页签设筛选
            vm.ActivePurpose = InvoicePurposes.NoInvoice;                      // 切无票：有票筛选保留，无票筛选复位为全部
            Expect(vm.Category == "住宿费", "切无票不应重置有票类别筛选（独立不串台）");
            Expect(vm.NoInvoiceCategory == "全部", "切无票无票筛选应复位为全部");
            Expect(vm.VisibleNoInvoicePayments.Cast<object>().Count() == 2, "有票筛选滤光了无票行");
        });

        Check("无票费用类别筛选：选某类别只显示该类别行，复位全部恢复，与有票筛选独立", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            vm.NoInvoicePayments.Add(Row(10, true, "住宿费"));
            vm.NoInvoicePayments.Add(Row(20, true, "车辆费"));
            vm.NoInvoicePayments.Add(Row(30, true, "住宿费"));
            Expect(vm.ShowNoInvoiceCategoryFilter, "无票页签应显示费用类别筛选");
            Expect(vm.NoInvoiceCategory == "全部", "默认无票筛选应为全部");
            Expect(vm.VisibleNoInvoicePayments.Cast<object>().Count() == 3, "默认全部应显示所有无票行");
            vm.NoInvoiceCategory = "住宿费";
            var visible = vm.VisibleNoInvoicePayments.Cast<NoInvoiceRow>().ToArray();
            Expect(visible.Length == 2 && visible.All(r => r.Category == "住宿费"), "筛选住宿费应只显示住宿费行");
            vm.NoInvoiceCategory = "全部";
            Expect(vm.VisibleNoInvoicePayments.Cast<object>().Count() == 3, "复位全部应恢复显示所有行");
            // 独立性：切到有票改 Category，不应串改无票筛选值
            vm.ActivePurpose = InvoicePurposes.Monthly;
            vm.Category = "车辆费";
            Expect(vm.NoInvoiceCategory == "全部", "改有票类别不应串改无票筛选值");
        });

        Check("导出集合仅含已纳入记录", () =>
        {
            var vm = create();
            vm.NoInvoicePayments.Add(Row(10, true, "交通票据", 5));
            vm.NoInvoicePayments.Add(Row(20, false, "住宿费", 1));
            vm.NoInvoicePayments.Add(Row(30, true, "其他费用", 3));
            var built = vm.BuildNoInvoicePayments();
            Expect(built.Count == 2, "未纳入进入导出集合");
            Expect(built.All(p => p.Confirmed), "导出集合含未纳入记录");
            Expect(BusinessRules.MoneyEquals(built.Sum(p => p.Amount), 40m), "导出金额合计错误");
        });

        Check("页签反复切换不崩溃且保留无票纳入状态", () =>
        {
            var vm = create();
            vm.NoInvoicePayments.Add(Row(15, true));
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.SelectedNoInvoice != null, "切无票未选中首行");
            vm.ActivePurpose = InvoicePurposes.Monthly;
            vm.ActivePurpose = InvoicePurposes.Substitute;
            vm.ActivePurpose = InvoicePurposes.NoInvoice;
            Expect(vm.SelectedNoInvoice != null, "切回无票未恢复选中");
            Expect(vm.IncludedNoInvoiceCount == 1, "切换页签丢失无票纳入状态");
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
            Expect(vm.NoInvoiceTotalCount == 0 && vm.IncludedNoInvoiceCount == 0 && !vm.CanExport, "乱序后状态未收敛");
            Expect(vm.NoInvoiceCategory == "全部", "乱序切换后无票类别筛选未重置");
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
            Expect(r.Category is null, "空白类别应归一为 null（让 ComboBox 清空，避免残留上一行选中值）");
            r.Category = ""; Expect(r.Category is null, "空串类别应归一为 null");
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

        Check("预览 ComboBox 选类别后回写落库并启用确认（真实绑定链路，防回归）", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            // 模拟导入：OCR 未命中关键词 → 类别留空（与 Runtime.cs 建行逻辑一致），员工需手动在预览选类别
            var row = new NoInvoiceRow
            {
                Sha256 = Guid.NewGuid().ToString("N"), StoredPath = "", Origin = "t.png",
                Date = new DateTime(2026, 12, 9), Category = null, Amount = 45m, Note = "建设银行储蓄卡(9949)"
            };
            vm.NoInvoicePayments.Add(row);
            vm.SelectedNoInvoice = row;
            Expect(ReferenceEquals(vm.SelectedNoInvoice, row), "前置：未选中目标行");
            Expect(string.IsNullOrEmpty(row.Category) && !row.IsReadyToConfirm, "前置：类别应留空且未就绪");

            // 构造与 MainWindow.xaml 等价的真实绑定：DataGrid 展示行 + ComboBox 编辑 SelectedNoInvoice.Category
            var grid = new DataGrid { ItemsSource = vm.VisibleNoInvoicePayments, AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single };
            grid.SetBinding(DataGrid.SelectedItemProperty, new Binding("SelectedNoInvoice") { Mode = BindingMode.TwoWay });
            grid.Columns.Add(new DataGridTextColumn { Header = "类别", Binding = new Binding("Category"), Width = 100 });
            var combo = new ComboBox { ItemsSource = vm.NoInvoiceCategories };
            combo.SetBinding(ComboBox.SelectedItemProperty, new Binding("SelectedNoInvoice.Category") { Mode = BindingMode.TwoWay });
            var window = new Window { DataContext = vm, Width = 640, Height = 420, Content = new StackPanel { Children = { grid, combo } } };
            window.Show(); window.Measure(new Size(640, 420)); window.Arrange(new Rect(0, 0, 640, 420)); window.UpdateLayout();
            // 泵送分发器：让绑定回写与 OnNoInvoiceChanged 内的重入刷新全部完成，再断言真实落库结果
            void Pump() { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); }
            try
            {
                Pump();
                Expect(ReferenceEquals(vm.SelectedNoInvoice, row), "布局/刷新后选中行丢失");
                // 模拟用户在 ComboBox 下拉中选「其他费用」——触发 TwoWay 回写
                combo.SelectedItem = "其他费用";
                Pump();
                Expect(row.Category == "其他费用", $"选完类别未落库（绑定回写被打断），实际：[{row.Category}]");
                Expect(row.IsReadyToConfirm, "类别落库后行应就绪（日期/金额已齐）");
                Expect(vm.ConfirmNoInvoiceCommand.CanExecute(null), "类别落库后确认按钮应可用");
            }
            finally { window.Close(); }
        });

        Check("多行切换：切到空类别行不得被旧类别污染，且随后选类别正常落库", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            // 模仿截图：前两行已有类别（已确认），第三行 OCR 未命中 → 类别留空待确认
            var rowA = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "a.png", Date = new DateTime(2026, 11, 9), Category = "交通票据", Amount = 300m, Confirmed = true };
            var rowB = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "b.png", Date = new DateTime(2026, 11, 20), Category = "其他费用", Amount = 700m, Confirmed = true };
            var rowC = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "c.png", Date = new DateTime(2026, 12, 9), Category = null, Amount = 45m, Note = "建设银行储蓄卡(9949)" };
            vm.NoInvoicePayments.Add(rowA); vm.NoInvoicePayments.Add(rowB); vm.NoInvoicePayments.Add(rowC);

            var grid = new DataGrid { ItemsSource = vm.VisibleNoInvoicePayments, AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single };
            grid.SetBinding(DataGrid.SelectedItemProperty, new Binding("SelectedNoInvoice") { Mode = BindingMode.TwoWay });
            grid.Columns.Add(new DataGridTextColumn { Header = "类别", Binding = new Binding("Category"), Width = 100 });
            var combo = new ComboBox { ItemsSource = vm.NoInvoiceCategories };
            combo.SetBinding(ComboBox.SelectedItemProperty, new Binding("SelectedNoInvoice.Category") { Mode = BindingMode.TwoWay });
            var window = new Window { DataContext = vm, Width = 640, Height = 420, Content = new StackPanel { Children = { grid, combo } } };
            window.Show(); window.Measure(new Size(640, 420)); window.Arrange(new Rect(0, 0, 640, 420)); window.UpdateLayout();
            void Pump() { var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame); }
            try
            {
                vm.SelectedNoInvoice = rowA; Pump();
                Expect(Equals(combo.SelectedItem, "交通票据"), "选中交通票据行后 ComboBox 未显示交通票据");
                // 切到空类别行：ComboBox 不得把残留的「交通票据」TwoWay 回写污染 rowC
                vm.SelectedNoInvoice = rowC; Pump();
                Expect(string.IsNullOrEmpty(rowC.Category), $"切到空类别行后被旧类别污染，实际：[{rowC.Category}]");
                Expect(ReferenceEquals(vm.SelectedNoInvoice, rowC), "切换后选中行不是 rowC");
                // ComboBox 显示必须随选中行刷新：切到空类别行后不得残留上一行的「交通票据」（否则误导用户以为已填）
                Expect(combo.SelectedItem is null || Equals(combo.SelectedItem, ""), $"切到空类别行后 ComboBox 残留旧值未清空：[{combo.SelectedItem}]");
                // 此时再为 rowC 选「其他费用」应正常落库并启用确认
                combo.SelectedItem = "其他费用"; Pump();
                Expect(rowC.Category == "其他费用", $"为 rowC 选类别未落库，实际：[{rowC.Category}]");
                Expect(rowC.IsReadyToConfirm && vm.ConfirmNoInvoiceCommand.CanExecute(null), "rowC 选完类别应就绪且可确认");
            }
            finally { window.Close(); }
        });

        Check("月份不符：跨月行标黄、禁纳入（显示×）但可确认；改本月并确认后变可报销并联动勾选", () =>
        {
            var vm = create(); vm.LoadScenario("空列表"); vm.ActivePurpose = InvoicePurposes.NoInvoice;
            // 任务锁定 2026 年 12 月：cross 是 11 月（跨月），match 是 12 月（匹配）
            var cross = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "c.png", Date = new DateTime(2026, 11, 9), Category = "交通票据", Amount = 300m };
            var match = new NoInvoiceRow { Sha256 = Guid.NewGuid().ToString("N"), Origin = "m.png", Date = new DateTime(2026, 12, 9), Category = "其他费用", Amount = 45m };
            cross.TaskYear = 2026; cross.TaskMonth = 12;
            match.TaskYear = 2026; match.TaskMonth = 12;
            vm.NoInvoicePayments.Add(cross); vm.NoInvoicePayments.Add(match);

            // 状态列：跨月行标黄「月份不符」；本月未确认行「待确认」
            Expect(cross.StatusText == "月份不符" && !cross.IsMonthMatch, "跨月行状态应为「月份不符」");
            Expect(cross.StatusColor == "#E8A93C", "跨月行状态色应为琥珀黄警告");
            Expect(match.StatusText == "待确认", "本月未确认行应为「待确认」");
            // 纳入资格：跨月行、本月未确认行均无资格（IsBlocked，网格显示×、勾选框禁用）——需先确认且本月
            Expect(!cross.IsEligible && cross.IsBlocked, "跨月行应无纳入资格（IsBlocked）");
            Expect(!match.IsEligible && match.IsBlocked, "本月未确认行应无纳入资格（需先确认）");
            // 确认按钮始终可用（三项齐全即可，跨月也可确认）
            Expect(cross.CanToggleConfirmed && vm.ConfirmNoInvoiceCommand.CanExecute(cross), "跨月行应仍可确认");
            Expect(match.CanToggleConfirmed && vm.ConfirmNoInvoiceCommand.CanExecute(match), "本月行应可确认");

            // 跨月行置纳入被拒绝；置确认成功但不勾选（非本月，仍显示月份不符）
            cross.IsIncluded = true; Expect(!cross.IsIncluded, "跨月行置纳入应被拒绝");
            cross.Confirmed = true; Expect(cross.Confirmed && !cross.IsIncluded, "跨月行确认应成功但不勾选");
            Expect(cross.StatusText == "月份不符", "已确认的跨月行状态列仍显示「月份不符」（非本月不可报销）");

            // 本月行确认 → 联动勾选 → 状态变「可报销」→ 计入合计/导出（跨月行即便已确认也不计入）
            match.Confirmed = true;
            Expect(match.IsIncluded && match.StatusText == "可报销", "本月确认后应联动勾选并显示「可报销」");
            Expect(vm.IncludedNoInvoiceCount == 1 && BusinessRules.MoneyEquals(vm.IncludedNoInvoiceAmount, 45m),
                $"合计只应计本月确认行，实际 count={vm.IncludedNoInvoiceCount} amount={vm.IncludedNoInvoiceAmount}");
            var built = vm.BuildNoInvoicePayments();
            Expect(built.Count == 1 && built[0].Date == "2026-12-09", "导出集合只应包含本月已确认行");

            // 全部选择：只确认本月就绪行（match 已确认则不动；cross 跨月跳过，其确认态保留）
            match.Confirmed = false;   // 先取消 match 的确认（联动取消勾选）
            Expect(!match.IsIncluded, "取消确认应联动取消勾选");
            vm.SelectAllNoInvoiceCommand.Execute(null);
            Expect(!match.Confirmed && !match.IsIncluded,"全选擅自确认");
            vm.ConfirmNoInvoiceCommand.Execute(match);
            Expect(!cross.IsIncluded && match.IsIncluded && match.Confirmed && vm.CanExport, "跨月行不应拦截其他合格记录");

            cross.Date = new DateTime(2026, 12, 15);
            Expect(cross.IsMonthMatch && !cross.IsIncluded && !cross.Confirmed && !vm.CanExport,
                "改到本月后必须重新确认");
            vm.ConfirmNoInvoiceCommand.Execute(cross);
            Expect(vm.IncludedNoInvoiceCount == 2, "改本月后两行均应计入合计");
            cross.IsIncluded = false;
            cross.Date = cross.Date.AddDays(1);
            Expect(!cross.IsIncluded && !cross.Confirmed && vm.PendingNoInvoiceCount == 1,
                "修改日期恢复了用户主动取消的勾选");

            // 改任务月份导致本月行变跨月 → 自动取消纳入，状态变「月份不符」，确认态保留不受影响
            match.TaskMonth = 11;
            Expect(!match.IsMonthMatch && !match.IsIncluded && match.StatusText == "月份不符" && match.Confirmed,
                "改月后原本月行应变月份不符并自动取消纳入，确认态保留");
        });

        return (failures, output.ToString());
    }
}
