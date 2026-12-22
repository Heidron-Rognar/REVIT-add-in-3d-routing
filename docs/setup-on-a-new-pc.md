# SmoothRoute on another PC — no coding needed

Share this page with anyone who needs SmoothRoute on their own computer.
No coding, GitHub, or PowerShell knowledge is needed.

There are two ways to install — they give the same result:

- **Option A (recommended):** you have a `SmoothRoute-Setup-2026.exe` file
  from the sender. One double-click, done.
- **Option B (fallback):** you don't have the Setup.exe, only the source
  ZIP. Still double-click only, but needs one extra free tool (below).

## Before you start — locations don't matter

- **Revit 2026 can be on any drive or in any folder** — C:, D:, E:, …
  It does **not** have to be on C:. Both options look in the usual places
  first; if they can't find Revit, they ask you to browse to it (see the
  folder-picker notes in each option).
- **The downloaded file can be anywhere** — Downloads folder, Desktop,
  USB stick, any drive. For the ZIP, extract it anywhere you like.
- **You never choose where SmoothRoute itself installs.** It installs
  automatically for your Windows user account (under
  `%LOCALAPPDATA%\SmoothRoute`). No admin password needed.
- The only folder you might ever need to point to is **Revit's own
  folder**: the folder containing `RevitAPI.dll`, usually named
  **`Revit 2026`** (for example `D:\Games\revit\Revit 2026`).
  Not sure where yours is? Right-click the Revit icon → **Open file
  location** — that folder is the one to pick. Don't pick a shortcut
  or a subfolder inside it.

## Option A (recommended): one-click installer

**You need first:** a Windows computer with **Autodesk Revit 2026**
installed (2024 / 2025 will not work). That's all — no .NET SDK, no
internet, no other tools. (The free .NET 8 runtime that Revit needs is
bundled inside Setup.exe and installed automatically only if missing.)

1. Get **`SmoothRoute-Setup-2026.exe`** from the sender
   (Messenger, Drive, email, USB — it's a single file).
2. **Close Revit completely** (all Revit windows). Setup will remind you
   if you forget, and will not close Revit for you.
3. **Double-click `SmoothRoute-Setup-2026.exe`** → **Next → Next → Finish**.
   - If it shows a **Revit 2026 folder** page, leave the suggested folder
     as-is — unless your Revit is installed somewhere unusual, in which
     case browse to the `Revit 2026` folder itself (any drive is fine).
   - If Windows SmartScreen says “Windows protected your PC”, click
     **More info → Run anyway** — only if you trust the sender
     (the installer is unsigned for now).
   - If it says the .NET 8 Desktop Runtime is being installed, just wait
     (~1 minute) and click **Yes** if Windows asks for permission.
     Setup then continues by itself — you don't need to download anything.
4. Open **Revit 2026**. If Revit asks about loading the add-in, choose
   **Always Load / Allow** (only if you trust the source — it is unsigned).
5. Go to **Add-Ins → SmoothRoute** and try it on a **COPY** of a project first.

Done — about 2 minutes. **Later updates:** get the newer
`SmoothRoute-Setup-2026.exe` from the sender, close Revit, double-click it
again. Your previous version is backed up automatically.

## Option B (fallback): ZIP + double-click updater

Only use this if you don't have the Setup.exe. It needs one extra free
prerequisite — the **.NET 8 SDK (x64)** from Microsoft:
https://dotnet.microsoft.com/en-us/download/dotnet/8.0
(choose **Windows → x64 → SDK 8.0 → Installer**; the *Runtime* alone will
not work for this method) — plus an internet connection for the download.

1. **Close Revit completely.**
2. Download the SmoothRoute ZIP:
   https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/main.zip
3. Right-click the ZIP → **Extract All** → anywhere you like
   (e.g. `Documents\SmoothRoute`, or any drive).
4. Open the extracted folder and **double-click `Update-SmoothRoute.cmd`**.
   Two things may happen, in this order:
   - A **folder window** may pop up asking for your Revit 2026 folder.
     This only happens if Revit isn't in a usual location (or this is its
     first run). Browse to the `Revit 2026` folder itself — any drive is
     fine — and click **OK**. It remembers your choice for next time.
     (If Revit is in a usual location, no window appears.)
   - Back in the black window, press **Y** only if you trust the
     sender/source. Wait for **“Update installed successfully”**
     (about 1 minute; the first time can take a bit longer).
5. Open Revit 2026 → **Add-Ins → SmoothRoute**, on a **COPY** of a project.

After Option B, later updates are: close Revit → Windows Start → search
**Update SmoothRoute** → press **Y** → reopen Revit.

## Troubleshooting (plain English)

| What you see | What to do |
|---|---|
| “Revit 2026 is still open” / “Close all Revit sessions…” | Close **every** Revit window (save first), then run the installer/updater again. |
| Folder picker / “RevitAPI.dll not found in …” | You picked the wrong folder. Rerun and choose the Revit 2026 folder **itself** (contains `RevitAPI.dll`, usually named `Revit 2026`, any drive). Tip: right-click Revit icon → **Open file location**. Never pick a shortcut or a subfolder. |
| SmartScreen “Windows protected your PC” (Option A) | **More info → Run anyway**, only if you trust the sender. |
| “.NET 8 Desktop Runtime” message | Option A: Setup handles this itself from its bundled copy — wait, and click **Yes** if Windows asks permission. If SmoothRoute still doesn't load afterwards, install **Desktop Runtime 8.0 x64** from https://dotnet.microsoft.com/en-us/download/dotnet/8.0 and reopen Revit. Option B: you need the **SDK** (not Runtime) from that link. |
| Black window error (Option B) | Screenshot it and send it back to the sender. Don't keep retrying blindly. |
| Revit doesn't show SmoothRoute | Same Windows user account as the install? Revit is **2026**? Reopened Revit after installing? Try closing and opening Revit once more. |

## Notes

- This is an experimental add-in, not an official Autodesk product.
  Always test on a copy of a project first.
- It installs only for your Windows user — another person sharing the same
  PC repeats this on their own account.
- Maintainers: how the Setup.exe is built is in
  [installer.md](installer.md); the source/updater method is in
  [updating.md](updating.md).
