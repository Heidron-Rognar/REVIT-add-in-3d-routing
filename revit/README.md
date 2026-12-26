# Revit 2026 build, deployment and usage

**New: Auto Dimension — MEP centerlines to grids.** The **Auto Dimension** ribbon command detects ducts, duct fittings, duct accessories, pipes, pipe fittings and pipe accessories visible in the target plan view(s) and places native dimensions from each supported element center to the nearest grid — **X to vertical grids, Y to horizontal grids**. The Auto Dimension window lets you name the dimension style, choose its font family and font size (mm), pick which element types to include, toggle X/Y, and choose the active plan view or all plan views. The style name, font and size are saved as a project dimension type; an exact or numeric-suffixed linear type from the same naming scheme is reused only when its font and size already match, otherwise a new unique type is created. Straight runs use their centerline references where Revit exposes them; point-based fittings and accessories use available family center/point references. Unsupported geometry or references Revit rejects are reported and skipped rather than replaced with an outer face. One Undo removes all created dimensions and any newly created dimension type. Experimental: normal native build/deployment and host validation remain required. [Usage, limits and mandatory native tests](../docs/revit-auto-dimension.md).

**New: choose the system type for an equipment route.** A family connector is usually left unclassified, so picking gear used to route into whichever system type sorted first in the project (a coil could land in CHWS when you meant CHWR). Now, when more than one type fits, the smart start shows the compatible **piping/HVAC system types with their classification** and remembers your answer for the next equipment pick; a concretely classified port, or a project with a single candidate, still starts with no dialog at all. The chosen system is shown in the draft label. [Detail](docs/revit-family-connectors.md).

**New branch preview: dialog-free smart start + equipment connector + family finish + Tab → Q.** Clicking **3D Routing** opens no start dialog at all — the next viewport click is **Smart start**: one pick on a pipe/duct/conduit free end connects (union/elbow or coupling), an interior pick on a straight run makes a branch with the existing Tee/Tap rules — **45° wye/lateral or 90° tee** for pipes (the drawn first segment sets the angle), 90° for ducts/conduits, and an equipment pick (for example an AHU) starts at its exact free port with category/system/size inherited and the first segment straight along the port. During a draft, **Snap finish · FAMILY CONNECTOR** connects the far end the same way. This is piping/HVAC/physical-conduit only, not electrical circuit wiring. **Tab then Q (within 1.2 s)** toggles a 45° diagonal lock **in the same current plane**; Tab then Space still changes plane presets. [Usage, limits and mandatory native tests](../docs/revit-family-connectors.md). **Development branch only; native compilation/host testing remain required.**

**Branch preview: simple line cutter — Split With Gap (experimental).** In a project copy, open a vertical elevation/section, click the start of a cutting line with native snaps, draw its live red segment in **any direction**, and click its endpoint to cut. Only **active-view visible straight native pipes, ducts and conduits whose projected centerlines uniquely intersect that finite segment** qualify—including horizontal runs crossed by a vertical stroke. Both pieces stay, separated by **1 mm along the run**. Hidden, cropped, beyond-depth, parallel/overlapping and out-of-span crossings are excluded; no whole-project cutting plane, source-choice dialog or pre-cut review. Successful cuts return directly to the model with both pieces selected; skipped runs report reasons. Fittings/accessories and original outer connections stay; no recoloring or floor-side deletion. One Undo reverses the stroke. [Workflow, scope and native tests](../docs/revit-floor-bom-trim.md). **This redo is branch-only, not merged to main; native compilation and in-host behavior remain unverified here.**

**New: visual ribbon buttons.** The SmoothRoute ribbon commands now have distinct icons and illustrated hover tooltips. The label switch uses an eye/check for ON and a slashed eye for OFF. Artwork is embedded in the add-in DLL—no extra image-folder installation. [Icon legend, packaging and required native checks](../docs/revit-ribbon-icons.md).

**New: Family + System Type + Size filter.** In **System Families**, choose a native Piping/HVAC **System Type**, then a **Family**, **Size** and type/size rows to count, highlight or temporarily isolate. This project-wide filter includes separate networks and disconnected native type assignments—not only one connected system. **Connected system only** remains an explicit alternative. No Mark edits or permanent graphics overrides. [Workflow, scope and required native tests](../docs/revit-system-families.md). Experimental: native compilation/host validation remains required.

