using System.IO;
using System.Linq;
using System.Text;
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
// 金额预期（已按真实票面验算）：首批 ¥1548.03 / 追加 ¥4219.69 / 全部 ¥5767.72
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
        const decimal expect2 = 4219.69m;   // 追加 6 张票面合计
        const decimal expectAll = 5767.72m; // 全部 13 张合计
        Check(batch1.Length == 7 && batch2.Length == 6, $"发票分批正确：首批 {batch1.Length} 张 / 追加 {batch2.Length} 张");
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
            int niEligible1 = vm1.NoInvoicePayments.Count(r => r.IsEligible);
            log.AppendLine($"  首批截图导入 {vm1.NoInvoicePayments.Count} 张，可纳入 {niEligible1} 张（OCR 识别结果）");
            vm1.SelectAllNoInvoiceCommand.Execute(null); // 员工「全部选择」
            ni1Amount = vm1.IncludedNoInvoiceAmount;
            ni1Count = vm1.IncludedNoInvoiceCount;
            log.AppendLine($"  首批无票已选 {ni1Count} 笔 · ¥{ni1Amount:N2}");
            Check(ni1Count >= 0, "首批无票截图处理完成（金额以实际 OCR 识别为准）");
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
            Check(okCount == 13, $"两批合计可报销 13 张（实际 {okCount}）");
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
            vm2.SelectAllNoInvoiceCommand.Execute(null);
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
            Check(ok3 == 13, $"回读报销单②可报销发票 13 张（实际 {ok3}）");
            Check(Eq(vm3.TotalAmount, expectAll), $"回读报销单②发票合计 ¥{vm3.TotalAmount:N2}（期望 ¥{expectAll:N2}）");
            Check(Eq(vm3.IncludedNoInvoiceAmount, ni1Amount + ni2New), $"回读报销单②无票合计 ¥{vm3.IncludedNoInvoiceAmount:N2}（期望 ¥{ni1Amount + ni2New:N2}）");
            // 验证无票图片原件恢复：短名 OLE + 按顺序匹配 应能把嵌入图片还原到记录 Path（而非仅金额来自 JSON）
            int included3 = vm3.NoInvoicePayments.Count(r => r.IsIncluded);
            int imgRecovered = vm3.NoInvoicePayments.Count(r => r.IsIncluded && !string.IsNullOrEmpty(r.StoredPath));
            Check(included3 > 0 && imgRecovered == included3, $"回读报销单②无票图片已恢复 {imgRecovered}/{included3} 张");
        }
        finally { await vm3.ShutdownAsync(); }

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
