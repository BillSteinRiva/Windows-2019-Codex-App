using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json=System.Collections.Generic.Dictionary<string,object>;

// A new tag, a draft, or a published release without the owner's separate
// approval of the exact EXE and MSI digests is never an update candidate.
internal sealed class DesktopRelease {
    const long RepoId=1505835700,OwnerId=310345051;
    const string Asset="Windows-2019-Codex-App.exe";
    const string Approval="Approved-SHA256.txt";
    const string Project="Windows-2019-Codex-App";
    static readonly string RepositoryNumber=RepoId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal static readonly string ApiPath="repositories/"+RepositoryNumber;
    internal static readonly Version Current=typeof(DesktopRelease).Assembly.GetName().Version;
    static string Display(Version v)=>v.ToString(v.Build==0?2:3);
    internal static string CurrentText=>Display(Current);
    internal Version Version {get; private set;}
    int size;
    long releaseId,assetId;
    string hash;
    bool installer,privateAccess;
    internal string Notes {get; private set;}
    internal string Label=>"v"+Display(Version);
    const int MaxBytes=16*1024*1024;

    static long Id(Json row){
        object value=row.Get("id");
        return value is int i?i:value is long l?l:0;
    }
    internal static string ValidateRepository(string json,bool privateAccess){
        var repo=new JavaScriptSerializer().Deserialize<Json>(json);
        var owner=repo.Child("owner");
        string login=owner.Str("login");
        if(Id(repo)!=RepoId||Id(owner)!=OwnerId||!Regex.IsMatch(login,@"\A[a-zA-Z0-9-]{1,39}\z")||
           repo.Str("full_name")!=login+"/"+Project||
           !privateAccess.Equals(repo.Get("private"))||!false.Equals(repo.Get("fork")))
            throw new InvalidDataException("The update repository could not be verified.");
        return "https://github.com/"+login+"/"+Project+"/releases";
    }
    static Json Uploaded(Json row,string releases,string tag,string name){
        var entry=row.Rows("assets").SingleOrDefault(a=>a.Str("name")==name);
        if(entry==null||entry.Str("state")!="uploaded"||Id(entry)<=0||Id(entry.Child("uploader"))!=OwnerId||
           entry.Str("browser_download_url")!=releases+"/download/"+tag+"/"+name||
           !Regex.IsMatch(entry.Str("digest"),@"\Asha256:[0-9a-f]{64}\z")||
           !(entry.Get("size") is int bytes)||bytes<=0||bytes>MaxBytes)return null;
        return entry;
    }
    static string Hash(byte[] bytes){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    internal static DesktopRelease Select(string json,Version installed,bool useInstaller,string releases){
        var parser=new JavaScriptSerializer {MaxJsonLength=4194304,RecursionLimit=64};
        var rows=parser.Deserialize<Json[]>(json);
        if(rows==null)throw new InvalidDataException("Invalid release list.");
        DesktopRelease best=null;
        foreach(var row in rows){
            if(Id(row)<=0||Id(row.Child("author"))!=OwnerId||!true.Equals(row.Get("immutable"))||
               !false.Equals(row.Get("draft"))||!false.Equals(row.Get("prerelease"))||
               string.IsNullOrWhiteSpace(row.Str("published_at")))continue;
            var tag=row.Str("tag_name");
            if(!Regex.IsMatch(tag,@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z"))continue;
            if(!Version.TryParse(tag.Substring(1)+".0",out var v)||v<=installed||(best!=null&&v<=best.Version))continue;
            if(tag!="v"+v.ToString(3))continue;
            var exe=Uploaded(row,releases,tag,Asset);
            var setup=Uploaded(row,releases,tag,DesktopInstall.Asset);
            var approval=Uploaded(row,releases,tag,Approval);
            if(exe==null||setup==null||approval==null)continue;
            // Canonical approval bytes: UTF-8 without BOM, LF only, final LF.
            var expected=Encoding.UTF8.GetBytes("# "+Project+" "+tag+" (GitHub "+RepositoryNumber+")\n"+
                exe.Str("digest").Substring(7).ToUpperInvariant()+"  "+Asset+"\n"+
                setup.Str("digest").Substring(7).ToUpperInvariant()+"  "+DesktopInstall.Asset+"\n");
            if((int)approval["size"]!=expected.Length||approval.Str("digest")!="sha256:"+Hash(expected).ToLowerInvariant())continue;
            var package=useInstaller?setup:exe;
            best=new DesktopRelease{Version=v,releaseId=Id(row),assetId=Id(package),installer=useInstaller,
                Notes=releases+"/tag/"+tag,size=(int)package["size"],hash=package.Str("digest").Substring(7)};
        }
        return best;
    }
    internal static async Task<(string releases,bool usePrivate)> Repository(CancellationToken cancel){
        var repo=await PublicGitHub.Repository(cancel).ConfigureAwait(false);
        bool usePrivate=repo==null;
        if(usePrivate)repo=await PrivateGitHub.Repository(cancel).ConfigureAwait(false);
        return (ValidateRepository(Encoding.UTF8.GetString(repo),usePrivate),usePrivate);
    }
    internal static async Task<DesktopRelease> Check(CancellationToken cancel){
        var (releases,usePrivate)=await Repository(cancel).ConfigureAwait(false);
        var data=await (usePrivate?PrivateGitHub.Releases(cancel):PublicGitHub.Releases(cancel)).ConfigureAwait(false);
        var release=Select(Encoding.UTF8.GetString(data),Current,DesktopInstall.Installed,releases);
        if(release!=null)release.privateAccess=usePrivate;
        return release;
    }
    internal async Task<byte[]> Download(CancellationToken cancel){
        var latest=await Check(cancel).ConfigureAwait(false);
        if(latest==null||latest.releaseId!=releaseId||latest.assetId!=assetId||latest.hash!=hash||
           latest.Version!=Version||latest.privateAccess!=privateAccess||latest.size!=size)
            throw new InvalidDataException("The approved release changed. Check again before updating.");
        var bytes=await (privateAccess?PrivateGitHub.Asset(assetId,size,cancel):PublicGitHub.Asset(assetId,size,cancel)).ConfigureAwait(false);
        Verify(bytes);
        return bytes;
    }
    internal void Verify(byte[] bytes){
        if(bytes.Length!=size)throw new InvalidDataException("The update is incomplete.");
        if(!string.Equals(Hash(bytes),hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("The update failed its SHA-256 check.");
    }
    // The old process remains open until the new window has rendered.
    const string SignalVariable="WINDOWS2019_CODEX_APP_UPDATE_READY";
    const string SignalPrefix=@"Local\Windows2019CodexApp-update-";
    internal static Func<bool> StartupSignal(){
        string token=Environment.GetEnvironmentVariable(SignalVariable);
        Environment.SetEnvironmentVariable(SignalVariable,null);
        if(!Guid.TryParseExact(token,"N",out var id))return null;
        return ()=>{
            try{using(var signal=EventWaitHandle.OpenExisting(SignalPrefix+id.ToString("N")))return signal.Set();}
            catch(WaitHandleCannotBeOpenedException){return false;}
            catch(UnauthorizedAccessException){return false;}
        };
    }
    static void Launch(string exe){
        string token=Guid.NewGuid().ToString("N");
        using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,SignalPrefix+token)){
            var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)};
            start.EnvironmentVariables[SignalVariable]=token;
            using(var child=Process.Start(start)){
                if(child==null)throw new IOException("Windows couldn’t start the new app.");
                var wait=Stopwatch.StartNew();
                while(!signal.WaitOne(150)){
                    if(child.HasExited)throw new IOException("The new app closed before opening its window.");
                    if(wait.Elapsed.TotalSeconds>=30)throw new IOException("The new app didn’t confirm startup within 30 seconds.");
                }
            }
        }
    }
    internal void Install(byte[] bytes){
        if(installer!=DesktopInstall.Installed)throw new InvalidDataException("Wrong package type.");
        if(installer){Verify(bytes);DesktopInstall.Start(bytes,Version,hash);return;}
        string exe=typeof(DesktopRelease).Assembly.Location;
        Replace(exe,bytes,Launch);
    }
    internal void Replace(string exe,byte[] bytes,Action<string> launch){
        if(installer||DesktopInstall.Installed)throw new InvalidOperationException("Use Windows Installer for installed copies.");
        Verify(bytes);
        string unique=Guid.NewGuid().ToString("N");
        string stage=exe+"."+unique+".new";
        string backup=exe+"."+CurrentText+"."+unique.Substring(0,8)+".bak";
        bool created=false;
        try{
            using(var stream=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;stream.Write(bytes,0,bytes.Length);stream.Flush(true);
            }
            var name=AssemblyName.GetAssemblyName(stage);
            if(name.Name!=Path.GetFileNameWithoutExtension(Asset)||name.Version!=Version||Version<=Current)
                throw new InvalidDataException("The downloaded EXE does not match the advertised version.");
            // Avoid overwriting an update already installed by another copy.
            using(var gate=new Mutex(false,@"Local\Windows2019CodexApp-Install")){
                bool owns;
                try{owns=gate.WaitOne(0);}catch(AbandonedMutexException){owns=true;}
                if(!owns)throw new IOException("Another update is in progress.");
                try{
                    if(AssemblyName.GetAssemblyName(exe).Version!=Current)
                        throw new IOException("The installed file changed. Close the app and reopen it.");
                    Verify(File.ReadAllBytes(stage));
                    File.Replace(stage,exe,backup);
                    created=false;
                    try{
                        Verify(File.ReadAllBytes(exe));
                        launch(exe);
                    }catch(Exception failure){
                        // Windows still maps the original EXE. Restoring from a fresh
                        // copy lets ReplaceFile open its source for writing.
                        try{
                            File.Copy(backup,stage);
                            created=true;
                            File.Replace(stage,exe,null);
                            created=false;
                        }
                        catch(Exception restore){throw new IOException("Restore the previous app from "+backup+". "+restore.Message,failure);}
                        throw new IOException("The previous version was restored. "+failure.Message,failure);
                    }
                }finally{gate.ReleaseMutex();}
            }
        }finally{
            if(created){try{File.Delete(stage);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
}
