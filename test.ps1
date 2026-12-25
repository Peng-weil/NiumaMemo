[CmdletBinding()]
param([string] $OutputDirectory = (Join-Path $PSScriptRoot '.checks'))

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
$run = Join-Path $root ('run-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
$bin = Join-Path $run 'app'
$data = Join-Path $run 'isolated-data'
$report = Join-Path $run 'checks.txt'
$null = New-Item -ItemType Directory -Path $run -Force
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $bin
$exe = Join-Path $bin 'LightNote.exe'
$opts = '--self-test "' + $report + '" --data-dir "' + $data + '"'
$test = Start-Process -FilePath $exe -ArgumentList $opts -WindowStyle Hidden -PassThru
if (-not $test.WaitForExit(180000)) { throw "Test timeout. See $run" }
if (-not (Test-Path -LiteralPath $report)) { throw "No test report. See $run" }
$lines = Get-Content -LiteralPath $report -Encoding UTF8
if ($test.ExitCode -ne 0 -or $lines[-1] -notmatch '^ALL [0-9]+ CHECKS PASSED$') {
    $lines | Select-Object -Last 15
    throw "Test failure. See $report"
}
if (Test-Path -LiteralPath (Join-Path $bin 'Data')) { throw 'Test used the portable data directory.' }
Write-Output $lines[-1]
Write-Output $report
