[CmdletBinding()]
param(
    [string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if ($env:OS -ne 'Windows_NT') { throw 'This installer must run on Windows, on the computer with Revit 2026.' }
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    throw 'Close all Revit sessions before installing or updating SmoothRoute.'
}
if (-not $SkipBuild) {
    & (Join-Path $PSScriptRoot 'Build-Revit.ps1') -RevitInstallDir $RevitInstallDir -Configuration $Configuration
}

$source = Join-Path $root "revit/SmoothRoute.Addin/bin/$Configuration/net8.0-windows"
$dll = Join-Path $source 'SmoothRoute.Addin.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw 'No compiled add-in was found. Run Build-Revit.ps1 first, or omit -SkipBuild.' }

$destination = Join-Path $env:LOCALAPPDATA 'SmoothRoute\2026'
$manifestDirectory = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2026'
New-Item -ItemType Directory -Force -Path $destination, $manifestDirectory | Out-Null
$knownFiles = @('SmoothRoute.Addin.dll', 'SmoothRoute.Addin.pdb', 'SmoothRoute.Addin.deps.json', 'SmoothRoute.Addin.runtimeconfig.json')
# Preserve a working installation before replacing it with an experimental update.
$previousManifest = Join-Path $manifestDirectory 'SmoothRoute.addin'
if ((Test-Path -LiteralPath (Join-Path $destination 'SmoothRoute.Addin.dll')) -or (Test-Path -LiteralPath $previousManifest)) {
    $backup = Join-Path $env:LOCALAPPDATA ("SmoothRoute\Backups\2026\" + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    New-Item -ItemType Directory -Force -Path $backup | Out-Null
    foreach ($name in $knownFiles) {
        $previous = Join-Path $destination $name
        if (Test-Path -LiteralPath $previous) { Copy-Item -LiteralPath $previous -Destination $backup }
    }
    if (Test-Path -LiteralPath $previousManifest) { Copy-Item -LiteralPath $previousManifest -Destination $backup }
    Write-Host "Previous install backed up to: $backup"
}
# Do not redistribute Autodesk API assemblies. They are provided by the Revit host.
foreach ($name in $knownFiles) {
    $file = Join-Path $source $name
    if (Test-Path -LiteralPath $file) { Copy-Item -LiteralPath $file -Destination $destination -Force }
}

$assemblyPath = [System.Security.SecurityElement]::Escape((Join-Path $destination 'SmoothRoute.Addin.dll'))
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>SmoothRoute</Name>
    <Assembly>$assemblyPath</Assembly>
    <AddInId>727DA2BE-5E9A-4670-9D53-E37149155E72</AddInId>
    <FullClassName>SmoothRoute.App</FullClassName>
    <VendorId>SMRT</VendorId>
    <VendorDescription>SmoothRoute experimental pipe and duct routing</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
$manifestPath = Join-Path $manifestDirectory 'SmoothRoute.addin'
[System.IO.File]::WriteAllText($manifestPath, $manifest, [System.Text.UTF8Encoding]::new($false))
Write-Host "Installed: $manifestPath"
Write-Host "Assembly:  $(Join-Path $destination 'SmoothRoute.Addin.dll')"
Write-Host 'Start Revit 2026, allow this unsigned add-in only if you trust the source, then open a COPY of a project.'
Write-Host 'Run Add-Ins > SmoothRoute > 3D Routing (new pipe/duct route, open end or mid-run tee), Create Route or Extend Pipe. See revit/README.md and docs/revit-destination-snapping.md for finish snaps/takeoffs and smoke tests and known limits.'
