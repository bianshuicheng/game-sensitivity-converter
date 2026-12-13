$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows x64 with .NET Framework 4.8 is required.' }
$outputDir = Join-Path $PSScriptRoot 'dist'
[void](New-Item -ItemType Directory -Force -Path $outputDir)
$output = Join-Path $outputDir 'SensitivityConverter.exe'
$files = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name).FullName
& $compiler /nologo /warnaserror+ /codepage:65001 /platform:x64 /target:winexe /optimize+ /r:System.Runtime.Serialization.dll "/out:$output" $files
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Get-FileHash -LiteralPath $output -Algorithm SHA256
