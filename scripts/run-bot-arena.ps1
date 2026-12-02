param(
    [int]$Matches = 50,
    [int]$Bots = 6,
    [int]$MaxTicks = 1800,
    [string]$MapId = "storage",
    [long]$Seed = 202600,
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$DotnetExe = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
if (-not (Test-Path $DotnetExe)) { $DotnetExe = "dotnet" }
$env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"

$toolsProj = Join-Path $RepoRoot "src\Superfighters.Tools\Superfighters.Tools.csproj"
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot "logs\bot_arena"
}

Write-Host "[...] Running Headless C# Bot-vs-Bot Arena ($Matches matches x $Bots bots, max $MaxTicks ticks)..." -ForegroundColor Cyan
& $DotnetExe run --project $toolsProj -c Release -- --bot-arena --matches $Matches --bots $Bots --max-ticks $MaxTicks --map $MapId --seed $Seed --out $OutDir
exit $LASTEXITCODE
