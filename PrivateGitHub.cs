using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

// Only gh handles GitHub authentication. No shell, token extraction, user-provided
// host, arbitrary download URL, or credential fallback from the app environment.
internal static class PrivateGitHub {
    static string Api=>DesktopRelease.ApiPath;
    internal static Task<byte[]> Repository(CancellationToken ct)=>Read(Api,512*1024,false,ct);
    internal static Task<byte[]> Releases(CancellationToken ct)=>Read(Api+"/releases?per_page=50",4194304,false,ct);
    internal static Task<byte[]> Asset(long id,int bytes,CancellationToken ct){
        if(id<=0)throw new InvalidDataException("Invalid release asset ID.");
        return Read(Api+"/releases/assets/"+id.ToString(System.Globalization.CultureInfo.InvariantCulture),bytes,true,ct);
    }
    static ProcessStartInfo StartInfo(string route,bool asset){
        string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"GitHub CLI","gh.exe");
        if(!File.Exists(exe))throw new IOException("Updates need GitHub CLI in Program Files. Ask IT to install it.");
        var start=new ProcessStartInfo(exe){
            WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardInput=true,RedirectStandardError=true,
            Arguments="api --hostname github.com -H \"Accept: "+
                (asset?"application/octet-stream":"application/vnd.github+json")+"\" "+route
        };
        foreach(var key in new[]{"GH_TOKEN","GITHUB_TOKEN","GH_ENTERPRISE_TOKEN","GITHUB_ENTERPRISE_TOKEN",
                                  "GH_HOST","GH_REPO","GH_DEBUG","GH_FORCE_TTY","DEBUG"})
            start.EnvironmentVariables.Remove(key);
        start.EnvironmentVariables["GH_PROMPT_DISABLED"]="1";
        start.EnvironmentVariables["GH_NO_UPDATE_NOTIFIER"]="1";
        start.EnvironmentVariables["GH_NO_EXTENSION_UPDATE_NOTIFIER"]="1";
        start.EnvironmentVariables["GH_TELEMETRY"]="0";
        start.EnvironmentVariables["DO_NOT_TRACK"]="1";
        return start;
    }
    static void Stop(Process proc){
        try{if(!proc.HasExited)proc.Kill();}
        catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){}
    }
    static async Task<byte[]> Read(string route,int limit,bool binary,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
        using(var proc=Process.Start(StartInfo(route,binary)))
        using(var output=new MemoryStream()){
            if(proc==null)throw new IOException("Couldn’t start GitHub CLI.");
            timeout.CancelAfter(TimeSpan.FromSeconds(binary?60:12));
            using(timeout.Token.Register(()=>Stop(proc))){
                try{
                    proc.StandardInput.Close();
                    var errors=proc.StandardError.BaseStream.CopyToAsync(Stream.Null);
                    var stream=proc.StandardOutput.BaseStream;
                    var buffer=new byte[32768];
                    int n;
                    while((n=await stream.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))!=0){
                        if(output.Length+n>limit)throw new InvalidDataException("GitHub returned more data than expected.");
                        output.Write(buffer,0,n);
                    }
                    await errors.ConfigureAwait(false);
                    proc.WaitForExit();
                    timeout.Token.ThrowIfCancellationRequested();
                    if(proc.ExitCode!=0)throw new IOException("Private update check failed. Check your connection, gh auth status and repository access.");
                    return output.ToArray();
                }finally{Stop(proc);}
            }
        }
    }
}
