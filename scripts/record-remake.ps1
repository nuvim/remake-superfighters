param(
    [switch]$NoVideo,
    [switch]$UsePublished,
    [int]$VideoFps = 24,
    [int]$TimeoutSeconds = 0
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$AnalyzerScript = Join-Path $RepoRoot "tools\oracle\analyze_session.py"
$SessionsRoot = Join-Path $RepoRoot "logs\sessions"
$DotnetExe = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $DotnetExe)) { $DotnetExe = "dotnet" }

New-Item -ItemType Directory -Path $SessionsRoot -Force | Out-Null

$exePath = if ($UsePublished) {
    Join-Path $RepoRoot "publish\Superfighters-v0.6.2-win-x64\Superfighters.exe"
} else {
    Join-Path $RepoRoot "src\Superfighters.Client\bin\Release\net8.0\Superfighters.exe"
}

if ((-not $UsePublished) -or (-not (Test-Path $exePath))) {
    Write-Host "[...] Building Superfighters.Client (Release)..." -ForegroundColor Cyan
    $env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
    & $DotnetExe build (Join-Path $RepoRoot "src\Superfighters.Client\Superfighters.Client.csproj") -c Release -v minimal
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[!] Build failed." -ForegroundColor Red
        exit $LASTEXITCODE
    }
    $exePath = Join-Path $RepoRoot "src\Superfighters.Client\bin\Release\net8.0\Superfighters.exe"
}

$ffmpegCmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
$recordVideo = (-not $NoVideo) -and ($null -ne $ffmpegCmd)

$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$sessionId = "remake_$stamp"
$sessionDir = Join-Path $SessionsRoot $sessionId
New-Item -ItemType Directory -Path $sessionDir -Force | Out-Null

$videoPath = Join-Path $sessionDir "video.mp4"

Write-Host ""
Write-Host "=====================================================================" -ForegroundColor Cyan
Write-Host "  SUPERFIGHTERS REMAKE C# - LABORATORIO TELEMETRIA + VIDEO AUTO v2" -ForegroundColor Cyan
Write-Host "=====================================================================" -ForegroundColor Cyan
Write-Host "  Sessao:  $sessionDir" -ForegroundColor Cyan
Write-Host "  Video:   $(if ($recordVideo) { "AUTO (${VideoFps}fps nativo OpenGL -> video.mp4, inclui menus!)" } else { "DESATIVADO (-NoVideo)" })" -ForegroundColor Cyan
Write-Host "  Atalhos: F8 = Mostrar/ocultar marca T:xxxx | F9 = Bug Marker + PNG + .sfrep" -ForegroundColor Green
Write-Host "  Feche o jogo normalmente (ou ESC -> Sair) quando terminar." -ForegroundColor Cyan
Write-Host "=====================================================================" -ForegroundColor Cyan
Write-Host ""

$gameArgs = @("--session-dir", "`"$sessionDir`"", "--record")
if ($recordVideo) {
    $gameArgs += @("--record-video", "`"$videoPath`"", "--video-fps", "$VideoFps")
}
if ($TimeoutSeconds -gt 0) {
    $gameArgs += @("--auto-exit-seconds", "$TimeoutSeconds")
}

$gameProc = Start-Process -FilePath $exePath -ArgumentList $gameArgs -WorkingDirectory $RepoRoot -PassThru
try {
    if ($TimeoutSeconds -gt 0) {
        $exited = $gameProc.WaitForExit(($TimeoutSeconds + 15) * 1000)
        if (-not $exited) {
            $gameProc.Kill()
            $gameProc.WaitForExit(3000) | Out-Null
        }
    } else {
        $gameProc.WaitForExit()
    }
} finally {
    $gameProc.Dispose()
}

$videoReady = (Test-Path $videoPath) -and ((Get-Item $videoPath).Length -gt 1024)
$vidSize = if ($videoReady) { (Get-Item $videoPath).Length } else { 0 }
Write-Host "[OK] Remake encerrado. Video: $vidSize bytes" -ForegroundColor Green

if (Test-Path $AnalyzerScript) {
    Write-Host "[...] Analisando sessao e extraindo clipes (analyze_session.py)..." -ForegroundColor Cyan
    & python $AnalyzerScript $sessionDir
}

Write-Host ""
Write-Host "[OK] Sessao pronta em: $sessionDir" -ForegroundColor Green
Write-Host "     - Resumo:  $(Join-Path $sessionDir 'latest_summary.md')"
if ($videoReady) { Write-Host "     - Video:   $videoPath" }
Write-Host "     - Indice:  $(Join-Path $sessionDir 'analysis_index.md')"
