param(
    [string]$Project = "src\Superfighters.Client\Superfighters.Client.csproj",
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
$dotnetRoot = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
$dotnetExe = Join-Path $dotnetRoot "dotnet.exe"

if (Test-Path $dotnetExe) {
    $env:DOTNET_ROOT = $dotnetRoot
    $env:PATH = "$dotnetRoot;$env:PATH"
} elseif (Get-Command dotnet -ErrorAction SilentlyContinue) {
    $dotnetExe = "dotnet"
} else {
    throw ".NET 8 SDK not found. Install .NET 8 SDK or place it at $dotnetRoot."
}

& $dotnetExe run --project (Join-Path $PSScriptRoot $Project) -- @ExtraArgs
