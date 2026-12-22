<#
.SYNOPSIS
  Maintainer only: build the one-click SmoothRoute-Setup-2026.exe for other PCs.

.DESCRIPTION
  Runs the normal Revit-free tests + Release build (scripts\Build-Revit.ps1),
  stages the prebuilt add-in files, and compiles installer\SmoothRoute.iss
  with Inno Setup (6 or newer) into installer\Output\SmoothRoute-Setup-2026.exe.

  End users who receive that .exe need ONLY Windows + Revit 2026:
  no .NET SDK, no PowerShell, no source ZIP. The .NET SDK + Inno Setup
  below are one-time tools on the maintainer's Windows PC only.

  Close Revit before running this.
#>
[CmdletBinding()]
param(
    [string]$RevitInstallDir = 'C:\Program Files\Autodesk\Revit 2026',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$IsccPath = '',
    # Bundle Microsoft's .NET 8 Desktop Runtime (x64) installer (~57 MB,
    # downloaded once and cached in installer\cache) so Setup.exe can
    # install that prerequisite itself when it is missing. Deliberately
    # the small runtime, NOT the ~215 MB SDK: the SDK is build-time only
    # and end users must never compile anything. Pass $false for a small
    # Setup.exe that relies on Revit 2026's runtime (or the download link).
    [bool]$IncludeDotNetRuntime = $true
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if ($env:OS -ne 'Windows_NT') { throw 'This packager must run on Windows, on the computer with Revit 2026.' }
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
    throw 'Close all Revit sessions before building the installer.'
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Install the .NET 8 SDK (x64), then reopen PowerShell. The runtime alone is not enough to build.'
}
foreach ($assembly in @('RevitAPI.dll', 'RevitAPIUI.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $RevitInstallDir $assembly))) {
        throw "Missing $assembly in '$RevitInstallDir'. Install Revit 2026 or supply -RevitInstallDir."
    }
}

