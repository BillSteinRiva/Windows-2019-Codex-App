using System;
using System.Windows;
using System.Windows.Controls;

public partial class Client {
    // Keep the user's wide-window choice separate from the temporary overlay.
    bool sidebar=true,narrow,drawer;
    bool RailVisible=>narrow?drawer:sidebar;
    int heightBand=-1;
    bool? compactWidth;

    void InitLayout(){
        // Fit the first window only. Windows owns the frame during drags, Snap,
        // maximize and monitor changes, including when the work area changes.
        var area=SystemParameters.WorkArea;
        window.Width=Math.Min(window.Width,area.Width);
        window.Height=Math.Min(window.Height,area.Height);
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
