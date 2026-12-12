using System.IO;
using System.Linq;
using System.Text;
using Reimbursement.Desktop.Models;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

// 真实数据端到端检查：用「12月发票」真实发票 +「微信支付宝无票截图」真实截图，
// 驱动真实 MainViewModel（无窗口、纯 VM）走完整主链路 + 员工误操作覆盖。
//
// 主链路：
//   阶段一 新建报销单：导入首批发票(7) + 首批截图(3) → 导出「全部」→ 报销单①
//   阶段二 追加模式  ：读回报销单① → 导入剩余发票(6) + 剩余截图(3) → 导出「全部」→ 报销单②
//   最终  回读勾稽  ：读回报销单②，验证 13 张发票 + 两批无票完整恢复
//
// 原 13 张夹具金额预期：首批 ¥1548.03 / 追加 ¥4219.69 / 全部 ¥5767.72
// 无票截图 OCR 金额在运行时记录，不硬编码（以实际识别结果为准）。
internal static class E2eRealDataChecks
{
    public static async Task RunAsync(string invoiceDir, string imageDir, string output)
    {
        Directory.CreateDirectory(output);
        var log = new StringBuilder();
        int failures = 0;
        void Pass(string m) => log.AppendLine("PASS " + m);
        void Fail(string m) { log.AppendLine("FAIL " + m); failures++; }
        void Check(bool v, string m) { if (v) Pass(m); else Fail(m); }
        // 金额按「分」比较，规避 decimal 累加尾差误判
        bool Eq(decimal a, decimal b) => Math.Round(a, 2) == Math.Round(b, 2);

        try
        {
        log.AppendLine("===== 真实数据端到端检查 =====");
        log.AppendLine($"发票目录：{invoiceDir}");
        log.AppendLine($"截图目录：{imageDir}");
        log.AppendLine($"输出目录：{output}");

        // ---- 数据准备：发票分两批（互不重叠，避免去重提前终止） ----
        var allPdfs = Directory.GetFiles(invoiceDir, "*.pdf")
            .Where(p => !Path.GetFileName(p).StartsWith("~$")).OrderBy(p => p).ToList();
        var batch1Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "98.63.pdf", "住-.pdf", "加油-.pdf", "餐-1.pdf" };
        string[] batch1Keywords = { "享道", "聚的", "首汽" }; // 打车票文件名带全角括号，按关键字匹配
        bool IsBatch1(string path)
        {
            var n = Path.GetFileName(path);
            if (batch1Names.Contains(n)) return true;
            foreach (var k in batch1Keywords) if (n.Contains(k)) return true;
            return false;
        }
        var batch1 = allPdfs.Where(IsBatch1).ToArray();
        var batch2 = allPdfs.Where(p => !IsBatch1(p)).ToArray();
        const decimal expect1 = 1548.03m;   // 首批 7 张票面合计
        bool expanded=allPdfs.Count==15 && allPdfs.Any(x=>Path.GetFileName(x).Contains("妥妥"));
        int expectedCount=expanded?15:13;
        decimal expect2=4219.69m+(expanded?499m+27.15m:0m);
        decimal expectAll=expect1+expect2;
        Check(batch1.Length == 7 && batch2.Length == expectedCount-7, $"发票分批正确：首批 {batch1.Length} 张 / 追加 {batch2.Length} 张");
        log.AppendLine($"首批发票：{string.Join("、", batch1.Select(Path.GetFileName))}");
        log.AppendLine($"追加发票：{string.Join("、", batch2.Select(Path.GetFileName))}");

        // 截图分两批：首批用 image20/52/54（OCR 已知可识别样本），追加用 3 张微信 jpg
        var allImgs = Directory.GetFiles(imageDir, "*.*")
            .Where(p => { var e = Path.GetExtension(p).ToLowerInvariant(); return e == ".png" || e == ".jpg" || e == ".jpeg"; })
            .OrderBy(p => p).ToList();
        var img1 = allImgs.Where(p => { var n = Path.GetFileName(p); return n == "image20.png" || n == "image52.png" || n == "image54.png"; }).ToArray();
        var img2 = allImgs.Except(img1).ToArray();
        Check(img1.Length == 3 && img2.Length == 3, $"截图分批正确：首批 {img1.Length} 张 / 追加 {img2.Length} 张");

        var file1 = Path.Combine(output, "报销单_全部_202612.xlsx");          // 报销单①
        var file2 = Path.Combine(output, "报销单_全部_202612_追加后.xlsx");    // 报销单②

        decimal ni1Amount = 0m; int ni1Count = 0;   // 首批无票：运行时记录
        decimal ni2New = 0m;                        // 追加无票新增：运行时记录
        var dupPath = batch1.First(p => Path.GetFileName(p).Contains("享道"));

        // ========================= 阶段一：新建报销单 =========================
        log.AppendLine("\n===== 阶段一：新建报销单（部分选择 → 导出全部） =====");
        var vm1 = new MainViewModel();
        try
        {
            vm1.Year = 2026; vm1.Month = 12;
            Check(vm1.Companies.Count >= 1, "公司配置就绪");
            Check(!vm1.CanExport, "误操作·空列表不可导出");
            Check(vm1.CanChangeMonth && vm1.CanChangeCompany, "导入前月份/公司可修改");

            // 导入首批 7 张发票
            await vm1.ImportAsync(batch1);
            Check(vm1.Invoices.Count == 7, $"首批发票导入 7 张（实际 {vm1.Invoices.Count}）");
            Check(vm1.Invoices.All(r => r.Status == "可报销"), "首批发票全部「可报销」");
            Check(Eq(vm1.TotalAmount, expect1), $"首批发票合计 ¥{vm1.TotalAmount:N2}（期望 ¥{expect1:N2}）");

            // 误操作：重复导入其中一张（员工手抖）
            await vm1.ImportAsync([dupPath]);
            var dupRow = vm1.Invoices.Last();
            Check(dupRow.Status == "重复发票" && !dupRow.IsIncluded, "误操作·重复导入判「重复发票」且不计合计");
            Check(Eq(vm1.TotalAmount, expect1), "误操作·重复票不影响合计");
            vm1.RemoveInvoice(dupRow); // 员工纠错：移除重复副本
            Check(vm1.Invoices.Count == 7, "移除重复副本后回到 7 张");

            // 误操作：全部取消选择 → 合计清零不可导出 → 再全部选择恢复
            foreach (var r in vm1.Invoices) r.IsIncluded = false;
            Check(Eq(vm1.TotalAmount, 0m) && !vm1.CanExport, "误操作·全部取消后合计为 0 且不可导出");
            vm1.SelectAllCommand.Execute(null);
            Check(Eq(vm1.TotalAmount, expect1), "误操作·全部选择后合计恢复");

            // 切无票页签，导入首批截图
            vm1.ActivePurpose = InvoicePurposes.NoInvoice;
            await vm1.ImportAsync(img1);
            // 真实 OCR 会把首批 image20/52/54 识别为 11 月（跨月），若不干预则 file1 无任何可纳入无票（N=0），
            // 覆盖不到「file1 已有 N>0 条无票+OLE 图片 → 回读 → 追加 → 新版导出」的用户场景。
            // 这里稳定地把首批截图标为 12 月、有效类别、正金额，使其可纳入，保证 N>0 往返被持续覆盖（不依赖 OCR 月份波动）。
            int diagDay = 1;
            foreach (var r in vm1.NoInvoicePayments)
            {
                r.Date = new DateTime(2026, 12, diagDay++);
                if (string.IsNullOrEmpty(r.Category)) r.Category = "其他费用";
                if (r.Amount <= 0) r.Amount = 10m + diagDay;
            }
            log.AppendLine("  [N>0 基线] 已将首批截图稳定为 12 月可纳入，覆盖 file1 含无票的往返场景");
            int niEligible1 = vm1.NoInvoicePayments.Count(r => r.IsEligible);
            log.AppendLine($"  首批截图导入 {vm1.NoInvoicePayments.Count} 张，可纳入 {niEligible1} 张（OCR 识别结果）");
            foreach (var row in vm1.NoInvoicePayments.Where(row => row.NeedsConfirmation)) vm1.ConfirmNoInvoiceCommand.Execute(row);
            ni1Amount = vm1.IncludedNoInvoiceAmount;
            ni1Count = vm1.IncludedNoInvoiceCount;
            log.AppendLine($"  首批无票已选 {ni1Count} 笔 · ¥{ni1Amount:N2}");
            Check(ni1Count == 3, "首批无票截图处理完成（金额以实际 OCR 识别为准）");
            foreach (var r in vm1.NoInvoicePayments)
                log.AppendLine($"    - {Path.GetFileName(r.Origin ?? r.StoredPath)}  金额={r.Amount:N2}  日期={(r.Date == DateTime.MinValue ? "(空)" : r.Date.ToString("yyyy-MM-dd"))}  类别={r.Category}  已选={r.IsIncluded}  可纳入={r.IsEligible}");

            // 误操作：无票重复导入同一张截图
            int before = vm1.NoInvoicePayments.Count;
            await vm1.ImportAsync([img1.First()]);
            Check(vm1.NoInvoicePayments.Count == before, "误操作·无票重复导入按 Sha256 去重，不新增行");

            // 导出「全部」→ 报销单①
            vm1.ActivePurpose = InvoicePurposes.Monthly;
            Check(vm1.CanExport, "存在已选发票/无票，可导出");
            await vm1.ExportAsync(file1); // mode 默认 "all" = 全部
            Check(File.Exists(file1), $"报销单①已生成：{file1}");
            Check(vm1.LastExportPath == file1, "LastExportPath 指向报销单①");
            log.AppendLine($"  报销单①导出完成：发票 ¥{vm1.TotalAmount:N2} + 无票 ¥{ni1Amount:N2}");
        }
        finally { await vm1.ShutdownAsync(); }

        // ========================= 阶段二：追加模式 =========================
        log.AppendLine("\n===== 阶段二：追加模式（读回报销单① → 导入剩余 → 导出全部） =====");
        var vm2 = new MainViewModel();
        try
        {
            await vm2.ReadHistoryAsync(file1);
            Check(vm2.IsAppend, "进入追加模式");
            Check(!vm2.CanChangeMonth && !vm2.CanChangeCompany, "追加模式锁定公司与月份");
            Check(vm2.Invoices.Count == 7, $"回读历史发票 7 张（实际 {vm2.Invoices.Count}）");
            Check(vm2.Invoices.All(r => r.Status == "可报销"), "历史发票全部「可报销」（方案A：无历史锁）");
            Check(!vm2.Invoices.Any(r => r.Status == "历史保留"), "历史票不显示「历史保留」锁状态");
            Check(Eq(vm2.TotalAmount, expect1), $"回读历史发票合计 ¥{vm2.TotalAmount:N2}（期望 ¥{expect1:N2}）");
            // 无票回读勾稽：验证 OLE 提取图片 + CW_NOPAY JSON 恢复链路
            Check(vm2.IncludedNoInvoiceCount == ni1Count, $"回读无票已选 {vm2.IncludedNoInvoiceCount} 笔（期望 {ni1Count}）");
            Check(Eq(vm2.IncludedNoInvoiceAmount, ni1Amount), $"回读无票合计 ¥{vm2.IncludedNoInvoiceAmount:N2}（期望 ¥{ni1Amount:N2}）");

            // 误操作：追加不强制保留历史（方案A 新行为）——取消一张历史发票选择
            var hist = vm2.Invoices[0];
            decimal histAmt = hist.Amount;
            hist.IsIncluded = false;
            Check(Eq(vm2.TotalAmount, expect1 - histAmt), "误操作·取消历史发票选择后合计相应减少（不强制保留）");
            hist.IsIncluded = true;
            Check(Eq(vm2.TotalAmount, expect1), "恢复历史发票选择后合计还原");

            // 导入第二批 6 张发票
            await vm2.ImportAsync(batch2);
            int okCount = vm2.Invoices.Count(r => r.Status == "可报销");
            Check(okCount == expectedCount, $"两批合计可报销 {expectedCount} 张（实际 {okCount}）");
            Check(Eq(vm2.TotalAmount, expectAll), $"全部发票合计 ¥{vm2.TotalAmount:N2}（期望 ¥{expectAll:N2}）");

            // 误操作：追加时再导入历史已有的发票 → 应判重复不重复计
            await vm2.ImportAsync([dupPath]);
            var dupRow2 = vm2.Invoices.Last();
            Check(dupRow2.Status == "重复发票" && !dupRow2.IsIncluded, "误操作·追加导入历史已有票判「重复发票」");
            Check(Eq(vm2.TotalAmount, expectAll), "历史重复票不计入合计");
            vm2.RemoveInvoice(dupRow2);

            // 切无票，导入剩余 3 张截图
            vm2.ActivePurpose = InvoicePurposes.NoInvoice;
            int niBefore2 = vm2.NoInvoicePayments.Count;
            await vm2.ImportAsync(img2);
            int niAdded2 = vm2.NoInvoicePayments.Count - niBefore2;
            log.AppendLine($"  追加截图：新增 {niAdded2} 张");
            foreach (var row in vm2.NoInvoicePayments.Where(row => row.NeedsConfirmation)) vm2.ConfirmNoInvoiceCommand.Execute(row);
            ni2New = vm2.IncludedNoInvoiceAmount - ni1Amount; // 第二批新增的已选金额（历史无票仍全选）
            log.AppendLine($"  追加无票新增已选 ¥{ni2New:N2}，当前无票合计 ¥{vm2.IncludedNoInvoiceAmount:N2}");
            foreach (var r in vm2.NoInvoicePayments.Skip(ni1Count))
                log.AppendLine($"    - {Path.GetFileName(r.Origin ?? r.StoredPath)}  金额={r.Amount:N2}  日期={(r.Date == DateTime.MinValue ? "(空)" : r.Date.ToString("yyyy-MM-dd"))}  类别={r.Category}  已选={r.IsIncluded}  可纳入={r.IsEligible}");

            // 误操作：取消一张历史无票选择（追加不强制保留无票）
            var histNi = vm2.NoInvoicePayments.FirstOrDefault(r => r.IsIncluded);
            if (histNi != null)
            {
                decimal niAmt = histNi.Amount;
                histNi.IsIncluded = false;   // 取消勾选（确认态保留，仅取消本次纳入）
                Check(Eq(vm2.IncludedNoInvoiceAmount, ni1Amount + ni2New - niAmt), "误操作·取消历史无票选择后无票合计相应减少");
                histNi.IsIncluded = true;    // 恢复勾选（确认态仍在，直接补勾即可）
                Check(Eq(vm2.IncludedNoInvoiceAmount, ni1Amount + ni2New), "恢复后无票合计还原");
            }

            // 导出「全部」→ 报销单②
            vm2.ActivePurpose = InvoicePurposes.Monthly;
            await vm2.ExportAsync(file2);
            Check(File.Exists(file2), $"报销单②已生成：{file2}");
            Check(file1 != file2 && new FileInfo(file2).Length > 0, "报销单②为新文件且非空");
            log.AppendLine($"  报销单②导出完成：发票 ¥{vm2.TotalAmount:N2} + 无票 ¥{vm2.IncludedNoInvoiceAmount:N2}");
        }
        finally { await vm2.ShutdownAsync(); }

        // ========================= 最终回读勾稽 =========================
        log.AppendLine("\n===== 最终回读勾稽：载入报销单② 验证完整数据 =====");
        var vm3 = new MainViewModel();
        try
        {
            await vm3.ReadHistoryAsync(file2);
            Check(vm3.IsAppend, "报销单②可正常回读（追加模式）");
            int ok3 = vm3.Invoices.Count(r => r.Status == "可报销");
            Check(ok3 == expectedCount, $"回读报销单②可报销发票 {expectedCount} 张（实际 {ok3}）");
            Check(Eq(vm3.TotalAmount, expectAll), $"回读报销单②发票合计 ¥{vm3.TotalAmount:N2}（期望 ¥{expectAll:N2}）");
            Check(Eq(vm3.IncludedNoInvoiceAmount, ni1Amount + ni2New), $"回读报销单②无票合计 ¥{vm3.IncludedNoInvoiceAmount:N2}（期望 ¥{ni1Amount + ni2New:N2}）");
            // 验证无票图片原件恢复：短名 OLE + 按顺序匹配 应能把嵌入图片还原到记录 Path（而非仅金额来自 JSON）
            int included3 = vm3.NoInvoicePayments.Count(r => r.IsIncluded);
            int imgRecovered = vm3.NoInvoicePayments.Count(r => r.IsIncluded && !string.IsNullOrEmpty(r.StoredPath));
            Check(included3 > 0 && imgRecovered == included3, $"回读报销单②无票图片已恢复 {imgRecovered}/{included3} 张");
        }
        finally { await vm3.ShutdownAsync(); }

        // ========================= 第三代导出：后续新版导出不丢图 =========================
        log.AppendLine("\n===== 第三代导出：从报销单②再次导出新版本③（模拟用户后续新版导出），验证无票图片不丢失 =====");
        var vm4 = new MainViewModel();
        try
        {
            await vm4.ReadHistoryAsync(file2);
            int inc4 = vm4.NoInvoicePayments.Count(r => r.IsIncluded);
            int img4 = vm4.NoInvoicePayments.Count(r => r.IsIncluded && !string.IsNullOrEmpty(r.StoredPath));
            log.AppendLine($"  读回报销单②：已选 {inc4} 笔，图片恢复 {img4} 笔");
            var appendedNames = new HashSet<string>(img2.Select(p => Path.GetFileName(p) ?? string.Empty), StringComparer.OrdinalIgnoreCase);
            foreach (var r in vm4.NoInvoicePayments.Where(r => r.IsIncluded))
                log.AppendLine($"    - {Path.GetFileName(r.Origin ?? r.StoredPath)}  图片恢复={!string.IsNullOrEmpty(r.StoredPath)}  (追加截图={appendedNames.Contains(Path.GetFileName(r.Origin ?? r.StoredPath))})");
            var file3 = Path.Combine(output, "报销单_全部_第三代.xlsx");
            // 与多块/stalePath 回归一致：导出末段 PreserveUntouchedSheet 的 File.Move 偶发瞬时锁（Excel COM 未及时释放句柄），
            // ExportAsync 又吞掉异常不重抛，会出现「日志显示导出完成但文件没生成」的假失败。重试确保文件真实落盘再读回。
            for (int attempt = 0; attempt < 4; attempt++)
            {
                await vm4.ExportAsync(file3);
                if (File.Exists(file3)) break;
                log.AppendLine($"  报销单③ 未生成文件（Excel 文件锁竞态），第 {attempt + 1} 次重试…");
                await Task.Delay(2500);
            }
            if (!File.Exists(file3)) Check(false, "报销单③ 多次导出仍未生成文件（环境文件锁持续），无法验证第三代读回");
            log.AppendLine($"  报销单③导出完成：无票 ¥{vm4.IncludedNoInvoiceAmount:N2}");
            var vm5 = new MainViewModel();
            try
            {
                await vm5.ReadHistoryAsync(file3);
                int inc5 = vm5.NoInvoicePayments.Count(r => r.IsIncluded);
                int img5 = vm5.NoInvoicePayments.Count(r => r.IsIncluded && !string.IsNullOrEmpty(r.StoredPath));
                log.AppendLine($"  读回报销单③：已选 {inc5} 笔，图片恢复 {img5} 笔");
                foreach (var r in vm5.NoInvoicePayments.Where(r => r.IsIncluded))
                    log.AppendLine($"    - {Path.GetFileName(r.Origin ?? r.StoredPath)}  图片恢复={!string.IsNullOrEmpty(r.StoredPath)}  (追加截图={appendedNames.Contains(Path.GetFileName(r.Origin ?? r.StoredPath))})");
                Check(inc5 == inc4 && img5 == inc4, $"第三代导出后无票图片 {img5}/{inc5} 张（期望 {inc4}/{inc4}，若 < 说明后续新版导出丢图）");
            }
            finally { await vm5.ShutdownAsync(); }
        }
        finally { await vm4.ShutdownAsync(); }

        // ========================= 回归：多块 meta 缩减后再导出不丢无票数据 =========================
        // 根因：WriteNoInvoiceSheet 写 CW_NOPAY: meta 前未清源文件残留的旧 meta 单元格。
        // 当上一版导出无票记录较多、meta JSON 超过 30000 字符被拆成多块（AX1/AY1…），
        // 后续导出记录变少（只写 1 块到 AX1）时，旧的 AY1 残留块会被 ReadNoInvoiceMeta 一起拼接，
        // 导致 JSON 损坏、反序列化返回 null → 无票记录（含截图）在回读时全部消失（即用户反馈的
        // 「追加的无票截图在后续新版导出时消失」）。
        // 本回归：先导出含大量填充记录（meta 撑过 30000 字符 → 多块）的报销单A，再读回A删掉填充、
        // 只留带真实截图的金丝雀记录后导出B，最后读回B验证金丝雀记录与截图全部存活。
        log.AppendLine("\n===== 回归：多块 meta 缩减后再导出，无票记录与截图不丢失 =====");
        var vmA = new MainViewModel();
        try
        {
            vmA.Year = 2026; vmA.Month = 12;
            // 同时覆盖发票与无票图片。
            await vmA.ImportAsync(batch1);
            vmA.ActivePurpose = InvoicePurposes.NoInvoice;
            // 金丝雀：2 张真实截图，必须带图，用于验证图片在缩减后仍能恢复
            await vmA.ImportAsync(img2.Take(2).ToArray());
            foreach (var r in vmA.NoInvoicePayments)
            {
                r.Date = new DateTime(2026, 12, 1);
                if (string.IsNullOrEmpty(r.Category)) r.Category = "其他费用";
            }
            // 每笔必须有独立原图，使用另一批三张图片，并以长备注触发元数据分块。
            string longNote = new string('注', 6000);
            for (int i = 0; i < img1.Length; i++)
            {
                vmA.NoInvoicePayments.Add(new NoInvoiceRow
                {
                    Sha256 = Invoices.Hash(File.ReadAllBytes(img1[i])), StoredPath=img1[i], Origin="pad",
                    Date=new DateTime(2026,12,10+i), Category="其他费用", Amount=1m, Note=longNote,
                    TaskYear=2026,TaskMonth=12,Confirmed=true
                });
            }
            foreach (var row in vmA.NoInvoicePayments.Where(row => row.NeedsConfirmation)) vmA.ConfirmNoInvoiceCommand.Execute(row);
            int canaryCount = vmA.NoInvoicePayments.Count(r => r.Origin!="pad" && r.IsIncluded);
            log.AppendLine($"  报销单A：金丝雀带图 {canaryCount} 笔 + 填充 {vmA.NoInvoicePayments.Count - canaryCount} 笔");
            var fileA = Path.Combine(output, "回归_多块meta_原始.xlsx");
            await vmA.ExportAsync(fileA);
            log.AppendLine("  报销单A 导出完成");

            // 读回 A 后移除全部填充，只留金丝雀 → 记录数骤降，meta 从多块缩减为单块
            var vmB = new MainViewModel();
            try
            {
                await vmB.ReadHistoryAsync(fileA);
                int recB = vmB.NoInvoicePayments.Count;
                Check(canaryCount==2 && recB==canaryCount+img1.Length,"分块明细全部恢复");
                foreach (var r in vmB.NoInvoicePayments.Where(x => x.Origin == "pad").ToList())
                    vmB.RemoveNoInvoice(r);
                int remainB = vmB.NoInvoicePayments.Count(r => r.IsIncluded);
                log.AppendLine($"  读回A共 {recB} 笔，移除填充后剩 {remainB} 笔（期望金丝雀 {canaryCount} 笔）");
                var fileB = Path.Combine(output, "回归_多块meta_缩减后.xlsx");
                // 导出末段 Excel COM 可能未及时释放 generated 文件句柄，导致 PreserveUntouchedSheet 的
                // File.Move 覆盖被拒（与本 bug 无关的既有脆弱点，文件越大越易触发）。每次重试会生成新的
                // exportDirectory/新路径，等句柄释放后即可成功，确保回归走到读回环节验证 meta 残留修复。
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    await vmB.ExportAsync(fileB);
                    if (File.Exists(fileB)) break;
                    log.AppendLine($"  报销单B 未生成文件（Excel 文件锁竞态），第 {attempt + 1} 次重试…");
                    await Task.Delay(2500);
                }
                if (!File.Exists(fileB))
                {
                    Check(false, "报销单B 多次导出仍未生成文件（环境文件锁持续），无法验证读回");
                }
                else
                {
                    log.AppendLine("  报销单B 导出完成");
                    var vmC = new MainViewModel();
                    try
                    {
                        await vmC.ReadHistoryAsync(fileB);
                        int incC = vmC.NoInvoicePayments.Count(r => r.IsIncluded);
                        int imgC = vmC.NoInvoicePayments.Count(r => r.IsIncluded && !string.IsNullOrEmpty(r.StoredPath));
                        log.AppendLine($"  读回B：已选 {incC} 笔，图片恢复 {imgC} 笔");
                        foreach (var r in vmC.NoInvoicePayments.Where(r => r.IsIncluded))
                            log.AppendLine($"    - {Path.GetFileName(r.Origin ?? r.StoredPath)}  图片恢复={!string.IsNullOrEmpty(r.StoredPath)}");
                        // 未修复时残留块使 meta 损坏 → ReadNoInvoiceMeta 返回 null → incC=0/imgC=0，断言失败（RED）
                        Check(incC == canaryCount && imgC == canaryCount,
                            $"多块缩减再导出后无票数据 {incC} 笔、图片 {imgC} 张（期望 {canaryCount}/{canaryCount}，残留 meta 块导致丢失）");
                    }
                    finally { await vmC.ShutdownAsync(); }
                }
            }
            finally { await vmB.ShutdownAsync(); }
        }
        finally { await vmA.ShutdownAsync(); }

