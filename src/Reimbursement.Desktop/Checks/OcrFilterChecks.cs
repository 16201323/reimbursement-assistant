using System.IO;
using System.Text;
using Reimbursement.Desktop.Services.Ocr;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 无票导入白名单闸门 + OCR 字段提取：自检覆盖
/// 1) PaymentBillClassifier（纯函数，离线确定）——黑名单拦截 + 降级放行：仅发票/客票、账单列表信号拦截，其余放行；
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
    // 交易列表/流水条目夹具（无任何详情页字段标签）：应被「列表条目形态」规则拦截（黄色）。
    private const string FxMeituanList = "美团美团《11月1日18：30一157．00";
    // 真实 OCR compact（探针抓取，禁止手编替换）：image6 美团交易列表（含两笔）、image61 老乡鸡列表单行。
    private const string FxListImage6 =
        "美团美匝11月3日11：55美团美团11月3日11：51一30．69一75．30";
    private const string FxListImage61 =
        "一76．00全1000墾冢快老乡鸡11月24日13：38";
    // 真实 OCR compact（探针抓取，禁止手编替换）：用户示例——打车订单列表、单张打车订单卡、单张酒店订单卡。
    private const string FxOrderRideList =
        "曹操特惠快车〉实时已完成¥10．77@点：中国移动通信集团安有限公司《六安分公司）内一单甴来一单角一单点：六站（进站囗}下单时间！2026．11．2311：4400发票365特惠快车〉实时起点：六安站．北落客平g2F．路边终点：中国动六妥分公司下单的间：2026．11．2311：190看发妥妥特选特惠快车〉亥时@点：磨店冢园。同德苑@门》西点：合南陈进站囗）下里时间！2026．11．2310℃7資看发票呼叫诉程呼叫返程呼瞓返程已完成¥12．3已完成¥23．75";
    private const string FxOrderRideSingle =
        "起点：莱朵LOFT酒店（周囗佳丽财富中心店）终点：周囗站下单时间：2026一11一1111：38更多查看发票风韵特选特惠快车〉实时再来一单已完成¥19．21呼叫返程";
    private const string FxOrderHotelSingle =
        "云际酒店（合肥高铁南站北广场店）优享影音大床房2026．11一12至2026一11．131间/1晚更名再次预订已成交¥123，36去评价";
    // 真实 OCR compact（探针抓取）：用户示例——美团交易列表（一张图 3 笔金额，文本较长，旧「列表条目形态」因长度≥70 漏拦）。
    private const string FxMultiAmountList =
        "美团美团11月26日19：29美团美团11月26日18：35扫二维码付款一给*Aa一王浩鹏11月26日17：56一74．50一72．00一35．00";
    // 真实 OCR compact（探针抓取，禁止手编替换）：用户示例——发票管理卡片（加油站「已开票/发票换开」，只有商户+金额+开票状态，非付款详情）。
    private const string FxInvoiceCard =
        "2026一11一0701：23：56已开票能源平遥南服务南区加油站Y461．15发票换开";
    // 真实 OCR compact 文本（本机探针抓取，禁止手编替换）：微信转账详情页，时间字段是「转账时间」而非「支付时间」。
    private const string FxWechatTransfer20 =
        "17：46账单扫二维码付款一给当前状态收款方备注付款方留支付方式转账时间转账单号账单服务5G到湛丶公子一300．00支付成功二维码收款淮北到周囗顺风车费用农业银行储蓄卡（5371）2026年11月9日17：14：2610001073012026110901692742370640O对订单有疑惑@申请电子凭证收款方服务囤收款方名片发起群收款与查看往来交易";
    private const string FxWechatTransfer52 =
        "当前状态收款方备注付款方留言支付方式转账时间转账单号扫二维码付款一给全国接单一700．00支付成功二维码收款潍坊卸车费农业银行储蓄卡（5371）2026年11月20日11：12：2710001073012026112001073560232589";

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

        // ========== 1) PaymentBillClassifier：黑名单拦截 + 降级放行（纯函数、离线） ==========
        Check("空/空白文本：降级放行（不拦截，由用户手动核对）", () =>
        {
            Expect(PaymentBillClassifier.Classify(null).Accepted, "null 应降级放行");
            Expect(PaymentBillClassifier.Classify(null).Reason is null, "null 放行时 Reason 应为 null");
            Expect(PaymentBillClassifier.Classify("   ").Accepted, "空白应降级放行");
        });

        Check("未命中任何强信号的普通文本也降级放行（避免拦死正常账单）", () =>
        {
            var r = PaymentBillClassifier.Classify("这是一段没有支付时间也没有发票字样的文字");
            Expect(r.Accepted, "普通文本应降级放行");
            Expect(r.Reason is null, "降级放行时 Reason 应为 null");
        });

        Check("命中任一账单详情强信号即放行（Reason 为 null）", () =>
        {
            foreach (var sig in new[] { "支付时间", "账单详情", "商户全称", "收款方全称", "转账时间", "交易时间" })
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

        Check("真实夹具：3 张付款账单全部放行", () =>
        {
            Expect(PaymentBillClassifier.Classify(FxAlipay38).Accepted, "支付宝账单38 未放行");
            Expect(PaymentBillClassifier.Classify(FxWechatPdd39).Accepted, "微信拼多多账单39 未放行");
            Expect(PaymentBillClassifier.Classify(FxWechatShop40).Accepted, "微信零食账单40 未放行");
        });

        Check("命中列表信号的账单列表/交易记录被拦截（黄色警示，不含「全部账单」以免误伤详情页）", () =>
        {
            foreach (var lst in new[] { "交易列表", "账单列表", "账单明细" })
            {
                var r = PaymentBillClassifier.Classify($"这是一段含 {lst} 的列表文字 一12．30");
                Expect(!r.Accepted, $"列表信号 {lst} 未被拦截");
            }
        });

        Check("列表条目形态：有金额有日期但无任何详情页字段标签 → 拦截（黄色警示）", () =>
        {
            foreach (var fx in new[] { FxMeituanList, FxListImage6, FxListImage61 })
            {
                var r = PaymentBillClassifier.Classify(fx);
                Expect(!r.Accepted, $"列表条目应被拦截却被放行：{fx}");
                Expect(r.Reason == "疑似交易列表/账单流水条目（非单笔付款详情，请到单笔付款详情页截图）", $"原因不对：{r.Reason}");
            }
        });

        Check("列表条目形态不误伤：短文本+有金额有日期，但凡含任一个详情页字段标签就放行", () =>
        {
            // 模拟一个简短但带「支付时间」标签的真实账单——必须放行（不能因文本短就拦）
            var r = PaymentBillClassifier.Classify("支付时间一12．302026年1月1日");
            Expect(r.Accepted, "带详情页标签的短文本不应被列表条目规则拦截");
        });

        Check("列表条目形态不滥拦：有金额但缺日期 → 降级放行（人工核对，不拦死）", () =>
        {
            // 缺日期时宁可不拦（可能是 OCR 漏读日期的真实账单），交人工核对
            var r = PaymentBillClassifier.Classify("美团一12．30");
            Expect(r.Accepted, "缺日期的文本不应被列表条目规则拦截");
        });

        Check("订单/列表页：含订单专属关键词（打车起点终点/酒店再次预订等）→ 拦截（黄色）", () =>
        {
            foreach (var fx in new[] { FxOrderRideList, FxOrderRideSingle, FxOrderHotelSingle })
            {
                var r = PaymentBillClassifier.Classify(fx);
                Expect(!r.Accepted, "订单页应被拦截却放行：" + fx[..Math.Min(30, fx.Length)]);
                Expect(r.Reason == "疑似订单/交易列表页（非单笔付款详情，请到单笔付款详情页截图）", "原因不对：" + r.Reason);
            }
        });

        Check("交易列表：一张图 ≥2 笔金额（多笔交易）→ 拦截，即便文本较长（旧列表条目规则因长度≥70 漏拦）", () =>
        {
            var r = PaymentBillClassifier.Classify(FxMultiAmountList);
            Expect(!r.Accepted, "多笔金额列表应被拦截");
            Expect(r.Reason == "疑似订单/交易列表页（非单笔付款详情，请到单笔付款详情页截图）", "原因不对：" + r.Reason);
        });

        Check("订单/列表规则不误伤：含详情页字段标签的真实账单（即便有 2 笔金额或订单词）→ 放行", () =>
        {
            // 真实账单可能有「已优惠/实付」两笔金额，但必带「支付时间」等详情标签 → 安全网放行
            Expect(PaymentBillClassifier.Classify("支付时间一30．00一5．002026年1月1日").Accepted, "带支付时间的两笔金额不应被拦");
            // 即便 OCR 误读出订单词，只要含详情标签也放行
            Expect(PaymentBillClassifier.Classify("支付时间交易单号起点终点一12．30").Accepted, "带详情标签不应被订单词规则拦");
        });

        Check("发票管理卡片：命中已开票/发票换开（只有商户+金额+开票状态）→ 拦截（黄色）", () =>
        {
            var r = PaymentBillClassifier.Classify(FxInvoiceCard);
            Expect(!r.Accepted, "发票管理卡片应被拦截");
            Expect(r.Reason == "疑似发票管理卡片（非单笔付款详情，请到付款详情页截图）", "原因不对：" + r.Reason);
        });

        Check("发票管理卡片规则不误伤：含已开票但同时带详情页字段标签 → 放行", () =>
        {
            // 真实账单详情页底部偶尔显示开票状态，但必带支付时间等详情标签 → 安全网放行
            Expect(PaymentBillClassifier.Classify("支付时间已开票收款方一12．30").Accepted, "带详情标签的已开票文本不应被拦");
        });

        // ========== 2) PaymentInfoExtractor：字段提取（纯函数、离线） ==========
        Check("空文本：日期和金额留空，类别默认其他费用", () =>
        {
            var e = PaymentInfoExtractor.Extract("");
            Expect(e.Date is null && e.Amount is null && e.Category == "其他费用", "空文本提取结果不对");
            e = PaymentInfoExtractor.Extract(null);
            Expect(e.Date is null && e.Amount is null && e.Category == "其他费用", "null 提取结果不对");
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

        Check("类别：购物截图落入其他费用", () =>
        {
            Expect(PaymentInfoExtractor.Extract(FxWechatPdd39).Category == "其他费用", "拼多多未判为其他费用");
            Expect(PaymentInfoExtractor.Extract(FxWechatShop40).Category == "其他费用", "零食店未判为其他费用");
        });

        Check("类别：住宿、车辆、交通优先，其余默认其他费用", () =>
        {
            Expect(PaymentInfoExtractor.Extract("酒店住宿 支付时间 2026-12-09").Category == "住宿费", "住宿规则应优先");
            Expect(PaymentInfoExtractor.Extract("停车费 支付时间 2026-12-09").Category == "车辆费", "车辆规则应优先");
            Expect(PaymentInfoExtractor.Extract("地铁 支付时间 2026-12-09").Category == "交通票据", "交通规则应优先");
            Expect(PaymentInfoExtractor.Extract(FxAlipay38).Category == "其他费用", "45 元订阅应预填其他费用");
        });

        Check("备注（付款方留言/备注）参与类别判断并透传 Note：顺风车→交通票据、卸车→其他费用", () =>
        {
            // 模拟 image20：微信转账详情，金额在前、留言在中、转账时间在后
            var e1 = PaymentInfoExtractor.Extract("一300．00 付款方留言 淮北到周口顺风车费用 转账时间 2026年11月9日");
            Expect(e1.Amount == 300.00m, $"金额应为 300.00，实际：{e1.Amount}");
            Expect(e1.Date == new DateTime(2026, 11, 9), $"日期应为 2026-11-09，实际：{e1.Date}");
            Expect(e1.Category == "交通票据", $"顺风车备注应判交通票据，实际：{e1.Category}");
            Expect(e1.Note == "淮北到周口顺风车费用", $"备注提取不对，实际：{e1.Note}");
            // 模拟 image52：备注「潍坊卸车费」
            var e2 = PaymentInfoExtractor.Extract("一700．00 付款方备注 潍坊卸车费 转账时间 2026年11月20日");
            Expect(e2.Amount == 700.00m, $"金额应为 700.00，实际：{e2.Amount}");
            Expect(e2.Date == new DateTime(2026, 11, 20), $"日期应为 2026-11-20，实际：{e2.Date}");
            Expect(e2.Category == "其他费用", $"卸车备注应判其他费用，实际：{e2.Category}");
            Expect(e2.Note == "潍坊卸车费", $"备注提取不对，实际：{e2.Note}");
        });

        Check("备注：双列布局按位置配对取真实值（不取标签）——模拟 image52/image20 版面", () =>
        {
            // 微信详情页是左标签列 / 右值列，标签与值同行同 Y；紧凑文本里两者不相邻，
            // 纯文本会取到标签本身。构造与真实 OCR 一致的行/词位置（坐标取自本机探针），验证位置配对。
            // image52：标签「付款方留言」(Y=868) → 右列同 Y 值「潍坊卸车费」
            var lines52 = new List<PaymentInfoExtractor.OcrLine>
            {
                Line("当前状态", Tok("当",100,700), Tok("前",139,700), Tok("状",181,700), Tok("态",223,700)),
                Line("收款方备注", Tok("收",99,784), Tok("款",139,784), Tok("方",181,784), Tok("备",223,784), Tok("注",265,784)),
                Line("付款方留言", Tok("付",97,868), Tok("款",139,868), Tok("方",181,868), Tok("留",224,868), Tok("言",264,868)),
                Line("支付方式", Tok("支",98,952), Tok("付",138,952), Tok("方",181,952), Tok("式",223,952)),
                Line("支付成功", Tok("支",359,700), Tok("付",399,700), Tok("成",442,700), Tok("功",484,700)),
                Line("二维码收款", Tok("二",359,784), Tok("维",400,784), Tok("码",441,784), Tok("收",485,784), Tok("款",525,784)),
                Line("潍坊卸车费", Tok("潍",358,868), Tok("坊",400,868), Tok("卸",442,868), Tok("车",485,868), Tok("费",526,868)),
                Line("农业银行储蓄卡", Tok("农",359,952), Tok("业",400,952), Tok("银",442,952), Tok("行",483,952)),
            };
            var e52 = PaymentInfoExtractor.Extract(FxWechatTransfer52, lines52);
            Expect(e52.Note == "潍坊卸车费", $"image52 备注应为「潍坊卸车费」，实际：{e52.Note}");

            // image20：OCR 把「付款方留言」漏读成「付款方留」(Y=1187) → 仍应取到右列同 Y 值「淮北到周囗顺风车费用」
            var lines20 = new List<PaymentInfoExtractor.OcrLine>
            {
                Line("当前状态", Tok("当",100,1020), Tok("前",139,1020), Tok("状",181,1020), Tok("态",223,1020)),
                Line("收款方备注", Tok("收",99,1104), Tok("款",139,1104), Tok("方",181,1104), Tok("备",223,1104), Tok("注",264,1104)),
                Line("付款方留", Tok("付",97,1187), Tok("款",139,1187), Tok("方",181,1187), Tok("留",224,1187)),
                Line("支付方式", Tok("支",98,1271), Tok("付",138,1271), Tok("方",181,1271), Tok("式",223,1271)),
                Line("支付成功", Tok("支",359,1019), Tok("付",399,1019), Tok("成",442,1019), Tok("功",484,1020)),
                Line("二维码收款", Tok("二",359,1108), Tok("维",400,1103), Tok("码",441,1105), Tok("收",485,1103), Tok("款",525,1103)),
                Line("淮北到周囗顺风车费用", Tok("淮",359,1187), Tok("北",400,1187), Tok("到",442,1187), Tok("周",484,1189), Tok("囗",528,1191), Tok("顺",567,1188), Tok("风",609,1189), Tok("车",651,1187), Tok("费",693,1187), Tok("用",734,1189)),
                Line("农业银行储蓄卡", Tok("农",359,1271), Tok("业",400,1272), Tok("银",442,1272), Tok("行",484,1272)),
            };
            var e20 = PaymentInfoExtractor.Extract(FxWechatTransfer20, lines20);
            Expect(e20.Note == "淮北到周囗顺风车费用", $"image20 备注应为「淮北到周囗顺风车费用」，实际：{e20.Note}");

            // 无位置信息时降级纯文本：单列相邻布局应仍取到值（回归原逻辑）
            var eSingle = PaymentInfoExtractor.Extract("一700．00 付款方备注 潍坊卸车费 转账时间 2026年11月20日", null);
            Expect(eSingle.Note == "潍坊卸车费", $"单列备注应为「潍坊卸车费」，实际：{eSingle.Note}");
        });

        Check("真实 OCR 夹具 image20：微信转账详情（转账时间）放行，金额300/日期2026-11-09/顺风车→交通票据", () =>
        {
            Expect(PaymentBillClassifier.Classify(FxWechatTransfer20).Accepted, "image20 应放行（不在黑名单）");
            var e = PaymentInfoExtractor.Extract(FxWechatTransfer20);
            Expect(e.Amount == 300.00m, $"金额应为 300.00，实际：{e.Amount}");
            Expect(e.Date == new DateTime(2026, 11, 9), $"日期应为 2026-11-09，实际：{e.Date}");
            Expect(e.Category == "交通票据", $"顺风车应判交通票据，实际：{e.Category}");
        });

        Check("真实 OCR 夹具 image52：微信转账详情放行，金额700/日期2026-11-20/卸车→其他费用", () =>
        {
            Expect(PaymentBillClassifier.Classify(FxWechatTransfer52).Accepted, "image52 应放行（不在黑名单）");
            var e = PaymentInfoExtractor.Extract(FxWechatTransfer52);
            Expect(e.Amount == 700.00m, $"金额应为 700.00，实际：{e.Amount}");
            Expect(e.Date == new DateTime(2026, 11, 20), $"日期应为 2026-11-20，实际：{e.Date}");
            Expect(e.Category == "其他费用", $"卸车应判其他费用，实际：{e.Category}");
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

                        // 已知 12 月付款账单真值 {9.90, 28.96, 45.00} 必须被正确识别（子集断言：目录新增其他月份样本不破坏）
                        var amounts = result.Decisions.Values
                            .Where(d => d.Accepted && d.Amount is not null)
                            .Select(d => d.Amount!.Value)
                            .OrderBy(v => v)
                            .ToList();
                        var known = new HashSet<decimal> { 9.90m, 28.96m, 45.00m };
                        Expect(known.IsSubsetOf(amounts),
                            $"未识别到已知 12 月账单金额：{string.Join(",", known.Except(amounts))}。实际全部：{string.Join(",", amounts)}");
                        // 其余放行样本金额应 > 0（有效账单）
                        Expect(amounts.All(a => a > 0), $"存在非正金额：{string.Join(",", amounts.Where(a => a <= 0))}");

                        // 日期全部非空且为 2026 年（月份不限：闸门只负责 OCR 识别与放行，是否纳入本月由 VM 的 IsEligible 按任务月过滤）
                        foreach (var d in result.Decisions.Values.Where(x => x.Accepted))
                            Expect(d.Date is not null && d.Date.Value.Year == 2026,
                                $"日期无效：{d.Date}");
                    });
                    var subscription = images.FirstOrDefault(path =>
                        Path.GetFileName(path) == "微信图片_20261211090228_38_44.jpg");
                    if (subscription is not null)
                    {
                        Check("真实 45 元订阅截图预填其他费用", () =>
                        {
                            var decision = result.Decisions[subscription];
                            Expect(decision.Accepted && decision.Amount == 45m && decision.Category == "其他费用",
                                $"订阅截图应放行并预填其他费用，实际金额={decision.Amount}，类别={decision.Category}");
                        });
                    }
                }
            }
        }

        // ========== 5) 可选：真实样本备注回归（image20/image52，引擎/样本缺失则 SKIP，不 FAIL） ==========
        // 端到端走 NoInvoiceImageGate → PaymentInfoExtractor 的位置配对路径，验证真实截图备注取到值而非标签。
        var sampleRoot = ResolveSampleDir();
        if (sampleRoot is not null)
        {
            var wlDir = Path.Combine(Directory.GetParent(sampleRoot)!.FullName, "李富2026年11月报销-无票截图");
            var img20 = Path.Combine(wlDir, "image20.png");
            var img52 = Path.Combine(wlDir, "image52.png");
            if (File.Exists(img20) && File.Exists(img52))
            {
                var noteResult = await NoInvoiceImageGate.Shared.FilterAsync(new[] { img20, img52 }, CancellationToken.None);
                if (noteResult.EngineAvailable)
                {
                    Check("真实样本：image20/image52 备注提取到付款方留言真实值（非标签文本）", () =>
                    {
                        noteResult.Decisions.TryGetValue(img20, out var d20);
                        Expect(d20 is not null && d20.Accepted, "image20 应被放行");
                        Expect(d20!.Note == "淮北到周囗顺风车费用", $"image20 备注应为「淮北到周囗顺风车费用」，实际：{d20.Note}");
                        noteResult.Decisions.TryGetValue(img52, out var d52);
                        Expect(d52 is not null && d52.Accepted, "image52 应被放行");
                        Expect(d52!.Note == "潍坊卸车费", $"image52 备注应为「潍坊卸车费」，实际：{d52.Note}");
                    });
                }
                else output.AppendLine("SKIP 真实样本备注回归：OCR 引擎不可用");
            }
        }

        return (failures, output.ToString());
    }

    // 构造 OCR 词/行快照的简写（仅自检用，坐标来自本机 WinRT OCR 探针）
    private static PaymentInfoExtractor.OcrToken Tok(string text, double x, double y, double w = 40, double h = 38)
        => new(text, x, y, w, h);
    private static PaymentInfoExtractor.OcrLine Line(string text, params PaymentInfoExtractor.OcrToken[] words)
        => new(text, words);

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
