using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

// 可选的真实 Excel 夹具，普通开发机不依赖业务原件。
internal static class SettlementChecks
{
    public static async Task<string> RunAsync(string dir, bool capture = false)
    {
        var window=new Views.FinanceWindow();
        var finance=(FinanceViewModel)window.DataContext;
        var employee=new MainViewModel();
        var main = new MainWindow { ShowInTaskbar = false };
        var manual = main.Model;
        string path=Path.Combine(dir,"mixed-all.xlsx");
        string output=Directory.CreateDirectory(Path.Combine(dir,"combined-"+Guid.NewGuid().ToString("N"))).FullName;
        void Expect(bool ok,string cause){if(!ok)throw new InvalidDataException(cause);}
        try
        {
            await finance.ImportAsync([path]);
            var row=finance.Reimbursements.Single();
            finance.SelectedReimbursement=row;
            Expect(row.Status=="合规" && row.Summary?.TotalPayable==64 && finance.Invoices.Count==1 && finance.Substitutes.Count==1 && finance.Shots.Count==1,
                "财务导入与详情异常 "+row.ReviewDetail);
            var expected = new FinanceAmounts(24m, 27.15m, 51.15m, 40m, 0m, 12.85m, 64m);
            Expect(row.Summary?.AmountComparison == new FinanceAmountComparison(expected, expected) &&
                row.ComparisonRows.Count == 24 && row.ComparisonRows.All(cell => cell.Level == ""),
                "完整报销单的对账表应显示两页应付和一致的三行金额");
            window.Show();
            window.UpdateLayout();
            var tabs = (TabControl)window.FindName("DetailTabs");
            Expect(tabs.Items.Count == 3 && tabs.SelectedIndex == 0 &&
                tabs.Items.Cast<TabItem>().All(t => t.Visibility == Visibility.Visible), "混合单应显示三个可见页签");
            tabs.SetCurrentValue(TabControl.SelectedIndexProperty, 1);
            window.UpdateLayout();
            var substituteGrid = FindVisual<DataGrid>(tabs);
            Expect(substituteGrid?.Items.Count == 1 && substituteGrid.Items[0] == finance.Substitutes.Single() &&
                substituteGrid.Columns.Any(c => Equals(c.Header, "价税合计")), "替票页签应复用发票明细表格");
            var reimbursementGrid = (DataGrid)window.FindName("ReimbursementGrid");
            Expect(FindVisual<DataGridColumnHeader>(substituteGrid!)?.HorizontalContentAlignment == HorizontalAlignment.Center &&
                FindVisual<DataGridColumnHeader>(reimbursementGrid)?.HorizontalContentAlignment == HorizontalAlignment.Center,
                "财务报销单和凭证表表头应居中");
            window.Width = window.MinWidth;
            window.UpdateLayout();
            foreach (TabItem tab in tabs.Items)
            {
                var surface = (Border)tab.Template.FindName("TabSurface", tab);
                var bounds = surface.TransformToAncestor(tabs).TransformBounds(new Rect(surface.RenderSize));
                Expect(surface.CornerRadius.TopRight > 0 && bounds.Left >= 0 && bounds.Right <= tabs.ActualWidth + 1,
                    "最小窗宽下三个完整圆角页签应位于标签区");
            }
            Expect(reimbursementGrid.Columns.Sum(c => c.ActualWidth) <= reimbursementGrid.ActualWidth + 1 &&
                substituteGrid!.FrozenColumnCount == 1 && substituteGrid.Columns.Single(c => Equals(c.Header, "操作")).DisplayIndex == 0,
                "最小窗口应容纳左侧操作列并固定右侧操作列");
            var reimbursementRow = (DataGridRow)reimbursementGrid.ItemContainerGenerator.ContainerFromItem(row);
            var checkBox = FindVisual<CheckBox>(reimbursementRow)!;
            DataGridCell? checkCell = null;
            for (DependencyObject? parentVisual = checkBox; parentVisual != null; parentVisual = VisualTreeHelper.GetParent(parentVisual))
                if (parentVisual is DataGridCell found) { checkCell = found; break; }
            Expect(checkCell != null, "勾选框应在报销单单元格中");
            var boxBounds = checkBox.TransformToAncestor(checkCell!).TransformBounds(new Rect(checkBox.RenderSize));
            Expect(checkBox.ActualWidth >= 36 && boxBounds.Left >= 0 && boxBounds.Right <= checkCell!.ActualWidth,
                $"最小窗宽的勾选框必须完整处于单元格内（控件 {checkBox.ActualWidth}，单元格 {checkCell!.ActualWidth}，列宽 {checkCell.Column.ActualWidth}，范围 {boxBounds}）");
            var cell = FindVisual<DataGridCell>(reimbursementRow)!;
            void ClickRow()
            {
                cell.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseDownEvent });
                cell.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseUpEvent });
            }
            Expect(reimbursementRow.DetailsVisibility == Visibility.Visible, "选中报销单应展开");
            ClickRow();
            Expect(reimbursementRow.DetailsVisibility == Visibility.Collapsed, "再次点击同一行应收起");
            ClickRow();
            Expect(reimbursementRow.DetailsVisibility == Visibility.Visible, "再次点击应展开");
            finance.PreviewShotCommand.Execute(finance.Shots.Single());
            var preview=window.OwnedWindows.Cast<System.Windows.Window>().SingleOrDefault(w=>w.Title.StartsWith("付款截图"));
            Expect(preview is { IsVisible:true },"截图预览没有打开");
            preview!.Close();
            if(Environment.GetEnvironmentVariable("SETTLEMENT_TEST_VIRTUAL_PRINT")=="1")
            {
                string pdf=Path.Combine(output,"print.pdf");
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                int pages=await Task.Run(()=>Services.PrintService.PrintAsync([],[],"Microsoft Print to PDF",
                    new Services.PrintOptions(ShotLayout:Services.ShotLayout.TwoPerPage),null,timeout.Token,
                    groups:[row.ExtractedPdfs!],printFile:pdf));
                Expect(pages==3 && File.Exists(pdf) && Preview.GetPageCount(pdf)==3,"虚拟打印未生成三页凭证");
                string substitutePdf = Path.Combine(output, "print-substitutes.pdf");
                int substitutePages = await Task.Run(() => Services.PrintService.PrintAsync([], [], "Microsoft Print to PDF",
                    new Services.PrintOptions(Range: Services.PrintRange.SubstitutesOnly), null, timeout.Token,
                    groups: [row.ExtractedPdfs!], printFile: substitutePdf));
                Expect(substitutePages == 1 && File.Exists(substitutePdf) && Preview.GetPageCount(substitutePdf) == 1,
                    "仅替票虚拟打印应只生成一页");
            }
            var downloaded = await finance.ExportTogetherAsync([row],output);
            var parent=Directory.GetDirectories(output).Single();
            Expect(downloaded == (1, 1, 1) &&
                Directory.GetFiles(Path.Combine(parent,"发票")).Length == 1 &&
                Directory.GetFiles(Path.Combine(parent,"替票")).Length == 1 &&
                Directory.GetFiles(Path.Combine(parent,"截图")).Length == 1, "附件应下载至三个独立目录");
            var screenshotFile = Directory.GetFiles(Path.Combine(parent, "截图")).Single();
            var payment = row.NoInvoiceMeta!.Single();
            Expect(Path.GetFileNameWithoutExtension(screenshotFile) ==
                $"1_{payment.Category}_{payment.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}",
                "批量截图应按序号、消费类别、金额命名");
            var copy=Path.Combine(output,"copy.xlsx");
            File.Copy(path,copy);
            var temporary = Path.Combine(output, "~$报销单.xlsx");
            File.WriteAllText(temporary, "temporary");
            var archive = Path.Combine(output, "temp-only.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
                zip.CreateEntry("nested/~$报销单.xlsx");
            await finance.ImportAsync([copy, temporary, archive]);
            Expect(finance.Reimbursements.Count==2 && finance.Reimbursements.All(r=>r.Status=="合规"),"临时文件应排除，每份报销单独立判定");
            File.Copy(Path.Combine(dir, "mixed-invoiced-only.xlsx"), copy, overwrite: true);
            await finance.ImportAsync([copy]);
            Expect(finance.Reimbursements.Count == 2 && !finance.Reimbursements.Single(x => x.FileName == "copy.xlsx").HasNoInvoice,
                "同路径内容变化后应在原行重新校核");
            string repeatArchive = Path.Combine(output, "repeat.zip");
            void WriteArchive(string name, System.IO.Compression.ZipArchiveMode mode)
            {
                using var zip = System.IO.Compression.ZipFile.Open(repeatArchive, mode);
                if (mode == System.IO.Compression.ZipArchiveMode.Update) zip.GetEntry("nested/submitted.xlsx")?.Delete();
                zip.CreateEntryFromFile(Path.Combine(dir, name), "nested/submitted.xlsx");
            }
            WriteArchive("mixed-all.xlsx", System.IO.Compression.ZipArchiveMode.Create);
            await finance.ImportAsync([repeatArchive]);
            var previousArchiveRow = finance.Reimbursements.Last();
            await finance.ImportAsync([repeatArchive]);
            Expect(finance.Reimbursements.Count == 3 && ReferenceEquals(finance.Reimbursements.Last(), previousArchiveRow),
                "重复导入同一个 ZIP 及相同条目时只保留原行");
            WriteArchive("mixed-uninvoiced-only.xlsx", System.IO.Compression.ZipArchiveMode.Update);
            await finance.ImportAsync([repeatArchive]);
            Expect(finance.Reimbursements.Count == 3 && finance.Reimbursements.Last().HasNoInvoice && !finance.Reimbursements.Last().HasInvoiced,
                "同一个 ZIP 中的同名条目内容改动应替换旧结果");
            await finance.ImportAsync([Path.Combine(dir,"perturb-bad-pdf.xlsx"),Path.Combine(dir,"finance-total.xlsx")]);
            await finance.ImportAsync([Path.Combine(dir,"mixed-invoiced-only.xlsx"), Path.Combine(dir,"mixed-uninvoiced-only.xlsx")]);
            var invoiceOnly = finance.Reimbursements.Single(x => x.FileName == "mixed-invoiced-only.xlsx");
            var noInvoiceOnly = finance.Reimbursements.Single(x => x.FileName == "mixed-uninvoiced-only.xlsx");
            Expect(invoiceOnly.Status == "合规" && invoiceOnly.TotalPayableText == "—" && invoiceOnly.NoInvoiceText == "—",
                "仅已开票只核对正式票和替票 " + invoiceOnly.ReviewDetail);
            Expect(noInvoiceOnly.Status == "合规" && noInvoiceOnly.TotalPayableText == "—" && noInvoiceOnly.Summary?.NoInvoiceAmount == 40,
                "仅未开票只核对数量和总计 " + noInvoiceOnly.ReviewDetail);
            Expect(invoiceOnly.Summary?.AmountComparison?.Workbook.InvoicedPayable == 51.15m &&
                noInvoiceOnly.Summary?.AmountComparison?.Workbook.UnbilledPayable == 12.85m &&
                invoiceOnly.Summary.AmountComparison.Recomputed.InvoicedPayable == null &&
                noInvoiceOnly.Summary.AmountComparison.Recomputed.UnbilledPayable == null,
                "单页应从表内显示本页应付，财务重算应付保留未知");
            var disputedPath = Path.Combine(dir, "mapped-unbilled-payable-cent.xlsx");
            if (File.Exists(disputedPath))
            {
                await finance.ImportAsync([disputedPath]);
                var disputed = finance.Reimbursements.Single(x => x.FileName == Path.GetFileName(disputedPath));
                Expect(disputed.Status == "不合规" && disputed.Summary?.TotalPayable == null &&
                    disputed.Summary?.AmountComparison?.Recomputed.TotalPayable == 64m &&
                    disputed.ComparisonRows[6].Level == "Amount" && disputed.ComparisonRows[7].Level == "Total" &&
                    disputed.ComparisonRows[22].Text == "+0.01" && disputed.ComparisonRows[23].Text == "+0.01",
                    "一分钱差异应高亮对应分项及总应付，并保留重算依据");
                if (capture)
                {
                    window.Width = 1480;
                    finance.SelectedReimbursement = disputed;
                    reimbursementGrid.ScrollIntoView(disputed);
                    await window.Dispatcher.InvokeAsync(window.UpdateLayout, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    CaptureWindow(window, Path.Combine(output, "财务对账表.png"));
                    window.Width = window.MinWidth;
                }
            }
            if (capture)
            {
                var startup = new Views.StartupWindow(employee) { ShowInTaskbar = false };
                try
                {
                    startup.Show();
                    await startup.ValidateHistoryAsync(path);
                    var text = ((TextBlock)startup.FindName("ValidationLabel")).Text;
                    Expect(text.Contains("已开票    PDF 2 张 · ¥51.15") &&
                        text.Contains("未开票    截图 1 张 · ¥40.00") && text.Contains("总应付    ¥64.00"),
                        "继续整理摘要应显示三行张数和金额");
                    await startup.Dispatcher.InvokeAsync(startup.UpdateLayout, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    CaptureWindow(startup, Path.Combine(output, "历史校验摘要.png"));
                }
                finally { startup.Close(); }
            }
            noInvoiceOnly.IsSelected = true;
            Expect(finance.ExportShotsSelectedCommand.CanExecute(null) && finance.PrintShotsSelectedCommand.CanExecute(null) &&
                !finance.ExportSelectedCommand.CanExecute(null) && !finance.PrintInvoicesSelectedCommand.CanExecute(null) &&
                !finance.ExportSubstitutesSelectedCommand.CanExecute(null) && !finance.PrintSubstitutesSelectedCommand.CanExecute(null),
                "只有截图时应禁用发票和替票操作");
            noInvoiceOnly.IsSelected = false;
            row.IsSelected = true;
            Expect(finance.ExportSubstitutesSelectedCommand.CanExecute(null) && finance.PrintSubstitutesSelectedCommand.CanExecute(null),
                "混合单应启用仅替票操作");
            var substituteExport = Path.Combine(output, "substitutes-only");
            var substituteCount = await finance.ExportTogetherAsync([row], substituteExport, FinanceFileKinds.Substitute);
            Expect(substituteCount == (0, 1, 0) &&
                Directory.GetDirectories(Directory.GetDirectories(substituteExport).Single()).Select(Path.GetFileName).SequenceEqual(["替票"]),
                "仅替票导出应只有替票目录和文件");
            var shot = noInvoiceOnly.ExtractedPdfs!.Single(f => f.Kind == FinanceFileKinds.Shot);
            var repeatedShotRow = new FinanceReimbursementRow
            {
                FileName = "重复截图对象.xlsx",
                ExtractedPdfs = [shot, shot],
                NoInvoiceMeta = noInvoiceOnly.NoInvoiceMeta,
            };
            var repeatOutput = Path.Combine(output, "repeated-shots");
            var repeatCount = await finance.ExportTogetherAsync([repeatedShotRow], repeatOutput);
            Expect(repeatCount == (0, 0, 2) && Directory.GetFiles(repeatOutput, "*", SearchOption.AllDirectories).Length == 2,
                "重复内容的截图应按嵌入对象分别下载");
            var cancelOutput = Path.Combine(output, "cancel-download");
            var pendingDownload = finance.ExportRowsToAsync([row], cancelOutput);
            Expect(!finance.RemoveReimbursementCommand.CanExecute(row), "下载过程中应禁用移除");
            finance.CancelCommand.Execute(null);
            await pendingDownload;
            int retained = Directory.Exists(cancelOutput) ? Directory.GetFiles(cancelOutput, "*", SearchOption.AllDirectories).Length : 0;
            Expect(finance.Notice.Contains($"已写入 {retained} 个文件"), "取消下载应报告实际落盘文件数");
            finance.SelectedReimbursement = noInvoiceOnly;
            window.UpdateLayout();
            Expect(tabs.SelectedIndex == 2, $"仅未开票应自动切至截图页签，当前选中索引 {tabs.SelectedIndex}");
            var incomplete=finance.Reimbursements.Single(x=>x.FileName=="perturb-bad-pdf.xlsx");
            var discrepancy=finance.Reimbursements.Single(x=>x.FileName=="finance-total.xlsx");
            Expect(incomplete.Status == "不合规" && incomplete.HasReviewDetail && incomplete.TotalPayableText=="—" && incomplete.Summary?.TotalPayable==null &&
                incomplete.Summary?.PdfCount==2 && incomplete.Summary.RecognizedCount==1,"欠缺原件时仍给出确定应付");
            Expect(discrepancy.Status=="不合规" && discrepancy.TotalPayableText == "—" && discrepancy.ReviewDetail.Contains("F33 总计"),"存在差异时仍显示可付款金额");
            var mismatchedPath = Path.Combine(dir, "proto-dup-ole.xlsx");
            if (File.Exists(mismatchedPath))
            {
                await finance.ImportAsync([mismatchedPath]);
                var mismatched = finance.Reimbursements.Single(x => x.FileName == "proto-dup-ole.xlsx");
                finance.SelectedReimbursement = mismatched;
                Expect(mismatched.Status == "不合规" && mismatched.ReviewDetail.Contains("未关联付款记录") &&
                    mismatched.ReviewDetail.Contains("没有匹配的截图") && mismatched.Summary?.Discrepancies.Count == 0 &&
                    finance.Shots.Count == 3 && finance.Shots.All(x => x.IsSuspicious && x.CanPreview),
                    "数量和金额相同时截图不符仍应不合规，明细按实际截图显示");
            }
            await employee.ReadHistoryAsync(Path.Combine(dir,"lodging-capacity.xlsx"));
            Expect(employee.HistoryValidated && employee.NoInvoicePayments.Count==2 && employee.TotalPayableAmount==20,"纯无票历史 "+employee.Notice);
            main.Show();
            manual.ActivePurpose=InvoicePurposes.NoInvoice;
            manual.NoInvoiceFilterOverride=(_,_)=>Task.FromResult(new Services.Ocr.NoInvoiceImageGate.GateResult(new(),false,null));
            await manual.ImportAsync([employee.NoInvoicePayments[0].StoredPath]);
            Expect(manual.NoInvoicePayments.Count==1 && !manual.CanExport && manual.HasUnexportedContent,"OCR 不可用时未转人工核对 "+manual.Notice);
            var existing = manual.NoInvoicePayments.Single();
            Expect(existing.Category == "其他费用" && !existing.Confirmed && !existing.Prefilled &&
                existing.Date == DateTime.MinValue && existing.Amount == 0,
                "OCR 降级仅预填默认类别，日期金额留空，仍待人工确认");
            int ocrCalls = 0;
            manual.NoInvoiceFilterOverride = (_, _) =>
            {
                ocrCalls++;
                return Task.FromResult(new Services.Ocr.NoInvoiceImageGate.GateResult(new(), false, null));
            };
            string renamed = Path.Combine(output,"同图改名" + Path.GetExtension(existing.StoredPath));
            File.Copy(existing.StoredPath,renamed);
            await manual.ImportAsync([employee.NoInvoicePayments[0].StoredPath]);
            Expect(manual.ShowNoInvoiceDuplicateNotice && manual.NoInvoiceDuplicateNotice=="已跳过 1 张重复截图，未新增记录。",
                "无票页签应保留可见的查重结果");
            Expect(ocrCalls == 0 && ReferenceEquals(manual.NoInvoicePayments.Single(),existing) &&
                manual.Notice.Contains("已跳过 1 张重复截图"),"重复截图应在 OCR 前跳过并明确提示");
            await main.Dispatcher.InvokeAsync(main.UpdateLayout,System.Windows.Threading.DispatcherPriority.ContextIdle);
            var feedback = (System.Windows.Controls.TextBlock)main.FindName("NoInvoiceDuplicateFeedback");
            Expect(feedback.IsVisible && feedback.Text==manual.NoInvoiceDuplicateNotice,
                $"查重提示应显示在无票列表上方（{feedback.Visibility}，{feedback.Text}）");
            await manual.ImportAsync([renamed,employee.NoInvoicePayments[1].StoredPath]);
            Expect(ocrCalls == 1 && manual.NoInvoicePayments.Count == 2 && manual.NoInvoiceDuplicateNotice=="已跳过 1 张重复截图，本次新增 1 张。",
                "混合导入只对新截图做 OCR，且提示新增数量");
            var removable = finance.Reimbursements.Single(x => x.FileName == "copy.xlsx");
            removable.IsSelected = true;
            finance.SelectedReimbursement = removable;
            reimbursementGrid.ScrollIntoView(removable);
            window.UpdateLayout();
            var removableRow = (DataGridRow)reimbursementGrid.ItemContainerGenerator.ContainerFromItem(removable);
            var removeButton = FindVisual<Wpf.Ui.Controls.Button>(removableRow)!;
            Expect(removeButton.Command == finance.RemoveReimbursementCommand && removeButton.CommandParameter == removable,
                "行内删除图标应绑定当前报销单");
            int beforeRemoval = finance.Reimbursements.Count;
            removeButton.Command.Execute(removeButton.CommandParameter);
            Expect(finance.Reimbursements.Count == beforeRemoval - 1 && finance.SelectedReimbursement == null &&
                finance.Invoices.Count == 0 && !finance.Reimbursements.Contains(removable) && File.Exists(copy),
                "移除被选中的报销单应清除明细并保留原始文件");
            await finance.ImportAsync([copy]);
            Expect(finance.Reimbursements.Count == beforeRemoval && finance.Reimbursements.Any(x => x.FileName == "copy.xlsx"),
                "移除后应可以重新导入同一份报销单");
            var invalidFile = Path.Combine(output, "无法读取.xlsx");
            File.WriteAllText(invalidFile, "not a workbook");
            await finance.ImportAsync([invalidFile]);
            var failed = finance.Reimbursements.Single(x => x.FileName == "无法读取.xlsx");
            Expect(!failed.CanOperate && finance.RemoveReimbursementCommand.CanExecute(failed), "导入失败的行也应能移除");
            finance.RemoveReimbursementCommand.Execute(failed);
            Expect(!finance.Reimbursements.Contains(failed) && File.Exists(invalidFile), "移除失败行应保留源文件");
            var pendingImport = finance.ImportAsync([path]);
            var back = (System.Windows.Controls.Primitives.ButtonBase)window.FindName("FinanceBackButton");
            back.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await pendingImport;
            await window.Dispatcher.InvokeAsync(() => {}, System.Windows.Threading.DispatcherPriority.ContextIdle);
            var platform = Application.Current.Windows.OfType<Views.FinanceAccessWindow>().SingleOrDefault(w => w.IsVisible);
            Expect(!window.IsVisible && platform != null && !finance.IsBusy, "处理中返回应等待取消并关闭处理页");
            platform!.Close();
            return "PASS 财务报销单对账表、单页本文件应付、最小窗宽完整页签及居中表头\nPASS 财务重导替换、压缩包去重、异常统一不合规、紧凑操作列、取消计数与返回\nPASS 重复截图在 OCR 前跳过，重复与混合导入均提示实际结果\nPASS 财务凭证三个下载目录、仅替票、重复截图不覆盖、按凭证类型启用命令\nPASS 混合报销单直接识别、截图预览、临时文件过滤、单页合规、纯无票历史、OCR 降级人工核对\n";
        }
        finally
        {
            if (window.IsVisible) window.Close();
            manual.NewTask();
            main.Close();
            await employee.ShutdownAsync();
        }
    }

    private static void CaptureWindow(Window window, string path)
    {
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static T? FindVisual<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindVisual<T>(child) is T descendant) return descendant;
        }
        return null;
    }
}
