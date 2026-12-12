using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace Reimbursement.Desktop.Checks;

// 财务专用自检：验证新窗口 XAML 可正常实例化/布局，并核对年终奖测算数值与盲区判定。
// 数值样例与 Worker EngineChecks 同源（工资 30 万 / 三险一金 3.6 万 / 专项附加 2.4 万 / 奖金 5 万）。
// capture=true 时灌入合成数据并截图各窗口，便于人工验收界面。
internal static class FinanceChecks
{
    internal static string Run(bool capture)
    {
        // 1) 年终奖两方案数值核对
        var bvm = new BonusCalculatorViewModel();
        if (bvm.Plan is not { } p) throw new InvalidOperationException("年终奖测算未生成结果");
        if (p.TaxMerge != 29080m) throw new InvalidOperationException($"方案A税额不符：{p.TaxMerge}（应为 29080）");
        if (p.TaxSeparate != 23870m) throw new InvalidOperationException($"方案B税额不符：{p.TaxSeparate}（应为 23870）");
        if (p.TaxSaving != 5210m) throw new InvalidOperationException($"节税金额不符：{p.TaxSaving}（应为 5210）");
        if (p.BetterMerge) throw new InvalidOperationException("应为方案 B 更优");

        // 2) 盲区判定：38566.67 落入盲区，建议 36000
        bvm.Bonus = 38566.67m;
        if (!bvm.Plan.InBlindZone) throw new InvalidOperationException("38566.67 应落入盲区");
        if (bvm.Plan.SuggestedBonus != 36000m) throw new InvalidOperationException($"盲区建议值不符：{bvm.Plan.SuggestedBonus}（应为 36000）");
        bvm.Bonus = 38566.68m;
        if (bvm.Plan.InBlindZone) throw new InvalidOperationException("38566.68 不应落入盲区");

        // 3) 总包拆分：最优解不劣于任何一档（拆分表已枚举 25 档，最优税额应为表中最小值）
        bvm.Total = 500000m;
        if (bvm.Split is not { } s) throw new InvalidOperationException("总包拆分未生成结果");
        if (bvm.SplitRows.Count != 25) throw new InvalidOperationException($"拆分明细应为 25 档，实际 {bvm.SplitRows.Count}");
        var minTax = bvm.SplitRows.Min(r => decimal.Parse(r.Tax, CultureInfo.InvariantCulture));
        if (Math.Abs(s.OptimalTax - minTax) > 0.01m) throw new InvalidOperationException($"最优税额 {s.OptimalTax} 与明细表最小值 {minTax} 不一致");
        if (Math.Abs(s.OptimalNet - (500000m - 36000m - s.OptimalTax)) > 0.01m) throw new InvalidOperationException("税后到手计算不符");

        // 3.5) 发票明细表取数核对：税率 / 税额 / 价税合计来自识别结果的聚合逻辑（合成发票，不依赖 OCR）
        InvoiceItem[] Items(params (string name, decimal amt, decimal? tax, string rate)[] xs)
            => xs.Select(x => new InvoiceItem(x.name, x.amt, x.tax, x.rate, 1, 0, 0, 0, 0)).ToArray();
        var invSingle = new Invoice("p.pdf", "origin", "hash", "INV-1", "2026-07-01", "2026-07", "识别", "住宿费", 113m, "测试公司", 1, "",
            Recognition: new InvoiceRecognitionInfo("增值税电子普通发票", "", "v1", "tesseract", Items(("住宿费", 100m, 13m, "13%"))));
        if (FinanceViewModel.SummarizeTaxRate(invSingle) != "13%") throw new InvalidOperationException("单档税率应显示 13%");
        if (FinanceViewModel.SummarizeTaxAmount(invSingle) != 13m.ToString("N2")) throw new InvalidOperationException("单档税额合计应为 13.00");
        var row = FinanceInvoiceRow.Success(1, invSingle);
        if (row.Kind != "普票" || row.AmountText != 113m.ToString("N2") || row.TaxRate != "13%" || row.TaxAmountText != 13m.ToString("N2"))
            throw new InvalidOperationException($"明细行取数错误：价税合计={row.AmountText} 税率={row.TaxRate} 税额={row.TaxAmountText}");

        var invMulti = invSingle with { Recognition = new InvoiceRecognitionInfo("增值税电子普通发票", "", "v1", "tesseract", Items(("a", 100m, 13m, "13%"), ("b", 50m, 4.5m, "9%"))) };
        if (FinanceViewModel.SummarizeTaxRate(invMulti) != "13% / 9%") throw new InvalidOperationException("多档税率应显示「多档」");
        if (FinanceViewModel.SummarizeTaxAmount(invMulti) != 17.5m.ToString("N2")) throw new InvalidOperationException("多档税额合计应为 17.50");

        var invEmpty = invSingle with { Recognition = new InvoiceRecognitionInfo("增值税电子普通发票", "", "v1", "tesseract", []) };
        if (FinanceViewModel.SummarizeTaxRate(invEmpty) != "—" || FinanceViewModel.SummarizeTaxAmount(invEmpty) != "—")
            throw new InvalidOperationException("无明细时税率/税额应为 —");

        if (FinanceInvoiceRow.ShortKind("电子增值税专用发票") != "专票" || FinanceInvoiceRow.ShortKind("铁路电子客票") != "铁路" || FinanceInvoiceRow.ShortKind("未知票种") != "其他") throw new InvalidOperationException("票种简称映射不正确");

        // 4) 窗口 XAML 实例化（捕获符号名/资源/绑定加载错误）
        var size = new Size(1440, 900);
        var finance = new Views.FinanceWindow();
        finance.Show(); finance.Measure(size); finance.Arrange(new Rect(0, 0, size.Width, size.Height)); finance.UpdateLayout();
        var bonus = new Views.BonusCalculatorWindow();
        bonus.Show(); bonus.Measure(size); bonus.Arrange(new Rect(0, 0, size.Width, size.Height)); bonus.UpdateLayout();
        var print = new Views.PrintDialogWindow("自检：0 份报销单、0 张发票");
        print.Show(); print.UpdateLayout();
        var preview = new Views.PdfPreviewWindow(FinanceInvoiceRow.Unknown(1, "self-check.pdf"));
        preview.Show(); preview.UpdateLayout();

        // 4.5) 截图（仅 --capture）：往财务窗口灌合成数据，走真实 LoadDetail 填充明细表后截图
        if (((FinanceViewModel)finance.DataContext).DialogOwner != finance) throw new InvalidOperationException("财务对话框必须属于当前财务窗口");

        // 4.1) UI 优化：左侧列表移除「PDF数/截图数」列（移至行展开区顶部），原「状态」列改为「形态」；保留「总应付」
        var rGrid = (DataGrid)finance.FindName("ReimbursementGrid");
        if (rGrid == null) throw new InvalidOperationException("左侧报销单列表应命名为 ReimbursementGrid");
        var headers = rGrid.Columns.Select(c => (c.Header as string) ?? "").ToList();
        if (headers.Contains("PDF数")) throw new InvalidOperationException("「PDF数」列应已移至行展开区，列表中不应再存在");
        if (headers.Contains("截图数")) throw new InvalidOperationException("「截图数」列应已移至行展开区，列表中不应再存在");
        if (headers.Contains("形态")) throw new InvalidOperationException("形态应在行展开区显示");
        if (headers.Contains("本文件应付") || !headers.Contains("合规结果")) throw new InvalidOperationException("左侧显示合规结果，金额移至展开区");
        // 金额文本用当前文化格式化（ToString("N2") 可能含千分位，如 1,147.00），与绑定属性口径一致
        string N(decimal v) => v.ToString("N2");
        // 含差异的合成行：有票 220 / 替票 1147 / 无票 100 / 作废替票 1047 / 总应付 320，1 条差异、2 张截图
        var sumRow = new FinanceReimbursementRow
        {
            FileName = "test.xlsx", CanOperate = true, ShotCount = 2,
            Source = new("test.xlsx", "test.xlsx", [], HasInvoiced: true, HasNoInvoice: true),
            NoInvoiceMeta = [],
            ExtractedPdfs = [new("a.pdf", "", [], Kind: FinanceFileKinds.Invoice), new("b.pdf", "", [], Kind: FinanceFileKinds.Substitute),
                new("1.png", "", [], Kind: FinanceFileKinds.Shot), new("2.png", "", [], Kind: FinanceFileKinds.Shot)],
            Summary = new FinanceSummary(220m, 1147m, 100m, 1047m, 320m,
                [new FinanceDiscrepancy("新开票", 150m, 1147m, -997m)], []),
        };
        if (sumRow.ShotCountText != "2" || sumRow.InvoiceCountText != "1" || sumRow.SubstituteCountText != "1" || sumRow.FormLabel != "有票+替票+无票") throw new InvalidOperationException($"截图数文本应为 2，实际 {sumRow.ShotCountText}");
        if (sumRow.TotalPayableText != N(320m)) throw new InvalidOperationException($"总应付文本应为 {N(320m)}，实际 {sumRow.TotalPayableText}");
        if (sumRow.InvoicedText != N(220m) || sumRow.SubstituteText != N(1147m) || sumRow.NoInvoiceText != N(100m) || sumRow.VoidSubstituteText != N(1047m))
            throw new InvalidOperationException($"展开金额文本不符：有票={sumRow.InvoicedText} 替票={sumRow.SubstituteText} 无票={sumRow.NoInvoiceText} 作废替票={sumRow.VoidSubstituteText}");
        if (!sumRow.HasDiscrepancy) throw new InvalidOperationException("含差异时 HasDiscrepancy 应为 true");
        // 纯无票行：有票/替票/作废替票为 —，无票与总应付有值
        var noOnlyRow = new FinanceReimbursementRow
        {
            FileName = "no.xlsx", CanOperate = true,
            Source = new("no.xlsx", "no.xlsx", [], HasNoInvoice: true), NoInvoiceMeta = [],
            Summary = new FinanceSummary(0m, 0m, 100m, 0m, null, [], [], Partial: true),
        };
        if (noOnlyRow.InvoicedText != "—" || noOnlyRow.SubstituteText != "—" || noOnlyRow.VoidSubstituteText != "—")
            throw new InvalidOperationException($"纯无票时有票/替票/作废替票应为 —：有票={noOnlyRow.InvoicedText} 替票={noOnlyRow.SubstituteText} 作废={noOnlyRow.VoidSubstituteText}");
        if (noOnlyRow.NoInvoiceText != N(100m) || noOnlyRow.TotalPayableText != "—")
            throw new InvalidOperationException($"纯无票无票/总应付文本不符：无票={noOnlyRow.NoInvoiceText} 总应付={noOnlyRow.TotalPayableText}");

        // 4.2) Task 5：右侧标签页显隐 + 无票截图明细（合成数据，不依赖 worker）
        // 形态合成行工厂：Source 标注 HasInvoiced/HasNoInvoice，可选提取文件与无票元数据
        static FinanceReimbursementRow MorphRow(bool invoiced, bool noInvoice, List<DiscoveredFile>? files = null, List<NoInvoicePayment>? meta = null)
            => new()
            {
                FileName = "m.xlsx", CanOperate = true, IsRecognized = true,
                Source = new DiscoveredFile("m.xlsx", "m.xlsx", [], HasInvoiced: invoiced, HasNoInvoice: noInvoice),
                ExtractedPdfs = files, NoInvoiceMeta = meta,
            };
        var fvm5 = new FinanceViewModel();
        // 纯有票：只显示发票页签，截图明细为空
        fvm5.SelectedReimbursement = MorphRow(true, false, [new DiscoveredFile("a.pdf", "m.xlsx", [], "H1", Kind: FinanceFileKinds.Invoice)]);
        if (!fvm5.ShowInvoiceTab || fvm5.ShowShotTab || fvm5.ShowSubstituteTab) throw new InvalidOperationException("纯有票应只显示发票页签");
        if (fvm5.Shots.Count != 0) throw new InvalidOperationException("纯有票截图明细应为空");
        // 纯无票：2 张截图 hash 均匹配 → 只显示截图页签，明细 2 行且首行已验证
        var shotsNo = new List<DiscoveredFile>
        {
            new("s1.png", "m.xlsx", [], "SHOT1", Kind: FinanceFileKinds.Shot),
            new("s2.png", "m.xlsx", [], "SHOT2", Kind: FinanceFileKinds.Shot),
        };
        var metaNo = new List<NoInvoicePayment>
        {
            new("s1.png", "SHOT1", "2026-07-01", "差旅费", 60m, true),
            new("s2.png", "SHOT2", "2026-07-02", "办公费", 40m, true),
        };
        fvm5.SelectedReimbursement = MorphRow(false, true, shotsNo, metaNo);
        if (fvm5.ShowInvoiceTab || !fvm5.ShowShotTab || fvm5.ShowSubstituteTab) throw new InvalidOperationException("纯无票应只显示截图页签");
        if (fvm5.Shots.Count != 2) throw new InvalidOperationException($"纯无票截图明细应为 2 行，实际 {fvm5.Shots.Count}");
        if (fvm5.Shots[0].Status != "已匹配" || fvm5.Shots[0].AmountText != 60m.ToString("N2"))
            throw new InvalidOperationException($"纯无票首行截图状态/金额不符：{fvm5.Shots[0].Status} {fvm5.Shots[0].AmountText}");
        // 两者都有：1 PDF + 1 截图，截图 hash 与 meta 不匹配 → 双页签，截图标记异常
        var bothFiles = new List<DiscoveredFile>
        {
            new("a.pdf", "m.xlsx", [], "H1", Kind: FinanceFileKinds.Invoice),
            new("s1.png", "m.xlsx", [], "SHOT1", Kind: FinanceFileKinds.Shot),
            new("b.pdf", "m.xlsx", [], "H2", Kind: FinanceFileKinds.Substitute),
        };
        var bothMeta = new List<NoInvoicePayment> { new("s1.png", "HASH-X", "2026-07-03", "餐饮费", 88m, true) };
        fvm5.SelectedReimbursement = MorphRow(true, true, bothFiles, bothMeta);
        if (!fvm5.ShowInvoiceTab || !fvm5.ShowSubstituteTab || !fvm5.ShowShotTab ||
            fvm5.Invoices.Single().PdfPath != "a.pdf" || fvm5.Substitutes.Single().PdfPath != "b.pdf")
            throw new InvalidOperationException("三类凭证应进入各自的明细页签");
        if (fvm5.Shots.Count != 1 || fvm5.Shots[0].Status != "未关联付款记录" || !fvm5.Shots[0].IsSuspicious)
            throw new InvalidOperationException($"未关联截图只应显示一行：{fvm5.Shots[0].Status}");

        // 4.3) Task 6：打印管线 CollectPrintPages 纯函数——页面数量、顺序、范围过滤、截图排版（不实际打印）
        // 页数解析器用 fake，避免触碰真实 PDF；CollectPrintPages 只负责编排页面序列，不渲染、不打印
        Func<string, int> fakePages = p => p == "pdfB" ? 2 : 1;
        var t6pdfs = new List<string> { "pdfA", "pdfB" };
        var t6shots = new List<string> { "s1", "s2", "s3" };
        // 全部 + 单张一页：pdfA(1) + pdfB(2) + 3 截图 = 6 页，顺序 pdfA、pdfB×2、s1、s2、s3
        var all = PrintService.CollectPrintPages(t6pdfs, t6shots, new PrintOptions(Range: PrintRange.All, ShotLayout: ShotLayout.SinglePerPage), fakePages);
        if (all.Count != 6) throw new InvalidOperationException($"全部+单张一页应 6 页，实际 {all.Count}");
        if (all[0].PdfPath != "pdfA" || all[0].PdfPage != 0 || all[1].PdfPath != "pdfB" || all[1].PdfPage != 0 || all[2].PdfPath != "pdfB" || all[2].PdfPage != 1)
            throw new InvalidOperationException("发票页顺序或页号错误");
        if (!all[3].IsImage || all[3].ImagePaths![0] != "s1" || all[5].ImagePaths![0] != "s3")
            throw new InvalidOperationException("截图页顺序错误");
        // 仅发票：3 页且不含截图
        var inv = PrintService.CollectPrintPages(t6pdfs, t6shots, new PrintOptions(Range: PrintRange.InvoicesOnly), fakePages);
        if (inv.Count != 3) throw new InvalidOperationException($"仅发票应 3 页，实际 {inv.Count}");
        for (int i = 0; i < inv.Count; i++) if (inv[i].IsImage) throw new InvalidOperationException("仅发票范围不应含截图");
        List<List<DiscoveredFile>> printGroups =
        [[
            new("pdfA", "", [], Kind: FinanceFileKinds.Invoice),
            new("pdfB", "", [], Kind: FinanceFileKinds.Substitute),
            new("s1", "", [], Kind: FinanceFileKinds.Shot),
        ]];
        var invoicePages = PrintService.GroupedPages(printGroups, new PrintOptions(Range: PrintRange.InvoicesOnly), fakePages);
        var substitutePages = PrintService.GroupedPages(printGroups, new PrintOptions(Range: PrintRange.SubstitutesOnly), fakePages);
        if (invoicePages.Count != 1 || invoicePages[0].PdfPath != "pdfA" || substitutePages.Count != 2 ||
            substitutePages.Any(page => page.PdfPath != "pdfB" || page.IsImage))
            throw new InvalidOperationException("仅发票与仅替票应按各自 PDF 编排");
        var substituteDialog = new Views.PrintDialogWindow("自检：仅替票", presetRange: PrintRange.SubstitutesOnly);
        var rangeBox = (ComboBox)substituteDialog.FindName("RangeBox");
        if (rangeBox.IsEnabled || rangeBox.SelectedItem is not ComboBoxItem { Tag: PrintRange.SubstitutesOnly })
            throw new InvalidOperationException("仅替票的打印对话框应锁定正确范围");
        substituteDialog.Close();
        // 仅截图 + 两图一页：3 张 → 2 页（2 + 1）
        var sh = PrintService.CollectPrintPages(t6pdfs, t6shots, new PrintOptions(Range: PrintRange.ShotsOnly, ShotLayout: ShotLayout.TwoPerPage), fakePages);
        if (sh.Count != 2 || sh[0].ImagePaths!.Count != 2 || sh[1].ImagePaths!.Count != 1)
            throw new InvalidOperationException($"两图一页应 2 页(2+1)，实际 {sh.Count}");
        // 纯无票单（无 PDF）+ 全部：只输出截图 3 页
        var noInv = PrintService.CollectPrintPages([], t6shots, new PrintOptions(), fakePages);
        if (noInv.Count != 3) throw new InvalidOperationException($"纯无票全部应 3 页，实际 {noInv.Count}");
        for (int i = 0; i < noInv.Count; i++) if (!noInv[i].IsImage) throw new InvalidOperationException("纯无票不应含发票页");

        // 4.4) Task 7：截图导出纯函数——CollectShots 按 Kind 过滤截图、保持顺序；ShotSuggestedName 生成建议文件名
        var t7inv = new DiscoveredFile(@"C:\tmp\a.pdf", "test", [], "", Kind: FinanceFileKinds.Invoice);
        var t7shot1 = new DiscoveredFile(@"C:\tmp\s1.png", "test", [], "HASH1", Kind: FinanceFileKinds.Shot);
        var t7shot2 = new DiscoveredFile(@"C:\tmp\s2.jpg", "test", [], "HASH2", Kind: FinanceFileKinds.Shot);
        var t7sub = new DiscoveredFile(@"C:\tmp\b.pdf", "test", [], "", Kind: FinanceFileKinds.Substitute);
        var t7collected = FinanceViewModel.CollectShots(new[] { t7inv, t7shot1, t7sub, t7shot2 });
        if (t7collected.Count != 2) throw new InvalidOperationException($"CollectShots 应 2 张截图，实际 {t7collected.Count}");
        if (t7collected[0].sourcePath != @"C:\tmp\s1.png") throw new InvalidOperationException("CollectShots 顺序错误");
        if (t7collected[0].sha256 != "HASH1") throw new InvalidOperationException("CollectShots sha256 丢失");
        if (t7collected.Any(c => c.sourcePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("CollectShots 不应混入发票/替票 PDF");
        var t7name = FinanceViewModel.ShotSuggestedName(3, "交通票据", 60m, @"C:\tmp\s1.png");
        if (t7name != "3_交通票据_60.00.png" ||
            FinanceViewModel.ShotSuggestedName(1, null, null, "s1.jpg") != "1_未知类别_未知金额.jpg")
            throw new InvalidOperationException($"截图导出文件名错误：{t7name}");

        // 有空白工作表时，形态只显示实际凭证；替票可以单独存在。
        var onlySubstitute = MorphRow(true, true, [new("s.pdf", "", [], Kind: FinanceFileKinds.Substitute)]);
        if (onlySubstitute.FormLabel != "替票" || MorphRow(true, true, []).FormLabel != "—")
            throw new InvalidOperationException("空工作表不能算作凭证形态");
        fvm5.SelectedReimbursement = onlySubstitute;
        if (fvm5.DetailTabIndex != 1 || fvm5.ShowInvoiceTab || fvm5.Substitutes.Count != 1)
            throw new InvalidOperationException("只有替票时应默认打开替票明细");
        // 导出子目录纯函数：目标目录/报销单名(去扩展+清洗非法字符)/类型文件夹(发票/截图)
        if (FinanceViewModel.BuildExportSubfolder(@"C:\out", "差旅.xlsx", "发票") != @"C:\out\差旅\发票")
            throw new InvalidOperationException("导出子目录拼接错误（发票）");
        if (FinanceViewModel.BuildExportSubfolder(@"C:\out", "a*b?.xlsx", "截图") != @"C:\out\a_b_\截图")
            throw new InvalidOperationException("导出子目录非法字符清洗错误（截图）");

        if (capture)
        {
            var fvm = (FinanceViewModel)finance.DataContext;
            // 三张发票：单档 13% / 多档 13%+9% / 铁路客票无税率税额（应显示 —）
            var inv1 = DemoInvoice("demo://1.pdf", "26369134056000279765", 113m, "增值税电子普通发票",
                [DemoItem("*住宿服务*住宿费", 100m, 13m, "13%")]);
            var inv2 = DemoInvoice("demo://2.pdf", "25329116804002796156", 226m, "增值税专用发票",
                [DemoItem("*办公用品*打印纸", 100m, 13m, "13%"), DemoItem("*信息技术服务*运维费", 100m, 9m, "9%")]);
            var inv3 = DemoInvoice("demo://3.pdf", "E1234567890", 220m, "铁路电子客票",
                [DemoItem("车票", 220m, null, "")]);
            var pdfs = new List<DiscoveredFile>
            {
                new("demo://1.pdf", "发票1.pdf", [], ""),
                new("demo://2.pdf", "发票2.pdf", [], ""),
                new("demo://3.pdf", "发票3.pdf", [], ""),
            };
            var row1 = new FinanceReimbursementRow
            {
                FileName = "差旅费报销单_2026-07.xlsx",
                PdfCount = 3, IsRecognized = true, CanOperate = true,
                Status = "已识别 3 张", StatusColor = "#6AD4CE",
                ExtractedPdfs = pdfs,
                RecognizedInvoices = [inv1, inv2, inv3],
                RecognizeErrors = [],
            };
            var row2 = new FinanceReimbursementRow
            {
                FileName = "业务招待费报销单_2026-07.xlsx",
                PdfCount = 0, CanOperate = true, Status = "合法", StatusColor = "#6AD4CE",
                ExtractedPdfs = [],
            };
            fvm.Reimbursements.Add(row1);
            fvm.Reimbursements.Add(row2);
            row1.IsSelected = true;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            finance.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            fvm.SelectedReimbursement = row1; // 触发 LoadDetail 填充右侧明细表
            finance.Width = 1600; // 截图加宽，让「价税合计」列完整显示
            finance.UpdateLayout();
            CaptureWindow(finance, "财务窗口-发票明细.png");

            CaptureWindow(bonus, "年终奖测算-两方案.png");
            bonus.Tabs.SelectedIndex = 1; // 切到「总包拆分」Tab
            bonus.UpdateLayout();
            // 等待 DataGrid 的延迟列宽计算与数据绑定完成再截图。
            bonus.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            bonus.UpdateLayout();
            if (bonus.SplitGrid.Columns.Any(c => c.ActualWidth < 40))
                throw new InvalidOperationException("拆分表列宽未正常布局");
            CaptureWindow(bonus, "年终奖测算-总包拆分.png");

            CaptureWindow(print, "打印对话框.png");
        }

        // 5) 启动页财务登录区：未登录时入口应禁用
        var model = new MainViewModel(true); model.LoadScenario("空列表");
        var startup = new Views.StartupWindow(model);
        startup.Show(); startup.UpdateLayout();
        var access = new Views.FinanceAccessWindow();
        access.Show(); access.UpdateLayout();
        var entries = (System.Windows.FrameworkElement)access.FindName("FinanceEntries");
        if (entries.IsEnabled) throw new InvalidOperationException("未登录时财务入口应禁用");
        if (capture) CaptureWindow(access, "财务入口-登录.png");
        if (FinanceSession.Login("yz", "wrong")) throw new InvalidOperationException("错误密码不能登录");
        if (!FinanceSession.Login("yz", "16204")) throw new InvalidOperationException("正确密码应登录");
        var authenticatedAccess = new Views.FinanceAccessWindow(); authenticatedAccess.Show(); authenticatedAccess.UpdateLayout();
        if (((FrameworkElement)authenticatedAccess.FindName("FinanceEntries")).Visibility != Visibility.Visible) throw new InvalidOperationException("本次运行已登录应直接展示功能选择");
        if (capture) CaptureWindow(authenticatedAccess, "财务入口-功能.png");
        authenticatedAccess.Close(); FinanceSession.Logout();


        // 6) 打印渲染管线：用 PdfPig 生成一张 A4 PDF，验证 PDFium 能在本进程加载并渲染（打印依赖的核心路径）。
        var smokePdf = Path.Combine(Path.GetTempPath(), "chengwei-print-smoke.pdf");
        try
        {
            var builder = new PdfDocumentBuilder();
            builder.AddPage(PageSize.A4);
            File.WriteAllBytes(smokePdf, builder.Build());
            if (Preview.GetPageCount(smokePdf) != 1) throw new InvalidOperationException("打印渲染自检：PDF 页数应为 1");
            using var bmp = Preview.RenderToBitmap(smokePdf, 0);
            if (bmp is null || bmp.Width <= 0 || bmp.Height <= 0) throw new InvalidOperationException("打印渲染自检：渲染位图为空");
            if (bmp.Height <= bmp.Width) throw new InvalidOperationException("打印渲染自检：A4 应为纵向");
            if (Math.Abs(bmp.Height - 2480) > 5) throw new InvalidOperationException($"打印渲染自检：长边像素不符（{bmp.Height}）");
        }
        finally { try { File.Delete(smokePdf); } catch { } }

        access.Close(); preview.Close(); print.Close(); bonus.Close(); finance.Close(); startup.Close();
        return "PASS 财务窗口 XAML 实例化、年终奖数值（29080/23870/5210）、盲区与总包拆分、发票明细税率/税额/价税合计取数、登录入口初始态、PDFium 打印渲染管线\n";
    }

    // 合成一张发票（用于截图展示与取数断言），Recognition.Items 携带税率/税额。
    private static Invoice DemoInvoice(string path, string number, decimal amount, string kind, InvoiceItem[] items)
        => new(path, "demo", "hash", number, "2026-07-15", "2026-07", "识别", "差旅费", amount,
            "合肥诚纬科技有限公司", 1, "",
            Recognition: new InvoiceRecognitionInfo(kind, "", "v1", "tesseract", items));

    private static InvoiceItem DemoItem(string name, decimal amt, decimal? tax, string rate)
        => new(name, amt, tax, rate, 1, 0, 0, 0, 0);

    // 截图窗口到 exe 同目录「界面截图」文件夹（与 StartupChecks 一致）。
    private static void CaptureWindow(Window w, string fileName)
    {
        w.UpdateLayout();
        var width = Math.Max(1, (int)w.ActualWidth);
        var height = Math.Max(1, (int)w.ActualHeight);
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(w);
        var folder = Path.Combine(AppContext.BaseDirectory, "界面截图");
        Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(folder, fileName));
        encoder.Save(file);
    }
}
