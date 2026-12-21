using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using System.Windows.Threading;
using Json = System.Collections.Generic.Dictionary<string,object>;

static class Field {
    internal static IEnumerable<Json> Rows(this Json obj,string key) => (obj.Get(key) as IEnumerable ?? new object[0]).OfType<Json>();
    internal static object Get(this Json obj, string key) =>
        obj != null && obj.TryGetValue(key, out object value) ? value : null;
    internal static Json Child(this Json obj, string key) => obj.Get(key) as Json;
    internal static string Str(this Json obj, string key) => obj.Get(key) as string ?? "";
}

sealed class Bridge : IDisposable {
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly Action<Json> receive;
    readonly Action<string> failed;
    readonly Process proc = new Process();
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 67108864, RecursionLimit = 160 };
    volatile bool closed;
    IntPtr job;
    StreamWriter writer;
    // Scoped to this process. Never edit the user's profile or managed policies.
    internal const string ServerArgs = "app-server --listen stdio://"+
        " -c analytics.enabled=false -c feedback.enabled=false -c features.statsig_gates=false"+
        " -c otel.exporter=none -c otel.metrics_exporter=none -c otel.trace_exporter=none"+
        " -c otel.log_user_prompt=false -c otel.log_agent_responses=false -c otel.log_guardian_assessments=false"+
        " -c otel.log_sse_deltas=false -c otel.tool_result.max_bytes=0"+
        " -c check_for_update_on_startup=false -c history.persistence=none"+
        " -c memories.generate_memories=false -c memories.use_memories=false";

    internal Bridge(Action<Json> receive, Action<string> failed) {
        this.receive = receive;
        this.failed = failed;
    }

    internal static bool LocalPath(string path){
        if(string.IsNullOrWhiteSpace(path)||!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[A-Za-z]:[\\/]")||
            path.IndexOf(':',2)>=0||path.IndexOfAny(Path.GetInvalidPathChars())>=0)return false;
        try{
            var drive=new DriveInfo(path.Substring(0,1)).DriveType;
            return drive==DriveType.Fixed||drive==DriveType.Removable;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    internal static bool ValidCli(string path){
        if(!LocalPath(path))return false;
        var name=Path.GetFileName(path);
        return (string.Equals(name,"codex.exe",StringComparison.OrdinalIgnoreCase)||
            string.Equals(name,"codex.cmd",StringComparison.OrdinalIgnoreCase))&&File.Exists(path);
    }
    internal static string FindCli() {
        var dirs = new List<string>((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
        // A freshly installed CLI may have updated PATH after this app started.
        foreach(var scope in new[]{EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine}){
            dirs.AddRange((Environment.GetEnvironmentVariable("Path",scope)??"").Split(';'));
        }
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        foreach(string item in dirs) {
            var dir = Environment.ExpandEnvironmentVariables(item.Trim().Trim('"'));
            if (!LocalPath(dir)) continue;
            foreach (string file in new[]{"codex.exe","codex.cmd"}) {
                try { var hit = Path.Combine(dir,file); if (File.Exists(hit)) return hit; }
                catch (ArgumentException) { }
            }
        }
        return null;
    }

    internal void Start(string cli, string folder) {
        if(!ValidCli(cli))throw new IOException("Use Settings → Locate CLI to select a trusted local codex.exe or codex.cmd.");
        bool cmd = string.Equals(Path.GetExtension(cli), ".cmd", StringComparison.OrdinalIgnoreCase);
        var si = proc.StartInfo;
        si.UseShellExecute = false;
        si.CreateNoWindow = si.RedirectStandardInput = si.RedirectStandardOutput = si.RedirectStandardError = true;
        si.WorkingDirectory = folder;
        si.StandardOutputEncoding = si.StandardErrorEncoding = new UTF8Encoding(false);
        si.FileName = cmd ? Path.Combine(Environment.SystemDirectory,"cmd.exe") : cli;
        si.Arguments = ServerArgs;
        if (cmd) {
            si.EnvironmentVariables["WINDOWS2019_CODEX_APP_CLI_BIN"] = cli;
            si.EnvironmentVariables["NoDefaultCurrentDirectoryInExePath"]="1";
            si.Arguments = "/d /v:off /s /c \"\"%WINDOWS2019_CODEX_APP_CLI_BIN%\" "+ServerArgs+"\"";
        }
        proc.Start();
        // Keep the npm launcher, app-server and its children tied to the GUI lifetime.
        job = CreateJobObject(IntPtr.Zero,null);
        if(job != IntPtr.Zero) {
            var limits = new JobLimits { LimitFlags = 0x2000 };
            if (!SetInformationJobObject(job,9,ref limits,144) || !AssignProcessToJobObject(job,proc.Handle)) {
                CloseHandle(job); job = IntPtr.Zero;
            }
        }
        writer = new StreamWriter(proc.StandardInput.BaseStream, new UTF8Encoding(false)) {AutoFlush=true,NewLine="\n"};
        Task.Run(() => {
            try {
                // Drain the pipe to avoid blocking the CLI. Never retain stderr in diagnostics.
                var buffer=new char[2048];
                while(proc.StandardError.Read(buffer,0,buffer.Length)>0){}
            } catch(Exception) { }
        });
        Task.Run(() => {
            try {
                var parser = new JavaScriptSerializer { MaxJsonLength = 67108864, RecursionLimit=160 };
                while(!closed) {
                    string line = proc.StandardOutput.ReadLine();
                    if(line == null) break;
                    if(!line.StartsWith("{")) continue;
                    var packet = parser.Deserialize<Json>(line);
                    ui.BeginInvoke(new Action(()=>{ if(!closed) receive(packet); }));
                }
                if(!closed) {
                    string code = proc.WaitForExit(1000) ? " (exit " + proc.ExitCode + ")" : "";
                    Fail("Codex app-server closed" + code + ". Check the CLI installation and configuration.");
                }
            } catch(Exception ex) { Fail("CLI communication failed. " + ex.Message); }
        });
        Write(new {id=1,method="initialize",@params=new {clientInfo=new {name="windows_2019_codex_app", title="Windows 2019 - Codex App",version=DesktopRelease.CurrentText},capabilities=new{experimentalApi=true}}});
    }
    void Fail(string reason) {
        if(!closed) ui.BeginInvoke(new Action(()=>{ if(!closed) failed(reason); }));
    }
    internal void Write(object value) {
        try { writer.WriteLine(json.Serialize(value)); }
        catch(Exception ex) { Fail("Could not write to the CLI. " + ex.Message); }
    }
    public void Dispose() {
        if(closed) return;
        closed=true;
        try { writer?.Close(); } catch(IOException) {}
        var handle=job;
        Task.Run(()=> {
            try { if (!proc.WaitForExit(1600) && handle == IntPtr.Zero) proc.Kill(); }
            catch (Exception) { }
            finally { if(handle!=IntPtr.Zero) CloseHandle(handle); proc.Dispose(); }
        });
    }

    // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION.
    [StructLayout(LayoutKind.Explicit,Size=144)]
    struct JobLimits { [FieldOffset(16)] public uint LimitFlags; }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes,string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job,int kind,ref JobLimits limits,uint size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}
