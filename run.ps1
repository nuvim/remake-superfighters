param(
    [string]$Project = "src\Superfighters.Client\Superfighters.Client.csproj",
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
$dotnetRoot = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
$dotnetExe = Join-Path $dotnetRoot "dotnet.exe"

if (-not (Test-Path $dotnetExe)) {
    throw ".NET 8 SDK not found at $dotnetExe"
}

$env:DOTNET_ROOT = $dotnetRoot
$env:PATH = "$dotnetRoot;$env:PATH"

& $dotnetExe run --project (Join-Path $PSScriptRoot $Project) -- @ExtraArgs
