[CmdletBinding()]
param(
    [string]$RevitInstallDir = '',
    [switch]$Yes,
    # Build and test the latest commit while Revit keeps running. Installation happens on the
    # next run, after Revit is closed, and takes seconds because nothing is downloaded or built.
    [switch]$Stage
)
$ErrorActionPreference = 'Stop'

# Follow the published main branch; the add-in remains experimental.
# Resolve it to an immutable commit BEFORE downloading/executing any source.
$repository = 'Heidron-Rognar/REVIT-add-in-3d-routing'
$branch = 'main'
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
    if ((Get-Process -Name Revit -ErrorAction SilentlyContinue) -and -not $Stage) {
        throw 'Close ALL Revit sessions, then run the updater again. Revit cannot reload an add-in while it runs: use -Stage to download, build and test the update while Revit stays open, then run the updater once more after closing Revit to install it in seconds.'
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install the .NET 8 SDK (x64), then reopen this updater. The runtime alone is not enough.' }
    $settings = $null
    if (Test-Path -LiteralPath $configPath) { $settings = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir) -and $settings) { $RevitInstallDir = [string]$settings.RevitInstallDir }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir)) {
        foreach ($candidate in @('D:\Games\revit\Revit 2026', 'C:\Program Files\Autodesk\Revit 2026')) {
            if (Test-Path -LiteralPath (Join-Path $candidate 'RevitAPI.dll')) { $RevitInstallDir = $candidate; break }
        }
    }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir)) {
        # Last resort for non-coder double-click use: Revit 2026 may live on any
        # drive/folder, not only the two standard locations tried above. Probe
        # the Autodesk uninstall registry entry, then browse for the folder
        # containing RevitAPI.dll. Install-Revit.ps1 saves the result to the
        # updater settings, so this is asked only once.
        try {
            foreach ($uninstallRoot in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*')) {
                $entry = Get-ItemProperty -Path $uninstallRoot -ErrorAction SilentlyContinue |
                    Where-Object { $_.DisplayName -like 'Autodesk Revit 2026*' -and $_.InstallLocation } |
                    Select-Object -First 1
                if ($entry -and (Test-Path -LiteralPath (Join-Path ([string]$entry.InstallLocation) 'RevitAPI.dll'))) {
                    $RevitInstallDir = ([string]$entry.InstallLocation).TrimEnd('\')
                    break
                }
            }
        }
        catch { }
        if ([string]::IsNullOrWhiteSpace($RevitInstallDir)) {
            $picked = $null
            try {
                Add-Type -AssemblyName System.Windows.Forms
                $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
                $dialog.Description = 'Choose your Autodesk Revit 2026 folder — the folder containing RevitAPI.dll (usually named "Revit 2026"). It can be on any drive, for example D:\Games\revit\Revit 2026.'
                $dialog.ShowNewFolderButton = $false
                if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { $picked = $dialog.SelectedPath }
            }
            catch { $picked = $null }
            if (-not $picked) {
                $typed = Read-Host 'Revit 2026 folder not found automatically. Paste the full path to your Revit 2026 folder (or press Enter to cancel)'
                $picked = ([string]$typed).Trim().Trim('"')
            }
            if ($picked -and (Test-Path -LiteralPath (Join-Path $picked 'RevitAPI.dll'))) {
                $RevitInstallDir = $picked.TrimEnd('\')
                Write-Host "Using the Revit folder you chose: $RevitInstallDir"
            }
            elseif ($picked) {
                throw "RevitAPI.dll was not found in '$picked'. Choose the Revit 2026 installation folder itself (the one containing RevitAPI.dll, usually named 'Revit 2026'), not a shortcut or subfolder — or run Update-SmoothRoute.ps1 -RevitInstallDir '<folder>'."
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($RevitInstallDir)) { throw 'Revit 2026 was not located. Run Update-SmoothRoute.ps1 -RevitInstallDir with your Revit 2026 folder (any drive is fine).' }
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
    $stagingRoot = Join-Path $env:LOCALAPPDATA 'SmoothRoute\Updater\staged'
    if (-not $Stage -and $settings -and $settings.StagedCommit -eq $sha -and $settings.StagedRoot) {
        $stagedRoot = [string]$settings.StagedRoot
        $stagedInstaller = Join-Path $stagedRoot 'scripts\Install-Revit.ps1'
        if (Test-Path -LiteralPath $stagedInstaller) {
            Write-Host "Installing the build that was staged earlier for $sha. No download, no build."
            & $stagedInstaller -RevitInstallDir $RevitInstallDir -SkipBuild
            Write-Host "Update installed successfully: $sha"
            Write-Host 'Restart Revit and smoke-test on a disposable project copy before using real work.'
            try { Remove-Item -LiteralPath (Split-Path -Parent $stagedRoot) -Recurse -Force }
            catch { Write-Warning "The update succeeded, but the staged source could not be removed: $stagedRoot" }
            $work = $null
            return
        }
    }
    Write-Host 'This downloads, builds and runs source scripts from the repository above. Only proceed if you trust it.'
    Write-Host 'The installer runs the core tests/build before replacing the DLL and backs up the previous install.'
    if (-not $Yes) {
        $answer = Read-Host 'Download and install this commit? [y/N]'
        if ($answer -notmatch '^(?i:y|yes)$') { Write-Host 'Cancelled. No install changes.'; return }
    }
    if ($Stage) {
        # Only one staged build is kept: the newest. A stale stage must never be installed by accident.
        if (Test-Path -LiteralPath $stagingRoot) {
            try {
                Get-ChildItem -LiteralPath $stagingRoot -Directory |
                    Where-Object { $_.Name -ne $sha } |
                    Remove-Item -Recurse -Force -ErrorAction Stop
            }
            catch { Write-Warning "An older staged build could not be removed: $($_.Exception.Message)" }
        }
        $work = Join-Path (Join-Path $stagingRoot $sha) 'download'
        if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
        Write-Host "Staging into: $work"
    }
    else {
        $work = Join-Path ([IO.Path]::GetTempPath()) ('SmoothRoute-update-' + [Guid]::NewGuid().ToString('N'))
    }
    New-Item -ItemType Directory -Path $work | Out-Null
    $archive = Join-Path $work 'source.zip'
    Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/$repository/archive/$sha.zip" -Headers $headers -OutFile $archive
    $extract = Join-Path $work 'source'
    Expand-Archive -LiteralPath $archive -DestinationPath $extract
    if ($Stage) { try { Remove-Item -LiteralPath $archive -Force } catch { } }
    $roots = @(Get-ChildItem -LiteralPath $extract -Directory)
    if ($roots.Count -ne 1) { throw 'The downloaded archive has an unexpected folder layout.' }
    $root = $roots[0].FullName
    $installer = Join-Path $root 'scripts\Install-Revit.ps1'
    if (-not (Test-Path -LiteralPath $installer) -or -not (Test-Path -LiteralPath (Join-Path $root 'revit\SmoothRoute.Addin\SmoothRoute.Addin.csproj'))) {
        throw 'The downloaded commit does not contain the expected Revit installer/project.'
    }
    # Installation records this exact commit only after a successful build and copy.
    @{ Commit = $sha } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root '.smoothroute-update.json') -Encoding UTF8
    if ($Stage) {
        Write-Host 'Building and testing while Revit stays open...'
        & (Join-Path $root 'scripts\Build-Revit.ps1') -RevitInstallDir $RevitInstallDir
        $stagedDll = Join-Path $root 'revit\SmoothRoute.Addin\bin\Release\net8.0-windows\SmoothRoute.Addin.dll'
        if (-not (Test-Path -LiteralPath $stagedDll)) { throw 'The staged build produced no add-in DLL.' }
        $updaterConfig = Split-Path -Parent $configPath
        New-Item -ItemType Directory -Force -Path $updaterConfig | Out-Null
        $record = if ($settings) { $settings } else { [pscustomobject]@{} }
        $record | Add-Member -NotePropertyName StagedCommit -NotePropertyValue $sha -Force
        $record | Add-Member -NotePropertyName StagedRoot -NotePropertyValue $root -Force
        $record | ConvertTo-Json | Set-Content -LiteralPath $configPath -Encoding UTF8
        Write-Host ''
        Write-Host "Staged and tested: $sha"
        Write-Host 'Nothing was installed yet, and Revit did not need to close. Revit loads an add-in once per session and cannot reload it.'
        Write-Host 'When you are ready: close Revit, then run this same updater again. It installs the staged build in seconds.'
        $work = $null
        return
    }
    & $installer -RevitInstallDir $RevitInstallDir
    try { if (Test-Path -LiteralPath $stagingRoot) { Remove-Item -LiteralPath $stagingRoot -Recurse -Force } }
    catch { Write-Warning "The update succeeded, but an older staged build could not be removed: $stagingRoot" }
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
