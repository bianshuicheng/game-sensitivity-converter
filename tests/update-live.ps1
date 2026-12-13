# Opt-in public GitHub check. Download and hash the asset, never launch it.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or -not [Environment]::Is64BitProcess) {
    # Load the packaged .NET Framework application in the matching runtime.
    $system = if ([Environment]::Is64BitProcess) { 'System32' } else { 'Sysnative' }
    $desktop = Join-Path $env:WINDIR "$system\WindowsPowerShell\v1.0\powershell.exe"
    & $desktop -NoProfile -NonInteractive -File $PSCommandPath
    if ($LASTEXITCODE -ne 0) { throw 'Live update check failed.' }
    return
}

$dist = Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'
$exe = Join-Path $dist 'SensitivityConverter.exe'
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$feed = $assembly.GetType('UpdateFeed', $true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$check = $feed.GetMethod('Check', $flags)
$download = $feed.GetMethod('Download', $flags)
$token = [Threading.CancellationToken]::None
$temp = [IO.Path]::Combine($dist, 'update-live-' + [guid]::NewGuid().ToString('N') + '.tmp')

$stage = 'checking for a newer version'
try {
    $release = $check.Invoke($null, @([version]'0.0.0.0', $token))
    if ($null -eq $release) { throw 'No release returned.' }
    $fields = @{}
    foreach ($name in 'Tag', 'Version', 'Size', 'Sha256') {
        $fields[$name] = $release.GetType().GetField($name, 'Instance,NonPublic').GetValue($release)
    }
    $stage = 'comparing public release page metadata'
    $fallback = $feed.GetMethod('CheckPublicPage', $flags).Invoke($null, @([version]'0.0.0.0', $token))
    foreach ($name in $fields.Keys) {
        if ($fields[$name] -ne $fallback.GetType().GetField($name, 'Instance,NonPublic').GetValue($fallback)) {
            throw 'Public release metadata mismatch.'
        }
    }
    $stage = 'checking that the same version has no update'
    if ($null -ne $check.Invoke($null, @($fields.Version, $token))) { throw 'Unexpected update.' }
    $stage = 'downloading and verifying the GitHub asset'
    # Download uses CreateNew and cleans up its own partial files on failure.
    $download.Invoke($null, @($release, $temp, $null, $token))
    try {
        $stage = 'comparing asset size and SHA-256'
        $size = (Get-Item -LiteralPath $temp).Length
        $hash = (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash
        if ($size -ne $fields.Size -or $hash -ne $fields.Sha256) { throw 'Asset mismatch.' }
    } finally {
        [IO.File]::Delete($temp)
    }
} catch {
    # Do not print transport exceptions containing signed redirect URLs.
    throw "Live update check failed while $stage ($($_.Exception.GetBaseException().GetType().Name))."
}
Write-Output "Verified $($fields.Tag), $size bytes, SHA-256 $hash. Public metadata and same-version checks passed."
