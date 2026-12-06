[CmdletBinding()]
param(
    [string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Install the .NET 8 SDK (x64), then reopen PowerShell. The runtime alone is not enough.'
}
foreach ($assembly in @('RevitAPI.dll', 'RevitAPIUI.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $RevitInstallDir $assembly))) {
        throw "Missing $assembly in '$RevitInstallDir'. Install Revit 2026 or supply -RevitInstallDir."
    }
}

& dotnet run --project (Join-Path $root 'tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj') --configuration $Configuration
if ($LASTEXITCODE -ne 0) { throw 'Route geometry tests failed. Build stopped.' }

& dotnet build (Join-Path $root 'revit/SmoothRoute.Addin/SmoothRoute.Addin.csproj') --configuration $Configuration "-p:RevitInstallDir=$RevitInstallDir"
if ($LASTEXITCODE -ne 0) { throw 'Add-in build failed. Nothing has been installed.' }
Write-Host "Build complete. Next: .\scripts\Install-Revit.ps1 -SkipBuild -Configuration $Configuration"
