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
$msi = (Resolve-Path -LiteralPath (Join-Path $dist 'NiumaMemo-v1.3.1-Setup.msi')).Path
$installer = New-Object -ComObject WindowsInstaller.Installer
$newId = '{DC3D79DD-C8FB-44D2-AF97-5C2400FC53EE}'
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
Expand-Archive -LiteralPath (Join-Path $dist 'NiumaMemo-v1.3.1-Portable.zip') -DestinationPath $reference
$names = @('LightNote.exe','LightNote.exe.config','LICENSE.txt')
function Assert-InstalledFiles {
    if ($installer.ProductState($newId) -ne 5 -or $installer.ProductInfo($newId, 'VersionString') -ne '1.3.1') {
        throw 'Windows Installer did not register v1.3.1.'
    }
    if (!(Test-Path -LiteralPath $link)) { throw 'Missing Start menu shortcut.' }
    # Read the installed link with the Unicode shell API. Resolve any 8.3 path
    # segments before comparing the target with the per-user installation.
    $menu = (New-Object -ComObject Shell.Application).NameSpace((Split-Path $link))
    $shortcut = $menu.ParseName([IO.Path]::GetFileName($link)).GetLink
    $actual = [Environment]::ExpandEnvironmentVariables([string]$shortcut.Path)
    $expected = [IO.Path]::GetFullPath((Join-Path $folder 'LightNote.exe'))
    Write-Host "Start menu target '$actual', expected '$expected'."
    if (!(Test-Path -LiteralPath $actual -PathType Leaf) -or [IO.Path]::GetFullPath($actual) -ne $expected) {
        throw 'Incorrect shortcut target.'
    }
    if (@(Get-ChildItem -LiteralPath $folder -Force -File).Count -ne $names.Count) { throw 'Unexpected MSI contents.' }
    foreach ($name in $names) {
        if ((Get-FileHash -LiteralPath (Join-Path $folder $name)).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $reference $name)).Hash) { throw "MSI mismatch: $name" }
    }
}
function Test-InstalledLaunch {
    # Exercise the installed app's first-run renderer without opening a desktop window.
    $preview = Join-Path $env:RUNNER_TEMP 'first-run.png'
    $profileDirectory = Join-Path $env:RUNNER_TEMP 'first-run-data'
    $options = '--fresh --guide --render-preview "' + $preview + '" --data-dir "' + $profileDirectory + '"'
    $app = Start-Process -FilePath $link -ArgumentList $options -WindowStyle Hidden -PassThru
    if ($app -and (!$app.WaitForExit(60000) -or $app.ExitCode -ne 0)) {
        throw 'Start menu launch failed.'
    }
    $limit = [DateTime]::UtcNow.AddSeconds(30)
    while (!(Test-Path -LiteralPath $preview) -and [DateTime]::UtcNow -lt $limit) { Start-Sleep -Milliseconds 250 }
    if (!(Test-Path -LiteralPath $preview) -or (Get-Item -LiteralPath $preview).Length -eq 0) {
        throw 'Installed app failed to render the first-run guide.'
    }
}

# Opaque canaries only. No user data or real model credentials enter the build.
$hashes = @{}
function Assert-DataRetained {
    foreach ($path in $hashes.Keys) {
        if ((Get-FileHash -LiteralPath $path).Hash -ne $hashes[$path]) { throw "Changed data file: $path" }
    }
}
function Assert-Uninstalled {
    if ($installer.ProductState($newId) -eq 5 -or (Test-Path -LiteralPath $link) -or
        (Get-ChildItem -LiteralPath $folder -Force -File)) { throw 'Uninstall left the application behind.' }
    Assert-DataRetained
}
Invoke-MsiCheck 'i'
try {
    Assert-InstalledFiles
    Test-InstalledLaunch
    if (Get-ChildItem -LiteralPath $folder -Force -Directory) { throw 'Unexpected pre-existing data.' }
    $null = New-Item -ItemType Directory -Path (Join-Path $folder 'Data\ArchiveBackups') -Force
    foreach ($name in 'notes.json','notes.previous.json','model.dpapi','ArchiveBackups\sample.niuma') {
        $path = Join-Path $folder "Data\$name"
        [IO.File]::WriteAllBytes($path, [guid]::NewGuid().ToByteArray())
        $hashes[$path] = (Get-FileHash -LiteralPath $path).Hash
    }
} finally { Invoke-MsiCheck 'x' }
Assert-Uninstalled
Write-Host 'MSI verified: files match ZIP, shortcut target verified, first-run preview rendered, data retained after uninstall.'

if ($UpgradeFromV1) {
    $releases = @(
        @{
            Tag = 'v1.0'
            ProductId = '{5E50D6D2-C3B0-47E8-91C7-B24DDC9B4E68}'
            Sha256 = 'f0f9e055ad8ebb373e40ae0e18142dc8743160e29591378ec1e86fb4dc5bea21'
        }
        @{
            Tag = 'v1.0.1'
            ProductId = '{90BF5C2E-D32B-4288-A65C-ED62918626C9}'
            Sha256 = '9a216d85eb05034ee4d1ebaeab25ef9bf1345bc60c7ec18c53165defc2466903'
        }
        @{
            Tag = 'v1.1'
            ProductId = '{D642A9D3-2307-40A0-8E6B-5DC472FF0AA2}'
            Sha256 = '38c1928a867535b095455434ff67b6e12102bd84d74c23c9537685d1cd199884'
        }
        @{
            Tag = 'v1.2'
            ProductId = '{76DDFC6D-6CF5-4391-ABDE-FCFE7CF3CE34}'
            Sha256 = '96621f50c5b312f7cc589ec42767ce39e364a65d1c83bdcc6f7f4b9df002eb29'
        }
        @{
            Tag = 'v1.3'
            ProductId = '{6C1DDFC1-E870-4418-BD95-CF116B37460F}'
            Sha256 = '0e8531d719b2925d3a5bd118ef8a3404274729f6496c7cad82b248e07160d5d2'
        }
    )
    foreach ($release in $releases) {
        $tag = $release.Tag
        $fileName = "NiumaMemo-$tag-Setup.msi"
        $old = Join-Path $env:RUNNER_TEMP $fileName
        $url = "https://github.com/Peng-weil/NiumaMemo/releases/download/$tag/$fileName"
        Invoke-WebRequest -Uri $url -OutFile $old -MaximumRetryCount 3
        if ((Get-FileHash -LiteralPath $old -Algorithm SHA256).Hash -ne $release.Sha256) {
            throw "Unexpected $tag installer checksum."
        }
        Invoke-MsiCheck 'i' $old
        if ($installer.ProductState($release.ProductId) -ne 5 -or $installer.ProductState($newId) -eq 5) {
            throw "Could not establish $tag as the installed version."
        }
        Assert-DataRetained
        Invoke-MsiCheck 'i'
        try {
            if ($installer.ProductState($release.ProductId) -eq 5) { throw "Upgrade did not remove $tag." }
            Assert-InstalledFiles
            Assert-DataRetained
        } finally { Invoke-MsiCheck 'x' }
        Assert-Uninstalled
        Write-Host "Upgrade verified: $tag replaced by v1.3.1, files match ZIP, data unchanged after upgrade and uninstall."
    }
}
