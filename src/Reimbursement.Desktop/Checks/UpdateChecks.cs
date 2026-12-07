using System.Security.Cryptography;
using System.Text;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class UpdateChecks
{
    public static string Run()
    {
        using var rsa=RSA.Create(2048);var hash=new string('A',64);var version="0.3.0";var url="https://example.invalid/release.exe";
        var release=new ReleaseManifest(version,url,hash,"","测试");
        release=release with{Signature=Convert.ToBase64String(rsa.SignData(UpdateViewModel.SigningBytes(release),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))};UpdateViewModel.VerifyRelease(release,rsa.ExportSubjectPublicKeyInfoPem());
        bool rejected=false;try{UpdateViewModel.VerifyRelease(release with{Sha256=new string('B',64)},rsa.ExportSubjectPublicKeyInfoPem());}catch(System.IO.InvalidDataException){rejected=true;}
        if(!rejected)throw new InvalidOperationException("更新摘要被篡改但未拒绝");
        rejected=false;try{UpdateViewModel.VerifyRelease(release with{Url="http://example.invalid/release.exe"},rsa.ExportSubjectPublicKeyInfoPem());}catch(System.IO.InvalidDataException){rejected=true;}
        if(!rejected)throw new InvalidOperationException("非 HTTPS 更新地址未拒绝");
        rejected=false;try{UpdateViewModel.VerifyRelease(release with{Version="0.3.0-beta.1"},rsa.ExportSubjectPublicKeyInfoPem());}catch(System.IO.InvalidDataException){rejected=true;}
        if(!rejected)throw new InvalidOperationException("测试版清单不能作为在线更新");
        return "PASS 更新合法签名、摘要篡改及非HTTPS拒绝（无网络请求）\n";
    }
}
