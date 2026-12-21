using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

public partial class Client {
    bool installing;
    void InitSetup(){
        Click("SetupSettings",Settings);
        Click("SetupLocate",Locate);
        Click("CheckSetup",Reconnect);
        Click("Guide",()=>{
            string url=installing?"https://learn.chatgpt.com/docs/enterprise/windows-deployment#deploy-codex-cli-on-windows":"https://learn.chatgpt.com/docs/auth";
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Exception){Alert("Open this address in a browser:\n"+url);}
        });
    }
    void SetupRequired(bool missing){
        Disconnect();
        installing=missing;ready=false;
        issue=missing?"CLI not found":"No active CLI sign-in";
        stage="setup";
        Update();
        Show("Workspace",false);Show("RailPanel",false);Show("Setup",true);
        Label("SetupTitle").Text=missing?"Set up the Codex CLI":"Sign in with ChatGPT";
        Label("SetupHint").Text=(missing?"We couldn’t find the Codex CLI. If it’s already installed, choose Locate CLI below. ":"The Codex CLI is installed and needs a sign-in. ")+
            "Open PowerShell on this server using the same Windows account as this app.";
        Get<StackPanel>("Steps").Children.Clear();
        int n=1;
        if(missing){
            Step(n++,"Install the CLI","If Node.js and npm are available, run this command. Otherwise, follow the OpenAI guide below or ask IT to install the CLI.","npm.cmd install -g @openai/codex");
        }
        string prefix=missing?"codex.cmd":"codex";
        if(!missing && !string.IsNullOrWhiteSpace(cli)){
            // Use the same installation the app found, including npm shims and paths with spaces.
            if(!Same(cli,Bridge.FindCli()))prefix="& '"+cli.Replace("'","''")+"'";
            else if(cli.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase))prefix="codex.cmd";
        }
        Step(n++,"Start the browser sign-in","Run this command and choose Sign in with ChatGPT in the browser.",prefix+" login");
        var alternate=new Expander{Header="No browser on the server?",Margin=new Thickness(1,10,0,0),FontSize=13};
        alternate.SetResourceReference(Expander.ForegroundProperty,"Accent");
        var panel=new StackPanel();
        panel.Children.Add(Note("If device code login is enabled for your account or workspace, run this instead. Open the address shown in PowerShell on a trusted device and enter the code there. Never share the code."));
        panel.Children.Add(Command(prefix+" login --device-auth"));
        alternate.Content=panel;Get<StackPanel>("Steps").Children.Add(alternate);
        Step(n,"Verify the sign-in","When PowerShell confirms you’re signed in, choose Check again below.",prefix+" login status");
        Btn("CheckSetup").Focus();
    }
    TextBlock Note(string text){
        var t=Text(text,"Muted",13);t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;
        t.LineHeight=19;t.Margin=new Thickness(0,3,0,7);return t;
    }
    void Step(int number,string title,string text,string cmd){
        var steps=Get<StackPanel>("Steps");
        var heading=Text(number+".  "+title,"Ink",15);heading.FontWeight=FontWeights.SemiBold;
        heading.Margin=new Thickness(0,16,0,0);steps.Children.Add(heading);
        steps.Children.Add(Note(text));steps.Children.Add(Command(cmd));
    }
    Border Command(string cmd){
        var row=new DockPanel();
        var copy=CopyButton(cmd);copy.ToolTip="Copy command";DockPanel.SetDock(copy,Dock.Right);
        var box=Selectable(cmd);box.FontFamily=new FontFamily("Consolas");box.FontSize=14;
        box.VerticalAlignment=VerticalAlignment.Center;box.Margin=new Thickness(0,0,8,0);
        row.Children.Add(copy);row.Children.Add(box);
        var card=new Border{Child=row,Padding=new Thickness(10,4,5,4),CornerRadius=new CornerRadius(8)};
        card.SetResourceReference(Border.BackgroundProperty,"Card");return card;
    }
}
