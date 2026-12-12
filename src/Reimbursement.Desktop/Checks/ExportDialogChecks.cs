using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Interop;

namespace Reimbursement.Desktop.Checks;
internal static class ExportDialogChecks
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr handle);

    public static async Task RunAsync(string history,string badFile,string output)
    {
        Directory.CreateDirectory(output);var log=new StringBuilder();
        void Write(string s){log.AppendLine(s);File.WriteAllText(Path.Combine(output,"dialogs.txt"),log.ToString());}
        void Assert(bool condition,string s){Write((condition?"PASS ":"FAIL ")+s);if(!condition)throw new InvalidOperationException(s);}
        var window=new MainWindow{Left=-20000,Top=-20000,ShowInTaskbar=false};var vm=window.Model;
        int errors=0,success=0,failures=0,progress=0,correctionPrompts=0;bool ownerLocked=false,cancelNextExport=false;var seen=new HashSet<Window>();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
        timer.Tick+=(_,_)=>
        {
            foreach(var child in Application.Current.Windows.Cast<Window>().Where(w=>w!=window&&w.IsVisible).ToArray())
            {
                if(!seen.Add(child))continue;
                if(child.Title=="读取与识别异常")errors++;
                if(child is Views.ExportCompletedWindow)success++;
                if(child.Title=="报销单导出失败")failures++;
                if (child.Title == "请先完成纠正") correctionPrompts++;
                if (child is Views.ExportProgressWindow)
                {
                    progress++;
                    ownerLocked = child.Owner == window && !IsWindowEnabled(new WindowInteropHelper(window).Handle);
                    if (cancelNextExport) vm.CancelCommand.Execute(null);
                }
                Write("SHOWN "+child.Title);
                child.UpdateLayout();
                if(child.ActualWidth>0&&child.ActualHeight>0)
                {
                    var bmp=new RenderTargetBitmap((int)child.ActualWidth,(int)child.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(child);
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var f=File.Create(Path.Combine(output,$"dialog-{seen.Count}.png"));png.Save(f);
                }
                if (child is not Views.ExportProgressWindow) child.Close();
            }
        };
        try
        {
            window.Show();timer.Start();await vm.ReadHistoryAsync(history);await vm.ImportAsync([badFile]);await Task.Delay(200);
            Assert(errors>0&&vm.Issues.Count>0,"实际窗口显示导入异常，问题票已禁选");
            var correctable = vm.Invoices.LastOrDefault(row => row.Purpose == InvoicePurposes.Monthly && row.Status == "识别失败");
            if (correctable is not null)
            {
                vm.SelectedInvoice = correctable;
                await vm.BeginCorrectionAsync();
                Assert(vm.IsCorrecting, "主窗口进入异常票纠正");
                var grid = (System.Windows.Controls.DataGrid)window.FindName("InvoiceGrid");
                var tabs = (System.Windows.Controls.TabControl)window.FindName("PurposeTabs");
                grid.SetCurrentValue(System.Windows.Controls.DataGrid.SelectedItemProperty,
                    vm.Invoices.First(row => row != correctable && row.Purpose == InvoicePurposes.Monthly));
                await Task.Delay(180);
                Assert(correctionPrompts == 1 && grid.SelectedItem == correctable, "尝试换行弹窗并保持当前行");
                tabs.SetCurrentValue(System.Windows.Controls.TabControl.SelectedIndexProperty, 2);
                await Task.Delay(180);
                Assert(correctionPrompts == 2 && tabs.SelectedIndex == 0, "尝试切页弹窗并保持当前页签");
                vm.ExportCommand.Execute(null);
                await Task.Delay(180);
                Assert(correctionPrompts == 3 && vm.IsCorrecting && progress == 0, "尝试导出弹窗且未开始导出");
                vm.CancelCorrection();
            }
            int oldErrors=errors;string target=Path.Combine(output,"exported.xlsx");window.ExportWithProgress(target,"all");await Task.Delay(250);
            Assert(File.Exists(target)&&vm.LastExportPath==target,"真实导出已核验并发布最终文件");
            Assert(progress == 1 && ownerLocked && IsWindowEnabled(new WindowInteropHelper(window).Handle), "导出模态框锁定主界面，完成后恢复操作");
            Assert(success==1,"实际显示一次导出成功窗口");Assert(errors==oldErrors,"实际成功导出后没有异常窗口");
            Assert(vm.LastExportSummary?.Contains($"¥{vm.TotalPayableAmount:N2}") == true, "成功提示显示本次导出应付金额");
            cancelNextExport = true;
            string cancelled = Path.Combine(output, "cancelled.xlsx");
            window.ExportWithProgress(cancelled, "all");
            cancelNextExport = false;
            Assert(!File.Exists(cancelled) && progress == 2 && success == 1 && IsWindowEnabled(new WindowInteropHelper(window).Handle),
                "取消导出不生成文件，主界面恢复操作");
            if (vm.NoInvoicePayments.Count == 1)
            {
                var worker = new Services.WorkerClient();
                foreach (var (mode, expected) in new[]
                {
                    ("invoiced", AmountMath.InvoicedPayable(vm.MonthlyAmount, vm.SubstituteAmount, vm.NoInvoiceAmount)),
                    ("uninvoiced", AmountMath.NoInvoicePayable(vm.SubstituteAmount, vm.NoInvoiceAmount))
                })
                {
                    string single = Path.Combine(output, mode + ".xlsx");
                    await vm.ExportAsync(single, mode);
                    var result = await worker.RunAsync(new("history", Path.Combine(output, mode + "-history"), File: single), CancellationToken.None);
                    Assert(result.Summary?.FilePayable == expected && vm.LastExportSummary?.Contains($"¥{expected:N2}") == true,
                        $"{mode} 单页应付 ¥{expected:N2}，完成提示与工作簿回读一致");
                }
                var screenshot = vm.NoInvoicePayments[0];
                var sourceHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(history)));
                string parked = screenshot.StoredPath + ".test-copy";
                File.Move(screenshot.StoredPath, parked);
                try
                {
                    string partial = Path.Combine(output, "missing-shot-excluded.xlsx");
                    await vm.ExportAsync(partial);
                    await Task.Delay(200);
                    Assert(File.Exists(partial) && !screenshot.IsIncluded && screenshot.StatusText.Contains("缺失") &&
                        vm.LastExportSummary?.Contains($"¥{vm.MonthlyAmount:N2}") == true, "缺失截图禁选，其他有效凭证仍正常导出");
                    var result = await worker.RunAsync(new("history", Path.Combine(output, "missing-shot-history"), File: partial), CancellationToken.None);
                    Assert(result.Summary?.TotalPayable == vm.MonthlyAmount && result.NoInvoicePayments?.Count == 0,
                        "缺失截图排除后的应付与工作簿回读一致");
                    Assert(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(history))) == sourceHash,
                        "历史报销单保持原样");
                }
                finally { File.Move(parked, screenshot.StoredPath); }

                await vm.ReadHistoryAsync(history);
                screenshot = vm.NoInvoicePayments.Single();
                File.AppendAllText(screenshot.StoredPath, "different screenshot bytes for regression check");
                string changed = Path.Combine(output, "changed-shot-excluded.xlsx");
                await vm.ExportAsync(changed);
                var changedResult = await worker.RunAsync(new("history", Path.Combine(output, "changed-shot-history"), File: changed), CancellationToken.None);
                Assert(changedResult.Summary?.TotalPayable == vm.MonthlyAmount && changedResult.NoInvoicePayments?.Count == 0 &&
                    !screenshot.IsIncluded && screenshot.StatusText.Contains("已变化"), "截图摘要不符时只排除此条且应付一致");
            }
            int priorSuccesses = success;
            vm.Settings.Office="unsupported";await vm.ExportAsync(Path.Combine(output,"failure.xlsx"));await Task.Delay(200);
            Assert(failures==1&&errors==oldErrors&&success==priorSuccesses,"导出失败单独显示本次原因，不弹旧异常列表、不误报成功");
        }
        finally
        {
            timer.Stop();foreach(var child in Application.Current.Windows.Cast<Window>().Where(w=>w.Owner==window).ToArray())child.Close();
            await vm.ShutdownAsync();typeof(MainWindow).GetField("_allowClose",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(window,true);window.Close();
        }
    }
}
