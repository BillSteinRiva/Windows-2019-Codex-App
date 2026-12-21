using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Json=System.Collections.Generic.Dictionary<string,object>;

public partial class Client {
    string activeItem;
    TextBox stream;
    bool hasError;
    void Notice(string message){
        var note=Text(message,"Muted");note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,7,0,10);
        Messages.Children.Add(note);
    }
    void Error(string message){
        var t=Selectable(message);t.Foreground=BrushOf(dark?"#FF928D":"#B73830");t.Margin=new Thickness(0,8,0,15);
        Messages.Children.Add(t);History.ScrollToEnd();
    }
    TextBox Selectable(string content){
        return new TextBox{Text=content,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontSize=15,Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=Brushes.Transparent};
    }
    static Image Thumbnail(byte[] bytes,int width){
        var bitmap=new BitmapImage();
        bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=width;
        using(var memory=new System.IO.MemoryStream(bytes)){bitmap.StreamSource=memory;bitmap.EndInit();bitmap.Freeze();}
        return new Image{Source=bitmap,MaxHeight=120,MaxWidth=160,Margin=new Thickness(4),Stretch=Stretch.Uniform};
    }
    void UserMessage(string text,IEnumerable<string> names, IEnumerable<byte[]> pictures=null){
        var stack=new StackPanel();
        if(pictures!=null){
            var strip=new WrapPanel{MaxWidth=480};
            foreach(var bytes in pictures.Take(12)){
                try{strip.Children.Add(Thumbnail(bytes,200));}catch(Exception){}
            }
            if(strip.Children.Count>0)stack.Children.Add(strip);
        }
        foreach(var name in names){var file=Text("▧  "+name,"Muted");file.Margin=new Thickness(1,0,0,5);stack.Children.Add(file);}
        if(!string.IsNullOrEmpty(text))stack.Children.Add(Selectable(text));
        var bubble=new Border{Child=stack,HorizontalAlignment=HorizontalAlignment.Right,MaxWidth=600,Margin=new Thickness(30,10,0,20),Padding=new Thickness(15,10,15,11),CornerRadius=new CornerRadius(16)};
        bubble.SetResourceReference(Border.BackgroundProperty,"Card");Messages.Children.Add(bubble);
        if(busy||!opening)History.ScrollToEnd();
    }
    Button CopyButton(string text){
        Button copy=null;
        copy=Small("\uE8C8","Copy",()=>{try{Clipboard.SetText(text);copy.Content="\uE73E";}catch(Exception ex){Alert(ex.Message);}});
        copy.HorizontalAlignment=HorizontalAlignment.Left;copy.SetResourceReference(Button.ForegroundProperty,"Muted");return copy;
    }
    void Answer(string value){
        var body=new StackPanel{Margin=new Thickness(0,2,0,14)};
        var parts=Regex.Split(value,@"(?m)^\x60{3}[^\r\n]*\r?\n?");
        for(int i=0;i<parts.Length;i++){
            string text=parts[i].TrimEnd('\n','\r');
            if(text=="")continue;
            if(i%2==1){
                var code=Selectable(text);code.FontFamily=new FontFamily("Consolas");code.FontSize=14;
                var dock=new DockPanel();var copy=CopyButton(text);DockPanel.SetDock(copy,Dock.Top);copy.HorizontalAlignment=HorizontalAlignment.Right;
                dock.Children.Add(copy);dock.Children.Add(code);
                var block=new Border{Child=dock,Padding=new Thickness(12,4,12,13),CornerRadius=new CornerRadius(10),Margin=new Thickness(0,6,0,9)};
                block.SetResourceReference(Border.BackgroundProperty,"Card");body.Children.Add(block);continue;
            }
            var doc=new FlowDocument{PagePadding=new Thickness(0),FontFamily=new FontFamily("Segoe UI"),FontSize=15,LineHeight=23};
            foreach(string line in text.Replace("\r","").Split('\n')){
                var paragraph=new Paragraph{Margin=new Thickness(0,0,0,2)};
                if(line.Length==0){paragraph.LineHeight=6;paragraph.FontSize=5;}
                if(Regex.IsMatch(line,@"^#{1,5} ")){paragraph.FontSize=18;paragraph.FontWeight=FontWeights.SemiBold;paragraph.Margin=new Thickness(0,7,0,4);}
                string content=Regex.Replace(Regex.Replace(line,@"^#{1,5} ",""),@"^[-*] ","•  ");
                foreach(var piece in Regex.Split(content,@"(\*\*[^*]+\*\*|\x60[^\x60]+\x60)")){
                    if(piece.Length>4&&piece.StartsWith("**")&&piece.EndsWith("**"))paragraph.Inlines.Add(new Bold(new Run(piece.Substring(2,piece.Length-4))));
                    else if(piece.Length>2&&piece[0]==96&&piece.Last()==96){
                        var run=new Run(piece.Substring(1,piece.Length-2)){FontFamily=new FontFamily("Consolas")};
                        run.SetResourceReference(Run.BackgroundProperty,"Card");paragraph.Inlines.Add(run);
                    }else paragraph.Inlines.Add(new Run(piece));
                }
                doc.Blocks.Add(paragraph);
            }
            var box=new RichTextBox(doc){IsReadOnly=true,IsDocumentEnabled=false,BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
            box.SetResourceReference(RichTextBox.ForegroundProperty,"Ink");body.Children.Add(box);
        }
        body.Children.Add(CopyButton(value));Messages.Children.Add(body);
    }
    void Tool(Json item){
        var type=item.Str("type");
        string title=type=="commandExecution"?item.Str("command"):type=="fileChange"?string.Join(", ",item.Rows("changes").Select(c=>c.Str("path"))):item.Str("tool");
        var label=Text((type=="commandExecution"?"Ran  ":type=="fileChange"?"Files  ":"Tool  ")+Short(title,100),"Muted",12);
        string output=type=="fileChange"?string.Join("\n",item.Rows("changes").Select(c=>c.Str("diff"))):item.Str("aggregatedOutput");
        var details=Selectable(title+(output!=""?"\n\n"+output:""));details.FontFamily=new FontFamily("Consolas");details.FontSize=12;
        details.MaxHeight=260;details.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        var exp=new Expander{Header=label,Content=details,Margin=new Thickness(0,4,0,6)};
        exp.SetResourceReference(Expander.ForegroundProperty,"Muted");Messages.Children.Add(exp);
    }
    void RenderTurns(IEnumerable<Json> turns){
        foreach(var t in turns){
            foreach(var item in t.Rows("items")){
                switch(item.Str("type")){
                    case "userMessage":
                        var input=item.Rows("content");
                        string prompt=string.Join("\n",input.Where(x=>x.Str("type")=="text").Select(x=>x.Str("text")));
                        var names=input.Where(x=>x.Str("type")=="image"||x.Str("type")=="localImage").Select(x=>"Image").ToList();
                        int cut=prompt.IndexOf("\n\n--- Attached text:",StringComparison.Ordinal);
                        if(cut>=0){names.Add("Attached text");prompt=prompt.Substring(0,cut);}
                        var images=new List<byte[]>();
                        foreach(var picture in input.Where(x=>x.Str("type")=="image").Take(12)){
                            var url=picture.Str("url");
                            if(!url.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase)||url.Length>12000000)continue;
                            int start=url.IndexOf(";base64,",StringComparison.OrdinalIgnoreCase);
                            if(start>0){try{images.Add(Convert.FromBase64String(url.Substring(start+8)));}catch(FormatException){}}
                        }
                        UserMessage(prompt,names,images);break;
                    case "agentMessage":Answer(item.Str("text"));break;
                    case "commandExecution":case "fileChange":case "mcpToolCall":Tool(item);break;
                }
            }
            if(t.Str("status")=="failed")Error(t.Child("error").Str("message"));
        }
    }
    void Event(string method,Json p){
        var item=p.Child("item");var type=item.Str("type");
        bool bottom=History.ScrollableHeight-History.VerticalOffset<55;
        switch(method){
            case "item/agentMessage/delta":
                if(stream==null||activeItem!=p.Str("itemId")){
                    stream=Selectable("");Messages.Children.Add(stream);activeItem=p.Str("itemId");
                }
                stream.AppendText(p.Str("delta"));Label("Activity").Text="Responding…";break;
            case "item/started":
                if(!stopping)Label("Activity").Text=type=="commandExecution"?"Running a command…":type=="fileChange"?"Editing files…":type=="mcpToolCall"?"Using "+item.Str("tool")+"…":"Working…";
                break;
            case "item/completed":
                if(type=="agentMessage"){
                    if(stream!=null&&activeItem==item.Str("id")){Messages.Children.Remove(stream);stream=null;}
                    Answer(item.Str("text"));
                }else if(type=="commandExecution"||type=="fileChange"||type=="mcpToolCall")Tool(item);
                break;
            case "error":
                if(!true.Equals(p.Get("willRetry"))&&!hasError){issue=p.Child("error").Str("message");Error(issue);hasError=true;}
                break;
            case "turn/completed":
                var t=p.Child("turn");if(turn!=null&&turn!=t.Str("id"))return;
                Finish(t.Str("status"),t.Child("error").Str("message"));break;
            default:return;
        }
        if(bottom)History.ScrollToEnd();
    }
    void Finish(string status,string error=""){
        timeout.Stop();
        if(!hasError&&(status=="failed"||error!="")){issue=error==""?"Turn failed.":error;Error(issue);}
        if(status=="interrupted")Notice("Stopped");
        busy=stopping=false;turn=null;stage=status;Update();Input.Focus();
        if(!temporary)RefreshLibrary();
    }
}
