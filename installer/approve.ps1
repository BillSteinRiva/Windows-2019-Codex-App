# Approval is a separate, explicit action. Building or pushing source never creates this file.
param([Parameter(Mandatory=$true)][ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$ApprovedTag)
$ErrorActionPreference='Stop'
$release=(Resolve-Path "$PSScriptRoot\..\release").Path
$exe='Windows-2019-Codex-App.exe'
$setup='Windows-2019-Codex-App-Setup-x64.msi'
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$release\$exe"))
$version=$assembly.GetName().Version
if("v$($version.ToString(3))" -cne $ApprovedTag -or $version.Revision -ne 0){throw 'Approved tag does not match the executable.'}
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$assembly.GetType('DesktopInstall',$true).GetMethod('ValidatePackage',$flags).Invoke($null,@("$release\$setup",$version))
$lines=@("# Windows-2019-Codex-App $ApprovedTag (GitHub 1505835700)")
foreach($file in $exe,$setup){
    $digest=(Get-FileHash -LiteralPath "$release\$file" -Algorithm SHA256).Hash
    $lines+="$digest  $file"
}
[IO.File]::WriteAllText("$release\Approved-SHA256.txt",($lines -join [char]10)+[char]10,[Text.UTF8Encoding]::new($false))
$lines
