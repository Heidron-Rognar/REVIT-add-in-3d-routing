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

if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    throw 'Revit was started while building. Close every Revit session and run the installer/updater again; no installed files have been replaced.'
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
    <VendorDescription>SmoothRoute experimental pipe, duct and conduit routing</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
$manifestPath = Join-Path $manifestDirectory 'SmoothRoute.addin'
[System.IO.File]::WriteAllText($manifestPath, $manifest, [System.Text.UTF8Encoding]::new($false))
# A durable launcher remains outside extracted ZIP folders for the next update.
$updaterDirectory = Join-Path $env:LOCALAPPDATA 'SmoothRoute\Updater'
New-Item -ItemType Directory -Force -Path $updaterDirectory | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Update-SmoothRoute.ps1') -Destination $updaterDirectory -Force
Copy-Item -LiteralPath (Join-Path $root 'Update-SmoothRoute.cmd') -Destination $updaterDirectory -Force
$commit = $null
$stamp = Join-Path $root '.smoothroute-update.json'
if (Test-Path -LiteralPath $stamp) { $commit = (Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json).Commit }
@{
    Schema = 1
    RevitInstallDir = (Resolve-Path -LiteralPath $RevitInstallDir).Path
    LastInstalledCommit = $commit
    InstalledDllSha256 = (Get-FileHash -LiteralPath (Join-Path $destination 'SmoothRoute.Addin.dll') -Algorithm SHA256).Hash
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $updaterDirectory 'settings.json') -Encoding UTF8
try {
    $shortcutDirectory = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\SmoothRoute'
    New-Item -ItemType Directory -Force -Path $shortcutDirectory | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Join-Path $shortcutDirectory 'Update SmoothRoute.lnk'))
    $shortcut.TargetPath = Join-Path $updaterDirectory 'Update-SmoothRoute.cmd'
    $shortcut.WorkingDirectory = $updaterDirectory
    $shortcut.Description = 'Close Revit, then download/build/install the latest experimental SmoothRoute routing update.'
    $shortcut.Save()
}
catch { Write-Warning "The update shortcut could not be created. Use the updater CMD directly. $($_.Exception.Message)" }
Write-Host "Next update: close Revit and double-click $(Join-Path $updaterDirectory 'Update-SmoothRoute.cmd')"
Write-Host "Installed: $manifestPath"
Write-Host "Assembly:  $(Join-Path $destination 'SmoothRoute.Addin.dll')"
Write-Host 'Start Revit 2026, allow this unsigned add-in only if you trust the source, then open a COPY of a project.'
Write-Host 'Run Add-Ins > SmoothRoute > 3D Routing (new pipe/duct/conduit route, open end or mid-run tee), Create Route or Extend Pipe. See revit/README.md and docs/revit-destination-snapping.md for finish snaps/takeoffs and smoke tests and known limits.'
