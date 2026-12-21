using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

public partial class Client {
    readonly CancellationTokenSource updateLifetime=new CancellationTokenSource();
    DesktopRelease available;
    bool autoUpdates=true,checking,updating,deferred;
    string updateStatus="Only stable releases approved by the project owner are offered.";
    string updateProgress;

    void InitUpdates(){
        var setting=Get<CheckBox>("CheckOnLaunch");
        setting.IsChecked=autoUpdates;
        setting.Click+=(s,e)=>{autoUpdates=setting.IsChecked==true;SaveSettings();};
        Click("Later",()=>{deferred=true;ShowUpdates();});
        Click("Notes",OpenRelease);
        Click("ReleasePage",OpenRelease);
        Click("InstallUpdate",InstallUpdate);
        Click("UpdateAction",()=>{if(available!=null)InstallUpdate();else CheckUpdates();});
        window.Loaded+=(s,e)=>{if(autoUpdates)CheckUpdates();};
        window.Closed+=(s,e)=>updateLifetime.Cancel();
        ShowUpdates();
    }
    async void OpenRelease(){
        string url;
        try{
            url=available?.Notes??(await DesktopRelease.Repository(updateLifetime.Token)).releases;
        }catch(Exception){
            if(!updateLifetime.IsCancellationRequested)Alert("Couldn’t verify the project’s GitHub releases. Check your connection and try again.");
            return;
        }
        if(updateLifetime.IsCancellationRequested)return;
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(Exception){Alert("Open this page in a browser:\n"+url);}
    }
    void ShowUpdates(){
        bool found=available!=null;
        Show("UpdateBanner",!Modal&&(updating||found&&!deferred));
        Show("Notes",!updating);Show("InstallUpdate",!updating);Show("Later",!updating);
        string text=found?"Update available  ·  "+available.Label:"";
        Label("UpdateTitle").Text=updating?updateProgress:text;
        Label("VersionLabel").Text=AppName+"  ·  v"+DesktopRelease.CurrentText+(DesktopInstall.Installed?"  ·  Installed":"  ·  Portable");
        Label("UpdateStatus").Text=updating?updateProgress:checking?"Checking for updates…":updateStatus;
        Label("UpdateStatus").ToolTip=Label("UpdateStatus").Text;
        Btn("UpdateAction").Content=found?"Update and restart":"Check for updates";
        Btn("ReleasePage").Content=found?"What’s new ↗":"GitHub releases ↗";
        Btn("UpdateAction").IsEnabled=!checking&&!updating&&(!found||!Locked);
        Btn("InstallUpdate").IsEnabled=found&&!Locked&&!updating;
        string tip=Locked?"Wait for the current operation to finish.":"Download the verified build from GitHub and restart.";
        Btn("InstallUpdate").ToolTip=Btn("UpdateAction").ToolTip=found?tip:"Check this project’s GitHub releases.";
    }
    async void CheckUpdates(){
        if(checking||updating||updateLifetime.IsCancellationRequested)return;
        checking=true;ShowUpdates();
        try{
            available=await Task.Run(()=>DesktopRelease.Check(updateLifetime.Token));
            updateStatus=available==null?"No newer approved release.":available.Label+" is available.";
            deferred=false;
        }catch(Exception ex){
            available=null;
            updateStatus=ex is IOException?ex.Message:"Couldn’t reach GitHub. Check your connection and try again.";
        }finally{checking=false;if(!updateLifetime.IsCancellationRequested)ShowUpdates();}
    }
    async void InstallUpdate(){
        var release=available;
        if(release==null||updating||checking||Locked)return;
        if((Input.Text.Length>0||files.Count>0||temporary&&Messages.Children.Count>0)&&
            !Confirm("Restarting will discard your draft, unsent attachments and any temporary conversation. Update and restart anyway?"))return;
        if(Locked||updateLifetime.IsCancellationRequested)return;

        // Freeze input only after explicit consent. A failed update leaves the session untouched.
        updating=true;Get<Grid>("MainSurface").IsEnabled=false;
        updateProgress="Downloading "+release.Label+" from GitHub…";ShowUpdates();
        try{
            var bytes=await Task.Run(()=>release.Download(updateLifetime.Token));
            if(Locked)throw new IOException("The app is busy. Try again when the current operation finishes.");
            updateProgress=DesktopInstall.Installed?"Opening Windows Installer…":"Installing "+release.Label+" and waiting for the new window…";ShowUpdates();
            await Task.Run(()=>release.Install(bytes));
        }catch(Exception ex){
            updating=false;Get<Grid>("MainSurface").IsEnabled=true;
            if(ex is HttpRequestException||ex is OperationCanceledException)
                updateStatus="Download failed. Check your connection and try again.";
            else if(ex is UnauthorizedAccessException)
                updateStatus="Windows blocked the update. Use a writable app folder or ask your administrator.";
            else updateStatus=ex.Message;
            ShowUpdates();
            Alert(updateStatus+"\n\nThis window will stay open. You can also get the release from GitHub using What’s new.");
            return;
        }
        updating=false;updateRestart=true;window.Close();
    }
}
