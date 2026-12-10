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
        return new(Target:"44 项业务/配置检查通过");
    }
}

