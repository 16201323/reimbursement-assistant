using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace Reimbursement.Desktop.Services;

/// <summary>更新进度：StatusText 状态文案，Percent 百分比（-1 表示不确定进度）。</summary>
public sealed record TaxCodeUpdateProgress(string StatusText, int Percent);

/// <summary>更新结果状态。</summary>
public enum TaxCodeUpdateStatus { Checking, UpToDate, Updated, Failed }

/// <summary>更新结果：状态、本地版本、远程版本、提示信息。</summary>
public sealed record TaxCodeUpdateResult(TaxCodeUpdateStatus Status, string? LocalVersion, string? RemoteVersion, string Message);

/// <summary>
/// 商品税收分类编码库更新服务（方案二：客户端自动跟随快审计）。
/// 流程：抓快审计页面 → 解析其 JS 中的最新版本号与数据文件地址 → 对比本地 → 有新版则下载（带进度）→ 校验 → 原子覆盖本地缓存。
/// 任何一步失败都不抛异常，返回 Failed 状态，由调用方降级使用本地/内嵌数据，绝不影响查询功能。
/// </summary>
public sealed class TaxCodeUpdateService : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _sourceUrl;

    // 匹配页面引用的 Nuxt JS chunk（如 /_nuxt/C4qY_8Nv.js）
    private static readonly Regex ChunkRegex = new(@"/_nuxt/[A-Za-z0-9_\-]+\.js", RegexOptions.Compiled);
    // 匹配版本号（快审计写法 const J0="2026-06-29"，兼容 version:"..." 写法）
    private static readonly Regex VersionRegex = new(@"(?:J0|version)\s*[:=]\s*""([0-9]{4}-[0-9]{2}-[0-9]{2})""", RegexOptions.Compiled);
    // 匹配数据文件路径（快审计写法 Z0="/data/tax-classification-codes.2026-06-29.46e14896.json"）
    private static readonly Regex DataPathRegex = new(@"(?:Z0|data[A-Za-z]*)\s*[:=]\s*""([^""]*tax-classification-codes[^""]+\.json)""", RegexOptions.Compiled);

    public TaxCodeUpdateService() : this(SafeLoadSettings()) { }

    public TaxCodeUpdateService(AppSettings settings)
    {
        _sourceUrl = string.IsNullOrWhiteSpace(settings.TaxCodeSourceUrl)
            ? "https://www.kuaishenji.com/tools/tax-classification-code"
            : settings.TaxCodeSourceUrl;
        var timeout = settings.TaxCodeTimeoutSeconds > 0 ? settings.TaxCodeTimeoutSeconds : 20;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(timeout) };
        // 模拟浏览器 UA：快审计对默认/空 UA 可能返回空页面
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36");
    }

    private static AppSettings SafeLoadSettings()
    {
        try { return SettingsStore.Load(); } catch { return new AppSettings(); }
    }

    /// <summary>校验目标地址 host 在允许范围内（仅快审计），防止配置被篡改导向恶意地址。</summary>
    private static void EnsureHost(Uri uri)
    {
        if (!uri.Host.EndsWith("kuaishenji.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("数据源地址不在允许范围内（仅 kuaishenji.com）");
    }

    private sealed record RemoteInfo(string Version, string DataUrl);

    /// <summary>
    /// 检查并更新编码库。打开窗口时调用：先用本地数据展示，再后台异步调用本方法。
    /// </summary>
    public async Task<TaxCodeUpdateResult> CheckAndUpdateAsync(IProgress<TaxCodeUpdateProgress>? progress = null, CancellationToken ct = default)
    {
        // 本地版本：优先缓存记录的版本，缓存无则取内嵌基线版本（避免首次安装不必要的重复下载）
        var localVersion = TaxCodeCatalog.LoadCachedVersion() ?? TaxCodeCatalog.Load().Version;
        try
        {
            progress?.Report(new TaxCodeUpdateProgress("正在检查更新…", -1));

            var remote = await DiscoverRemoteAsync(ct);
            if (remote == null)
                return new TaxCodeUpdateResult(TaxCodeUpdateStatus.Failed, localVersion, null, "无法解析数据源页面，请检查网络连接");

            // 已是最新：ISO 日期字符串字典序等价于日期序
            if (string.Equals(remote.Version, localVersion, StringComparison.Ordinal))
                return new TaxCodeUpdateResult(TaxCodeUpdateStatus.UpToDate, localVersion, remote.Version, $"当前已是最新版本（{remote.Version}）");

            // 发现新版：下载（带进度）
            progress?.Report(new TaxCodeUpdateProgress($"发现新版本 {remote.Version}，正在下载…", 0));
            var json = await DownloadWithProgressAsync(remote.DataUrl, progress, ct);

            // 校验下载内容结构合法（行数与 count 一致、字段齐全），损坏则丢弃，不覆盖本地
            var catalog = TaxCodeCatalog.Parse(json);
            if (!string.Equals(catalog.Version, remote.Version, StringComparison.Ordinal))
                return new TaxCodeUpdateResult(TaxCodeUpdateStatus.Failed, localVersion, remote.Version, "下载数据版本校验失败，已保留本地版本");

            // 原子覆盖本地缓存：先写 .tmp，校验通过后再替换正式文件，防止半写损坏
            Directory.CreateDirectory(Path.GetDirectoryName(TaxCodeCatalog.CacheDataPath)!);
            var tmp = TaxCodeCatalog.CacheDataPath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(TaxCodeCatalog.CacheDataPath)) File.Delete(TaxCodeCatalog.CacheDataPath);
            File.Move(tmp, TaxCodeCatalog.CacheDataPath);
            File.WriteAllText(TaxCodeCatalog.CacheVersionPath, remote.Version);

            progress?.Report(new TaxCodeUpdateProgress($"已更新到 {remote.Version}，数据已刷新", 100));
            return new TaxCodeUpdateResult(TaxCodeUpdateStatus.Updated, localVersion, remote.Version, $"已更新到 {remote.Version}");
        }
        catch (OperationCanceledException)
        {
            return new TaxCodeUpdateResult(TaxCodeUpdateStatus.Failed, localVersion, null, "更新已取消");
        }
        catch (Exception ex)
        {
            return new TaxCodeUpdateResult(TaxCodeUpdateStatus.Failed, localVersion, null, "更新失败：" + ex.Message);
        }
    }

    /// <summary>抓快审计页面，解析其 JS chunk 中的最新版本号与数据文件地址。</summary>
    private async Task<RemoteInfo?> DiscoverRemoteAsync(CancellationToken ct)
    {
        var baseUri = new Uri(_sourceUrl);
        EnsureHost(baseUri);
        var html = await _http.GetStringAsync(_sourceUrl, ct);

        // 提取页面引用的所有 Nuxt JS chunk 地址
        var chunkPaths = ChunkRegex.Matches(html).Select(m => m.Value).Distinct().ToList();
        if (chunkPaths.Count == 0) return null;

        // 并发下载所有 chunk，定位含版本号与数据文件地址的那个
        var chunkUrls = chunkPaths.Select(p => new Uri(baseUri, p).ToString()).ToList();
        var tasks = chunkUrls.Select(u => SafeGetStringAsync(u, ct)).ToList();
        var contents = await Task.WhenAll(tasks);

        string? version = null, dataPath = null;
        foreach (var text in contents)
        {
            if (text == null) continue;
            var (v, d) = ExtractFromJs(text);
            if (version == null) version = v;
            if (dataPath == null) dataPath = d;
            if (version != null && dataPath != null) break;
        }
        if (version == null || dataPath == null) return null;

        return new RemoteInfo(version, new Uri(baseUri, dataPath).ToString());
    }

    /// <summary>从 JS chunk 文本中提取版本号与数据文件路径（供 DiscoverRemoteAsync 与自检复用，不依赖网络）。</summary>
    internal static (string? Version, string? DataPath) ExtractFromJs(string js)
    {
        string? version = null, dataPath = null;
        var vm = VersionRegex.Match(js);
        if (vm.Success) version = vm.Groups[1].Value;
        var dm = DataPathRegex.Match(js);
        if (dm.Success) dataPath = dm.Groups[1].Value;
        return (version, dataPath);
    }

    /// <summary>下载单个 chunk 文本，失败返回 null（不让一个 chunk 失败拖垮整体解析）。</summary>
    private async Task<string?> SafeGetStringAsync(string url, CancellationToken ct)
    {
        try { return await _http.GetStringAsync(url, ct); }
        catch { return null; }
    }

    /// <summary>下载数据文件并报告进度；强制 identity 编码避免 zstd 解压依赖。</summary>
    private async Task<string> DownloadWithProgressAsync(string url, IProgress<TaxCodeUpdateProgress>? progress, CancellationToken ct)
    {
        EnsureHost(new Uri(url));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.AcceptEncoding.ParseAdd("identity");
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? -1L;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream(total > 0 ? (int)Math.Min(total, 8 * 1024 * 1024) : 65536);
        var buffer = new byte[81920];
        long read = 0; int n;
        while ((n = await stream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
        {
            ms.Write(buffer, 0, n);
            read += n;
            if (total > 0)
            {
                var pct = (int)(read * 100 / total);
                progress?.Report(new TaxCodeUpdateProgress($"正在下载… {pct}%", pct));
            }
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Dispose() => _http.Dispose();
}
