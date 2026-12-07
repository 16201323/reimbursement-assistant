using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Reimbursement.Desktop.ViewModels;

public sealed record ReleaseManifest(string Version,string Url,string Sha256,string Signature,string Notes,string Architecture="x64");
public sealed partial class UpdateViewModel
{
    private ReleaseManifest? _release;
    private CancellationTokenSource? _downloadCancellation;
    public string? DownloadedPackage { get; private set; }
    public string? PackageHash => _release?.Sha256;
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(15)};
    public async Task CheckRealAsync(bool manual=true)
    {
        if(IsChecking||IsDownloading)return;
        IsReady=false;HasNewVersion=false;ShowBanner=false;_release=null;DownloadedPackage=null;
        try
        {
            var settings=SettingsStore.Load();
            if(string.IsNullOrWhiteSpace(settings.UpdateManifestUrl)){_status="未配置更新源，报销功能可正常使用";return;}
            if(!Uri.TryCreate(settings.UpdateManifestUrl,UriKind.Absolute,out var uri)||uri.Scheme!="https")throw new InvalidDataException("更新源必须为 HTTPS");
            if(string.IsNullOrWhiteSpace(settings.UpdatePublicKeyPem))throw new InvalidDataException("未配置更新签名公钥，无法信任发布源");
            IsChecking=true;_status="正在后台检查更新…";Refresh();
            using var response=await Http.GetAsync(uri);response.EnsureSuccessStatusCode();
            var release=JsonSerializer.Deserialize<ReleaseManifest>(await response.Content.ReadAsStringAsync(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("版本信息为空");
            VerifyRelease(release,settings.UpdatePublicKeyPem);
            if(!System.Version.TryParse(release.Version,out var latest))throw new InvalidDataException("版本号格式无效");
            if(latest<=System.Version.Parse(CurrentVersion)){_status="已是最新版本";HasNewVersion=false;return;}
            _release=release;HasNewVersion=true;IsReady=false;ShowBanner=manual||!_deferred;_status="发现新版本 "+release.Version;
        }
        catch(Exception ex){_status="未能检查更新："+ex.Message;HasNewVersion=false;Services.LocalFiles.Log("更新检查失败",ex);}
        finally{IsChecking=false;Refresh();}
    }
    public static void VerifyRelease(ReleaseManifest release,string publicKey)
    {
        if(!Uri.TryCreate(release.Url,UriKind.Absolute,out var url)||url.Scheme!="https"||release.Architecture!="x64"||!System.Text.RegularExpressions.Regex.IsMatch(release.Sha256,"^[a-fA-F0-9]{64}$"))throw new InvalidDataException("更新包地址、架构或摘要无效");
        using var rsa=RSA.Create();rsa.ImportFromPem(publicKey);
        var signed=Encoding.UTF8.GetBytes(release.Version+"\n"+release.Url+"\n"+release.Sha256.ToUpperInvariant());
        if(!rsa.VerifyData(signed,Convert.FromBase64String(release.Signature),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new InvalidDataException("发布签名验证失败");
    }
    private async Task DownloadRealAsync()
    {
        if(_release==null||IsDownloading||IsReady)return;
        _downloadCancellation=new();var token=_downloadCancellation.Token;IsDownloading=true;DownloadProgress=0;Refresh();
        var root=Path.Combine(SettingsStore.Root,"Updates");Directory.CreateDirectory(root);var temp=Path.Combine(root,Guid.NewGuid()+".part");
        try
        {
            VerifyRelease(_release,SettingsStore.Load().UpdatePublicKeyPem);
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(30)};
            using var response=await client.GetAsync(_release.Url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
            var total=response.Content.Headers.ContentLength;
            await using(var input=await response.Content.ReadAsStreamAsync(token))await using(var output=File.Create(temp))
            {
                byte[] buffer=new byte[131072];long received=0;int count;
                while(true)
                {
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    try{count=await input.ReadAsync(buffer,timeout.Token);}catch(OperationCanceledException)when(!token.IsCancellationRequested){throw new TimeoutException("下载连接长时间无响应，可重试");}
                    if(count==0)break;
                    await output.WriteAsync(buffer.AsMemory(0,count),token);received+=count;DownloadProgress=total>0?received*100d/total.Value:0;_status=total>0?$"下载更新 {DownloadProgress:F0}%":"正在下载更新（总大小未知）";Refresh();
                }
            }
            await using(var file=File.OpenRead(temp))if(!Convert.ToHexString(await SHA256.HashDataAsync(file,token)).Equals(_release.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("更新包完整性校验失败");
            var target=Path.Combine(root,"update-"+_release.Version+".exe");File.Move(temp,target,true);DownloadedPackage=target;IsReady=true;_status="更新下载并校验完成，等待用户安装";
        }
        catch(OperationCanceledException){_status="已取消下载，当前版本可继续使用";}
        catch(Exception ex){IsReady=false;_status="更新下载失败："+ex.Message;Services.LocalFiles.Log("下载更新失败",ex);}
        finally{IsDownloading=false;if(File.Exists(temp))File.Delete(temp);Refresh();}
    }
}
