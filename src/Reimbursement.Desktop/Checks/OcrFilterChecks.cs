using System.IO;
using System.Text;
using Reimbursement.Desktop.Services.Ocr;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 无票导入白名单闸门 + OCR 字段提取：自检覆盖
/// 1) PaymentBillClassifier（白名单纯函数，离线确定）——只有「支付时间/账单详情/商户全称/收款方全称」命中才放行；
/// 2) PaymentInfoExtractor（解析纯函数，离线确定）——日期/金额/类别，夹具为探针抓到的真实 OCR 文本；
/// 3) NoInvoiceImageGate 防御性：空输入/坏路径不崩；
/// 4) （可选）真实样本回归：本机存在「微信支付宝无票截图」样本且 OCR 可用时，断言 3 张全部放行且金额/日期有效；
///    样本缺失或引擎不可用时 SKIP，不影响离线/CI 通过。
/// </summary>
internal static class OcrFilterChecks
{
    // —— 夹具：探针（%TEMP%\ocrprobe4）在本机抓到的真实 OCR compact 文本（已去空白）。
    //    严禁手编替换——解析器的容错（负号→「一」、小数点→「．/·」）全靠这些真实输出验证。
    private const string FxAlipay38 =
        "08：43〈账单详情北京引力弹弓科技有限公司5G5G全部账单管理自动续费支付时间付款方式商品说明支付奖励收款方全称账单管理账单分类标签为您推荐计入收支备注一45．00自动扣款成功TRAE会员Lite连续包月2026一12一0921：00：11建设银行储蓄卡（9949）查看扣款顺序TRAE会员Lite权益立即领取4积分北京引力弹弓科技有限公司更多丷已解锁\"服饰装扮\"贴纸，去兑换好礼厶员付费十VIP运动户外〉请选择〉添加〉";
    private const string FxWechatPdd39 =
        "08：44@小程序服务当前状态支付时间囗囗收单机构支付方式交易单号商户单号交易服务*4515G5G喜欢拼多多£等539万+人喜欢拼着买才便宜〉．交易详情一28·96拼多多支付成功2026年12月10日20：40：37商户单号XP21261210201013426025510012财付通支付科技有限公司建设银行储蓄卡（9949）4500000624202612103391523259XP21261210201013426025510012";
    private const string FxWechatShop40 =
        "08：44当前状态支付时间兮囗囗商户全称收单机构支付方式交易单号商户单号账单服务*9055G|5G全部账单@囫家柬付蒲妈妈安徽合肥瑶海万达店一9·90支付成功2026年12月5日14：52：49支付一安徽合肥一瑶海万达店合肥市瑶海区氵函娟零食店（个体工商易宝支付有限公司建设银行储蓄卡（9949）4200003275202612055787619783可在支持的商户扫码退款5866851177261205O对订单有疑惑鬥在此商户的交易发起群收款@申请电子凭证";
    // 美团账单列表条目（非账单详情页）：无「支付时间」等强信号，应被拦截。
    private const string FxMeituanList = "美团美团《11月1日18：30一157．00";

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

        // ========== 1) PaymentBillClassifier：白名单闸门（纯函数、离线） ==========
        Check("空/空白文本：拒绝且原因为「无法识别截图内容」", () =>
        {
            Expect(!PaymentBillClassifier.Classify(null).Accepted, "null 未拒绝");
            Expect(PaymentBillClassifier.Classify(null).Reason == "无法识别截图内容", "null 原因不对");
            Expect(!PaymentBillClassifier.Classify("   ").Accepted, "空白未拒绝");
        });

        Check("命中任一账单详情信号即放行（Reason 为 null）", () =>
        {
            foreach (var sig in new[] { "支付时间", "账单详情", "商户全称", "收款方全称" })
            {
                var r = PaymentBillClassifier.Classify($"这是一段含 {sig} 的账单文字");
                Expect(r.Accepted, $"信号 {sig} 未放行");
                Expect(r.Reason is null, $"信号 {sig} 放行时 Reason 应为 null");
            }
        });

