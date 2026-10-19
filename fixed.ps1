param(
    [string]$InputDir = ".",
    [string]$Pattern = "*.mp4",

    # ここを調整:
    # 例) いまのMP4が「音が1.2秒遅い」なら -1.2 を試す
    # 例) いまのMP4が「音が1.2秒早い」なら  1.2 を試す
    [double]$FixOffsetSec = 1.2,

    [string]$Ffmpeg = "ffmpeg.exe"
)

$files = Get-ChildItem -Path $InputDir -Filter $Pattern -File |
         Where-Object { $_.Name -notmatch '_fixed\.mp4$' }

if (-not $files) {
    Write-Host "対象ファイルが見つかりません: $InputDir\$Pattern"
    exit 0
}

foreach ($f in $files) {
    $inPath  = $f.FullName
    $outPath = Join-Path $f.DirectoryName ($f.BaseName + "_fixed.mp4")

    Write-Host "処理中: $($f.Name)"
    Write-Host "  補正値(FixOffsetSec): $FixOffsetSec sec"

    # 方法A: 音声だけ別入力にして offset をかけ、映像は元のままコピー
    # -c copy で再エンコードなし（高速）
    & $Ffmpeg -y `
        -i $inPath `
        -itsoffset $FixOffsetSec -i $inPath `
        -map 0:v:0 `
        -map 1:a:0? `
        -c:v copy -c:a copy `
        -movflags +faststart `
        $outPath

    if ($LASTEXITCODE -ne 0) {
        Write-Warning "失敗: $($f.Name)"
    } else {
        Write-Host "  完了 -> $outPath"
    }
}