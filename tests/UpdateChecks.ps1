# Run with Windows PowerShell 5.1 after build.ps1. No network calls or app launches.
$ErrorActionPreference='Stop'
$exe='Windows-2019-Codex-App.exe'
$path=(Resolve-Path "$PSScriptRoot\..\release\$exe").Path
$asm=[Reflection.Assembly]::LoadFile($path)
$type=$asm.GetType('DesktopRelease',$true)
$flags=[Reflection.BindingFlags]'Static,Instance,NonPublic'
$current=$asm.GetName().Version
$version=$current.ToString(3)
$hash=(Get-FileHash -LiteralPath $path).Hash
$size=(Get-Item -LiteralPath $path).Length
$manifest=[xml](Get-Content -LiteralPath "$PSScriptRoot\..\app.manifest" -Raw)
if($manifest.assembly.assemblyIdentity.version -ne $current.ToString()){throw 'Manifest and assembly versions differ'}
if((Get-Content -LiteralPath "$PSScriptRoot\..\release\SHA256.txt" -Raw).Trim() -ne "$hash  $exe"){throw 'Release checksum mismatch'}

# Only a real update handshake should trigger the one-time confirmation.
$variable='WINDOWS2019_CODEX_APP_UPDATE_READY'
$saved=[Environment]::GetEnvironmentVariable($variable)
$token=[guid]::NewGuid().ToString('N')
$startup=$type.GetMethod('StartupSignal',$flags)
$eventHandle=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,"Local\Windows2019CodexApp-update-$token")
try{
    [Environment]::SetEnvironmentVariable($variable,$token)
    $notify=$startup.Invoke($null,$null)
    if(!$notify.Invoke() -or !$eventHandle.WaitOne(0)){throw 'Missing update confirmation'}
    if($startup.Invoke($null,$null)){throw 'Replayed update confirmation'}
    [Environment]::SetEnvironmentVariable($variable,[guid]::NewGuid().ToString('N'))
    if($startup.Invoke($null,$null).Invoke()){throw 'Update confirmed without a waiting app'}
}finally{
    $eventHandle.Dispose()
    [Environment]::SetEnvironmentVariable($variable,$saved)
}
'PASS: manifest version, release checksum and one-time update confirmation.'

