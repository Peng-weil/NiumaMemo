#requires -Version 7.0
# Only the disposable test harness runs at build time. Application binaries come from Releases.
[CmdletBinding()]
param([switch]$CompileOnly)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$folder = if ($CompileOnly) {
    Join-Path $PSScriptRoot '..\.checks'
} else {
    if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
        $env:GITHUB_REPOSITORY -ne 'Peng-weil/NiumaMemo' -or $env:GITHUB_REF -ne 'refs/heads/qa/windows-v1-install') {
        throw 'Standard-account setup requires an isolated GitHub-hosted runner for the test branch.'
    }
    [Environment]::GetFolderPath('CommonDocuments')
}
$work = Join-Path $folder ('journey-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work
$exe = Join-Path $work 'ReleaseJourney.exe'
$refs = 'WPF\WindowsBase.dll', 'WPF\UIAutomationClient.dll', 'WPF\UIAutomationTypes.dll',
    'System.IO.Compression.FileSystem.dll','System.Web.Extensions.dll' |
    ForEach-Object { '/reference:' + (Join-Path $fx $_) }
& (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /target:exe "/out:$exe" @refs (Join-Path $PSScriptRoot 'ReleaseJourney.cs')
if ($LASTEXITCODE -ne 0) { throw 'Cannot build the test driver.' }
if ($CompileOnly) { Write-Output 'Test driver compiled, no install performed.'; return }

# The new local account exists only for this disposable VM. It has no GitHub credentials.
$name = 'NMQa' + [guid]::NewGuid().ToString('N').Substring(0,8)
$password = ConvertTo-SecureString ('Q9!' + [guid]::NewGuid().ToString('N') + 'az') -AsPlainText -Force
$account = New-LocalUser -Name $name -Password $password
$users = Get-LocalGroup -SID 'S-1-5-32-545'
if ($account.SID.Value -notin (Get-LocalGroupMember -Group $users).SID.Value) {
    Add-LocalGroupMember -Group $users -Member $account
}
$os = Get-CimInstance Win32_OperatingSystem
Write-Host "Launching under a new standard user on $($os.Caption) $($os.Version) $env:PROCESSOR_ARCHITECTURE"
# Leave the environment block unset so Windows derives it from this new profile.
$start = [Diagnostics.ProcessStartInfo]::new($exe)
$start.UserName = $name
$start.Domain = $env:COMPUTERNAME
$start.Password = $password
$start.UseShellExecute = $false
$start.LoadUserProfile = $true
$start.WorkingDirectory = $work
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$child = [Diagnostics.Process]::Start($start)
if (!$child.WaitForExit(360000)) { throw 'Timed out testing the downloads.' }
$log = Join-Path $env:SystemDrive "Users\$name\journey.txt"
if (!(Test-Path -LiteralPath $log)) { throw "No result under the test profile. Exit code $($child.ExitCode)" }
$report = Get-Content -LiteralPath $log -Encoding utf8
$report | Write-Output
# MSI is required on Windows clients. On servers, surface policy denial separately
# while still requiring the entire portable journey, without changing system policy.
if ($child.ExitCode -eq 25 -and $os.ProductType -eq 3 -and $report[-1] -eq 'PASS portable only, MSI blocked by policy') {
    Write-Host '::warning::Server policy denied MSI (1625). Only portable usage passed.'
    return
}
if ($child.ExitCode -ne 0 -or $report[-1] -notlike 'PASS independent storage*') { throw 'Release installation test failed.' }
