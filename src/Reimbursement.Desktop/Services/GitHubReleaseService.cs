using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Services;

internal static class GitHubReleaseService
{
    internal static bool IsStableVersion(string text)=>Regex.IsMatch(text,@"^\d+\.\d+\.\d+$")&&Version.TryParse(text,out _);
    internal static void ValidateRepository(string repository)
    {if(!Regex.IsMatch(repository,@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))throw new InvalidDataException("GitHub 仓库名称无效");}
    internal static bool IsStableRelease(JsonElement root)
    {
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())return false;
        var tag=root.GetProperty("tag_name").GetString()??"";
        return IsStableVersion(tag.StartsWith('v')?tag[1..]:tag);
    }
    internal static async Task<ReleaseManifest?> LatestAsync(HttpClient client,AppSettings settings,CancellationToken token=default)
    {
        ValidateRepository(settings.UpdateRepository);
        // 不走 api.github.com：匿名接口每 IP 每小时仅 60 次配额，国内共享出口极易被 403 限流，
        // 导致“检查更新”整步失败。改用 GitHub 免配额的 latest 资产端点：
        //   https://github.com/{repo}/releases/latest/download/{asset}
        // 该端点会自动重定向到最新【非草稿、非预发布】release 的同名资产，不消耗 API 配额。
        // 重定向链（github.com → github.com/releases/download/vX → release-assets.githubusercontent.com）
        // 均在 UpdateTransport.IsTrusted 白名单内，安全性与此前一致。
        var manifestUri=new Uri($"https://github.com/{settings.UpdateRepository}/releases/latest/download/update-manifest.json");
        using var manifestResponse=await UpdateTransport.GetAsync(client,manifestUri,token);
        // 仓库尚无正式版（latest 不存在或该 release 缺少清单资产）时 GitHub 返回 404，此时不误报更新。
        if(manifestResponse.StatusCode==HttpStatusCode.NotFound)return null;
        manifestResponse.EnsureSuccessStatusCode();
        var manifest=JsonSerializer.Deserialize<ReleaseManifest>(await UpdateTransport.ReadJsonAsync(manifestResponse,token),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("更新清单为空");
        UpdateViewModel.VerifyRelease(manifest,settings.UpdatePublicKeyPem);
        // 下载地址必须属于本仓库；并校验清单自洽：URL 中的版本号应与签名清单版本一致，
        // 防止被替换成指向旧版本的有效签名清单。
        var assetUri=new Uri(manifest.Url);
        ValidateAssetUri(assetUri,settings.UpdateRepository);
        if(!assetUri.AbsolutePath.Contains($"/releases/download/v{manifest.Version}/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("签名清单的下载地址与版本不一致");
        return manifest;
    }
    private static void ValidateAssetUri(Uri uri,string repository)
    {
        if(uri.Scheme!="https"||uri.Host!="github.com"||!uri.AbsolutePath.StartsWith('/'+repository+"/releases/download/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("更新文件不属于配置的 GitHub 仓库");
    }
}
