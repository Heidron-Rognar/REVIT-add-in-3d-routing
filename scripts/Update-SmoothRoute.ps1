[CmdletBinding()]
param(
    [string]$RevitInstallDir = '',
    [switch]$Yes
)
$ErrorActionPreference = 'Stop'

# This updater intentionally follows this project's experimental routing branch, not main.
# Resolve it to an immutable commit BEFORE downloading/executing any source.
$repository = 'Heidron-Rognar/REVIT-add-in-3d-routing'
$branch = 'arena/3976ee1c-revit-add-in-3d-routing'
$configPath = Join-Path $env:LOCALAPPDATA 'SmoothRoute\Updater\settings.json'
$work = $null
$mutex = $null
$locked = $false
try {
    if ($env:OS -ne 'Windows_NT') { throw 'Run this updater on your Windows Revit computer.' }
    $mutex = [Threading.Mutex]::new($false, 'Local\SmoothRoute-Updater-2026')
    try { $locked = $mutex.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw 'Another SmoothRoute updater is already running. Close it before retrying.' }
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { throw 'Close ALL Revit sessions, then run the updater again.' }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install the .NET 8 SDK (x64), then reopen this updater. The runtime alone is not enough.' }
    $settings = $null
    if (Test-Path -LiteralPath $configPath) { $settings = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir) -and $settings) { $RevitInstallDir = [string]$settings.RevitInstallDir }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir)) {
        foreach ($candidate in @('D:\Games\revit\Revit 2026', 'C:\Program Files\Autodesk\Revit 2026')) {
            if (Test-Path -LiteralPath (Join-Path $candidate 'RevitAPI.dll')) { $RevitInstallDir = $candidate; break }
        }
    }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir)) { throw 'Revit was not located. Run Update-SmoothRoute.ps1 -RevitInstallDir with your Revit 2026 folder.' }
    foreach ($assembly in @('RevitAPI.dll', 'RevitAPIUI.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $RevitInstallDir $assembly))) { throw "Missing $assembly in '$RevitInstallDir'. Supply the correct -RevitInstallDir." }
    }
    # GitHub now requires TLS 1.2; Windows PowerShell 5.1 may otherwise use an older default.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $headers = @{ 'User-Agent' = 'SmoothRoute-Updater'; 'Accept' = 'application/vnd.github+json' }
    $encodedBranch = [Uri]::EscapeDataString($branch)
    $commit = Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/commits/$encodedBranch" -Headers $headers
    $sha = [string]$commit.sha
    if ($sha -notmatch '^[0-9a-f]{40}$') { throw 'GitHub returned an invalid commit. Nothing has been installed.' }
    Write-Host "SmoothRoute source: $repository"
    Write-Host "Experimental branch: $branch"
    Write-Host "Resolved commit: $sha"
    Write-Host "Revit folder: $RevitInstallDir"
    $installedDll = Join-Path $env:LOCALAPPDATA 'SmoothRoute\2026\SmoothRoute.Addin.dll'
    $installedManifest = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2026\SmoothRoute.addin'
    if ($settings -and $settings.LastInstalledCommit -eq $sha -and
        (Test-Path -LiteralPath $installedDll) -and (Test-Path -LiteralPath $installedManifest) -and
        (Get-FileHash -LiteralPath $installedDll -Algorithm SHA256).Hash -eq $settings.InstalledDllSha256) {
        Write-Host 'This commit was already installed by the updater. No update is needed.'
        return
    }
    Write-Host 'This downloads, builds and runs source scripts from the repository above. Only proceed if you trust it.'
    Write-Host 'The installer runs the core tests/build before replacing the DLL and backs up the previous install.'
    if (-not $Yes) {
        $answer = Read-Host 'Download and install this commit? [y/N]'
        if ($answer -notmatch '^(?i:y|yes)$') { Write-Host 'Cancelled. No install changes.'; return }
    }
    $work = Join-Path ([IO.Path]::GetTempPath()) ('SmoothRoute-update-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $archive = Join-Path $work 'source.zip'
    Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/$repository/archive/$sha.zip" -Headers $headers -OutFile $archive
    $extract = Join-Path $work 'source'
    Expand-Archive -LiteralPath $archive -DestinationPath $extract
    $roots = @(Get-ChildItem -LiteralPath $extract -Directory)
    if ($roots.Count -ne 1) { throw 'The downloaded archive has an unexpected folder layout.' }
    $root = $roots[0].FullName
    $installer = Join-Path $root 'scripts\Install-Revit.ps1'
    if (-not (Test-Path -LiteralPath $installer) -or -not (Test-Path -LiteralPath (Join-Path $root 'revit\SmoothRoute.Addin\SmoothRoute.Addin.csproj'))) {
        throw 'The downloaded commit does not contain the expected Revit installer/project.'
    }
    # Installation records this exact commit only after a successful build and copy.
    @{ Commit = $sha } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root '.smoothroute-update.json') -Encoding UTF8
    & $installer -RevitInstallDir $RevitInstallDir
    Write-Host "Update installed successfully: $sha"
    Write-Host 'Restart Revit and smoke-test on a disposable project copy before using real work.'
    try { Remove-Item -LiteralPath $work -Recurse -Force }
    catch { Write-Warning "The update succeeded, but temporary source could not be removed: $work" }
    $work = $null
}
catch {
    if ($work) { Write-Host "Downloaded source/log context retained at: $work" }
    Write-Host 'Update did not complete. Do not use -SkipBuild to bypass a failed test/build.'
    Write-Host 'If installation copying failed, use the backup path printed by the installer to restore the previous files with Revit closed.'
    throw
}
finally {
    if ($locked -and $mutex) { $mutex.ReleaseMutex() }
    if ($mutex) { $mutex.Dispose() }
}
