[CmdletBinding()]
param([string] $OutputDirectory = (Join-Path $PSScriptRoot '.checks'), [switch]$NoLocalUpdate)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
$run = Join-Path $root ('run-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
$bin = Join-Path $run 'app'
$null = New-Item -ItemType Directory -Path $run -Force
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $bin -NoLocalUpdate
. (Join-Path $PSScriptRoot 'packaging\local-install.ps1')
Test-NiumaBuild -Run $run
if (!$NoLocalUpdate) {
    $destination = Get-NiumaInstallRoot
    if ($destination) { Publish-NiumaLocalBuild -Bin $bin -Destination $destination }
}
