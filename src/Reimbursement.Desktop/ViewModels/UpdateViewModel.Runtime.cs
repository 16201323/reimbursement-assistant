using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.ViewModels;

public sealed record ReleaseManifest(string Version,string Url,string Sha256,string Signature,string Notes,string Architecture="x64",string Channel="stable",int SchemaVersion=2);
public sealed partial class UpdateViewModel
{
    private ReleaseManifest? _release;
    private CancellationTokenSource? _downloadCancellation;
    public string? DownloadedPackage { get; private set; }
    public string? PackageHash => _release?.Sha256;
    private static readonly HttpClient Http=UpdateTransport.CreateClient();
    private HttpClient _transport=Http;
    private Func<AppSettings> _settings=()=>SettingsStore.Load();
    private string? _downloadDirectory;
    internal UpdateViewModel(HttpClient http,Func<AppSettings> settings,string? directory=null):this(false){_transport=http;_settings=settings;_downloadDirectory=directory;}
    public async Task CheckRealAsync(bool manual=true)
    {
        if(IsChecking||IsDownloading)return;
        IsReady=false;HasNewVersion=false;ShowBanner=false;_release=null;DownloadedPackage=null;
        try
        {
            var settings=_settings();
            if(string.IsNullOrWhiteSpace(settings.UpdateRepository)){_status="未配置更新源，报销功能可正常使用";return;}
            IsChecking=true;_status="正在检查 GitHub 正式版…";Refresh();
            var release=await GitHubReleaseService.LatestAsync(_transport,settings);
            if(release==null){_status="尚无正式版更新（测试版不参与在线更新）";return;}
            if(!System.Version.TryParse(release.Version,out var latest))throw new InvalidDataException("版本号格式无效");
            if(latest<System.Version.Parse(CurrentVersion)||latest==System.Version.Parse(CurrentVersion)&&CurrentChannel=="stable"){_status="当前无需更新（只提供正式版）";HasNewVersion=false;return;}
            _release=release;HasNewVersion=true;IsReady=false;ShowBanner=manual||!_deferred;_status="发现正式版 "+release.Version;
        }
        catch(HttpRequestException ex)when(ex.StatusCode==System.Net.HttpStatusCode.Forbidden||ex.StatusCode==System.Net.HttpStatusCode.TooManyRequests){_status="GitHub 更新检查频率受限，请稍后重试；报销功能不受影响";HasNewVersion=false;Services.LocalFiles.Log("GitHub更新检查限流",ex);}
        catch(Exception ex){_status="未能检查更新："+UserMessage.From(ex);HasNewVersion=false;Services.LocalFiles.Log("更新检查失败",ex);}
        finally{IsChecking=false;Refresh();}
    }
    public static void VerifyRelease(ReleaseManifest release,string publicKey)
    {
        if(release.SchemaVersion!=2||release.Channel!="stable"||!GitHubReleaseService.IsStableVersion(release.Version))throw new InvalidDataException("在线更新只接受正式版签名清单");
        if(!Uri.TryCreate(release.Url,UriKind.Absolute,out var url)||url.Scheme!="https"||release.Architecture!="x64"||!System.Text.RegularExpressions.Regex.IsMatch(release.Sha256,"^[a-fA-F0-9]{64}$"))throw new InvalidDataException("更新包地址、架构或摘要无效");
        using var rsa=RSA.Create();rsa.ImportFromPem(publicKey);
        var signed=SigningBytes(release);
        if(!rsa.VerifyData(signed,Convert.FromBase64String(release.Signature),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new InvalidDataException("发布签名验证失败");
    }
    public static byte[] SigningBytes(ReleaseManifest release)=>Encoding.UTF8.GetBytes(string.Join("\n",release.Version,release.Url,release.Sha256.ToUpperInvariant(),release.Architecture,release.Channel,release.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    internal Task DownloadForChecksAsync()=>DownloadRealAsync();
    private async Task DownloadRealAsync()
    {
        if(_release==null||IsDownloading||IsReady)return;
        _downloadCancellation=new();var token=_downloadCancellation.Token;IsDownloading=true;DownloadProgress=0;Refresh();
        // 下载目标改为当前执行 exe 所在目录：用户要求新 exe 与当前程序同目录，便于直接看到更新包并完成就地替换。
        // 经内部构造注入的 _downloadDirectory（检查/测试隔离目录）仍优先，避免测试污染程序目录；
        // Environment.ProcessPath 为空时回退到 AppContext.BaseDirectory，保证始终有可用目录。
        var root=_downloadDirectory??Path.GetDirectoryName(Environment.ProcessPath)??AppContext.BaseDirectory;
        Directory.CreateDirectory(root);var temp=Path.Combine(root,Guid.NewGuid()+".part");
        try
        {
            VerifyRelease(_release,_settings().UpdatePublicKeyPem);
            using var response=await UpdateTransport.GetAsync(_transport,new Uri(_release.Url),token);response.EnsureSuccessStatusCode();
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
            // 保留 release 资产的原始文件名（自带版本号，如 ReimbursementAssistant-1.2.3-win-x64.exe），
            // 不重命名为 update-{版本}.exe：资产名与当前运行的 exe 名称不同，版本号也已在文件名中，不会冲突。
            // 仅当清单 URL 异常取不到文件名时，才回退到 update-{版本}.exe，保证总能落盘。
            var assetName=Path.GetFileName(new Uri(_release.Url).AbsolutePath);
            if(string.IsNullOrEmpty(assetName))assetName="update-"+_release.Version+".exe";
            var target=Path.Combine(root,assetName);File.Move(temp,target,true);DownloadedPackage=target;IsReady=true;_status="更新下载并校验完成，等待用户安装";
        }
        catch(OperationCanceledException){_status="已取消下载，当前版本可继续使用";}
        catch(Exception ex){IsReady=false;_status="更新下载失败："+UserMessage.From(ex);Services.LocalFiles.Log("下载更新失败",ex);}
        finally{IsDownloading=false;if(File.Exists(temp))File.Delete(temp);Refresh();}
    }
}
