# Run after the application build. Windows Installer and makecab are included with Windows.
$ErrorActionPreference = 'Stop'
$name = 'Windows 2019 - Codex App'
$publisher = 'Windows 2019 - Codex App contributors'
$exe = 'Windows-2019-Codex-App.exe'
$setup = 'Windows-2019-Codex-App-Setup-x64.msi'
$upgradeCode = '{BC1536CD-F062-46E2-AA80-F200BAE10978}'
$componentCode = '{A0D03229-BEFF-48DF-B355-208334E72499}'
$productPrefix = '{9A5EC10D-D284-44B7-8F96-911A'
$registryKey = 'Software\Windows2019CodexApp\Desktop'
$launch = 'DESKTOP_LAUNCH'

$release = (Resolve-Path "$PSScriptRoot\..\release").Path
$file = Get-Item -LiteralPath (Join-Path $release $exe)
$v = [Reflection.AssemblyName]::GetAssemblyName($file.FullName).Version
if($v.Major -gt 255 -or $v.Minor -gt 255 -or $v.Build -gt 65535 -or $v.Revision -ne 0){
    throw 'Windows Installer requires major.minor.build.0 with limits 255.255.65535.0.'
}
$version = $v.ToString(3)
# Distinct ProductCode per release, stable family and component across upgrades.
$productCode = $productPrefix + ('{0:X2}{1:X2}{2:X4}' -f $v.Major,$v.Minor,$v.Build) + '}'
$work = (New-Item -ItemType Directory -Path (Join-Path $release ('msi-'+[guid]::NewGuid().ToString('N')))).FullName
$msi = Join-Path $work $setup
$target = Join-Path $release $setup

