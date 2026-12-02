param(
    [switch]$SkipRebuild,
    [switch]$NoVideo,
    [switch]$BotArena,
    [string]$RufflePath = "C:\Program Files\ruffle\bin\ruffle.exe",
    [string]$GraphicsBackend = "dx12",
    [int]$VideoFps = 24,
    [int]$TimeoutSeconds = 0
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$SwfPath = Join-Path $PSScriptRoot "telemetry_superfighters.swf"
$PatcherScript = Join-Path $PSScriptRoot "make_telemetry_swf.py"
$ParserScript = Join-Path $PSScriptRoot "parse_flash_capture.py"
$AnalyzerScript = Join-Path $PSScriptRoot "analyze_session.py"
$CaptureScript = Join-Path $PSScriptRoot "capture_window.py"
$SessionsRoot = Join-Path $RepoRoot "logs\sessions"

New-Item -ItemType Directory -Path $SessionsRoot -Force | Out-Null

if (-not (Test-Path $RufflePath)) {
    $cmdRuffle = Get-Command ruffle -ErrorAction SilentlyContinue
    if ($cmdRuffle) {
        $RufflePath = $cmdRuffle.Source
    } else {
        Write-Host "[!] Ruffle not found at: $RufflePath" -ForegroundColor Red
        exit 1
    }
}

$ffmpegCmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
$recordVideo = (-not $NoVideo) -and ($null -ne $ffmpegCmd)
if ((-not $NoVideo) -and ($null -eq $ffmpegCmd)) {
    Write-Host "[WARN] ffmpeg not found in PATH; continuing with telemetry-only mode." -ForegroundColor Yellow
}

if ((-not $SkipRebuild) -or (-not (Test-Path $SwfPath))) {
    Write-Host "[...] Building Telemetry v2 Flash SWF (never touches reference/ or decompiled/)..." -ForegroundColor Cyan
    $patchArgs = @($PatcherScript)
    if ($BotArena) { $patchArgs += "--bot-arena" }
    & python @patchArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[!] Failed to build telemetry SWF." -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$sessionId = if ($BotArena) { "flash_arena_$stamp" } else { "flash_$stamp" }
$sessionDir = Join-Path $SessionsRoot $sessionId
New-Item -ItemType Directory -Path $sessionDir -Force | Out-Null

$rawLog = Join-Path $sessionDir "raw.log"
$rawErr = Join-Path $sessionDir "raw.err"
$jsonlPath = Join-Path $sessionDir "telemetry.jsonl"
$summaryPath = Join-Path $sessionDir "summary.md"
$fixturePath = Join-Path $sessionDir "replay_fixture.json"
$videoPath = Join-Path $sessionDir "video.mp4"
$videoMetaPath = Join-Path $sessionDir "video_meta.json"
$ffmpegLog = Join-Path $sessionDir "ffmpeg.log"
$manifestPath = Join-Path $sessionDir "session_manifest.json"

Write-Host ""
Write-Host "=====================================================================" -ForegroundColor Yellow
Write-Host "  SUPERFIGHTERS FLASH - LABORATORIO TELEMETRIA + VIDEO AUTO v2" -ForegroundColor Yellow
Write-Host "=====================================================================" -ForegroundColor Yellow
Write-Host "  Sessao:  $sessionDir" -ForegroundColor Cyan
Write-Host "  Video:   $(if ($recordVideo) { "AUTO (${VideoFps}fps -> video.mp4, inclui menus!)" } else { "DESATIVADO (-NoVideo)" })" -ForegroundColor Cyan
Write-Host "  Modo:    $(if ($BotArena) { "BOT ARENA (grava bots/demo + auto-rematch ao fim do round!)" } else { "JOGO NORMAL (aperte F7 no jogo para ligar/desligar Bot Arena)" })" -ForegroundColor Cyan
Write-Host "  Atalhos: F9 = Marcar Bookmark/Bug no log + flash na marca T:xxxx" -ForegroundColor Green
Write-Host "           F7 = Alternar Bot Arena (auto-rematch em Versus de bots)" -ForegroundColor Green
Write-Host "  Feche a janela do Ruffle quando terminar." -ForegroundColor Yellow
Write-Host "=====================================================================" -ForegroundColor Yellow
Write-Host ""

$env:RUST_LOG = "info"
$startedUtc = (Get-Date).ToUniversalTime().ToString("o")

$ruffleArgs = @("--graphics", $GraphicsBackend, "`"$SwfPath`"")
$ruffleProc = Start-Process -FilePath $RufflePath `
    -ArgumentList $ruffleArgs `
    -RedirectStandardOutput $rawLog `
    -RedirectStandardError $rawErr `
    -PassThru

$capProc = $null
$videoStartUtc = $null
$capturedTitle = $null

if ($recordVideo) {
    $videoStartUtc = (Get-Date).ToUniversalTime().ToString("o")
    $capProc = Start-Process -FilePath "python" `
        -ArgumentList @("`"$CaptureScript`"", "--pid", $ruffleProc.Id, "--out", "`"$videoPath`"", "--fps", $VideoFps, "--ffmpeg-log", "`"$ffmpegLog`"", "--meta-out", "`"$videoMetaPath`"") `
        -WindowStyle Hidden `
        -PassThru
    Write-Host "[REC] Capturando janela do Ruffle (PID $($ruffleProc.Id)) via PrintWindow @ ${VideoFps}fps -> $videoPath" -ForegroundColor Green
}

try {
    if ($TimeoutSeconds -gt 0) {
        $exited = $ruffleProc.WaitForExit($TimeoutSeconds * 1000)
        if (-not $exited) {
            Write-Host "[INFO] Timeout ($TimeoutSeconds s) reached; closing Ruffle..." -ForegroundColor Yellow
            $ruffleProc.Kill()
            $ruffleProc.WaitForExit(3000) | Out-Null
        }
    } else {
        $ruffleProc.WaitForExit()
    }
} finally {
    if ($null -ne $capProc) {
        try {
            if (-not $capProc.HasExited) {
                [void]$capProc.WaitForExit(10000)
            }
            if (-not $capProc.HasExited) {
                $capProc.Kill()
            }
        } catch {}
        finally { $capProc.Dispose() }
    }
    try { $ruffleProc.Refresh(); $capturedTitle = $ruffleProc.MainWindowTitle } catch {}
    $ruffleProc.Dispose()
}

$endedUtc = (Get-Date).ToUniversalTime().ToString("o")
Start-Sleep -Milliseconds 300

if ((Test-Path $rawErr) -and ((Get-Item $rawErr).Length -gt 0)) {
    Get-Content $rawErr | Add-Content -Path $rawLog
}
if (Test-Path $rawErr) {
    Remove-Item $rawErr -Force -ErrorAction SilentlyContinue
}

$videoReady = (Test-Path $videoPath) -and ((Get-Item $videoPath).Length -gt 1024)
if ($videoReady -and (Test-Path $videoMetaPath)) {
    try {
        $vm = Get-Content $videoMetaPath -Raw | ConvertFrom-Json
        if ($vm.videoStartUtc) { $videoStartUtc = $vm.videoStartUtc }
    } catch {}
}
$manifest = [ordered]@{
    schemaVersion = 2
    source = "flash"
    sessionId = $sessionId
    sessionDir = $sessionDir
    startedUtc = $startedUtc
    videoStartUtc = $videoStartUtc
    endedUtc = $endedUtc
    windowTitle = $capturedTitle
    graphicsBackend = $GraphicsBackend
    botArena = [bool]$BotArena
    videoEnabled = [bool]$videoReady
    videoFile = if ($videoReady) { "video.mp4" } else { $null }
    videoFps = if ($videoReady) { $VideoFps } else { 0 }
    telemetryFile = "telemetry.jsonl"
    rawLogFile = "raw.log"
    summaryFile = "summary.md"
}
$manifest | ConvertTo-Json -Depth 4 | Set-Content -Path $manifestPath -Encoding UTF8

$logSize = if (Test-Path $rawLog) { (Get-Item $rawLog).Length } else { 0 }
$vidSize = if ($videoReady) { (Get-Item $videoPath).Length } else { 0 }
Write-Host "[OK] Ruffle encerrado. Log: $logSize bytes | Video: $vidSize bytes" -ForegroundColor Green

Write-Host "[...] Parseando telemetria Flash v2..." -ForegroundColor Cyan
& python $ParserScript $rawLog --jsonl-out $jsonlPath --summary-out $summaryPath --fixture-out $fixturePath
if ($LASTEXITCODE -ne 0) {
    Write-Host "[!] Parser failed." -ForegroundColor Red
    exit $LASTEXITCODE
}

if (Test-Path $AnalyzerScript) {
    Write-Host "[...] Extraindo clipes automaticos e tiras de quadros (analyze_session.py)..." -ForegroundColor Cyan
    & python $AnalyzerScript $sessionDir
}

Write-Host ""
Write-Host "[OK] Sessao pronta em: $sessionDir" -ForegroundColor Green
Write-Host "     - Resumo:  $summaryPath"
if ($videoReady) { Write-Host "     - Video:   $videoPath" }
Write-Host "     - Indice:  $(Join-Path $sessionDir 'analysis_index.md')"
