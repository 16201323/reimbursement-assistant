using System.Net;
using System.Net.Http;

namespace Reimbursement.Desktop.Services;

internal static class UpdateTransport
{
    internal static HttpClient CreateClient()=>new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(20)};
    internal static bool IsTrusted(Uri uri)=>uri.Scheme=="https" && (uri.Host is "github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com");
    internal static async Task<HttpResponseMessage> GetAsync(HttpClient client,Uri uri,CancellationToken token)
    {
        for(int hop=0;hop<6;hop++)
        {
            if(!IsTrusted(uri))throw new InvalidDataException("更新地址必须为 GitHub 官方 HTTPS 地址");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("ReimbursementAssistant/1.0");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if(response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location=response.Headers.Location;response.Dispose();
                if(location==null)throw new InvalidDataException("更新下载重定向缺少地址");
                uri=location.IsAbsoluteUri?location:new Uri(uri,location);continue;
            }
            return response;
        }
        throw new InvalidDataException("更新下载重定向次数过多");
    }
    internal static async Task<string> ReadJsonAsync(HttpResponseMessage response,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }
}
