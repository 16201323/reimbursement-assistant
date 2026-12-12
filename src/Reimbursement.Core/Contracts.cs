using System.Text.Json;
using System.Text.RegularExpressions;

public record Invoice(string Path, string Origin, string Sha256, string Number, string IssueDate,
    string Date, string DateSource, string Category, decimal Amount, string Buyer, int Pages, string Text,
    string TaxNumber = "", string Code = "", string[]? SourceFiles = null, InvoiceRecognitionInfo? Recognition = null, InvoiceCorrectionAudit? Correction = null, string Purpose = InvoicePurposes.Monthly)
{
    public string Identity => string.IsNullOrEmpty(Code) ? Number : Code + "_" + Number;
}
// 无票报销记录（付款截图）：与 Invoice 不同，无 PDF 可识别，金额/日期/分类均为人工填写；
// 仅 Confirmed=true 的记录才计入合计与导出。Sha256 用于与导出 xlsx 中嵌入的图片锚点匹配（历史回读）。
public record NoInvoicePayment(string Path, string Sha256, string Date, string Category, decimal Amount, bool Confirmed, string Origin = "", string? Note = null);
public record InvoiceItem(string Name, decimal Amount, decimal? TaxAmount, string TaxTreatment,
    int Page, double Left, double Bottom, double Right, double Top);
public record InvoiceRecognitionInfo(string Kind, string Subtype, string RuleVersion, string TextEngine, InvoiceItem[] Items);
public record InvoiceValues(string Number, string Code, string IssueDate, string Date, string Category, decimal Amount, string Buyer, string TaxNumber, string Subtype)
{
    public static InvoiceValues From(Invoice value) => new(value.Number, value.Code, value.IssueDate, value.Date, value.Category, value.Amount, value.Buyer, value.TaxNumber, value.Recognition?.Subtype ?? "");
}
public record InvoiceManualEdit(InvoiceValues Values, string Reason);
public record InvoiceCorrectionRevision(InvoiceManualEdit Edit, string AppliedUtc);
public record InvoiceCorrectionAudit(int Version, string PdfSha256, InvoiceValues? AutomaticValues, string? AutomaticError, InvoiceManualEdit Edit, string AppliedUtc, InvoiceCorrectionRevision[]? Revisions = null);
public record InvoiceDraft(InvoiceValues Values, string Explanation, string PdfSha256);
public record CompanyProfile(string Name, string TaxNumber, string Address = "", string Account = "", string Bank = "");
// 财务专用登录凭据：存于默认配置 settings.default.json，仅本机内部财务人员使用；登录状态本次运行有效，不跨启动持久化
public record FinanceAuth(string Account, string Password);
public record WorkerRequest(string Mode, string WorkDirectory, string[]? Inputs = null, string? File = null,
    int Page = 1, string? Source = null, string? Target = null, string? Month = null,
    string Office = "auto", List<Invoice>? Invoices = null, bool NewWorkbook = true,
    int ParentProcessId = 0, string? ExpectedHash = null, string? TypographySource = null, InvoiceManualEdit? ManualEdit = null, InvoiceCorrectionAudit? PreviousCorrection = null,
    bool ImagesOnly = false, string ExportMode = "all", List<NoInvoicePayment>? NoInvoicePayments = null, string? TaskId = null, string? Company = null,
    bool IncludePartialInvoice = false);
// 异常级别：Warning=黄色警示（如被拦截的截图，员工可核对），Error=红色错误（如发票识别失败/文件异常）
public enum ProblemSeverity { Warning, Error }
// Origin=来源/文件名（展示用）；Purpose=所属页签（InvoicePurposes 常量，空串=通用/跨页签），供异常弹窗按页签筛选与定位
public record ImportProblem(string Origin, string Message, string? Path = null, ProblemSeverity Severity = ProblemSeverity.Warning, string Purpose = "", string? SourceIdentity = null, PartialInvoice? PartialInvoice = null);
// 异常级别判定规则集中处：与 InvoiceRow 行颜色、IssuesWindow 弹窗级别保持一致，避免散落各处漏传 Severity 导致级别错位。
public static class ProblemSeverityRules
{
    /// <summary>识别阶段异常定级：读不到可用票面的严重异常（识别失败/含多张发票）为错误级，其余为警告级。</summary>
    public static ProblemSeverity ForRecognition(string? message)
    {
        if (string.IsNullOrEmpty(message)) return ProblemSeverity.Warning;
        // worker 端识别异常均以“识别失败：”开头抛出（含 RecognitionIdentity 的“含多张发票”），
        // 经 UserMessage.From 中文原样保留；命中即判错误级，与 InvoiceRow 行颜色（红）、弹窗级别一致。
        if (message.Contains("识别失败", StringComparison.Ordinal)
            || message.Contains("含多张发票", StringComparison.Ordinal))
            return ProblemSeverity.Error;
        return ProblemSeverity.Warning;
    }
}
public record FinanceInvoiceMetadata(string Number, string Seller, decimal? Amount);
// 财务汇总金额来自原件及付款记录，AmountComparison 单独保留表内数据和可核对的重算依据。
// 单元格金额差异记入 Discrepancies，截图摘要异常记入 ScreenshotIssues。
//   InvoicedAmount   = 已开票 sheet 总计行以上正常发票 PDF 票面金额合计（Kind=Invoice）
//   SubstituteAmount = 已开票 sheet 总计行以下替票 PDF 票面金额合计（Kind=Substitute）
//   NoInvoiceAmount  = 未开票 sheet CW_NOPAY JSON 中 Confirmed 记录金额合计
//   VoidSubstitute   = 替票超出无票的作废额 = AmountMath.VoidSubstitute(Substitute, NoInvoice)
//   未通过校核时 TotalPayable 和 FilePayable 为空，通过校核的单页 FilePayable 为本页表内应付。
//   TotalPayable     = 总应付 = AmountMath.TotalPayable(Invoiced, NoInvoice)（替票只 redistributes 不改变总额）
public record FinanceSummary(
    decimal InvoicedAmount, decimal SubstituteAmount, decimal NoInvoiceAmount,
    decimal VoidSubstitute, decimal? TotalPayable,
    List<FinanceDiscrepancy> Discrepancies, List<string> ScreenshotIssues,
    decimal? FilePayable = null, SettlementContext? Context = null, List<string>? Issues = null,
    int RecognizedCount = 0, int PdfCount = 0, bool Partial = false, bool HasNoInvoiceAmount = true,
    bool HasInvoiceAmount = true, bool HasSubstituteAmount = true, FinanceAmountComparison? AmountComparison = null);
