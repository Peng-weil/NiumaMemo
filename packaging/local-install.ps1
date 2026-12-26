# Per-user opt-in. No network, start-up tasks, or user data copying.
function Get-NiumaInstallRoot {
    if ($env:CI -or $env:GITHUB_ACTIONS -or !$env:USERPROFILE) { return }
    $optIn = Join-Path $env:USERPROFILE 'AppData\Local\NiumaMemo\development-install.path'
    if (!(Test-Path -LiteralPath $optIn -PathType Leaf)) { return }
    $target = [IO.File]::ReadAllText($optIn).Trim()
    if ($target -notmatch '^[A-Za-z]:\\' -or [IO.Path]::GetFileName($target) -ne 'NiumaMemo') {
        throw 'Invalid Niuma Memo local build destination.'
    }
    $target = [IO.Path]::GetFullPath($target)
    if (!(Test-Path -LiteralPath (Join-Path $target 'NiumaMemo.exe') -PathType Leaf)) {
        throw "Niuma Memo local installation not found: $target"
    }
    return $target
}

function Test-NiumaBuild {
    param([string]$Run)
    $bin = Join-Path $Run 'app'
    $report = Join-Path $Run 'checks.txt'
    $data = Join-Path $Run 'isolated-data'
    $exe = Join-Path $bin 'LightNote.exe'
    $opts = '--self-test "' + $report + '" --data-dir "' + $data + '"'
    $test = Start-Process -FilePath $exe -ArgumentList $opts -WindowStyle Hidden -PassThru
    if (!$test.WaitForExit(180000)) { throw "Test timeout. See $Run" }
    if (!(Test-Path -LiteralPath $report)) { throw "No test report. See $Run" }
    $lines = Get-Content -LiteralPath $report -Encoding UTF8
    if ($test.ExitCode -ne 0 -or $lines[-1] -notmatch '^ALL [1-9][0-9]* CHECKS PASSED$') {
        $lines | Select-Object -Last 15
        throw "Test failure. See $report"
    }
    if (Test-Path -LiteralPath (Join-Path $bin 'Data')) { throw 'Test used the portable data directory.' }
    Write-Output $lines[-1]
    Write-Output $report
}

function Publish-NiumaLocalBuild {
    param([string]$Bin, [string]$Destination)
    $exe = Get-Item -LiteralPath (Join-Path $Bin 'LightNote.exe')
    $version = [version]$exe.VersionInfo.FileVersion
    $files = @('LightNote.exe', 'LightNote.exe.config', 'LICENSE.txt')
    $hashes = @{}
    foreach ($file in $files) {
        $hashes[$file] = (Get-FileHash -LiteralPath (Join-Path $Bin $file) -Algorithm SHA256).Hash
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::ASCII.GetBytes(($hashes[$files] -join ''))
        $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').Substring(0, 20)
    } finally { $sha.Dispose() }
    $id = "$version-$hash"
    $active = Join-Path $Destination 'active.txt'
    $previous = Join-Path $Destination 'previous.txt'
    $versions = Join-Path $Destination 'versions'
    $release = Join-Path $versions $id
    $lock = [IO.File]::Open((Join-Path $Destination 'update.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        $current = ''
        if ([IO.File]::Exists($active)) {
            $current = [IO.File]::ReadAllText($active).Trim()
            if ($current -notmatch '^(\d+\.\d+\.\d+\.\d+)-[A-F0-9]{20}$') { throw 'Invalid active build.' }
            if ([version]$Matches[1] -gt $version) { throw 'A newer version is already installed. Skipping downgrade.' }
        }
        foreach ($dir in @($Destination, $versions, $release)) {
            if (![IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
            if ((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Unexpected linked installation folder: $dir"
            }
        }
        foreach ($file in $files) {
            $dest = Join-Path $release $file
            if (![IO.File]::Exists($dest)) { [IO.File]::Copy((Join-Path $Bin $file), $dest, $false) }
            if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $hashes[$file]) {
                throw "Local copy verification failed: $file"
            }
        }
        if ($id -ne $current) {
            # Switch only after every file has been copied and verified. Never touch Data.
            $pending = Join-Path $Destination ('active-' + [Guid]::NewGuid().ToString('N') + '.tmp')
            [IO.File]::WriteAllText($pending, $id, [Text.Encoding]::ASCII)
            if ($current) { [IO.File]::Replace($pending, $active, $previous, $true) }
            else { [IO.File]::Move($pending, $active) }
        }
        Write-Host "Niuma Memo $($exe.VersionInfo.ProductVersion) -> $Destination ($id)"
    } finally { $lock.Dispose() }
}
