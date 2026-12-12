using System.Text.Json;
using System.Diagnostics;

if(args.Length == 2 && args[0] == "--finance-name")
{
    var metadata = FinancePdfNames.Read(args[1]);
    Console.WriteLine(JsonSerializer.Serialize(new { metadata, filename = FinancePdfNames.Format(1, metadata) }));
    return 0;
}

if(args.Length==3 && args[0]=="--long-amount")return LongAmountChecks.Run(args[1],args[2]);

if (args.Length == 4 && args[0] == "--office-resave")
{
    OfficeResave.Run(args[1], args[2], args[3]); Console.WriteLine("PASS native Office resave"); return 0;
}

if (args.Length == 2 && args[0] == "--layout")
{
    foreach (var page in RecognitionDocument.Read(args[1]).Pages)
    foreach (var line in page.Lines)
        Console.WriteLine(JsonSerializer.Serialize(new { y = line.Y, text = line.Text, glyphs = line.Glyphs.OrderBy(g => g.X).Select(g => new { g.Text, g.X }) }));
    return 0;
}

if (args.Length == 1 && args[0] == "--subtypes")
{
    var wine = RecognitionClassification.Classify([new InvoiceItem("*酒*白酒",100,0,"",1,0,0,0,0)],new(false,false,[]));
    if (wine.Subtype != "其他商品或服务") throw new Exception("酒类必须合并到其他商品或服务");
    if (ConsumptionTypes.Categories.Keys.Contains("酒类购货") || ConsumptionTypes.Categories.Keys.Contains("铁路乘车")) throw new Exception("旧子类不能显示");
    var toll = RecognitionClassification.Classify([new InvoiceItem("*通行费*高速公路通行费",100,0,"",1,0,0,0,0)],new(false,false,[]));
    var parking = RecognitionClassification.Classify([new InvoiceItem("*停车服务*停车费",100,0,"",1,0,0,0,0)],new(false,false,[]));
    if (toll.Subtype != "道路通行" || parking.Subtype != "停车" || toll.Category != "车辆费" || parking.Category != "车辆费") throw new Exception("通行与停车映射错误");
    var order = new[] { "住宿费", "车辆费", "交通票据", "其他费用" };
    var indexes = ConsumptionTypes.Categories.Values.Select(c => Array.IndexOf(order,c)).ToArray();
    if (!indexes.SequenceEqual(indexes.Order())) throw new Exception("子类未按报销大类排序");
    if (ConsumptionTypes.Canonical("酒类购货") != "其他商品或服务" || ConsumptionTypes.Canonical("铁路乘车") != "铁路") throw new Exception("旧子类兼容错误");
    Console.WriteLine("PASS 子类合并、选项排序、通行停车映射及旧名称兼容"); return 0;
}

