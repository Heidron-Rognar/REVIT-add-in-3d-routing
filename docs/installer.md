# One-click installer (`SmoothRoute-Setup-2026.exe`)

For sharing SmoothRoute with other people. They receive **one `.exe` file**
and just double-click it — no coding, no ZIP, no PowerShell, and **no
.NET SDK**. The only thing they must already have is **Windows + Revit 2026**.

> Status: the installer definition and packager are in the repo, but the
> `.exe` itself is built on a Windows PC (this authoring sandbox has no
> Windows/Revit/Inno Setup). The first build on Windows is the test — see
> the checklist below.

## How it works

| | Maintainer (you) | End user (other PCs) |
| --- | --- | --- |
| Needs | Windows + Revit 2026 + .NET 8 SDK + Inno Setup 6 or newer (one-time) | Windows + Revit 2026 only |
| Does | Build `Setup.exe` once per release | Double-click → Next → Finish |

- Installer definition: `installer/SmoothRoute.iss` (Inno Setup 6 or newer, free).
- Packager: `scripts/package-installer.ps1` — runs the Revit-free tests and
  Release build (`scripts/Build-Revit.ps1`), stages the DLL, compiles the
  `.exe`, and prints its SHA-256 hash.
- The `.exe` carries a **prebuilt, framework-dependent** DLL — the same
  files `Install-Revit.ps1` installs, minus the PDB. Revit 2026 provides
  the .NET 8 runtime at load time; the SDK is only needed to *build*.

## Build it (maintainer, one-time setup)

1. On the Windows PC with Revit 2026, install the free tools once:
   - **.NET 8 SDK (x64)** (not the Runtime):
     https://dotnet.microsoft.com/en-us/download/dotnet/8.0
   - **Inno Setup (latest from the link - 6 or 7+)**: https://jrsoftware.org/isdl.php
     (default install is fine — the packager auto-detects `ISCC.exe`)
2. Close Revit, then either double-click
   `scripts\Make-SmoothRoute-Installer.cmd`, or run:

   ```powershell
   .\scripts\package-installer.ps1
   # Custom Revit folder:
   .\scripts\package-installer.ps1 -RevitInstallDir 'D:\Games\revit\Revit 2026'
   ```

3. Output: **`installer\Output\SmoothRoute-Setup-2026.exe`** plus a printed
   SHA-256. Send only that file (Messenger, Drive, email, USB). Staging and
   Output folders are git-ignored — the `.exe` is a build artifact, not source.

**Distribution rule: the team gets this one `.exe` and nothing else** —
no SDK, ZIP, helper downloads, or cmd steps for them (with the runtime
bundled by default, Setup.exe is ~60 MB; if a chat app rejects that size,
send a Drive/download link to the same single file). The ZIP/updater
method is a developer fallback only and should not be sent to the
team. The SDK + Inno Setup installs above are
one-time tools on the maintainer's build PC only — never on team PCs.

## What the installer does for the end user

