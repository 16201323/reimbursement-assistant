using System.Globalization;
using System.IO.Compression;

internal static class EngineChecks
{
    public static WorkerResult Run(WorkerRequest request)
    {
        var company = new CompanyProfile("测试 公司", "123456789012345678");
        var invoice = new Invoice("x.pdf","x","hash","0001","2026-12-01","2026-12-01","消费日期","其他费用",1.01m,"测试公司",1,"",company.TaxNumber);
        SelfTests.Assert(BusinessRules.Validate(invoice,company,"2026-12")=="可报销","空白归一化");
        SelfTests.Assert(BusinessRules.Validate(invoice with { TaxNumber="999999999999999999" },company,"2026-12")=="税号不符","税号不能只比名称");
        SelfTests.Assert(BusinessRules.Validate(invoice,company,"2026-11")=="非本月","跨月");
        SelfTests.Assert(BusinessRules.Validate(invoice with { Amount=0 },company,"2026-12")=="金额异常","零金额");
        // 金融口径：报销金额必须精确到分；超过两位小数（如 1.005 元）属于异常金额，禁止进入汇总与导出
        SelfTests.Assert(BusinessRules.Validate(invoice with { Amount=1.005m },company,"2026-12")=="金额异常","金额精确到分");
        // 金融口径分级判等：双方先按分四舍五入（MidpointRounding.AwayFromZero）再精确比较，
        // 既消除 double/decimal 累加尾差，又保证相差一分及以上绝不判等
        SelfTests.Assert(BusinessRules.MoneyEquals((decimal)(0.1d+0.2d+0.3d),0.6m),"double 累加尾差判等");
        SelfTests.Assert(BusinessRules.MoneyEquals(0.6000000000000001m,0.6m),"decimal 尾差判等");
        SelfTests.Assert(!BusinessRules.MoneyEquals(0.61m,0.6m),"相差一分不可判等");
        SelfTests.Assert(!BusinessRules.MoneyEquals(0.59m,0.6m),"相差一分不可判等（负向）");
        SelfTests.Assert(BusinessRules.MoneyEquals(0.605m,0.61m),"半分进位 AwayFromZero");
        SelfTests.Assert(invoice with { Code="123456789012" } != invoice,"传统发票代码参与身份");
        var path=Path.Combine(request.WorkDirectory,"settings-test.json");SettingsStore.Save(new AppSettings(),path);
        SelfTests.Assert(SettingsStore.Load(path).Companies.Count==1,"配置保存回读及唯一预置公司");
        var legacy=Path.Combine(request.WorkDirectory,"legacy-settings.json");
        SettingsStore.Save(new AppSettings{Companies=[new("用户修改名称","91340102MAKN8GLW7H",Address:"用户修改地址")],Office="wps"},legacy);
        var merged=SettingsStore.Load(legacy);
        SelfTests.Assert(merged.Companies.Count==1&&merged.Companies[0].Name=="合肥诚纬科技有限公司"&&merged.Office=="wps","公司以预置配置为准、办公软件偏好保留");
        SelfTests.Assert(!merged.Companies.Any(c=>c.Name=="中国直升机设计研究所"),"已删除公司不从旧配置恢复");
        // 财务专用：登录凭据取自默认配置，且不被用户侧 settings.json 覆盖（避免本地凭据被篡改）
        var fin=SettingsStore.Load();
        SelfTests.Assert(fin.Finance.Account=="yz"&&fin.Finance.Password=="16204","财务默认登录凭据");
        var finOverride=Path.Combine(request.WorkDirectory,"fin-override.json");
        SettingsStore.Save(new AppSettings{Finance=new FinanceAuth("hacker","wrong")},finOverride);
        var finMerged=SettingsStore.Load(finOverride);
        SelfTests.Assert(finMerged.Finance.Account=="yz"&&finMerged.Finance.Password=="16204","财务凭据不被用户配置覆盖");
        // 年终奖个税：年度税率表边界（应纳税所得额 → 税额）
        SelfTests.Assert(BonusTaxCalculator.YearIncomeTax(0m)==0m,"年度税：所得额为0不征税");
        SelfTests.Assert(BonusTaxCalculator.YearIncomeTax(36000m)==1080m,"年度税：36000 按3%档");
        SelfTests.Assert(BonusTaxCalculator.YearIncomeTax(144000m)==11880m,"年度税：144000 按10%档");
        SelfTests.Assert(BonusTaxCalculator.YearIncomeTax(230000m)==29080m,"年度税：230000 按20%档");
        // 年终奖个税：单独计税，速算扣除数只减一次（多发1元税额暴增是盲区根因）
        SelfTests.Assert(BonusTaxCalculator.BonusSeparatedTax(36000m)==1080m,"奖金单独计税：36000 按3%");
        SelfTests.Assert(BonusTaxCalculator.BonusSeparatedTax(36001m)==3390.10m,"奖金单独计税：36001 落入10%档");
        // 年终奖两方案对比（附件样例：工资30万、三险一金3.6万、专项附加2.4万、奖金5万）
        var plan=BonusTaxCalculator.Compare(300000m,36000m,24000m,0m,50000m);
        SelfTests.Assert(BonusTaxCalculator.Compare(0m,0m,0m,0m,50000m).TaxMerge==0m,"并入方案：工资未用完的减除费用抵扣奖金");
        SelfTests.Assert(BonusTaxCalculator.Compare(20000m,10000m,0m,0m,60000m).TaxMerge==300m,"并入方案：合并收入后再减除费用");
        SelfTests.Assert(plan.SalaryTaxableIncome==180000m,"样例：工资应纳税所得额 18万");
        SelfTests.Assert(plan.TaxMerge==29080m,"样例：方案A并入税额 29080");
        SelfTests.Assert(plan.TaxSeparate==23870m,"样例：方案B单独税额 23870");
        SelfTests.Assert(!plan.BetterMerge&&plan.TaxSaving==5210m,"样例：方案B更优，节税 5210");
        // 盲区判定：奖金落入 (临界点, 上限] 时建议下调到临界点
        SelfTests.Assert(BonusTaxCalculator.IsInBlindZone(36001m,out var s1)&&s1==36000m,"盲区：36001 落入，建议 36000");
        SelfTests.Assert(!BonusTaxCalculator.IsInBlindZone(36000m,out _),"盲区：临界点本身不算落入");
        SelfTests.Assert(BonusTaxCalculator.IsInBlindZone(38566.67m,out _),"盲区：38566.67 为上限，仍落入");
        SelfTests.Assert(!BonusTaxCalculator.IsInBlindZone(38566.68m,out _),"盲区：超过上限不落入");
        // 总包拆分：总预算50万，最优拆分项税低于全部计入工资，且最优奖金本身不落入盲区
        var split=BonusTaxCalculator.OptimalSplit(500000m,36000m,24000m,0m);
        SelfTests.Assert(split.TaxSavingVsAllSalary>0m,"总包拆分：最优拆分比全工资节税");
        SelfTests.Assert(!BonusTaxCalculator.IsInBlindZone(split.OptimalBonus,out _),"总包拆分：最优奖金不落入盲区");
        // ===== 财务专用：无外部依赖的逻辑断言（端到端 extract 用真实报销单在命令行另验）=====
        // finance-scan：非法 xlsx（非 OOXML）不应入库，应记入错误列表
        var badXlsx=Path.Combine(request.WorkDirectory,"bad-reimb.xlsx");File.WriteAllText(badXlsx,"not a real xlsx");
        var scanR=WorkerOperations.Run(new WorkerRequest("finance-scan",request.WorkDirectory,Inputs:[badXlsx]));
        SelfTests.Assert(scanR.Files?.Count==0&&(scanR.Errors?.Count??0)>=1,"finance-scan：非法报销单不入库、记错误");
        // finance-recognize：不存在的 PDF 应记入错误，且不中断整批
        var missingPdf=Path.Combine(request.WorkDirectory,"nope.pdf");
        var recR=WorkerOperations.Run(new WorkerRequest("finance-recognize",request.WorkDirectory,Inputs:[missingPdf]));
        SelfTests.Assert(recR.Invoices?.Count==0&&(recR.Errors?.Count??0)==1,"finance-recognize：失败票记入错误不中断");
        // finance-export：四段命名、非法字符转义和未知字段回退
        var p1=Path.Combine(request.WorkDirectory,"a.pdf");File.WriteAllBytes(p1,[1,2,3]);
        var p2=Path.Combine(request.WorkDirectory,"b.pdf");File.WriteAllBytes(p2,[4,5,6]);
        var inv=new Invoice(p1,"origin","hash","INV/001","2026-01-01","2026-01-01","消费日期","其他费用",100m,"测试公司",1,"",company.TaxNumber);
        var outDir=Path.Combine(request.WorkDirectory,"fin-export-out");
        var expR=WorkerOperations.Run(new WorkerRequest("finance-export",request.WorkDirectory,Inputs:[p1,p2],Invoices:[inv],Target:outDir));
        SelfTests.Assert(File.Exists(Path.Combine(outDir,"01_INV_001_未知销方_100.00.pdf"))&&File.Exists(Path.Combine(outDir,"02_未知票号_未知销方_未知金额.pdf")),"finance-export：序号_发票号码_销方名称_总金额命名，缺失字段明确未知");
        // ===== 无票报销：替票对冲金额计算（纯函数，无外部依赖）=====
        // 业务规则：有效替票=min(替票,无票)，替票超额部分作废；有票应付=月度+有效替票；无票应付=max(无票-替票,0)；总应付=有票+无票（恒等）
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.EffectiveSubstitute(150m,100m),100m),"对冲：替票>无票时有效替票=无票额");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.VoidSubstitute(150m,100m),50m),"对冲：替票超额50元作废");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.InvoicedPayable(1000m,150m,100m),1100m),"对冲：有票应付=月度+有效替票");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.NoInvoicePayable(150m,100m),0m),"对冲：替票全覆盖时无票应付=0");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.TotalPayable(1000m,100m),1100m),"对冲：总应付=有票+无票");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.EffectiveSubstitute(50m,100m),50m),"对冲：替票<无票时有效替票=替票额");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.VoidSubstitute(50m,100m),0m),"对冲：替票未超额无作废");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.NoInvoicePayable(50m,100m),50m),"对冲：部分覆盖时无票应付=无票-替票");
        SelfTests.Assert(BusinessRules.MoneyEquals(AmountMath.InvoicedPayable(1000m,150m,100m)+AmountMath.NoInvoicePayable(150m,100m),AmountMath.TotalPayable(1000m,100m)),"对冲：有票应付+无票应付恒等于总应付");
        var rng = new Random(20261212);
        int mismatch = 0;
        for (int i=0;i<100000;i++)
        {
            long a=rng.NextInt64(0,100000000), s=rng.NextInt64(0,100000000), n=rng.NextInt64(0,100000000);
            decimal invoiced=a/100m, substitute=s/100m, noInvoice=n/100m;
            if (AmountMath.EffectiveSubstitute(substitute,noInvoice)*100!=Math.Min(s,n)
                || AmountMath.VoidSubstitute(substitute,noInvoice)*100!=Math.Max(s-n,0)
                || AmountMath.InvoicedPayable(invoiced,substitute,noInvoice)*100!=a+Math.Min(s,n)
                || AmountMath.NoInvoicePayable(substitute,noInvoice)*100!=Math.Max(n-s,0)
                || AmountMath.TotalPayable(invoiced,noInvoice)*100!=a+n
                || AmountMath.InvoicedPayable(invoiced,substitute,noInvoice)+AmountMath.NoInvoicePayable(substitute,noInvoice)!=AmountMath.TotalPayable(invoiced,noInvoice)) mismatch++;
        }
        SelfTests.Assert(mismatch==0,"十万组整数分对照");
        SelfTests.Assert(AmountMath.InvoicedPayable(24m,27.15m,0m)==24m && AmountMath.VoidSubstitute(27.15m,0m)==27.15m,"无票为零，替票全部无效");
        var layout = new SettlementContext(SettlementContext.CurrentVersion, Guid.NewGuid().ToString("N"), "all", "2026-12",
            5426.82m, 340.90m, 83.86m, null);
        SelfTests.Assert(layout.UnbilledSubstituteDisplay() == 340.90m && layout.Payable("uninvoiced") == 0m &&
            layout.Payable("all") == 5510.68m &&
            (layout with { Version = SettlementContext.LegacyVersion }).UnbilledSubstituteDisplay() == 83.86m,
            "未开票新开票显示替票总额，结算与旧协议读取兼容");
        SelfTests.Assert(!AmountMath.TryPayment("1.005",out _) && !AmountMath.TryPayment("1.000",out _),"金额精度上限两位小数");
        // discover 图片模式（无票报销导入）：仅收集 jpg/png/jpeg/heic，非图片静默跳过且不进异常列表；压缩包内图片同样被解压收集
        var imgDir=Path.Combine(request.WorkDirectory,"img-scan");Directory.CreateDirectory(imgDir);
        File.WriteAllBytes(Path.Combine(imgDir,"a.jpg"),[1,2,3]);
        File.WriteAllBytes(Path.Combine(imgDir,"b.png"),[4,5,6]);
        File.WriteAllText(Path.Combine(imgDir,"c.txt"),"skip me");
        var imgR=WorkerOperations.Run(new WorkerRequest("discover",request.WorkDirectory,Inputs:[imgDir],ImagesOnly:true));
        SelfTests.Assert(imgR.Files?.Count==2,"discover 图片模式：jpg/png 被收集，txt 静默跳过");
        SelfTests.Assert((imgR.Errors?.Count??0)==0,"discover 图片模式：跳过的 txt 不记入异常列表");
        var zipPath=Path.Combine(request.WorkDirectory,"imgs.zip");if(File.Exists(zipPath))File.Delete(zipPath);
        using(var zs=File.Create(zipPath))using(var zip=new ZipArchive(zs,ZipArchiveMode.Create)){var en=zip.CreateEntry("in-zip.jpg");using var es=en.Open();es.Write([7,8,9],0,3);}
        var zipR=WorkerOperations.Run(new WorkerRequest("discover",request.WorkDirectory,Inputs:[zipPath],ImagesOnly:true));
        SelfTests.Assert(zipR.Files?.Count==1,"discover 图片模式：压缩包内图片被解压收集");
        // ===== 无票报销：导出协议测试（需本机 Excel + 模板夹具，环境不满足时跳过，不影响基线 44 项）=====
        // 守卫：仅当注册表存在 Excel CLSID、模板与真实 PDF 夹具都在时才跑真实导出+回读；无 Excel 环境保持基线全绿
        bool officeReady = false;
        try { officeReady = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\{00024500-0000-0000-C000-000000000046}\LocalServer32") is not null; } catch { }
        string protoTpl = @"D:\Work\诚纬公司\诚纬公司报销单整理助手\报销单模板\11月度报销单-空白模板.xlsx";
        string protoFixture = @"D:\Work\诚纬公司\诚纬公司报销单整理助手\CSharp全流程验证\输入原件";
        int protoPassed = 0; string protoNote = "";
        if (officeReady && File.Exists(protoTpl) && Directory.Exists(protoFixture))
        {
            string pdfA = Path.Combine(protoFixture, "invoice_0001.pdf");
            string pdfB = Path.Combine(protoFixture, "invoice_0002.pdf");
            if (File.Exists(pdfA) && File.Exists(pdfB))
            {
                // 辅助：从回读单元格字典取金额（OOXML 数字存为不变区域字符串）
                static decimal Amt(Dictionary<string, string> c, string k) => decimal.TryParse(c.GetValueOrDefault(k, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0m;
                var monthlyA = new Invoice(pdfA, "o1.pdf", "HASH_A1", "25329116804002796156", "2025-07-10", "2025-07-10", "乘车日期", "交通票据", 220m, "中国直升机设计研究所", 1, "", "12100000858260583P");
                var noA = new List<NoInvoicePayment> { new("a.jpg", "IMG_A", "2025-07-12", "其他费用", 60m, true), new("b.jpg", "IMG_B", "2025-07-13", "交通票据", 40m, true) };
                var assetsA = Path.Combine(request.WorkDirectory, "proto-assets"); Directory.CreateDirectory(assetsA);
                int days = DateTime.DaysInMonth(2025, 7); int tr = days + 2; // tr = 总计行号
                // 场景1 超额：替票 150 > 无票合计 100 → 已开票多出「未开票金额」「新开票可付金额」两行，应付款用有效替票 100
                var subOver = new Invoice(pdfB, "o2.pdf", "HASH_B1", "SUB001", "2025-07-11", "2025-07-11", "消费日期", "其他费用", 150m, "中国直升机设计研究所", 1, "", "12100000858260583P", Purpose: InvoicePurposes.Substitute);
                var targetOver = Path.Combine(request.WorkDirectory, "proto-over.xlsx");
                Office.Export(new OfficeJob("excel", protoTpl, targetOver, "2025-07", new() { monthlyA, subOver }, new() { "25329116804002796156", "SUB001" }, assetsA, true, Patch: false, NoInvoices: noA, ExportMode: "invoiced"));
                var cOver = WorkbookPackage.Cells(WorkbookPackage.Read(targetOver), WorkbookPackage.SheetPart(WorkbookPackage.Read(targetOver), "已开票"));
                SelfTests.Assert(cOver.GetValueOrDefault("E" + (tr + 1)) == "新开票", "导出超额：已开票 E(tr+1)=新开票"); protoPassed++;
                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cOver, "F" + (tr + 1)), 150m), "导出超额：新开票 F=替票合计 150"); protoPassed++;
                SelfTests.Assert(cOver.GetValueOrDefault("E" + (tr + 2)) == "未开票金额", "导出超额：E(tr+2)=未开票金额"); protoPassed++;
                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cOver, "F" + (tr + 2)), 100m), "导出超额：未开票金额 F=无票合计 100"); protoPassed++;
                SelfTests.Assert(cOver.GetValueOrDefault("E" + (tr + 3)) == "新开票可付金额", "导出超额：E(tr+3)=新开票可付金额"); protoPassed++;
                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cOver, "F" + (tr + 3)), 100m), "导出超额：新开票可付金额 F=有效替票 100"); protoPassed++;
                SelfTests.Assert(cOver.GetValueOrDefault("E" + (tr + 4)) == "应付款", "导出超额：E(tr+4)=应付款"); protoPassed++;
                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cOver, "F" + (tr + 4)), 320m), "导出超额：应付款 F=月度 220+有效替票 100=320"); protoPassed++;
                // 场景2 非超额：替票 50 ≤ 无票 100 → 只有新开票 + 应付款两行，无超额说明行
                var subOk = subOver with { Sha256 = "HASH_B2", Number = "SUB002", Amount = 50m };
                var targetOk = Path.Combine(request.WorkDirectory, "proto-nonover.xlsx");
                Office.Export(new OfficeJob("excel", protoTpl, targetOk, "2025-07", new() { monthlyA, subOk }, new() { "25329116804002796156", "SUB002" }, assetsA, true, Patch: false, NoInvoices: noA, ExportMode: "invoiced"));
                var cOk = WorkbookPackage.Cells(WorkbookPackage.Read(targetOk), WorkbookPackage.SheetPart(WorkbookPackage.Read(targetOk), "已开票"));
                SelfTests.Assert(cOk.GetValueOrDefault("E" + (tr + 1)) == "新开票", "导出非超额：E(tr+1)=新开票"); protoPassed++;
                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cOk, "F" + (tr + 1)), 50m), "导出非超额：新开票 F=替票 50"); protoPassed++;
                SelfTests.Assert(cOk.GetValueOrDefault("E" + (tr + 2)) == "应付款", "导出非超额：E(tr+2)=应付款"); protoPassed++;
                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cOk, "F" + (tr + 2)), 270m), "导出非超额：应付款 F=月度 220+替票 50=270"); protoPassed++;
                SelfTests.Assert(cOk.GetValueOrDefault("E" + (tr + 3)) != "未开票金额" && cOk.GetValueOrDefault("E" + (tr + 3)) != "新开票可付金额", "导出非超额：无超额说明行"); protoPassed++;
                // 场景3 未开票导出：ExportMode=uninvoiced，无票已确认 2 条 + 替票 100，回读未开票 sheet 校验数据/尾部/JSON/OLE
                string protoPreview = @"D:\Work\诚纬公司\诚纬公司报销单整理助手\CSharp全流程验证\预览资源";
                string nImg1 = Path.Combine(protoPreview, "1D2915D218426E5EC676E2356B5AA7E18A6D699C67ADFEBEE55342BB7C906FDA.png");
                string nImg2 = Path.Combine(protoPreview, "3305AFBFC9A81A30305FBA58C454B1303DCA2A4D5F7B56879AC624989374435F.png");
                if (File.Exists(nImg1) && File.Exists(nImg2))
                {
                    // Sha256 用真实图片字节算（Invoices.Hash）：导出端如实序列化此值入 CW_NOPAY，
                    // 提取端再算一次应完全一致——这是截图防篡改的基线（Task 3 不一致时标截图异常）
                    var noList = new List<NoInvoicePayment> {
                        // 带 Note：模拟截图识别出的「付款方留言/备注」，用于校验导出时写入可见「备注」列
                        new(nImg1, Invoices.Hash(File.ReadAllBytes(nImg1)), "2025-07-12", "交通票据", 60m, true, Note:"淮北到周口顺风车费用"),
                        new(nImg2, Invoices.Hash(File.ReadAllBytes(nImg2)), "2025-07-13", "其他费用", 40m, true, Note:"购买打印纸"),
                    };
                    var sub100 = subOver with { Sha256 = "HASH_B3", Number = "SUB100", Amount = 100m };
                    var targetNo = Path.Combine(request.WorkDirectory, "proto-uninvoiced.xlsx");
                    Office.Export(new OfficeJob("excel", protoTpl, targetNo, "2025-07", new() { monthlyA, sub100 }, new() { "25329116804002796156", "SUB100" }, assetsA, true, Patch: false, NoInvoices: noList, ExportMode: "uninvoiced"));
                    var pNo = WorkbookPackage.Read(targetNo);
                    // SheetPart 找不到时抛异常而非返回 null，用 try 兜底：空 sheet 走断言失败而非崩溃（防御性设计）
                    string? sheetNo = null; try { sheetNo = WorkbookPackage.SheetPart(pNo, "未开票"); } catch { }
                    SelfTests.Assert(sheetNo is not null, "未开票：导出后 sheet 存在"); protoPassed++;
                    if (sheetNo is not null)
                    {
                        var cNo = WorkbookPackage.Cells(pNo, sheetNo);
                        // 列映射：B住宿费 C车辆费 D交通票据 E其他费用；日期 day→行 day+1
                        SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNo, "D13"), 60m), "未开票：7-12 交通票据写入 D13=60"); protoPassed++;
                        SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNo, "E14"), 40m), "未开票：7-13 其他费用写入 E14=40"); protoPassed++;
                        SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNo, "F" + tr), 100m), "未开票：总计 F=无票合计 100"); protoPassed++;
                        SelfTests.Assert(cNo.GetValueOrDefault("E" + (tr + 1)) == "新开票", "未开票：E(tr+1)=新开票"); protoPassed++;
                        SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNo, "F" + (tr + 1)), 100m), "未开票：新开票 F=替票总额 100"); protoPassed++;
                        SelfTests.Assert(cNo.GetValueOrDefault("E" + (tr + 2)) == "应付款", "未开票：E(tr+2)=应付款"); protoPassed++;
                        SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNo, "F" + (tr + 2)), 0m), "未开票：应付款 F=无票应付 0"); protoPassed++;
                        // 需求：导出未开票报销单时，把截图识别的备注写入可见「备注」列；按表头定位列，不硬编码列号
                        var noteCell = cNo.FirstOrDefault(kv => kv.Value == "备注");
                        string noteCol = noteCell.Key is not null ? new string(noteCell.Key.Where(char.IsLetter).ToArray()) : "";
                        SelfTests.Assert(noteCol.Length > 0, "未开票：模板存在「备注」列表头"); protoPassed++;
                        if (noteCol.Length > 0)
                        {
                            SelfTests.Assert((cNo.GetValueOrDefault(noteCol + "13") ?? "").Contains("顺风车"), "未开票：7-12 备注列写入识别备注"); protoPassed++;
                            SelfTests.Assert((cNo.GetValueOrDefault(noteCol + "14") ?? "").Contains("打印纸"), "未开票：7-13 备注列写入识别备注"); protoPassed++;
                        }
                        // CW_NOPAY: JSON 元数据：找到前缀单元格拼接去前缀，解析记录数与金额
                        var nopayRaw = string.Concat(cNo.Where(kv => kv.Value.StartsWith("CW_NOPAY:")).OrderBy(kv => kv.Key).Select(kv => kv.Value["CW_NOPAY:".Length..]));
                        SelfTests.Assert(nopayRaw.Length > 0, "未开票：存在 CW_NOPAY: 前缀单元格"); protoPassed++;
                        var nopayParsed = System.Text.Json.JsonSerializer.Deserialize<List<NoInvoicePayment>>(nopayRaw) ?? new();
                        SelfTests.Assert(nopayParsed.Count == 2, "未开票：JSON 解析记录数=2"); protoPassed++;
                        SelfTests.Assert(BusinessRules.MoneyEquals(nopayParsed.Sum(n => n.Amount), 100m), "未开票：JSON 金额合计=100"); protoPassed++;
                        SelfTests.Assert(nopayParsed.All(n => n.Confirmed), "未开票：JSON 记录均为已确认"); protoPassed++;
                        // OLE 嵌入对象数 = 无票记录数（按 shapeId 去重，兼容 AlternateContent）
                        var xNo = WorkbookPackage.Xml(pNo[sheetNo]);
                        int oleCount = xNo.Descendants(WorkbookPackage.M + "oleObject").Select(o => (string?)o.Attribute("shapeId") ?? o.Attribute(WorkbookPackage.R + "id")!.Value).Distinct().Count();
                        SelfTests.Assert(oleCount == 2, $"未开票：OLE 嵌入对象数=2（实际 {oleCount}）"); protoPassed++;
                        // 回归：同一张截图被两条无票记录引用（同 Sha256 / 同图片路径）时，OLE 对象 Name 不得重名抛错。
                        // 修复前 obj.Name="NOPAY_"+Sha256 对第二条同图记录会抛「不能设置 OLEObject 的 Name 属性」导致整个导出失败；
                        // 修复后 Name 追加全局序号保证唯一，导出成功且每条记录各自嵌入一个对象。
                        var dupList = new List<NoInvoicePayment> {
                            new(nImg1, "DUP_A", "2025-07-15", "交通票据", 30m, true),
                            new(nImg1, "DUP_A", "2025-07-15", "其他费用", 35m, true),  // 同图同 Sha256：触发重名
                            new(nImg2, "DUP_B", "2025-07-16", "交通票据", 25m, true),
                        };
                        var targetDup = Path.Combine(request.WorkDirectory, "proto-dup-ole.xlsx");
                        Office.Export(new OfficeJob("excel", protoTpl, targetDup, "2025-07", new() { monthlyA, sub100 }, new() { "25329116804002796156", "SUB100" }, assetsA, true, Patch: false, NoInvoices: dupList, ExportMode: "uninvoiced"));
                        var pDup = WorkbookPackage.Read(targetDup);
                        string? sheetDup = null; try { sheetDup = WorkbookPackage.SheetPart(pDup, "未开票"); } catch { }
                        SelfTests.Assert(sheetDup is not null, "同图重复：导出成功且未开票 sheet 存在（未因 OLE 重名抛错）"); protoPassed++;
                        if (sheetDup is not null)
                        {
                            var xDup = WorkbookPackage.Xml(pDup[sheetDup]);
                            int dupOle = xDup.Descendants(WorkbookPackage.M + "oleObject").Select(o => (string?)o.Attribute("shapeId") ?? o.Attribute(WorkbookPackage.R + "id")!.Value).Distinct().Count();
                            SelfTests.Assert(dupOle == 3, $"同图重复：OLE 嵌入对象数=3（实际 {dupOle}）——同图也应各自嵌入"); protoPassed++;
                            var counted = WorkerOperations.Run(new("finance-summarize", request.WorkDirectory, File: targetDup));
                            SelfTests.Assert(counted.Summary is { Partial: true, NoInvoiceAmount: 90m, TotalPayable: null }
                                && counted.Summary.ScreenshotIssues.Count == 6 && counted.Summary.Discrepancies.Count == 0,
                                "财务单页即使数量和总计一致，截图摘要不符仍记录异常"); protoPassed++;
                            bool rejected = false;
                            try { WorkerOperations.ReadHistory(new("history", request.WorkDirectory, File: targetDup)); }
                            catch (InvalidDataException) { rejected = true; }
                            SelfTests.Assert(rejected, "员工历史回读仍检查截图摘要"); protoPassed++;
                        }
                        // Task 5 RED：历史回读恢复无票记录 + 勾稽 + OLE 图片提取补 Path + 旧版兼容
                        var recovered = WorkerOperations.Run(new("finance-summarize",request.WorkDirectory,File:targetNo)).NoInvoicePayments;
                        SelfTests.Assert(recovered != null, "回读：uninvoiced 文件恢复出无票记录"); protoPassed++;
                        if (recovered != null)
                        {
                            SelfTests.Assert(recovered.Count == 2, "回读：无票记录数=2"); protoPassed++;
                            SelfTests.Assert(BusinessRules.MoneyEquals(recovered.Sum(n => n.Amount), 100m), "回读：无票金额合计=100"); protoPassed++;
                            SelfTests.Assert(recovered.Any(n => n.Date == "2025-07-12" && n.Category == "交通票据" && n.Amount == 60m), "回读：7-12 交通票据 60"); protoPassed++;
                            SelfTests.Assert(recovered.Any(n => n.Date == "2025-07-13" && n.Category == "其他费用" && n.Amount == 40m), "回读：7-13 其他费用 40"); protoPassed++;
                            SelfTests.Assert(recovered.All(n => n.Confirmed), "回读：无票记录均已确认"); protoPassed++;
                            // 勾稽：无票合计与未开票 sheet 总计行一致（恢复方法内部已校验，此处再显式断言）
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNo, "F" + tr), recovered.Sum(n => n.Amount)), "回读：无票合计与未开票总计勾稽"); protoPassed++;
                            // OLE 图片提取补全 Path：每个恢复记录应有可读取的有效图片文件
                            foreach (var n in recovered)
                            {
                                SelfTests.Assert(File.Exists(n.Path), $"回读：无票图片已提取到 Path（{n.Sha256}）"); protoPassed++;
                                var bytes = File.ReadAllBytes(n.Path);
                                SelfTests.Assert(bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50, $"回读：提取的图片为有效 PNG（{n.Sha256}）"); protoPassed++;
                            }
                        }
                        // 旧版兼容：invoiced 导出文件无未开票 sheet → 返回 null（不报错）
                        var pOver = WorkbookPackage.Read(targetOver);
                        SelfTests.Assert(WorkbookPackage.ReadNoInvoiceMeta(pOver) == null, "回读：无未开票 sheet 时返回 null（旧版兼容）"); protoPassed++;
                        // Task 6 Step 1：all 模式导出——已开票与未开票两 sheet 共存，超额布局与未开票布局同时正确，对冲金额跨 sheet 一致
                        var targetAll = Path.Combine(request.WorkDirectory, "proto-all.xlsx");
                        Office.Export(new OfficeJob("excel", protoTpl, targetAll, "2025-07", new() { monthlyA, subOver }, new() { "25329116804002796156", "SUB001" }, assetsA, true, Patch: false, NoInvoices: noList, ExportMode: "all"));
                        var pAll = WorkbookPackage.Read(targetAll);
                        string? sAll = null; try { sAll = WorkbookPackage.SheetPart(pAll, "已开票"); } catch { }
                        string? sNoAll = null; try { sNoAll = WorkbookPackage.SheetPart(pAll, "未开票"); } catch { }
                        SelfTests.Assert(sAll is not null && sNoAll is not null, "all 模式：已开票与未开票两 sheet 共存"); protoPassed++;
                        if (sAll is not null && sNoAll is not null)
                        {
                            var cAll = WorkbookPackage.Cells(pAll, sAll);
                            var cNoAll = WorkbookPackage.Cells(pAll, sNoAll);
                            // 已开票超额布局（替票 150 > 无票 100）：未开票金额/新开票可付金额/应付款三行
                            SelfTests.Assert(cAll.GetValueOrDefault("E" + (tr + 2)) == "未开票金额" && cAll.GetValueOrDefault("E" + (tr + 3)) == "新开票可付金额" && cAll.GetValueOrDefault("E" + (tr + 4)) == "应付款", "all：已开票超额三行存在"); protoPassed++;
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cAll, "F" + (tr + 3)), 100m), "all：已开票新开票可付金额=有效替票 100"); protoPassed++;
                            // 未开票布局：总计 + 新开票(替票总额) + 应付款(无票应付)
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNoAll, "F" + tr), 100m), "all：未开票总计=无票合计 100"); protoPassed++;
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNoAll, "F" + (tr + 1)), 150m), "all：未开票新开票=替票总额 150"); protoPassed++;
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNoAll, "F" + (tr + 2)), 0m), "all：未开票应付款=无票应付 0"); protoPassed++;
                            // 两页「新开票」显示同一笔替票总额。
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cAll, "F" + (tr + 1)), Amt(cNoAll, "F" + (tr + 1))), "all：两 sheet 替票总额一致"); protoPassed++;
                            // 总应付勾稽：有票应付 + 无票应付 = 有票 + 无票（220 + 100）
                            decimal invoicedPayable = Amt(cAll, "F" + (tr + 4));
                            decimal noInvoicePayable = Amt(cNoAll, "F" + (tr + 2));
                            SelfTests.Assert(BusinessRules.MoneyEquals(invoicedPayable + noInvoicePayable, 220m + 100m), "all：有票应付+无票应付=总应付(有票+无票)"); protoPassed++;
                        }
                        // ===== Task 3：finance-summarize 金额重算 + 截图校验 + 差异对比（targetAll 差异样本）=====
                        // 金额口径：全部来自票面（Invoices.Parse）/ CW_NOPAY JSON，不读 xlsx 单元格；单元格仅用于差异对比。
                        // pdfA 票面 220==构造值，pdfB 票面 1147≠构造值 150 → targetAll 天然是「票面≠单元格」差异样本。
                        if (File.Exists(targetAll))
                        {
                            var sumAll = WorkerOperations.Run(new WorkerRequest("finance-summarize", request.WorkDirectory, File: targetAll));
                            SelfTests.Assert(string.IsNullOrEmpty(sumAll.Error) && sumAll.Summary is not null, "finance-summarize(all)：返回 Summary 无错误（err=" + (sumAll.Error ?? "") + "）"); protoPassed++;
                            if (sumAll.Summary is not null)
                            {
                                var s = sumAll.Summary;
                                var expInv = Invoices.Parse(new InputPdf(pdfA, "o1", Invoices.Hash(File.ReadAllBytes(pdfA)))).Amount;
                                var expSub = Invoices.Parse(new InputPdf(pdfB, "o2", Invoices.Hash(File.ReadAllBytes(pdfB)))).Amount;
                                const decimal expNo = 100m; // noList：60+40
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.InvoicedAmount, expInv), "summarize(all)：正常票合计(票面) 预期=" + expInv + " 实际=" + s.InvoicedAmount); protoPassed++;
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.SubstituteAmount, expSub), "summarize(all)：替票合计(票面) 预期=" + expSub + " 实际=" + s.SubstituteAmount); protoPassed++;
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.NoInvoiceAmount, expNo), "summarize(all)：无票合计 预期=100 实际=" + s.NoInvoiceAmount); protoPassed++;
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.VoidSubstitute, AmountMath.VoidSubstitute(expSub, expNo)), "summarize(all)：作废替票口径 实际=" + s.VoidSubstitute); protoPassed++;
                                SelfTests.Assert(s.Discrepancies.Any(d => d.Field.Contains("新开票")), "summarize(all)：替票按票面金额对比新开票行"); protoPassed++;
                                SelfTests.Assert(s.ScreenshotIssues.Count == 0, "summarize(all)：截图 hash 与 meta 一致 实际=" + s.ScreenshotIssues.Count); protoPassed++;
                                SelfTests.Assert(s.Discrepancies.Count > 0, "summarize(all)：票面≠单元格时抓到差异 实际=" + s.Discrepancies.Count); protoPassed++;
                            }
                        }
                        // Task 6 Step 2：Excel 交叉另存后回读——验证 CW_NOPAY 元数据与 OLE 图片在 Excel 重存后不丢
                        // （本机无 WPS，Review Focus 2 的 WPS 路径需手动验证；Excel 路径必须自动通过）
                        var targetCross = Path.Combine(request.WorkDirectory, "proto-uninvoiced-resaved.xlsx");
                        Office.ResaveByExcel(targetNo, targetCross);
                        var recCross = WorkerOperations.Run(new("finance-summarize",request.WorkDirectory,File:targetCross)).NoInvoicePayments;
                        SelfTests.Assert(recCross != null && recCross.Count == 2, "交叉另存：Excel 重存后无票记录不丢（2 条）"); protoPassed++;
                        if (recCross != null)
                        {
                            SelfTests.Assert(BusinessRules.MoneyEquals(recCross.Sum(n => n.Amount), 100m), "交叉另存：重存后无票金额合计=100"); protoPassed++;
                            SelfTests.Assert(recCross.All(n => n.Confirmed && File.Exists(n.Path)), "交叉另存：重存后图片可提取、记录均确认"); protoPassed++;
                        }
                    }
                    // 回归：纯无票导出（无任何有票发票，仅已确认无票记录）走完整 WorkerOperations.Export 端到端应成功
                    // 覆盖修复点：Invoices 为空不再被「没有发票」前置校验拦截；公司匹配/回读核验在无票时正确跳过
                    var noOnlyTarget = Path.Combine(request.WorkDirectory, "proto-noonly.xlsx");
                    var noOnlyResult = WorkerOperations.Run(new WorkerRequest("export", request.WorkDirectory, Source: protoTpl, Target: noOnlyTarget, Month: "2025-07", Office: "excel", Invoices: new List<Invoice>(), NewWorkbook: true, NoInvoicePayments: noList, ExportMode: "all"));
                    SelfTests.Assert(string.IsNullOrEmpty(noOnlyResult.Error), "纯无票导出：无错误（实际=" + (noOnlyResult.Error ?? "") + "）"); protoPassed++;
                    SelfTests.Assert(!string.IsNullOrEmpty(noOnlyResult.Target) && File.Exists(noOnlyTarget), "纯无票导出：生成结果文件"); protoPassed++;
                    if (File.Exists(noOnlyTarget))
                    {
                        var pNoOnly = WorkbookPackage.Read(noOnlyTarget);
                        string? sheetNoOnly = null; try { sheetNoOnly = WorkbookPackage.SheetPart(pNoOnly, "未开票"); } catch { }
                        SelfTests.Assert(sheetNoOnly is not null, "纯无票导出：未开票页存在"); protoPassed++;
                        if (sheetNoOnly is not null)
                        {
                            var cNoOnly = WorkbookPackage.Cells(pNoOnly, sheetNoOnly);
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNoOnly, "F" + tr), 100m), "纯无票导出：未开票总计=无票合计 100"); protoPassed++;
                            SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cNoOnly, "D13"), 60m), "纯无票导出：7-12 交通票据写入 D13=60"); protoPassed++;
                            // all 模式下已开票页保留但为空表（无发票数据），总计应为 0
                            string? sheetInvOnly = null; try { sheetInvOnly = WorkbookPackage.SheetPart(pNoOnly, "已开票"); } catch { }
                            if (sheetInvOnly is not null)
                            {
                                var cInvOnly = WorkbookPackage.Cells(pNoOnly, sheetInvOnly);
                                SelfTests.Assert(BusinessRules.MoneyEquals(Amt(cInvOnly, "F" + tr), 0m), "纯无票导出：已开票页总计为 0（无发票）"); protoPassed++;
                            }
                        }
                        // Task 2：finance-extract 提取未开票 sheet 内嵌截图（纯无票端到端；已开票页为空表不应崩）
                        if (File.Exists(noOnlyTarget))
                        {
                            var extShot = WorkerOperations.Run(new WorkerRequest("finance-extract", request.WorkDirectory, File: noOnlyTarget));
                            var shots = extShot.Files?.Where(f => f.Kind == FinanceFileKinds.Shot).ToList() ?? new();
                            SelfTests.Assert(shots.Count == 2, "finance-extract：纯无票单提取截图数=2（实际=" + shots.Count + "）"); protoPassed++;
                            SelfTests.Assert(shots.All(s => !string.IsNullOrEmpty(s.Sha256)), "finance-extract：截图均带 Sha256"); protoPassed++;
                            // 截图 hash 须与 CW_NOPAY JSON 记录一致（防篡改基线，Task 3 不一致时标截图异常）
                            var shotMeta = WorkbookPackage.ReadNoInvoiceMeta(WorkbookPackage.Read(noOnlyTarget));
                            var metaShas = shotMeta?.Select(m => m.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new();
                            SelfTests.Assert(metaShas.Count == 2 && shots.All(s => metaShas.Contains(s.Sha256)), "finance-extract：截图 Sha256 与 CW_NOPAY 记录一致"); protoPassed++;
                        }
                        // Task 3：纯无票单（proto-noonly）summarize——金额全来自 CW_NOPAY JSON，单元格与 JSON 一致应无差异
                        if (File.Exists(noOnlyTarget))
                        {
                            var sumNo = WorkerOperations.Run(new WorkerRequest("finance-summarize", request.WorkDirectory, File: noOnlyTarget));
                            SelfTests.Assert(string.IsNullOrEmpty(sumNo.Error) && sumNo.Summary is not null, "finance-summarize(noonly)：返回 Summary 无错误（err=" + (sumNo.Error ?? "") + "）"); protoPassed++;
                            if (sumNo.Summary is not null)
                            {
                                var s = sumNo.Summary;
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.InvoicedAmount, 0m), "summarize(noonly)：无 PDF 正常票=0 实际=" + s.InvoicedAmount); protoPassed++;
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.SubstituteAmount, 0m), "summarize(noonly)：无 PDF 替票=0 实际=" + s.SubstituteAmount); protoPassed++;
                                SelfTests.Assert(BusinessRules.MoneyEquals(s.NoInvoiceAmount, 100m), "summarize(noonly)：无票合计=100 实际=" + s.NoInvoiceAmount); protoPassed++;
                                SelfTests.Assert(s.TotalPayable==100m, "summarize(noonly)：总应付=100 实际=" + s.TotalPayable); protoPassed++;
                                SelfTests.Assert(s.ScreenshotIssues.Count == 0, "summarize(noonly)：截图 hash 一致 实际=" + s.ScreenshotIssues.Count); protoPassed++;
                                SelfTests.Assert(s.Discrepancies.Count == 0, "summarize(noonly)：单元格与 JSON 一致无差异 实际=" + s.Discrepancies.Count); protoPassed++;
                            }
                        }
                    }
                }
                protoNote = $"；导出协议 {protoPassed} 项通过（Excel 环境）";
            }
        }
        // ===== 报销单处理：已开票 sheet「总计」行定位（替票分类基线，纯 OpenXml 无需 Excel 环境）=====
        // 替票口径：总计行以上=正常有票，以下=替票；FinanceTotalRow.Find 必须准确命中 A 列「总计」行号。
        // 无「已开票」页时由 TrySheetPart 返回 null → Find 返回 null，纯无票单场景在 Task2 端到端覆盖。
        if (File.Exists(protoTpl))
        {
            var totalRow = FinanceTotalRow.Find(WorkbookPackage.Read(protoTpl));
            SelfTests.Assert(totalRow == 32, "总计行定位：空白模板已开票 sheet 总计行=32");
            // 合法性放宽：无嵌入附件、但含「已开票/未开票」sheet 的报销单仍应入库（纯无票/空表兼容，不阻断）
            var scanTpl = WorkerOperations.Run(new WorkerRequest("finance-scan", request.WorkDirectory, Inputs: [protoTpl]));
            SelfTests.Assert(scanTpl.Files?.Count == 1, "finance-scan：无嵌入附件的模板报销单仍入库（合法性放宽）");
            // 入库文件应标注形态：模板同时含已开票 + 未开票页 → 两个标志均为 true
            SelfTests.Assert(scanTpl.Files![0].HasInvoiced && scanTpl.Files[0].HasNoInvoice, "finance-scan：入库文件标注 HasInvoiced/HasNoInvoice 形态");
        }
        return new(Target:"48 项业务/配置检查通过" + protoNote);
    }
}

