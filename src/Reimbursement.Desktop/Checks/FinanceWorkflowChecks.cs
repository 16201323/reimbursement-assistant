using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class FinanceWorkflowChecks
{
    internal static async Task RunAsync(string fixtureDirectory, string output)
    {
        Directory.CreateDirectory(output);
        var log = Path.Combine(output, "workflow.txt");
        File.WriteAllText(log, "");
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            File.AppendAllText(log, "PASS " + message + "\n");
        }
        var hidden = new Window();
        Application.Current.MainWindow = hidden;
        var window = new Views.FinanceWindow(); window.Show();
        var vm = (FinanceViewModel)window.DataContext;
        try
        {
            Check(vm.DialogOwner == window && !hidden.IsVisible, "隐藏主窗口时，选择框归属可见财务窗口");
            CloseNativeDialogAfterOpening(window, () => vm.PickAndImportFilesAsync().GetAwaiter().GetResult());
            Check(!vm.HasNotice, "原生文件选择框实际打开并取消，无异常");
            CloseNativeDialogAfterOpening(window, () => vm.PickAndImportFolderAsync().GetAwaiter().GetResult());
            Check(!vm.HasNotice, "原生文件夹选择框实际打开并取消，无异常");
            var fixtures = new[] { "真实票_2025-07_wps_1.xlsx", "真实票_2026-04_excel_5.xlsx" }.Select(n => Path.Combine(fixtureDirectory, n)).ToArray();
            var originals = fixtures.Select(Hash).ToArray();
            var lockedFixture = Path.Combine(output, "locked-" + Guid.NewGuid().ToString("N") + ".xlsx");
            File.Copy(fixtures[0], lockedFixture);
            var lockVm = new FinanceViewModel(window);
            using (var readLock = new FileStream(lockedFixture, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                await lockVm.ImportAsync([lockedFixture]);
            Check(lockVm.Reimbursements.Any(r => r.CanOperate), "共享读写占用的报销单可正常导入");
            await lockVm.ShutdownAsync();
            var exclusiveVm = new FinanceViewModel(window);
            using (var exclusive = new FileStream(lockedFixture, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                await exclusiveVm.ImportAsync([lockedFixture]);
            Check(exclusiveVm.Reimbursements.Any(r => r.Status == "不合规" && !r.CanOperate && r.ReviewDetail.Contains("文件被其它程序占用")), "独占锁明确提示文件占用，不判识别失败");
            await exclusiveVm.ImportAsync([lockedFixture]);
            Check(exclusiveVm.Reimbursements.Any(r => r.CanOperate), "解除占用后可重新导入");
            await exclusiveVm.ShutdownAsync();
            Check(File.Exists(lockedFixture) && Hash(lockedFixture) == originals[0], "导入、重试、任务清理后源xlsx仍存在且SHA256不变");
            await vm.ImportAsync([fixtures[0]]);
            Check(vm.Reimbursements.Count == 1 && vm.Reimbursements[0].PdfCount > 0, "导入即完成PDF提取及张数统计");
            var firstPdf = vm.Reimbursements[0].ExtractedPdfs![0];
            var firstHash = Hash(firstPdf.Path);
            await vm.ImportAsync([fixtures[1]]);
            Check(vm.Reimbursements.Count == 2 && Hash(firstPdf.Path) == firstHash, "第二份报销单不覆盖第一份PDF缓存");
            Check(vm.Reimbursements.SelectMany(r => r.ExtractedPdfs!).Select(f => f.Path).Distinct().Count() == vm.TotalPdfCount, "所有报销单附件缓存路径独立");
            await vm.ImportAsync([fixtures[0]]);
            Check(vm.Reimbursements.Count == 2, "重复导入跳过已导入文件");
            foreach (var row in vm.Reimbursements) row.IsSelected = true;
            Check(vm.ExportSelectedCommand.CanExecute(null) && vm.PrintSelectedCommand.CanExecute(null), "未识别报销单可导出和打印");
            Check(vm.SelectionSummary.Contains("已选 2 份"), "勾选统计实时更新");
            List<FinanceReimbursementRow>? printRows = null;
            var printVm = new FinanceViewModel(window);
            printVm.PrintDialogRequested += (rows, _) => printRows = rows;
            printVm.Reimbursements.Add(vm.Reimbursements[0]);
            printVm.PrintSelectedCommand.Execute(null);
            await printVm.ShutdownAsync();
            Check(printRows?.Count == 1 && printRows[0] == vm.Reimbursements[0], "批量打印设置只包含已勾选的报销单");
            var export = Path.Combine(output, "export-" + Guid.NewGuid().ToString("N"));
            await vm.ExportRowsToAsync(vm.Reimbursements.ToList(), export);
            var pdfs = Directory.GetFiles(export, "*.pdf", SearchOption.AllDirectories);
            Check(pdfs.Length == vm.TotalPdfCount, "未识别整批导出PDF数量正确");
            Check(pdfs.All(p => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p), @"^\d{2,}_.+_.+_(?:\d+\.\d{2}|未知金额)\.pdf$")), "批量PDF名称含序号、号码、销方和两位小数金额");
            Check(pdfs.Select(Hash).Order().SequenceEqual(vm.Reimbursements.SelectMany(r => r.ExtractedPdfs!).Select(f => f.Sha256).Order()), "导出全部PDF的SHA256与提取原件一致");
            await vm.ExportRowsToAsync([vm.Reimbursements[0]], export);
            Check(Directory.GetDirectories(export).Length == 3, "再次导出同名报销单使用独立目录");
            Check(vm.Reimbursements[0].IsRecognized, "真实报销单内嵌PDF完成识别");
            vm.SelectedReimbursement = vm.Reimbursements[0];
            var singleInvoice = vm.Invoices[0];
            var singleName = FinanceViewModel.InvoiceExportName(singleInvoice);
            Check(singleName == Path.GetFileName(pdfs[0]) || pdfs.Any(p => Path.GetFileName(p) == singleName), "单票与批量使用同一命名规则");
            var singleTarget = Path.Combine(output, "单票导出.pdf");
            await vm.ExportInvoiceToAsync(singleInvoice, singleTarget);
            Check(Hash(singleTarget) == Hash(singleInvoice.PdfPath!), "单张发票导出只复制该PDF，SHA256一致");
            var exportHash = Hash(singleTarget);
            var originalPdfHash = singleInvoice.PdfSha256;
            singleInvoice.PdfSha256 = "tampered";
            bool rejected = false;
            try { await vm.ExportInvoiceToAsync(singleInvoice, singleTarget); }
            catch (InvalidDataException) { rejected = true; }
            singleInvoice.PdfSha256 = originalPdfHash;
            Check(rejected && Hash(singleTarget) == exportHash, "单票缓存校验失败保留既有目标文件");
            FinanceInvoiceRow? printedInvoice = null;
            printVm.InvoicePrintRequested += row => printedInvoice = row;
            printVm.PrintInvoiceCommand.Execute(singleInvoice);
            Check(printedInvoice == singleInvoice, "单票打印设置事件只携带该发票");
            var sawPrintDialog = false;
            var printTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            printTimer.Tick += (_, _) =>
            {
                var dialog = Application.Current.Windows.OfType<Views.PrintDialogWindow>().FirstOrDefault(w => w.IsVisible);
                if (dialog == null) return;
                var summary = (System.Windows.Controls.TextBlock)dialog.FindName("SummaryText");
                sawPrintDialog = summary.Text.Contains("打印单张发票 PDF") && summary.Text.Contains(singleInvoice.Number);
                dialog.Close(); printTimer.Stop();
            };
            printTimer.Start();
            try { vm.PrintInvoiceCommand.Execute(singleInvoice); } finally { printTimer.Stop(); }
            Check(sawPrintDialog, "单票打印实际打开确认框，取消后不提交打印");
            var failedInvoice = FinanceInvoiceRow.Fail(1, new ImportProblem("识别失败票.pdf", "模拟识别失败", singleInvoice.PdfPath));
            failedInvoice.PdfSha256 = originalPdfHash;
            var failedExport = Path.Combine(output, "识别失败票原件.pdf");
            await vm.ExportInvoiceToAsync(failedInvoice, failedExport);
            Check(Hash(failedExport) == originalPdfHash, "识别失败发票仍可单独导出PDF原件");
            var canceledImport = vm.ImportAsync([fixtures[1]]);
            vm.CancelCommand.Execute(null); await canceledImport;
            var canceledVm = new FinanceViewModel(window);
            var running = canceledVm.ImportAsync([fixtures[0]]);
            canceledVm.CancelCommand.Execute(null); await running;
            Check(!canceledVm.IsBusy && canceledVm.Status.Contains("取消") && canceledVm.Reimbursements.Count == 0, "取消扫描后停止流程，不报成功、不追加记录");
            await canceledVm.ShutdownAsync();
            Check(fixtures.Select(Hash).SequenceEqual(originals), "原始报销单保持只读");
            var bonus = new BonusCalculatorViewModel { Salary = 0m, Insurance = 0m, SpecialDeduction = 0m, Bonus = 50000m };
            Check(bonus.Plan!.TaxMerge == 0m, "工资未用完扣除额抵扣并入奖金");
            bonus.Bonus = 0m;
            Check(!bonus.MergeIsBetter && !bonus.SeparateIsBetter && bonus.Recommendation.Contains("相同"), "两方案相同不错误推荐某一方案");
            bonus.Salary = -1m; Check(!bonus.ResultsAvailable, "负金额不展示有效结论");
            bonus.Salary = decimal.MaxValue; bonus.Bonus = decimal.MaxValue;
            Check(!bonus.ResultsAvailable, "金额溢出显示输入提示而不崩溃");
        }
        finally { window.Close(); hidden.Close(); await vm.ShutdownAsync(); }
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void CloseNativeDialogAfterOpening(Window owner, Action open)
    {
        var thread = GetCurrentThreadId();
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        var found = false; var correctOwner = false;
        using var timer = new System.Threading.Timer(_ => EnumThreadWindows(thread, (handle, _) =>
        {
            var name = new StringBuilder(256); GetClassName(handle, name, name.Capacity);
            if (name.ToString() == "#32770" && IsWindowVisible(handle))
            {
                correctOwner = GetWindow(handle, 4) == ownerHandle;
                found = true; PostMessage(handle, 0x0010, 0, 0);
            }
            return true;
        }, 0), null, 500, 200);
        open();
        if (!found || !correctOwner) throw new InvalidOperationException("原生选择框未打开或Owner错误");
    }
    private delegate bool EnumWindow(nint handle, nint param);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint id, EnumWindow callback, nint param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint handle, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint handle, uint command);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint handle, uint message, nint wParam, nint lParam);
}