**New: live + saved 3D labels.** **3D Routing** now offers **Live 3D dimensions** and **Keep labels after Create**; the new **3D Labels** ribbon command adds/removes measurements on existing straight pipes, ducts and conduits. A solid nearby dimension line and camera-facing **length only** follow their owning elements while orbiting—no leader, extension lines or elevation/size block. Custom add-in graphics, not native Revit dimensions/tags; orthographic 3D only. [Workflow, persistence, display budgets and required host tests](../docs/revit-3d-annotations.md). Experimental: native compilation/persistence/orbit behavior still needs Windows/Revit 2026 validation. Use **Labels ON/OFF** on the ribbon or **Show 3D labels** in the routing panel to hide/show all labels without deleting them; OFF is respected by Add/Create. Existing-element Add/Remove now uses normal Revit selection and **Enter in the focused Apply labels panel**—no blocking native Finish step or extra success dialog.

**Branch preview: saved editable tables.** The **Table** command creates tables in orthographic 3D, 2D, and sheet views with arbitrary cell text, draggable column splitters, row/column editing, per-cell alignment, independent font family/bold/italic/RGB color styling, Ctrl+drag range selection, and row/column copy. Tables use native Revit geometry/groups for dragging and extensible storage for reopen/edit revisions; legacy payloads receive explicit default styles. **This is experimental and unvalidated in the Revit host**; see [usage, representation limits, and mandatory native checks](../docs/revit-tables.md).

**New: nearby dashed connection guides.** Hover near a same-category pipe, duct or conduit for a target ring, broken-line final-leg preview, actual 3D cursor gap and target ID. Green passes the initial snap checks; amber explains a block. **Next target** cycles nearby candidates; **Use highlighted snap** locks the selected finish before Create. Ordinary clicks still do not connect. [Reach, safety limits and mandatory host tests](../docs/revit-nearby-snapping.md). Experimental: native build/display/input/fitting tests remain required.

**New: pipe taps from Routing Preferences.** Interior pipe branches and finish snaps now follow the **main Pipe Type’s Preferred Junction Type**: **Tee** splits the main; **Tap** creates a real takeoff without splitting. Source taps let you choose an equal/smaller diameter; finish taps use the current route diameter (no larger than the main). No fallback tee/reducer. [Setup, limits and mandatory Revit tests](../docs/revit-pipe-taps.md). Native pipe tap behavior remains unverified here.

**New: conduits + easier updates.** New routes, open-end extension and finish snaps now include conduits; same-size conduit tees are experimental and must fail safely if Revit/content cannot create them. [Conduit scope and tests](../docs/revit-conduits.md). After installing this version once, close Revit and launch **Update SmoothRoute** from Windows Start (or `%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd`) for later download/build/install updates. [Updater instructions](../docs/updating.md).

**New: finish snapping without restarting.** In an active 3D draft, use **Snap finish to existing · end / tee**, or **Snap finish · duct takeoff (no split)** for a true duct tap. Pick the destination, inspect the highlighted main/exact finish and Create. Backspace removes only the finish. [Workflow, scope and mandatory host tests](../docs/revit-destination-snapping.md). This is explicit target-pick snapping, not automatic hover-to-connect.

**New: existing round/rectangular duct connections.** The unified open-end and tee choices now accept ducts with inherited profile/dimensions and rectangular roll preservation checks. [Scope and mandatory Revit tests](../docs/revit-duct-connections.md). Experimental: no native compile/host test was possible here.

## Prerequisites

- Windows x64 and Autodesk Revit **2026**. Other Revit releases are not targeted.
- .NET **8 SDK**, not just the runtime (`dotnet --list-sdks` should include an 8.x SDK; a newer compatible SDK may also target .NET 8).
- A project containing levels, pipe/duct types, system types, and correctly configured routing preferences with suitable elbow families and sizes.
- A writable copy of a project, outside a current sketch/group/edit mode.

There are no NuGet package dependencies. Autodesk assemblies are referenced from your local Revit installation and are **not** copied into this repository or the deployment folder. The .NET SDK may still need network access to restore framework reference packs.

## Build and install

From the repository root in PowerShell, with Revit closed:

```powershell
.\scripts\Install-Revit.ps1
```

This first runs the geometry console tests, then builds the add-in, copies the build output, and generates a manifest with an absolute assembly path. An unsuccessful test/build stops installation. No JavaScript installation is involved.

Installed files:

```text
%LOCALAPPDATA%\SmoothRoute\2026\SmoothRoute.Addin.dll
%APPDATA%\Autodesk\Revit\Addins\2026\SmoothRoute.addin
```

