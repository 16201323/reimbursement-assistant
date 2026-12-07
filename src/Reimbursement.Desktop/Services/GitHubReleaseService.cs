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
        using var response=await UpdateTransport.GetAsync(client,new Uri($"https://api.github.com/repos/{settings.UpdateRepository}/releases/latest"),token);
        if(response.StatusCode==HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        using var document=JsonDocument.Parse(await UpdateTransport.ReadJsonAsync(response,token));var root=document.RootElement;
        if(!IsStableRelease(root))return null;
        var version=root.GetProperty("tag_name").GetString()!.TrimStart('v');
        var assets=root.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("state").GetString()=="uploaded").ToArray();
        var manifestAsset=assets.Where(a=>a.GetProperty("name").GetString()=="update-manifest.json").ToArray();
        if(manifestAsset.Length!=1)throw new InvalidDataException("正式版缺少唯一的签名更新清单，请维护者补齐");
        var manifestUri=new Uri(manifestAsset[0].GetProperty("browser_download_url").GetString()!);
        ValidateAssetUri(manifestUri,settings.UpdateRepository);
        using var manifestResponse=await UpdateTransport.GetAsync(client,manifestUri,token);manifestResponse.EnsureSuccessStatusCode();
        var manifest=JsonSerializer.Deserialize<ReleaseManifest>(await UpdateTransport.ReadJsonAsync(manifestResponse,token),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("更新清单为空");
        UpdateViewModel.VerifyRelease(manifest,settings.UpdatePublicKeyPem);
        if(manifest.Version!=version)throw new InvalidDataException("正式版标签与签名清单版本不一致");
        ValidateAssetUri(new Uri(manifest.Url),settings.UpdateRepository);
        var executable=assets.Where(a=>a.GetProperty("browser_download_url").GetString()==manifest.Url&&a.GetProperty("name").GetString()!.EndsWith("-win-x64.exe",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(executable.Length!=1)throw new InvalidDataException("正式版缺少对应的 Windows x64 安装包");
        if(executable[0].TryGetProperty("digest",out var digest)&&digest.ValueKind==JsonValueKind.String&&digest.GetString() is {Length:>0} hash&&!hash.Equals("sha256:"+manifest.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("GitHub 资产摘要与签名清单不一致");
        return manifest;
    }
    private static void ValidateAssetUri(Uri uri,string repository)
    {
        if(uri.Scheme!="https"||uri.Host!="github.com"||!uri.AbsolutePath.StartsWith('/'+repository+"/releases/download/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("更新文件不属于配置的 GitHub 仓库");
    }
}