# Windows Installer table import format. The caret separates columns in data rows.
function Add-MsiTable($table,$columns,$types,$keys,[string[]]$rows){
    $header = @($columns,$types,"$table $keys") | ForEach-Object {$_.Replace(' ',[string][char]9)}
    $data = foreach($row in $rows){
        if($row.Split('^').Count -ne $columns.Split(' ').Count){throw "Invalid $table row $row"}
        $row.Replace('^',[string][char]9)
    }
    [IO.File]::WriteAllLines("$work\$table.idt", ($header + $data), [Text.Encoding]::ASCII)
    $db.Import($work,"$table.idt")
}
function Add-MsiBinary($sql,$path){
    $view = $db.OpenView($sql)
    $record = $installer.CreateRecord(1)
    $record.SetStream(1,$path)
    $view.Execute($record)
    $view.Close()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
}
# Run COM work in its own scope so the database file is closed before publishing.
function New-DesktopPackage {
    # Cabinet member names must match the primary keys in the File table.
    Copy-Item -LiteralPath $file.FullName -Destination "$work\MainExe"
    & "$env:WINDIR\System32\makecab.exe" /D CompressionType=MSZIP "$work\MainExe" "$work\app.cab" | Out-Null
    if($LASTEXITCODE -ne 0){throw 'Could not create the application cabinet.'}
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $db = $installer.OpenDatabase($msi,3)
    $info = $db.SummaryInformation(20)
    $info.Property(2) = 'Installation Database'
    $info.Property(3) = $name
    $info.Property(4) = $publisher
    $info.Property(7) = 'x64;1033'
    $info.Property(9) = [guid]::NewGuid().ToString('B').ToUpperInvariant()
    $info.Property(14) = 500
    $info.Property(15) = 10  # compressed, long file names, no elevation required
    $info.Persist()

    Add-MsiTable Property 'Property Value' 's72 l0' Property @(
        "ProductName^$name","Manufacturer^$publisher","ProductVersion^$version","ProductCode^$productCode",
        "UpgradeCode^$upgradeCode",'ProductLanguage^1033','INSTALLLEVEL^1','ARPNOMODIFY^1',
        "SecureCustomProperties^OLDER_FOUND;NEWER_FOUND;$launch"
    )
    Add-MsiTable Directory 'Directory Directory_Parent DefaultDir' 's72 S72 l255' Directory @(
        'TARGETDIR^^SourceDir','LocalAppDataFolder^TARGETDIR^.','Programs^LocalAppDataFolder^Programs',
        "INSTALLFOLDER^Programs^CODEXAPP|$name",'DesktopFolder^TARGETDIR^.','ProgramMenuFolder^TARGETDIR^.'
    )
    Add-MsiTable Feature 'Feature Feature_Parent Title Description Display Level Directory_ Attributes' 's38 S38 L64 L255 I2 i2 S72 i2' Feature @(
        "DesktopApp^^$name^^1^1^INSTALLFOLDER^8"
    )
    # A 64-bit per-user component with an HKCU key path. Both shortcuts target the
    # installed file directly, so opening either never invokes MSI advertisement.
    Add-MsiTable Component 'Component ComponentId Directory_ Attributes Condition KeyPath' 's72 S38 s72 i2 S255 S72' Component @(
        "Client^$componentCode^INSTALLFOLDER^260^^UserInstall"
    )
    Add-MsiTable FeatureComponents 'Feature_ Component_' 's38 s72' 'Feature_ Component_' 'DesktopApp^Client'
    Add-MsiTable Registry 'Registry Root Key Name Value Component_' 's72 i2 l255 L255 L0 s72' Registry @(
        "UserInstall^1^$registryKey^InstallDir^[INSTALLFOLDER]^Client"
    )
    Add-MsiTable File 'File Component_ FileName FileSize Version Language Attributes Sequence' 's72 s72 l255 i4 S72 S20 I2 i2' File @(
        "MainExe^Client^CODEXAPP.EXE|$exe^$($file.Length)^$v^0^512^1"
    )
    Add-MsiTable Media 'DiskId LastSequence DiskPrompt Cabinet VolumeLabel Source' 'i2 i4 L64 S255 S32 S72' DiskId '1^1^^#app.cab^^'
    Add-MsiBinary "INSERT INTO `_Streams` (`Name`, `Data`) VALUES ('app.cab', ?)" "$work\app.cab"
    Add-MsiTable Shortcut 'Shortcut Directory_ Name Component_ Target Arguments Description Hotkey Icon_ IconIndex ShowCmd WkDir' 's72 s72 l128 s72 s72 S255 L255 I2 S72 I2 I2 S72' Shortcut @(
        "Desktop^DesktopFolder^CODEXAPP|$name^Client^[#MainExe]^^$name^^^^1^INSTALLFOLDER",
        "Menu^ProgramMenuFolder^CODEXAPP|$name^Client^[#MainExe]^^$name^^^^1^INSTALLFOLDER"
    )
    Add-MsiTable RemoveFile 'FileKey Component_ FileName DirProperty InstallMode' 's72 s72 L255 s72 i2' FileKey 'EmptyFolder^Client^^INSTALLFOLDER^2'

    # Only older products are removed, inside the transaction for rollback.
    Add-MsiTable Upgrade 'UpgradeCode VersionMin VersionMax Language Attributes Remove ActionProperty' 's38 S20 S20 S255 i4 S255 s72' 'UpgradeCode VersionMin VersionMax Language Attributes' @(
        "$upgradeCode^^$version^^0^^OLDER_FOUND","$upgradeCode^$version^^^258^^NEWER_FOUND"
    )
    Add-MsiTable LaunchCondition 'Condition Description' 's255 l255' Condition @(
        'NOT ALLUSERS^Run this installer for your own Windows account.',
        'Installed OR NOT NEWER_FOUND^This version or a newer one is already installed.'
    )
    # Type 18 + 192 starts only the installed file, asynchronously as the current user.
    Add-MsiTable CustomAction 'Action Type Source Target' 's72 i2 S72 S255' Action 'RestartClient^210^MainExe^'
    $initial = @('FindRelatedProducts^^25','LaunchConditions^^100','CostInitialize^^800','FileCost^^900','CostFinalize^^1000')
    Add-MsiTable InstallUISequence 'Action Condition Sequence' 's72 S255 I2' Action ($initial + 'ExecuteAction^^1300')
    Add-MsiTable InstallExecuteSequence 'Action Condition Sequence' 's72 S255 I2' Action ($initial + @(
        'InstallValidate^^1400','InstallInitialize^^1500','RemoveExistingProducts^OLDER_FOUND^1510',
        'ProcessComponents^^1600','UnpublishFeatures^^1800','RemoveRegistryValues^^2600',
        'RemoveShortcuts^^3200','RemoveFiles^^3500','RemoveFolders^^3600','InstallFiles^^4000',
        'CreateShortcuts^^4500','WriteRegistryValues^^5000','RegisterUser^^6000','RegisterProduct^^6100',
        'PublishFeatures^^6300','PublishProduct^^6400','InstallFinalize^^6600',
        ('RestartClient^'+$launch+'="1" AND NOT REMOVE AND NOT Installed^6700')
    ))
    $db.Commit()
    $check = $db.OpenView("SELECT `Data` FROM `_Streams` WHERE `Name`='app.cab'")
    $check.Execute()
    $payload = $check.Fetch()
    if($payload.DataSize(1) -ne (Get-Item -LiteralPath "$work\app.cab").Length){throw 'Embedded cabinet size mismatch.'}
    $check.Close()
    foreach($obj in $payload,$check,$info,$db,$installer){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)}
}
New-DesktopPackage
Move-Item -LiteralPath $msi -Destination $target -Force
Get-ChildItem -LiteralPath $work -File | Where-Object { $_.Extension -eq '.idt' -or $_.Name -in 'MainExe','app.cab' } | Remove-Item
[IO.Directory]::Delete($work)
"Built $target ($version, $productCode)"