public record FinanceAmounts(decimal? Invoiced, decimal? Substitute, decimal? InvoicedPayable,
    decimal? Unbilled, decimal? VoidSubstitute, decimal? UnbilledPayable, decimal? TotalPayable);
public record FinanceAmountComparison(FinanceAmounts Workbook, FinanceAmounts Recomputed);
// 单元格填报值与票面/JSON 重算值的差异（超 1 分即记）；Field 为单元格标签（如「新开票」「应付款」）
public record FinanceDiscrepancy(string Field, decimal CellValue, decimal RecognizedValue, decimal Diff);
// 财务发现文件的形态分类（DiscoveredFile.Kind 取值）：
//   Invoice    = 已开票 sheet 总计行及以上的正常发票 PDF；
//   Substitute = 已开票 sheet 总计行以下的替票 PDF；
//   Shot       = 未开票 sheet 嵌入的无票付款截图；
//   空串       = 未分类（如 scan 阶段仅发现报销单、尚未提取明细）。
public static class FinanceFileKinds
{
    public const string Invoice = "invoice";
    public const string Substitute = "substitute";
    public const string Shot = "shot";
}
public record DiscoveredFile(string Path, string Origin, string[] Sources, string Sha256 = "", FinanceInvoiceMetadata? FinanceMetadata = null, string Kind = "", bool HasInvoiced = false, bool HasNoInvoice = false, string? SourceIdentity = null);
public record WorkerResult(List<Invoice>? Invoices = null, List<ImportProblem>? Errors = null,
    string? PreviewPath = null, string? Month = null, string? Target = null, string? Error = null, List<DiscoveredFile>? Files = null, InvoiceDraft? Draft = null,
    List<NoInvoicePayment>? NoInvoicePayments = null, FinanceSummary? Summary = null,
    PartialInvoice? PartialInvoice = null);
public record PartialInvoice(string? Number, string? Code, string? Buyer, string? TaxNumber,
    string? IssueDate, string? Date, string? DateSource, string? Kind, string? Category, decimal? Amount, int Pages,
    string? Subtype = null);
public static class ConsumptionTypes
{
    public static string Canonical(string subtype) => subtype switch { "酒类购货" => "其他商品或服务", "铁路乘车" => "铁路", _ => subtype };
    public static readonly IReadOnlyDictionary<string,string> Categories = new Dictionary<string,string>
    {
        ["住宿"]="住宿费",["加油"]="车辆费",["停车"]="车辆费",["道路通行"]="车辆费",
        ["铁路"]="交通票据",["打车"]="交通票据",["旅客运输（工具未细分）"]="交通票据",
        ["航空乘机"]="交通票据",["长途客运"]="交通票据",["市内公共交通"]="交通票据",
        ["餐饮"]="其他费用",["办公用品"]="其他费用",["通讯"]="其他费用",["会议"]="其他费用",["其他商品或服务"]="其他费用",["混合消费"]="其他费用"
    };
}
public static class BusinessRules
{
    public static string Normalize(string text) => Regex.Replace(text.Normalize(System.Text.NormalizationForm.FormKC), @"\s+", "");
    public static bool IsBuyerTaxNumber(string value) =>
        Regex.IsMatch(Normalize(value), @"^(?:[A-Z0-9]{15}|[A-Z0-9]{18}|[A-Z0-9]{20})$", RegexOptions.IgnoreCase);
    private static bool BuyerNameMatches(Invoice invoice, CompanyProfile company) => Normalize(invoice.Buyer) == Normalize(company.Name);
    private static bool BuyerTaxMatches(Invoice invoice, CompanyProfile company) =>
        Normalize(invoice.TaxNumber).Equals(Normalize(company.TaxNumber), StringComparison.OrdinalIgnoreCase);

