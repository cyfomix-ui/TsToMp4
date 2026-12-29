[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = $PSScriptRoot
[xml]$projectVersion = Get-Content -LiteralPath (Join-Path $root 'Gui/TsToMp4Gui.csproj') -Raw
$version = [string]$projectVersion.Project.PropertyGroup.InformationalVersion
$stamp = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, 'Tokyo Standard Time').ToString('yyyyMMdd_HHmmss')
$destination = Join-Path $root '_Oldsource'
[IO.Directory]::CreateDirectory($destination) | Out-Null
$archivePath = Join-Path $destination ('TsToMp4Gui_v' + $version + '_Source_' + $stamp + '.zip')
$files = @(Get-ChildItem -LiteralPath $root -File -Force | Where-Object { $_.Extension -in @('.ps1', '.md', '.json') -or $_.Name -in @('.gitignore', '.gitattributes') })
foreach ($folder in @('Gui', 'Gui.Tests', 'docs', 'tools')) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $folder))) { continue }
    $files += @(Get-ChildItem -LiteralPath (Join-Path $root $folder) -Recurse -File | Where-Object {
        $_.FullName -notmatch '[\\/](bin|obj|__pycache__)[\\/]' -and $_.Extension -in @('.cs', '.csproj', '.json', '.ico', '.png', '.md', '.pdf', '.py', '.txt')
    })
}
$zip = [IO.Compression.ZipFile]::Open($archivePath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
Write-Host ('Source archive: ' + $archivePath)
