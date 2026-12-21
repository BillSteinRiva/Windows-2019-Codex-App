using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

public partial class Client {
    readonly List<Json> projects=new List<Json>(),chats=new List<Json>(),sections=new List<Json>();
    readonly List<string> folders=new List<string>();
    readonly HashSet<string> expanded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    bool archives,refreshing,showAll;
    string libraryError,undoId;
    bool undoArchive;
    Json firstMatch;
    readonly HashSet<string> groupedChats=new HashSet<string>();
    readonly System.Windows.Threading.DispatcherTimer toastTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(9)};
    int refreshId;
    string Preferences=>Path.Combine(home,"preferences.json");
    string preferencesWarning;
    void RestoreSettings(){
        try{
            if(!File.Exists(Preferences))return;
            var codec=new System.Web.Script.Serialization.JavaScriptSerializer();
            var s=codec.Deserialize<Json>(File.ReadAllText(Preferences));
            var bytes=ProtectedData.Unprotect(Convert.FromBase64String(s.Str("protectedSettings")),null,DataProtectionScope.CurrentUser);
            s=codec.Deserialize<Json>(Encoding.UTF8.GetString(bytes));
            autoUpdates=true.Equals(s.Get("checkOnLaunch"));
            if(s.Get("zoom") is int percent && percent>=MinZoom && percent<=MaxZoom)zoom=percent;
            if(s.Str("chosenCli")!="")chosenCli=s.Str("chosenCli");
            dark=true.Equals(s.Get("dark"));preferred=s.Str("model");preferredEffort=s.Str("effort");
            foreach(var row in s.Rows("folders"))if(Bridge.LocalPath(row.Str("path")))folders.Add(row.Str("path"));
        }catch(Exception){
            preferencesWarning="Couldn’t read preferences. Review or reset preferences.json before use.";
            autoUpdates=false;chosenCli=null;folders.Clear();
        }
    }
    void SaveSettings(){
        string temp=Preferences+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            var codec=new System.Web.Script.Serialization.JavaScriptSerializer();
            var s=new {dark,zoom,checkOnLaunch=autoUpdates,model=preferred,effort=preferredEffort,chosenCli,folders=folders.Select(path=>new{path}).ToArray()};
            var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(codec.Serialize(s)),null,DataProtectionScope.CurrentUser);
            File.WriteAllText(temp,codec.Serialize(new {protectedSettings=Convert.ToBase64String(bytes)}));
            if(File.Exists(Preferences))File.Replace(temp,Preferences,null);
            else File.Move(temp,Preferences);
            preferencesWarning=null;
        }catch(Exception){
            preferencesWarning="Preferences couldn’t be protected or saved. Check permissions and any old preferences.json file.";
            try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static string Normal(string path)=>(path??"").Replace(@"\\?\","").TrimEnd('\\','/');
    static bool Same(string a,string b)=>string.Equals(Normal(a),Normal(b),StringComparison.OrdinalIgnoreCase);
    string FolderName(string path){
        if(Same(path,Scratch))return "Local workspace";
        string last=Normal(path).Split('\\','/').Last();
        return last==""?"Local workspace":last;
    }
    static string Short(string s,int length=65){
        s=(s??"").Replace('\r',' ').Replace('\n',' ').Trim();
        return s.Length>length?s.Substring(0,length)+"…":s;
    }
    static string NameOf(Json c){
        var name=c.Str("name");if(string.IsNullOrWhiteSpace(name))name=c.Str("preview");
        return string.IsNullOrWhiteSpace(name)?"Untitled chat":Short(name,105);
    }
    async Task<List<Json>> Pages(string method,Json query){
        int g=generation;var all=new List<Json>();var cursors=new HashSet<string>();
        do{
            var r=await Rpc(method,query);
            if(g!=generation)throw new OperationCanceledException();
            all.AddRange(r.Rows("data"));
            string next=r.Str("nextCursor");if(next==""||!cursors.Add(next))break;
            query["cursor"]=next;
        }while(true);
        return all;
    }
    async void RefreshLibrary(){
        if(!ready)return;
        int g=generation,id=++refreshId;
        bool archivedPage=archives;
        refreshing=true;libraryError=null;DrawSidebar();
        try{
            var query=new Json{{"archived",archivedPage},{"limit",100},{"sortKey","updated_at"},{"currentAccountOnly",true},
                {"sourceKinds",new[]{"cli","vscode","appServer"}},{"modelProviders",new string[0]}};
            List<Json> list;
            try{list=await Pages("thread/list",query);}
            catch(Exception) when(g==generation&&id==refreshId){
                list=await Pages("thread/list",new Json{{"archived",archivedPage},{"limit",50},{"currentAccountOnly",true}});
            }
            if(id!=refreshId||g!=generation)return;
            chats.Clear();chats.AddRange(list.GroupBy(c=>c.Str("id")).Select(gr=>gr.First()));
            DrawSidebar();
            if(archivedPage)return;
            try{
                var p=await Pages("project/list",new Json{{"limit",80}});
                if(id!=refreshId||g!=generation)return;
                projects.Clear();projects.AddRange(p);
            }catch(Exception) when(g==generation){}
            try{
                var s=await Pages("threadSection/list",new Json{{"limit",80}});
                if(id!=refreshId||g!=generation)return;
                sections.Clear();sections.AddRange(s);
            }catch(Exception) when(g==generation){}
        }catch(Exception ex){if(g==generation&&id==refreshId)issue=libraryError=ex.Message;}
        finally{if(id==refreshId&&g==generation){refreshing=false;DrawSidebar();Update();}}
    }
    StackPanel Sidebar=>Get<StackPanel>("Sidebar");
    TextBlock Text(string text,string key="Ink",double size=13){
        var t=new TextBlock{Text=text,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        t.SetResourceReference(TextBlock.ForegroundProperty,key);return t;
    }
    Button Small(string symbol,string help,Action fn){
        var b=new Button{Style=(Style)window.Resources["Icon"],Content=symbol,ToolTip=help,Padding=new Thickness(6),FontSize=13};
        if(fn!=null)b.Click+=(s,e)=>fn();
        return b;
    }
    void Heading(string name,params Button[] actions){
        var group=new DockPanel{Margin=new Thickness(9,10,3,4)};
        foreach(var b in actions){DockPanel.SetDock(b,Dock.Right);group.Children.Add(b);}
        var title=Text(name,"Muted",12);title.FontWeight=FontWeights.SemiBold;group.Children.Add(title);Sidebar.Children.Add(group);
    }
    Button Row(string title,string glyph,Action click,bool selected=false,string suffix="",int inset=0){
        var grid=new DockPanel();
        if(glyph!=""){
            if(glyph=="\uE8B7" || glyph=="\uE838"){
                var folderIcon=new System.Windows.Shapes.Path{StrokeThickness=1.2,StrokeLineJoin=PenLineJoin.Round,Width=18,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center,
                    Data=Geometry.Parse(glyph=="\uE838"?"M1,15 V3 H7 L9,5 H15 V8 M1,15 L4,8 H18 L15,15 Z":"M1,3 H7 L9,5 H16 V15 H1 Z")};
                folderIcon.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty,"Muted");grid.Children.Add(folderIcon);
            }else{
            var icon=Text(glyph,"Muted",14);icon.FontFamily=new FontFamily("Segoe MDL2 Assets");icon.Margin=new Thickness(0,0,10,0);grid.Children.Add(icon);}
        }
        if(suffix!=""){
            var info=Text(suffix,"Muted",11);DockPanel.SetDock(info,Dock.Right);info.Margin=new Thickness(5,0,0,0);grid.Children.Add(info);
        }
        grid.Children.Add(Text(title));
        var b=new Button{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=grid,Padding=new Thickness(9+inset,6,8,6),ToolTip=title};
        if(selected)b.SetResourceReference(Button.BackgroundProperty,"Hover");
        b.Click+=(s,e)=>click();return b;
    }
    void AddChat(Json c,int indent=0){
        string age="";
        if(long.TryParse(Convert.ToString(c.Get("updatedAt")),out long stamp)&&stamp>0&&stamp<253402300800){
            var span=DateTimeOffset.Now-DateTimeOffset.FromUnixTimeSeconds(stamp);
            age=span.TotalDays>=1?(int)span.TotalDays+"d":span.TotalHours>=1?(int)span.TotalHours+"h":span.TotalMinutes>=1?(int)span.TotalMinutes+"m":"now";
        }
        string id=c.Str("id");
        bool inArchive=archives,selected=id==thread;
        string title=FullTitle(c);
        var row=new Grid();
        var b=Row(NameOf(c),"",()=>OpenChat(c),selected,"",indent);
        b.Padding=new Thickness(9+indent,6,36,6);
        b.ToolTip=title+"\n"+c.Str("cwd");
        if(inArchive){
            var content=(TextBlock)((DockPanel)b.Content).Children[0];
            content.Text=NameOf(c)+"\n"+FolderName(c.Str("cwd"));
        }
        var time=Text(age,"Muted",11);time.HorizontalAlignment=HorizontalAlignment.Right;
        time.IsHitTestVisible=false;time.Margin=new Thickness(0,0,8,0);
        var more=Small("\uE712","Options for "+NameOf(c),null);
        more.HorizontalAlignment=HorizontalAlignment.Right;more.Margin=new Thickness(0,0,3,0);
        more.SetResourceReference(Button.BackgroundProperty,"Hover");
        System.Windows.Automation.AutomationProperties.SetName(more,"Chat options for "+NameOf(c));
        void Actions(){
            if(!ready||Locked||archives!=inArchive)return;
            more.Visibility=Visibility.Visible;
            bool active=IsActive(c)||id==thread&&viewReason!=null&&!inArchive;
            var actions=new List<MenuChoice>();
            if(!inArchive)actions.Add(Option("Rename chat…",()=>Rename(id,title)));
            actions.Add(active?Option("Chat unavailable",null):
                Option(inArchive?"Restore chat":"Archive chat",()=>SetArchived(id,!inArchive)));
            Menu(more,actions);
        }
        more.Click+=(s,e)=>Actions();
        row.PreviewMouseRightButtonUp+=(s,e)=>{e.Handled=true;Actions();};
        row.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Apps){e.Handled=true;Actions();}};
        void Hover(){
            bool show=selected||row.IsMouseOver||row.IsKeyboardFocusWithin;
            more.Visibility=show?Visibility.Visible:Visibility.Hidden;
            time.Visibility=show?Visibility.Hidden:Visibility.Visible;
        }
        row.MouseEnter+=(s,e)=>Hover();row.MouseLeave+=(s,e)=>Hover();row.IsKeyboardFocusWithinChanged+=(s,e)=>Hover();
        row.Children.Add(b);row.Children.Add(time);row.Children.Add(more);Hover();Sidebar.Children.Add(row);
    }
    void Group(string key,string name,string path,List<Json> list,bool section=false){
        bool open=expanded.Contains(key);
        var grid=new DockPanel();
        if(path!=""){
            var add=Small("\uE710","Start a chat in "+path,()=>NewChat(path));
            DockPanel.SetDock(add,Dock.Right);grid.Children.Add(add);
        }
        var row=Row(name,section?(open?"\uE70D":"\uE76C"):(open?"\uE838":"\uE8B7"),()=>{
            if(!expanded.Add(key))expanded.Remove(key);DrawSidebar();
        },false,list.Count>0?list.Count.ToString():"");
        row.ToolTip=path!=""?path:name;grid.Children.Add(row);Sidebar.Children.Add(grid);
        if(!open)return;
        if(list.Count==0)Sidebar.Children.Add(Row(path==""?"No chats":"Start a chat","",()=>{if(path!="")NewChat(path);},false,"",22));
        foreach(var c in list){groupedChats.Add(c.Str("id"));AddChat(c,22);}
    }
    IEnumerable<string> Roots(Json project)=>project.Rows("roots").Select(r=>r.Str("path")).Where(p=>p!="");
    void DrawSidebar(){
        Sidebar.Children.Clear();firstMatch=null;groupedChats.Clear();
        Label("ArchiveLink").Text=archives?"Back to chats":"Archived chats";
        Label("ArchiveIcon").Text=archives?"\uE72B":"\uE7B8";
        Label("SearchHint").Text=archives?"Search archived chats":"Search chats";
        if(!ready)return;
        var query=Search.Text.Trim();
        var reload=Small("\uE72C","Refresh projects and chats",RefreshLibrary);
        if(!archives&&query=="")Heading("Projects",Small("\uE8F4","Add a workspace folder",BrowseFolder),reload);
        bool Matches(string s)=>s.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddFolder(string path,string name,string pid){
            if(path==""||!seen.Add(Normal(path)))return;
            var relevant=chats.Where(c=>Same(c.Str("cwd"),path)||(pid!=""&&pid==c.Str("projectId"))).ToList();
            Group("dir"+path,name,path,relevant);
        }
        if(!archives&&query==""){
            foreach(var p in projects){
                var roots=Roots(p).ToList();
                if(roots.Count==0)Group(p.Str("id"),p.Str("name"),"",chats.Where(c=>c.Str("projectId")==p.Str("id")).ToList(),true);
                foreach(string root in roots)AddFolder(root,p.Str("name")==""?FolderName(root):p.Str("name")+(roots.Count>1?" / "+FolderName(root):""),p.Str("id"));
            }
            foreach(string f in folders)AddFolder(f,FolderName(f),"");
            var other=chats.Select(c=>c.Str("cwd")).Where(f=>f!=""&&!seen.Contains(Normal(f))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(other.Count>0){
                bool open=expanded.Contains("workspace");
                Sidebar.Children.Add(Row("Other workspaces",open?"\uE70D":"\uE76C",()=>{if(!expanded.Add("workspace"))expanded.Remove("workspace");DrawSidebar();},false,other.Count.ToString()));
                if(open)foreach(var f in other)AddFolder(f,FolderName(f),"");
            }
            if(seen.Count==0)Sidebar.Children.Add(Row("Add project folder","\uE710",BrowseFolder));
            foreach(var sec in sections)Group(sec.Str("id"),sec.Str("name"),"",chats.Where(c=>c.Child("section").Str("id")==sec.Str("id")).ToList(),true);
        }
        if(archives||query!="")Heading(archives?"Archived chats":"Search results",reload);
        var filtered=chats.Where(c=>!groupedChats.Contains(c.Str("id"))&&(Matches(FullTitle(c))||Matches(c.Str("preview"))||Matches(c.Str("cwd")))).ToList();
        if(!archives&&query==""){
            if(filtered.Count==0&&groupedChats.Count>0&&libraryError==null)return;
            Heading("Recents");
        }
        firstMatch=filtered.FirstOrDefault();
        foreach(var c in filtered.Take(showAll?int.MaxValue:35))AddChat(c);
        if(filtered.Count>35&&!showAll)Sidebar.Children.Add(Row("Show all "+filtered.Count+" chats","\uE70D",()=>{showAll=true;DrawSidebar();}));
        if(filtered.Count==0||libraryError!=null){
            var label=Text(libraryError!=null?"Couldn’t load chats · Retry":refreshing?"Loading chats…":query!=""?"No matching chats":archives?"No archived chats":"No chats yet","Muted");
            label.Margin=new Thickness(10,6,0,0);label.ToolTip=libraryError;label.MouseLeftButtonUp+=(s,e)=>RefreshLibrary();Sidebar.Children.Add(label);
        }
    }
    void ChooseFolder(){
        if(!ready||Locked)return;
        var menu=new List<MenuChoice>{Option("Add project folder…",BrowseFolder),Option("Local workspace",()=>NewChat(Scratch),Same(folder,Scratch)),null};
        var roots=projects.SelectMany(Roots).Concat(folders).Concat(chats.Select(c=>c.Str("cwd"))).Where(p=>p!=""&&!Same(p,Scratch)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach(var f in roots)menu.Add(Option(Short(f,95),()=>NewChat(f),Same(f,folder)));
        Menu(Btn("Folder"),menu);
    }
    void BrowseFolder(){
        if(Locked)return;
        using(var picker=new System.Windows.Forms.FolderBrowserDialog{Description="Choose a trusted workspace folder",SelectedPath=folder,ShowNewFolderButton=false}){
            if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK)NewChat(picker.SelectedPath,true);
        }
    }
    bool CanLeave()=>!Locked&&((Input.Text.Length==0&&files.Count==0&&(!temporary||Messages.Children.Count==0))||Confirm("Leave this chat? Any draft, unsent files and temporary conversation will be cleared."));
    void ClearDraft(){
        Input.IsUndoEnabled=false;Input.Clear();Input.IsUndoEnabled=true;
        files.Clear();DrawFiles();
    }
    void NewState(string path){
        if(models.Count>0)ChooseModel(models.FirstOrDefault(m=>m.Str("model")==preferred)??models.FirstOrDefault(m=>true.Equals(m.Get("isDefault")))??models[0],preferredEffort,false);
        thread=turn=viewReason=lastPrompt=null;access=0;archivedChat=attached=false;temporary=true;folder=path;
        projectId=projects.FirstOrDefault(p=>Roots(p).Any(f=>Same(f,folder))).Str("id");
        Messages.Children.Clear();ClearDraft();Landing(true);
    }
    void NewChat(string path,bool add=false){
        if(!ready||!CanLeave())return;
        if(!Bridge.LocalPath(path)||!Directory.Exists(path)){Alert("Choose an available local folder.\n"+path);return;}
        if(add&&!folders.Any(f=>Same(f,path))){folders.Insert(0,path);SaveSettings();}
        CloseDrawer();NewState(path);Search.Clear();if(archives)ToggleArchives();DrawSidebar();Input.Focus();
    }
    bool CanEditCurrent=>ready&&!Locked&&!temporary&&thread!=null&&!ViewOnly;
    static bool IsActive(Json c)=>c.Child("status").Str("type")=="active";
    string FullTitle(Json c=null){
        c=c??chats.FirstOrDefault(t=>t.Str("id")==thread);
        return !string.IsNullOrWhiteSpace(c.Str("name"))?c.Str("name"):c!=null?NameOf(c):Label("TitleText").Text;
    }
    void InitHistoryActions(){
        Click("Archives",ToggleArchives);
        Click("Dismiss",CloseToast);
        toastTimer.Tick+=(s,e)=>CloseToast();
        Click("Undo",()=>{if(undoId!=null&&!Locked)SetArchived(undoId,undoArchive);});
        Click("ViewAction",()=>{
            if(archivedChat)SetArchived(thread,false);
            else if(thread!=null)OpenChat(new Json{{"id",thread},{"name",Label("TitleText").Text},{"cwd",folder}},true);
        });
    }
    void ToggleArchives(){
        if(!ready||Locked)return;
        archives=!archives;chats.Clear();showAll=false;Search.Clear();Get<ScrollViewer>("SidebarScroll").ScrollToTop();RefreshLibrary();
    }
    void CloseToast(){
        toastTimer.Stop();Show("Toast",false);undoId=null;
    }
    void ShowToast(string text,string chatId=null,bool reverseArchive=false){
        CloseToast();undoId=chatId;undoArchive=reverseArchive;
        Show("Undo",undoId!=null);Label("ToastMessage").Text=text;
        Show("Toast",true);toastTimer.Start();
    }
    void ChatMenu(){
        var list=new List<MenuChoice>{Option("New chat",()=>NewChat(folder)),Option("Refresh history",RefreshLibrary)};
        if(CanEditCurrent){
            list.Add(Option("Rename chat…",()=>Rename(thread,FullTitle())));
            list.Add(Option("Archive chat",()=>SetArchived(thread,true)));
        }else if(archivedChat&&!Locked&&ready)list.Add(Option("Restore chat",()=>SetArchived(thread,false)));
        list.Add(null);list.Add(Option("Settings and diagnostics",Settings));Menu(Btn("Details"),list);
    }
    async void Rename(string id,string name){
        if(!ready||Locked||string.IsNullOrEmpty(id))return;
        var entry=new TextBox{Text=name,Padding=new Thickness(8),Margin=new Thickness(12),BorderThickness=new Thickness(1),BorderBrush=Brushes.Gray};
        var ok=new Button{Content="Save",IsDefault=true,Margin=new Thickness(12),Padding=new Thickness(12,6,12,6)};
        var panel=new DockPanel();DockPanel.SetDock(ok,Dock.Right);panel.Children.Add(ok);panel.Children.Add(entry);
        var popup=new Window{Owner=window,Width=460,SizeToContent=SizeToContent.Height,Title="Rename chat",WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
        ok.Click+=(s,e)=>popup.DialogResult=true;popup.Loaded+=(s,e)=>{entry.Focus();entry.SelectAll();};
        int g=generation;
        if(popup.ShowDialog()!=true||entry.Text.Trim()==""||entry.Text.Trim()==name||g!=generation)return;
        try{
            await Rpc("thread/name/set",new{threadId=id,name=entry.Text.Trim()});
            if(g!=generation)return;
            if(thread==id)Label("TitleText").Text=entry.Text.Trim();
            RefreshLibrary();
        }catch(Exception ex){if(g==generation)Alert(ex.Message);}
    }
    async void SetArchived(string id,bool archive){
        if(!ready||Locked||string.IsNullOrEmpty(id)||(id==thread&&(temporary||archive==archivedChat)))return;
        if(archive&&(IsActive(chats.FirstOrDefault(c=>c.Str("id")==id))||id==thread&&viewReason!=null)){
            Alert("This chat is currently unavailable. Refresh the list after it finishes.");return;
        }
        int g=generation;
        changing=true;Update();
        try{
            await Rpc(archive?"thread/archive":"thread/unarchive",new{threadId=id});
            if(g!=generation)return;
            if(id==thread){
                archivedChat=archive;attached=false;access=0;
            }
            // Keep unrelated chats and unsent attachments intact. A successful archive returns {}.
            if(archives!=archive)chats.RemoveAll(c=>c.Str("id")==id);
            ShowToast(archive?"Chat archived":"Chat restored",id,!archive);
            RefreshLibrary();
        }catch(Exception ex){
            if(g==generation){issue=ex.Message;Alert((archive?"Couldn’t archive the chat. ":"Couldn’t restore the chat. ")+ex.Message);}
        }finally{
            if(g==generation){changing=false;Update();if(id==thread&&!ViewOnly)Input.Focus();}
        }
    }
    async void OpenChat(Json c,bool retry=false){
        if(!ready||Locked)return;
        CloseDrawer();
        if(thread==c.Str("id")&&!retry){Input.Focus();return;}
        if(!CanLeave())return;
        bool archived=retry?archivedChat:archives;
        int g=generation;opening=true;NewState(c.Str("cwd")==""?Scratch:c.Str("cwd"));
        thread=c.Str("id");temporary=false;archivedChat=archived;Landing(false);Label("TitleText").Text=NameOf(c);
        Label("Activity").Text="Loading conversation…";DrawSidebar();
        try{
            var meta=await Rpc("thread/read",new{threadId=thread,includeTurns=false});
            if(g!=generation)return;
            var t=meta.Child("thread");
            if(t.Str("cwd")!="")folder=t.Str("cwd");
            SelectSavedModel(t);
            if(IsActive(t))viewReason="This chat is active in another session.";
            await Older(null);
            if(g!=generation)return;
            if(Messages.Children.Count==0)Notice("No messages in this thread.");
            History.ScrollToEnd();
        }catch(Exception ex){if(g==generation){Error(ex.Message);viewReason="This conversation couldn’t be loaded.";}}
        finally{if(g==generation){opening=false;Update();if(!ViewOnly)Input.Focus();}}
    }
    async Task Older(string cursor){
        string id=thread;int g=generation;Json page;
        try{page=await Rpc("thread/turns/list",new{threadId=id,cursor,limit=12,itemsView="full",sortDirection="desc"});}
        catch(Exception)when(cursor==null&&generation==g){
            var r=await Rpc("thread/read",new{threadId=id,includeTurns=true});
            if(g==generation&&thread==id)RenderTurns(r.Child("thread").Rows("turns"));return;
        }
        if(thread!=id||g!=generation)return;
        var rows=page.Rows("data").Reverse().ToList();
        int start=Messages.Children.Count;
        RenderTurns(rows);
        var next=page.Str("nextCursor");
        if(next!=""&&next!=cursor){
            var more=new Button{Content="Load earlier messages",HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,4,0,16)};
            more.Click+=async(s,e)=>{
                if(Locked)return;more.IsEnabled=false;double old=History.ExtentHeight;
                try{await Older(next);if(thread!=id)return;Messages.Children.Remove(more);History.UpdateLayout();History.ScrollToVerticalOffset(History.ExtentHeight-old);}
                catch(Exception ex){more.IsEnabled=true;Alert(ex.Message);}
            };Messages.Children.Insert(start,more);
        }
        if(start>0){
            var added=Messages.Children.Cast<UIElement>().Skip(start).ToArray();
            if(added.Length==0)return;
            Messages.Children.RemoveRange(start,added.Length);
            for(int i=0;i<added.Length;i++)Messages.Children.Insert(i,added[i]);
        }
    }
}
