param(
    [switch]$SkipRebuild,
    [string]$RufflePath = "C:\Program Files\ruffle\bin\ruffle.exe",
    [int]$TimeoutSeconds = 0
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$SwfPath = Join-Path $PSScriptRoot "telemetry_superfighters.swf"
$PatcherScript = Join-Path $PSScriptRoot "make_telemetry_swf.py"
$ParserScript = Join-Path $PSScriptRoot "parse_flash_capture.py"
$LogsDir = Join-Path $RepoRoot "logs"

if (-not (Test-Path $LogsDir)) {
    New-Item -ItemType Directory -Path $LogsDir | Out-Null
}

if (-not (Test-Path $RufflePath)) {
    Write-Host "[!] Ruffle not found at: $RufflePath" -ForegroundColor Red
    Write-Host "    Pass -RufflePath <path-to-ruffle.exe> if installed elsewhere."
    exit 1
}

if ((-not $SkipRebuild) -or (-not (Test-Path $SwfPath))) {
    Write-Host "[...] Building instrumented Flash SWF (never touches reference/ or decompiled/)..." -ForegroundColor Cyan
    python $PatcherScript
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[!] Failed to build telemetry SWF." -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$rawLog = Join-Path $LogsDir "flash_capture_$stamp.log"

Write-Host ""
Write-Host "=================================================================" -ForegroundColor Yellow
Write-Host "  SUPERFIGHTERS ORIGINAL FLASH - GRAVADOR DE TELEMETRIA AO VIVO" -ForegroundColor Yellow
Write-Host "=================================================================" -ForegroundColor Yellow
Write-Host "  1) No menu inicial escolha: PLAY OFFLINE -> VERSUS -> STORAGE"
Write-Host "  2) Roteiro sugerido (~1 a 2 minutos):"
Write-Host "     - Ande e encoste num barril vermelho e numa caixa (e pegue cover)"
Write-Host "     - De duplo toque esquerda/direita (Sprint) + BAIXO (Mergulho/Dive)"
Write-Host "     - Aperte BAIXO + esquerda/direita sem correr (Rolamento/Roll)"
Write-Host "     - Mire (M) para cima/baixo e atire em barril vermelho, caixa e lampada"
Write-Host "     - Exploda um barril ou jogue granada (,)"
Write-Host "     - Pegue/troque armas no chao (auto-pickup e BAIXO + N)"
Write-Host "  3) Feche a janela do Ruffle quando terminar."
Write-Host "=================================================================" -ForegroundColor Yellow
Write-Host "[INFO] Raw capture log: $rawLog" -ForegroundColor Cyan
Write-Host ""

$env:RUST_LOG = "info"
$proc = Start-Process -FilePath $RufflePath `
    -ArgumentList @("--graphics", "dx12", "`"$SwfPath`"") `
    -RedirectStandardOutput $rawLog `
    -RedirectStandardError "$rawLog.err" `
    -PassThru

if ($TimeoutSeconds -gt 0) {
    $exited = $proc.WaitForExit($TimeoutSeconds * 1000)
    if (-not $exited) {
        Write-Host "[INFO] Timeout ($TimeoutSeconds s) reached; closing Ruffle..." -ForegroundColor Yellow
        $proc.Kill()
        $proc.WaitForExit(3000) | Out-Null
    }
} else {
    $proc.WaitForExit()
}
$proc.Dispose()
Start-Sleep -Milliseconds 300

# Merge stderr into main raw log if Ruffle routed trace/info logs to stderr
if ((Test-Path "$rawLog.err") -and ((Get-Item "$rawLog.err").Length -gt 0)) {
    Get-Content "$rawLog.err" | Add-Content -Path $rawLog
}
if (Test-Path "$rawLog.err") {
    Remove-Item "$rawLog.err" -Force -ErrorAction SilentlyContinue
}

$logSize = if (Test-Path $rawLog) { (Get-Item $rawLog).Length } else { 0 }
Write-Host "[OK] Ruffle closed. Raw log size: $logSize bytes" -ForegroundColor Green

Write-Host "[...] Parsing Flash telemetry capture..." -ForegroundColor Cyan
python $ParserScript $rawLog
if ($LASTEXITCODE -ne 0) {
    Write-Host "[!] Parser failed." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "[OK] Capture ready! Tell Antigravity you finished playing so it can analyze logs\flash_capture_summary.md." -ForegroundColor Green
