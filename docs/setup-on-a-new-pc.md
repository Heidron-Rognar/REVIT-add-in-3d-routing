# SmoothRoute — one file, double-click, done

**You get ONE file:** `SmoothRoute-Setup-2026.exe`
That's the only install. Nothing else to download or install.
(If the file is too big for the chat, the sender will send you a
Google Drive / download link to that same one file.)

**You need:** a Windows computer with Revit 2026. Any drive is fine
(C:, D:, E: …) — the installer finds it.

1. Close Revit (every Revit window).
2. Double-click `SmoothRoute-Setup-2026.exe`.
3. Click **Next → Next → Finish**.
4. Open Revit → **Add-Ins → SmoothRoute**. Done! ✅

Pop-ups you may see (all normal, all inside this one installer):

- “Windows protected your PC” → **More info → Run anyway**
- It asks where Revit 2026 is → pick the folder named **Revit 2026**
  (any drive). Don’t know where it is? Right-click the Revit icon →
  **Open file location** — that folder is it.
- It installs a small Microsoft helper it carries inside → click **Yes**
  if asked, wait 1 minute. It keeps going by itself.

Please test on a **copy** of a project first.

**Later updates:** close Revit → Windows Start → search
**Update SmoothRoute** → press **Y** → done. (If it says no published
release yet, ask the sender for the newest Setup file.)

## If something goes wrong

- “Close Revit” → close Revit, then double-click the file again.
- Picked the wrong folder → run it again, pick the folder named
  **Revit 2026** itself (not a shortcut, not a subfolder).
- Lost the file? Ask the sender to send `SmoothRoute-Setup-2026.exe`
  again — don't install anything else instead.
- Anything else → screenshot it and send it to the sender.

Maintainers: building this one file is in [installer.md](installer.md).
The old ZIP/updater method (for developers) is in [updating.md](updating.md)
— team members should never need it.
