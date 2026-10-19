# tstomp4_quality_beststream_v4.ps1
# TS -> MP4 変換スクリプト（画質改善 + フルセグ自動選択版）
#
# 主な変更点:
#   - ffprobe で TS 内の映像ストリームを調べ、最大解像度の映像を自動選択
#   - 音声も選択した映像と同じ Program 側から自動選択
#     例: ワンセグ 320x180(#0:4) ではなく、フルセグ 1440x1080(#0:11) + 音声(#0:12) を選ぶ
#   - analyzeduration / probesize を増やして TS 解析の取りこぼしを減らす
#   - 既定では元解像度を維持（scaleMode keep）
#   - 1ファイルだけでも確実に配列として扱う
#   - 退避先 TS フォルダに同名ファイルがある場合は _001 などを付けて退避
#   - codec_type 等が欠けた不明ストリームが混ざっても落ちないように修正
#   - v4: PowerShell ParserError 回避のため、Sort-Object の複雑な式を単純な foreach 選択に変更
#
# 実行例:
#   .\tstomp4_quality_beststream.ps1
#   .\tstomp4_quality_beststream.ps1 -inputDirectory "X:\_Tvs\TS"
#   .\tstomp4_quality_beststream.ps1 -inputDirectory "X:\_Tvs\TS" -probeOnly $true
#   .\tstomp4_quality_beststream.ps1 -inputDirectory "X:\_Tvs\TS" -videoEncoder x264
#   .\tstomp4_quality_beststream.ps1 -inputDirectory "X:\_Tvs\TS" -scaleMode fhd
#
# 実行ポリシーでブロックされる場合:
#   powershell -ExecutionPolicy Bypass -File .\tstomp4_quality_beststream.ps1

param(
    [Parameter(Mandatory=$false)]
    [string]$inputDirectory = "W:\_Tvs",

    # ffmpeg.exe のフルパス。PATH が通っているなら "ffmpeg" のままでOK。
    [Parameter(Mandatory=$false)]
    [string]$ffmpegPath = "ffmpeg",

    # ffprobe.exe のフルパス。空なら ffmpeg と同じ場所、または PATH から探す。
    [Parameter(Mandatory=$false)]
    [string]$ffprobePath = "",

    # $true にすると変換せず、各TSで選ばれる映像/音声ストリームだけ表示する。
    [Parameter(Mandatory=$false)]
    [bool]$probeOnly = $false,

    # 音声を何秒ずらすか。負の値で「早める」。
    [Parameter(Mandatory=$false)]
    [double]$audioOffsetSec = 0,

    # インタレ解除。地デジ/BS TS はインタレ素材が多いので既定 true。
    [Parameter(Mandatory=$false)]
    [bool]$deinterlace = $true,

    # 映像エンコーダ:
    #   auto  : 実動作を確認して NVIDIA / AMD / Intel / CPU の順に自動選択
    #   nvenc : NVIDIA GPU。HEVC NVENC があれば優先、なければ H.264 NVENC
    #   amf   : AMD GPU。HEVC AMF を優先、なければ H.264 AMF
    #   qsv   : Intel GPU。HEVC QSV があれば優先、なければ H.264 QSV
    #   x265  : CPU HEVC。遅いが圧縮効率高め
    #   x264  : CPU H.264。互換性高め
    [Parameter(Mandatory=$false)]
    [ValidateSet("auto", "nvenc", "amf", "qsv", "x265", "x264")]
    [string]$videoEncoder = "auto",

    # 画質モード:
    #   quality  : 画質優先。ファイルサイズ大きめ
    #   balanced : バランス
    #   small    : 小容量優先
    [Parameter(Mandatory=$false)]
    [ValidateSet("quality", "balanced", "small")]
    [string]$qualityMode = "quality",

    # 解像度処理:
    #   keep : 元解像度を維持。既定。無駄な再スケールを避ける
    #   fhd  : 1920x1080 に変換して setsar=1
    #   hd   : 1280x720 に変換して setsar=1
    [Parameter(Mandatory=$false)]
    [ValidateSet("keep", "fhd", "hd")]
    [string]$scaleMode = "keep",

    # 変換済み TS を移動するか。
    [Parameter(Mandatory=$false)]
    [bool]$moveProcessedTs = $true,

    # 終了時に Enter 待ちするか。ダブルクリック運用なら true が便利。
    [Parameter(Mandatory=$false)]
    [bool]$pauseOnExit = $true,

    # GPU判定のみ実行。TSの変換・移動や出力フォルダ作成は行わない。
    [switch]$encoderCheckOnly,

    # GUIワーカーから既存の解析・エンコーダ関数を再利用する。
    [switch]$libraryOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Pause-IfNeeded {
    if ($pauseOnExit) {
        Read-Host -Prompt "Press Enter to exit" | Out-Null
    }
}

function Resolve-CommandPath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $null
    }

    if (Test-Path -LiteralPath $Path) {
        return (Resolve-Path -LiteralPath $Path).Path
    }

    $cmd = Get-Command $Path -ErrorAction SilentlyContinue
    if (-not $cmd) {
        throw "コマンドが見つかりません: $Path"
    }

    return $cmd.Source
}