    public static string? BuyerInformationIssue(Invoice invoice)
    {
        var missingName = string.IsNullOrWhiteSpace(invoice.Buyer);
        var taxIssue = string.IsNullOrWhiteSpace(invoice.TaxNumber) ? "购买方税号为空"
            : !IsBuyerTaxNumber(invoice.TaxNumber) ? "购买方税号格式不完整" : null;
        if (!missingName && taxIssue == null) return null;
        var issues = new[] { missingName ? "购买方名称为空" : null, taxIssue }.OfType<string>().ToArray();
        return "购买方信息不全：" + string.Join("；", issues) + "。请核对原票。";
    }

    public static string DescribeBuyerMismatch(Invoice invoice, CompanyProfile company)
    {
        var reasons = new List<string>(2);
        if (!BuyerNameMatches(invoice, company))
            reasons.Add($"名称不一致（票面：{invoice.Buyer}；当前公司：{company.Name}）");
        if (!BuyerTaxMatches(invoice, company))
            reasons.Add($"税号不一致（票面：{invoice.TaxNumber}；当前公司：{company.TaxNumber}）");
        return "购买方信息非当前公司：" + string.Join("；", reasons) + "。请核对票面及所选公司。";
    }
    // 金融口径金额判等：双方先按分四舍五入（MidpointRounding.AwayFromZero，财务惯例半分进位），再精确比较。
    // 消除 double→decimal 转换与累加产生的微小尾差；相差一分及以上必然判不等，不用容差 epsilon。
    public static bool MoneyEquals(decimal actual, decimal expected)
        => decimal.Round(actual, 2, MidpointRounding.AwayFromZero) == decimal.Round(expected, 2, MidpointRounding.AwayFromZero);
    public static string Validate(Invoice invoice, CompanyProfile company, string month)
    {
        if (BuyerInformationIssue(invoice) != null) return "识别失败";
        // 金额必须为正且精确到分；超过两位小数（如 1.005 元）视为异常，禁止进入报销汇总与导出
        if (!AmountMath.IsPayment(invoice.Amount)) return "金额异常";
        if (!BuyerNameMatches(invoice, company)) return "抬头不符";
        if (!BuyerTaxMatches(invoice, company)) return "税号不符";
        if (!invoice.Date.StartsWith(month + "-", StringComparison.Ordinal)) return "非本月";
        return "可报销";
    }
}
public sealed class AppSettings
{
    public List<CompanyProfile> Companies { get; set; } = DefaultConfiguration.Companies();
    public string Office { get; set; } = "auto";
    public int NoProgressTimeoutSeconds { get; set; } = 180;
    public string UpdateManifestUrl { get; set; } = "";
    public string UpdateRepository { get; set; } = "16201323/reimbursement-assistant";
    public string UpdatePublicKeyPem { get; set; } = "";
    // 商品税收分类编码库：数据源页面（默认快审计整理的税务总局编码表），客户端从此页面解析最新数据文件地址；联网失败时回退本地缓存/内嵌基线
    public string TaxCodeSourceUrl { get; set; } = "https://www.kuaishenji.com/tools/tax-classification-code";
    public int TaxCodeTimeoutSeconds { get; set; } = 20;
    // 财务专用登录凭据：始终取自默认配置，不允许用户配置文件覆盖（避免凭据被本地 settings.json 篡改）
    public FinanceAuth Finance { get; set; } = new("yz", "16204");
}
public static class SettingsStore
{
    public static string Root => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chengwei", "Reimbursement");
    public static AppSettings Load(string? path = null)
    {
        path ??= System.IO.Path.Combine(Root, "settings.json");
        var defaults=JsonSerializer.Deserialize<AppSettings>(DefaultConfiguration.Json) ?? throw new InvalidDataException("默认配置无效");
        if(!System.IO.File.Exists(path))return defaults;
        var settings=JsonSerializer.Deserialize<AppSettings>(System.IO.File.ReadAllText(path)) ?? throw new InvalidDataException("公司配置无法读取");
        settings.Companies=defaults.Companies;
        settings.UpdateRepository=defaults.UpdateRepository;settings.UpdatePublicKeyPem=defaults.UpdatePublicKeyPem;
        // 财务登录凭据以默认配置为准，用户侧 settings.json 不覆盖
        settings.Finance=defaults.Finance;
        return settings;
    }
    public static void Save(AppSettings settings, string? path = null)
    {
        if (settings.Companies.Any(c => string.IsNullOrWhiteSpace(c.Name) || !Regex.IsMatch(c.TaxNumber, "^[A-Za-z0-9]{15,20}$"))) throw new InvalidDataException("公司名称或税号无效");
        path ??= System.IO.Path.Combine(Root, "settings.json");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        System.IO.File.Move(temp, path, true);
    }
}
