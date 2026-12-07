using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class GitHubUpdateChecks
{
    private const string Repository="16201323/reimbursement-assistant";
    private const string Version="9.91.1234";
    private const string AssetUrl="https://github.com/"+Repository+"/releases/download/v"+Version+"/ReimbursementAssistant-"+Version+"-win-x64.exe";
    private const string ManifestUrl="https://github.com/"+Repository+"/releases/download/v"+Version+"/update-manifest.json";
    private static readonly byte[] Payload=Encoding.UTF8.GetBytes("signed update download fixture, not an executable");
    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> respond):HttpMessageHandler
    {protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>Task.FromResult(respond(request));}
    private static HttpResponseMessage Json(object data)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(data),Encoding.UTF8,"application/json")};
    private static object Metadata(ReleaseManifest manifest,bool preview=false,bool draft=false,bool missing=false,string? tag=null)=>new
    {
        tag_name=tag??"v"+Version,prerelease=preview,draft,
        assets=(missing?new[]{new{name="ReimbursementAssistant-"+Version+"-win-x64.exe",state="uploaded",browser_download_url=AssetUrl,digest="sha256:"+manifest.Sha256}}:
        new[]{new{name="update-manifest.json",state="uploaded",browser_download_url=ManifestUrl,digest=""},new{name="ReimbursementAssistant-"+Version+"-win-x64.exe",state="uploaded",browser_download_url=AssetUrl,digest="sha256:"+manifest.Sha256}})
    };
    internal static async Task<string> RunAsync()
    {
        using var key=RSA.Create(2048);var settings=new AppSettings{UpdateRepository=Repository,UpdatePublicKeyPem=key.ExportSubjectPublicKeyInfoPem()};
        ReleaseManifest Sign(ReleaseManifest value)=>value with{Signature=Convert.ToBase64String(key.SignData(UpdateViewModel.SigningBytes(value),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))};
        var manifest=Sign(new(Version,AssetUrl,Convert.ToHexString(SHA256.HashData(Payload)),"","正式版下载测试"));
        var output=new StringBuilder();int count=0;
        async Task Case(string name,object metadata,ReleaseManifest document,bool shouldOffer,bool tampered=false,bool cancelled=false)
        {
            var directory=Path.Combine(SettingsStore.Root,"Checks","Update-"+Guid.NewGuid());
            using var http=new HttpClient(new Handler(request=>
            {
                if(request.RequestUri!.Host=="api.github.com")return Json(metadata);
                if(request.RequestUri.AbsolutePath.EndsWith("update-manifest.json"))return new(HttpStatusCode.Redirect){Headers={Location=new Uri("https://release-assets.githubusercontent.com/manifest.json")}};
                if(request.RequestUri.AbsolutePath=="/manifest.json")return Json(document);
                return new(HttpStatusCode.OK){Content=cancelled?new StreamContent(new SlowStream()):new ByteArrayContent(tampered?[0,1,2]:Payload)};
            }));
            var vm=new UpdateViewModel(http,()=>settings,directory);await vm.CheckRealAsync();
            if(vm.HasNewVersion!=shouldOffer)throw new InvalidOperationException(name+": 正式版候选错误，"+vm.StatusText);
            if(shouldOffer)
            {
                var download=vm.DownloadForChecksAsync();
                if(cancelled){await Task.Delay(30);vm.CancelDownload();}
                await download;
                if(vm.IsReady!=(shouldOffer&&!tampered&&!cancelled))throw new InvalidOperationException(name+": 下载校验错误");
                if(Directory.Exists(directory)&&Directory.GetFiles(directory,"*.part").Length!=0)throw new InvalidOperationException("取消或失败未清理半成品");
            }
            if(Directory.Exists(directory))Directory.Delete(directory,true);
            count++;output.AppendLine("PASS "+name);
        }
        await Case("GitHub正式版发现、HTTPS重定向、下载及摘要核验",Metadata(manifest),manifest,true);
        await Case("GitHub预发布版不进入更新候选",Metadata(manifest,preview:true),manifest,false);
        await Case("GitHub草稿不进入更新候选",Metadata(manifest,draft:true),manifest,false);
        var previewManifest=Sign(manifest with{Channel="preview"});
        await Case("清单标记测试版，即使GitHub标正式也拒绝",Metadata(previewManifest),previewManifest,false);
        await Case("正式版缺少签名清单不能更新",Metadata(manifest,missing:true),manifest,false);
        await Case("标签与签名版本不一致拒绝",Metadata(manifest,tag:"v9.91.1235"),manifest,false);
        await Case("签名被篡改拒绝",Metadata(manifest),manifest with{Signature=Convert.ToBase64String(new byte[256])},false);
        await Case("下载内容摘要不符禁止安装",Metadata(manifest),manifest,true,tampered:true);
        await Case("取消下载保留当前版本并清理半成品",Metadata(manifest),manifest,true,cancelled:true);
        using(var noReleaseHttp=new HttpClient(new Handler(_=>new(HttpStatusCode.NotFound))))
        {
            var vm=new UpdateViewModel(noReleaseHttp,()=>settings);await vm.CheckRealAsync();
            if(vm.HasNewVersion||!vm.StatusText.Contains("尚无正式版"))throw new InvalidOperationException("无正式版时错误提示");
            output.AppendLine("PASS 仓库尚无正式版时不误报更新");count++;
        }
        using(var badRedirect=new HttpClient(new Handler(_=>new(HttpStatusCode.Redirect){Headers={Location=new Uri("http://github.com/unsafe")}})))
        {
            bool denied=false;try{using var response=await UpdateTransport.GetAsync(badRedirect,new Uri(ManifestUrl),default);}catch(InvalidDataException){denied=true;}
            if(!denied)throw new InvalidOperationException("HTTPS降级未拒绝");output.AppendLine("PASS 下载重定向不允许降级HTTP");count++;
        }
        output.AppendLine($"RESULT GitHub updates: {count} checks passed (local HTTP fixtures)");return output.ToString();
    }
    private sealed class SlowStream:Stream
    {
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>1;
        public override long Position{get=>0;set=>throw new NotSupportedException();}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){await Task.Delay(Timeout.Infinite,token);return 0;}
        public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();public override void Flush(){}public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long l)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();
    }
}