# --- Find Inno Setup (ISCC.exe), a one-time maintainer tool -------------------
function Find-IsccPath {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($candidate in @(
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    # Any version folder (Inno Setup 6, 7, ... installs into "Inno Setup <n>"):
    # newest first so a side-by-side v7 wins over a leftover v6.
    foreach ($baseDir in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs'))) {
        if (-not $baseDir -or -not (Test-Path -LiteralPath $baseDir)) { continue }
        $found = Get-ChildItem -LiteralPath $baseDir -Directory -Filter 'Inno Setup*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName 'ISCC.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } |
            Select-Object -First 1
        if ($found) { return $found }
    }
    # Custom install folder: ask the Inno Setup uninstall registry entry.
    try {
        foreach ($uninstallRoot in @(
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
        )) {
            $entry = Get-ItemProperty -Path $uninstallRoot -ErrorAction SilentlyContinue |
                Where-Object { $_.DisplayName -like 'Inno Setup*' -and $_.InstallLocation } |
                Select-Object -First 1
            if ($entry) {
                $candidate = Join-Path ([string]$entry.InstallLocation) 'ISCC.exe'
                if (Test-Path -LiteralPath $candidate) { return $candidate }
            }
        }
    }
    catch { }
    return $null
}

$iscc = $null
if ($IsccPath) {
    if (Test-Path -LiteralPath $IsccPath) { $iscc = $IsccPath }
    else { throw "ISCC.exe was not found at the supplied -IsccPath: $IsccPath" }
}
else {
    $iscc = Find-IsccPath
}
if (-not $iscc) {
    Write-Host 'Inno Setup (the tool that builds Setup.exe) was not found on this PC.'
    Write-Host 'It is free and only ever needed here, on the maintainer/build PC - never by end users.'
    $answer = Read-Host 'Download and install Inno Setup now from jrsoftware.org? [y/N]'
    if ($answer -match '^(?i:y|yes)$') {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $innoInstaller = Join-Path $env:TEMP 'innosetup-setup.exe'
        Write-Host 'Downloading the official Inno Setup installer...'
        Invoke-WebRequest -UseBasicParsing -Uri 'https://jrsoftware.org/isdl.php' -OutFile $innoInstaller
        Write-Host 'Running the Inno Setup installer - click through it with the default options, then this build continues.'
        Start-Process -FilePath $innoInstaller -Wait
        $iscc = Find-IsccPath
    }
}
if (-not $iscc) {
    throw 'Inno Setup was not found. One-time maintainer install (free, default options): https://jrsoftware.org/isdl.php - then run this again. Or pass -IsccPath "<folder>\ISCC.exe". End users never need Inno Setup.'
}

# --- Test + build the add-in (reuses the proven path) --------------------------
& (Join-Path $PSScriptRoot 'Build-Revit.ps1') -RevitInstallDir $RevitInstallDir -Configuration $Configuration

# --- Stage the files the installer will carry ----------------------------------
# No PDB: end users cannot debug with it, and it only makes Setup.exe bigger.
$installerRoot = Join-Path $root 'installer'
$stageDir = Join-Path $installerRoot 'staging'
if (Test-Path -LiteralPath $stageDir) {
    $resolvedStage = (Resolve-Path -LiteralPath $stageDir).Path
    if (-not $resolvedStage.StartsWith($installerRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clear unexpected staging folder: $resolvedStage"
    }
    Remove-Item -LiteralPath $stageDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

$buildDir = Join-Path $root "revit\SmoothRoute.Addin\bin\$Configuration\net8.0-windows"
foreach ($name in @('SmoothRoute.Addin.dll', 'SmoothRoute.Addin.deps.json', 'SmoothRoute.Addin.runtimeconfig.json')) {
    $file = Join-Path $buildDir $name
    if (-not (Test-Path -LiteralPath $file)) { throw "Build output missing: $file" }
    Copy-Item -LiteralPath $file -Destination $stageDir -Force
}

# --- Bundle the .NET 8 Desktop Runtime prerequisite (not the SDK) -------------
$runtimeFileName = 'dotnet-windowsdesktop-runtime-8.0-x64.exe'
if ($IncludeDotNetRuntime) {
    $cacheDir = Join-Path $installerRoot 'cache'
    $cacheFile = Join-Path $cacheDir $runtimeFileName
    New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
    if (-not (Test-Path -LiteralPath $cacheFile) -or (Get-Item -LiteralPath $cacheFile).Length -lt 10MB) {
        # GitHub now requires TLS 1.2; Windows PowerShell 5.1 may otherwise use an older default.
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Write-Host 'Downloading the .NET 8 Desktop Runtime (x64) to bundle into Setup.exe (one-time, ~57 MB)...'
        try {
            Invoke-WebRequest -UseBasicParsing -Uri 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe' -OutFile $cacheFile
        }
        catch {
            throw "Could not download the .NET 8 Desktop Runtime to bundle ($($_.Exception.Message)). Offline? Rerun with -IncludeDotNetRuntime `$false for a small installer (Revit 2026 normally provides the runtime)."
        }
    }
    if ((Get-Item -LiteralPath $cacheFile).Length -lt 10MB) {
        throw "Downloaded .NET runtime looks too small (expected ~57 MB): $cacheFile"
    }
    Copy-Item -LiteralPath $cacheFile -Destination (Join-Path $stageDir $runtimeFileName) -Force
}
else {
    Write-Host 'Skipping bundled .NET runtime (-IncludeDotNetRuntime $false): small Setup.exe; relies on the runtime Revit 2026 provides, or the download link in Setup.'
}

# --- Compile Setup.exe ----------------------------------------------------------
$shortCommit = ''
if (Get-Command git -ErrorAction SilentlyContinue) {
    $candidate = (& git -C $root rev-parse --short HEAD 2>$null)
    if ($LASTEXITCODE -eq 0 -and $candidate) { $shortCommit = ($candidate | Select-Object -First 1).Trim() }
}
$appVersion = if ($shortCommit) { "$(Get-Date -Format 'yyyy.MM.dd')-$shortCommit" } else { Get-Date -Format 'yyyy.MM.dd' }

$outputDir = Join-Path $installerRoot 'Output'
New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

$isccArgs = @("/DAppVersion=$appVersion")
if ($IncludeDotNetRuntime) {
    $stagedRuntime = Join-Path $stageDir $runtimeFileName
    if (-not (Test-Path -LiteralPath $stagedRuntime)) {
        throw "Bundled runtime was not staged, refusing to build an exe without it: $stagedRuntime"
    }
    $isccArgs += '/DIncludeDotNetRuntime=1'
}
& $iscc $isccArgs (Join-Path $installerRoot 'SmoothRoute.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compile failed. Nothing was packaged; read the errors above.' }

$setupExe = Join-Path $outputDir 'SmoothRoute-Setup-2026.exe'
if (-not (Test-Path -LiteralPath $setupExe)) { throw "Installer was not produced: $setupExe" }

$sizeMb = [math]::Round((Get-Item -LiteralPath $setupExe).Length / 1MB, 2)
if ($IncludeDotNetRuntime -and $sizeMb -lt 15) {
    # Proof-by-size guard: with the ~57 MB runtime embedded the exe must
    # be tens of MB. A 2.41 MB output once slipped through when the
    # .iss inclusion test silently evaluated false.
    throw "Setup.exe is only $sizeMb MB despite -IncludeDotNetRuntime: the bundled runtime was NOT embedded. Refusing to call this build all-in-one; nothing was published."
}
$hash = (Get-FileHash -LiteralPath $setupExe -Algorithm SHA256).Hash
# Checksum sidecar for publishing the exe (e.g. as a GitHub Release asset):
# recipients/future updaters can verify the download is intact and genuine.
$checksumFile = Join-Path $outputDir 'SmoothRoute-Setup-2026.exe.sha256'
Set-Content -LiteralPath $checksumFile -Value "$hash  SmoothRoute-Setup-2026.exe" -Encoding Ascii
Write-Host ''
Write-Host "Setup.exe ready: $setupExe"
Write-Host "Version: $appVersion   Size: $sizeMb MB"
Write-Host "SHA256:  $hash"
Write-Host "Checksum file: $checksumFile"
if ($IncludeDotNetRuntime) {
    Write-Host 'This Setup.exe bundles the .NET 8 Desktop Runtime and installs it only if missing (Windows may ask permission — that click is expected).'
}
else {
    Write-Host 'Small Setup.exe WITHOUT the bundled runtime: relies on Revit 2026 providing .NET 8, or Setup shows the Microsoft download link.'
}
Write-Host ''
Write-Host 'Send ONLY that one .exe file to other people (Messenger/Drive/email).'
Write-Host 'They need only Windows + Revit 2026, close Revit, double-click, Next, Finish.'
Write-Host 'It is unsigned, so Windows SmartScreen may say More info > Run anyway (trusted senders only).'
Write-Host 'Before sharing widely, test it once on a PC without the .NET SDK.'