The `.addin` is generated by the installer, not supplied with a machine-specific path checked into Git. Its application entry point is `SmoothRoute.App`; command entry points are `SmoothRoute.RouteCommand`, `SmoothRoute.ExtendPipeCommand` and `SmoothRoute.ViewportRouteCommand` and `SmoothRoute.ViewportCreateCommand`, plus `SmoothRoute.RouteAnnotationCommand` for 3D labels, `SmoothRoute.TableCommand` for saved tables, `SmoothRoute.AutoDimensionCommand` for Auto Dimension, and `SmoothRoute.BomTrimCommand` for Split With Gap (the command ID stays unchanged).

For separate build/deployment or a custom Revit folder:

```powershell
.\scripts\Build-Revit.ps1 -RevitInstallDir 'D:\Autodesk\Revit 2026'
.\scripts\Install-Revit.ps1 -SkipBuild
```

Build output is `revit\SmoothRoute.Addin\bin\Release\net8.0-windows\`. Build with the actual Revit 2026 API; do not point it at an older API folder. A successful build is not proof of correct Revit behavior.

## Unified 3D Routing — actual Revit viewport preview

Use **Add-Ins → SmoothRoute → 3D Routing ▾ → New Route** from an **orthographic 3D view** to start a new standalone pipe or duct: choose type/system/level/size/start offset, then click the start point on the horizontal plane at the selected level + offset. No existing pipe or native work plane is needed, and no automatic connection is made. The first click chooses the start; the next clicks add segments. Before the start click, only a grid/cursor cross is shown and Create/plane changes are disabled. Undo can remove a standalone start so you can repick it. Use the main **3D Routing** button (no start dialog) for one-pick detection: a free end connects, an interior pick branches (pipes use the Tee/Tap preference — 45° wye/lateral or 90° tee by the drawn first segment; the junction splits only at Create and a tap leaves the main unsplit), and equipment starts at its connector. Explicit **3D Routing ▾ → Open End** and **Branch 45/90°** remain available as overrides. **Esc at the Smart start pick** offers a standalone route instead, and asks on every Esc by default (Yes starts, No cancels, Cancel keeps asking next time). A follow-up prompt can retire the question for the session, and picking **New route** from the arrow retires it too; nothing is saved to disk. A new route is therefore reachable from the main button alone. [Tee setup, guardrails and host tests](../docs/revit-tee-branch.md). Or pick equipment with **Smart start** to begin at its exact free equipment/accessory port with no properties dialog: the connector supplies category/system/size, the last-used (or first matching) native type and nearest level are derived automatically, and the window appears only if the project cannot supply them. It does **not** open the 2D pad. **Tab / Shift+Tab** cycles only the main XY/XZ/YZ planes through the last accepted point. **Tab then Space** (within 1.2 seconds) cycles the four 45° presets: two diagonal vertical planes and two sloped planes. Shift+Tab then Space cycles those backwards. Space after Tab selects a plane and does not start navigation; Space by itself remains hold-to-navigate. The dropdown selects them directly; snap and Ortho operate along the chosen plane's local U/V axes. Compass locks remain internal-axis directions and switch to compatible principal planes.

**Hold Space** in the focused model input area, then pan/orbit/zoom with native Revit gestures. Release Space **and all mouse buttons** to resume route placement automatically with the updated camera. This removes the Lock mode / Free movement buttons. Points, plane, snap, Ortho and compass locks are preserved. If focus leaves Revit or another window/dialog becomes foreground, the gesture disarms and a small **Resume routing / Cancel draft** recovery palette is used instead of stealing focus.

Use **Pipe size** or **Duct size** in the 3D panel to [change the size from the next leg on](../docs/revit-viewport.md#change-size-while-routing) without restarting. **Apply size** or **Enter in a field** updates the preview, not the model. A pipe tee, tap or free end may start at another size; a duct end needs a straight start for that. Both need compatible reducer/transition content.

**Create / Enter in the model area commits the clicked route immediately**, without a review state, second confirmation or success popup in 3D Routing. Only accepted cyan points are included, not the gold cursor segment. The transaction still validates source/geometry, rolls back on failure and can be undone once on success. Original Create Route / Extend Pipe commands retain their confirmation/result dialogs.

Rendering uses DirectContext3D temporary wireframes and a nearly transparent modeless WPF input/HUD overlay. No model element or SketchPlane is created for preview. Mouse/key callbacks only enqueue data; ExternalEvent handles Revit API access. Hold-Space navigation uses physical input polling and a short-lived **current-UI-thread-only Space keyboard filter** to suppress native Space autorepeat while the overlay is hidden; it is not a global/mouse hook or synthetic input. See [the full viewport guide](../docs/revit-viewport.md) for input scope, cleanup, limitations and required Windows/Revit tests.

Scope includes standalone pipe/duct viewport routes, **open-end native pipe/duct extension** and experimental **mid-run tees — and 45° pipe wyes when the pipe type has that junction content — in 3D Routing** (round/rectangular existing ducts only; a pipe branch may differ in size from its main). Duct preview wireframes are nominal circular guides, not exact rectangular/oval profile envelopes. Perspective views, general hover/object snaps, collision/fitting-clearance checking and real fitting preview are not implemented. The working pad/XYZ/horizontal commands remain as fallbacks. The earlier viewport version was user-built and tried in Revit; the user reported all prior routing choices working, but the **new duct finish-snap/takeoff support has not yet been host-verified here**.

The installer now backs up known prior installation files and manifest under `%LOCALAPPDATA%\SmoothRoute\Backups\2026\<timestamp>\` before replacing a successfully built update. See the viewport guide for rollback instructions.

## Tab plane routing pad (default input mode)

The native **Create Route** and **Extend Pipe** commands now offer **Tab plane routing pad (XY / XZ / YZ)** as their default route input. This is a **separate focused WPF window**, not Plant 3D-style drawing directly inside Revit's model viewport. Revit already uses model-view Tab for selection cycling; this add-in does not install a key hook, override that behavior, or change the active Revit work plane.

1. Run either command and choose the Tab pad in the settings dialog. For an extension, first select an open pipe end as usual. Standalone routing asks for one work-plane anchor at the selected start elevation; extensions use the source connector directly.
2. The pad initially shows **XY**, relative to the anchor in millimetres. Right is +X and up is +Y. Click to accept the next point. The gold line is the unaccepted live candidate; Enter does not implicitly accept it.
3. With the pad focused, press **Tab** to cycle **XY → XZ → YZ → XY**, or **Shift+Tab** to reverse. Each new plane is anchored at the **last accepted point**. On XZ, right is +X and up is +Z; on YZ, right is +Y and up is +Z. The accepted polyline is projected into the current plane; the adjacent XYZ list retains the full 3D coordinates.
4. Choose a snap interval (50–1,000 mm). Snapping is relative to the last point, not the world origin. Ortho is on by default and retains only the dominant local axis; switch it off for diagonal segments. Mouse wheel zooms around the last point at the pad centre.
5. **Backspace** or Undo point removes the last accepted point, but never the zero anchor. **Enter / Finish route** accepts the clicked route. **Esc / Cancel / window close** abandons it without any model edits.
6. The command then performs its usual geometry checks and model-creation confirmation. All real pipe/duct creation, source connection and fitting edits still happen in the same single Revit transaction.

The Tab shortcut is scoped to the focused pad. In buttons, lists and checkboxes, normal Tab traversal is preserved; click the pad or use Cycle plane to return focus. The pad's offset extent is ±100,000 mm and point limit is 200. Standard project coordinate limits, actual Revit short-curve tolerance and fitting restrictions are still checked after leaving the pad. Source type/system/size inheritance is unchanged.

### Compass direction shortcuts (native pad only)

With the drawing pad focused, press **Tab, then a letter within 1.2 seconds**. Holding Tab while pressing the letter also works if Tab is pressed first. This is a local key sequence, not a Windows/Revit global shortcut.

| Sequence | Direction lock | Drawing plane |
| --- | --- | --- |
| Tab → N | North = internal **+Y** | YZ |
| Tab → S | South = internal **−Y** | YZ |
| Tab → E | East = internal **+X** | XZ |
| Tab → W | West = internal **−X** | XZ |
| Tab → U | Up = **+Z** | Current vertical plane, otherwise XZ |
| Tab → D | Down = **−Z** | Current vertical plane, otherwise XZ |
| Tab → F | Free direction | Current plane after the Tab cycle |

**North/east here mean internal model axes, not Revit Project North, True North or screen direction.** No project/survey rotation is applied. The pad header and direction dropdown explicitly label this convention.

A lock persists across clicked points until changed. Repeat **Tab then the same letter** to toggle it off. A plain Tab/Shift+Tab cycles the plane and releases a direction lock immediately; a following letter can select/toggle a lock. Each shortcut keeps the last accepted point as the anchor and never adds a point by itself. The header/dropdown shows the active lock and a blue arrow shows the allowed direction in the pad. Snap still applies, but a compass lock overrides the Ortho checkbox. Move the cursor toward the blue arrow: opposite-side motion clamps to the anchor, and clicking there is rejected as a zero-length segment rather than routing backward.

The direction dropdown provides the same selection without timed shortcuts, including **Free direction**. Choosing a direction switches to a plane containing its axis. Unknown/late letters, leaving the pad's keyboard focus, clicks, or unrelated non-modifier keys cancel the prefix. Autorepeat does not repeatedly toggle the lock. Typing in fields or using Tab in buttons/lists keeps normal keyboard navigation; Revit's model-view shortcuts are untouched. Source-reversal, segment length, fitting and transactional rollback checks are unchanged.

Example: on a source whose open end permits northward extension, use Tab → N and click a positive-Y run. Use Tab → U and click upward for a riser. Finish with Enter, review the confirmation, then inspect the actual model. Directions that reverse into the selected source are still rejected.

This compass addition is native-pad-only; the browser retains its existing Tab plane cycling, XYZ editor and step builder.

**Native status:** source added and statically checked only. It has not been compiled or run in Revit in this Linux environment. A focused pad is a useful plane-switching input mode, **not a claim of full Plant 3D/Revit-viewport interaction parity**.

## Horizontal route

1. Open a **copy** of a project with the desired MEP content loaded.
2. Open a floor plan. Ensure there is an active work plane; the command does not change or create one.
3. Choose **Add-Ins → SmoothRoute → Create Route**.
4. Select Pipe or Duct, segment type, matching system type, and reference level.
5. Set the start elevation in millimetres above the level. Negative offsets are permitted.
6. Enter the pipe/round duct diameter or rectangular/oval duct width and height. Unsupported sizes may fail validation in Revit.
7. Choose **Pick horizontal route points** (the default is now the Tab pad), then click **Continue**.
8. Pick successive corners. Every pick's X/Y is used, but its Z is replaced by the chosen level elevation plus the start offset. There is no live rubber-band route preview.
9. Press **Esc after at least two points** to finish collecting points. Esc before two points cancels without changes. There is a limit of 200 points.
10. Review the segment count and confirm. Cancel here to abandon the route without changes.
11. Inspect the route and fittings in a 3D view. Use **Undo once** to remove the complete route.

The **Create Route** command creates open-ended, standalone routes. Snapping near an existing connector is not the same as connecting to it. Use **Extend Pipe** below for an actual connection to an existing open pipe end.

## 3D route with a vertical rise

Choose **3D XYZ offsets from one picked anchor**. For example:

```text
0, 0, 0
3000, 0, 0
3000, 3000, 0
3000, 3000, 1500
```

- Units are millimetres. Use commas to separate coordinates and a period for decimals, regardless of Windows locale.
- First row must be `0, 0, 0`.
- Pick one anchor on the active work plane. Its X/Y is used; its initial Z is the reference level's **project elevation** plus the start offset.
- XYZ offsets follow **Revit internal model axes**, not the current view, Project North/True North display orientation, or shared/survey coordinates.
- Each row is relative to that same anchor, **not** to the preceding row.
- The example travels 3 m along internal X, then 3 m along internal Y, then rises 1.5 m.
- The reference level remains the selected level even when the route rises above it.

Diagonal segments are accepted, but elbow angles must be supported by your loaded fittings/routing preferences. Start testing with long, right-angle runs.

## Extend an existing pipe

To update an existing installation, close Revit and rerun `scripts\Install-Revit.ps1` from the repository root (do not use `-SkipBuild` with an old DLL).

1. In a disposable project copy, choose **Add-Ins → SmoothRoute → Extend Pipe**.
2. In a plan, section or orthographic 3D view, select a **straight native pipe close to the intended open end**. Selection uses distance in the view plane, so the Z coordinate of a plan-view pick cannot accidentally select the lower end. A midpoint/overlapping-end pick is rejected as ambiguous; view vertical pipes in section or orthographic 3D. Perspective selection is not supported.
3. The nearest end must be open. Selecting an occupied end fails, even if the opposite end is open. Linked pipes, flex/curved pipes, grouped pipes and pinned pipes are not supported. Worksharing/edit-permission failures cause rollback.
4. In the settings dialog, source pipe type, system type, diameter, reference level and start elevation are shown but locked. The exact selected connector XYZ is the start, including its true Z on a sloped pipe. There is no automatic reducer or change of system.
5. Choose route input:
   - **Tab plane routing pad (default):** click points in the focused native pad; Tab switches XY/XZ/YZ through the last point. Enter finishes; Esc cancels. This does not intercept Tab in Revit's model viewport.
   - **Horizontal picking:** the selected connector is point 1. Pick at least one further point, all at the connector's elevation. Esc after one added point completes input; Esc before that cancels.
   - **3D offsets:** first row is still `0, 0, 0`. All offsets are relative to the selected connector, along internal model axes. No additional anchor pick occurs. A vertical pipe can be extended with offsets such as `0, 0, 0` then `0, 0, 3000` (sign depends on the selected end).
6. Confirm the source pipe ID and create the route. The source type needs a compatible **union routing rule/family for straight extension**, or an **elbow rule/family for a turn**. No direct connector-only fallback is attempted if a union is unavailable.
7. Revit may trim the selected source end to fit the union/elbow. The opposite source end's position and physical neighbor identities are checked and must remain unchanged. The fitting is checked for a physical connection to both the source pipe and the new segment, including after subsequent route elbows are placed.
8. Check the result in 3D and with Revit's system tools. **Undo once** removes the route/fittings and restores any source-pipe trimming.

A source with no valid piping system type/reference level is rejected. Exact reversal back into the source is rejected before model changes. Unsupported angles, fittings, clearance or source edit restrictions abort the entire transaction.

**An unclassified equipment port accepts the run you draw to it.** Family connectors are usually left at `UndefinedSystemType` and adopt the classification of the run connected to them, so SmoothRoute no longer refuses that case; only a concretely different classification (a Supply port asked to take a Return run) is refused, and the result is re-checked after the connection.

**A same-size straight first segment lengthens the run itself — pipe, duct or conduit.** When a route starts at a picked open end and its first segment continues at the same size along the run's axis, SmoothRoute does not create a segment plus a union/coupling: it moves that element's open end to the route's first point (same element, same type/system/size/elevation/slope, endpoint order preserved so flow direction cannot flip) and continues the route from there with ordinary elbows. Nothing is fitted at the source at all. Only a first segment that turns creates an elbow, which is why a pipe type with no union content still works. Rectangular ducts additionally verify that their width axis did not roll.

After the extension it verifies the element's type/system/diameter, the untouched far end, that end's physical neighbours (set-compared with the pick-time snapshot), the axis, the requested length, and that the new end stayed free; any mismatch rolls the whole route back, and one Undo restores both the length and the route.

**The original Extend Pipe command is open-end only.** For experimental interior tee/wye insertion/splitting use [3D Routing ▾ → Branch 45/90°](../docs/revit-tee-branch.md). Equipment/family connector starts and finishes are supported for free physical pipe/duct/conduit ports (never electrical circuit ports); see [family connectors](../docs/revit-family-connectors.md). **Suggestion routing:** **3D Routing ▾ → Suggest route** picks two straight runs (open ends or interior branches) and proposes complete routes scored by elbow count, 45°/90° elbows and length; the best one opens in the normal draft and **Previous/Next suggestion** cycles both ways; the panel's fitting-count list re-plans for an exact number of elbows and its Bends list narrows the route to 45° only, 90° only or both, and you choose **end or middle** for each side. Candidates are clash-checked against nearby pipe/duct/conduit centrelines including insulation, and against fitting/equipment bounding boxes (cable tray, structure and walls are not covered yet). Only 45°/90° bends are proposed (a 135° V is never offered) and pairs that must turn around get a labelled 300 mm detour. Nothing is created before Create. Equipment connectors and rotated/sloped runs are not suggestion endpoints yet. [Design and limits](../docs/revit-suggest-routing.md).

**Branch pre-flight:** the branch HUD reports whether the main pipe type probably has 45° wye/lateral content (junction family names plus what a Create in the session already proved) before the main is split. See [testing](../docs/testing.md) for what runs headlessly in CI and what still needs Revit.

**Not implemented:** cross branches, reducing duct/conduit branches, reducing finish tees, replacing an occupied end's fitting, existing oval/flex/fabrication/linked duct connections, combined turn-and-reducer joints other than at a pipe start, or clash avoidance. Merely ending the route near another existing element does not connect it.

## Transaction and failure behavior

Geometry is validated before opening a model-changing transaction. Consecutive collinear forward points are merged. Duplicate/too-short segments and exact reversals are rejected. No self-intersection, collision, slope-rule, or fitting-clearance solver is implemented.

All segments, elbows, optional source union/elbow and source-pipe changes are made in one transaction. Exceptions dispose/roll back the active transaction. Commit-time Revit errors are captured by a failures preprocessor and cause a rollback; Revit warnings are not silently deleted. Revit may display warnings that require your decision. A rejected route should leave no partial new elements.

Minimum segment length is the greater of 3 mm and slightly above Revit's short-curve tolerance. Real fittings often need much more clearance, so passing this geometric check does not mean a route is buildable.

## If the camera will not turn or nothing appears to draw

While a 3D draft is active the transparent overlay covers the whole 3D view, **including the
ViewCube**, so clicking a cube face does nothing — it hits the overlay. Use **hold Space +
middle-drag** to orbit, or **Esc** to cancel the draft first. A horizontal (XY) route seen from a flat
Front face is edge-on and projects to a line, which looks empty. Full decision table, including how to
check which commit is installed: [docs/revit-viewport-troubleshooting.md](../docs/revit-viewport-troubleshooting.md).

## First-run smoke test

**These checks must be run inside Revit; they have not been executed in the Linux authoring environment.** Use a disposable MEP project with known working types/fittings.

1. Run `Build-Revit.ps1`. Confirm the geometry tests and Revit API compilation pass.
2. Install, launch Revit 2026, confirm the ribbon button appears, and open your test project.
3. Create a single pipe segment (e.g. 3 m). Check type, system, level, start elevation, and diameter in Properties.
4. Undo. Create a 3 m × 3 m right-angle pipe route. Check the elbow connects both ends; no separate disconnected curves should remain at the corner.
5. Undo once and verify the complete route disappears.
6. Run the 3D offset example above; inspect the vertical riser and both elbow connections in 3D.
7. Repeat the horizontal and 3D tests with a round duct and a rectangular duct. Inspect diameter or width/height and connector orientation. Test oval only if the project has suitable content.
8. Cancel the settings dialog, cancel the final confirmation, and press Esc after only one pick: each must leave the model unchanged.
9. Finish picks with Esc after two valid points: the confirmation should still appear.
10. Try duplicate points, a very short segment, invalid XYZ input and an exact reversal. Confirm useful validation and no new model elements.
11. In the disposable project only, use a type with no compatible elbow routing rule or an unsupported angle/size. Confirm the command reports the failure and leaves **no partial route**.
12. Test a level whose Elevation Base is Shared and verify route placement still uses that level's actual model position.
13. Save/reopen the disposable project. Confirm created objects remain native pipes/ducts/fittings without the add-in needing to be active.

### Existing-pipe connection smoke tests

These are **additional, unexecuted Revit-host tests**; syntax validation is not a substitute.

1. Rebuild/reinstall, launch Revit and confirm both ribbon commands exist. In a disposable project with union and elbow routing rules, create a straight pipe with an open end.
2. Use Extend Pipe near that open end and route straight outward for 3 m. Verify one union, matching type/system/diameter, and an actual connected system path (not just coincident geometry).
3. Undo once: verify the extension and union disappear and source length, endpoints and existing connections return to their original state.
4. Extend with a 90-degree turn. Verify the source elbow connects both pipes. Test a multi-bend 3D route with a vertical rise and inspect every physical connection.
5. Test the opposite open end (negative model-axis direction), a sloped source with a horizontal extension, and a vertical source using XYZ offsets from an orthographic 3D/section view. Confirm actual connector elevation is inherited, not the dialog's rounded display or view plane.
6. Use a source whose **opposite** end is already connected. Verify that opposite endpoint and its existing fitting/equipment connection remain unchanged after successful extension and after Undo.
7. Pick an occupied end while the other end is open: it must reject, never switch ends. Also test a fully connected pipe, midpoint, vertical pipe in plan, pinned/grouped pipe, linked pipe and an uneditable workshared pipe. All must reject or fail without changes.
8. Cancel source selection, settings and final confirmation separately. In horizontal mode press Esc before adding a second total point: all leave source and model untouched. Esc after one added point should show confirmation.
9. Try routing straight back into the source. Verify rejection before a transaction. Try unsupported angles or insufficient fitting clearance and verify rollback of **both** the new route and any source-pipe trimming.
10. In the disposable project, remove the compatible union or elbow routing rule and try that kind of extension. The command must now refuse **before** touching the model, naming the empty rule group and the fix; verify a useful message and no partial elements or modified source pipe.
11. Use a type where the source fitting succeeds but a later route elbow cannot be created (e.g. a very short intermediate run). Confirm the original pipe, its opposite-end connections, and all new elements are restored/removed together.
12. Regression-test Create Route for standalone pipe and duct creation; it must not request an existing source or create an unintended connection.

### Native Tab pad smoke tests (not yet executed)

1. Rebuild and reinstall on Windows against Revit 2026. Open a disposable project, run Extend Pipe and select an open end. Confirm the default input is the Tab pad.
2. In XY, click an outward 2 m run. Press Tab and in XZ click a 2 m vertical rise. Press Tab and in YZ click a 2 m Y run. Verify the relative XYZ list, locked coordinates, and last-point anchoring. Finish and confirm creation; inspect actual elements and fittings in Revit.
3. Repeat with Create Route and a picked anchor at a nonzero level/offset. The geometry should use the correct anchor and internal model axes.
4. Test Tab wrap, Shift+Tab reversal, Ortho on/off, snap changes (including negative half-interval rounding), zoom, and Backspace. Test focus in the snap list/checkbox/buttons: ordinary Tab navigation must remain intact.
5. Cancel by Esc, Cancel and window close separately, before and after accepting points. Verify no model elements, source-pipe changes or Revit work-plane changes. A source selection followed by pad cancellation must also leave everything unchanged.
6. Reject duplicate/zero-length points, source reversal and the 201st point. Finish must remain unavailable without two points. An unclicked cursor segment must not be included when finishing.
7. Cause a later fitting failure and verify the entire route and any source changes still roll back. Verify Undo restores a successful extension as before.
8. Test Tab → N/S/E/W/U/D, both as a sequence and with Tab held. Check the direction label, selected plane, blue arrow, snap, signed internal-axis deltas and constant other coordinates. Test an off-origin source and a rotated Project/True North view: mapping must stay on internal XYZ, not pretend to follow geographic north.
9. Repeat the same shortcut to release; use Tab → F, plain Tab and the dropdown's Free direction. Confirm the lock persists across multiple clicked points until released. Ortho must be overridden only while a compass lock is active.
10. Check a late letter (over 1.2 seconds), an unknown letter, modifier shortcuts, point clicks and focus loss cancel the prefix. Held keys must not repeatedly cycle/toggle. Test direction choice from the dropdown without a keyboard.
11. Move/click opposite the locked direction: it must not create a backward segment. Try a direction pointing back into the source: existing reversal validation must reject it without edits.
12. Outside the focused pad, confirm Revit's built-in Tab selection cycling remains unchanged. This add-in must not register global key handling.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| `dotnet` not found / no SDK | Install the x64 .NET 8 SDK and reopen PowerShell. |
| Scripts are blocked | Review scripts and follow your organization's execution policy; see the root README for a process-only option. |
| API assembly missing | Check Revit 2026 is installed and pass the actual `-RevitInstallDir`. |
| Compilation fails | Keep the complete build error. This source has not yet been compiled against Autodesk's API in the authoring environment. Do not install a stale DLL to bypass a failed build. |
| Button not visible | Check the per-user 2026 manifest, its Assembly path, Revit's add-in permissions/manager, and startup errors. Restart Revit after installing. |
| Point picking fails | Open a floor plan with a valid active work plane. Some views do not support picking. |
| Empty type/system list | Use an appropriate project template or load/create the required MEP types and systems. |
| Existing-pipe connection failure | Check that the chosen end is open, union/elbow routing preferences are configured, size/angle and clearance are supported, and the source pipe is editable. |
| Elbow failure | Check routing preferences, elbow families, supported angles/sizes, duct orientation, and clearance. Try longer 90-degree runs. |
| Route seems rotated/misplaced | Offsets use internal model axes, not screen axes/shared coordinates; picked Z is deliberately replaced. |
| Route not visible | Check view range, discipline, category visibility, workset visibility, selected level, and start elevation in a 3D view. |

## Update / uninstall

Close all Revit sessions before rebuilding/reinstalling. Run `Install-Revit.ps1` again to update.

To remove the per-user installation:

```powershell
.\scripts\Uninstall-Revit.ps1
```

This removes the known SmoothRoute files only, not project elements. Created pipes/ducts/fittings are native Revit elements and remain in saved projects.

## Future browser integration

The current add-in deliberately uses a native WPF dialog. The standalone React/Three.js browser simulator is now available with `npm ci` and `npm run dev`; see the root README. It demonstrates open-end pipe extension using sample geometry, but is **not hosted in Revit and does not validate Revit fittings or connections**. A future integrated web interface would need a WebView2 host plus validated messages and `ExternalEvent` handling; JavaScript must not call the Revit API directly. Browser JSON export currently has no native importer.