- Per-user install (**no admin prompt**): DLL to
  `%LOCALAPPDATA%\SmoothRoute\2026`, manifest to
  `%APPDATA%\Autodesk\Revit\Addins\2026\SmoothRoute.addin` (written with the
  user's real path, same `AddInId`/`SmoothRoute.App` as `Install-Revit.ps1`).
- **Blocks if Revit is open** with a plain message (it never force-closes
  Revit or risks unsaved work).
- **Finds Revit 2026** (`C:\Program Files\Autodesk\Revit 2026`, with the
  `D:\Games\revit\Revit 2026` fallback the updater uses); if neither fits,
  it shows a folder picker and validates `RevitAPI.dll`/`RevitAPIUI.dll`.
- **Bundles the .NET 8 Desktop Runtime** (the small ~57 MB prerequisite,
  downloaded once by the packager into git-ignored `installer/cache/`):
  if detection fails on the user's PC, Setup explains and installs it
  from the bundled copy (Windows permission prompt is expected), then
  re-checks. Revit 2026 normally provides this runtime, so most users
  never trigger it. `-IncludeDotNetRuntime $false` builds a small
  Setup.exe without it (Setup then just shows the Microsoft link).

### Why not bundle the .NET SDK instead?

Deliberately not. The SDK is needed only to **build** (~215 MB, and then
every user's PC would compile the add-in for ~a minute, usually needing
internet for restore — fragile and slow to send). Setup.exe already
carries the **prebuilt** DLL, so users need no SDK and run no cmd at all;
the only prerequisite worth bundling is the small runtime above.
- **Backs up** any previous install to
  `%LOCALAPPDATA%\SmoothRoute\Backups\2026\<timestamp>` before overwriting.
- Installs a Start-menu **Update SmoothRoute** (exe updater, no SDK):
  it checks the latest GitHub Release, verifies the published SHA-256
  when present, and silently runs the new `Setup.exe`. This replaces
  any old source-updater shortcut of the same name.
- Uninstall via *Settings → Apps* removes the DLL and manifest; backups and
  already-created project elements remain (same promise as the script
  uninstaller).

End-user steps are in [setup-on-a-new-pc.md](setup-on-a-new-pc.md).

## Publishing an update — pushing to GitHub alone does NOT update exe users

An installed `Setup.exe` is a snapshot of the moment it was built. Pushing
commits updates the **source** (and PCs on the SDK source-updater path),
but exe-installed PCs do not change and nothing checks GitHub in the
background. To update exe users:

1. Push/merge the code change as usual.
2. On the build PC, get the latest source, close Revit, re-run
   `scripts\Make-SmoothRoute-Installer.cmd` (or the packager `.ps1`).
   This produces a new `SmoothRoute-Setup-2026.exe` + `.exe.sha256`.
3. Publish that one file: attach it in chat / send a Drive link, **or**
   create a GitHub Release and upload the exe + checksum, e.g.
   `gh release create v2026.12.22 --title "SmoothRoute 2026.12.22" installer/Output/SmoothRoute-Setup-2026.exe installer/Output/SmoothRoute-Setup-2026.exe.sha256`
   A release gives a stable download link:
   `https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/releases/latest/download/SmoothRoute-Setup-2026.exe`
4. Tell the team: “new file — close Revit, double-click it.” The installer
   backs up the old version before overwriting.

The exe installs its own **Update SmoothRoute** checker (Start menu):
it compares the installed version with the latest GitHub Release tag,
downloads that release's exe (+ checksum verification when published),
and runs it silently — still no SDK on team PCs, and nothing runs in
the background (only when the user opens it). Tag releases with the
packager-printed version, e.g. `v2026.12.22-abc1234`, and attach both
`SmoothRoute-Setup-2026.exe` and its `.sha256` file. Until a release is
published, the checker politely tells users to ask the sender for the
newest exe file (running that file directly also still works).

## Honest limitations

- **Unsigned:** Windows SmartScreen may show “Windows protected your PC” →
  *More info → Run anyway*. Only send it to people who trust you as the
  source, and say so. Code signing needs a purchased certificate (later).
- **Built on one PC:** the DLL must be built against a real Revit 2026 —
  GitHub CI cannot do this (no Autodesk assemblies there), so releases are
  built locally with the packager above.
- **Revit 2026 only**, Windows x64 only — same as the script installer.

## First-build checklist (Windows acceptance)

1. Build once; confirm tests pass, `0` errors, and the `.exe` + SHA-256 print.
2. On a PC **without** the .NET SDK (a friend's PC or a VM snapshot works):
   close Revit → double-click Setup → Next → Finish → open Revit 2026 →
   **Add-Ins → SmoothRoute** appears and a command runs on a project copy.
3. Run Setup again with Revit open: it must refuse politely and install nothing.
4. Upgrade over an existing script/updater install: backup folder created,
   old *Update SmoothRoute* shortcut gone, commands still work.
5. Uninstall from *Settings → Apps* with Revit closed: DLL + manifest gone,
   backups remain.
6. Custom Revit folder: rename/move is complex — at least verify the folder
   picker appears when the default path is absent (e.g. test with the
   default folder temporarily unavailable in a VM).

If ISCC reports a script error on the first compile, send the maintainer
(the error text) — the `.iss` could not be compiled in the Linux sandbox.