function Resolve-FfprobePath {
    param(
        [string]$FfmpegExe,
        [string]$RequestedFfprobe
    )

    if (-not [string]::IsNullOrWhiteSpace($RequestedFfprobe)) {
        return (Resolve-CommandPath -Path $RequestedFfprobe)
    }

    $ffmpegDir = [System.IO.Path]::GetDirectoryName($FfmpegExe)
    if (-not [string]::IsNullOrWhiteSpace($ffmpegDir)) {
        $candidateExe = Join-Path $ffmpegDir "ffprobe.exe"
        if (Test-Path -LiteralPath $candidateExe) {
            return (Resolve-Path -LiteralPath $candidateExe).Path
        }

        $candidate = Join-Path $ffmpegDir "ffprobe"
        if (Test-Path -LiteralPath $candidate) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    return (Resolve-CommandPath -Path "ffprobe")
}


function Get-ObjectPropertyValue {
    param(
        $Object,
        [string]$Name,
        $Default = $null
    )

    if ($null -eq $Object) { return $Default }

    $prop = $Object.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $Default }

    return $prop.Value
}

function Convert-ToInt64Safe {
    param($Value)

    if ($null -eq $Value) { return 0 }
    $s = [string]$Value
    if ([string]::IsNullOrWhiteSpace($s)) { return 0 }

    $n = 0L
    if ([Int64]::TryParse($s, [ref]$n)) { return $n }
    return 0
}

function Format-StreamDescription {
    param($Stream)

    if ($null -eq $Stream) { return "none" }

    $idx = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $Stream -Name "index" -Default 0)
    $codec = [string](Get-ObjectPropertyValue -Object $Stream -Name "codec_name" -Default "unknown")
    $type = [string](Get-ObjectPropertyValue -Object $Stream -Name "codec_type" -Default "unknown")

    if ($type -eq "video") {
        $w = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $Stream -Name "width" -Default 0)
        $h = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $Stream -Name "height" -Default 0)
        $dar = [string](Get-ObjectPropertyValue -Object $Stream -Name "display_aspect_ratio" -Default "")
        $sar = [string](Get-ObjectPropertyValue -Object $Stream -Name "sample_aspect_ratio" -Default "")
        return ("#0:{0} {1} {2}x{3} SAR={4} DAR={5}" -f $idx, $codec, $w, $h, $sar, $dar)
    }

    if ($type -eq "audio") {
        $channels = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $Stream -Name "channels" -Default 0)
        $br = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $Stream -Name "bit_rate" -Default 0)
        $rate = [string](Get-ObjectPropertyValue -Object $Stream -Name "sample_rate" -Default "")
        return ("#0:{0} {1} {2}Hz {3}ch {4}bps" -f $idx, $codec, $rate, $channels, $br)
    }

    return ("#0:{0} {1} {2}" -f $idx, $type, $codec)
}

