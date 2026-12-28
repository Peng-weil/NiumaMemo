#requires -Version 7.0
[CmdletBinding()]
param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist'))

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ((Test-Path -LiteralPath $dest) -and (Get-ChildItem -LiteralPath $dest -Force)) {
    throw 'Choose an empty release directory.'
}
$null = New-Item -ItemType Directory -Path $dest -Force
$run = Join-Path $root ('.checks\p-' + [guid]::NewGuid().ToString('N').Substring(0,12))
& (Join-Path $root 'test.ps1') -OutputDirectory $run -NoLocalUpdate
$bin = Join-Path (Get-ChildItem -LiteralPath $run -Directory -Filter 'run-*').FullName 'app'

# Package only the listed files from the successful test run, never an active installation.
$names = @('LightNote.exe','LightNote.exe.config','LICENSE.txt')
$files = @($names | ForEach-Object { Join-Path $bin $_ })
if ((Get-FileHash -LiteralPath (Join-Path $bin 'LICENSE.txt')).Hash -ne
    (Get-FileHash -LiteralPath (Join-Path $root 'LICENSE')).Hash) { throw 'Build license differs from LICENSE.' }
$zip = Join-Path $dest 'NiumaMemo-v1.3.1-Portable.zip'
$msi = Join-Path $dest 'NiumaMemo-v1.3.1-Setup.msi'
Compress-Archive -LiteralPath $files -DestinationPath $zip -CompressionLevel Optimal
& (Join-Path $PSScriptRoot 'build-msi.ps1') -BinDirectory $bin -OutputPath $msi

$unpacked = Join-Path $run 'portable'
Expand-Archive -LiteralPath $zip -DestinationPath $unpacked
if (@(Get-ChildItem -LiteralPath $unpacked -Force).Count -ne $names.Count) { throw 'Unexpected ZIP contents.' }
foreach ($name in $names) {
    if ((Get-FileHash -LiteralPath (Join-Path $bin $name)).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $unpacked $name)).Hash) { throw "ZIP mismatch: $name" }
}
$lines = @($msi,$zip) | ForEach-Object {
    (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($_)
}
[IO.File]::WriteAllLines((Join-Path $dest 'SHA256SUMS.txt'), [string[]]$lines, [Text.Encoding]::ASCII)
$lines
