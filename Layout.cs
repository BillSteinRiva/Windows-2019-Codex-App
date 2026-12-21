using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

public partial class Client {
    // Keep the user's wide-window choice separate from the temporary overlay.
    bool sidebar=true,narrow,drawer;
    bool RailVisible=>narrow?drawer:sidebar;
    int heightBand=-1;
    bool? compactWidth;
    const int MinZoom=60,MaxZoom=200,ZoomStep=10;
    int zoom=90,zoomLimit=MaxZoom,wheelDelta;
    int CurrentZoom=>Math.Min(zoom,zoomLimit);
    readonly ScaleTransform zoomScale=new ScaleTransform();
    readonly DispatcherTimer zoomTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(850)};
    bool zoomChanged;

    void InitLayout(){
        // Fit the first window only. Windows owns the frame during drags, Snap,
        // maximize and monitor changes, including when the work area changes.
        var area=SystemParameters.WorkArea;
        window.Width=Math.Min(window.Width,area.Width);
        window.Height=Math.Min(window.Height,area.Height);
        Get<DockPanel>("ZoomSurface").LayoutTransform=zoomScale;
        Get<Grid>("ZoomViewport").SizeChanged+=(s,e)=>FitZoom(e.NewSize);
        window.PreviewMouseWheel+=(s,e)=>{
            if(!updating&&ZoomWheel(e.Delta,Keyboard.Modifiers))e.Handled=true;
        };
        Click("ZoomOut",()=>StepZoom(-1));
        Click("ZoomIn",()=>StepZoom(1));
        Click("ZoomReset",()=>SetZoom(100));
        zoomTimer.Tick+=(s,e)=>FinishZoom();
        window.Closed+=(s,e)=>FinishZoom();
        ApplyZoom();
        Get<Grid>("MainSurface").SizeChanged+=(s,e)=>FitWorkspace(e.NewSize);
        Get<Border>("Shade").MouseLeftButtonDown+=(s,e)=>{CloseDrawer();e.Handled=true;Input.Focus();};
        History.ScrollChanged+=(s,e)=>{
            if(e.OriginalSource!=History||(e.ViewportWidthChange==0&&e.ViewportHeightChange==0))return;
            // Reflow can put the newest message below the fold. Only follow the
            // bottom if it was already visible before the viewport changed.
            double oldViewport=e.ViewportHeight-e.ViewportHeightChange;
            double oldBottom=e.ExtentHeight-e.ExtentHeightChange-oldViewport;
            if(oldViewport>0&&oldBottom-(e.VerticalOffset-e.VerticalChange)<=2&&History.ScrollableHeight>e.VerticalOffset)
                History.ScrollToBottom();
        };
    }

    bool ZoomWheel(int delta,ModifierKeys mods){
        if(mods!=ModifierKeys.Control){wheelDelta=0;return false;}
        // Precision wheels can send multiple small deltas for one notch.
        if(Math.Sign(delta)!=Math.Sign(wheelDelta))wheelDelta=0;
        wheelDelta+=delta;
        int steps=wheelDelta/Mouse.MouseWheelDeltaForOneLine;
        wheelDelta%=Mouse.MouseWheelDeltaForOneLine;
        if(steps!=0)StepZoom(steps);
        return true;
    }
    bool ZoomKey(Key key,ModifierKeys mods){
        if(mods!=ModifierKeys.Control && !(key==Key.OemPlus&&mods==(ModifierKeys.Control|ModifierKeys.Shift)))return false;
        switch(key){
            case Key.OemPlus:case Key.Add:StepZoom(1);break;
            case Key.OemMinus:case Key.Subtract:StepZoom(-1);break;
            case Key.D0:case Key.NumPad0:SetZoom(100);break;
            default:return false;
        }
        return true;
    }
    void FitZoom(Size size){
        // Limit the displayed scale in tight Snap layouts. Widening the window
        // restores the saved preference without changing the native frame.
        int limit=ZoomStep*(int)Math.Floor(Math.Min(size.Width/400,size.Height/300)*100/ZoomStep);
        limit=Math.Max(100,Math.Min(MaxZoom,limit));
        if(zoomLimit==limit)return;
        zoomLimit=limit;
        ApplyZoom();
    }
    void StepZoom(int steps){
        if(steps>0&&CurrentZoom==zoomLimit){
            ShowZoom(zoomLimit<MaxZoom?"  ·  Enlarge window to zoom in":"");
            return;
        }
        SetZoom(Math.Min(zoomLimit,CurrentZoom+steps*ZoomStep));
    }
    void SetZoom(int percent){
        int next=Math.Max(MinZoom,Math.Min(MaxZoom,percent));
        if(next!=zoom){
            zoom=next;
            zoomChanged=true;
            ApplyZoom();
        }
        ShowZoom("");
    }
    void ApplyZoom(){
        zoomScale.ScaleX=zoomScale.ScaleY=CurrentZoom/100.0;
        Btn("ZoomOut").IsEnabled=CurrentZoom>MinZoom;
        Btn("ZoomIn").IsEnabled=CurrentZoom<zoomLimit;
        Btn("ZoomReset").Content=CurrentZoom+"%";
    }
    void ShowZoom(string hint){
        Label("ZoomText").Text=CurrentZoom+"%"+hint;
        Show("ZoomNotice",!Modal||hint!="");
        zoomTimer.Stop();
        zoomTimer.Start();
    }
    void FinishZoom(){
        zoomTimer.Stop();
        Show("ZoomNotice",false);
        if(zoomChanged){zoomChanged=false;SaveSettings();}
    }

    void FitWorkspace(Size size){
        if(size.Width<=0||size.Height<=0)return;
        if(narrow!=(size.Width<800)){
            narrow=size.Width<800;
            drawer=false;
            ApplySidebar();
        }
        bool slim=size.Width<570;
        if(compactWidth!=slim){
            compactWidth=slim;
            Btn("Folder").MaxWidth=slim?126:235;
            Label("Welcome").FontSize=slim?23:30;
            Show("NotesSlot",!slim);
            var card=Get<Border>("SettingsCard");
            card.Margin=new Thickness(slim?8:24);
            card.Padding=new Thickness(slim?12:24);
        }

        // Change layout only at thresholds. Text and attachments scroll within
        // their own bounds rather than pushing the controls outside the window.
        int band=size.Height<280?0:size.Height<360?1:size.Height<520?2:3;
        if(heightBand==band)return;
        heightBand=band;
        bool shortWindow=band<=1;
        // Resetting MinLines to 1 can leave WPF's inner scroll viewer at two rows.
        Get<Grid>("DraftArea").MinHeight=shortWindow?0:Math.Ceiling(2*Input.FontFamily.LineSpacing*Input.FontSize);
        Input.MaxLines=band==3?6:band+1;
        History.Padding=shortWindow?new Thickness(14,2,14,2):new Thickness(26,12,26,4);
        // Share one row for New chat and Hide sidebar to leave room for chats.
        Show("RailTitle",!shortWindow);
        var newChat=Btn("New");
        Grid.SetRow(newChat,shortWindow?0:1);
        Grid.SetColumnSpan(newChat,shortWindow?1:2);
        newChat.Margin=new Thickness(0,shortWindow?0:14,0,0);
        Get<ScrollViewer>("AttachmentTray").MaxHeight=band==3?96:50;
        Get<Border>("Composer").Padding=shortWindow?new Thickness(7,5,7,5):new Thickness(10,12,10,9);
        Get<Grid>("ComposeArea").Margin=shortWindow?new Thickness(12,0,12,6):new Thickness(22,0,22,16);
        Get<DockPanel>("ChatHeader").Margin=shortWindow?new Thickness(9,2,10,2):new Thickness(17,11,18,7);
        Get<StackPanel>("Intro").Margin=new Thickness(0,0,0,band==3?22:10);
        FitIntro();
    }
    void FitIntro(){
        bool landing=History.Visibility==Visibility.Collapsed;
        Show("Intro",landing&&(!ready||heightBand>1));
        Show("Hint",!ready||heightBand!=2);
    }

    void Rail(bool show){
        if(narrow)drawer=show;
        else sidebar=show;
        ApplySidebar();
        if(drawer)Btn("HideRail").Focus();
    }
    void CloseDrawer(){if(drawer)Rail(false);}
    void ApplySidebar(){
        var panel=Get<Border>("RailPanel");
        bool show=RailVisible&&Get<Grid>("Setup").Visibility!=Visibility.Visible;
        Get<ColumnDefinition>("RailColumn").Width=new GridLength(show&&!narrow?panel.Width:0);
        Show("RailPanel",show);Show("Shade",show&&narrow);
        Show("Expand",!show);Show("QuickNew",!show);
    }
}