$repo='example-owner/Windows-2019-Codex-App'
if($type.GetField('ApiPath',$flags).GetValue($null) -cne 'repositories/1505835700'){throw 'Unexpected update source'}
$owner=310345051
$msi='Windows-2019-Codex-App-Setup-x64.msi'
function Assert-Rejected([scriptblock]$action){
    try{& $action | Out-Null}catch{
        if($_.Exception.GetBaseException() -is [IO.InvalidDataException]){return}
        throw
    }
    throw 'Expected rejection'
}
$info=@{id=1505835700;owner=@{id=$owner;login='example-owner'};full_name=$repo;private=$true;fork=$false}
function Check-Repo([bool]$privateAccess) {
    $json=ConvertTo-Json -InputObject $info -Compress
    $type.GetMethod('ValidateRepository',$flags).Invoke($null,@($json.PSObject.BaseObject,$privateAccess))
}
foreach($privateAccess in $false,$true){
    $info.private=$privateAccess
    if((Check-Repo $privateAccess) -cne "https://github.com/$repo/releases"){throw 'Wrong project link'}
    $info.owner.login='another.example/path'
    $info.full_name=$info.owner.login+'/Windows-2019-Codex-App'
    Assert-Rejected {Check-Repo $privateAccess}
    $info.owner.login='example-owner'
    $info.full_name=$repo
    Assert-Rejected {Check-Repo (!$privateAccess)}
    foreach($key in 'id','owner','full_name','private','fork'){
        $old=$info[$key]
        $info[$key]=@{id=123;owner=@{id=44};full_name='another/repo';private=$null;fork=$true}[$key]
        Assert-Rejected {Check-Repo $privateAccess}
        $info[$key]=$old
    }
}
$public=$asm.GetType('PublicGitHub',$true)
$redirect=$public.GetMethod('AllowedRedirect',$flags)
if(!$redirect.Invoke($null,@([uri]'https://release-assets.githubusercontent.com/asset'))){throw 'Expected release host'}
foreach($uri in 'http://release-assets.githubusercontent.com/x','https://release-assets.githubusercontent.com.other.example/x',
    'https://other.example@release-assets.githubusercontent.com/x','https://release-assets.githubusercontent.com:8080/x',
    'https://github.com/x','/relative'){
    if($redirect.Invoke($null,@([uri]$uri))){throw "Unexpected redirect allowed $uri"}
}
function New-Package($tag,$name,$id,$sum,$length){
    return @{id=$id;uploader=@{id=$owner};name=$name;size=$length;state='uploaded';digest="sha256:$($sum.ToLowerInvariant())"
        browser_download_url="https://github.com/$repo/releases/download/$tag/$name"}
}
function New-ReleaseRow($tag){
    $msiHash='B'*64
    $approval=[Text.Encoding]::UTF8.GetBytes("# Windows-2019-Codex-App $tag (GitHub 1505835700)`n$hash  $exe`n$msiHash  $msi`n")
    $sum=[BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($approval)).Replace('-','')
    return @{id=12345;author=@{id=$owner};tag_name=$tag;published_at='2026-01-01T00:00:00Z';draft=$false;prerelease=$false;immutable=$true;assets=@(
        (New-Package $tag $exe 111 $hash $size)
        (New-Package $tag $msi 222 $msiHash 777)
        (New-Package $tag 'Approved-SHA256.txt' 333 $sum $approval.Length)
    )}
}
function Select-Update($rows,[bool]$installed=$false){
    $json=ConvertTo-Json -InputObject @($rows) -Depth 8 -Compress
    return $type.GetMethod('Select',$flags).Invoke($null,@($json.PSObject.BaseObject,[version]'1.0.0.0',$installed,"https://github.com/$repo/releases"))
}
$rows=@((New-ReleaseRow 'v1.0.9'),(New-ReleaseRow 'v1.0.10'))
foreach($installed in $false,$true){
    $selected=Select-Update $rows $installed
    if($type.GetProperty('Notes',$flags).GetValue($selected) -cne "https://github.com/$repo/releases/tag/v1.0.10"){throw 'Wrong release notes link'}
    $id=$type.GetField('assetId',$flags).GetValue($selected)
    if($type.GetProperty('Label',$flags).GetValue($selected) -ne 'v1.0.10' -or $id -ne @(111,222)[[int]$installed]){throw 'Wrong approval, version or package'}
}
foreach($tag in 'v1.0.0','v0.9.0','latest','v1.0.4-beta','v1.0.01'){
    if(Select-Update (New-ReleaseRow $tag)){throw "Unexpected tag $tag"}
}
foreach($change in @(
    {$r.draft=$true},{$r.immutable=$false},{$r.prerelease=$true},{$r.author.id=999},
    {$r.assets=$r.assets[0..1]},{$r.assets[2].uploader.id=999},{$r.assets[0].uploader.id=999},
    {$r.assets[1].digest='sha256:'+('c'*64)},{$r.assets[2].digest='sha256:'+('d'*64)},
    {$r.assets[0].size=16777217},{$r.assets[0].state='new'},{$r.assets[1].browser_download_url='https://example.org/package'},
    {$r.assets[2]=(New-ReleaseRow 'v2.0.0').assets[2]},{$r.assets[1].uploader.id=999},
    {$r.assets[1].browser_download_url=$r.assets[1].browser_download_url.Replace('example-owner','different-owner')},
    {$r.assets[2].name='SHA256.txt'},{$r.assets[0].name='Windows-2019-Codex-App-Test.exe'}
)){
    $r=New-ReleaseRow 'v1.1.0'
    & $change
    if(Select-Update $r){throw "Unapproved release accepted after $change"}
    $approved=Select-Update @($r,$rows[1])
    if($type.GetProperty('Label',$flags).GetValue($approved) -ne 'v1.0.10'){throw 'Invalid release masked approved update'}
}
$best=Select-Update $rows
$verify=$type.GetMethod('Verify',$flags)
$bytes=[IO.File]::ReadAllBytes($path)
$verify.Invoke($best,(,$bytes))
$bytes[100]=$bytes[100] -bxor 1
Assert-Rejected {$verify.Invoke($best,(,$bytes))}
Assert-Rejected {$verify.Invoke($best,(,[byte[]]@(1,2)))}
'PASS: repository identity, public and private checks, trusted redirect, approvals, stable releases, MSI/EXE selection, package integrity.'
