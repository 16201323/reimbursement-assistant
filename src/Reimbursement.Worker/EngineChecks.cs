internal static class EngineChecks
{
    public static WorkerResult Run(WorkerRequest request)
    {
        var company = new CompanyProfile("测试 公司", "123456789012345678");
        var invoice = new Invoice("x.pdf","x","hash","0001","2026-12-01","2026-12-01","消费日期","其他费用",1.01m,"测试公司",1,"",company.TaxNumber);
        SelfTests.Assert(BusinessRules.Validate(invoice,company,"2026-12")=="可纳入","空白归一化");
        SelfTests.Assert(BusinessRules.Validate(invoice with { TaxNumber="999999999999999999" },company,"2026-12")=="税号不符","税号不能只比名称");
        SelfTests.Assert(BusinessRules.Validate(invoice,company,"2026-11")=="非本月","跨月");
        SelfTests.Assert(BusinessRules.Validate(invoice with { Amount=0 },company,"2026-12")=="金额异常","零金额");
        SelfTests.Assert(invoice with { Code="123456789012" } != invoice,"传统发票代码参与身份");
        var path=Path.Combine(request.WorkDirectory,"settings-test.json");SettingsStore.Save(new AppSettings(),path);
        SelfTests.Assert(SettingsStore.Load(path).Companies.Count==2,"配置保存回读及两家预置公司");
        var legacy=Path.Combine(request.WorkDirectory,"legacy-settings.json");
        SettingsStore.Save(new AppSettings{Companies=[new("用户修改名称","91340102MAKN8GLW7H",Address:"用户修改地址")],Office="wps"},legacy);
        var merged=SettingsStore.Load(legacy);
        SelfTests.Assert(merged.Companies.Count==2&&merged.Companies[0].Name=="合肥诚纬科技有限公司"&&merged.Office=="wps","公司以预置配置为准、办公软件偏好保留");
        SelfTests.Assert(merged.Companies.Single(c=>c.TaxNumber=="12100000858260583P").Name=="中国直升机设计研究所","新增公司名称及税号");
        return new(Target:"6 项业务/配置检查通过");
    }
}

