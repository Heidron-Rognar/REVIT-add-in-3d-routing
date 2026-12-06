[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Run this script on Windows.' }
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { throw 'Close Revit before uninstalling SmoothRoute.' }

$manifest = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2026\SmoothRoute.addin'
if (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest }
$directory = Join-Path $env:LOCALAPPDATA 'SmoothRoute\2026'
foreach ($name in @('SmoothRoute.Addin.dll', 'SmoothRoute.Addin.pdb', 'SmoothRoute.Addin.deps.json', 'SmoothRoute.Addin.runtimeconfig.json')) {
    $file = Join-Path $directory $name
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
}
Write-Host 'SmoothRoute was removed for the current Windows user. Elements already created in projects are unchanged.'
