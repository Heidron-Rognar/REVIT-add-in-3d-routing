# SmoothRoute on another PC — no coding needed

Share this page with anyone who needs SmoothRoute on their own computer.
You do **not** need to know coding, GitHub, or PowerShell.

## Option A (recommended): one-click installer

**You need first:** a **Windows** computer with **Autodesk Revit 2026**
already installed. That's it — no .NET SDK, no downloads of tools,
nothing else. (2024 / 2025 will not work.)

1. Get the file **`SmoothRoute-Setup-2026.exe`** from the sender
   (Messenger, Drive, email, USB — it's a single file).
2. **Close Revit completely** (all Revit windows). Setup will remind you
   if you forget, and will not close Revit for you.
3. **Double-click `SmoothRoute-Setup-2026.exe`** → **Next → Next → Finish**.
   - No admin password is needed; it installs only for your Windows user.
   - If Windows SmartScreen says “Windows protected your PC”, click
     **More info → Run anyway** — only do this if you trust the sender
     (the installer is unsigned for now).
   - **Revit can be on any drive or folder** (C:, D:, etc. — it does not
     have to be on C:). Setup auto-finds the usual locations; if it shows
     a folder picker, browse to the Revit 2026 folder itself — the one
     containing `RevitAPI.dll`, usually named `Revit 2026` (for example
     `D:\Games\revit\Revit 2026`). Don't pick a shortcut or a subfolder.
     If it shows the usual `C:\Program Files\Autodesk\Revit 2026`, just
     leave it as-is.
4. Open **Revit 2026**. If Revit asks about loading the add-in, choose
   **Always Load / Allow** (only if you trust the source — it is unsigned).
5. Go to **Add-Ins → SmoothRoute** and try it on a **COPY** of a project first.

Done — about 2 minutes. **Later updates:** get the newer
`SmoothRoute-Setup-2026.exe` from the sender, close Revit, double-click it
again. Your previous version is backed up automatically.

## Option B (fallback): manual install from source

Only use this if you don't have the Setup.exe. It needs one extra free
prerequisite — the **.NET 8 SDK (x64)** from Microsoft:
https://dotnet.microsoft.com/en-us/download/dotnet/8.0
(choose **Windows → x64 → SDK 8.0 → Installer**; the *Runtime* alone will
not work for this method).

1. **Close Revit completely.**
2. Download the SmoothRoute ZIP:
   https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/main.zip
3. Right-click the ZIP → **Extract All** → anywhere you like
   (e.g. `Documents\SmoothRoute`, or any drive — location doesn't matter).
4. Open the extracted folder and **double-click `Update-SmoothRoute.cmd`**.
   Press **Y** only if you trust the sender/source. Wait for
   **“Update installed successfully”** (about 1 minute).
   - **Revit on any drive is fine** (not only C:). The updater first tries
     the usual locations (`C:\Program Files\Autodesk\Revit 2026` and
     `D:\Games\revit\Revit 2026`). If your Revit 2026 is somewhere else,
     it will ask you to **browse to the Revit 2026 folder** — choose the
     folder containing `RevitAPI.dll` (usually named `Revit 2026`).
     It remembers your choice for future updates.
5. Open Revit 2026 → **Add-Ins → SmoothRoute**, on a **COPY** of a project.

After Option B, later updates are: close Revit → Windows Start → search
**Update SmoothRoute** → press **Y** → reopen Revit.

## Troubleshooting (plain English)

| What you see | What to do |
|---|---|
| “Revit 2026 is still open” / “Close all Revit sessions…” | Close **every** Revit window (save first), then run the installer/updater again. |
| SmartScreen “Windows protected your PC” (Option A) | **More info → Run anyway**, only if you trust the sender. |
| “.NET 8 Desktop Runtime” message | Option A: Setup usually handles this itself — it checks for the free runtime and installs its bundled copy if missing (click **Yes** if Windows asks permission). If SmoothRoute still doesn't load, install **Desktop Runtime 8.0 x64** from https://dotnet.microsoft.com/en-us/download/dotnet/8.0 and reopen Revit. Option B: you need the **SDK** (not Runtime) from that link. |
| “RevitAPI.dll not found / Revit was not located” | Revit 2026 is probably in a non-standard folder (any drive is OK). Option A: browse to its folder in the installer. Option B: the updater should offer a folder browser — choose the folder containing `RevitAPI.dll` (itself named `Revit 2026`, not a shortcut/subfolder). If you cancelled or it still fails, ask the sender for help — don't guess. |
| Black window error (Option B) | Screenshot it and send it back to the sender. Don't keep retrying blindly. |
| Revit doesn't show SmoothRoute | Same Windows user account as the install? Revit is **2026**? Reopened Revit after installing? Try closing and opening Revit once more. |

## Notes

- This is an experimental add-in, not an official Autodesk product.
  Always test on a copy of a project first.
- It installs only for your Windows user — another person sharing the same
  PC repeats this on their own account.
- **Revit's own folder can be on any drive** — C:, D:, or elsewhere; both
  options find it (usual locations automatically, otherwise by asking you
  to browse to it). The ZIP/Setup.exe can also be downloaded and extracted
  anywhere. SmoothRoute itself always installs per-user under
  `%LOCALAPPDATA%\SmoothRoute` and `%APPDATA%\Autodesk\Revit\Addins\2026`.
- Maintainers: how the Setup.exe is built is in
  [installer.md](installer.md); the source/updater method is in
  [updating.md](updating.md).