function Resolve-VideoEncoder {
    param(
        [string]$Path,
        [string]$Requested,
        [string]$Mode = "quality"
    )

    # -encoders はビルドの対応一覧。GPU・ドライバの実動作は別途確認する。
    $encoderLines = @(& $Path -hide_banner -encoders 2>$null)
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg のエンコーダ一覧を取得できません。" }
    $available = @{}
    foreach ($line in $encoderLines) {
        if ([string]$line -match '^\s*V\S{5}\s+(\S+)\s') {
            $available[$Matches[1]] = $true
        }
    }

    try {
        $gpuNames = @(Get-CimInstance Win32_VideoController -ErrorAction Stop |
            ForEach-Object { $_.Name })
        Write-Host ("Detected GPUs  : " + ($gpuNames -join " / "))
    }
    catch {
        Write-Warning "GPU名を取得できません。エンコード実動作テストで判定します。"
    }

    switch ($Requested) {
        "nvenc" { $candidates = @("hevc_nvenc", "h264_nvenc") }
        "amf"   { $candidates = @("hevc_amf", "h264_amf") }
        "qsv"   { $candidates = @("hevc_qsv", "h264_qsv") }
        "x265"  { $candidates = @("libx265") }
        "x264"  { $candidates = @("libx264") }
        default {
            # NVIDIA -> AMD -> Intel -> CPU。各GPU内ではHEVCを優先する。
            $candidates = @("hevc_nvenc", "h264_nvenc", "hevc_amf", "h264_amf",
                "hevc_qsv", "h264_qsv", "libx264", "libx265")
        }
    }

    foreach ($candidate in $candidates) {
        if (-not $available.ContainsKey($candidate)) {
            Write-Host "Encoder check  : $candidate (ffmpeg非対応)"
            continue
        }
        Write-Host "Encoder check  : $candidate ($Mode 設定で実動作確認)"
        $testVideoArgs = @(Get-VideoArgs -Encoder $candidate -Mode $Mode)
        $testArgs = @("-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "lavfi", "-i", "color=c=black:s=1280x720:r=30",
            "-frames:v", "3", "-an") + $testVideoArgs + @("-f", "null", "-")

        # Windows PowerShell 5.1でもstderrを診断として受け取り、終了コードで判定する。
        $savedErrorAction = $ErrorActionPreference
        $PSNativeCommandUseErrorActionPreference = $false
        try {
            $ErrorActionPreference = "Continue"
            $testOutput = @(& $Path @testArgs 2>&1)
            $testCode = $LASTEXITCODE
        }
        finally {
            $ErrorActionPreference = $savedErrorAction
        }
        if ($testCode -eq 0) {
            Write-Host "Encoder selected: $candidate (実動作OK)"
            return $candidate
        }
        $reason = ($testOutput | ForEach-Object { [string]$_ }) -join " "
        Write-Warning "エンコーダ $candidate は使用できません (exit=$testCode): $reason"
    }

    throw "指定 '$Requested' で実動作する映像エンコーダがありません。上記のGPU・ドライバ診断を確認してください。"
}
function Get-UniquePath {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        return $Path
    }

    $dir  = [System.IO.Path]::GetDirectoryName($Path)
    $name = [System.IO.Path]::GetFileNameWithoutExtension($Path)
    $ext  = [System.IO.Path]::GetExtension($Path)

    for ($i = 1; $i -lt 10000; $i++) {
        $candidate = Join-Path $dir ("{0}_{1:000}{2}" -f $name, $i, $ext)
        if (-not (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
    }

    throw "重複しないファイル名を作れませんでした: $Path"
}

function Get-VideoArgs {
    param(
        [string]$Encoder,
        [string]$Mode
    )

    switch ($Encoder) {
        "hevc_amf" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "hevc_amf", "-quality", "quality", "-rc", "cbr", "-b:v", "8M",  "-maxrate", "12M", "-bufsize", "24M", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "hevc_amf", "-quality", "balanced", "-rc", "cbr", "-b:v", "6M",  "-maxrate", "9M",  "-bufsize", "18M", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "hevc_amf", "-quality", "speed",    "-rc", "cbr", "-b:v", "4.5M", "-maxrate", "7M",  "-bufsize", "14M", "-pix_fmt", "yuv420p") }
            }
        }
        "h264_amf" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "h264_amf", "-quality", "quality", "-rc", "cbr", "-b:v", "10M", "-maxrate", "15M", "-bufsize", "30M", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "h264_amf", "-quality", "balanced", "-rc", "cbr", "-b:v", "8M",  "-maxrate", "12M", "-bufsize", "24M", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "h264_amf", "-quality", "speed",    "-rc", "cbr", "-b:v", "6M",  "-maxrate", "9M",  "-bufsize", "18M", "-pix_fmt", "yuv420p") }
            }
        }
        "hevc_nvenc" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "hevc_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "23", "-b:v", "8M",  "-maxrate", "12M",  "-bufsize", "24M", "-profile:v", "main", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "hevc_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "25", "-b:v", "6M",  "-maxrate", "9M",   "-bufsize", "18M", "-profile:v", "main", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "hevc_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "27", "-b:v", "4.5M", "-maxrate", "7M",   "-bufsize", "14M", "-profile:v", "main", "-pix_fmt", "yuv420p") }
            }
        }
        "hevc_qsv" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "hevc_qsv", "-preset", "medium", "-b:v", "8M",   "-maxrate", "12M", "-bufsize", "24M", "-profile:v", "main", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "hevc_qsv", "-preset", "medium", "-b:v", "6M",   "-maxrate", "9M",  "-bufsize", "18M", "-profile:v", "main", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "hevc_qsv", "-preset", "medium", "-b:v", "4.5M", "-maxrate", "7M",  "-bufsize", "14M", "-profile:v", "main", "-pix_fmt", "yuv420p") }
            }
        }
        "h264_nvenc" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "21", "-b:v", "10M", "-maxrate", "15M", "-bufsize", "30M", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "23", "-b:v", "8M",  "-maxrate", "12M", "-bufsize", "24M", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-cq", "25", "-b:v", "6M",  "-maxrate", "9M",  "-bufsize", "18M", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
            }
        }
        "h264_qsv" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "h264_qsv", "-preset", "medium", "-b:v", "10M", "-maxrate", "15M", "-bufsize", "30M", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "h264_qsv", "-preset", "medium", "-b:v", "8M",  "-maxrate", "12M", "-bufsize", "24M", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "h264_qsv", "-preset", "medium", "-b:v", "6M",  "-maxrate", "9M",  "-bufsize", "18M", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
            }
        }
        "libx265" {
            switch ($Mode) {
                "quality"  { return @("-c:v", "libx265", "-preset", "slow",   "-crf", "22", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "libx265", "-preset", "medium", "-crf", "24", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "libx265", "-preset", "medium", "-crf", "26", "-pix_fmt", "yuv420p") }
            }
        }
        default {
            switch ($Mode) {
                "quality"  { return @("-c:v", "libx264", "-preset", "slow",   "-crf", "20", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
                "balanced" { return @("-c:v", "libx264", "-preset", "medium", "-crf", "22", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
                "small"    { return @("-c:v", "libx264", "-preset", "medium", "-crf", "23", "-profile:v", "high", "-level", "4.1", "-pix_fmt", "yuv420p") }
            }
        }
    }

    throw "映像エンコード設定を作れませんでした: encoder=$Encoder mode=$Mode"
}

function Get-BestStreamSelection {
    param(
        [string]$ProbePath,
        [string]$FilePath
    )

    # 日本の放送TSでは program.tags.service_name に文字化け/不正文字が混じり、
    # ConvertFrom-Json が失敗することがある。
    # そのため -show_programs は使わず、stream 情報だけで本放送を選ぶ。
    $probeArgs = @(
        "-hide_banner",
        "-v", "error",
        "-analyzeduration", "100M",
        "-probesize", "100M",
        "-print_format", "json",
        "-show_entries", "stream=index,codec_type,codec_name,width,height,sample_aspect_ratio,display_aspect_ratio,avg_frame_rate,field_order,channels,sample_rate,bit_rate",
        "-show_streams",
        $FilePath
    )

    $jsonText = (& $ProbePath @probeArgs 2>$null) -join "`n"
    if ([string]::IsNullOrWhiteSpace($jsonText)) {
        throw "ffprobe でストリーム情報を取得できませんでした: $FilePath"
    }

    try {
        $probe = $jsonText | ConvertFrom-Json
    }
    catch {
        # 念のため JSON 解析に失敗した場合でも、原因調査しやすいよう先頭だけ出す。
        $sample = $jsonText
        if ($sample.Length -gt 500) { $sample = $sample.Substring(0, 500) }
        throw "ffprobe JSON の解析に失敗しました。stream情報だけ取得する設定でも失敗しています。先頭: $sample"
    }

    $allStreams = @($probe.streams | Where-Object { $null -ne $_ })

    $videoStreams = @($allStreams | Where-Object {
        ([string](Get-ObjectPropertyValue -Object $_ -Name "codec_type" -Default "")) -eq "video" -and
        (Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $_ -Name "width" -Default 0)) -gt 0 -and
        (Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $_ -Name "height" -Default 0)) -gt 0
    })

    if ($videoStreams.Count -eq 0) {
        throw "有効な映像ストリームが見つかりません: $FilePath"
    }

    # 最大解像度を選ぶ。これにより 320x180 のワンセグではなく 1440x1080 / 1920x1080 を優先する。
    # Sort-Object の複雑な計算式は PowerShell 5.1 でパーサエラーになりやすいので、単純なループで選ぶ。
    $bestVideo = $null
    $bestVideoArea = -1L
    $bestVideoBitrate = -1L
    $bestVideoTieIndex = [Int64]::MaxValue

    foreach ($v in $videoStreams) {
        $idx = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $v -Name "index" -Default 999999)
        $w   = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $v -Name "width" -Default 0)
        $h   = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $v -Name "height" -Default 0)
        $br  = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $v -Name "bit_rate" -Default 0)
        $area = $w * $h

        $take = $false
        if ($null -eq $bestVideo) {
            $take = $true
        }
        elseif ($area -gt $bestVideoArea) {
            $take = $true
        }
        elseif (($area -eq $bestVideoArea) -and ($br -gt $bestVideoBitrate)) {
            $take = $true
        }
        elseif (($area -eq $bestVideoArea) -and ($br -eq $bestVideoBitrate) -and ($idx -lt $bestVideoTieIndex)) {
            $take = $true
        }

        if ($take) {
            $bestVideo = $v
            $bestVideoArea = $area
            $bestVideoBitrate = $br
            $bestVideoTieIndex = $idx
        }
    }

    $bestVideoIndex = [int](Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $bestVideo -Name "index" -Default 0))

    # program 情報を使わず、選んだ映像ストリームの直後にある音声を優先する。
    # 日本のTSでは本放送 video #11 -> audio #12、ワンセグ video #4 -> audio #5 のように並ぶことが多い。
    $audioCandidates = @($allStreams | Where-Object { ([string](Get-ObjectPropertyValue -Object $_ -Name "codec_type" -Default "")) -eq "audio" })

    $bestAudio = $null
    $bestAudioDistance = [Int64]::MaxValue
    $bestAudioChannels = -1L
    $bestAudioBitrate = -1L
    $bestAudioIndex = [Int64]::MaxValue

    foreach ($a in $audioCandidates) {
        $idx = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $a -Name "index" -Default 999999)
        if ($idx -le $bestVideoIndex) { continue }

        $distance = $idx - $bestVideoIndex
        $channels = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $a -Name "channels" -Default 0)
        $br = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $a -Name "bit_rate" -Default 0)

        $take = $false
        if ($null -eq $bestAudio) {
            $take = $true
        }
        elseif ($distance -lt $bestAudioDistance) {
            $take = $true
        }
        elseif (($distance -eq $bestAudioDistance) -and ($channels -gt $bestAudioChannels)) {
            $take = $true
        }
        elseif (($distance -eq $bestAudioDistance) -and ($channels -eq $bestAudioChannels) -and ($br -gt $bestAudioBitrate)) {
            $take = $true
        }
        elseif (($distance -eq $bestAudioDistance) -and ($channels -eq $bestAudioChannels) -and ($br -eq $bestAudioBitrate) -and ($idx -lt $bestAudioIndex)) {
            $take = $true
        }

        if ($take) {
            $bestAudio = $a
            $bestAudioDistance = $distance
            $bestAudioChannels = $channels
            $bestAudioBitrate = $br
            $bestAudioIndex = $idx
        }
    }

    # 映像より後ろに音声がない特殊TS向けのフォールバック。
    if (($null -eq $bestAudio) -and ($audioCandidates.Count -gt 0)) {
        foreach ($a in $audioCandidates) {
            $idx = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $a -Name "index" -Default 999999)
            $distance = $idx - $bestVideoIndex
            if ($distance -lt 0) { $distance = -$distance }

            $channels = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $a -Name "channels" -Default 0)
            $br = Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $a -Name "bit_rate" -Default 0)

            $take = $false
            if ($null -eq $bestAudio) {
                $take = $true
            }
            elseif ($distance -lt $bestAudioDistance) {
                $take = $true
            }
            elseif (($distance -eq $bestAudioDistance) -and ($channels -gt $bestAudioChannels)) {
                $take = $true
            }
            elseif (($distance -eq $bestAudioDistance) -and ($channels -eq $bestAudioChannels) -and ($br -gt $bestAudioBitrate)) {
                $take = $true
            }
            elseif (($distance -eq $bestAudioDistance) -and ($channels -eq $bestAudioChannels) -and ($br -eq $bestAudioBitrate) -and ($idx -lt $bestAudioIndex)) {
                $take = $true
            }

            if ($take) {
                $bestAudio = $a
                $bestAudioDistance = $distance
                $bestAudioChannels = $channels
                $bestAudioBitrate = $br
                $bestAudioIndex = $idx
            }
        }
    }

    $audioIndex = $null
    if ($null -ne $bestAudio) {
        $audioIndex = [int](Convert-ToInt64Safe (Get-ObjectPropertyValue -Object $bestAudio -Name "index" -Default 0))
    }

    return [PSCustomObject]@{
        VideoIndex  = $bestVideoIndex
        AudioIndex  = $audioIndex
        Program     = $null
        ServiceName = "stream-only / no-program-json"
        VideoDesc   = (Format-StreamDescription -Stream $bestVideo)
        AudioDesc   = (Format-StreamDescription -Stream $bestAudio)
    }
}