var output = Environment.GetEnvironmentVariable("RECOGNITION_TEST_OUTPUT") ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/recognition-checks"));
Directory.CreateDirectory(output);
var results = new List<object>(); int failures = 0;
void Check(string name, Action action)
{
    try { action(); results.Add(new { name, passed = true }); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; results.Add(new { name, passed = false, error = ex.Message }); Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
void Expect(bool value, string message) { if (!value) throw new Exception(message); }
string Make(string name, string[]? items = null, string buyer = "测试购买公司", string tax = "91340102MAKN8GLW7H", bool passenger = false, string title = "电子发票（普通发票）", string note = "", string destination = "酒店停车场", bool header = true, string? secondNumber = null, bool continuation = false, decimal gross = 100m, bool fuel = false, string date = "2026-12-03", bool wrap = false, string? reference = null, bool conflictingNumber = false, int? nights = null, string treatmentText = "免税", string taxAsterisk = "***", double totalLabelOffset = 0, bool split = false, int headerShift = 0, int detailShift = 0, bool conflict = false, string[]? railLines = null)
{
    var pages = new List<List<object[]>>();
    void Page(string number, int pageNumber)
    {
        var content = new List<object[]>(); pages.Add(content);
        void Put(string value, double x, double y) { if (value.Length > 0) content.Add([value, x, y]); }
        Put(title, 250, 560); Put("发票号码：" + number, 550, 540); Put("开票日期：2026年12月07日", 550, 520);
        if (railLines != null)
        {
            Put("电子客票号：123456789112345", 40, 400);
            Put("购买方名称：" + buyer + "统一社会信用代码：" + tax, 40, 145);
            for (int i = 0; i < railLines.Length; i++) Put(railLines[i], 40, 370 - i * 22);
            return;
        }
        if (fuel) Put("成品油", 40, 535);
        if (reference != null) Put((conflictingNumber ? "发票号码：" : "原发票号码：") + reference, 40, 510);
        Put("购买方信息", 20, 480); Put("销售方信息", 440, 480);
        Put("名称：" + buyer, 40, 460); Put("名称：测试酒店停车场销售公司", 460, 460);
        Put("统一社会信用代码/纳税人识别号：" + tax, 40, 435);
        Put("统一社会信用代码/纳税人识别号：91360108MA35KGBT7H", 440, 415);
        if (header)
        {
            Put("项目名称", 40, 390);
            if (nights != null) { Put("单位", 260, 390); Put("数量", 360, 390); Put("晚", 260, 365); Put(nights.Value.ToString(), 360, 365); }
            Put("金额", 540, 390 + headerShift); Put("税率/征收率", 630, 390); Put("税额", 760, 390);
            var names = items ?? ["*生产生活服务*房费"];
            for (int i = 0; i < names.Length; i++) { Put(wrap ? names[i][..^1] : names[i], 40, 365 - i * 20); Put(((continuation ? 50m : 100m) / names.Length).ToString("F2"), 540, 365 + detailShift - i * 20); Put(treatmentText, 630, 365 - i * 20); Put(taxAsterisk, 760, 365 - i * 20); }
            if (wrap) Put(names[^1][^1..], 40, 350 - (names.Length - 1) * 20);
            // 合计标签可相对金额行偏移（模拟部分发票把标签与金额渲染在基线略有偏差的两行）
            if (split) { Put("合",40,290); Put("计",50,286); }
            else Put("合计", 40, 290 + totalLabelOffset);
            if (conflict) Put("￥900.00",540,295);
            Put("￥100.00", 540, 290); Put(taxAsterisk, 760, 290);
        }
        if (passenger)
        {
            Put("旅客运输服务", 40, 535); Put("出行人", 40, 270); Put("出行日期", 260, 270); Put("出发地", 410, 270); Put("到达地", 560, 270); Put("交通工具类型", 710, 270);
            Put("测试人", 40, 245); Put(date, 260, 245); Put("地下停车场", 410, 245); Put(destination, 560, 245); Put("出租车", 710, 245);
        }
        Put("价税合计（大写）壹佰圆整", 40, 180); Put("（小写）￥" + gross.ToString("F2"), 560, 180);
        Put("备注：" + note, 40, 140); Put("仅供软件测试，不用于报销", 40, 80);
        if (continuation) Put($"第{pageNumber}页/共2页", 600, 60);
    }
    Page("26300000000000000001", 1); if (secondNumber != null || continuation) Page(secondNumber ?? "26300000000000000001", 2);
    return MakePdf(name, pages);
}
string MakePdf(string name, List<List<object[]>> pages)
{
    var path = Path.Combine(output, name + ".pdf");
    var start = new ProcessStartInfo("python") { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    start.ArgumentList.Add("-X"); start.ArgumentList.Add("utf8");
    start.ArgumentList.Add(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../make_fixture.py")));
    start.ArgumentList.Add(path);
    using var process = Process.Start(start)!;
    process.StandardInput.Write(JsonSerializer.Serialize(pages)); process.StandardInput.Close();
    var error = process.StandardError.ReadToEnd(); process.WaitForExit();
    if (process.ExitCode != 0) throw new Exception("测试PDF生成失败：" + error);
    return path;
}
Invoice Parse(string path) => Invoices.Parse(new(path, Path.GetFileName(path), Invoices.Hash(File.ReadAllBytes(path))));
void Reject(string path, string fragment)
{
    try { Parse(path); throw new Exception("错误放行，应拒绝：" + fragment); }
    catch (InvalidDataException ex) { Expect(ex.Message.Contains(fragment), "失败原因应含" + fragment + "，实际：" + ex.Message); }
}
Check("备注中的项目名称不属于表头",()=>Expect(Parse(Make("noteHeader",note:"项目名称:合规测试")).Amount==100,"备注污染表头"));
Check("合计错位九点",()=>Expect(Parse(Make("offset9",totalLabelOffset:-9)).Amount==100,"错位金额"));
Check("合计断字",()=>Expect(Parse(Make("splitLabel",split:true)).Amount==100,"断字金额"));
Check("表头与项目金额各自错行",()=>Expect(Parse(Make("shiftColumns",headerShift:4,detailShift:4)).Amount==100,"错行金额"));
Check("相邻冲突合计不可放行",()=>Reject(Make("duplicateAmount",totalLabelOffset:-4,conflict:true),"合计"));
Check("房费认定住宿", () => Expect(Parse(Make("room")).Category == "住宿费", "房费被错归其他"));
Check("住宿费认定住宿", () => Expect(Parse(Make("stay", ["*生产生活服务*住宿费"])).Category == "住宿费", "住宿费被错归其他"));
Check("行程停车场不影响打车", () => { var i = Parse(Make("taxi", ["*交通运输服务*客运服务费"], passenger: true)); Expect(i.Category == "交通票据" && i.Date == "2026-12-03", "行程污染分类或日期错误"); });
Check("卖方及备注不影响餐饮", () => Expect(Parse(Make("food", ["*生产生活服务*餐饮"], note: "住宿服务、汽油、停车")).Category == "其他费用", "备注污染分类"));
Check("财务导出命名提取销方不混入购方", () =>
{
    var path = Make("finance-seller");
    var metadata = FinancePdfNames.Read(path);
    Expect(metadata.Seller == "测试酒店停车场销售公司", "销方提取错误：" + metadata.Seller);
    Expect(metadata.Number.Length == 20 && metadata.Amount == 100m, "命名票号或价税合计错误");
    Expect(FinancePdfNames.Format(3, metadata) == $"03_{metadata.Number}_测试酒店停车场销售公司_100.00.pdf", "完整导出名称不符");
});
Check("财务命名失败票仍独立提取可确认字段", () =>
{
    var metadata = FinancePdfNames.Read(Make("finance-missing-buyer", buyer: "", tax: ""));
    Expect(metadata.Seller == "测试酒店停车场销售公司" && metadata.Number.Length == 20 && metadata.Amount == 100m, "缺购方时命名字段丢失：" + JsonSerializer.Serialize(metadata));
});
Check("缺失购方名称拒绝", () => Reject(Make("no-buyer", buyer: ""), "购买方名称"));
Check("缺失购方税号不得取卖方税号", () => Reject(Make("no-tax", tax: ""), "购买方税号"));
Check("异常税号长度拒绝", () => Reject(Make("short-tax", tax: "123456"), "购买方税号"));
Check("购买方两项缺失时保留其余已读字段", () =>
{
    var path = Make("partial-without-buyer", buyer: "", tax: "");
    Reject(path, "购买方名称栏未读到内容；购买方税号栏未读到内容");
    var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var partial = RecognitionInvoices.TryInspectPartial(input);
    Expect(partial is { Number: { Length: 20 }, IssueDate: "2026-12-07", Amount: 100m, Category: "住宿费", Buyer: null, TaxNumber: null },
        "失败后丢失可读字段或填入未读值");
    var draft = RecognitionCorrections.Inspect(input);
    Expect(draft.Values.Number == partial!.Number && draft.Values.Amount == 100m && draft.Values.Category == "住宿费"
        && draft.Values.Subtype == "住宿",
        "人工纠正未带入相同的待核对字段");
});
Check("未知模板不能默认通用", () => Reject(Make("unknown", title: "普通业务凭证"), "票面"));
string MakeAir(string name, string total = "CNY1065.00", string taxNumber = "91340102MAKN8GLW7H",
    string status = "正常", string? secondFlight = null, string number = "26300000000000000031")
{
    // Monetary and journey cells follow the layout in Ministry of Finance figure 6-21.
    List<object[]> cells =
    [
        ["电子发票（航空运输电子客票行程单）", 250, 560], ["国内国际标识：国内", 40, 540],
        ["开票状态：" + status, 633, 540], ["发票号码：" + number, 625, 522, 8],
        ["旅客姓名", 40, 484], ["有效身份证件号码", 222, 484], ["签注", 480, 484],
        ["测试旅客", 40, 467], ["000000********1234", 222, 467],
        ["承运人", 215, 441], ["航班号", 272, 441], ["座位等级", 322, 441],
        ["日期", 391, 441], ["时间", 453, 441], ["客票级别/客票类别", 502, 441],
        ["自：北京", 40, 420], ["测试航空", 210, 420], ["CZ3128", 269, 420, 7], ["E", 337, 420],
        ["2026年12月05日", 375, 420, 6], ["15:55", 451, 420], ["ABCD", 504, 420],
        ["至：长沙", 40, 393],
        ["票价", 217, 330], ["燃油附加费", 301, 330], ["增值税税率", 389, 330],
        ["增值税税额", 476, 330], ["民航发展基金", 565, 330], ["其他税费", 665, 330], ["合计", 754, 330],
        ["CNY912.84", 218, 314, 7], ["CNY18.35", 302, 314, 7], ["9%", 390, 314],
        ["CNY83.81", 477, 314, 7], ["CNY50.00", 566, 314, 7], ["CNY0", 666, 314, 7], [total, 755, 314, 7],
        ["电子客票号码：7840000000012", 40, 283], ["保险费：25.00", 752, 283],
        ["填开单位：测试航空有限公司", 269, 259], ["填开日期：2026年12月07日", 640, 259],
        ["购买方名称：合肥诚纬科技有限公司", 40, 220], ["统一社会信用代码/纳税人识别号：" + taxNumber, 410, 220],
        ["合成测试票，仅用于软件测试", 40, 180]
    ];
    if (secondFlight != null)
        cells.AddRange([["CZ3129", 269, 393, 7], ["E", 337, 393], [secondFlight, 375, 393, 6], ["10:55", 451, 393]]);
    return MakePdf(name, [cells]);
}
Check("财政部票样版式识别航空行程单，税额入合计而保险费独立", () =>
{
    var path = MakeAir("air-ministry");
    var invoice = Parse(path);
    Expect(invoice is { Amount: 1065m, Date: "2026-12-05", IssueDate: "2026-12-07", DateSource: "乘机日期", Category: "交通票据" }
        && invoice.Recognition?.Subtype == "航空乘机" && invoice.Recognition.Items.Single().TaxAmount == 83.81m,
        "航空汇总、税额、乘机日期或类别错误");
    Expect(BusinessRules.Validate(invoice, new AppSettings().Companies.Single(), "2026-12") == "可报销", "诚纬当月航空行程单无法纳入");
    Expect(FinancePdfNames.Read(path, invoice).Seller == "测试航空有限公司", "填开单位未用于财务命名");
});
Check("航空行程单合计少一分拒绝", () => Reject(MakeAir("air-bad-total", total: "CNY1064.99"), "合计与"));
Check("航空行程单同月多航段按首程日期", () =>
    Expect(Parse(MakeAir("air-same-month", secondFlight: "2026年12月03日")).Date == "2026-12-03", "首程日期错误"));
Check("航空行程单跨月需确认", () => Reject(MakeAir("air-cross-month", secondFlight: "2026年11月30日"), "跨月"));
Check("航空行程单已红冲拒绝", () => Reject(MakeAir("air-red", status: "已红冲"), "红"));
Check("航空行程单缺税号仍保留金额和乘机日期", () =>
{
    var path = MakeAir("air-no-tax", taxNumber: "");
    Reject(path, "购买方税号");
    var partial = RecognitionInvoices.TryInspectPartial(new(path, "test", Invoices.Hash(File.ReadAllBytes(path))));
    Expect(partial is { Amount: 1065m, Date: "2026-12-05", TaxNumber: null }, "航空失败票字段未保留");
});
Check("标题铁路但结构不符拒绝", () => Reject(Make("false-rail", title: "电子发票（铁路电子客票）"), "铁路"));
string MakeRefund(string name, params string[] lines) =>
    Make(name, title: "电子发票（铁路电子客票）", railLines: lines);
Check("铁路退票费同时有退票日期也使用原开车日期", () =>
{
    var invoice = Parse(MakeRefund("rail-refund-date", "退票费：￥2.00", "退票日期：2026年11月30日", "2026年12月01日10:30开"));
    Expect(invoice is { Amount: 2m, Date: "2026-12-01", DateSource: "原开车日期", Category: "交通票据" },
        "退票费或归属日期错误");
});
Check("铁路退票费归属取跨月原开车日期", () =>
{
    var invoice = Parse(MakeRefund("rail-refund-issued", "退票费：￥2.00", "2026年11月30日10:30开"));
    Expect(invoice is { Amount: 2m, Date: "2026-11-30", IssueDate: "2026-12-07", DateSource: "原开车日期" }, "退票费未按跨月原开车日归属");
});
Check("铁路退票费缺原开车日期不使用开票日期", () =>
    Reject(MakeRefund("rail-refund-no-travel", "退票费：￥2.00"), "原开车日期"));
Check("铁路退票费读取带标签的原乘车日期", () =>
    Expect(Parse(MakeRefund("rail-refund-labeled-travel", "退票费：￥2.00", "原乘车日期：2026年11月30日")).Date == "2026-11-30",
        "漏读明确标注的原乘车日期"));
Check("铁路退票费原开车日期矛盾时拒绝", () =>
    Reject(MakeRefund("rail-refund-date-conflict", "退票费：￥2.00", "原乘车日期：2026年11月30日", "2026年12月01日10:30开"), "原开车日期存在冲突"));
Check("手动纠正不能把铁路退票费改到开票日", () =>
{
    var invoice = Parse(MakeRefund("rail-refund-manual-date", "退票费：￥2.00", "2026年11月30日10:30开"));
    var input = new InputPdf(invoice.Path, invoice.Origin, invoice.Sha256);
    var edit = InvoiceValues.From(invoice) with { Date = invoice.IssueDate };
    try
    {
        RecognitionCorrections.Apply(input, new(edit, "回归测试使用开票日期"));
        throw new Exception("人工纠正错误采用开票日");
    }
    catch (InvalidDataException ex) { Expect(ex.Message.Contains("原开车日期"), ex.Message); }
});
Check("铁路退票费与票价冲突拒绝", () => Reject(MakeRefund("rail-refund-conflict", "退票费：￥2.00", "票价：￥24.00"), "同时存在票价和退票费"));
Check("铁路退票费为零拒绝", () => Reject(MakeRefund("rail-refund-zero", "退票费：￥0.00"), "退票费必须为正数"));
Check("铁路负数退款拒绝", () => Reject(MakeRefund("rail-refund-negative", "退票费：￥-2.00"), "铁路退票费"));
Check("缺少项目结构拒绝", () => Reject(Make("no-items", header: false), "项目"));
// 通用兜底后，合法“*大类*明细”但大类未覆盖的项目不再失败，归其他商品或服务
Check("未知大类项目兜底归其他商品或服务", () => { var i = Parse(Make("unknown-item", ["*未定义类别*不明确费用"])); Expect(i.Category == "其他费用" && i.Recognition?.Subtype == "其他商品或服务", "未知大类未兜底归其他商品或服务"); });
Check("单条项目冲突拒绝", () => Reject(Make("conflicting-item", ["*生产生活服务*住宿费餐饮费"]), "冲突"));
Check("独立多条混合费用整体归其他", () => Expect(Parse(Make("mixed", ["*生产生活服务*住宿费", "*生产生活服务*餐饮费"])).Category == "其他费用", "未执行混合整票规则"));
// 无业务依据的客运费不能认定为交通票据，按通用兜底归其他费用（不再直接拒绝）
Check("交通泛称无业务依据兜底归其他费用", () => { var i = Parse(Make("generic-transport", ["*交通运输服务*客运服务费"])); Expect(i.Category == "其他费用" && i.Recognition?.Subtype == "其他商品或服务", "无依据客运费被误认交通票据或未兜底"); });
Check("备注伪铁路不能改票种", () => Expect(Parse(Make("rail-in-note", ["*生产生活服务*餐饮费"], note: "电子客票号：12345，铁路电子客票")).Category == "其他费用", "备注触发铁路分支"));
Check("后页独立发票拒绝", () => Reject(Make("two-invoices", secondNumber: "26300000000000000002"), "含多张发票"));
Check("含多张独立发票时不生成单票的待核对字段", () =>
{
    var path = Make("partial-two-invoices", secondNumber: "26300000000000000002");
    var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    Expect(RecognitionInvoices.TryInspectPartial(input) is null, "多张独立发票被合并成了单票信息");
});
Check("同号完整票重复页面拒绝避免重复项目", () => Reject(Make("repeat-page", secondNumber: "26300000000000000001"), "重复"));
Check("同票明确分页完整提取并核对全票金额", () => { var i = Parse(Make("continuation", continuation: true)); Expect(i.Pages == 2 && i.Amount == 100m && i.Category == "住宿费", "同票续页被拒或重复金额"); });
Check("金额勾稽不一致拒绝", () => Reject(Make("bad-gross", gross: 99m), "不一致"));
// 回归：免税/零税率发票的税额列与合计行税额显示为单个星号（*）而非 *** 时必须能识别（电信服务等票种）
Check("免税单星税额仍可识别", () => { var i = Parse(Make("tax-single-star", taxAsterisk: "*", treatmentText: "*")); Expect(i.Amount == 100m && i.Category == "住宿费" && i.Recognition!.Items[0].TaxAmount == null, "单星免税票识别失败：" + JsonSerializer.Serialize(i)); });
// 回归：部分发票把「合计」标签与金额渲染在基线略有偏差（>行合并容差）的两行，需合并后识别合计行
Check("合计标签与金额拆行仍可识别", () => { var i = Parse(Make("total-split", totalLabelOffset: -5)); Expect(i.Amount == 100m && i.Category == "住宿费", "合计行拆行识别失败：" + JsonSerializer.Serialize(i)); });
Check("成品油标识与餐饮冲突拒绝", () => Reject(Make("fuel-food", ["*生产生活服务*餐饮费"], fuel: true), "冲突"));
Check("明确入住日期优先", () => Expect(Parse(Make("stay-date", note: "入住日期：2026年11月30日")).Date == "2026-11-30", "没有采用入住首日"));
Check("明确消费日期优先", () => Expect(Parse(Make("food-date", ["*生产生活服务*餐饮费"], note: "消费日期：2026-12-02")).Date == "2026-12-02", "没有采用消费日期"));
Check("无效行程日期不能静默回退", () => Reject(Make("bad-date", ["*交通运输服务*客运服务费"], passenger: true, date: "2026-13-03"), "日期"));
Check("项目换行完整重建", () => Expect(Parse(Make("wrapped-item", ["*生产生活服务*住宿费"], wrap: true)).Category == "住宿费", "项目换行丢失"));
// 未知大类不能只凭明细里的“住宿费”字样认定住宿，按通用兜底归其他费用
Check("未知类别不能凭住宿字样认定住宿", () => { var i = Parse(Make("unknown-service-group", ["*不明确类别*住宿费"])); Expect(i.Category == "其他费用" && i.Recognition?.Subtype == "其他商品或服务", "明细含住宿费字样被误认住宿"); });
// 印刷品是税收分类商品大类，未命中子类白名单时按通用兜底归“其他商品或服务”，不再识别失败
Check("未覆盖大类印刷品兜底归其他商品或服务", () =>
{
    var cat = RecognitionClassification.Classify([new InvoiceItem("*印刷品*得力22011KPJ101凭证装订盒(混)(10个/袋)", 45.73m, 5.95m, "13%", 1, 0, 0, 0, 0)], new(false, false, []));
    Expect(cat.Category == "其他费用" && cat.Subtype == "其他商品或服务", "印刷品未兜底归其他商品或服务：" + cat.Category + "/" + cat.Subtype);
});
Check("工具其他不能擅自认定打车子类", () =>
{
    var item = new InvoiceItem("*交通运输服务*客运服务费", 100m, 0m, "0%", 1, 0, 0, 100, 10);
    var result = RecognitionClassification.Classify([item], new(true, false, ["其他"]));
    Expect(result.Category == "交通票据" && result.Subtype == "旅客运输（工具未细分）", "不明确工具被擅自认成打车");
});
Check("住宿入住日期优先于其他消费日期", () => Expect(Parse(Make("stay-priority", note: "入住日期：2026-11-30；消费日期：2026-12-02")).Date == "2026-11-30", "入住日期优先级被其他日期覆盖"));
Check("空交通工具证据不能认定打车", () =>
{
    var item = new InvoiceItem("*交通运输服务*客运服务费", 100m, 0m, "0%", 1, 0, 0, 100, 10);
    var result = RecognitionClassification.Classify([item], new(true, false, []));
    Expect(result.Subtype != "打车", "空证据集合被视为符合打车");
});
Check("汽油添加剂不能识别为加油", () => Reject(Make("fuel-additive", ["*汽油*汽油添加剂"]), "分类"));
Check("餐饮设备租赁不能识别为餐饮", () => Reject(Make("food-equipment", ["*生产生活服务*餐饮设备租赁"]), "分类"));
Check("出租车维修不能识别为打车", () => Reject(Make("taxi-maintenance", ["*交通运输服务*出租车维修"]), "分类"));
Check("机票代理服务不能识别为实际乘机", () => Reject(Make("flight-agency", ["*交通运输服务*机票代理服务"]), "分类"));
Check("会议设备租赁不能识别为会议服务", () => Reject(Make("meeting-equipment", ["*现代服务*会议服务设备租赁"]), "分类"));
// “汽油添加剂”大类与“汽油”不符，不能认定加油；按通用兜底归其他费用（不再直接拒绝）
Check("汽油添加剂大类不能误判加油且兜底归其他", () => { var i = Parse(Make("fuel-group", ["*汽油添加剂*95号汽油"])); Expect(i.Category == "其他费用" && i.Recognition?.Subtype != "加油", "汽油添加剂被误判加油"); });
Check("单票关联原票号不能误报多张", () => Expect(Parse(Make("reference-number", reference: "26300000000000000002")).Number == "26300000000000000001", "关联原票号被认成本票"));
Check("无独立票面证据的双号码只报身份冲突", () => Reject(Make("identity-conflict", reference: "26300000000000000002", conflictingNumber: true), "身份冲突"));
Check("住宿缺天数默认减一天", () => { var i = Parse(Make("stay-default")); Expect(i.Date == "2026-12-06" && i.DateSource.Contains("推算"), "未按默认1天推算"); });
Check("住宿明确两晚反推两天", () => Expect(Parse(Make("stay-nights", nights: 2)).Date == "2026-12-05", "未使用明确晚数"));
Check("住宿笼统消费日期不能代替入住日", () => Expect(Parse(Make("stay-consumption", nights: 2, note: "消费日期：2026-12-07")).Date == "2026-12-05", "把笼统消费日期当入住日期"));
Check("多个入住日期冲突需人工确认", () => Reject(Make("stay-conflict", note: "入住日期：2026-12-01；入住日期：2026-12-03"), "入住日期"));
Check("未知项目可人工纠正并重放保留审计", () =>
{
    // 通用兜底后，有“*大类*”前缀但未覆盖的大类不再分类失败；改用在分类阶段因明细不符子类标准而拒绝的项目，以覆盖人工纠正流程
    var path = Make("manual-unknown", ["*汽油*汽油添加剂"], buyer: "合肥诚纬科技有限公司");
    var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var draft = RecognitionCorrections.Inspect(input);
    var edit = new InvoiceManualEdit(draft.Values with { Category = "其他费用", Subtype = "其他商品或服务", Date = "2026-12-06" }, "人工核对原票项目");
    var result = RecognitionCorrections.Apply(input, edit);
    Expect(result.Date == "2026-12-06" && result.Correction?.AutomaticError?.Contains("分类") == true, "未保留人工纠正及原异常");
    var replay = RecognitionCorrections.Revalidate(result);
    Expect(replay.Correction == result.Correction && replay.Date == result.Date && replay.Amount == result.Amount, "重新校验丢失人工结果");
});
Check("票面税号缺失可以人工补录后重新校验", () =>
{
    var path = Make("manual-no-tax", tax: ""); var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var draft = RecognitionCorrections.Inspect(input);
    var result = RecognitionCorrections.Apply(input, new(draft.Values with { Category = "住宿费", Subtype = "住宿", TaxNumber = "91340102MAKN8GLW7H" }, "人工核实并补录税号"));
    Expect(result.TaxNumber == "91340102MAKN8GLW7H" && result.Correction != null, "未保存补录结果");
});
Check("购方名称税号均缺失可人工补录并保留空原值", () =>
{
    var path = Make("manual-no-buyer", buyer: "", tax: ""); var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var draft = RecognitionCorrections.Inspect(input);
    var result = RecognitionCorrections.Apply(input, new(draft.Values with { Buyer = "合肥诚纬科技有限公司", TaxNumber = "91340102MAKN8GLW7H", Category = "住宿费", Subtype = "住宿" }, "人工补录购方名称及税号"));
    Expect(result.Correction?.AutomaticValues?.Buyer == "" && result.Correction.AutomaticValues.TaxNumber == "", "票面空原值未保留");
    Expect(RecognitionCorrections.Revalidate(result).Buyer == result.Buyer, "重放丢失补录字段");
});
Check("按报销费用类别纠正并重放", () =>
{
    var path = Make("manual-category");
    var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var draft = RecognitionCorrections.Inspect(input);
    var result = RecognitionCorrections.Apply(input, new(draft.Values with { Category = "其他费用", Subtype = "", Date = "2026-12-03" }, "确认费用类别"));
    Expect(result.Category=="其他费用" && result.Correction?.AutomaticValues?.Subtype=="住宿", "类别或原始识别子类丢失");
    Expect(RecognitionCorrections.Revalidate(result).Category==result.Category, "费用类别不能重放");
});
Check("直接按类别纠正也要核对旅客运输和成品油", () =>
{
    foreach (var path in new[] { Make("manual-passenger-guard", ["*交通运输服务*客运服务费"], passenger:true), Make("manual-fuel-guard", ["*石油制品*汽油"], fuel:true) })
    {
        var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
        var draft = RecognitionCorrections.Inspect(input);
        var valid = RecognitionCorrections.Apply(input, new(draft.Values with { Subtype = "" }, "保持原票业务类别"));
        Expect(RecognitionCorrections.Revalidate(valid).Category==draft.Values.Category, "正确的票面类别不能保存");
        try { RecognitionCorrections.Apply(input, new(draft.Values with { Category = "其他费用", Subtype = "" }, "试改类别")); throw new Exception("违反票面类别的修改错误放行"); }
        catch (InvalidDataException ex) { Expect(ex.Message.Contains("明确业务结构"), ex.Message); }
    }
});
Check("人工金额不能突破原件勾稽", () =>
{
    var path = Make("manual-amount"); var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var draft = RecognitionCorrections.Inspect(input);
    try { RecognitionCorrections.Apply(input, new(draft.Values with { Amount = 999m }, "尝试改金额")); throw new Exception("错误放行"); }
    catch (InvalidDataException ex) { Expect(ex.Message.Contains("金额"), "失败原因不正确"); }
});
Check("正常住宿可人工确认日期并保留再次修改记录", () =>
{
    var path = Make("manual-stay", buyer: "合肥诚纬科技有限公司"); var input = new InputPdf(path, "test", Invoices.Hash(File.ReadAllBytes(path)));
    var draft = RecognitionCorrections.Inspect(input);
    var first = RecognitionCorrections.Apply(input, new(draft.Values with { Date = "2026-12-02" }, "核对实际入住日期"));
    var next = RecognitionCorrections.Apply(input, new(InvoiceValues.From(first) with { Date = "2026-12-03" }, "再次核对入住日"), first.Correction);
    Expect(first.Correction?.AutomaticValues?.Date == "2026-12-06" && next.Correction?.Revisions?.Single().Edit.Values.Date == "2026-12-02", "自动值或前次改值丢失");
});
var company = new CompanyProfile("测试购买公司", "91340102MAKN8GLW7H");
var basic = new Invoice("x", "x", "h", "n", "2026-12-07", "2026-12-07", "开票日期回退", "其他费用", 100m, company.Name, 1, "", company.TaxNumber);
Check("正常资格称呼为可报销", () => Expect(BusinessRules.Validate(basic, company, "2026-12") == "可报销", "仍使用旧称呼"));
Check("业务层阻止空税号绕过", () => Expect(BusinessRules.Validate(basic with { TaxNumber = "" }, company, "2026-12") == "识别失败", "业务层放行空税号"));
Check("业务层阻止空名称绕过", () => Expect(BusinessRules.Validate(basic with { Buyer = " " }, company, "2026-12") == "识别失败", "业务层缺失名称应识别失败"));
if (args.Length > 0)
{
    var cases = JsonSerializer.Deserialize<List<RealCase>>(File.ReadAllText(args[0]))!;
    foreach (var c in cases)
        Check("真实票 " + Path.GetFileName(c.Path), () =>
        {
            if (c.Error != null) { Reject(c.Path, c.Error); return; }
            var i = Parse(c.Path);
            Expect(i.Number == c.Number && i.Category == c.Category && i.Amount == c.Amount && i.Date == c.Date && i.TaxNumber == c.TaxNumber && i.Buyer == c.Buyer, "关键字段与独立标注不符：" + JsonSerializer.Serialize(i));
            if (c.Items != null) Expect(i.Recognition!.Items.Select(x => x.Name).SequenceEqual(c.Items.Select(RecognitionPage.Normalize)), "项目名称跨列、换行或遗漏：" + JsonSerializer.Serialize(i.Recognition));
        });
}
File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { failures, checks = results }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"检查{results.Count}项，失败{failures}项");return failures == 0 ? 0 : 1;
record RealCase(string Path, string? Number, string? Category, decimal Amount, string? Date, string? TaxNumber, string? Buyer, string? Error, string[]? Items = null);
