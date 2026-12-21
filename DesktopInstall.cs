using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// Installed copies upgrade through Windows Installer so the registered product,
// Start menu entry, desktop shortcut and uninstall information move together.
internal static class DesktopInstall {
    internal const string Asset="Windows-2019-Codex-App-Setup-x64.msi";
    const string Product="Windows 2019 - Codex App";
    const string UpgradeCode="{BC1536CD-F062-46E2-AA80-F200BAE10978}";
    static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static bool Installed=>string.Equals(Path.GetDirectoryName(typeof(DesktopInstall).Assembly.Location),
        Path.Combine(Local,"Programs",Product),StringComparison.OrdinalIgnoreCase);

    internal static void Start(byte[] bytes,Version expected,string digestHex){
        if(!Installed||expected<=typeof(DesktopInstall).Assembly.GetName().Version)
            throw new InvalidOperationException("Windows Installer requires an installed app and a newer version.");
        // Retain a local installation source for Windows Installer repair.
        var folder=Directory.CreateDirectory(Path.Combine(Local,"Windows2019CodexApp","Updates",expected.ToString(3)));
        string path=Path.Combine(folder.FullName,Asset);
        if(!File.Exists(path)){
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                output.Write(bytes,0,bytes.Length);output.Flush(true);
            }
        }
        using(var file=File.OpenRead(path)){
            using(var sha=SHA256.Create()){
                var actual=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
                if(!string.Equals(actual,digestHex,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Installer checksum mismatch. Ask IT to review the cached installer.");
            }
            ValidatePackage(path,expected);
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),
                "/i \""+path+"\" /passive /norestart DESKTOP_LAUNCH=1"){UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory};
            using(var installer=Process.Start(start)){
                if(installer==null)throw new IOException("Windows Installer did not start.");
            }
        }
    }

    // Read the MSI database without opening an installation session or running package actions.
    internal static void ValidatePackage(string path,Version expected){
        uint db;
        if(MsiOpenDatabase(path,IntPtr.Zero,out db)!=0)throw new InvalidDataException("Invalid installer package.");
        try{
            if(!string.Equals(Property(db,"UpgradeCode"),UpgradeCode,StringComparison.OrdinalIgnoreCase)||
                Property(db,"ProductVersion")!=expected.ToString(3)||Property(db,"ProductName")!=Product)
                throw new InvalidDataException("The installer product or version does not match this application.");
        }finally{MsiCloseHandle(db);}
    }
    static string Property(uint db,string name){
        uint view=0,row=0;
        try{
            string query="SELECT `Value` FROM `Property` WHERE `Property`='"+name+"'";
            if(MsiDatabaseOpenView(db,query,out view)!=0||MsiViewExecute(view,0)!=0||MsiViewFetch(view,out row)!=0)
                throw new InvalidDataException("Missing installer metadata.");
            var value=new StringBuilder(256);uint size=(uint)value.Capacity;
            if(MsiRecordGetString(row,1,value,ref size)!=0)throw new InvalidDataException("Invalid installer metadata.");
            return value.ToString();
        }finally{
            if(row!=0)MsiCloseHandle(row);
            if(view!=0)MsiCloseHandle(view);
        }
    }
    [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern uint MsiOpenDatabase(string path,IntPtr mode,out uint db);
    [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern uint MsiDatabaseOpenView(uint db,string sql,out uint view);
    [DllImport("msi.dll")] static extern uint MsiViewExecute(uint view,uint parameters);
    [DllImport("msi.dll")] static extern uint MsiViewFetch(uint view,out uint row);
    [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern uint MsiRecordGetString(uint row,uint field,StringBuilder value,ref uint size);
    [DllImport("msi.dll")] static extern uint MsiCloseHandle(uint handle);
}
