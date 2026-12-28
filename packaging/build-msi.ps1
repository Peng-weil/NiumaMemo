#requires -Version 7.0
# Build the v1.3.1 per-user installer with Windows Installer and MakeCab.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BinDirectory,
    [Parameter(Mandatory)] [string] $OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$bin = (Get-Item -LiteralPath $BinDirectory).FullName
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ([IO.Path]::GetExtension($output) -ne '.msi') { throw 'Expected an .msi output path.' }
if (Test-Path -LiteralPath $output) { throw "Output already exists: $output" }
$exe = Get-Item -LiteralPath (Join-Path $bin 'LightNote.exe')
$config = Get-Item -LiteralPath (Join-Path $bin 'LightNote.exe.config')
$license = Get-Item -LiteralPath (Join-Path $bin 'LICENSE.txt')
$icon = Get-Item -LiteralPath (Join-Path $bin 'LightNote.ico')
if ($exe.VersionInfo.FileVersion -ne '1.3.1.0' -or $exe.VersionInfo.ProductVersion -ne '1.3.1' -or
    $exe.VersionInfo.ProductName -ne '牛马备忘录') {
    throw 'This installer requires the Niuma Memo v1.3.1 release build.'
}

# Windows Installer archive format. Use CP936 explicitly even on English Windows.
function Import-MsiTable([string] $table) {
    $rows = $table.Trim().Replace('|', [char]9).Replace('¦', '|') -split '\r?\n'
    $file = $rows[2].Split([char]9)[0] + '.idt'
    [IO.File]::WriteAllLines((Join-Path $stage $file), $rows, [Text.Encoding]::GetEncoding(936))
    $database.Import($stage, $file)
}
function Add-MsiStream([string] $table, [string] $name, [string] $path) {
    $view = $database.OpenView(('SELECT * FROM ' + [char]96 + $table + [char]96))
    $record = $installer.CreateRecord(2)
    try {
        $view.Execute()
        $record.StringData(1) = $name
        $record.SetStream(2, $path)
        $view.Modify(1, $record)
    } finally {
        $view.Close()
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
    }
}

$parent = [IO.Path]::GetDirectoryName($output)
$stage = Join-Path $parent ('msi-' + [guid]::NewGuid().ToString('N'))
$package = Join-Path $stage 'setup.msi'
$null = New-Item -ItemType Directory -Path $stage
try {
    # Never include the app's Data folder in the cabinet.
    Copy-Item -LiteralPath $exe.FullName, $config.FullName, $license.FullName -Destination $stage
    @'
.OPTION EXPLICIT
.Set CabinetNameTemplate=app.cab
.Set DiskDirectoryTemplate=.
.Set MaxDiskSize=0
.Set Cabinet=on
.Set Compress=on
.Set CompressionType=MSZIP
LightNote.exe AppExe
LightNote.exe.config AppConfig
LICENSE.txt AppLicense
'@ | Set-Content -LiteralPath (Join-Path $stage 'app.ddf') -Encoding ascii
    Push-Location -LiteralPath $stage
    try {
        & "$env:SystemRoot\System32\makecab.exe" /F app.ddf | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'MakeCab failed.' }
    } finally { Pop-Location }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($package, 3)
    try {
        $codepage = [Environment]::NewLine * 2 + '936' + [char]9 + '_ForceCodepage' + [Environment]::NewLine
        [IO.File]::WriteAllText((Join-Path $stage 'cp.idt'), $codepage, [Text.Encoding]::ASCII)
        $database.Import($stage, 'cp.idt')
        $summary = $database.SummaryInformation(20)
        try {
            $summary.Property(1) = [int16]936
            $summary.Property(2) = 'Installation Database'
            $summary.Property(3) = '牛马备忘录 v1.3.1'
            $summary.Property(4) = 'Niuma Memo'
            $summary.Property(7) = 'Intel;2052'
            $summary.Property(9) = [guid]::NewGuid().ToString('B').ToUpperInvariant()
            $summary.Property(14) = 500
            $summary.Property(15) = 10  # compressed, no elevation required
            $summary.Property(18) = 'Windows Installer'
            $summary.Persist()
        } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary) }

        # Absent ALLUSERS means per-user. Keep UpgradeCode stable across releases.
        Import-MsiTable @'
Property|Value
s72|l0
Property|Property
ProductName|牛马备忘录
ProductLanguage|2052
Manufacturer|Niuma Memo
ProductVersion|1.3.1
ProductCode|{DC3D79DD-C8FB-44D2-AF97-5C2400FC53EE}
UpgradeCode|{4EA78C16-4707-42FC-A61F-0025F3F83184}
SecureCustomProperties|OLDERPRODUCTS;NEWERPRODUCTS
ARPPRODUCTICON|Niuma.ico
ARPNOMODIFY|1
'@
        # Only replace earlier per-user releases. Detect newer ones without removing them.
        Import-MsiTable @'
