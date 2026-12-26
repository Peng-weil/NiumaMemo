param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'build'), [switch]$NoLocalUpdate)
$ErrorActionPreference = 'Stop'
$taskFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$taskCompiler = Join-Path $taskFramework 'csc.exe'
if (-not (Test-Path -LiteralPath $taskCompiler)) { throw '需要 Windows .NET Framework 4.8。' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
. (Join-Path $PSScriptRoot 'BuildIcon.ps1')
$taskIcon = New-LightNoteIcon -OutputDirectory $OutputDirectory
$taskReferences = @('System.dll','System.Core.dll','System.Security.dll','System.Net.Http.dll','System.Xml.dll','System.Runtime.Serialization.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$taskArguments = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/codepage:65001',('/out:' + (Join-Path $OutputDirectory 'LightNote.exe')),('/win32icon:' + $taskIcon),('/resource:' + $taskIcon + ',LightNote.ico'),('/win32manifest:' + (Join-Path $PSScriptRoot 'src\app.manifest')))
foreach ($taskReference in $taskReferences) { $taskArguments += '/reference:' + (Join-Path $taskFramework $taskReference) }
$taskArguments += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
& $taskCompiler @taskArguments
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
$taskConfiguration = '<?xml version="1.0" encoding="utf-8"?><configuration><startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup></configuration>'
[System.IO.File]::WriteAllText((Join-Path $OutputDirectory 'LightNote.exe.config'),$taskConfiguration,[System.Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $OutputDirectory 'LICENSE.txt')
if (!$NoLocalUpdate) {
    . (Join-Path $PSScriptRoot 'packaging\local-install.ps1')
    $destination = Get-NiumaInstallRoot
    if ($destination) {
        $run = Join-Path $PSScriptRoot ('.checks\build-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
        $bin = Join-Path $run 'app'
        $null = New-Item -ItemType Directory -Path $bin -Force
        foreach ($file in @('LightNote.exe','LightNote.exe.config','LICENSE.txt')) {
            Copy-Item -LiteralPath (Join-Path $OutputDirectory $file) -Destination $bin
        }
        Test-NiumaBuild -Run $run | Write-Host
        Publish-NiumaLocalBuild -Bin $bin -Destination $destination
    }
}
Write-Output (Join-Path $OutputDirectory 'LightNote.exe')
