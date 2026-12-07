using System.Text.Json;
using System.Text.RegularExpressions;

public record Invoice(string Path, string Origin, string Sha256, string Number, string IssueDate,
    string Date, string DateSource, string Category, decimal Amount, string Buyer, int Pages, string Text,
    string TaxNumber = "", string Code = "", string[]? SourceFiles = null)
{
    public string Identity => string.IsNullOrEmpty(Code) ? Number : Code + "_" + Number;
}
public record CompanyProfile(string Name, string TaxNumber, string Address = "", string Account = "", string Bank = "");
public record WorkerRequest(string Mode, string WorkDirectory, string[]? Inputs = null, string? File = null,
    int Page = 1, string? Source = null, string? Target = null, string? Month = null,
    string Office = "auto", List<Invoice>? Invoices = null, bool NewWorkbook = true,
    int ParentProcessId = 0, string? ExpectedHash = null, string? TypographySource = null);
public record ImportProblem(string Origin, string Message, string? Path = null);
public record DiscoveredFile(string Path, string Origin, string[] Sources);
public record WorkerResult(List<Invoice>? Invoices = null, List<ImportProblem>? Errors = null,
    string? PreviewPath = null, string? Month = null, string? Target = null, string? Error = null, List<DiscoveredFile>? Files = null);
public static class BusinessRules
{
    public static string Normalize(string text) => Regex.Replace(text.Normalize(System.Text.NormalizationForm.FormKC), @"\s+", "");
    public static string Validate(Invoice invoice, CompanyProfile company, string month)
    {
        if (invoice.Amount <= 0) return "金额异常";
        if (Normalize(invoice.Buyer) != Normalize(company.Name)) return "抬头不符";
        if (invoice.TaxNumber.Length > 0 && !Normalize(invoice.TaxNumber).Equals(Normalize(company.TaxNumber), StringComparison.OrdinalIgnoreCase)) return "税号不符";
        if (!invoice.Date.StartsWith(month + "-", StringComparison.Ordinal)) return "非本月";
        return "可纳入";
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
