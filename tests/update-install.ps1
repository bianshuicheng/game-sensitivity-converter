# Offline, real process replacement in disposable folders under dist.
param(
    [ValidateSet('success', 'rollback', 'timeout')]
    [string[]]$Scenarios = @('success', 'rollback', 'timeout'),
    [string]$InstallerSource
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outDir = Join-Path $root ('dist\update-install-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $outDir)
Write-Output "Fixture files: $outDir"
if (-not $InstallerSource) { $InstallerSource = Join-Path $root 'UpdateInstaller.cs' }
$sources = @('UpdateFeed.cs', 'Profiles.cs', 'tests\fixtures\UpdateHost.cs') |
    ForEach-Object { Join-Path $root $_ }
$sources += (Resolve-Path -LiteralPath $InstallerSource).Path

foreach ($version in 'OLD', 'NEW') {
    $output = Join-Path $outDir "$version.exe"
    & $compiler /nologo /codepage:65001 /warnaserror+ /platform:x64 /target:exe /r:System.Runtime.Serialization.dll "/define:$version" "/out:$output" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Update fixture compilation failed.' }
}
function Get-FixtureHash([string]$File) {
    (Get-FileHash -Algorithm SHA256 -LiteralPath $File).Hash
}
function Invoke-Fixture([string]$File, [string]$Argument) {
    $folder = Split-Path -Parent $File
    $hostProcess = Start-Process -FilePath $File -WorkingDirectory $folder -ArgumentList $Argument -WindowStyle Hidden -PassThru
    try {
        [void]$hostProcess.Handle
        if (-not $hostProcess.WaitForExit(60000)) {
            $hostProcess.Kill()
            [void]$hostProcess.WaitForExit(5000)
            throw 'Fixture exceeded its 60 second deadline.'
        }
        if ($hostProcess.ExitCode -ne 0) {
            Get-ChildItem -LiteralPath $folder -Filter '*.error' | ForEach-Object { Get-Content -LiteralPath $_.FullName }
            throw "Fixture failed with exit code $($hostProcess.ExitCode)."
        }
    } finally { $hostProcess.Dispose() }
}

function Get-FixtureChild([string]$Folder) {
    $marker = Join-Path $Folder 'child.id'
    if (-not (Test-Path -LiteralPath $marker)) { return }
    $identity = Get-Content -LiteralPath $marker
    $child = Get-Process -Id ([int]$identity[0]) -ErrorAction SilentlyContinue
    if ($null -eq $child) { return }
    try {
        [void]$child.Handle
        if (-not $child.HasExited -and $child.StartTime.ToUniversalTime().Ticks -eq [long]$identity[1]) { return $child }
    } catch { if (-not $child.HasExited) { throw } }
    $child.Dispose()
}

$oldHash = Get-FixtureHash (Join-Path $outDir 'OLD.exe')
$newHash = Get-FixtureHash (Join-Path $outDir 'NEW.exe')
foreach ($scenario in $Scenarios) {
    $dir = Join-Path $outDir $scenario
    [void](New-Item -ItemType Directory -Path $dir)
    $app = Join-Path $dir 'Renamed Converter.exe'
    Copy-Item -LiteralPath (Join-Path $outDir 'OLD.exe') -Destination $app
    Copy-Item -LiteralPath (Join-Path $outDir 'NEW.exe') -Destination (Join-Path $dir 'next.tmp')
    if ($scenario -ne 'success') {
        [void](New-Item -ItemType File -Path (Join-Path $dir "$scenario.flag"))
    }
    $child = $null
    try {
        Invoke-Fixture $app $newHash
        $child = Get-FixtureChild $dir
        if ($scenario -eq 'success') {
            if ($null -eq $child) { throw 'Confirmed child did not survive the update.' }
            $deadline = [DateTime]::UtcNow.AddSeconds(20)
            while (-not (Test-Path -LiteralPath (Join-Path $dir 'child-ready'))) {
                if ($child.HasExited -or [DateTime]::UtcNow -gt $deadline) { throw 'Updated process did not finish startup and cleanup.' }
                Start-Sleep -Milliseconds 100
            }
            if ($child.HasExited -or (Get-FixtureHash $app) -ne $newHash) { throw 'Incorrect or stopped installed EXE.' }
            [IO.File]::WriteAllText((Join-Path $dir 'release-child'), '')
            if (-not $child.WaitForExit(5000) -or $child.ExitCode -ne 0) { throw 'Confirmed child failed to close normally.' }
        } else {
            if ($null -ne $child) { throw 'Unconfirmed child survived rollback.' }
            $elapsed = Get-Content -LiteralPath (Join-Path $dir 'recovered')
            Write-Output "$scenario returned in $elapsed ms. Child exited and old instance saved and reloaded the profile."
            $previous = @(Get-ChildItem -LiteralPath $dir -Filter '*.bak' -File)
            if ((Get-FixtureHash $app) -ne $oldHash -or $previous.Count -ne 1 -or
                (Get-FixtureHash $previous[0].FullName) -ne $oldHash) { throw 'Incorrect restored EXE or backup.' }
            Invoke-Fixture $app '--verify-restored'
            if ((Get-Content -LiteralPath (Join-Path $dir 'restored-started')) -ne '1.0') { throw 'Restored EXE failed to restart.' }
        }
    } finally {
        # No PID-based kill. Release a surviving test double only AFTER the assertions.
        if ($null -eq $child) { $child = Get-FixtureChild $dir }
        if ($null -ne $child) {
            [IO.File]::WriteAllText((Join-Path $dir 'release-child'), '')
            if (-not $child.WaitForExit(5000)) { Write-Warning 'Fixture watchdog will release the test child.' }
            $child.Dispose()
        }
    }
    if (Get-ChildItem -LiteralPath $dir -Filter '*.tmp' -File -Force) { throw 'Unexpected temporary file after update.' }
    $before = Get-FixtureHash (Join-Path $dir 'before.xml')
    $backups = @(Get-ChildItem -LiteralPath (Join-Path $dir 'Backups') -Filter 'profiles-v2-*.xml' -File)
    if ($backups.Count -ne 1 -or (Get-FixtureHash $backups[0].FullName) -ne $before) {
        throw "Invalid profile backup during $scenario."
    }
    if ((Get-FixtureHash (Join-Path $dir 'profiles-v2.xml')) -ne $before) {
        throw "Profile changed during $scenario."
    }
    Write-Output "Verified $scenario, executable hash, original game data and backup."
}
