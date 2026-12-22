# Easier Windows updates

## Install this version once

Close **all** Revit sessions. Extract the complete source ZIP to a fresh folder and run from its root:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\Install-Revit.ps1 -RevitInstallDir 'D:\Games\revit\Revit 2026'
```

Use your actual Revit 2026 directory. Wait for successful geometry tests, **0 build errors**, and **Installed**. The installer remembers the directory and installs a durable updater outside the extracted source folder.

## Keeping Revit open: stage now, install at restart

Revit loads an add-in assembly **once per session**. There is no reload command and no unload API, and while Revit runs the installed DLL is locked, so nothing can replace it in place. The only way new code takes effect is a new Revit session.

What you can do is take the slow part — download, restore, build and the geometry tests, about a minute — out of that window:

```text
%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd -Stage
```

Run that **with Revit open**. It downloads the resolved commit, builds it and runs the same core tests, but installs nothing; the finished build waits in `%LOCALAPPDATA%\SmoothRoute\Updater\staged\<commit>`. Keep working in Revit.

When you are ready, close Revit and run the same shortcut again **without** `-Stage`. It recognises the staged commit, skips the download and the build entirely, and only copies files and rewrites the manifest — seconds instead of a minute. Only one staged build is kept; staging a newer commit discards the older one.

If you forget to stage and run the updater with Revit open, it still refuses to install and now tells you to use `-Stage`.

## Later: close Revit, then double-click

1. Save your project and **close Revit**.
2. Search Windows Start for **Update SmoothRoute**, or run:

   ```text
   %LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd
   ```

   You may make your own desktop shortcut to this file. If Start Menu shortcut creation is restricted by IT policy, the direct CMD still works.
3. Review the repository, main branch and exact commit shown. Enter **Y** only if you trust that source.
4. Wait for **Update installed successfully**, then restart Revit and smoke-test a project copy.

The root **Update-SmoothRoute.cmd** in this source download does the same job and is also usable before the first installation, provided Revit and the .NET SDK are installed. No Git/GitHub CLI or manual ZIP extraction is required on the Revit computer. A command window remains open so build errors can be read.

## What it does and does not do

- Follows **Heidron-Rognar/REVIT-add-in-3d-routing**, branch **main**, which now carries the published source. The add-in remains **experimental**, not a production-certified release. Older installed launchers can still follow the previous development branch; install the current [main source ZIP](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/main.zip) once to replace the durable updater with this main-tracking version.
- Resolves the branch to an immutable 40-character commit, shows it, and downloads that exact commit's source ZIP over HTTPS. It does not silently execute whatever a branch points to later in the download.
- Runs the regular installer, which runs the core geometry console tests and native build before replacing installed files. It does **not** bypass a failed test/build with SkipBuild, ask for GitHub credentials, install Autodesk DLLs, change your models or update while Revit is running.
- Uses your saved Revit directory. If no setting exists, tries `D:\Games\revit\Revit 2026` and `C:\Program Files\Autodesk\Revit 2026`, probes the Autodesk Revit 2026 uninstall registry entry, then (for double-click use) asks the user to browse to the Revit 2026 folder containing `RevitAPI.dll` — Revit may live on any drive/folder; the choice is saved via the installer settings. Other locations can also be supplied explicitly:

  ```powershell
  .\scripts\Update-SmoothRoute.ps1 -RevitInstallDir 'E:\My Revit 2026'
  ```

- Still requires **Windows, Revit 2026, the .NET 8 SDK (x64)** and Internet access to GitHub and any required .NET restore endpoints. This is an easier source updater, **not** a precompiled installer and **not** an in-Revit hot reload: `-Stage` builds while Revit runs, but the new code is only loaded by the next Revit session. Corporate script/network policies may need IT approval. The CMD sets an execution-policy override for its PowerShell process only, not a permanent machine setting.
- Saves only updater settings/path and the updater-installed commit/DLL hash at `%LOCALAPPDATA%\SmoothRoute\Updater\settings.json`; no credentials are stored. A matching installed commit+DLL hash with an existing manifest is reported as already current. It is not a signature/security verification of third-party binaries; only run source you trust.
- Serializes updater launches using a local named mutex. Two accidental updater windows cannot install simultaneously in the same Windows session. Do not run the manual installer/uninstaller concurrently with the updater.
- Preserves the existing backup step at `%LOCALAPPDATA%\SmoothRoute\Backups\2026\<timestamp>`. Backups remain after uninstall. The uninstaller removes the updater's known files and Start Menu shortcut as well as the add-in's known files; it does not erase project elements or unrelated files.
- On download/API/test/build failure, the installed DLL is not replaced. On a later installation-copy failure, use the printed backup to restore the prior DLL/support files and manifest with Revit closed. The updater retains downloaded source in its printed temporary folder on failure for inspection. Successful temporary downloads are cleaned up where possible.
- There is no hidden background updater, automatic startup check, credential prompt, scheduled task, mandatory admin elevation or telemetry.

The optional `-Yes` switch skips the source-trust confirmation for an intentionally scripted update. Do not use it to run unreviewed source. If this branch is renamed/deleted or GitHub rate-limits/blocks the request, the updater fails without falling back to another branch; obtain a reviewed replacement updater rather than guessing a new source.

## Windows acceptance checks

These scripts cannot be executed in this Linux workspace. Before relying on the updater:

1. Install once to the custom Revit folder above, verify the Start Menu/direct launcher and remembered path, and delete/move the extracted ZIP folder. The durable launcher must still run.
2. Try with Revit open: reject the install before any download/build/copy while telling you about `-Stage`. Then run `-Stage` with Revit still open: it must build and test, install nothing, and leave the staged folder plus `StagedCommit` in `settings.json`. Close Revit, run the updater without `-Stage`: it must say it is installing the staged build, skip the download/build, and back up the previous install as usual. Stage a second commit afterwards: the older staged folder must be removed. Start a second updater while the first is waiting for confirmation: reject the second. Decline confirmation: no installed-file changes.
3. Update a prior install, verify tests/build and backup output, recorded commit and DLL hash, installed manifest and successful launch in Revit. Run again unchanged: report current. Restore a different DLL or remove the manifest: rerun must reinstall rather than incorrectly skip.
4. Simulate offline/API/download failure and a failing native build/core test: retain the prior installed DLL and manifest. Errors must be visible in the CMD window. Never bypass them with SkipBuild.
5. Simulate an installation-copy failure in a disposable installation; verify the printed backup and manual restoration procedure. Reopen Revit only after restoration/success.
6. Uninstall with Revit closed: only known add-in/updater/shortcut files removed; existing backups and Revit project elements remain.
