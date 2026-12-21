using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Text;
using System.Xml;
using System.IO.Compression;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

public partial class Client {
    readonly List<Json> models=new List<Json>();
    string preferred,preferredEffort,model,effort;
    int access;
    readonly string[] Modes={"Read-only","Workspace write","Full access"};
    readonly string[] Sandboxes={"read-only","workspace-write","danger-full-access"};
    readonly string[] Policies={"readOnly","workspaceWrite","dangerFullAccess"};
    string Approval=>access==1?"on-request":"never";
    Json Chosen=>models.FirstOrDefault(m=>m.Str("model")==model);
    class Attachment{
        public string name,path,mime;
        public byte[] image;
        public string content;
    }
    readonly List<Attachment> files=new List<Attachment>();
    const int MaxFiles=12,MaxImageBytes=8*1024*1024,MaxTextBytes=128*1024;
    int ImageBudget=>MaxImageBytes-files.Sum(f=>f.image?.Length??0);
    static byte[] ClipboardPng(BitmapSource source,int budget){
        if(source==null||(long)source.PixelWidth*source.PixelHeight>16777216)
            throw new IOException("Paste an image of up to 16 megapixels.");
        var encoder=new PngBitmapEncoder();
        // Clipboard images only need the bitmap, not source metadata or a thumbnail.
        encoder.Frames.Add(BitmapFrame.Create(source,null,null,null));
        using(var ms=new MemoryStream()){
            encoder.Save(ms);
            if(ms.Length>budget)throw new IOException("Images are limited to 8 MiB per message.");
            return ms.ToArray();
        }
    }
    void InitComposer(){
        Input.TextChanged+=(s,e)=>Update();
        Input.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Up&&Keyboard.Modifiers==ModifierKeys.None&&Input.Text.Length==0&&!string.IsNullOrEmpty(lastPrompt)){
                e.Handled=true;Input.Text=lastPrompt;Input.CaretIndex=lastPrompt.Length;return;
            }
            if(e.Key==Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){
                e.Handled=true;if(!Locked&&!Modal)Send(Input.Text);
            }
            if(e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.Control){
                try{
                    if(Clipboard.ContainsFileDropList()){e.Handled=true;AddFiles(Clipboard.GetFileDropList().Cast<string>());}
                    else if(Clipboard.ContainsImage()){
                        e.Handled=true;
                        if(files.Count>=MaxFiles)throw new IOException("Attach up to 12 files per message.");
                        Add(new Attachment{name="Clipboard "+(files.Count+1)+".png",mime="image/png",image=ClipboardPng(Clipboard.GetImage(),ImageBudget)});
                    }
                }catch(Exception ex){Alert(ex.Message);}
            }
        };
        window.PreviewDragOver+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=Input.IsEnabled&&!Modal?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}};
        window.PreviewDrop+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Handled=true;if(Input.IsEnabled&&!Modal)AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));}};
        Click("Attach",PickFiles);
        Click("Send",()=>{if(busy)Stop();else Send(Input.Text);});
        Click("Ping",CheckCli);
        Click("Model",ModelMenu);Click("Effort",EffortMenu);
        Click("Access",()=>Menu(Btn("Access"),new[]{
            Option("Read-only",()=>SetAccess(0),access==0),
            Option("Workspace write · ask before escalation",()=>SetAccess(1),access==1),
            Option("Full access…",()=>SetAccess(2),access==2)}));
        Click("Temp",()=>Menu(Btn("Temp"),new[]{
            Option("Save to local Codex history",()=>{temporary=false;Landing(true);},!temporary),
            Option("Temporary chat",()=>{temporary=true;Landing(true);},temporary)}));
    }
    void SetAccess(int value){
        if(Locked||value==access)return;
        if(value==2&&!Confirm("Allow unrestricted commands, file changes outside this folder and network access without prompts for this chat?\n\n"+folder+"\n\nOnly continue if you trust this workspace."))return;
        access=value;Update();
    }
    async void LoadModels(){
        int g=generation;
        try{
            var all=await Pages("model/list",new Json{{"limit",80},{"includeHidden",false}});
            if(g!=generation)return;
            models.Clear();models.AddRange(all.Where(m=>m.Str("model")!=""&&!true.Equals(m.Get("hidden"))));
            if(models.Count==0)throw new Exception("No picker models returned by CLI.");
            var selected=models.FirstOrDefault(m=>m.Str("model")==preferred)??models.FirstOrDefault(m=>true.Equals(m.Get("isDefault")))??models[0];
            ChooseModel(selected,preferredEffort,false);
        }catch(Exception ex){if(g==generation){issue=ex.Message;model=effort=null;SetPickerLabels();}}
    }
    void SelectSavedModel(Json t){
        var m=models.FirstOrDefault(x=>x.Str("model")==t.Str("model"));
        if(m!=null)ChooseModel(m,t.Str("reasoningEffort"),false);
    }
    void ChooseModel(Json m,string reasoning,bool save){
        model=m.Str("model");
        effort=m.Rows("supportedReasoningEfforts").Any(e=>e.Str("reasoningEffort")==reasoning)?reasoning:m.Str("defaultReasoningEffort");
        if(effort=="")effort=null;
        if(save){preferred=model;preferredEffort=effort;SaveSettings();}
        SetPickerLabels();
    }
    string ModelName(Json m)=>m.Str("displayName")!=""?m.Str("displayName"):m.Str("model");
    void SetPickerLabels(){
        string name=Chosen==null?"CLI default":ModelName(Chosen);
        Btn("Model").Content=Short(name,23)+"  ⌄";Btn("Model").ToolTip=model??"Choose model";
        Btn("Effort").Content=(effort=="xhigh"?"Extra high":Cap(effort??"auto"))+"  ⌄";
        Btn("Effort").ToolTip="Reasoning effort";
    }
    void ModelMenu(){
        var items=models.Select(m=>Option(ModelName(m),()=>ChooseModel(m,effort,true),m.Str("model")==model)).ToList();
        if(items.Count>0)items.Add(null);items.Add(Option("Refresh available models",LoadModels));
        Menu(Btn("Model"),items);
    }
    void EffortMenu(){
        var opts=Chosen.Rows("supportedReasoningEfforts").Select(x=>x.Str("reasoningEffort")).Select(v=>Option(v=="xhigh"?"Extra high":Cap(v),()=>ChooseModel(Chosen,v,true),v==effort)).ToList();
        if(opts.Count==0)opts.Add(Option("CLI default",null));Menu(Btn("Effort"),opts);
    }
    void PickFiles(){
        if(!Input.IsEnabled||Modal||Locked)return;
        var pick=new Microsoft.Win32.OpenFileDialog{Title="Add photos and files",Multiselect=true,DereferenceLinks=false,Filter="All files|*.*|Images|*.jpg;*.jpeg;*.png;*.webp;*.gif|Text files|*.txt;*.md;*.log;*.csv;*.json;*.xml;*.cs"};
        if(pick.ShowDialog(window)==true)AddFiles(pick.FileNames);
    }
    // Read document text only. Never resolve links, embedded objects or macros.
    static string OfficeText(Stream fs,string ext){
        try{
            using(var zip=new ZipArchive(fs,ZipArchiveMode.Read)){
                var parts=zip.Entries.Where(e=>ext==".docx"?e.FullName.Replace('\\','/')=="word/document.xml":
                    System.Text.RegularExpressions.Regex.IsMatch(e.FullName.Replace('\\','/'),@"^ppt/slides/slide[0-9]+\.xml$"))
                    .OrderBy(e=>e.FullName.Length).ThenBy(e=>e.FullName).ToList();
                if(parts.Count==0||parts.Count>150||parts.Sum(e=>e.Length)>8000000)return null;
                var text=new StringBuilder();
                var options=new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=8000000};
                foreach(var entry in parts){
                    using(var stream=entry.Open())
                    using(var reader=XmlReader.Create(stream,options)){
                        while(reader.Read()){
                            if(reader.NodeType==XmlNodeType.Element&&reader.LocalName=="t")text.Append(reader.ReadString());
                            if(reader.NodeType==XmlNodeType.EndElement&&reader.LocalName=="p")text.AppendLine();
                            if(text.Length>MaxTextBytes)return null;
                        }
                    }
                }
                return string.IsNullOrWhiteSpace(text.ToString())?null:text.ToString();
            }
        }catch(InvalidDataException){return null;}catch(XmlException){return null;}
    }
    // Reject network and device paths before querying the file system. Inspect each
    // parent before descending so a directory link cannot silently redirect a read.
    static FileInfo LocalAttachment(string path){
        const string local="Choose a local file. Network paths, links, offline files and alternate streams aren't supported.";
        if(!Bridge.LocalPath(path))throw new IOException(local);
        var info=new FileInfo(path);
        string root=Path.GetPathRoot(info.FullName);
        string entry=root;
        foreach(var part in info.FullName.Substring(root.Length).Split('\\')){
            entry=Path.Combine(entry,part);
            if((File.GetAttributes(entry)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)throw new IOException(local);
        }
        if(!info.Exists)throw new IOException("Choose an existing file.");
        return info;
    }
    static Attachment ReadAttachment(string path,int budget){
        var info=LocalAttachment(path);
        var a=new Attachment{name=info.Name,path=info.FullName};
        string ext=info.Extension.ToLowerInvariant();
        bool image=new[]{".jpg",".jpeg",".png",".webp",".gif"}.Contains(ext);
        bool office=ext==".docx"||ext==".pptx";
        bool plain=new[]{".txt",".md",".log",".cs",".json",".js",".ts",".tsx",".jsx",".xml",".yml",".yaml",".html",".css",".ps1",".sql",".py",".csv",".rs",".go",".java",".ini",".toml",".sh",".cpp",".h",".c",".vb",".xaml",".tsv",".rb",".php"}.Contains(ext);
        if(!image&&!office&&!plain)return a;
        // Check size on the same read-only handle used for the snapshot.
        using(var fs=info.OpenRead()){
            if(image){
                if(fs.Length==0||fs.Length>budget)throw new IOException("Images must be nonempty and total up to 8 MiB per message.");
                a.mime="image/"+(ext==".jpg"?"jpeg":ext.Substring(1));
                using(var reader=new BinaryReader(fs))a.image=reader.ReadBytes((int)fs.Length);
            }else if(office&&fs.Length<=16*1024*1024){
                a.content=OfficeText(fs,ext);
            }else if(plain&&fs.Length<=MaxTextBytes){
                try{
                    using(var reader=new StreamReader(fs,new UTF8Encoding(false,true))){
                        var text=reader.ReadToEnd();
                        if(!text.Contains("\0"))a.content=text;
                    }
                }catch(DecoderFallbackException){}
            }
        }
        return a;
    }
    void AddFiles(IEnumerable<string> paths){
        foreach(var path in paths){
            try{
                if(files.Any(f=>Same(f.path,path)))continue;
                if(files.Count>=MaxFiles){Alert("Attach up to 12 files per message.");break;}
                Add(ReadAttachment(path,ImageBudget));
            }catch(Exception ex){Alert("Couldn’t attach file.\n"+ex.Message);}
        }
    }
    void Add(Attachment file){
        if(files.Count>=MaxFiles)throw new IOException("Attach up to 12 files per message.");
        if((file.image?.Length??0)>ImageBudget)throw new IOException("Images are limited to 8 MiB per message.");
        if(files.Sum(f=>f.content?.Length??0)+(file.content?.Length??0)>200000)throw new IOException("Please split large text attachments across messages.");
        files.Add(file);DrawFiles();Update();Input.Focus();
    }
    void DrawFiles(){
        var tray=Get<WrapPanel>("Attachments");tray.Children.Clear();
        foreach(var a in files){
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            if(a.image!=null){
                try{
                    var image=Thumbnail(a.image,64);image.Width=32;image.Height=32;row.Children.Add(image);
                }catch(Exception){}
            }
            var note=new StackPanel{VerticalAlignment=VerticalAlignment.Center,MaxWidth=145};
            note.Children.Add(Text(a.name));note.Children.Add(Text(a.image!=null?(a.path==null?"Clipboard image":"Original image"):a.content!=null?"Text included":"Local path only","Muted",11));
            row.Children.Add(note);row.Children.Add(Small("\uE711","Remove attachment",()=>{if(!busy){files.Remove(a);DrawFiles();Update();}}));
            var card=new Border{Child=row,CornerRadius=new CornerRadius(9),Padding=new Thickness(8,3,2,3),Margin=new Thickness(3,0,3,9),ToolTip=a.path??a.name};
            card.SetResourceReference(Border.BackgroundProperty,"Card");tray.Children.Add(card);
        }
    }
    string AttachmentNotice(){
        var images=files.Where(a=>a.image!=null&&a.path!=null).Select(a=>a.name).ToList();
        var paths=files.Where(a=>a.image==null&&a.content==null).Select(a=>a.path).ToList();
        var notice=new StringBuilder();
        if(images.Count>0)notice.Append("\n\nThese original images may include location or other hidden metadata.\n"+string.Join("\n",images));
        if(paths.Count>0)notice.Append("\n\nThese full local paths will be included in the prompt. Codex tools may read the files.\n"+string.Join("\n",paths));
        return notice.ToString();
    }
    object[] BuildInput(string text){
        var parts=new List<object>();
        var prompt=new StringBuilder(text);
        foreach(var a in files){
            if(a.image!=null){
                var modalities=Chosen.Get("inputModalities") as IEnumerable;
                if(modalities!=null&&!modalities.Cast<object>().Contains("image"))throw new Exception("Select a model with image support.");
                parts.Add(new {type="image",url="data:"+a.mime+";base64,"+Convert.ToBase64String(a.image)});
            }else if(a.content!=null)prompt.Append("\n\n--- Attached text: "+a.name+" ---\n"+a.content+"\n--- End attachment ---");
            else prompt.Append("\n\nLocal file reference (read with available tools if needed): "+a.path);
        }
        parts.Insert(0,new {type="text",text=prompt.ToString(),text_elements=new object[0]});
        return parts.ToArray();
    }
    async Task AttachThread(){
        if(attached)return;
        if(!Bridge.LocalPath(folder)||!Directory.Exists(folder))throw new IOException("Choose an available local workspace.");
        var args=new Json{{"cwd",folder},{"approvalPolicy",Approval},{"sandbox",Sandboxes[access]}};
        if(access==1)args["approvalsReviewer"]="user";
        if(model!=null)args["model"]=model;
        bool fresh=thread==null;
        if(fresh){
            args["ephemeral"]=temporary;
            projectId=projects.FirstOrDefault(p=>Roots(p).Any(f=>Same(f,folder))).Str("id");
            if(projectId!="")args["projectId"]=projectId;
        }else{args["threadId"]=thread;args["excludeTurns"]=true;}
        var r=await Rpc(fresh?"thread/start":"thread/resume",args);
        string id=r.Child("thread").Str("id");
        if(id==""||(!fresh&&id!=thread))throw new Exception("CLI returned an unexpected chat ID.");
        if(temporary&&!true.Equals(r.Child("thread").Get("ephemeral")))
            throw new Exception("Codex did not confirm a temporary chat. Your message was not sent.");
        if(r.Child("sandbox").Str("type")!=Policies[access]||r.Str("approvalPolicy")!=Approval)
            throw new Exception("The CLI did not confirm the selected access level. Check the CLI version and workspace policies.");
        if(access!=2&&true.Equals(r.Child("sandbox").Get("networkAccess")))throw new Exception("The CLI granted network access outside the requested sandbox policy. Your message was not sent.");
        if(access==1&&r.Str("approvalsReviewer")!="user")throw new Exception("The CLI could not route approvals to you.");
        if(r.Str("cwd")!=""&&!Same(r.Str("cwd"),folder))throw new Exception("The CLI selected a different working folder. Check your workspace.");
        thread=id;attached=true;
    }
    async void Send(string text){
        if(!ready||Locked||Modal||ViewOnly||(string.IsNullOrWhiteSpace(text)&&files.Count==0))return;
        var notice=AttachmentNotice();
        if(notice.Length>0&&!Confirm("Share these attachments with Codex?"+notice))return;
        text=string.IsNullOrWhiteSpace(text)?"Review the attached files.":text.Trim();
        int g=generation;
        try{
            var input=BuildInput(text);
            opening=true;stage="opening chat";Label("Activity").Text="Opening chat…";Update();
            await AttachThread();
            if(g!=generation)return;
            var policy=new Json{{"type",Policies[access]}};
            if(access!=2)policy["networkAccess"]=false;
            if(access==1){policy["writableRoots"]=new[]{folder};policy["excludeSlashTmp"]=true;policy["excludeTmpdirEnvVar"]=true;}
            var args=new Json{{"threadId",thread},{"input",input},{"approvalPolicy",Approval},{"sandboxPolicy",policy},{"cwd",folder}};
            if(access==1)args["approvalsReviewer"]="user";
            if(model!=null)args["model"]=model;
            if(!string.IsNullOrEmpty(effort))args["effort"]=effort;
            if(Messages.Children.Count==0){Landing(false);Label("TitleText").Text=Short(text,80);}
            UserMessage(text,files.Select(f=>f.name),files.Where(f=>f.image!=null).Select(f=>f.image));
            History.ScrollToEnd();
            activeItem=turn=null;stream=null;hasError=stopping=opening=false;busy=true;
            stage="turn/start";Label("Activity").Text="Thinking…";Update();Arm(90);
            var r=await Rpc("turn/start",args);
            if(g!=generation||!busy)return;
            lastPrompt=text;ClearDraft();
            turn=r.Child("turn").Str("id");
            if(turn=="")throw new Exception("The CLI did not return a turn ID.");
            stage="working";Arm(stopping?15:480);
            if(stopping)Interrupt();
        }catch(Exception ex){
            if(g!=generation)return;
            opening=false;issue=ex.Message;
            if(busy){Finish("failed",ex.Message);}
            else{stage="error";Update();Alert(ex.Message);}
        }
    }
    void Stop(){
        if(stopping||!busy)return;
        stopping=true;Label("Activity").Text="Stopping…";Update();Arm(15);
        if(turn!=null)Interrupt();
    }
    async void Interrupt(){
        int g=generation;
        try{await Rpc("turn/interrupt",new{threadId=thread,turnId=turn},15);}
        catch(Exception ex){if(g==generation&&stopping)Fail(ex.Message);}
    }
    void ServerRequest(object id,string method,Json p){
        object result=null;
        if(method=="item/commandExecution/requestApproval"||method=="item/fileChange/requestApproval"){
            bool command=method.Contains("commandExecution");
            string detail=command?p.Str("command"):p.Str("grantRoot");
            if(string.IsNullOrEmpty(detail)&&!command)detail=p.Str("reason");
            bool accept=false;
            if(busy&&!stopping&&access==1&&p.Str("threadId")==thread&&p.Str("turnId")!=""&&p.Str("turnId")==turn&&detail.Length>0&&detail.Length<=1500){
                timeout.Stop();
                accept=Confirm((command?"Allow this command once?":"Allow this file change once?")+"\n\n"+detail+"\n\n"+p.Str("reason")+"\n"+p.Str("cwd"));
                if(busy)Arm(480);else accept=false;
            }
            result=new {decision=accept?"accept":"decline"};
        }else if(method=="item/permissions/requestApproval")result=new {permissions=new {},scope="turn"};
        if(result!=null)bridge?.Write(new {id,result});
        else bridge?.Write(new {id,error=new {code=-32601,message="Unsupported request in Windows 2019 - Codex App"}});
    }
}