        Check("OCR 中文带空格仍能命中（WinRT 输出如「支 付 时 间」）", () =>
        {
            Expect(PaymentBillClassifier.Classify("支 付 时 间 2026年12月10日").Accepted, "带空格的「支付时间」未命中");
            Expect(PaymentBillClassifier.Classify("账 单 详 情").Accepted, "带空格的「账单详情」未命中");
        });

        Check("不放行但命中发票/客票信号 → 原因「疑似发票/铁路客票截图」", () =>
        {
            foreach (var inv in new[] { "增值税电子普通发票", "铁路电子客票", "发票号码 123", "购买方 名称", "价税合计 ¥100.00" })
            {
                var r = PaymentBillClassifier.Classify(inv);
                Expect(!r.Accepted, $"发票文本 {inv} 被误放行");
                Expect(r.Reason == "疑似发票/铁路客票截图", $"发票文本原因应为疑似发票，实际：{r.Reason}");
            }
        });

        Check("真实夹具：3 张付款账单全部放行，美团列表条目被拦截", () =>
        {
            Expect(PaymentBillClassifier.Classify(FxAlipay38).Accepted, "支付宝账单38 未放行");
            Expect(PaymentBillClassifier.Classify(FxWechatPdd39).Accepted, "微信拼多多账单39 未放行");
            Expect(PaymentBillClassifier.Classify(FxWechatShop40).Accepted, "微信零食账单40 未放行");
            var meituan = PaymentBillClassifier.Classify(FxMeituanList);
            Expect(!meituan.Accepted, "美团列表条目被误放行");
            Expect(meituan.Reason == "非微信/支付宝付款账单截图", $"美团条目原因应为非账单截图，实际：{meituan.Reason}");
        });

        // ========== 2) PaymentInfoExtractor：字段提取（纯函数、离线） ==========
        Check("空文本：日期/金额 null，类别空串（默认不选）", () =>
        {
            var e = PaymentInfoExtractor.Extract("");
            Expect(e.Date is null && e.Amount is null && e.Category == "", "空文本提取结果不对");
            e = PaymentInfoExtractor.Extract(null);
            Expect(e.Date is null && e.Amount is null && e.Category == "", "null 提取结果不对");
        });

        Check("金额取绝对值、两位小数、自动避开订单号长整数（图39 拼多多）", () =>
        {
            // FxWechatPdd39 含 XP2126.../4500000624... 等无小数点长整数，以及 一28·96
            var e = PaymentInfoExtractor.Extract(FxWechatPdd39);
            Expect(e.Amount == 28.96m, $"金额应为 28.96，实际：{e.Amount}（长整数订单号未被避开？）");
        });

        Check("负号「一」+ 小数点「．」容错（图38 支付宝：一45．00 → 45.00）", () =>
        {
            var e = PaymentInfoExtractor.Extract(FxAlipay38);
            Expect(e.Amount == 45.00m, $"金额应为 45.00，实际：{e.Amount}");
        });

        Check("小数点「·」容错（图40：一9·90 → 9.90）", () =>
        {
            var e = PaymentInfoExtractor.Extract(FxWechatShop40);
            Expect(e.Amount == 9.90m, $"金额应为 9.90，实际：{e.Amount}");
        });

        Check("日期：连字符「一」格式（图38：2026一12一09 → 2026-12-09）", () =>
        {
            var e = PaymentInfoExtractor.Extract(FxAlipay38);
            Expect(e.Date == new DateTime(2026, 12, 9), $"日期应为 2026-12-09，实际：{e.Date}");
        });

        Check("日期：中文格式且日不补零（图40：2026年12月5日 → 2026-12-05）", () =>
        {
            var e = PaymentInfoExtractor.Extract(FxWechatShop40);
            Expect(e.Date == new DateTime(2026, 12, 5), $"日期应为 2026-12-05，实际：{e.Date}");
        });

        Check("日期：中文格式（图39：2026年12月10日 → 2026-12-10）", () =>
        {
            var e = PaymentInfoExtractor.Extract(FxWechatPdd39);
            Expect(e.Date == new DateTime(2026, 12, 10), $"日期应为 2026-12-10，实际：{e.Date}");
        });