if ($libraryOnly) { return }

try {
    $ffmpegExe  = Resolve-CommandPath -Path $ffmpegPath
    if ($encoderCheckOnly) {
        $checkedEncoder = Resolve-VideoEncoder -Path $ffmpegExe -Requested $videoEncoder -Mode $qualityMode
        Write-Host "Encoder check completed: $checkedEncoder"
        exit 0
    }
    $ffprobeExe = Resolve-FfprobePath -FfmpegExe $ffmpegExe -RequestedFfprobe $ffprobePath

    if (-not (Test-Path -LiteralPath $inputDirectory)) {
        throw "入力フォルダが見つかりません: $inputDirectory"
    }

    $outputDirectory    = Join-Path $inputDirectory "MP4"
    $processedDirectory = Join-Path $inputDirectory "TS"

    if (-not $probeOnly) {
        New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
        if ($moveProcessedTs) {
            New-Item -ItemType Directory -Force -Path $processedDirectory | Out-Null
        }
    }

    # 1ファイルだけの場合でも必ず配列にする。
    $tsFiles = @(Get-ChildItem -LiteralPath $inputDirectory -Filter "*.ts" -File | Sort-Object Name)

    if ($tsFiles.Count -eq 0) {
        Write-Host "TSファイルが見つかりません: $inputDirectory"
        Pause-IfNeeded
        exit 0
    }

    $selectedEncoder = "probe-only"
    if (-not $probeOnly) {
        $selectedEncoder = Resolve-VideoEncoder -Path $ffmpegExe -Requested $videoEncoder -Mode $qualityMode
    }

    Write-Host "========================================"
    Write-Host "InputDirectory : $inputDirectory"
    Write-Host "OutputDirectory: $outputDirectory"
    Write-Host "Processed TS   : $processedDirectory"
    Write-Host "ffmpeg         : $ffmpegExe"
    Write-Host "ffprobe        : $ffprobeExe"
    Write-Host "Encoder        : $selectedEncoder"
    Write-Host "QualityMode    : $qualityMode"
    Write-Host "ScaleMode      : $scaleMode"
    Write-Host "Deinterlace    : $deinterlace"
    Write-Host "AudioOffsetSec : $audioOffsetSec"
    Write-Host "ProbeOnly      : $probeOnly"
    Write-Host "TS Count       : $($tsFiles.Count)"
    Write-Host "========================================"

    $vf = @()
    if ($deinterlace) {
        $vf += "bwdif=mode=send_frame:parity=auto:deint=all"
    }

    switch ($scaleMode) {
        "fhd" {
            $vf += "scale=1920:1080:flags=lanczos"
            $vf += "setsar=1"
        }
        "hd" {
            $vf += "scale=1280:720:flags=lanczos"
            $vf += "setsar=1"
        }
        default {
            # keep: 元解像度・元SARを維持するため、scale/setsar は入れない。
        }
    }

    $vfStr = $null
    if ($vf.Count -gt 0) {
        $vfStr = ($vf -join ",")
    }

    foreach ($tsFile in $tsFiles) {
        $in  = $tsFile.FullName
        $out = Join-Path $outputDirectory ($tsFile.BaseName + ".mp4")
        $tmp = $out + ".tmp.mp4"

        Write-Host "----------------------------------------"
        Write-Host "IN : $in"

        $selection = Get-BestStreamSelection -ProbePath $ffprobeExe -FilePath $in
        Write-Host ("PROGRAM: {0} {1}" -f $selection.Program, $selection.ServiceName)
        Write-Host ("VIDEO  : {0}" -f $selection.VideoDesc)
        Write-Host ("AUDIO  : {0}" -f $selection.AudioDesc)

        if ($probeOnly) {
            continue
        }

        Write-Host "OUT: $out"

        if (Test-Path -LiteralPath $out) {
            Write-Host "SKIP（既に存在）: $out"
            continue
        }

        if (Test-Path -LiteralPath $tmp) {
            Remove-Item -LiteralPath $tmp -Force
        }

        $videoArgs = Get-VideoArgs -Encoder $selectedEncoder -Mode $qualityMode
        $audioOffsetText = $audioOffsetSec.ToString("0.###", [System.Globalization.CultureInfo]::InvariantCulture)

        # 同じ TS を2入力にし、映像は 0:<VideoIndex>、音声は 1:<AudioIndex> を指定する。
        # これによりワンセグ映像/音声を避け、選択したフルセグ Program 側の音声を使う。
        $ffmpegArgs = @(
            "-hide_banner",
            "-y",
            "-analyzeduration", "100M",
            "-probesize", "100M",
            "-fflags", "+genpts",
            "-i", $in
        )

        if ($null -ne $selection.AudioIndex) {
            $ffmpegArgs += @(
                "-itsoffset", $audioOffsetText,
                "-analyzeduration", "100M",
                "-probesize", "100M",
                "-i", $in
            )
        }

        $ffmpegArgs += @(
            "-map", ("0:{0}" -f $selection.VideoIndex)
        )

        if ($null -ne $selection.AudioIndex) {
            $ffmpegArgs += @("-map", ("1:{0}?" -f $selection.AudioIndex))
        }

        $ffmpegArgs += @(
            "-map_metadata", "0",
            "-shortest"
        )

        if ($vfStr) {
            $ffmpegArgs += @("-vf", $vfStr)
        }

        $ffmpegArgs += $videoArgs

        if ($null -ne $selection.AudioIndex) {
            $ffmpegArgs += @(
                "-c:a", "aac",
                "-b:a", "192k"
            )
        }

        $ffmpegArgs += @(
            "-movflags", "+faststart",
            "-max_muxing_queue_size", "1024",
            $tmp
        )

        & $ffmpegExe @ffmpegArgs
        $code = $LASTEXITCODE

        if ($code -eq 0 -and (Test-Path -LiteralPath $tmp)) {
            Move-Item -LiteralPath $tmp -Destination $out -Force
            Write-Host "OK: $out"

            if ($moveProcessedTs) {
                $processedPath = Get-UniquePath -Path (Join-Path $processedDirectory $tsFile.Name)
                Move-Item -LiteralPath $in -Destination $processedPath -Force
                Write-Host "MOVED TS: $processedPath"
            }
        }
        else {
            if (Test-Path -LiteralPath $tmp) {
                Remove-Item -LiteralPath $tmp -Force
            }
            Write-Host "NG (ffmpeg exit code=$code): $in"
        }
    }

    if ($probeOnly) {
        Write-Host "Probe completed. 変換は実行していません。"
    }
    else {
        Write-Host "Conversion completed."
    }
}
catch {
    Write-Host "ERROR: $($_.Exception.Message)"
    exit 1
}
finally {
    Pause-IfNeeded
}
