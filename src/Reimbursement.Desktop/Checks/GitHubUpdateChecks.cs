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
    internal static async Task<string> RunAsync()
    {
        using var key=RSA.Create(2048);var settings=new AppSettings{UpdateRepository=Repository,UpdatePublicKeyPem=key.ExportSubjectPublicKeyInfoPem()};
        ReleaseManifest Sign(ReleaseManifest value)=>value with{Signature=Convert.ToBase64String(key.SignData(UpdateViewModel.SigningBytes(value),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))};
        var manifest=Sign(new(Version,AssetUrl,Convert.ToHexString(SHA256.HashData(Payload)),"","正式版下载测试"));
        var output=new StringBuilder();int count=0;
        async Task Case(string name,bool preview,bool draft,bool missing,ReleaseManifest document,bool shouldOffer,bool tampered=false,bool cancelled=false)
        {
            var directory=Path.Combine(SettingsStore.Root,"Checks","Update-"+Guid.NewGuid());
            using var http=new HttpClient(new Handler(request=>
            {
                // 新检查逻辑直接请求 github.com/.../releases/latest/download/update-manifest.json，
                // 不再调用 api.github.com。模拟 GitHub 行为：prerelease/draft 不成为 latest、
                // latest 缺少清单资产时，该端点返回 404。
                if(request.RequestUri!.AbsolutePath.EndsWith("update-manifest.json"))
                {
                    if(preview||draft||missing)return new(HttpStatusCode.NotFound);
                    return new(HttpStatusCode.Redirect){Headers={Location=new Uri("https://release-assets.githubusercontent.com/manifest.json")}};
                }
                if(request.RequestUri!.AbsolutePath=="/manifest.json")return Json(document);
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
        await Case("GitHub正式版发现、HTTPS重定向、下载及摘要核验",false,false,false,manifest,true);
        await Case("GitHub预发布版不进入更新候选",true,false,false,manifest,false);
        await Case("GitHub草稿不进入更新候选",false,true,false,manifest,false);
        var previewManifest=Sign(manifest with{Channel="preview"});
        await Case("清单标记测试版即拒绝（不依赖 GitHub 元数据）",false,false,false,previewManifest,false);
        await Case("正式版缺少签名清单不能更新",false,false,true,manifest,false);
        // 构造签名有效、但下载地址版本与清单版本不一致的清单，验证自洽性校验。
        var mismatchUrl="https://github.com/"+Repository+"/releases/download/v9.91.1235/ReimbursementAssistant-"+Version+"-win-x64.exe";
        var mismatchManifest=Sign(manifest with{Url=mismatchUrl});
        await Case("下载地址与清单版本不一致拒绝",false,false,false,mismatchManifest,false);
        await Case("签名被篡改拒绝",false,false,false,manifest with{Signature=Convert.ToBase64String(new byte[256])},false);
        await Case("下载内容摘要不符禁止安装",false,false,false,manifest,true,tampered:true);
        await Case("取消下载保留当前版本并清理半成品",false,false,false,manifest,true,cancelled:true);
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
