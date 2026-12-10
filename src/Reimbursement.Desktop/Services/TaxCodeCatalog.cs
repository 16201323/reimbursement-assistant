using System.IO;
using System.Text.Json;

namespace Reimbursement.Desktop.Services;

/// <summary>
/// 单条《商品和服务税收分类编码》记录。
/// 字段对应快审计整理的税务总局编码表（fields = c,p,n,a,d,t,r,m,k,l,b）。
/// </summary>
public sealed record TaxCode
{
    /// <summary>c 税收分类编码（19 位）。</summary>
    public string Code { get; init; } = "";
    /// <summary>p 上级编码。</summary>
    public string Parent { get; init; } = "";
    /// <summary>n 税收分类名称。</summary>
    public string Name { get; init; } = "";
    /// <summary>a 分类简称，即发票票面“项目”栏打印的“开票商品名称”。</summary>
    public string ShortName { get; init; } = "";
    /// <summary>d 说明。</summary>
    public string Description { get; init; } = "";
    /// <summary>t 税率（一般纳税人口径）。</summary>
    public string TaxRate { get; init; } = "";
    /// <summary>r 征收率（小规模纳税人口径）。</summary>
    public string LevyRate { get; init; } = "";
    /// <summary>m 特殊征收政策，如“简易征收”“免税”“稀土产品”“不征税”等。</summary>
    public string Policy { get; init; } = "";
    /// <summary>k 同义词/关键词，用于模糊匹配。</summary>
    public string Keywords { get; init; } = "";
    /// <summary>l 层级：0=汇总分类节点（不可直接开票），1=可开票明细。</summary>
    public int Level { get; init; }
    /// <summary>层级的中文说明，供界面行详情直接绑定。</summary>
    public string LevelText => Level == 1 ? "可开票明细" : "汇总分类（不可直接开票）";
    /// <summary>b 备注/法规依据。</summary>
    public string Remark { get; init; } = "";
    /// <summary>预拼接的小写搜索文本（编码+名称+简称+同义词+说明），供高性能包含匹配，避免每次查询重复 ToLower。</summary>
    public string SearchText { get; init; } = "";
}

/// <summary>
/// 商品税收分类编码库：内存持有全量数据，提供毫秒级搜索。
/// 加载优先级：本地缓存（联网下载的最新版）→ 随包内嵌基线（兜底）。
/// 数据量约 4700 条，全量常驻内存，查询不碰磁盘，性能最优。
/// </summary>
public sealed class TaxCodeCatalog
{
    /// <summary>当前数据版本号（如 2026-06-29）。</summary>
    public string Version { get; }
    /// <summary>全部编码（含汇总分类节点）。</summary>
    public IReadOnlyList<TaxCode> All { get; }
    /// <summary>可开票明细（Level=1），默认查询范围。</summary>
    public IReadOnlyList<TaxCode> Details { get; }

    private TaxCodeCatalog(string version, List<TaxCode> all)
    {
        Version = version;
        All = all;
        Details = all.FindAll(x => x.Level == 1);
    }

    // —— 本地缓存路径 —— //
    private static string CacheDir => Path.Combine(SettingsStore.Root, "TaxCode");
    internal static string CacheDataPath => Path.Combine(CacheDir, "catalog.json");
    internal static string CacheVersionPath => Path.Combine(CacheDir, "version.txt");

    /// <summary>
    /// 加载编码库：优先本地缓存，缓存缺失/损坏则回退到随包内嵌基线。
    /// 任何情况下都保证返回可用数据（内嵌基线一定存在）。
    /// </summary>
    public static TaxCodeCatalog Load()
    {
        // 1) 优先本地缓存（联网下载的最新版）
        if (File.Exists(CacheDataPath))
        {
            try { return Parse(File.ReadAllText(CacheDataPath)); }
            catch { /* 缓存损坏，回退内嵌基线 */ }
        }
        // 2) 回退内嵌基线（随 EXE 发布的最新版，兜底）
        using var res = typeof(TaxCodeCatalog).Assembly.GetManifestResourceStream("TaxCodeCatalog.json")
            ?? throw new FileNotFoundException("内嵌税收分类编码库缺失");
        using var sr = new StreamReader(res);
        return Parse(sr.ReadToEnd());
    }

