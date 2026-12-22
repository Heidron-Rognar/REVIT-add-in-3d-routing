<#
.SYNOPSIS
  End-user updater shipped inside SmoothRoute-Setup-2026.exe.
  Installed to %LOCALAPPDATA%\SmoothRoute\UpdaterExe and launched from
  Windows Start as "Update SmoothRoute".

.DESCRIPTION
  Checks the latest GitHub Release for SmoothRoute-Setup-2026.exe,
  verifies its published SHA-256 checksum when available, then runs it
  silently. No .NET SDK, source download, or build is involved on the
  user's PC. Note: pushing code to GitHub alone changes nothing here -
  the maintainer must publish a GitHub Release carrying the new exe
  (see docs/installer.md, "Publishing an update").
#>
[CmdletBinding()]
param(
    [switch]$Yes
)
$ErrorActionPreference = 'Stop'

$repository = 'Heidron-Rognar/REVIT-add-in-3d-routing'
$assetName = 'SmoothRoute-Setup-2026.exe'
$stateDir = Join-Path $env:LOCALAPPDATA 'SmoothRoute\UpdaterExe'
$versionFile = Join-Path $stateDir 'version.txt'
$mutex = $null
$locked = $false
try {
    if ($env:OS -ne 'Windows_NT') { throw 'Run this updater on your Windows Revit computer.' }
    $mutex = [Threading.Mutex]::new($false, 'Local\SmoothRouteExeUpdater2026')
    try { $locked = $mutex.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw 'Another SmoothRoute update is already running. Close it before retrying.' }
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) {
        throw 'Close ALL Revit sessions, then run Update SmoothRoute again. Revit cannot load a new add-in version while it is running.'
    }

    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $headers = @{ 'User-Agent' = 'SmoothRoute-Updater'; 'Accept' = 'application/vnd.github+json' }
    try {
        $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/releases/latest" -Headers $headers
    }
    catch {
        Write-Host 'No published SmoothRoute release was found on GitHub yet.'
        Write-Host 'New versions are normally sent by the sender as a SmoothRoute-Setup-2026.exe file - ask the sender for the newest file, then double-click it.'
        return
    }

    $tag = ([string]$release.tag_name).Trim().TrimStart('v')
    $localVersion = ''
    if (Test-Path -LiteralPath $versionFile) {
        $localVersion = (Get-Content -LiteralPath $versionFile -Raw).Trim().TrimStart('v')
    }
    if ($localVersion -and $tag -and ($localVersion -eq $tag)) {
        Write-Host "Already current: $tag. Nothing to do - reopen Revit."
        return
    }

    $asset = $release.assets | Where-Object { $_.name -eq $assetName } | Select-Object -First 1
    if (-not $asset) {
        Write-Host "Release $tag has no $assetName file attached."
        Write-Host 'Ask the sender for the newest SmoothRoute-Setup-2026.exe file, then double-click it.'
        return
    }

    Write-Host "Latest SmoothRoute release: $tag"
    if ($localVersion) { Write-Host "Your installed version:        $localVersion" }
    else { Write-Host 'Your installed version:        unknown (installed before update tracking)' }
    Write-Host "This downloads $assetName from github.com/$repository and runs it silently. Only proceed if you trust it."
    if (-not $Yes) {
        $answer = Read-Host 'Download and install this update? [y/N]'
        if ($answer -notmatch '^(?i:y|yes)$') { Write-Host 'Cancelled. Nothing changed.'; return }
    }

    $downloadDir = Join-Path $stateDir 'download'
    New-Item -ItemType Directory -Force -Path $downloadDir | Out-Null
    $download = Join-Path $downloadDir $assetName
    Write-Host 'Downloading the update...'
    Invoke-WebRequest -UseBasicParsing -Uri $asset.browser_download_url -OutFile $download

    $checksumAsset = $release.assets | Where-Object { $_.name -eq "$assetName.sha256" } | Select-Object -First 1
    if ($checksumAsset) {
        $checksumFile = Join-Path $downloadDir "$assetName.sha256"
        Invoke-WebRequest -UseBasicParsing -Uri $checksumAsset.browser_download_url -OutFile $checksumFile
        $expected = (((Get-Content -LiteralPath $checksumFile -Raw) -split '\s+')[0]).Trim().ToUpperInvariant()
        $actual = (Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash.ToUpperInvariant()
        if ($expected -and ($actual -ne $expected)) {
            throw "Downloaded installer failed its checksum check (expected $expected, got $actual). It was NOT run. Ask the sender for a fresh copy. Kept at: $download"
        }
        Write-Host 'Checksum verified.'
    }

    Write-Host 'Running the installer silently (close Revit was already checked)...'
    $proc = Start-Process -FilePath $download -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        throw "Installer exited with code $($proc.ExitCode). Downloaded file kept for inspection at: $download"
    }

    New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
    Set-Content -LiteralPath $versionFile -Value $tag -Encoding Ascii
    Remove-Item -LiteralPath $download -Force
    Write-Host "Update installed: $tag"
    Write-Host 'Now start Revit and test on a copy of a project.'
}
finally {
    if ($mutex -and $locked) { try { $mutex.ReleaseMutex() } catch { } }
    if ($mutex) { $mutex.Dispose() }
}
