[CmdletBinding()]
param([string]$Dotnet = 'dotnet', [string]$Destination = '')
$ErrorActionPreference = 'Stop'
if (-not $Destination) { $Destination = Join-Path $PSScriptRoot 'artifacts\portable' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
Push-Location $PSScriptRoot
try {
    & $Dotnet publish -c Release -r win-x64 --self-contained true -o $Destination
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $LASTEXITCODE" }
    # Check the runtime in the actual portable output, even when a different SDK is on PATH.
    $config = Get-Content -LiteralPath (Join-Path $Destination 'TokuControl.runtimeconfig.json') -Raw | ConvertFrom-Json
    foreach ($framework in 'Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App') {
        $bundled = @($config.runtimeOptions.includedFrameworks | Where-Object { $_.name -eq $framework })
        if ($bundled.Count -ne 1 -or [version]$bundled[0].version -lt [version]'10.0.16') {
            throw "Portable build requires $framework 10.0.16 or newer."
        }
    }
} finally { Pop-Location }
