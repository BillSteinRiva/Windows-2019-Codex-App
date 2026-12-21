using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;
[assembly:AssemblyTitle("Windows 2019 - Codex App")]
[assembly:AssemblyProduct("Windows 2019 - Codex App")]
[assembly:AssemblyDescription("Independent desktop interface for the local Codex CLI")]
[assembly:AssemblyVersion("1.0.0.0")]
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]

public partial class Client {
    [STAThread] public static void Main() {
        try {
            var signal=DesktopRelease.StartupSignal();
            var app=new Application();
            var client=new Client();
            if(signal!=null)client.window.ContentRendered+=(s,e)=>{
                if(signal?.Invoke()==true)client.ShowToast("Updated to v"+DesktopRelease.CurrentText);
                signal=null;
            };
            app.Run(client.window);
        } catch(Exception ex) { MessageBox.Show(ex.GetBaseException().Message,"Windows 2019 - Codex App",MessageBoxButton.OK,MessageBoxImage.Error); }
    }
    readonly Window window;
    T Get<T>(string key) => (T)window.FindName(key);
    TextBlock Label(string key) => Get<TextBlock>(key);
    Button Btn(string key) => Get<Button>(key);
    void Show(string key,bool visible) => Get<UIElement>(key).Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    void Click(string key,Action fn) => Btn(key).Click+=(s,e)=>fn();
    TextBox Input => Get<TextBox>("Input");
    TextBox Report => Get<TextBox>("Report");
    StackPanel Messages => Get<StackPanel>("Messages");
    ScrollViewer History => Get<ScrollViewer>("History");
    TextBox Search => Get<TextBox>("Search");
    static SolidColorBrush BrushOf(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color);
    readonly string home;
    string Scratch => Path.Combine(home,"Scratch");
    readonly Dictionary<int,TaskCompletionSource<Json>> calls=new Dictionary<int,TaskCompletionSource<Json>>();
    readonly DispatcherTimer timeout=new DispatcherTimer();
    int serial=1,generation;
    Bridge bridge;
    string cli,chosenCli,folder,thread,turn,account,issue,stage,projectId;
    bool ready,busy,stopping,dark,rail=true,opening,temporary,attached,archivedChat;
    bool Locked => busy || opening || changing;
    bool ViewOnly => archivedChat || viewReason!=null;
    string viewReason,lastPrompt;
    bool changing,updateRestart;
    bool Modal => Get<Border>("Panel").Visibility==Visibility.Visible;
    bool Confirm(string question) => MessageBox.Show(window,question,"Windows 2019 - Codex App",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    void Alert(string text) => MessageBox.Show(window,text,"Windows 2019 - Codex App",MessageBoxButton.OK,MessageBoxImage.Information);
    public Client():this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Windows2019CodexApp")){}
    internal Client(string dataFolder) {
        home=dataFolder;
        using(var stream=typeof(Client).Assembly.GetManifestResourceStream("Window.xaml")) window=(Window)XamlReader.Load(stream);
        window.MaxHeight=SystemParameters.WorkArea.Height;window.MaxWidth=SystemParameters.WorkArea.Width;
        Directory.CreateDirectory(Scratch);folder=Scratch;
        RestoreSettings();
        SetTheme(dark);
        window.Loaded+=(s,e)=>{if(window.ActualWidth<860)Rail(false);Connect();};
        window.Closing+=(s,e)=>{
            if(updating){e.Cancel=true;return;}
            if(!updateRestart&&temporary&&Messages.Children.Count>0&&!Confirm("Close this temporary chat? It won’t be available in the sidebar afterwards."))e.Cancel=true;
        };
        window.Closed+=(s,e)=>{ready=false;CloseToast();Disconnect();};
        window.PreviewKeyDown+=Shortcut;
        InitSetup();InitHistoryActions();InitUpdates();
        timeout.Tick+=(s,e)=>Fail("Timeout during "+stage+". Open diagnostics and reconnect.");
        Click("New",()=>NewChat(folder));Click("QuickNew",()=>NewChat(folder));
        Click("Folder",ChooseFolder);Click("HideRail",()=>Rail(false));Click("Expand",()=>Rail(true));
        Click("Theme",ToggleTheme);Click("Mode",ToggleTheme);
        Click("Account",Settings);Click("Settings",Settings);Click("Details",ChatMenu);
        Click("Done",ClosePanel);
        Click("Copy",()=>{try{Clipboard.SetText(Report.Text);Btn("Copy").Content="Copied";}catch{Report.SelectAll();Report.Focus();}});
        Click("Retry",Reconnect);Click("Restart",Reconnect);Click("Locate",Locate);Click("Browse",Locate);
        Click("ClearSearch",()=>{Search.Clear();Search.Focus();});
        Search.TextChanged+=(s,e)=>{
            Show("SearchHint",Search.Text.Length==0);Show("ClearSearch",Search.Text.Length>0);
            showAll=false;DrawSidebar();Get<ScrollViewer>("SidebarScroll").ScrollToTop();
        };
        InitComposer();DrawSidebar();
    }
    void Shortcut(object sender,KeyEventArgs e){
        if(updating)return;
        if(Modal){if(e.Key==Key.Escape){ClosePanel();e.Handled=true;}return;}
        if(!ready)return;
        var mods=Keyboard.Modifiers;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        const ModifierKeys ctrl=ModifierKeys.Control,shift=ModifierKeys.Shift,alt=ModifierKeys.Alt;
        if(key==Key.Escape&&Search.IsKeyboardFocusWithin){Search.Clear();Input.Focus();}
        else if(key==Key.Enter&&Search.IsKeyboardFocusWithin&&firstMatch!=null)OpenChat(firstMatch);
        else if(key==Key.B&&mods==ctrl)Rail(!rail);
        else if(key==Key.K&&mods==ctrl){Rail(true);Search.Focus();Search.SelectAll();}
        else if(key==Key.OemComma&&mods==ctrl)Settings();
        else if(Locked)return;
        else if((key==Key.N&&mods==ctrl)||(key==Key.O&&mods==(ctrl|shift)))NewChat(folder);
        else if(key==Key.O&&mods==ctrl)PickFiles();
        else if(key==Key.M&&mods==alt&&!ViewOnly)ModelMenu();
        else if(key==Key.M&&mods==(ctrl|shift)&&!ViewOnly)EffortMenu();
        else if(key==Key.A&&mods==(ctrl|shift)&&CanEditCurrent)SetArchived(thread,true);
        else if(key==Key.R&&mods==(ctrl|alt)&&CanEditCurrent)Rename(thread,FullTitle());
        else return;
        e.Handled=true;
    }
    void Rail(bool show){
        rail=show;Show("RailPanel",show);Show("Expand",!show);Show("QuickNew",!show);
        Get<ColumnDefinition>("RailColumn").Width=new GridLength(show?266:0);
    }
    void ToggleTheme(){SetTheme(!dark);SaveSettings();}
    void SetTheme(bool value){
        dark=value;
        string[] keys={"Paper","Rail","Ink","Muted","Line","Hover","Card","Accent"};
        string[] colors=dark?new[]{"#212121","#171717","#F3F3F3","#ADADAF","#414145","#343437","#303033","#87BCFF"}:
                             new[]{"#FFFFFF","#F7F7F8","#222326","#68696F","#E0E1E4","#EAEAEC","#F2F3F5","#2865BC"};
        for(int i=0;i<keys.Length;i++)window.Resources[keys[i]]=BrushOf(colors[i]);
        Btn("Theme").Content=dark?"\uE706":"\uE708";
    }
    const string AppName="Windows 2019 - Codex App";
    void Settings(){Diagnostics();Show("Panel",true);ShowUpdates();Get<Grid>("Workspace").IsEnabled=Get<Border>("RailPanel").IsEnabled=Get<Grid>("Setup").IsEnabled=false;Btn("Done").Focus();}
    void ClosePanel(){Show("Panel",false);ShowUpdates();Get<Grid>("Workspace").IsEnabled=Get<Border>("RailPanel").IsEnabled=Get<Grid>("Setup").IsEnabled=true;Btn("Copy").Content="Copy details";Input.Focus();}
    void Locate(){
        if(Locked)return;
        var picker=new Microsoft.Win32.OpenFileDialog{Title="Select the trusted local Codex CLI",Filter="Codex CLI|codex.exe;codex.cmd"};
        if(picker.ShowDialog(window)!=true)return;
        if(!Bridge.ValidCli(picker.FileName)){Alert("Select a trusted local codex.exe or codex.cmd.");return;}
        if(CanLeave()){chosenCli=picker.FileName;SaveSettings();ClosePanel();Connect();}
    }
    void Reconnect(){if(!Locked && CanLeave()){ClosePanel();Connect();}}
    void Diagnostics(){
        Report.Text=string.Join(Environment.NewLine,new[]{
            AppName+" "+DesktopRelease.CurrentText+" (x64)  ·  Desktop client",
            "CLI connection: "+(ready?"ready":stage=="connecting"?"connecting":"unavailable"),
            "Requested permissions: "+Modes[access],
            "Chat mode: "+(temporary?"temporary":"saved"),
            "Optional CLI analytics and telemetry exports requested off.",
            "The CLI, provider and organization may retain operational data.",
            preferencesWarning??"",
            "Ctrl+Shift+A  Archive   Ctrl+Alt+R  Rename","Alt+M  Model           Ctrl+Shift+M  Effort","Ctrl+N  New chat       Ctrl+K  Search chats","Ctrl+O  Attach files   Ctrl+B  Toggle sidebar",
            "Shift+Enter  New line  Ctrl+V  Paste image","",
            "Copy details copies only the text in this panel."
        });
    }
    void Update(){
        bool compose=ready&&!Locked&&!ViewOnly;
        Btn("Archives").IsEnabled=ready&&!Locked;
        Show("ComposeArea",!ViewOnly||opening);
        Show("ViewOnly",ViewOnly&&!opening);
        Label("ViewReason").Text=archivedChat?"This chat is archived. Restore it to continue.":viewReason;
        Btn("ViewAction").Content=archivedChat?"Restore chat":"Retry";
        Btn("ViewAction").IsEnabled=ready&&!Locked;
        Show("Undo",undoId!=null);Btn("Undo").IsEnabled=ready&&!Locked;
        foreach(string name in new[]{"New","QuickNew","Folder","Browse","Restart"})Btn(name).IsEnabled=!Locked;
        foreach(string name in new[]{"Attach","Model","Effort","Access"})Btn(name).IsEnabled=compose;
        Btn("Ping").IsEnabled=ready&&!Locked&&!testingCli;Btn("Temp").IsEnabled=compose&&thread==null;
        Show("Temp",thread==null);Show("Ping",ready);
        Btn("Temp").Content=temporary?"Temporary chat  ⌄":"Saved chat  ⌄";
        Input.IsEnabled=compose;
        Btn("Send").IsEnabled=busy?!stopping:compose&&(!string.IsNullOrWhiteSpace(Input.Text)||files.Count>0);
        Label("Arrow").Text=busy?"\uE71A":"\uE74A";Btn("Send").ToolTip=busy?"Stop":"Send (Enter)";
        Label("AccessText").Text=Modes[access]+"  ⌄";
        Show("Progress",opening||busy);Show("Placeholder",Input.Text.Length==0);
        Label("Placeholder").Text=archivedChat?"Restore this chat to continue":thread==null?"Ask Codex anything":"Ask a follow-up";
        Label("DirectoryName").Text=FolderName(folder);Btn("Folder").ToolTip=folder;
        Label("User").Text=ready?account:stage=="connecting"?"Connecting…":"Disconnected";
        Get<System.Windows.Shapes.Ellipse>("Dot").Fill=BrushOf(ready?"#38A478":stage=="connecting"?"#C89035":"#CD574C");
        if(Modal)Diagnostics();
        ShowUpdates();
    }
    void Landing(bool show){
        Show("Intro",show);Show("History",!show);
        var host=Get<Grid>("ComposeArea");Grid.SetRow(host,show?1:2);
        host.VerticalAlignment=show?VerticalAlignment.Center:VerticalAlignment.Bottom;
        Label("Welcome").Text="What should we work on?";
        Label("Hint").Text=ready?(temporary?"Temporary chat · Choose Saved chat before sending to keep it in history.":
            folder==Scratch?"Choose a project or start a chat here.":"Working in "+FolderName(folder)):"Connecting to the local CLI…";
        Label("TitleText").Text=temporary?"Temporary chat":"New chat";
        Show("Recovery",false);Update();
    }
    void Disconnect(){
        generation++;timeout.Stop();bridge?.Dispose();bridge=null;
        foreach(var c in calls.Values)c.TrySetCanceled();calls.Clear();
    }
    void Connect(){
        Disconnect();CloseToast();changing=false;Show("Setup",false);Show("Workspace",true);Rail(rail);stage="connecting";ready=busy=stopping=opening=false;account=issue=null;
        testingCli=false;Btn("Ping").Content="Check CLI";
        chats.Clear();projects.Clear();sections.Clear();models.Clear();model=effort=null;
        NewState(folder);DrawSidebar();
        try{
            cli=chosenCli??Bridge.FindCli();
            if(cli==null){SetupRequired(true);return;}
            bridge=new Bridge(Receive,Fail);Arm(45);bridge.Start(cli,Scratch);
        }catch(Exception ex){Fail(ex.Message);}
    }
    void Fail(string why){
        Disconnect();issue=why;stage="disconnected";ready=busy=opening=stopping=changing=false;attached=false;
        if(Messages.Children.Count==0){
            Landing(true);Show("Recovery",true);Label("Welcome").Text="Couldn’t connect";
            Label("Hint").Text=why.Substring(0,Math.Min(why.Length,260));
        }else Error(why+"  Use Settings to reconnect.");
        Update();
    }
    void Arm(int seconds){timeout.Stop();timeout.Interval=TimeSpan.FromSeconds(seconds);timeout.Start();}
    async Task<Json> Rpc(string method,object args,int seconds=60){
        if(bridge==null)throw new InvalidOperationException("Reconnect the CLI.");
        int id=++serial;var source=new TaskCompletionSource<Json>(TaskCreationOptions.RunContinuationsAsynchronously);
        calls.Add(id,source);
        try{
            bridge.Write(new {id,method,@params=args});
            if(await Task.WhenAny(source.Task,Task.Delay(seconds*1000))!=source.Task)throw new TimeoutException(method+" timed out.");
            return await source.Task;
        }finally{calls.Remove(id);}
    }
    async void Connected(Json result){
        int g=generation;
        try{
            bridge.Write(new {method="initialized",@params=new {}});
            var info=await Rpc("account/read",new {refreshToken=false});
            if(g!=generation)return;
            var a=info.Child("account");account=a.Str("type");
            if(account==""&&!false.Equals(info.Get("requiresOpenaiAuth"))){SetupRequired(false);return;}
            if(account=="chatgpt"){
                account=("ChatGPT "+Cap(a.Str("planType"))).Trim();
                if(a.Str("workspaceName")!="")account+=" · "+Short(a.Str("workspaceName"),50);
            }
            if(account=="")account="Custom provider";
            timeout.Stop();ready=true;stage="connected";Landing(true);
            RefreshLibrary();LoadModels();Input.Focus();
        }catch(Exception ex){if(g==generation)Fail(ex.Message);}
    }
    bool testingCli;
    async void CheckCli(){
        if(!ready||Locked||testingCli)return;
        int g=generation;
        testingCli=true;Btn("Ping").IsEnabled=false;Btn("Ping").Content="Checking…";
        try{
            var info=await Rpc("account/read",new {refreshToken=false},12);
            if(g!=generation)return;
            bool signedIn=info.Child("account")!=null||false.Equals(info.Get("requiresOpenaiAuth"));
            Btn("Ping").Content=signedIn?"CLI ready":"Sign in again";
        }catch(Exception){if(g==generation)Btn("Ping").Content="Check failed";}
        finally{if(g==generation){testingCli=false;Update();}}
    }
    void Receive(Json msg){
        try{
            object id=msg.Get("id");string method=msg.Str("method");var p=msg.Child("params");
            if(id!=null&&method!=""){ServerRequest(id,method,p);return;}
            if(id!=null){
                int n=Convert.ToInt32(id);var error=msg.Child("error");var result=msg.Child("result");
                if(n==1){if(error!=null)Fail(error.Str("message"));else Connected(result);return;}
                if(calls.TryGetValue(n,out var c)){
                    if(error!=null)c.TrySetException(new Exception(error.Str("message")));
                    else c.TrySetResult(result??new Json());
                }
                return;
            }
            if(ready&&method=="account/updated"&&p.Str("reason")!="workspaceRoutingReady"){
                Disconnect();ready=busy=opening=changing=false;account=null;
                chats.Clear();projects.Clear();sections.Clear();models.Clear();model=effort=null;
                CloseToast();Search.Clear();NewState(Scratch);DrawSidebar();
                Show("Recovery",true);Label("Welcome").Text="Codex account changed";
                Label("Hint").Text="Check your CLI account and reconnect before sending.";return;
            }
            if(!busy||p.Str("threadId")!=thread||thread==null)return;
            if(turn!=null&&p.Str("turnId")!=""&&p.Str("turnId")!=turn)return;
            if(!stopping)Arm(480);
            Event(method,p);
        }catch(Exception ex){Fail("CLI response error. "+ex.Message);}
    }
    static string Cap(string s)=>string.IsNullOrEmpty(s)?"":char.ToUpperInvariant(s[0])+s.Substring(1);
    sealed class MenuChoice {
        internal string Title;
        internal Action Click;
        internal bool? Selected;
    }
    static MenuChoice Option(string title,Action click,bool? selected=null)=>
        new MenuChoice{Title=title,Click=click,Selected=selected};
    void Menu(Button button,IEnumerable<MenuChoice> options){
        var menu=new ContextMenu{PlacementTarget=button,Placement=PlacementMode.Bottom,
            Template=(ControlTemplate)window.Resources["MenuPopup"],UseLayoutRounding=true,
            MinWidth=150,MaxHeight=Math.Min(440,SystemParameters.WorkArea.Height*.7),FontSize=13,
            Background=(Brush)window.Resources[dark?"Card":"Paper"],Foreground=(Brush)window.Resources["Ink"],
            BorderBrush=(Brush)window.Resources["Line"],Padding=new Thickness(5)};
        menu.Resources[typeof(ScrollBar)]=window.Resources[typeof(ScrollBar)];
        menu.Resources["Muted"]=window.Resources["Muted"];
        foreach(var option in options){
            if(option==null){
                menu.Items.Add(new Separator{Template=(ControlTemplate)window.Resources["MenuDivider"],
                    Background=menu.BorderBrush,Margin=new Thickness(6,4,6,4)});
                continue;
            }
            var item=new MenuItem{Header=option.Title,Padding=new Thickness(10,7,14,7),IsEnabled=option.Click!=null,
                IsCheckable=option.Selected.HasValue,IsChecked=option.Selected==true,
                Foreground=menu.Foreground,Template=(ControlTemplate)window.Resources["MenuRow"]};
            item.Click+=(s,e)=>option.Click?.Invoke();menu.Items.Add(item);
        }
        button.ContextMenu=menu;
        menu.Closed+=(s,e)=>{if(button.ContextMenu==menu)button.ContextMenu=null;};
        menu.IsOpen=true;
    }
}