        Check("类别：关键词命中（拼多多→其他费用、零食→其他费用）", () =>
        {
            Expect(PaymentInfoExtractor.Extract(FxWechatPdd39).Category == "其他费用", "拼多多未判为其他费用");
            Expect(PaymentInfoExtractor.Extract(FxWechatShop40).Category == "其他费用", "零食店未判为其他费用");
        });

        Check("类别：未命中关键词默认不选（图38 无商户关键词 → 空串）", () =>
        {
            Expect(PaymentInfoExtractor.Extract(FxAlipay38).Category == "", "未命中关键词时类别应为空串（默认不选）");
        });

        Check("日期优先取「支付时间」之后出现的那一个", () =>
        {
            // 支付时间之前有一个干扰日期 2020-01-01，之后才是本笔 2026-06-15
            var text = "订单列表 2020年01月01日 支付时间 2026年06月15日 支付成功 一12．30";
            var e = PaymentInfoExtractor.Extract(text);
            Expect(e.Date == new DateTime(2026, 6, 15), $"应取支付时间之后的 2026-06-15，实际：{e.Date}");
            Expect(e.Amount == 12.30m, "金额应为 12.30");
        });

        // ========== 3) NoInvoiceImageGate 防御性（空/坏路径不崩）。用真正 await，避免 UI 线程同步阻塞死锁。 ==========
        await CheckAsync("空输入立即返回，不抛异常", async () =>
        {
            var result = await NoInvoiceImageGate.Shared.FilterAsync(Array.Empty<string>(), CancellationToken.None);
            Expect(result.Decisions.Count == 0, "空输入产生了判定项");
        });

        await CheckAsync("不存在的路径不抛异常、按无法识别拒绝", async () =>
        {
            var bad = @"Z:\does\not\exist\no-such-file.png";
            var result = await NoInvoiceImageGate.Shared.FilterAsync(new[] { bad }, CancellationToken.None);
            Expect(result.Decisions.TryGetValue(bad, out var d) && !d.Accepted, "坏路径应被拒绝且不崩");
        });

        // ========== 4) 可选：真实样本回归（样本缺失或引擎不可用则 SKIP，不 FAIL） ==========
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
                var result = await NoInvoiceImageGate.Shared.FilterAsync(images, CancellationToken.None);
                if (!result.EngineAvailable)
                {
                    output.AppendLine("SKIP 真实样本回归：OCR 引擎不可用");
                }
                else
                {
                    Check("真实样本：微信支付宝无票截图目录内全部放行，金额/日期均有效", () =>
                    {
                        // 真值约定：「微信支付宝无票截图」目录内全是有效付款账单，应 0 误拦。
                        var rejected = images.Where(p =>
                        {
                            result.Decisions.TryGetValue(p, out var d);
                            return d is null || !d.Accepted;
                        }).Select(Path.GetFileName).ToList();
                        Expect(rejected.Count == 0, $"误拦 {rejected.Count} 张：{string.Join(",", rejected)}");

                        // 金额应落在已知真值集合 {45.00, 28.96, 9.90}（与文件顺序无关，鲁棒）
                        var amounts = result.Decisions.Values
                            .Where(d => d.Accepted && d.Amount is not null)
                            .Select(d => d.Amount!.Value)
                            .OrderBy(v => v)
                            .ToList();
                        var expected = new[] { 9.90m, 28.96m, 45.00m }.OrderBy(v => v).ToList();
                        Expect(amounts.SequenceEqual(expected),
                            $"提取金额集合与真值不符。实际：{string.Join(",", amounts)}；期望：{string.Join(",", expected)}");

                        // 日期全部非空且为 2026 年 12 月
                        foreach (var d in result.Decisions.Values.Where(x => x.Accepted))
                            Expect(d.Date is not null && d.Date.Value.Year == 2026 && d.Date.Value.Month == 12,
                                $"日期无效：{d.Date}");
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
            var candidate = Path.Combine(dir.FullName, "报销单模板", "微信支付宝无票截图");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
