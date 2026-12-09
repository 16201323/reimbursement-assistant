using System.IO;
using System.Text.Json;
using System.Security.Cryptography;

namespace Reimbursement.Desktop.Services;

public sealed record WaterLedgerEntry(string Company, int Year, int Period, bool Quarterly, decimal Sales,
    decimal Basis, string BasisNote, bool SmallEligible, WaterFundSubject Subject, decimal Rate,
    decimal Ratio, decimal Calculated, decimal? Declared, decimal? Paid, string Status,
    string DeclarationDate, string Remark, string PolicyVersion)
{
    public string PeriodText => Quarterly ? $"{Year}年第{Period}季度" : $"{Year}-{Period:00}";
    public string Difference => Declared.HasValue ? (Declared.Value-Calculated).ToString("N2") : "—";
    public string Comparison => !Declared.HasValue ? "待填申报额" : Declared.Value == Calculated ? "一致" : "需核查";
    public int StartMonth => Quarterly ? (Period-1)*3+1 : Period;
    public int EndMonth => Quarterly ? Period*3 : Period;
}
public sealed record WaterCheckItemData(string Company, int Year, int Index, string Actual, string Status);
public sealed class WaterLedgerDocument
{
    public int Version { get; set; } = 1;
    public List<WaterLedgerEntry> Entries { get; set; } = [];
    public List<WaterCheckItemData> Checks { get; set; } = [];
}

public sealed class WaterLedgerStore(string? file = null)
{
    private string? _fingerprint;
    public string FilePath { get; } = file ?? Path.Combine(SettingsStore.Root,"Finance","water-ledger.json");
    public WaterLedgerDocument Load()
    {
        if (!File.Exists(FilePath)) { _fingerprint=null; return new(); }
        var bytes=File.ReadAllBytes(FilePath);
        var doc = JsonSerializer.Deserialize<WaterLedgerDocument>(bytes) ?? throw new InvalidDataException("水利台账内容为空，原文件未覆盖。");
        if (doc.Version != 1 || doc.Entries == null || doc.Checks == null || doc.Entries.Any(e => e.Year < 2026 || e.Period < 1 || e.Period > (e.Quarterly?4:12) || e.Calculated < 0))
            throw new InvalidDataException("水利台账版本或记录无效，原文件未覆盖。");
        _fingerprint=Convert.ToHexString(SHA256.HashData(bytes));
        return doc;
    }
    public void Save(WaterLedgerDocument doc)
    {
        var current=File.Exists(FilePath)?Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(FilePath))):null;
        if(current!=_fingerprint)throw new IOException("台账已被其他窗口或外部程序更改，请关闭后重新载入核对。");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
        var temp = FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(doc,new JsonSerializerOptions {WriteIndented=true}));
            if (File.Exists(FilePath)) File.Copy(FilePath,FilePath+".bak",true);
            File.Move(temp,FilePath,true);
            _fingerprint=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(FilePath)));
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    public static void Upsert(WaterLedgerDocument doc, WaterLedgerEntry entry)
    {
        var same = doc.Entries.FirstOrDefault(e => e.Company==entry.Company && e.Year==entry.Year && e.Period==entry.Period && e.Quarterly==entry.Quarterly);
        if (doc.Entries.Any(e => e != same && e.Company==entry.Company && e.Year==entry.Year && e.StartMonth<=entry.EndMonth && e.EndMonth>=entry.StartMonth))
            throw new InvalidDataException("已有重叠月份/季度台账，请核对征期，避免重复记录。");
        if (same != null) doc.Entries.Remove(same);
        doc.Entries.Add(entry);
    }
}