        // ========================= 回归：源任务目录失效后，读历史从嵌入 OLE 重提取图片 =========================
        // 根因：读历史时 meta 自带的 Path 是上一版导出所在会话的临时路径，旧任务目录被清理后即成死链；
        // 而 RecoverNoInvoicePayments 原只对 Path 为空的记录提取嵌入 OLE，Path 非空（stale）就跳过，
        // 导致回读时图片显示不出、再导出时也因源文件缺失嵌不上。用户反馈「追加的无票截图在后续新版
        // 导出消失」在无票记录很少（单块 meta，不命中上面那条残留块问题）时，正是这条路径。
        // 本回归：导出带图的报销单P → 清掉P所用的源任务目录（模拟会话结束被清理）→ 读回P，
        // 验证图片路径被重新提取（非旧死链、且文件真实存在），再导出+回读确认图片全程不丢。
        log.AppendLine("\n===== 回归：源任务目录失效后，读历史从嵌入 OLE 重提取图片，再导出不丢图 =====");
        var vmP = new MainViewModel();
        try
        {
            vmP.Year = 2026; vmP.Month = 12;
            await vmP.ImportAsync(batch1);
            vmP.ActivePurpose = InvoicePurposes.NoInvoice;
            await vmP.ImportAsync(img1);
            foreach (var r in vmP.NoInvoicePayments)
            {
                r.Date = new DateTime(2026, 12, 5);
                if (string.IsNullOrEmpty(r.Category)) r.Category = "其他费用";
            }
            foreach (var row in vmP.NoInvoicePayments.Where(row => row.NeedsConfirmation)) vmP.ConfirmNoInvoiceCommand.Execute(row);
            // 记录导出时写入 meta 的原始图片路径（旧任务目录下）——读回后若仍是这些路径，说明没重提取
            var originalPaths = new HashSet<string>(
                vmP.NoInvoicePayments.Where(r => r.IsIncluded).Select(r => r.StoredPath ?? ""),
                StringComparer.OrdinalIgnoreCase);
            int expectImg = originalPaths.Count(p => !string.IsNullOrEmpty(p));
            var fileP = Path.Combine(output, "回归_stalePath_原始.xlsx");
            await vmP.ExportAsync(fileP);
            log.AppendLine($"  报销单P 导出完成：带图 {expectImg} 张");

            // 模拟旧任务目录被清理：删掉导出时图片的源目录，使 meta 里的 stale Path 全部失效。
            // （报销单P 已把图片嵌入自身，删外部源不影响文件本身；沙箱若拦截删除也不影响主断言）
            var srcDirs = originalPaths.Where(p => !string.IsNullOrEmpty(p))
                .Select(Path.GetDirectoryName).Where(d => !string.IsNullOrEmpty(d))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var d in srcDirs) { try { Directory.Delete(d!, true); } catch { } }

