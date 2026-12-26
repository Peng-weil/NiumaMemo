#requires -Version 7.0
# Real install/uninstall smoke test, for disposable GitHub-hosted runners only.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This test only runs on a disposable GitHub-hosted Windows runner.'
}
$dist = Join-Path $PSScriptRoot '..\dist'
$folder = Join-Path $env:LOCALAPPDATA 'Programs\NiumaMemo'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) '牛马备忘录.lnk'
if ((Test-Path -LiteralPath $folder) -or (Test-Path -LiteralPath $link)) { throw 'Not a fresh runner.' }
$msi = (Resolve-Path -LiteralPath (Join-Path $dist 'NiumaMemo-v1.0-Setup.msi')).Path
function Invoke-MsiCheck([string]$mode) {
    $log = Join-Path $env:RUNNER_TEMP "msi-$mode.log"
    $argsList = "/$mode `"$msi`" /qn /norestart /L*v `"$log`""
    $process = Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList $argsList -PassThru -Wait -WindowStyle Hidden
    if ($process.ExitCode -ne 0) {
        Select-String -LiteralPath $log -Pattern 'Return value 3|Error [0-9]+' -Context 3,1
        throw "Windows Installer failed ($mode): $($process.ExitCode)"
    }
}
$reference = Join-Path $env:RUNNER_TEMP 'NiumaPortable'
Expand-Archive -LiteralPath (Join-Path $dist 'NiumaMemo-v1.0-Portable.zip') -DestinationPath $reference
$names = @('LightNote.exe','LightNote.exe.config','LICENSE.txt')
Invoke-MsiCheck 'i'
$marker = Join-Path $folder 'Data\test-marker.txt'
try {
    if (!(Test-Path -LiteralPath $link)) { throw 'Missing Start menu shortcut.' }
    if (Test-Path -LiteralPath (Join-Path $folder 'Data')) { throw 'Unexpected pre-existing data.' }
    if (@(Get-ChildItem -LiteralPath $folder -Force).Count -ne $names.Count) { throw 'Unexpected MSI contents.' }
    foreach ($name in $names) {
        if ((Get-FileHash -LiteralPath (Join-Path $folder $name)).Hash -ne
            (Get-FileHash -LiteralPath (Join-Path $reference $name)).Hash) { throw "MSI mismatch: $name" }
    }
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
