# SmoothRoute — Revit 2026 routing prototype

[![CI](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/actions/workflows/ci.yml)

**Testing without Revit:** every push runs a headless sandbox on GitHub — geometry and sizing
checks, a C# parse + import check, and the browser routing lab. Open
**[Actions → CI](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/actions/workflows/ci.yml)**
to read a run (each one now carries a per-job summary), press **Run workflow** to test a branch on
demand without pushing anything, or reproduce it locally with the .NET 8 SDK only —
`dotnet run --project tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj`. No Revit, no
Revit licence and no Autodesk DLLs are involved. [What it does and does not prove](docs/testing.md).

**New: your own keyboard shortcut.** Revit assigns shortcuts to add-in ribbon buttons, so `3D` (or any free key string) can start 3D Routing without the ribbon. View → User Interface → Keyboard Shortcuts → SmoothRoute → 3D Routing → type `3D` → Assign. Pressing it again while a draft is live brings the draft back rather than discarding it. [Steps and suggested keys](docs/revit-viewport.md).

**New: Auto Dimension — MEP centerlines to grids.** The **Auto Dimension** ribbon command detects ducts, duct fittings, duct accessories, pipes, pipe fittings and pipe accessories in plan views and places native X/Y dimensions from supported element centers to the nearest grids. The window sets the dimension style name, font family, font size in mm, element groups, X/Y directions, and active-view or all-plan-views scope. Straight runs use centerline references where available; fittings/accessories use available family center/point references. Unsupported or rejected references are reported and skipped. [Usage, limits and required Revit 2026 host tests](docs/revit-auto-dimension.md). Experimental: normal native build/deployment and host validation remain required.

**New: choose the system type for an equipment route.** A family connector is usually left unclassified, so picking gear used to route into whichever system type sorted first in the project (a coil could land in CHWS when you meant CHWR). Now, when more than one type fits, the smart start shows the compatible **piping/HVAC system types with their classification** and remembers your answer for the next equipment pick; a concretely classified port, or a project with a single candidate, still starts with no dialog at all. The chosen system is shown in the draft label. [Detail](docs/revit-family-connectors.md).

**New branch preview: dialog-free smart start + equipment connector + family finish + Tab → Q.** Clicking **3D Routing** opens no start dialog at all — the next viewport click is **Smart start**: one pick on a pipe/duct/conduit free end connects (union/elbow or coupling), an interior pick on a straight run makes a branch with the existing Tee/Tap rules — a **45° wye/lateral or 90° tee** for pipes (the drawn first segment sets the angle), 90° for ducts/conduits, and an equipment pick (for example an AHU) starts at its exact free port with category/system/size inherited and the first segment straight along the port. During a draft, **Snap finish · FAMILY CONNECTOR** connects the far end the same way. This is piping/HVAC/physical-conduit only, not electrical circuit wiring. **Tab then Q (within 1.2 s)** toggles a 45° diagonal lock **in the same current plane** — that is also how you draw a 45° pipe wye first segment — and Tab then Space still changes plane presets. [Usage, limits and mandatory native tests](docs/revit-family-connectors.md). **Development branch only; native compilation/host testing remain required.**

**Branch preview: simple line cutter — Split With Gap (experimental).** In a project copy, open a vertical elevation/section, click the start of a cutting line with native snaps, extend the live red **horizontal segment**, and click its end to cut. Only **active-view visible straight native pipes, ducts and conduits whose centerlines cross that finite segment** qualify. Both pieces stay, separated by **1 mm along the run**. Hidden, cropped, beyond-depth and out-of-span crossings are excluded; no whole-project cutting plane, source-choice dialog or pre-cut review. Successful cuts return directly to the model with both pieces selected; skipped runs report reasons. Fittings/accessories and original outer connections stay; no recoloring or floor-side deletion. One Undo reverses the stroke. [Workflow, scope and native tests](docs/revit-floor-bom-trim.md). **This redo is branch-only, not merged to main; native compilation and in-host behavior remain unverified here.**

**New: visual ribbon buttons.** All SmoothRoute ribbon commands now have distinct icons and illustrated hover tooltips, including Auto Dimension. The label switch uses an eye/check for ON and a slashed eye for OFF. Artwork is embedded in the add-in DLL—no extra image-folder installation. [Icon legend, packaging and required native checks](docs/revit-ribbon-icons.md).

**New: Family + System Type + Size filter.** In **System Families**, choose a native Piping/HVAC **System Type**, then a **Family**, **Size** and type/size rows to count, highlight or temporarily isolate. This project-wide filter includes separate networks and disconnected native type assignments—not only one connected system. **Connected system only** remains an explicit alternative. No Mark edits or permanent graphics overrides. [Workflow, scope and required native tests](docs/revit-system-families.md). Experimental: native compilation/host validation remains required.

**New: live + saved 3D labels.** **3D Routing** now offers **Live 3D dimensions** and **Keep labels after Create**; the new **3D Labels** ribbon command adds/removes measurements on existing straight pipes, ducts and conduits. A solid nearby dimension line and camera-facing **length only** follow their owning elements while orbiting—no leader, extension lines or elevation/size block. Custom add-in graphics, not native Revit dimensions/tags; orthographic 3D only. [Workflow, persistence, display budgets and required host tests](docs/revit-3d-annotations.md). Experimental: native compilation/persistence/orbit behavior still needs Windows/Revit 2026 validation. Use **Labels ON/OFF** on the ribbon or **Show 3D labels** in the routing panel to hide/show all labels without deleting them; OFF is respected by Add/Create. Existing-element Add/Remove now uses normal Revit selection and **Enter in the focused Apply labels panel**—no blocking native Finish step or extra success dialog.

**Branch preview: saved editable tables.** The **Table** command supports arbitrary cell text, header-edge row/column resizing, 50–200% whole-table scaling, drag-reordering rows and columns, row/column edits, alignment, independent font family/bold/italic/RGB color styling, Ctrl+drag range selection, row/column copy, native dragging, and reopen/edit revisions in orthographic 3D, 2D, and sheet views. It is experimental and still requires native Revit build/plot validation. [Workflow and host checks](docs/revit-tables.md).

**New: nearby dashed connection guides.** Hover near a same-category pipe, duct or conduit for a target ring, broken-line final-leg preview, actual 3D cursor gap and target ID. Green passes the initial snap checks; amber explains a block. **Next target** cycles nearby candidates; **Use highlighted snap** locks the selected finish before Create. Ordinary clicks still do not connect. [Reach, safety limits and mandatory host tests](docs/revit-nearby-snapping.md). Experimental: native build/display/input/fitting tests remain required.

**New: pipe taps from Routing Preferences.** Interior pipe branches and finish snaps now follow the **main Pipe Type’s Preferred Junction Type**: **Tee** splits the main; **Tap** creates a real takeoff without splitting. Source taps let you choose an equal/smaller diameter; finish taps use the current route diameter (no larger than the main). No fallback tee/reducer. [Setup, limits and mandatory Revit tests](docs/revit-pipe-taps.md). Native pipe tap behavior remains unverified here.

**New: conduits + easier updates.** New routes, open-end extension and finish snaps now include conduits; same-size conduit tees are experimental and must fail safely if Revit/content cannot create them. [Conduit scope and tests](docs/revit-conduits.md). After installing this version once, close Revit and launch **Update SmoothRoute** from Windows Start (or `%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd`) for later download/build/install updates. [Updater instructions](docs/updating.md).

**New: finish snapping without restarting.** In an active 3D draft, use **Snap finish to existing · end / tee**, or **Snap finish · duct takeoff (no split)** for a true duct tap. Pick the destination, inspect the highlighted main/exact finish and Create. Backspace removes only the finish. [Workflow, scope and mandatory host tests](docs/revit-destination-snapping.md). This is explicit target-pick snapping, not automatic hover-to-connect.

This repository includes **source for a native Revit 2026 add-in**, including a unified in-view **3D Routing** command for new routes, pipe/duct open-end extensions and mid-run tees. It creates straight pipe/duct segments and elbow fittings from a user-defined route, including vertical runs via XYZ offsets. The **Extend Pipe** command connects a new route to an existing pipe's open end.

**Status: experimental, not Revit-host verified.** No precompiled installer or DLL is included. The source must be built on Windows against your installed Revit 2026 API. Compile and run the smoke tests below before trusting it with a real project. Always begin with a disposable copy.

## Try the browser simulator

A working standalone **React + Three.js browser lab** is included alongside the native add-in. It uses sample pipes, not your Revit model. Install Node.js **22.18+** (or Node.js 24 LTS), then from this repository folder:

```bash
npm ci
npm run dev
```

Open the address printed by Vite (usually `http://localhost:5173`). In Arena, use the running **SmoothRoute browser simulator** live preview.

1. Select an open endpoint in the model panel or click a green endpoint in the 3D view.
2. Click **Draw route** above the viewport, then click to place points. With the viewport focused, press **Tab** to cycle **XY → XZ → YZ** through your last point. Press **Enter** to finish or **Esc** to restore the previous draft. XYZ entry, presets and Step builder are still available.
3. Review the draft and click **Create simulated route**. Its new free end becomes the next source.
4. Undo a complete route, reset the scene, or export simulation geometry as JSON.

Orbit with left-drag, pan with right-drag, zoom with the scroll wheel, and use Top / Front / Isometric and Fit model for navigation. On touchscreens, use one finger to orbit and two fingers to pan/zoom. Without WebGL, the coordinate workflow remains usable but the 3D viewport is unavailable.

**Browser limits:** fittings are schematic markers; no Revit API/family, fitting-clearance, clash, slope, or actual connector checks are performed. No `.rvt` loading, Revit connection, or JSON-to-Revit importer exists. Type/system/diameter are inherited from the selected sample pipe (DN100 or DN150), not independently editable. State is local to the tab and resets on reload; JSON export is for inspection only, not project persistence.

For a production browser build:

```bash
npm run build
npm run preview -- --port 4173
```

The self-contained `dist/index.html` can also be deployed to a static host. Fonts are bundled locally; there are no external runtime services. [Browser testing details](docs/browser-demo.md).

## New: preview directly in Revit's 3D view

Click **Add-Ins → SmoothRoute → 3D Routing** and there is **no start dialog**: the next pick is Smart start (free end, run interior, or equipment connector). **Press Esc at that pick to start a standalone New route** — the first time it asks once, then remembers your answer for the session, so the arrow is no longer required for a new route. The button's arrow still offers **New Route**, **Open End** and **Branch 45/90°** as explicit, always-deterministic overrides. The former separate 3D Route / 3D Extend buttons are now one entry point:

1. Open an **orthographic 3D view**. Click **Add-Ins → SmoothRoute → 3D Routing** (no dialog) and pick the pipe/duct/conduit end, the run interior, or the equipment body. For a standalone route use the button's arrow → **New Route**, set type/system/level/size/start offset, then click the start point on the level + offset XY plane. No existing pipe or native work plane is required. For explicit pipe/duct connections use the arrow → **Open End** or **Branch 45/90°**. An equipment pick starts at its free connector with **no properties dialog** (auto-taken when there is only one); category/system/size are inherited, the native type comes from the last type you routed with (else the first matching profile), the level is the nearest one, and the first segment must leave straight along the port. The properties window appears only if the project has no usable type/system. See [family connector start/finish](docs/revit-family-connectors.md).
2. Move/click over the real model. DirectContext3D shows a pipe-sized wireframe and the active plane grid. **Tab / Shift+Tab** cycles **only XY/XZ/YZ** through the last clicked point. **Tab then Space** (within 1.2 s) cycles the four **45° diagonal/sloped planes**, not navigation. The dropdown selects any preset directly.
3. **Hold Space**, then use Revit's middle-drag pan, Shift+middle orbit or wheel zoom. Release **Space and all mouse buttons** to continue placing points automatically. The former Free movement button is removed. A small recovery palette is used only if focus changes or automatic return is unsafe.
4. **Change size without leaving 3D Routing:** at the top of the panel, enter **Pipe size** or **Duct size** in mm (diameter or width and height), then click **Apply size** or press **Enter in the field**. The new size applies from the next leg on; earlier legs keep theirs. Starting from an existing **pipe**, the first leg may already have another size at a tee, at a tap (up to the main's size) or at a free end, straight or turning. A duct end still needs a straight first leg. Compatible reducer/transition content is required. [Sizing rules and tests](docs/revit-viewport.md#change-size-while-routing).
5. **Create / Enter in the model area commits clicked points immediately**, without a separate review, second confirmation or success popup. The unclicked gold segment is excluded. Cancel removes temporary graphics without a transaction; Undo once removes a successfully committed route.

This uses a nearly transparent WPF input overlay aligned to the native viewport, **not the separate 2D pad**. The original commands remain as fallbacks, with their confirmation dialogs unchanged. All starting choices require orthographic views. Standalone **New Route** does not auto-connect to existing elements; existing-element connections accept native straight pipes/conduits and round/rectangular ducts. Interior pipe branches use the main type’s Tee/Tap preference; tees and turning joins remain matching-size while pipe taps may have a smaller branch. Duct wireframes are nominal round guides, not exact rectangular/oval profiles. This is not a full Plant 3D replacement. The user reported the prior new-route, extension and tee workflows working in Revit; the **new duct connection support still needs Windows/Revit host testing**. [Update instructions, native input scope, limitations and mandatory smoke tests](docs/revit-viewport.md).

**New: existing round/rectangular duct connections.** The unified open-end and tee choices now accept ducts with inherited profile/dimensions and rectangular roll preservation checks. [Scope and mandatory Revit tests](docs/revit-duct-connections.md). Experimental: no native compile/host test was possible here.

## Install on another Revit computer

1. Install **Windows x64, Revit 2026 and the [.NET 8 SDK (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)**. The runtime alone is not enough. Reopen PowerShell and check `dotnet --list-sdks` includes **8.0.xxx**.
2. [Download the latest source ZIP from **main**](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/main.zip). Right-click → **Extract All**. Open the extracted folder containing `scripts`, `revit` and `Update-SmoothRoute.cmd`; do not run from inside the ZIP.
3. **Close all Revit windows.** In that extracted folder, type `powershell` into File Explorer's address bar and press Enter.
4. Review the source, then run these commands if you trust it and your IT policy permits:

   ```powershell
   Set-ExecutionPolicy -Scope Process Bypass
   .\scripts\Install-Revit.ps1 -RevitInstallDir 'C:\Program Files\Autodesk\Revit 2026'
   ```

   **Replace the Revit path if needed.** Use the Revit 2026 folder containing `RevitAPI.dll` and `RevitAPIUI.dll`, not this extracted source folder. A custom-path example is `D:\Games\revit\Revit 2026`.
5. Wait for successful geometry tests, **0 build errors**, and the **Installed:** / **Assembly:** messages. If a test/build fails, stop and copy the error; **do not bypass it with `-SkipBuild`**.
6. Start Revit 2026, allow the unsigned add-in only if you trust it, and open a **disposable project copy**. Under **Add-Ins → SmoothRoute**, verify **3D Routing**, **3D Labels**, **System Families**, **Split With Gap** and **Auto Dimension** appear.

Installation is per Windows user; use the account that runs Revit. Administrator access is normally unnecessary for the add-in deployment. No Git, Node.js or Visual Studio installation is required. Internet access may be needed to restore .NET framework reference packs. Native builds and in-Revit behavior still need verification; test before relying on this experimental tool for work.

### Later updates

Close Revit, press **Win+R**, and run:

```text
%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd
```

Review the source/commit, type **Y**, wait for **Update installed successfully**, then reopen Revit. New installations follow **main**. An older installed updater may still show the development branch: installing the current main ZIP once replaces that launcher/feed configuration.

**Want to keep Revit open while it updates?** Revit loads an add-in once per session and cannot reload it, and the installed DLL is locked while Revit runs — so the new build can only take effect in a new session. Add `-Stage` instead:

```text
%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd -Stage
```

That downloads, builds and tests the update **with Revit still running** and installs nothing. Keep working; when you close Revit, run the same command without `-Stage` and it installs the staged build in seconds (no download, no build). Details: [updating.md](docs/updating.md).

See [the Revit guide](revit/README.md) for usage, troubleshooting and uninstall steps, and [updater details](docs/updating.md) for backups and update behavior. There is no precompiled DLL/installer download; the scripts build locally against your installed Revit 2026 API.

## What is implemented

- Native Revit **Create Route**, **Extend Pipe**, and unified **3D Routing** ribbon command and WPF settings dialog.
- Experimental **Auto Dimension** ribbon command for native X/Y MEP-center-to-grid dimensions with editable style name, font family and font size. [Host validation and limits](docs/revit-auto-dimension.md).
- Project pipe/duct types, matching system categories, reference levels, and millimetre sizing.
- Horizontal route picking on the active work plane at a fixed elevation.
- 3D routes using XYZ millimetre offsets relative to a picked anchor.
- A native **Tab plane routing pad**, with plane-local clicking, live segment preview, snapping, Ortho, and point undo. Tab changes planes only in the focused WPF pad, **not** the Revit model viewport. Native-pad compass locks use **Tab then N/S/E/W/U/D** (within 1.2s), mapped to internal ±Y/±X/±Z; repeat to unlock or use Tab then F. These are not Project/True North directions.
- Revit pipe/duct creation and elbows using the project's routing preferences.
- Existing-pipe open-end extension: inherited type/system/diameter, union or elbow connection, and physical-connection verification.
- Experimental **3D Routing ▾ → Branch 45/90°** (or Smart start on a run interior): pick along a straight pipe, then draw the first branch segment perpendicular (90° tee) or at **45° (wye/lateral, Tab → Q)**; the split/fitting is created and verified only at Create. Revit needs a matching 45° junction family in the pipe type, and a silently substituted 90° tee is rejected. [Branch limits and mandatory host tests](docs/revit-tee-branch.md).
- Suggestion routing engine: proposes 0–3 complete routes between two terminals, ranked by fewest elbows or shortest, with 45° risers optional; purely geometric today.
- One undoable transaction; errors roll back the whole route and any source-pipe changes.
- Validation for short/duplicate points, exact reversals, invalid coordinates and point count; straight-run simplification.
- **Suggestion routing:** **3D Routing ▾ → Suggest route** picks two straight runs (open end or interior branch on either side) and opens a normal draft pre-filled with the best proposal, scored by elbow count, 45°/90° elbows and length. **Previous/Next suggestion** cycles the rest; **Fittings the auto route must use** strictly filters to an exact elbow count while greying out counts that cannot be built for the active connection and bend settings; **Bends** strictly enforces 45°+90°, 45° only or 90° only across every turn; the HUD prints the active settings so a filter is visibly applied; **First/Second run: connect at** switches a side between its end and its middle without re-picking. Ducts and conduits run the same engine — only the type's content and sizes differ (see the per-category host check). Legs are scaled to the run size (two sizes, floor 100 mm) so an elbow has room to seat. You choose **end or middle** per side (end→end, end→middle, middle→end, middle→middle) and every proposal is clash-checked against nearby pipe/duct/conduit runs (centreline distance plus insulation) and against fitting/equipment bounding boxes; cable tray, structure and walls are still not covered. Only 45°/90° bends are proposed (no sharp V folds), and pairs that must turn around get a labelled detour. [Design, scope and limits](docs/revit-suggest-routing.md).
- **Pre-flight checks**: the branch HUD says whether the pipe type probably has 45° wye content, and a hovered finish snap says whether the destination type has the **union / elbow / junction** rule that join needs — so missing content is visible before Create, not after a rollback.
- Per-user build/install/uninstall PowerShell scripts and Revit-independent geometry test source.
- **Headless CI** on every push: Revit-free core checks, C# syntax parse and the browser lab. What that does and does not prove is in [testing](docs/testing.md).

## Extend an existing pipe (update)

Close Revit and run `.\scripts\Install-Revit.ps1` again to rebuild/reinstall the updated source. Then, in a disposable project copy:

1. Choose **Add-Ins → SmoothRoute → Extend Pipe**.
2. Select a straight, editable pipe **near its open end**, not its midpoint. The nearer end is used; if it is occupied the command rejects it rather than silently choosing the other end.
3. The source type, system, diameter, level and start position are inherited. Choose the **Tab plane routing pad** (default), horizontal picking or 3D XYZ offsets.
4. For horizontal mode, the source connector is already point 1. Pick the next point(s), then press Esc after at least one additional point. For 3D mode, offsets are anchored at the connector; no additional anchor pick is needed.
   For the native pad: click points, Tab cycles XY/XZ/YZ at the last point, Enter finishes, and Esc cancels. Then the existing model-creation confirmation appears.
5. Confirm creation. A straight extension requires a compatible **union**; a turn requires a compatible **elbow** in the type's routing preferences. Revit may trim the selected pipe end for the fitting.
6. Check the physical connection in Revit. Undo once to remove the route and restore the source pipe.

**A same-size straight extension lengthens the open run — for pipe, duct and conduit alike.** A same-size first route segment that continues straight out of the picked end makes *that same element longer* — no union, coupling, extra segment or fitting at all — and the route continues from its new end. Only a first segment that turns uses an elbow. So the rare union never blocks a straight extension on a pipe type that has no union content, and the run keeps its type, system, size, elevation and slope while the opposite end and its neighbours are verified unchanged.

The original **Extend Pipe** command is open-end only. For experimental tee/wye insertion use **3D Routing ▾ → Branch 45/90°**; finish a running route with **Snap finish to existing** without restarting ([guide](docs/revit-destination-snapping.md)). More detail and required connection tests are in [the Revit guide](revit/README.md#extend-an-existing-pipe).

## What is NOT implemented

Automatic obstacle avoidance, clash detection, continuous native orbit while the viewport input overlay captures route clicks, freehand smooth curves, reducing or angled duct/conduit branches, reducing finish tees, branches on fitting bodies, existing oval/flex/fabrication/linked duct or equipment connections, turn+reducer transitions other than at a pipe start, a browser-to-Revit bridge, and fabrication routing are **not** implemented. Straight open-end size mismatches can be suggested and (for straight approaches) created as reducer/transition fittings for pipes, ducts and conduits; verify loaded transition content in Revit. This is not a Plant 3D replacement or a production-certified add-in.

The browser simulator and the native Revit add-in are independent builds. Node.js is needed for the browser lab, **not** for the native add-in. Browser test success does not validate Revit API behavior. CI (`.github/workflows/ci.yml`) cannot compile against `RevitAPI.dll` either — see [testing](docs/testing.md) for exactly which failures it catches and which still need Revit.

## Contributing

`main` is owner-controlled and every change arrives as a reviewed pull request — outside contributions
come from a fork, not from write access to this repository. Fork, branch off `main`, run the three
Revit-free checks (`npm run typecheck`, `npm test`, the `tests/SmoothRoute.CoreTests` project), open the
PR and keep the diff to one topic. Opening an issue first is expected for new commands, fitting
behaviour, `ci.yml`, the installer/updater or any new dependency. Full flow, review-by-review behaviour,
the branch-protection settings that enforce it, and the local `git fetch origin pull/<n>/head` trick for
trying a PR without merging are in [CONTRIBUTING.md](CONTRIBUTING.md). How `main` is protected —
and why the owner can still land a green PR while nobody else can — is in
[docs/branch-protection.md](docs/branch-protection.md).

## Developer commands

Browser checks:

```bash
npm test
npm run typecheck
npm run build
# For browser integration tests (one-time Chromium installation):
npx playwright install chromium
npm run test:e2e
```


On Windows with Revit 2026 installed:

```powershell
.\scripts\Build-Revit.ps1
.\scripts\Install-Revit.ps1 -SkipBuild
```

Geometry-only tests require the .NET 8 SDK but not Revit:

```text
dotnet run --project tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj
```

The repository's Linux authoring environment has neither the .NET SDK nor Autodesk assemblies, so compilation, execution of these .NET tests, and Revit behavior have not been verified there. See [the manual test checklist](revit/README.md#first-run-smoke-test) for required integration validation.

## License

Source-available under the **[PolyForm Noncommercial License 1.0.0](LICENSE)**. You may read, fork,
modify and redistribute the code for any noncommercial purpose, including personal, hobby, study,
research and noncommercial-organisation use. **Commercial use — including selling, bundling, hosting
or using it to deliver paid client work — is reserved to the copyright holder**, who can issue a
separate commercial license. [What that means in practice](LICENSE-COMMERCIAL.md).

Contributions are accepted under the inbound terms in
[CONTRIBUTING.md](CONTRIBUTING.md#licensing-and-sign-off): you keep your copyright, license the patch
to the project under the same terms, and grant the holder the relicensing right needed to offer
commercial licenses covering the combined work.
