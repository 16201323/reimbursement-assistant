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

var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/recognition-checks"));
Directory.CreateDirectory(output);
var results = new List<object>(); int failures = 0;
void Check(string name, Action action)
{
    try { action(); results.Add(new { name, passed = true }); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; results.Add(new { name, passed = false, error = ex.Message }); Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
void Expect(bool value, string message) { if (!value) throw new Exception(message); }
string Make(string name, string[]? items = null, string buyer = "测试购买公司", string tax = "91340102MAKN8GLW7H", bool passenger = false, string title = "电子发票（普通发票）", string note = "", string destination = "酒店停车场", bool header = true, string? secondNumber = null, bool continuation = false, decimal gross = 100m, bool fuel = false, string date = "2026-12-03", bool wrap = false, string? reference = null, bool conflictingNumber = false, int? nights = null)
{
    var pages = new List<List<object[]>>();
    void Page(string number, int pageNumber)
    {
        var content = new List<object[]>(); pages.Add(content);
        void Put(string value, double x, double y) { if (value.Length > 0) content.Add([value, x, y]); }
        Put(title, 250, 560); Put("发票号码：" + number, 550, 540); Put("开票日期：2026年12月07日", 550, 520);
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
            Put("金额", 540, 390); Put("税率/征收率", 630, 390); Put("税额", 760, 390);
            var names = items ?? ["*生产生活服务*房费"];
            for (int i = 0; i < names.Length; i++) { Put(wrap ? names[i][..^1] : names[i], 40, 365 - i * 20); Put(((continuation ? 50m : 100m) / names.Length).ToString("F2"), 540, 365 - i * 20); Put("免税", 630, 365 - i * 20); Put("***", 760, 365 - i * 20); }
            if (wrap) Put(names[^1][^1..], 40, 350 - (names.Length - 1) * 20);
            Put("合计", 40, 290); Put("￥100.00", 540, 290); Put("***", 760, 290);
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
Check("未知模板不能默认通用", () => Reject(Make("unknown", title: "普通业务凭证"), "票面"));
Check("标题铁路但结构不符拒绝", () => Reject(Make("false-rail", title: "电子发票（铁路电子客票）"), "铁路"));
Check("缺少项目结构拒绝", () => Reject(Make("no-items", header: false), "项目"));
// 通用兜底后，合法“*大类*明细”但大类未覆盖的项目不再失败，归其他商品或服务
Check("未知大类项目兜底归其他商品或服务", () => { var i = Parse(Make("unknown-item", ["*未定义类别*不明确费用"])); Expect(i.Category == "其他费用" && i.Recognition?.Subtype == "其他商品或服务", "未知大类未兜底归其他商品或服务"); });
Check("单条项目冲突拒绝", () => Reject(Make("conflicting-item", ["*生产生活服务*住宿费餐饮费"]), "冲突"));
Check("独立多条混合费用整体归其他", () => Expect(Parse(Make("mixed", ["*生产生活服务*住宿费", "*生产生活服务*餐饮费"])).Category == "其他费用", "未执行混合整票规则"));
// 无业务依据的客运费不能认定为交通票据，按通用兜底归其他费用（不再直接拒绝）
Check("交通泛称无业务依据兜底归其他费用", () => { var i = Parse(Make("generic-transport", ["*交通运输服务*客运服务费"])); Expect(i.Category == "其他费用" && i.Recognition?.Subtype == "其他商品或服务", "无依据客运费被误认交通票据或未兜底"); });
Check("备注伪铁路不能改票种", () => Expect(Parse(Make("rail-in-note", ["*生产生活服务*餐饮费"], note: "电子客票号：12345，铁路电子客票")).Category == "其他费用", "备注触发铁路分支"));
Check("后页独立发票拒绝", () => Reject(Make("two-invoices", secondNumber: "26300000000000000002"), "含多张发票"));
Check("同号完整票重复页面拒绝避免重复项目", () => Reject(Make("repeat-page", secondNumber: "26300000000000000001"), "重复"));
Check("同票明确分页完整提取并核对全票金额", () => { var i = Parse(Make("continuation", continuation: true)); Expect(i.Pages == 2 && i.Amount == 100m && i.Category == "住宿费", "同票续页被拒或重复金额"); });
Check("金额勾稽不一致拒绝", () => Reject(Make("bad-gross", gross: 99m), "不一致"));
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
