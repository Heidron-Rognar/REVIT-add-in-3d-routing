# SmoothRoute on another PC — no coding needed

Share this page with anyone who needs SmoothRoute on their own computer.
It takes about 5 minutes. You do **not** need to know coding, GitHub, or PowerShell.

## You need first (checklist)

- [ ] A **Windows** computer (64-bit)
- [ ] **Autodesk Revit 2026** already installed (2024 / 2025 will not work)
- [ ] **.NET 8 SDK (x64)** — this is free, from Microsoft:
  - Download page: https://dotnet.microsoft.com/en-us/download/dotnet/8.0
  - On that page choose **Windows → x64 → SDK 8.0 → Installer** (`.exe`)
  - ⚠️ Get the **SDK**, *not* the "Runtime". The runtime alone will not work.
  - Install it, then **restart the computer if it asks**, or close and reopen windows.
- [ ] An internet connection (for the first download and build)

> You do **not** need: Visual Studio, Git, a GitHub account, or Node.js.

## Install — first time on a new PC

1. **Close Revit completely** (all Revit windows).
2. Download the SmoothRoute ZIP:
   https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/main.zip
3. Find the downloaded ZIP (usually in **Downloads**) →
   right-click → **Extract All** → extract it to e.g. `Documents\SmoothRoute`.
4. Open the extracted folder and **double-click `Update-SmoothRoute.cmd`**.
5. If it asks `Y` to confirm — press **Y** only if you trust the sender/source.
   Wait until you see **"Update installed successfully"** (about 1 minute).
   Leave the black window open until it finishes. Do not force-close errors —
   read what it says and see Troubleshooting below.
6. Open **Revit 2026**. If Revit asks about loading the add-in, choose
   **Always Load / Allow** (only if you trust the source — it is unsigned).
7. Go to **Add-Ins → SmoothRoute** and try it on a **COPY** of a project first.

Done. You can delete the extracted ZIP folder afterwards.

## Later updates (even easier)

After the first install, you never need the ZIP again:

1. Close Revit.
2. Press Windows Start → search **Update SmoothRoute** → open it
   (or run `%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd`).
3. Press **Y**, wait for success, reopen Revit.

Still working and don't want to close Revit? You can pre-build with
`-Stage`, but for most people just closing Revit and updating is simpler.

## Troubleshooting (plain English)

| What you see | What to do |
|---|---|
| "Close all Revit sessions…" | Close **every** Revit window, then double-click the updater again. |
| "Install the .NET 8 SDK…" | Install the **SDK 8.0 x64** from the link above (not the Runtime), then try again. |
| "Revit was not located / Missing RevitAPI.dll" | Revit 2026 is probably in a non-standard folder. Ask the sender for help — don't guess. |
| Black window closes too fast / script blocked | Use the double-click `Update-SmoothRoute.cmd` method above. Don't change Windows security settings permanently. |
| Revit doesn't show SmoothRoute | Make sure you installed on the same Windows user account, Revit is **2026**, and you reopened Revit after installing. |
| Anything else fails | Screenshot the black window error and send it back to the sender. Don't keep retrying blindly. |

## Notes

- This is an experimental add-in, not an official Autodesk product.
  Always test on a copy of a project first.
- It installs only for your Windows user — another person sharing the same
  PC needs to repeat this on their own account.
- Normal Revit folder assumed: `C:\Program Files\Autodesk\Revit 2026`.
  If Revit is installed elsewhere, ask for help with the custom-folder option.
