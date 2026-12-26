#requires -Version 7.0
# Real install/uninstall smoke test, for disposable GitHub-hosted runners only.
[CmdletBinding()]
param([switch]$UpgradeFromV1)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This test only runs on a disposable GitHub-hosted Windows runner.'
}
$dist = Join-Path $PSScriptRoot '..\dist'
$folder = Join-Path $env:LOCALAPPDATA 'Programs\NiumaMemo'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) '牛马备忘录.lnk'
if ((Test-Path -LiteralPath $folder) -or (Test-Path -LiteralPath $link)) { throw 'Not a fresh runner.' }
$msi = (Resolve-Path -LiteralPath (Join-Path $dist 'NiumaMemo-v1.0.1-Setup.msi')).Path
function Invoke-MsiCheck([string]$mode, [string]$package = $msi) {
    $log = Join-Path $env:RUNNER_TEMP "msi-$mode-$([IO.Path]::GetFileName($package)).log"
    $argsList = "/$mode `"$package`" /qn /norestart /L*v `"$log`""
    $process = Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList $argsList -PassThru -Wait -WindowStyle Hidden
    if ($process.ExitCode -ne 0) {
        Select-String -LiteralPath $log -Pattern 'Return value 3|Error [0-9]+|FindRelatedProducts|RemoveExistingProducts' -Context 3,1
        throw "Windows Installer failed ($mode): $($process.ExitCode)"
    }
}
$reference = Join-Path $env:RUNNER_TEMP 'NiumaPortable'
Expand-Archive -LiteralPath (Join-Path $dist 'NiumaMemo-v1.0.1-Portable.zip') -DestinationPath $reference
$names = @('LightNote.exe','LightNote.exe.config','LICENSE.txt')
function Assert-InstalledFiles {
    if (!(Test-Path -LiteralPath $link)) { throw 'Missing Start menu shortcut.' }
    if (@(Get-ChildItem -LiteralPath $folder -Force -File).Count -ne $names.Count) { throw 'Unexpected MSI contents.' }
    foreach ($name in $names) {
        if ((Get-FileHash -LiteralPath (Join-Path $folder $name)).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $reference $name)).Hash) { throw "MSI mismatch: $name" }
    }
}
Invoke-MsiCheck 'i'
$marker = Join-Path $folder 'Data\test-marker.txt'
try {
    Assert-InstalledFiles
    if (Get-ChildItem -LiteralPath $folder -Force -Directory) { throw 'Unexpected pre-existing data.' }
    $null = New-Item -ItemType Directory -Path (Split-Path $marker)
    [IO.File]::WriteAllText($marker, 'keep')
} finally { Invoke-MsiCheck 'x' }
foreach ($name in $names) {
    if (Test-Path -LiteralPath (Join-Path $folder $name)) { throw "Uninstall left behind: $name" }
}
if ((Test-Path -LiteralPath $link) -or [IO.File]::ReadAllText($marker) -ne 'keep') {
    throw 'Uninstall verification failed.'
}
Write-Host 'MSI verified: files match, Start menu shortcut works through install/uninstall, data retained.'

if ($UpgradeFromV1) {
    $old = Join-Path $env:RUNNER_TEMP 'NiumaMemo-v1.0-Setup.msi'
    Invoke-WebRequest -Uri 'https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0/NiumaMemo-v1.0-Setup.msi' -OutFile $old -MaximumRetryCount 3
    if ((Get-FileHash -LiteralPath $old).Hash -ne 'f0f9e055ad8ebb373e40ae0e18142dc8743160e29591378ec1e86fb4dc5bea21') {
        throw 'Unexpected v1.0 installer checksum.'
    }
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $oldId = '{5E50D6D2-C3B0-47E8-91C7-B24DDC9B4E68}'
    $newId = '{90BF5C2E-D32B-4288-A65C-ED62918626C9}'
    Invoke-MsiCheck 'i' $old
    if ($installer.ProductState($oldId) -ne 5 -or $installer.ProductState($newId) -eq 5) {
        throw 'Could not establish v1.0 as the installed version.'
    }
    # Opaque canaries only. No user data or real model configuration enters the build.
    $hashes = @{}
    foreach ($name in 'notes.json','notes.previous.json','model.dpapi') {
        $path = Join-Path $folder "Data\$name"
        [IO.File]::WriteAllBytes($path, [guid]::NewGuid().ToByteArray())
        $hashes[$path] = (Get-FileHash -LiteralPath $path).Hash
    }
    function Assert-DataRetained {
        foreach ($path in $hashes.Keys) {
            if ((Get-FileHash -LiteralPath $path).Hash -ne $hashes[$path]) { throw "Changed data file: $path" }
        }
    }
    Invoke-MsiCheck 'i'
    try {
        if ($installer.ProductState($oldId) -eq 5 -or $installer.ProductState($newId) -ne 5) {
            throw 'The upgrade did not replace v1.0.'
        }
        Assert-InstalledFiles
        Assert-DataRetained
    } finally { Invoke-MsiCheck 'x' }
    Assert-DataRetained
    if ((Test-Path -LiteralPath $link) -or (Get-ChildItem -LiteralPath $folder -Force -File)) {
        throw 'Upgraded installation left behind program files or a shortcut.'
    }
    Write-Host 'Upgrade verified: published v1.0 replaced, files match ZIP, data unchanged after upgrade and uninstall.'
}
