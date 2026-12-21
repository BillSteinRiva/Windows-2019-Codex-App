param([ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$SigningThumbprint)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$refs=Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$sdk=(dotnet --list-sdks | Select-Object -Last 1)
if($sdk -notmatch '^(\S+) \[(.+)\]'){throw 'Install a .NET SDK.'}
$csc=Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
if(!(Test-Path $refs)){throw 'Install the .NET Framework 4.7.2 targeting pack.'}
New-Item -ItemType Directory -Force -Path release | Out-Null
$output='release\Windows-2019-Codex-App.exe'
$target=$output
if($PSBoundParameters.ContainsKey('SigningThumbprint')){
    $cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$SigningThumbprint"
    if(!$cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date)){
        throw 'Signing requires a current code-signing certificate with a private key.'
    }
    $kits=Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $tool=Get-ChildItem "$kits\*\x64\signtool.exe" | Sort-Object FullName -Descending | Select-Object -First 1
    if(!$tool){throw 'Install Windows SDK Signing Tools.'}
    # An unsuccessful signing attempt must not replace the release executable.
    $stage=New-Item -ItemType Directory -Path (Join-Path release ([guid]::NewGuid().ToString('N')))
    $target=Join-Path $stage.FullName 'Windows-2019-Codex-App.exe'
}
Add-Type -AssemblyName System.Drawing
$stream=[IO.File]::Create("$PSScriptRoot\release\codex2019.ico")
$writer=New-Object IO.BinaryWriter $stream
$writer.Write([int16]0);$writer.Write([int16]1);$writer.Write([int16]1)
$bitmap=New-Object Drawing.Bitmap 64,64
$g=[Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode='AntiAlias'
$b=New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#202124'))
$g.FillRectangle($b,2,12,60,40);$g.FillRectangle($b,12,2,40,60)
foreach($x in 2,42){foreach($y in 2,42){$g.FillEllipse($b,$x,$y,20,20)}}
$pen=New-Object Drawing.Pen ([Drawing.Color]::White),5
$pen.StartCap='Round';$pen.EndCap='Round'
$g.DrawLine($pen,16,21,27,32);$g.DrawLine($pen,27,32,16,43);$g.DrawLine($pen,33,43,47,43)
$ms=New-Object IO.MemoryStream
$bitmap.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
$writer.Write([byte[]](64,64,0,0,1,0,32,0));$writer.Write([int]$ms.Length);$writer.Write([int]22);$writer.Write($ms.ToArray())
$writer.Dispose();$bitmap.Dispose();$ms.Dispose();$pen.Dispose();$b.Dispose();$g.Dispose()
$assemblies='mscorlib','System','System.Core','System.Xaml','System.Xml','WindowsBase','PresentationCore','PresentationFramework','System.Windows.Forms','System.Web.Extensions','System.IO.Compression','System.Net.Http','System.Security'
$references=$assemblies | ForEach-Object {"/reference:$refs\$_.dll"}
dotnet $csc /nologo /deterministic /optimize+ /noconfig /nostdlib /target:winexe /platform:x64 /win32manifest:app.manifest /win32icon:release\codex2019.ico "/out:$target" /resource:Window.xaml,Window.xaml @references Bridge.cs PublicGitHub.cs PrivateGitHub.cs DesktopInstall.cs Updater.cs UpdateUI.cs Setup.cs Client.cs Layout.cs Library.cs Composer.cs Transcript.cs
if($LASTEXITCODE){throw 'Build failed'}
if($SigningThumbprint){
    & $tool.FullName sign /sha1 $SigningThumbprint /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $target
    if($LASTEXITCODE){throw 'Authenticode signing or timestamping failed.'}
    $sig=Get-AuthenticodeSignature -LiteralPath $target
    if($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Thumbprint -ne $SigningThumbprint -or !$sig.TimeStamperCertificate){
        throw 'Signature validation failed. Check the signing identity, certificate chain and timestamp.'
    }
    Move-Item -LiteralPath $target -Destination $output -Force
    Remove-Item -LiteralPath $stage.FullName
}
$hash=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
"$hash  Windows-2019-Codex-App.exe" | Set-Content -LiteralPath release\SHA256.txt -Encoding ascii
Get-Item -LiteralPath $output | Select-Object FullName,Length
