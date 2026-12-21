# Run with Windows PowerShell 5.1 -STA after build.ps1. Never show the window
# or start the CLI. Sizes below are the space inside the native window frame.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework
$binary=(Resolve-Path "$PSScriptRoot\..\release\Windows-2019-Codex-App.exe").Path
$client=[Reflection.Assembly]::LoadFile($binary).GetType('Client',$true)
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$dir=Join-Path ([IO.Path]::GetTempPath()) ("Codex-resize-"+[guid]::NewGuid().ToString('N'))
function Invoke-Action($name,[object[]]$values){$client.GetMethod($name,$flags).Invoke($app,$values)}
function Find-Control($name){$window.FindName($name)}
function Set-Viewport($w,$h){
    # The first layout raises SizeChanged, then WPF measures the compact controls.
    foreach($pass in 1..2){
        $root.Measure([Windows.Size]::new($w,$h))
        $root.Arrange([Windows.Rect]::new(0,0,$w,$h))
        $root.UpdateLayout()
    }
    if($root.ActualWidth -gt $w -or $root.ActualHeight -gt $h){throw "Root overflow at $w x $h"}
}
function Assert-OnScreen($name){
    $el=Find-Control $name
    $bounds=$el.TransformToAncestor($root).TransformBounds([Windows.Rect]::new($el.RenderSize))
    $visible=$bounds
    $visible.Intersect([Windows.Rect]::new($root.RenderSize))
    for($p=$el;$p -ne $root;$p=[Windows.Media.VisualTreeHelper]::GetParent($p)){
        if($p.Visibility -ne 'Visible'){throw "$name hidden at $($root.RenderSize)"}
        $clip=[Windows.Media.VisualTreeHelper]::GetClip($p)
        if($clip){$visible.Intersect($p.TransformToAncestor($root).TransformBounds($clip.Bounds))}
    }
    if($visible.Width -lt 20 -or $visible.Height -lt 16 -or
        $visible.Width -lt $bounds.Width-1 -or $visible.Height -lt $bounds.Height-1){
        throw "$name clipped at $($root.RenderSize) ($visible of $bounds)"
    }
}
try{
    $app=$client.GetConstructor($flags,$null,[type[]]@([string]),$null).Invoke(@("$dir"))
    $window=$client.GetField('window',$flags).GetValue($app)
    $root=$window.Content
    if($window.MinWidth -gt 420 -or $window.MinHeight -gt 340 -or
        ![double]::IsPositiveInfinity($window.MaxWidth) -or ![double]::IsPositiveInfinity($window.MaxHeight)){
        throw 'Window limits prevent snapping or resizing across screens'
    }
    $client.GetField('ready',$flags).SetValue($app,$true)
    Invoke-Action SetAccess @(1)
    Invoke-Action Landing @($true)
    $draft=("Several lines of a synthetic draft for testing resize. "+[char]10)*10
    (Find-Control Input).Text=$draft
    (Find-Control ModelName).Text='A very long example model name that will need trimming'
    (Find-Control Effort).Content='Extra high'
    foreach($i in 1..8){
        $item=[Windows.Controls.Border]::new()
        $item.Width=170
        $item.Height=48
        [void](Find-Control Attachments).Children.Add($item)
    }
    foreach($banner in 'Collapsed','Visible'){
        (Find-Control UpdateBanner).Visibility=$banner
        (Find-Control UpdateTitle).Text='Update available for this app'
        foreach($size in (1160,740),(800,520),(799,519),(714,471),(620,430),(570,360),
                          (569,359),(404,301),(500,390),(799,600),(800,480),(1240,740)){
            Set-Viewport @size
            foreach($name in 'Input','Send','Attach','Model','Effort','Access','Temp','Folder'){Assert-OnScreen $name}
            if($banner -eq 'Visible'){Assert-OnScreen InstallUpdate}
            if((Find-Control Input).Text -cne $draft){throw 'Draft changed during resize'}
            if($size[0] -lt 800){
                Assert-OnScreen Expand
                if((Find-Control Workspace).ActualWidth -ne $size[0]){throw 'Narrow sidebar reserved space'}
            }else{Assert-OnScreen SidebarScroll}
        }
    }
    Invoke-Action Rail @($false)
    Set-Viewport 404 301
    Invoke-Action Rail @($true)
    Set-Viewport 404 301
    foreach($name in 'HideRail','SidebarScroll','New','Settings','Shade'){Assert-OnScreen $name}
    if((Find-Control Workspace).ActualWidth -ne 404){throw 'Overlay displaced chat'}
    Invoke-Action CloseDrawer
    Invoke-Action Landing @($false)
    Set-Viewport 404 301
    if((Find-Control History).ActualHeight -lt 34){throw 'Banner and draft crowded out the conversation'}
    Set-Viewport 1060 640
    Assert-OnScreen Expand
    if((Find-Control RailPanel).Visibility -ne 'Collapsed'){throw 'Lost manual sidebar choice'}
    (Find-Control UpdateBanner).Visibility='Collapsed'
    Invoke-Action Answer @(('Sample text for chat reflow. '*180))
    Set-Viewport 950 660
    $history=Find-Control History
    $history.ScrollToBottom()
    Set-Viewport 950 660
    Set-Viewport 480 380
    if($history.ScrollableHeight -le 0 -or $history.ScrollableHeight-$history.VerticalOffset -gt 2){throw 'Lost bottom of chat'}
    $history.ScrollToTop()
    Set-Viewport 480 380
    Set-Viewport 950 660
    if($history.VerticalOffset -gt 2){throw 'Interrupted reading older messages'}
    Invoke-Action Settings
    Set-Viewport 404 301
    foreach($name in 'Done','UpdateAction','CheckOnLaunch'){Assert-OnScreen $name}
    if($window.IsLoaded){throw 'Unexpected window startup'}
    'PASS: resize thresholds, snap layouts, draft and controls, sidebar, chat scroll and settings.'
}finally{
    $scratch=Join-Path $dir 'Scratch'
    if(Test-Path -LiteralPath $scratch){[IO.Directory]::Delete($scratch)}
    if(Test-Path -LiteralPath $dir){[IO.Directory]::Delete($dir)}
}
