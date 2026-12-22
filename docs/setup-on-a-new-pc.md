# SmoothRoute — super simple install

**Goal:** put SmoothRoute in Revit 2026. About 2 minutes of clicking.
**You need:** a Windows computer with Revit 2026 on it. Revit can be on
**any drive** (C:, D:, E: …) — that part is automatic.

## Easy way — you have the Setup file

The sender gives you one file: **SmoothRoute-Setup-2026.exe**

1. Close Revit (every Revit window).
2. Double-click that file.
3. Keep clicking **Next**, then **Finish**.
4. Open Revit → **Add-Ins → SmoothRoute**. Done!

Pop-ups you may see (all normal):

- “Windows protected your PC” → click **More info → Run anyway**.
- It asks where Revit 2026 is → choose the folder named **Revit 2026**
  (any drive). Don’t know where it is? Right-click the Revit icon →
  **Open file location** — that folder is it.
- It installs a small Microsoft helper → click **Yes** if asked, wait 1
  minute. Setup keeps going by itself.

Test it on a **copy** of a project first.

## Backup way — no Setup file? Use the ZIP

First, install this free helper (click through, agree to everything):

- .NET 8 download: https://dotnet.microsoft.com/en-us/download/dotnet/8.0
  → pick **Windows → x64 → SDK 8.0 → Installer** → Next → Next → Finish.

Then:

1. Close Revit (every Revit window).
2. Download this ZIP:
   https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/main.zip
3. Right-click the ZIP → **Extract All → Extract**.
4. Open the new folder → double-click **Update-SmoothRoute.cmd**.
5. If a folder window pops up: choose the folder named **Revit 2026**
   (any drive) → **OK**.
6. In the black window, type **Y** and press Enter. Wait for
   “Update installed successfully”.
7. Open Revit → **Add-Ins → SmoothRoute**. Done!

## If something goes wrong

- “Close Revit” → close Revit, then start again.
- Picked the wrong folder → start again, choose the folder named
  **Revit 2026** itself (not a shortcut, not a subfolder).
- Anything else → take a screenshot and send it to the sender.

That’s it. No coding, nothing to type except one **Y** in the backup way.

---
Maintainers: building the Setup file is in [installer.md](installer.md);
the updater method is in [updating.md](updating.md).
