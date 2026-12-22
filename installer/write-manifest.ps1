<#
.SYNOPSIS
  Helper shipped inside SmoothRoute-Setup-2026.exe (installed to {app}
  temporarily, deleted right after it runs).

.DESCRIPTION
  Writes the Revit .addin manifest as UTF-8 without BOM — byte-for-byte
  the same format scripts\Install-Revit.ps1 produces. This exists
  because Inno Setup's own SaveStringToFile does not guarantee UTF-8,
  and a wrong-encoding manifest means Revit silently ignores the add-in
  (e.g. for user names containing ñ, é, etc.).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ManifestPath,
    [Parameter(Mandatory = $true)][string]$AssemblyPath
)
$ErrorActionPreference = 'Stop'

$directory = Split-Path -Parent $ManifestPath
New-Item -ItemType Directory -Force -Path $directory | Out-Null

$assembly = $AssemblyPath -replace '&', '&amp;' -replace '<', '&lt;' -replace '>', '&gt;'
$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>SmoothRoute</Name>
    <Assembly>$assembly</Assembly>
    <AddInId>727DA2BE-5E9A-4670-9D53-E37149155E72</AddInId>
    <FullClassName>SmoothRoute.App</FullClassName>
    <VendorId>SMRT</VendorId>
    <VendorDescription>SmoothRoute experimental pipe, duct and conduit routing</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[System.IO.File]::WriteAllText($ManifestPath, $manifest, [System.Text.UTF8Encoding]::new($false))
