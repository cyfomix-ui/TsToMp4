[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
[xml]$project = Get-Content -LiteralPath (Join-Path $root 'Gui/TsToMp4Gui.csproj') -Raw
$version = [string]$project.Project.PropertyGroup.InformationalVersion
$name = 'TsToMp4-v' + $version + '-win-x64'
$stage = Join-Path $root ('dist/' + $name)
$zip = Join-Path $root ('dist/' + $name + '.zip')
if (Test-Path -LiteralPath $zip) { throw "配布ZIPが既に存在します: $zip" }
$exe = Join-Path $root 'release/TsToMp4Gui.exe'
$manual = Join-Path $root 'docs/TsToMp4-UserGuide-ja.pdf'
if (-not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $manual)) {
    throw '先にBuild.ps1とtools/build_manual.pyを実行してください。'
}
$actual = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion.Split('+')[0]
if ($actual -ne $version) { throw "配布EXEのバージョンが一致しません: $actual / $version" }
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item -LiteralPath $exe -Destination $stage
foreach ($file in @('README.md', 'README_GUI.md', 'CHANGELOG.md')) {
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $stage -Force
}
Copy-Item -LiteralPath (Join-Path $root 'docs') -Destination $stage -Recurse -Force
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entries = @($archive.Entries.FullName.Replace('\', '/'))
    foreach ($required in @('TsToMp4Gui.exe', 'README.md', 'docs/TsToMp4-UserGuide-ja.pdf', 'docs/images/main-window.png')) {
        if ($required -notin $entries) { throw "配布ZIPに必須ファイルがありません: $required" }
    }
} finally { $archive.Dispose() }
Get-FileHash -LiteralPath $zip -Algorithm SHA256 | ForEach-Object {
    [IO.File]::WriteAllText(($zip + '.sha256'), ($_.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($zip) + [Environment]::NewLine))
}
Write-Host "Release package: $zip"
