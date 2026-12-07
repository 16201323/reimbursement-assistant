using System.Text.Json;

internal static class DefaultConfiguration
{
    internal static readonly string Json=Read();
    private static string Read()
    {
        using var stream=typeof(DefaultConfiguration).Assembly.GetManifestResourceStream("Settings.Default.json")
            ?? throw new InvalidDataException("缺少内嵌默认配置");
        using var reader=new StreamReader(stream);return reader.ReadToEnd();
    }
    internal static List<CompanyProfile> Companies()
    {
        using var document=JsonDocument.Parse(Json);
        return document.RootElement.GetProperty("Companies").Deserialize<List<CompanyProfile>>()
            ?? throw new InvalidDataException("默认公司资料无效");
    }
}
