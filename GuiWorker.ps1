param([Parameter(Mandatory=$true)][string]$ConfigPath)
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$OutputEncoding = [Console]::OutputEncoding
$job = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json
. (Join-Path $PSScriptRoot "tstomp4.ps1") -libraryOnly -pauseOnExit $false
$PSNativeCommandUseErrorActionPreference = $false
function Send-Event([string]$Type, [hashtable]$Data = @{}) {
    $Data.type = $Type
    [Console]::WriteLine("@@TSGUI@@" + (ConvertTo-Json -InputObject $Data -Compress -Depth 5))
}
function Next-Mp4Path([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $Path }
    $folder = [IO.Path]::GetDirectoryName($Path)
    $stem = [IO.Path]::GetFileNameWithoutExtension($Path)
    for ($n = 1; $n -lt 100000; $n++) {
        $candidate = Join-Path $folder ($stem + '+' + $n + '.mp4')
        if (-not (Test-Path -LiteralPath $candidate)) { return $candidate }
    }
    throw 'MP4保存名の連番を確保できません。'
}
function Media-Duration([string]$Path) {
    try {
        $durationText = (& $ffprobeExe -v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 $Path 2>$null) -join ''
        $seconds = 0.0
        if ([double]::TryParse($durationText, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$seconds) -and [double]::IsFinite($seconds) -and $seconds -gt 0) { return $seconds }
    } catch {}
    return 0.0
}
function Is-Stopped { return (Test-Path -LiteralPath $job.StopFile) }
$success = 0; $failed = 0; $skipped = 0; $processed = 0
try {
    if (@($job.Files).Count -eq 0) { throw "変換対象のTSファイルがありません。" }
    $ffmpegExe = Resolve-CommandPath $job.Ffmpeg
    $ffprobeExe = Resolve-FfprobePath $ffmpegExe $job.Ffprobe
    if (Is-Stopped) { Send-Event "finished" @{stopped=$true; success=0; failed=0; skipped=0}; exit 0 }
    Send-Event "phase" @{message="GPU・エンコーダの実動作を確認しています…"}
    $encoder = Resolve-VideoEncoder -Path $ffmpegExe -Requested $job.Encoder -Mode $job.Quality
    Send-Event "encoder" @{name=$encoder}
    [IO.Directory]::CreateDirectory($job.Output) | Out-Null
    $workDir = Join-Path (Join-Path $job.Output ".tstomp4-work") $job.RunId
    [IO.Directory]::CreateDirectory($workDir) | Out-Null
    Send-Event "workdir" @{path=$workDir}
    $vf = @()
    if ($job.Deinterlace) { $vf += "bwdif=mode=send_frame:parity=auto:deint=all" }
    switch ($job.Scale) {
        "fhd" { $vf += "scale=1920:1080:flags=lanczos"; $vf += "setsar=1" }
        "hd" { $vf += "scale=1280:720:flags=lanczos"; $vf += "setsar=1" }
    }
    foreach ($inputFile in @($job.Files)) {
        if (Is-Stopped) { break }
        $inputFile = [IO.Path]::GetFullPath($inputFile)
        $name = [IO.Path]::GetFileNameWithoutExtension($inputFile)
        $step = $null
        if ($job.PSObject.Properties['Steps'] -and $job.Steps) { $step = @($job.Steps | Where-Object { $_.Path -eq $inputFile }) | Select-Object -First 1 }
        $doMp4 = $true; $doCm = $false
        if ($job.PSObject.Properties['Steps'] -and $job.Steps) {
            if ($null -eq $step) { continue }
            $doMp4 = [bool]$step.Mp4; $doCm = [bool]$step.Cm
        }
        if (-not $doMp4 -and -not $doCm) { continue }
        $out = Join-Path $job.Output ($name + '.mp4')
        $published = $false; $review = $false
        if ($doMp4) { $out = Next-Mp4Path $out }
        elseif ([IO.Path]::GetExtension($inputFile) -ieq '.mp4') { $out = $inputFile }
        elseif ($step.ExistingMp4 -and (Test-Path -LiteralPath $step.ExistingMp4)) { $out = [string]$step.ExistingMp4 }
        if (-not $doMp4 -and $doCm -and [IO.Path]::GetExtension($inputFile) -ine '.mp4' -and -not (Test-Path -LiteralPath $out)) {
            foreach ($folder in @($job.Output, (Join-Path ([IO.Path]::GetDirectoryName($inputFile)) 'MP4'))) {
                $exact = Join-Path $folder ($name + '.mp4')
                if (Test-Path -LiteralPath $exact) { $out = $exact; break }
                if (Test-Path -LiteralPath $folder -PathType Container) {
                    $numbered = Get-ChildItem -LiteralPath $folder -File -Filter '*.mp4' | Where-Object { $_.BaseName -match ('^' + [regex]::Escape($name) + '\+\d+$') } | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
                    if ($numbered) { $out = $numbered.FullName; break }
                }
            }
            if (-not (Test-Path -LiteralPath $out)) {
                $doMp4 = $true
                $out = Next-Mp4Path (Join-Path $job.Output ($name + '.mp4'))
                Send-Event 'phase' @{message='CM対象MP4がないため、先にTSをMP4へ変換します。'}
            }
        }
        $tmp = Join-Path $workDir ($name + ".partial.mp4")
        $errorLog = Join-Path $job.RunDirectory ("ffmpeg_" + $processed + ".log")
        Send-Event "file" @{path=$inputFile; index=$processed; total=@($job.Files).Count; output=$out}
        try {
            $inputDuration = Media-Duration $inputFile
            Send-Event 'length' @{path=$inputFile; inputSeconds=$inputDuration}
            if ($doMp4) {
            Send-Event "phase" @{message="映像・音声ストリームを解析しています…"}
            $selection = Get-BestStreamSelection -ProbePath $ffprobeExe -FilePath $inputFile
            $duration = $inputDuration
            Send-Event "duration" @{seconds=$duration; video=$selection.VideoDesc; audio=$selection.AudioDesc}
            $argsList = @("-hide_banner", "-nostdin", "-nostats", "-progress", "pipe:1", "-n",
                "-analyzeduration", "100M", "-probesize", "100M", "-fflags", "+genpts", "-i", $inputFile)
            if ($null -ne $selection.AudioIndex) {
                $offset = ([double]$job.AudioOffset).ToString("0.###", [Globalization.CultureInfo]::InvariantCulture)
                $argsList += @("-itsoffset", $offset, "-analyzeduration", "100M", "-probesize", "100M", "-i", $inputFile)
            }
            $argsList += @("-map", ("0:{0}" -f $selection.VideoIndex))
            if ($null -ne $selection.AudioIndex) { $argsList += @("-map", ("1:{0}?" -f $selection.AudioIndex)) }
            $argsList += @("-map_metadata", "0", "-shortest")
            if ($vf.Count -gt 0) { $argsList += @("-vf", ($vf -join ",")) }
            $argsList += @(Get-VideoArgs -Encoder $encoder -Mode $job.Quality)
            if ($null -ne $selection.AudioIndex) { $argsList += @("-c:a", "aac", "-b:a", "192k") }
            $argsList += @("-movflags", "+faststart", "-max_muxing_queue_size", "1024", $tmp)
            Send-Event "phase" @{message="変換中"}
            $progressValues = @{}
            & $ffmpegExe @argsList 2>$errorLog | ForEach-Object {
                $line = [string]$_
                if ($line -match '^([a-zA-Z0-9_]+)=(.*)$') { $progressValues[$Matches[1]] = $Matches[2] }
                if ($line -like "progress=*") {
                    $seconds = 0.0
                    if ($progressValues.ContainsKey("out_time_us")) {
                        [double]::TryParse($progressValues.out_time_us, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$seconds) | Out-Null
                        $seconds = [Math]::Max(0, $seconds / 1000000.0)
                    }
                    $speed = ""; if ($progressValues.ContainsKey("speed")) { $speed = $progressValues.speed }
                    Send-Event "progress" @{seconds=$seconds; speed=$speed}
                }
            }
            $code = $LASTEXITCODE
            if ($code -ne 0 -or -not (Test-Path -LiteralPath $tmp) -or (Get-Item -LiteralPath $tmp).Length -eq 0) {
                $tail = (Get-Content -LiteralPath $errorLog -Tail 8 -ErrorAction SilentlyContinue) -join " / "
                throw "ffmpeg終了コード=$code : $tail"
            }
            Send-Event "phase" @{message="MP4を確認しています…"}
            $validation = (& $ffprobeExe -v error -select_streams v:0 -show_entries stream=codec_name -of default=noprint_wrappers=1:nokey=1 $tmp 2>$null) -join ""
            if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($validation)) { throw "出力MP4の映像確認に失敗しました。" }
            # 競合時も既存の完成品を上書きしない。
            while ($true) {
                try { [IO.File]::Move($tmp, $out); break }
                catch [IO.IOException] { if (Test-Path -LiteralPath $out) { $out = Next-Mp4Path (Join-Path $job.Output ($name + '.mp4')) } else { throw } }
            }
            $published = $true
            } elseif (-not (Test-Path -LiteralPath $out)) {
                throw 'CM対象のMP4がありません。MP4にもチェックを付けるか、既存MP4を出力フォルダへ用意してください。'
            }
            $cmOut = ''
            if ($doCm) {
                $ack = Join-Path $job.RunDirectory ('cm_ack_' + $processed + '.json')
                if (Test-Path -LiteralPath $ack) { [IO.File]::Delete($ack) }
                Send-Event 'cm_request' @{path=$inputFile; media=$out; ack=$ack; ffmpeg=$ffmpegExe; ffprobe=$ffprobeExe; videoArgs=@(Get-VideoArgs -Encoder $encoder -Mode $job.Quality)}
                while (-not (Test-Path -LiteralPath $ack)) { Start-Sleep -Milliseconds 100 }
                $cmResult = Get-Content -LiteralPath $ack -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($cmResult.status -ne 'ok') { $review = $cmResult.status -eq 'review'; throw ([string]$cmResult.message) }
                $cmOut = [string]$cmResult.output
            }
            $originalBytes = (Get-Item -LiteralPath $inputFile).Length
            $outputBytes = (Get-Item -LiteralPath $(if ($cmOut) { $cmOut } else { $out })).Length
            $outputDuration = Media-Duration $(if ($cmOut) { $cmOut } else { $out })
            $note = $(if ($doCm) { 'CMカット完了' } else { 'MP4変換完了' })
            if ($job.MoveSource -and [IO.Path]::GetExtension($inputFile) -ieq '.ts') {
                try {
                    $processedDirectory = Join-Path ([IO.Path]::GetDirectoryName($inputFile)) "TS"
                    [IO.Directory]::CreateDirectory($processedDirectory) | Out-Null
                    $dest = Get-UniquePath (Join-Path $processedDirectory ([IO.Path]::GetFileName($inputFile)))
                    [IO.File]::Move($inputFile, $dest)
                    $note = "完了（元TSをTSフォルダへ退避）"
                } catch { $note = "変換完了・元TS退避失敗: " + $_.Exception.Message }
            }
            $success++
            Send-Event "result" @{path=$inputFile; status="ok"; message=$note; inputBytes=$originalBytes; outputBytes=$outputBytes; output=$out; cmOutput=$cmOut; inputSeconds=$inputDuration; outputSeconds=$outputDuration}
        } catch {
            $failed++
            Send-Event "result" @{path=$inputFile; status=$(if ($review) { 'review' } else { 'error' }); message=$_.Exception.Message; output=$(if ($published -or -not $doMp4) { $out } else { '' })}
        } finally { $processed++ }
    }
    Send-Event "finished" @{stopped=(Is-Stopped); success=$success; failed=$failed; skipped=$skipped}
    if ($failed -gt 0) { exit 2 }
} catch {
    Send-Event "fatal" @{message=$_.Exception.Message}
    exit 1
}
