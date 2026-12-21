using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// No login or user-supplied endpoints. Only a missing repository can trigger
// an authenticated retry, and only for the same pinned repository.
internal static class PublicGitHub {
    static readonly string Api="https://api.github.com/"+DesktopRelease.ApiPath;
    internal static Task<byte[]> Repository(CancellationToken ct)=>Read(Api,512*1024,false,ct);
    internal static Task<byte[]> Releases(CancellationToken ct)=>Read(Api+"/releases?per_page=50",4194304,false,ct);
    internal static Task<byte[]> Asset(long id,int bytes,CancellationToken ct){
        if(id<=0||bytes<=0||bytes>16*1024*1024)throw new InvalidDataException("Invalid release asset.");
        return Read(Api+"/releases/assets/"+id.ToString(System.Globalization.CultureInfo.InvariantCulture),bytes,true,ct);
    }

    static bool AllowedRedirect(Uri uri)=>uri!=null&&uri.IsAbsoluteUri&&uri.Scheme==Uri.UriSchemeHttps&&
        uri.IsDefaultPort&&uri.UserInfo.Length==0&&uri.IdnHost=="release-assets.githubusercontent.com";

    static async Task<byte[]> Read(string url,int limit,bool asset,CancellationToken cancel){
        var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false};
        using(var http=new HttpClient(handler))
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            timeout.CancelAfter(TimeSpan.FromSeconds(asset?60:12));
            http.MaxResponseContentBufferSize=limit;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Windows-2019-Codex-App");
            http.DefaultRequestHeaders.Accept.ParseAdd(asset?"application/octet-stream":"application/vnd.github+json");
            using(var reply=await http.GetAsync(url,timeout.Token).ConfigureAwait(false)){
                if(url==Api&&reply.StatusCode==HttpStatusCode.NotFound)return null;
                if(reply.StatusCode==HttpStatusCode.OK)return await reply.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if(asset&&reply.StatusCode==HttpStatusCode.Found&&AllowedRedirect(reply.Headers.Location)){
                    using(var download=await http.GetAsync(reply.Headers.Location,timeout.Token).ConfigureAwait(false)){
                        if(download.StatusCode==HttpStatusCode.OK)return await download.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
                if(reply.StatusCode==HttpStatusCode.Forbidden||(int)reply.StatusCode==429)
                    throw new IOException("GitHub limited the update check. Try again later.");
                throw new IOException("Couldn’t retrieve the approved release from GitHub.");
            }
        }
    }
}
