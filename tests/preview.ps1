$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files = (Get-ChildItem -LiteralPath $root -Filter '*.cs' -File).FullName
$outDir = Join-Path $root 'dist\preview'
[void](New-Item -ItemType Directory -Force -Path $outDir)
$program = Join-Path $outDir 'Preview.exe'
$checks = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File).FullName
& $compiler /nologo /warnaserror+ /codepage:65001 /platform:x64 /target:exe /main:Preview /r:System.Runtime.Serialization.dll "/out:$program" $files $checks
if ($LASTEXITCODE -ne 0) { throw 'Preview compilation failed.' }
& $program $outDir
if ($LASTEXITCODE -ne 0) { throw 'Preview failed.' }
