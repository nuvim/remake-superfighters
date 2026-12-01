param(
    [switch]$SkipPublish,
    [string]$Version = "v0.1.5"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$dotnetDir = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
$dotnetExe = Join-Path $dotnetDir "dotnet.exe"
if (-not (Test-Path $dotnetExe)) {
    $dotnetExe = "dotnet"
} else {
    $env:DOTNET_ROOT = $dotnetDir
    $env:PATH = "$dotnetDir;$env:PATH"
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

function Step-Banner([string]$msg) {
    Write-Host ""
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host "  $msg" -ForegroundColor Cyan
    Write-Host "==================================================================" -ForegroundColor Cyan
}

# 1. Architecture Separation Gate (Core/Physics/Content/Net MUST NOT reference Raylib-cs)
Step-Banner "1/6 Checking Strict Core vs Client Separation"
foreach ($proj in @(
    "src/Superfighters.Physics/Superfighters.Physics.csproj",
    "src/Superfighters.Content/Superfighters.Content.csproj",
    "src/Superfighters.Core/Superfighters.Core.csproj",
    "src/Superfighters.Net/Superfighters.Net.csproj",
    "src/Superfighters.Server/Superfighters.Server.csproj"
)) {
    $txt = Get-Content $proj -Raw
    if ($txt -match "Raylib") {
        throw "ARCHITECTURE VIOLATION: '$proj' references Raylib!"
    }
}
Write-Host "[OK] Core/Physics/Content/Net/Server have zero Raylib references." -ForegroundColor Green

# 2. Clean Release Build
Step-Banner "2/6 Building Superfighters.sln (Release)"
& $dotnetExe build Superfighters.sln -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Release build failed with exit code $LASTEXITCODE" }
Write-Host "[OK] Release build succeeded with 0 errors." -ForegroundColor Green

# 3. Run All 5 Automated xUnit Test Layers
Step-Banner "3/6 Running All 5 Automated Test Layers (Release)"
& $dotnetExe test tests/Superfighters.Tests/Superfighters.Tests.csproj -c Release --no-build --nologo
if ($LASTEXITCODE -ne 0) { throw "xUnit test suite failed with exit code $LASTEXITCODE" }
Write-Host "[OK] All xUnit test layers passed 100%." -ForegroundColor Green

# 4. Run Client Automated Smoke Test (474 sprites, 71 sounds, 120 frames, F9 bug marker, telemetry)
Step-Banner "4/6 Running Superfighters.Client --smoke-test (Release)"
$clientDll = Join-Path $repoRoot "src\Superfighters.Client\bin\Release\net8.0\Superfighters.dll"
& $dotnetExe $clientDll --smoke-test
if ($LASTEXITCODE -ne 0) { throw "Client --smoke-test failed with exit code $LASTEXITCODE" }
$summaryFile = Join-Path $repoRoot "logs\latest_summary.md"
if (-not (Test-Path $summaryFile)) { throw "Expected logs/latest_summary.md was not generated!" }
Write-Host "[OK] Client --smoke-test passed and logs/latest_summary.md verified." -ForegroundColor Green

# 5. Sacred decompiled/ Integrity Gate
Step-Banner "5/6 Verifying decompiled/ Integrity (5,591 untouched files)"
$decompCount = (Get-ChildItem -Path (Join-Path $repoRoot "decompiled") -Recurse -File).Count
if ($decompCount -ne 5591) {
    throw "INTEGRITY FAILURE: Expected 5591 files in decompiled/, found $decompCount!"
}
$decompDiff = git diff -- decompiled/
if (-not [string]::IsNullOrWhiteSpace(($decompDiff | Out-String))) {
    throw "INTEGRITY FAILURE: git diff decompiled/ is not empty!"
}
Write-Host "[OK] decompiled/ untouched ($decompCount files, clean git diff)." -ForegroundColor Green

# 6. Portable Self-Contained win-x64 Publish & External Directory Verification
if (-not $SkipPublish) {
    Step-Banner "6/6 Publishing Portable win-x64 Build ($Version) & Testing Outside Repo"
    $pubDir = Join-Path $repoRoot "publish\Superfighters-$Version-win-x64"
    if (Test-Path $pubDir) {
        Remove-Item $pubDir -Recurse -Force
    }

    & $dotnetExe publish src/Superfighters.Client/Superfighters.Client.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $pubDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "Client publish failed with exit code $LASTEXITCODE" }

    & $dotnetExe publish src/Superfighters.Server/Superfighters.Server.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $pubDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "Server publish failed with exit code $LASTEXITCODE" }

    Copy-Item -Path (Join-Path $repoRoot "content") -Destination (Join-Path $pubDir "content") -Recurse -Force
    New-Item -ItemType Directory -Path (Join-Path $pubDir "mods") -Force | Out-Null
    Copy-Item -Path (Join-Path $repoRoot "decompiled\assets") -Destination (Join-Path $pubDir "assets") -Recurse -Force

    # Run published Superfighters.exe --smoke-test from an OUTSIDE working directory ($env:TEMP)
    $exePath = Join-Path $pubDir "Superfighters.exe"
    if (-not (Test-Path $exePath)) { throw "Published Superfighters.exe not found at $exePath" }

    Push-Location $env:TEMP
    try {
        & $exePath --smoke-test
        if ($LASTEXITCODE -ne 0) { throw "Portable Superfighters.exe --smoke-test failed outside repo (exit $LASTEXITCODE)" }
    } finally {
        Pop-Location
    }

    if (-not (Test-Path (Join-Path $pubDir "logs\latest_summary.md"))) {
        throw "Portable build did not generate logs/latest_summary.md inside publish folder!"
    }
    Write-Host "[OK] Portable win-x64 build verified cleanly from outside repository ($pubDir)." -ForegroundColor Green
}

Write-Host ""
Write-Host "==================================================================" -ForegroundColor Green
Write-Host "  ALL VERIFY-V01 GATES PASSED (EXIT 0)!" -ForegroundColor Green
Write-Host "==================================================================" -ForegroundColor Green
exit 0
