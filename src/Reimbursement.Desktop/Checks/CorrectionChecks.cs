using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Checks;
internal static class CorrectionChecks
{
    public static async Task<string> RunAsync(string fixtures, string output)
    {
        Directory.CreateDirectory(output); var text = new StringBuilder();
        void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); text.AppendLine("PASS " + message); }
        void Capture(FrameworkElement element, string name)
        {
            element.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, name + ".png")); encoder.Save(stream);
        }
        var vm = new MainViewModel(); var lodging = new MainViewModel(); var missing = new MainViewModel();
        Window? window = null;
        try
        {
            vm.Year = 2026; vm.Month = 12;
            await vm.ImportAsync([Path.Combine(fixtures, "manual-unknown.pdf")]);
            Assert(vm.SelectedInvoice?.Status == "识别失败" && vm.CanCorrect, "异常票允许进入纠正");
            var original = vm.SelectedInvoice;
            var preview = new InvoicePreview { DataContext = vm };
            window = new Window { Width = 500, Height = 900, MinWidth = 0, MinHeight = 0, Left = -20000, Top = -20000, ShowInTaskbar = false, Content = preview };
            window.Show(); await vm.BeginCorrectionAsync(); await Task.Delay(280);
            Assert(vm.IsCorrecting && !vm.CanExport && !vm.CanImport && !vm.CanNavigateAway, "纠正草稿未保存时禁止导出导入和离开");
            Assert(vm.CorrectionForm!.SaveCommand.CanExecute(null) && vm.CorrectionForm.Validate() == null, "必填为空允许点击检查但不保存");
            int blockedSwitches = 0; vm.CorrectionSwitchBlocked += () => blockedSwitches++;
            var draftBeforeSwitch = vm.CorrectionForm;
            vm.SelectedInvoice = new Models.InvoiceRow { FileName="其他票.pdf", InvoiceNumber="OTHER", Category="其他费用", Buyer="测试", Date=DateTime.Today, DateSource="测试", Status="识别失败", Explanation="测试" };
            Assert(blockedSwitches == 1 && ReferenceEquals(vm.SelectedInvoice, original) && ReferenceEquals(vm.CorrectionForm, draftBeforeSwitch), "切换其他发票触发提示且保留当前预览和草稿");
            vm.SelectedInvoice = original;
            Assert(blockedSwitches == 1, "点击当前票不重复提示");
            vm.PurposeIndex = 2;
            Assert(blockedSwitches == 2 && vm.PurposeIndex == 0 && vm.IsCorrecting, "纠正时切换页签被拦截并提示");
            bool exportRequested = false;
            vm.ExportRequested += _ => exportRequested = true;
            vm.ExportCommand.Execute("all");
            Assert(blockedSwitches == 3 && !exportRequested && vm.IsCorrecting, "纠正时点击导出只提示保存或取消纠正");
            var editor = (InvoiceCorrectionEditor)preview.FindName("CorrectionEditor");
            Assert(editor.IsVisible && editor.DataContext == vm.CorrectionForm, "纠正编辑器在关键信息下显示并绑定草稿");
            vm.CancelCorrection();
            Assert(!vm.IsCorrecting && ReferenceEquals(vm.SelectedInvoice, original) && vm.SelectedCount == 0, "取消不修改原行或勾选状态");
            await vm.BeginCorrectionAsync(); var form = vm.CorrectionForm!;
            form.Date = "2026-12-05"; form.Category = "其他费用"; form.Reason = "界面回归：核对原票项目"; form.Amount = "999.00";
            form.Amount = "100.00";
            Assert(form.SaveCommand.CanExecute(null), "必填字段有效后允许保存");
            foreach (var name in new[] { "Date", "IssueDate", "Amount", "Number", "Buyer", "TaxNumber", "Category", "Reason" })
            {
                var property = typeof(Models.InvoiceCorrectionForm).GetProperty(name)!;
                var previous = property.GetValue(form); property.SetValue(form, " ");
                Assert(form.SaveCommand.CanExecute(null) && form.Validate() == null, name + "空白时保存按钮及保存校验均拦截");
                await vm.SaveCorrectionAsync();
                Assert(vm.IsCorrecting && ReferenceEquals(vm.SelectedInvoice, original), name + "缺失不应用纠正");
                property.SetValue(form, previous);
            }
            var oldDate = form.Date; var oldReason = form.Reason; form.Date=""; form.Reason="";
            Assert(form.Validate() == null && form.Error.Contains("消费日期") && form.Error.Contains("纠正原因"), "一次列出全部缺失项");
            form.Date=oldDate; form.Reason=oldReason;
            var savedNumber = form.Number; form.Number = "12345678"; form.Code = "";
            Assert(form.Validate() == null, "传统发票代码缺失禁止保存"); form.Number = savedNumber;
            form.Amount = "-1.00"; Assert(form.Validate() == null, "负金额禁止保存");
            form.Amount = "999.00";
            await vm.SaveCorrectionAsync();
            Assert(vm.IsCorrecting && form.Amount == "999.00" && !string.IsNullOrEmpty(form.Error) && ReferenceEquals(vm.SelectedInvoice, original), "保存校验失败保留输入并不改原行");
            Capture(preview, "correction-preview-error");
            form.Amount = "100.00"; await vm.SaveCorrectionAsync();
            Assert(!vm.IsCorrecting && vm.SelectedInvoice?.Status == "可报销" && vm.SelectedCount == 1 && vm.TotalAmount == 100m, $"纠正成功重跑校验及更新勾选统计（editing={vm.IsCorrecting}, status={vm.SelectedInvoice?.Status}, selected={vm.SelectedCount}, amount={vm.TotalAmount}, company={vm.Company}, error={form.Error}, notice={vm.Notice}）");
            Assert(vm.SelectedInvoice?.DisplayStatus == "纠正/可报销", "纠正成功显示独立状态名称");
            Assert(vm.SelectedInvoice?.Data?.Correction != null && vm.CanCorrect, "已纠正票可再次打开修改");
            await vm.BeginCorrectionAsync();
            Assert(vm.CorrectionForm?.Date == "2026-12-05", "重开不会覆盖已确认日期");
            var full = new InvoiceCorrectionEditor { DataContext = vm.CorrectionForm, Width = 450 };
            full.Measure(new Size(450, double.PositiveInfinity)); full.Arrange(new Rect(0, 0, 450, full.DesiredSize.Height)); full.UpdateLayout();
            Assert(full.DesiredSize.Height < 550, "紧凑双列表单高度小于550px");
            Assert(vm.CorrectionForm!.Categories.SequenceEqual(new[]{"住宿费","车辆费","交通票据","其他费用"}), "直接选择报销费用类别");
            Capture(full, "correction-editor-full"); vm.CancelCorrection();
            lodging.Year = 2026; lodging.Month = 12;
            await lodging.ImportAsync([Path.Combine(fixtures, "manual-stay.pdf")]);
            Assert(lodging.SelectedInvoice?.DateText == "2026-12-06" && lodging.SelectedInvoice.Status == "可报销", "正常住宿默认开票日减一天");
            var lodgingPreview = new InvoicePreview { DataContext = lodging };
            window.Content = lodgingPreview;
            editor = (InvoiceCorrectionEditor)lodgingPreview.FindName("CorrectionEditor");
            await lodging.BeginCorrectionAsync();
            await Task.Delay(280);
            // 使用实际控件的双向绑定输入，而不是直接修改视图模型。
            var lodgingForm = lodging.CorrectionForm!;
            var dateField = (TextBox)editor.FindName("ConsumptionDate");
            var categoryField = (ComboBox)editor.FindName("ExpenseCategory");
            Assert(editor.IsVisible && dateField.IsEnabled && !dateField.IsReadOnly && categoryField.IsEnabled &&
                (string)categoryField.SelectedItem == "住宿费", "正常住宿编辑器和类别下拉可操作");
            dateField.Text = "2026-12-02";
            categoryField.SelectedItem = "其他费用";
            Assert(lodgingForm.Category == "其他费用" && lodgingForm.Date == "2026-12-02", "输入日期和选择类别更新草稿");
            lodgingForm.Reason = "界面回归：确认入住日和费用类别";
            await lodging.SaveCorrectionAsync();
            Assert(lodging.SelectedInvoice?.DateText == "2026-12-02" && lodging.SelectedInvoice.Category=="其他费用" &&
                lodging.SelectedInvoice.Data?.Correction?.AutomaticValues?.Category=="住宿费", "住宿修改保存及留痕");
            missing.Year = 2026; missing.Month = 12;
            await missing.ImportAsync([Path.Combine(fixtures, "manual-no-buyer.pdf")]); await missing.BeginCorrectionAsync();
            Assert(missing.CorrectionForm?.Buyer == "" && missing.CorrectionForm.TaxNumber == "", "购方原始空值显示为空，不自动冒充识别结果");
            missing.CorrectionForm!.Buyer = "合肥诚纬科技有限公司"; missing.CorrectionForm.TaxNumber = "91340102MAKN8GLW7H";
            missing.CorrectionForm.Category = "住宿费"; missing.CorrectionForm.Date = "2026-12-05"; missing.CorrectionForm.Reason = "人工补录购方";
            await missing.SaveCorrectionAsync();
            Assert(missing.SelectedInvoice?.Status == "可报销" && missing.SelectedCount == 1, "缺少购方名称和税号的发票人工补录后可选择");
            await missing.BeginCorrectionAsync(); missing.CorrectionForm!.TaxNumber = "999999999999999999"; missing.CorrectionForm.Reason = "测试公司匹配保护";
            await missing.SaveCorrectionAsync();
            Assert(missing.SelectedInvoice?.Status == "税号不符" && missing.SelectedCount == 0, "人工补录不能绕过当前公司税号校验");
            if (Environment.GetEnvironmentVariable("CORRECTION_LODGING_PDF") is string realPath)
            {
                var test = new MainViewModel();
                var history = new MainViewModel();
                try
                {
                    test.Year = 2026; test.Month = 12;
                    await test.ImportAsync([realPath]);
                    Assert(test.SelectedInvoice is { Category:"住宿费", Amount:98.63m }, "截图中的住宿原票导入");
                    await test.BeginCorrectionAsync();
                    var real = test.CorrectionForm!;
                    real.Date = "2026-12-02";
                    real.Category = "其他费用";
                    real.Reason = "测试副本：核对手工费用类别及消费日期";
                    await test.SaveCorrectionAsync();
                    Assert(test.SelectedInvoice is { DateText:"2026-12-02", Category:"其他费用", Amount:98.63m }, "真实住宿票修改后保持原票金额");
                    var workbook = Path.Combine(output,"住宿纠正验证.xlsx");
                    await test.ExportAsync(workbook);
                    Assert(File.Exists(workbook), "纠正后导出 Excel：" + test.Notice);
                    await history.ReadHistoryAsync(workbook);
                    Assert(history.HistoryValidated &&
                        history.Invoices.Single() is { Category:"其他费用", Amount:98.63m, DateText:"2026-12-02", Data.Correction:not null },
                        "Excel 回读保留费用类别、日期和审计记录：" + history.Notice);
                }
                finally { await test.ShutdownAsync(); await history.ShutdownAsync(); }
            }
            return text.ToString();
        }
        finally { window?.Close(); await vm.ShutdownAsync(); await lodging.ShutdownAsync(); await missing.ShutdownAsync(); }
    }
}