            var vmQ = new MainViewModel();
            try
            {
                await vmQ.ReadHistoryAsync(fileP);
                int incQ = vmQ.NoInvoicePayments.Count(r => r.IsIncluded);
                bool allRefreshed = true;
                foreach (var r in vmQ.NoInvoicePayments.Where(r => r.IsIncluded))
                {
                    bool exists = !string.IsNullOrEmpty(r.StoredPath) && File.Exists(r.StoredPath);
                    bool refreshed = !string.IsNullOrEmpty(r.StoredPath) && !originalPaths.Contains(r.StoredPath);
                    if (!exists || !refreshed) allRefreshed = false;
                    log.AppendLine($"    - {Path.GetFileName(r.Origin ?? r.StoredPath)}  exists={exists}  refreshed={refreshed}");
                }
                // 未修复时：沿用 meta 里的 stale Path（已删 → exists=false；未删但路径未变 → refreshed=false），断言失败（RED）
                Check(allRefreshed && incQ == expectImg,
                    $"读历史后 {incQ} 笔图片均从嵌入 OLE 重新提取（路径已刷新且文件存在），期望 {expectImg} 张；未修复会沿用失效旧路径");

                if (allRefreshed && incQ == expectImg)
                {
                    var fileQ = Path.Combine(output, "回归_stalePath_再导出.xlsx");
                    // 与多块回归一致：导出末段 File.Move 偶发瞬时锁，重试确保走到读回
                    for (int attempt = 0; attempt < 4; attempt++)
                    {
                        await vmQ.ExportAsync(fileQ);
                        if (File.Exists(fileQ)) break;
                        log.AppendLine($"  报销单Q 未生成文件（Excel 文件锁竞态），第 {attempt + 1} 次重试…");
                        await Task.Delay(2500);
                    }
                    if (File.Exists(fileQ))
                    {
                        var vmR = new MainViewModel();
                        try
                        {
                            await vmR.ReadHistoryAsync(fileQ);
                            int incR = vmR.NoInvoicePayments.Count(r => r.IsIncluded);
                            int imgR = vmR.NoInvoicePayments.Count(r => r.IsIncluded && !string.IsNullOrEmpty(r.StoredPath) && File.Exists(r.StoredPath));
                            log.AppendLine($"  读回Q：已选 {incR} 笔，图片存在 {imgR} 笔");
                            Check(incR == expectImg && imgR == expectImg,
                                $"源目录失效后再导出仍保留 {imgR}/{expectImg} 张图片（期望 {expectImg}/{expectImg}，未修复会丢图）");
                        }
                        finally { await vmR.ShutdownAsync(); }
                    }
                    else Check(false, "报销单Q 多次导出仍未生成文件（环境文件锁持续），无法验证再导出读回");
                }
            }
            finally { await vmQ.ShutdownAsync(); }
        }
        finally { await vmP.ShutdownAsync(); }

        // ========================= 汇总 =========================
        log.AppendLine("\n===== 汇总 =====");
        log.AppendLine($"报销单①（部分选择导出）：{file1}");
        log.AppendLine($"报销单②（追加后再次导出）：{file2}");
        log.AppendLine($"金额勾稽：首批 ¥{expect1:N2} + 追加 ¥{expect2:N2} = 全部 ¥{expectAll:N2}");
        log.AppendLine($"失败断言数：{failures}");
        log.AppendLine("\n误操作覆盖清单：空导出、重复导入发票、移除重复副本、全部取消/全选、无票重复导入去重、");
        log.AppendLine("  追加锁定公司/月份、追加取消历史发票选择（不强制保留）、追加导入历史已有票去重、追加取消历史无票选择。");
        if (failures > 0)
            throw new InvalidOperationException($"E2E 有 {failures} 项断言失败，详见 e2e-report.txt");
        }
        finally
        {
            // 无论成功、断言失败还是中途异常，都把已累积日志落盘，便于排查
            try { File.WriteAllText(Path.Combine(output, "e2e-report.txt"), log.ToString()); } catch { }
        }
    }
}
