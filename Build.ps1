[CmdletBinding()]
param([switch]$Run, [string]$OutputDirectory = (Join-Path $PSScriptRoot 'release'))
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Gui/TsToMp4Gui.csproj'
$destination = [IO.Path]::GetFullPath($OutputDirectory)
dotnet publish $project -c Release -r win-x64 --self-contained true -o $destination /p:IncludeNativeLibrariesForSelfExtract=true /p:PublishSingleFile=true /p:PublishTrimmed=false /p:EnableCompressionInSingleFile=true
if ($LASTEXITCODE -ne 0) { throw 'GUI build failed.' }
foreach ($name in @('README.md', 'README_GUI.md', 'CHANGELOG.md')) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot $name)) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $destination -Force
    }
}
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'docs')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs') -Destination $destination -Recurse -Force
}
Write-Host ('Published: ' + (Join-Path $destination 'TsToMp4Gui.exe'))
if ($Run) { Start-Process -FilePath (Join-Path $destination 'TsToMp4Gui.exe') -WindowStyle Normal }
