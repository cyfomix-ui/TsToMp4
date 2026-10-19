$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'release/TsToMp4Gui.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Run Build.ps1 first.' }
Start-Process -FilePath $exe -WindowStyle Normal