UpgradeCode|VersionMin|VersionMax|Language|Attributes|Remove|ActionProperty
s38|S20|S20|S255|i4|S255|s72
Upgrade|UpgradeCode|VersionMin|VersionMax|Language|Attributes
{4EA78C16-4707-42FC-A61F-0025F3F83184}||1.3.1||0||OLDERPRODUCTS
{4EA78C16-4707-42FC-A61F-0025F3F83184}|1.3.1|||2||NEWERPRODUCTS
'@
        Import-MsiTable @'
Condition|Description
s255|l255
LaunchCondition|Condition
Installed OR NOT NEWERPRODUCTS|已安装更高版本的牛马备忘录。
'@
        Import-MsiTable @'
Directory|Directory_Parent|DefaultDir
s72|S72|l255
Directory|Directory
TARGETDIR||SourceDir
LocalAppDataFolder|TARGETDIR|.
LocalPrograms|LocalAppDataFolder|Programs
AppDir|LocalPrograms|NIUMAM~1¦NiumaMemo
ProgramMenuFolder|TARGETDIR|.
'@
        Import-MsiTable @'
Feature|Feature_Parent|Title|Description|Display|Level|Directory_|Attributes
s38|S38|L64|L255|I2|i2|S72|i2
Feature|Feature
Main||牛马备忘录||1|1||0
'@
        Import-MsiTable @'
Component|ComponentId|Directory_|Attributes|Condition|KeyPath
s72|S38|s72|i2|S255|S72
Component|Component
Program|{7800D789-F6B1-4AC6-9CE5-381B353361F1}|AppDir|4||InstallMarker
'@
        Import-MsiTable @'
Feature_|Component_
s38|s72
FeatureComponents|Feature_|Component_
Main|Program
'@
        Import-MsiTable @'
Registry|Root|Key|Name|Value|Component_
s72|i2|l255|L255|L0|s72
Registry|Registry
InstallMarker|1|Software\NiumaMemo|InstalledVersion|[ProductVersion]|Program
'@
        Import-MsiTable @"
File|Component_|FileName|FileSize|Version|Language|Attributes|Sequence
s72|s72|l255|i4|S72|S20|I2|i4
File|File
AppExe|Program|LIGHTN~1.EXE¦LightNote.exe|$($exe.Length)|1.3.1.0||16896|1
AppConfig|Program|LIGHTN~1.CON¦LightNote.exe.config|$($config.Length)|||16896|2
AppLicense|Program|LICENSE.txt|$($license.Length)|||16896|3
"@
        Import-MsiTable @'
DiskId|LastSequence|DiskPrompt|Cabinet|VolumeLabel|Source
i2|i4|L64|S255|S32|S72
Media|DiskId
1|3||#app.cab||
'@
        Import-MsiTable @'
Name|Data
s72|v0
Icon|Name
'@
        Add-MsiStream 'Icon' 'Niuma.ico' $icon.FullName
        Add-MsiStream '_Streams' 'app.cab' (Join-Path $stage 'app.cab')
        Import-MsiTable @'
Shortcut|Directory_|Name|Component_|Target|Arguments|Description|Hotkey|Icon_|IconIndex|ShowCmd|WkDir|DisplayResourceDLL|DisplayResourceId|DescriptionResourceDLL|DescriptionResourceId
s72|s72|l128|s72|s72|S255|L255|I2|S72|I2|I2|S72|S255|I2|S255|I2
Shortcut|Shortcut
AppLink|ProgramMenuFolder|NIUMAMEM¦牛马备忘录|Program|[AppDir]LightNote.exe||牛马备忘录||Niuma.ico|0|1|AppDir||||
'@
        # Only remove the application folder if empty. Never enumerate or remove user data.
        Import-MsiTable @'
FileKey|Component_|FileName|DirProperty|InstallMode
s72|s72|L255|s72|i2
RemoveFile|FileKey
EmptyAppDir|Program||AppDir|2
'@
        Import-MsiTable @'
Action|Condition|Sequence
s72|S255|I2
InstallExecuteSequence|Action
FindRelatedProducts||25
LaunchConditions||100
CostInitialize||800
FileCost||900
CostFinalize||1000
InstallValidate||1400
InstallInitialize||1500
RemoveExistingProducts||1501
ProcessComponents||1600
UnpublishFeatures||1800
RemoveRegistryValues||2600
RemoveShortcuts||3200
RemoveFiles||3500
RemoveFolders||3600
InstallFiles||4000
CreateShortcuts||4500
WriteRegistryValues||5000
RegisterUser||6000
RegisterProduct||6100
PublishFeatures||6300
PublishProduct||6400
InstallFinalize||6600
'@
        Import-MsiTable @'
Action|Condition|Sequence
s72|S255|I2
AdminExecuteSequence|Action
CostInitialize||800
FileCost||900
CostFinalize||1000
InstallValidate||1400
InstallInitialize||1500
InstallAdminPackage||3900
InstallFiles||4000
InstallFinalize||6600
'@
        $database.Commit()
    } finally {
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
        [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($installer)
    }
    [IO.File]::Move($package, $output)
    Write-Output $output
} finally {
    # Remove only flat files generated in the private staging directory.
    Get-ChildItem -LiteralPath $stage -File | Remove-Item -Force
    Remove-Item -LiteralPath $stage
}