    /// <summary>读取本地缓存记录的版本号；无缓存返回空。</summary>
    public static string? LoadCachedVersion()
    {
        try { return File.Exists(CacheVersionPath) ? File.ReadAllText(CacheVersionPath).Trim() : null; }
        catch { return null; }
    }

    /// <summary>
    /// 从 JSON 文本解析编码库，并校验结构合法性（行数与声明 count 一致、字段齐全）。
    /// 校验失败抛异常，由调用方决定降级。
    /// </summary>
    internal static TaxCodeCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = root.GetProperty("version").GetString() ?? "unknown";
        var count = root.GetProperty("count").GetInt32();
        var rows = root.GetProperty("rows");
        if (rows.GetArrayLength() != count)
            throw new InvalidDataException($"编码库行数({rows.GetArrayLength()})与声明 count({count})不一致");

        var list = new List<TaxCode>(count);
        foreach (var row in rows.EnumerateArray())
        {
            // fields = [c, p, n, a, d, t, r, m, k, l, b]
            var code = row[0].GetString() ?? "";
            var name = row[2].GetString() ?? "";
            var shortName = row[3].GetString() ?? "";
            var desc = row[4].GetString() ?? "";
            var keywords = row[8].GetString() ?? "";
            list.Add(new TaxCode
            {
                Code = code,
                Parent = row[1].GetString() ?? "",
                Name = name,
                ShortName = shortName,
                Description = desc,
                TaxRate = row[5].GetString() ?? "",
                LevyRate = row[6].GetString() ?? "",
                Policy = row[7].GetString() ?? "",
                Keywords = keywords,
                Level = row[9].GetInt32(),
                Remark = row[10].GetString() ?? "",
                // 预拼接小写搜索文本，查询时一次 Contains 即可过滤，无需逐字段 ToLower
                SearchText = string.Join(' ', code, name, shortName, keywords, desc).ToLowerInvariant()
            });
        }
        return new TaxCodeCatalog(version, list);
    }

    /// <summary>提取顶层 6 大类（p 全 0 的汇总节点），用于大类筛选下拉。</summary>
    public IReadOnlyList<TaxCode> Categories()
        => All.Where(x => x.Parent == "0000000000000000000").ToList();

    /// <summary>
    /// 搜索编码：对编码/名称/简称/同义词/说明做包含匹配。
    /// </summary>
    /// <param name="keyword">关键词；为空时返回指定范围内的全部记录。</param>
    /// <param name="categoryCode">大类编码（取首位 1-6 筛选）；为空不筛选。</param>
    /// <param name="includeSummary">是否包含汇总分类节点（默认只查可开票明细）。</param>
    /// <returns>按相关度排序的结果：名称命中 &gt; 简称命中 &gt; 同义词命中 &gt; 编码命中 &gt; 说明命中。</returns>
    public IEnumerable<TaxCode> Search(string? keyword, string? categoryCode = null, bool includeSummary = false)
    {
        IEnumerable<TaxCode> source = includeSummary ? All : Details;

        // 按大类筛选（取编码首位）
        if (!string.IsNullOrEmpty(categoryCode) && categoryCode.Length >= 1)
        {
            var head = categoryCode[0];
            source = source.Where(x => x.Code.Length > 0 && x.Code[0] == head);
        }

        if (string.IsNullOrWhiteSpace(keyword))
            return source;

        var kw = keyword.Trim().ToLowerInvariant();
        // 先用预计算的 SearchText 快速过滤（一次 Contains），再对命中结果算分排序
        return source
            .Where(x => x.SearchText.Contains(kw, StringComparison.Ordinal))
            .Select(x =>
            {
                int score = 0;
                if (x.Name.ToLowerInvariant().Contains(kw, StringComparison.Ordinal)) score += 100;
                if (x.ShortName.ToLowerInvariant().Contains(kw, StringComparison.Ordinal)) score += 60;
                if (!string.IsNullOrEmpty(x.Keywords) && x.Keywords.ToLowerInvariant().Contains(kw, StringComparison.Ordinal)) score += 40;
                if (x.Code.Contains(keyword.Trim(), StringComparison.Ordinal)) score += 30;
                if (!string.IsNullOrEmpty(x.Description) && x.Description.ToLowerInvariant().Contains(kw, StringComparison.Ordinal)) score += 10;
                return new { Item = x, Score = score };
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Code)
            .Select(x => x.Item);
    }
}
