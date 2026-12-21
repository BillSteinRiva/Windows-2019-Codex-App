# Windows PowerShell 5.1 -STA, after build.ps1. Uses only a disposable local profile.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Web.Extensions
$binary=(Resolve-Path "$PSScriptRoot\..\release\Windows-2019-Codex-App.exe").Path
$asm=[Reflection.Assembly]::LoadFile($binary)
$flags=[Reflection.BindingFlags]'Static,Instance,NonPublic'
$client=$asm.GetType('Client',$true)
$bridge=$asm.GetType('Bridge',$true)
$github=$asm.GetType('PrivateGitHub',$true)
$profileDir=New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("Windows2019CodexApp-test-"+[guid]::NewGuid().ToString('N')))
$prefs=Join-Path $profileDir.FullName 'preferences.json'
$ctor=$client.GetConstructor($flags,$null,[type[]]@([string]),$null)
function New-TestClient { $ctor.Invoke(@($profileDir.FullName)) }
function Read-Field($name){ return ,$client.GetField($name,$flags).GetValue($app) }
function Set-Field($name,$value){ $client.GetField($name,$flags).SetValue($app,$value) }
function Invoke-Action($name,[object[]]$values){ $client.GetMethod($name,$flags).Invoke($app,$values) }
try{
    $server=$bridge.GetField('ServerArgs',$flags).GetRawConstantValue()
    if(!$server.StartsWith('app-server --listen stdio:// ') -or $server.Contains('--analytics-default-enabled')){throw 'Unexpected transport or analytics'}
    foreach($key in 'analytics.enabled','feedback.enabled','features.statsig_gates','otel.log_user_prompt','otel.log_agent_responses','otel.log_guardian_assessments','otel.log_sse_deltas','check_for_update_on_startup','memories.generate_memories','memories.use_memories'){
        if(!(" $server ").Contains(" -c $key=false ")){throw "Missing opt-out for $key"}
    }
    foreach($key in 'otel.exporter','otel.metrics_exporter','otel.trace_exporter','history.persistence'){
        if(!(" $server ").Contains(" -c $key=none ")){throw "Missing opt-out for $key"}
    }
    foreach($path in '\\server\share\codex.exe','\\?\UNC\server\share\codex.exe','.\codex.cmd','D:\file.txt:codex.exe',$binary){
        if($bridge.GetMethod('ValidCli',$flags).Invoke($null,@($path))){throw 'Unexpected CLI accepted'}
    }
    $app=New-TestClient
    if(!(Read-Field autoUpdates) -or (Test-Path -LiteralPath $prefs)){throw 'Unexpected first-run settings'}
    $first=Read-Field window
    if($first.Title -cne 'Windows 2019 - Codex App' -or $first.FindName('CheckOnLaunch').Content -cne 'Check for updates on launch'){
        throw 'Unexpected title or update wording'
    }
    $pin=Join-Path $profileDir.FullName 'PrivateFolder'
    Set-Field autoUpdates $false
    Set-Field preferred 'PrivateModel'
    (Read-Field folders).Add($pin.PSObject.BaseObject)
    Invoke-Action SaveSettings
    if((Read-Field preferencesWarning) -or (Get-Content $prefs -Raw) -match 'PrivateFolder|PrivateModel'){throw 'Profile contains plaintext data'}
    $app=New-TestClient
    $window=Read-Field window
    if((Read-Field autoUpdates) -or $window.FindName('CheckOnLaunch').IsChecked -or (Read-Field preferred) -ne 'PrivateModel' -or (Read-Field folders)[0] -ne $pin){throw 'Encrypted preferences did not round-trip'}
    if($window.FindName('UpdateAction').Visibility -ne 'Visible'){throw 'Missing update action'}
    $window.FindName('Input').Text='PrivateDraft'
    Invoke-Action NewState @($pin.PSObject.BaseObject)
    if(!(Read-Field temporary) -or (Read-Field access) -ne 0 -or $window.FindName('Input').CanUndo){throw 'New chat retained a draft or unsafe permissions'}
    foreach($key in 'issue','cli','account','model','stage'){Set-Field $key 'PrivateValue'}
    Invoke-Action Diagnostics
    if($window.FindName('Report').Text -match 'Private|UnwantedHistory'){throw 'Private details leaked into diagnostics'}
    [IO.File]::WriteAllText($prefs,'{"protectedSettings":"invalid"}')
    $app=New-TestClient
    if((Read-Field autoUpdates) -or !(Read-Field preferencesWarning)){throw 'Damaged preferences were trusted'}
    'PASS: CLI opt-outs, update policy, encrypted preferences, private defaults and minimal diagnostics.'
}finally{
    # Only remove the known test files and empty directories created in this run.
    if(Test-Path -LiteralPath $prefs){[IO.File]::Delete($prefs)}
    $scratch=Join-Path $profileDir.FullName 'Scratch'
    if(Test-Path -LiteralPath $scratch){[IO.Directory]::Delete($scratch)}
    [IO.Directory]::Delete($profileDir.FullName)
}
