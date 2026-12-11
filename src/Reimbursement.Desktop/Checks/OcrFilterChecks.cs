using System.IO;
using System.Text;
using Reimbursement.Desktop.Services.Ocr;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 无票页签拒收发票/铁路客票截图：自检覆盖
/// 1) 纯关键词分类器（离线、确定，不依赖 OCR 引擎）——核心判定逻辑；
/// 2) WinRT 过滤器防御性：空输入/坏路径不崩、引擎不可用降级不排除；
/// 3) （可选）真实样本回归：本机存在「无票截图」样本目录且 OCR 可用时，断言 0 误拦/0 漏拦；
///    样本缺失或引擎不可用时 SKIP，不影响离线/CI 通过。
/// </summary>
internal static class OcrFilterChecks
{
    public static async Task<(int Failures, string Text)> RunAsync(bool capture)
    {
        var output = new StringBuilder();
        var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        async Task CheckAsync(string name, Func<Task> action)
        {
            try { await action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

        // ---- 1) 纯关键词分类器（离线、确定） ----
        Check("空文本不判定为发票", () =>
        {
            var (isInv, matched) = InvoiceKeywordClassifier.Classify(null);
            Expect(!isInv && matched.Length == 0, "null 被误判");
            (isInv, matched) = InvoiceKeywordClassifier.Classify("   ");
            Expect(!isInv && matched.Length == 0, "空白被误判");
        });

        Check("强信号词命中即判定，且返回命中词", () =>
        {
            foreach (var kw in InvoiceKeywordClassifier.StrongSignals)
            {
                var (isInv, matched) = InvoiceKeywordClassifier.Classify($"这是一段含 {kw} 的文字");
                Expect(isInv, $"关键词 {kw} 未命中");
                Expect(matched.Contains(kw), $"未返回命中词 {kw}");
            }
        });

        Check("OCR 中文带空格仍能命中（WinRT 输出如「发 票 号 码」）", () =>
        {
            var (isInv, _) = InvoiceKeywordClassifier.Classify("发 票 号 码 12345");
            Expect(isInv, "带空格的「发票号码」未命中");
            (isInv, _) = InvoiceKeywordClassifier.Classify("电 子 客 票");
            Expect(isInv, "带空格的「电子客票」未命中");
        });

        Check("裸「发票」「客票」不单独触发（付款截图含「发票换开」不误拦）", () =>
        {
            var (isInv, _) = InvoiceKeywordClassifier.Classify("感谢使用，扫码可申请发票换开");
            Expect(!isInv, "含「发票换开」的付款截图被误拦");
            (isInv, _) = InvoiceKeywordClassifier.Classify("本次打车费用已支付，客票请向司机索取");
            Expect(!isInv, "含裸「客票」的文字被误拦");
        });

        Check("多关键词冗余：个别词读错仍靠其它词命中（模拟 image71）", () =>
        {
            var (isInv, matched) = InvoiceKeywordClassifier.Classify("锖票 纳税人识别号 91110000 价税合计 100.00");
            Expect(isInv, "冗余关键词未命中");
            Expect(matched.Contains("纳税人识别号") && matched.Contains("价税合计"), "未返回冗余命中词");
        });

        Check("强信号词集合不含裸词且不重复", () =>
        {
            Expect(!InvoiceKeywordClassifier.StrongSignals.Contains("发票"), "集合不应含裸「发票」");
            Expect(!InvoiceKeywordClassifier.StrongSignals.Contains("客票"), "集合不应含裸「客票」");
            Expect(InvoiceKeywordClassifier.StrongSignals.Distinct().Count() == InvoiceKeywordClassifier.StrongSignals.Length, "集合有重复");
            Expect(InvoiceKeywordClassifier.StrongSignals.Length >= 8, "强信号词数量过少");
        });

        // ---- 2) WinRT 过滤器防御性（空/坏路径不崩）。用真正 await，不在 UI 线程上同步阻塞避免死锁。 ----
        await CheckAsync("空输入立即返回，不抛异常", async () =>
        {
            var result = await InvoiceImageFilter.Shared.FilterAsync(Array.Empty<string>(), CancellationToken.None);
            Expect(result.Excluded.Count == 0, "空输入产生了排除项");
        });

        await CheckAsync("不存在的路径不抛异常、不被误排除", async () =>
        {
            var result = await InvoiceImageFilter.Shared.FilterAsync(new[] { @"Z:\does\not\exist\no-such-file.png" }, CancellationToken.None);
            Expect(result.Excluded.Count == 0, "坏路径被误排除");
        });

        // ---- 3) 可选：真实样本回归（样本缺失或引擎不可用则 SKIP，不 FAIL） ----
        var sampleDir = ResolveSampleDir();
        if (sampleDir == null)
        {
            output.AppendLine("SKIP 无票截图 OCR 真实样本回归：未找到样本目录（可设置环境变量 NOINVOICE_OCR_SAMPLE_DIR 指定）");
        }
        else
        {
            var images = Directory.EnumerateFiles(sampleDir, "*.*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                            || p.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                            || p.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (images.Count == 0)
            {
                output.AppendLine("SKIP 真实样本回归：样本目录下无图片");
            }
            else
            {
                var result = await InvoiceImageFilter.Shared.FilterAsync(images, CancellationToken.None);
                if (!result.EngineAvailable)
                {
                    output.AppendLine("SKIP 真实样本回归：OCR 引擎不可用");
                }
                else
                {
                    Check("真实样本：发票截图子目录内全排除、子目录外 0 误拦", () =>
                    {
                        // 真值约定：样本目录下「发票截图」子目录内的都是应排除的发票/客票，其余都是真付款截图。
                        var inInvoiceDir = images.Where(p => p.Contains("发票截图")).ToList();
                        var outside = images.Where(p => !p.Contains("发票截图")).ToList();
                        Expect(inInvoiceDir.Count > 0, "样本中无「发票截图」子目录图片，无法验证");
                        // 0 漏拦：子目录内应全部被排除
                        var missed = inInvoiceDir.Where(p => !result.Excluded.Contains(p)).Select(Path.GetFileName).ToList();
                        Expect(missed.Count == 0, $"漏拦 {missed.Count} 张：{string.Join(",", missed)}");
                        // 0 误拦：子目录外不应被排除
                        var falsePos = outside.Where(p => result.Excluded.Contains(p)).Select(Path.GetFileName).ToList();
                        Expect(falsePos.Count == 0, $"误拦 {falsePos.Count} 张付款截图：{string.Join(",", falsePos)}");
                        Expect(result.Excluded.Count == inInvoiceDir.Count,
                            $"排除数 {result.Excluded.Count} 与发票截图数 {inInvoiceDir.Count} 不一致");
                    });
                }
            }
        }

        return (failures, output.ToString());
    }

    /// <summary>定位真实样本目录：优先环境变量，否则从运行目录向上找「报销单模板」。</summary>
    private static string? ResolveSampleDir()
    {
        var env = Environment.GetEnvironmentVariable("NOINVOICE_OCR_SAMPLE_DIR");
        if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "报销单模板", "李富2026年11月报销-无票截图");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
