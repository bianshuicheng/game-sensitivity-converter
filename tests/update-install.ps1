# Offline, real process replacement in disposable folders under dist.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$outDir = Join-Path $root ('dist\update-install-' + [guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $outDir)
$sources = @('UpdateInstaller.cs', 'UpdateFeed.cs', 'Profiles.cs', 'tests\fixtures\UpdateHost.cs') |
    ForEach-Object { Join-Path $root $_ }

foreach ($version in 'OLD', 'NEW') {
    $output = Join-Path $outDir "$version.exe"
    & $compiler /nologo /codepage:65001 /warnaserror+ /platform:x64 /target:exe /r:System.Runtime.Serialization.dll "/define:$version" "/out:$output" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Update fixture compilation failed.' }
}
function Get-FixtureHash([string]$File) {
    (Get-FileHash -Algorithm SHA256 -LiteralPath $File).Hash
}
$oldHash = Get-FixtureHash (Join-Path $outDir 'OLD.exe')
$newHash = Get-FixtureHash (Join-Path $outDir 'NEW.exe')
foreach ($scenario in 'success', 'rollback') {
    $dir = Join-Path $outDir $scenario
    [void](New-Item -ItemType Directory -Path $dir)
    $app = Join-Path $dir 'Renamed Converter.exe'
    Copy-Item -LiteralPath (Join-Path $outDir 'OLD.exe') -Destination $app
    Copy-Item -LiteralPath (Join-Path $outDir 'NEW.exe') -Destination (Join-Path $dir 'next.tmp')
    if ($scenario -eq 'rollback') {
        [void](New-Item -ItemType File -Path (Join-Path $dir 'rollback.flag'))
    }
    & $app $newHash
    if ($LASTEXITCODE -ne 0) { throw "Old process failed during $scenario." }
    if ($scenario -eq 'success') {
        $deadline = [DateTime]::UtcNow.AddSeconds(20)
        while (-not (Test-Path -LiteralPath (Join-Path $dir 'child-ready'))) {
            if ([DateTime]::UtcNow -gt $deadline) { throw 'Updated process did not finish startup and cleanup.' }
            Start-Sleep -Milliseconds 100
        }
        if ((Get-FixtureHash $app) -ne $newHash) { throw 'Incorrect installed EXE.' }
    } else {
        if (-not (Test-Path -LiteralPath (Join-Path $dir 'child-failed'))) { throw 'Failure case did not launch.' }
        if ((Get-FixtureHash $app) -ne $oldHash) { throw 'Rollback did not restore the original EXE.' }
    }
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
