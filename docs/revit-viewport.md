# Revit 2026 in-view 3D routing

**Family finish + in-plane 45° (branch preview):** use **Snap finish · FAMILY CONNECTOR** to choose an exact free native family port, align the final leg with its outward axis and Create a direct matching-size physical connection. **Tab → Q** toggles a 45° diagonal lock without changing the plane active before Tab; **Tab → Space** retains plane-preset cycling. [Details and native tests](revit-family-connectors.md). Not merged into main or native-host verified here.

**Rejected Create feedback:** failed Enter/Create now shows an explicit error dialog with expandable diagnostics and retains a persistent error banner, rather than allowing cursor text to hide the failure. Successful creation still closes immediately with no extra confirmation. See [tee/tap troubleshooting and host checks](revit-pipe-taps.md#if-enter--create-appears-stuck-on-a-cyan-draft).

**Dimension text color:** use the swatched **Dimension text color (live + saved)** dropdown while routing, or **3D Labels → Dimension text color** outside routing. Ten choices including Default; session-wide text only, with solid line colors and no-leader layout unchanged. [Color scope and native checks](revit-3d-annotations.md#dimension-font--text-color).

**Live and saved measurements:** use the **Show 3D labels (live + saved)** checkbox or **Labels ON/OFF** ribbon switch to hide/show labels without deleting membership or stopping routing.  the routing panel now has **Live 3D dimensions** and optional **Keep labels after Create**. **3D Labels** on the ribbon manages existing elements. See [3D label usage, limitations and required host tests](revit-3d-annotations.md). These are camera-facing custom graphics, not native dimensions.

**New: nearby dashed connection guides.** Hover near a same-category pipe, duct or conduit for a target ring, broken-line final-leg preview, actual 3D cursor gap and target ID. Green passes the initial snap checks; amber explains a block. **Next target** cycles nearby candidates; **Use highlighted snap** locks the selected finish before Create. Ordinary clicks still do not connect. [Reach, safety limits and mandatory host tests](revit-nearby-snapping.md). Experimental: native build/display/input/fitting tests remain required.

**New: pipe taps from Routing Preferences.** Interior pipe branches and finish snaps now follow the **main Pipe Type’s Preferred Junction Type**: **Tee** splits the main; **Tap** creates a real takeoff without splitting. Source taps let you choose an equal/smaller diameter; finish taps use the current route diameter (no larger than the main). No fallback tee/reducer. [Setup, limits and mandatory Revit tests](revit-pipe-taps.md). Native pipe tap behavior remains unverified here.

**New: conduits + easier updates.** New routes, open-end extension and finish snaps now include conduits; same-size conduit tees are experimental and must fail safely if Revit/content cannot create them. [Conduit scope and tests](revit-conduits.md). After installing this version once, close Revit and launch **Update SmoothRoute** from Windows Start (or `%LOCALAPPDATA%\SmoothRoute\Updater\Update-SmoothRoute.cmd`) for later download/build/install updates. [Updater instructions](updating.md).

**New: finish snapping without restarting.** In an active 3D draft, use **Snap finish to existing · end / tee**, or **Snap finish · duct takeoff (no split)** for a true duct tap. Pick the destination, inspect the highlighted main/exact finish and Create. Backspace removes only the finish. [Workflow, scope and mandatory host tests](revit-destination-snapping.md). This is explicit target-pick snapping, not automatic hover-to-connect.

## Latest workflow

**Add-Ins → SmoothRoute → 3D Routing** starts routing over an **orthographic Revit 3D view** with **no dialog**: the next pick is Smart start (free end, interior run for a 45° wye/lateral or 90° tee branch, or equipment connector). **Esc at that pick offers a standalone New route**, and it **asks every time** by default: Yes opens the properties window, No cancels, and Cancel/dismissing keeps the question for next time. A follow-up prompt lets you retire the question for the session (always start, or always cancel); picking **New route** explicitly from the 3D Routing arrow retires it as well. Nothing is written to disk, so restarting Revit restores the question. Picking an ineligible element (a wall, a fitting, a grid line) reports what Smart start accepts and cancels without changing the model. The button's arrow offers **New Route** (standalone), **Open End** and **Branch 45/90°** as explicit overrides which never consult the remembered Esc answer. The tee/branch splits only on Create and preserves both outer connections or rolls back; [see its dedicated guide and tests](revit-tee-branch.md). None of these opens the original 2D pad.

- DirectContext3D draws a cyan accepted draft, gold cursor segment, red invalid segment and blue/violet plane grid in the actual model viewport.
- Left-click the model input area to accept a route point. **Tab / Shift+Tab** cycles only **XY → XZ → YZ** through the **last accepted point**. **Tab then Q**, within 1.2 seconds, restores that pre-Tab plane and toggles a four-diagonal 45° lock within it. **Tab then Space**, within 1.2 seconds, cycles the four 45° diagonal/sloped presets. Shift+Tab then Space reverses that group. The dropdown selects any preset directly.
- **The guide grid follows the camera; the route follows the plane.** Before the first click the grid and an upright white anchor cross are drawn on whichever primary plane is face-on to the camera. During a draft the working-plane grid can legitimately look like a single line: on a flat **Top**, **Front** or **Right** face the plane that is correct for that face is edge-on by definition. The route preview, grid, anchor cross and nearby guides are now drawn in the transparent pass, so walls, slabs and ducts no longer hide them.
- **The overlay covers the ViewCube while a draft is live.** Clicking a face therefore hits the invisible overlay, not Revit: orbit with **hold Space + middle-drag** during a draft, or press **Esc** first. If a face click appears to do nothing, that is the cause — see [troubleshooting](revit-viewport-troubleshooting.md).
- **Clicking a flat ViewCube face mid-draft** snaps the working plane to the plane that face shows — **Top/Bottom → XY**, **Front/Back → XZ**, **Right/Left → YZ** — and the session message names the face. The leg drawn so far is pulled onto the new plane, so it keeps its footprint and stays visible instead of collapsing edge-on. This is a plane change, not a camera lock: coordinates stay real model coordinates, and an isometric view keeps whatever plane is already viewable. Esc closes the draft before orbiting resumes.
- **Hold Space by itself** (not immediately after Tab) with the model input area focused to temporarily release the overlay for native Revit navigation. Middle-drag pans, Shift + middle-drag orbits and wheel zooms, subject to Revit's settings. **Release Space AND all mouse buttons** to resume routing automatically. This replaces the former Lock mode / Free movement buttons.
- **Create real pipes / Enter commits the clicked route immediately.** There is no separate review state, second confirmation or success popup in any 3D Routing starting choice. The unclicked gold cursor segment is never included. The original Create Route / Extend Pipe commands retain their confirmation dialogs.
- Backspace / Undo point removes the last accepted point without removing the source anchor. Esc on the route input surface cancels the entire draft without model changes.

**Status:** the user reported the previous new-route, open-end and tee workflows working in Revit 2026. This update adds round/rectangular duct connections to the unified entry point; duct connections still need native build and host smoke tests. This Linux workspace cannot run Revit or the native .NET build. Syntax/static checks do not validate Windows/Revit runtime behavior.

See [duct scope, setup and mandatory host tests](revit-duct-connections.md) for existing round/rectangular duct sources.

## Start a new route without an existing pipe

1. Open an orthographic 3D view at an isometric or Top angle, then use **3D Routing ▾ → New Route**. If another viewport draft is active, the 3D Routing command resumes it; cancel it before starting a different route.
2. Select Pipe or Duct, segment/system type, reference level, dimensions and start elevation offset. This mode hides the old pad/XYZ/horizontal input selector. The route will be standalone, not connected merely because a point is near an existing object.
3. Continue to the viewport. In isometric, Top, or Bottom views a horizontal XY grid is seeded at the screen-centre ray's intersection with the selected **level ProjectElevation + offset**, using internal coordinates; if the active 3D view is snapped to a vertical ViewCube face (**Front / Back** or **Right / Left**), the starting grid automatically aligns to the face-on vertical plane (**XZ** or **YZ**) at the view midpoint. This is only a visual guide, not an accepted point or native work plane.
4. Click to choose the actual **start point**. The first pick is projected onto the chosen elevation, not snapped to existing geometry or rounded relative to the screen-centre seed. Until then, there is no draft segment, Create is disabled, and plane changes are disabled. You can still hold Space to navigate.
5. Subsequent clicks use the same relative snap, Ortho, Tab/Tab+Space planes, preview and direct creation as an extension. There is no invented source-direction restriction; an initial run in any direction is allowed. Zero/short segments, reversing turns, point counts, coordinate/extent limits and fitting checks still apply. The 100 m extent is measured from the actual clicked start.
6. Undo removes points; with only a standalone start left, Undo clears that start and returns to XY start placement at the same elevation. An existing extension's connector anchor remains protected.
7. **Create real pipes / Create real ducts** commits the accepted route immediately in one transaction. Pipe diameter or duct type/profile dimensions are applied by the shared builder. Duct viewport guides remain circular and schematic. No actual pipe/duct/fitting is created until Create/Enter.

## Change size while routing

At the top of the **3D Routing** panel, **Pipe size** or **Duct size** shows the applied size. Edit **Diameter** for pipes and round ducts, or **Width** and **Height** for rectangular and oval ducts. Enter millimetres (1–10000, decimal point) and click **Apply size** or press **Enter in a size field**. For example, changing a rectangular duct from 400 × 200 to 600 × 250 updates both dimensions together.

- This sets the size for **the next leg onward** of the uncommitted draft, before or after placing points; earlier accepted legs keep the size they were drawn with, and Create inserts a reducer where the size changes. It keeps the path, plane, snap, type, system, level and profile and makes no model change until Create. The preview, fitting warnings, nearby guides and live label offsets use each leg's size.
- **Esc in the editor** discards unaccepted text. If an edit is pending or invalid, Create and finish snaps return you to the editor instead of using the previous size. **Enter in the model area** still commits; **Esc there** cancels the draft.
- **Open pipe end:** the first leg may have another size whichever way it leaves. Straight on, Create makes a new segment and a reducer instead of lengthening the picked run. Turning, Revit fits a reducing elbow, or an elbow plus reducer, from the type's routing preferences; if it cannot, Create joins a same-size elbow and places a separate reducer on the first leg. The existing pipe can be trimmed but keeps its size and opposite connection.
- **Pipe tee/wye:** the branch may have another size than the main, set before or after the first leg. The main is never resized. See [branch of another size](revit-tee-branch.md#branch-of-another-size) for the two ways Create builds it and the leg length each needs.
- **Open duct end or family connector:** a different size requires a **straight first segment** and a compatible reducer or same-profile duct transition. The fitting can trim a duct end but must preserve the original size and opposite connection.
- **Size change at a bend:** SmoothRoute inserts a short straight lead before the corner, producing a reducer on the straight followed by the normal elbow. The lead is at least twice the larger cross-section dimension, plus the minimum segment length; if the incoming run is too short, the draft is rejected with the required lead length. Round sizes get a longer lead when the incoming leg has room, because a standard reducer and long-radius elbow do not fit in twice the size of a small pipe. This is a conservative geometry estimate, not a promise that the project has a suitable fitting: Revit still checks the reducer and elbow families, exact sizes and actual clearance at Create.
- **Pipe Tap:** every leg may be no larger than the main. The size is editable before and after the first leg, exactly like a new route — earlier legs keep their sizes and Create inserts a reducer where the size changes; the takeoff itself is always built at the first leg's size. **Duct tee, reroute and suggested routes** show their fixed size and the reason. Conduits are unchanged. If a manual finish is locked, use **Backspace** in the model area to remove just the finish, change size, then snap again.
- No model change is made until **Create**. Actual sizes and fittings still depend on the project’s size table, routing preferences and available straight length. If Create fails, correct the size in the retained draft and retry.

## Orbit while holding Space

With the model input area focused: **Space + middle-drag pans**, **Space + Shift + middle-drag orbits**, and **Space + wheel zooms** using native Revit navigation. Keep Space down, then add Shift for orbit. Shift is passed through unchanged; the add-in does not synthesize a Shift key, turn plain middle-drag into orbit, or intercept mouse messages. This applies to both new routes and extensions, before and after choosing a standalone start. Release Space and all mouse buttons to return to route input.

## Install/update

1. Save your work and close **all** Revit sessions.
2. Download/extract the updated source, including every new `.cs` file. A fresh source folder is simplest; replacing files in an existing extracted source folder also works. Do not extract source into the installed DLL folder.
3. From the extracted repository root in PowerShell, run:

   ```powershell
   .\scripts\Install-Revit.ps1 -RevitInstallDir 'D:\Games\revit\Revit 2026'
   ```

   Use your actual Revit directory. If script permission is needed, review/trust the scripts and follow your IT policy; the root README describes a process-only policy option.
4. The installer runs the .NET core tests and builds before copying anything. Do not bypass a failed build with `-SkipBuild`. Before replacing a working install, the known DLL/support files and manifest are backed up to:

   ```text
   %LOCALAPPDATA%\SmoothRoute\Backups\2026\<timestamp>\
   ```

5. Restart Revit 2026, load the unsigned test build only if you trust its source, and test in a **disposable project copy**.

To roll back, close Revit and copy the backed-up `SmoothRoute.Addin.*` files into `%LOCALAPPDATA%\SmoothRoute\2026\` and its `SmoothRoute.addin` into `%APPDATA%\Autodesk\Revit\Addins\2026\`. The uninstaller leaves backups alone. Revit loads the installed DLL, not either extracted source folder; the last successful installation wins.

## Keyboard shortcuts (assign your own, e.g. `3D`)

Revit assigns keyboard shortcuts to **any ribbon button**, add-in buttons included — no add-in code can register a text alias on its own, and nothing here needs to: the mapping lives in Revit's own shortcut file.

**View → User Interface → Keyboard Shortcuts**, expand **SmoothRoute**, pick the command, type the keys, **Assign**, then save. Multi-key shortcuts are supported, so `3D` works: press `3`, then `D`.

| Command (as listed) | Suggested | What it does |
| --- | --- | --- |
| 3D Routing | `3D` | Dialog-free smart start. Pressed again while a draft is live, it brings that draft back to the front (it never throws the draft away). |
| New Route | `3NR` | Standalone route with the properties window. |
| Open End | `3OE` | Force open-end mode. |
| Branch 45/90° | `3BR` | Force interior branch mode. |
| Suggest route | `3SR` | Two-run suggestion engine. |
| 3D Labels | `3L` | Add/remove live and saved length labels. |

Notes that matter in practice:

- After **Create** the draft ends, so the next press of the shortcut starts a brand-new route. Create does not leave a session behind.
- The smart start only runs in an **orthographic 3D view** of an editable project. From a floor plan or a perspective view the command explains itself in a dialog instead of failing silently — that dialog is your signal that the view, not the shortcut, is wrong.
- If a shortcut does nothing, check for a clash in the same dialog: Revit silently prefers the built-in command when two share the keys. `3D`, `3L`, `3NR` are usually free; single letters are not.
- Shortcuts are stored in `%APPDATA%\Autodesk\Revit\Autodesk Revit 2026\KeyboardShortcuts.txt`. Revit reads it at startup, so a change made outside the dialog needs a Revit restart; this add-in never edits that file.

## Working planes and diagonal routing

The plane presets apply to every starting choice in **3D Routing**. Browser and original pad cycling are unchanged.

| Order | Preset | Local U direction | Local V direction |
|---|---|---|---|
| 1 | XY | +X | +Y |
| 2 | XZ | +X | +Z |
| 3 | YZ | +Y | +Z |
| 4 | Diagonal vertical NE–SW, 45° | (+X +Y) / √2 | +Z |
| 5 | Diagonal vertical SE–NW, 45° | (+X −Y) / √2 | +Z |
| 6 | Sloped +X rise, 45° | (+X +Z) / √2 | +Y |
| 7 | Sloped +Y rise, 45° | +X | (+Y +Z) / √2 |

Tab stays in the three main planes; when leaving a diagonal preset it returns to XY (Shift+Tab returns to YZ). Tab+Space uses a separate remembered diagonal cycle (NE → SE → slope X → slope Y → NE), so repeated Tab+Space sequences advance diagonals even though each Tab first steps into a main plane. The first forward sequence selects NE, and the first reverse sequence selects slope Y. The dedicated **45° plane** button advances this same diagonal cycle without a timed key sequence.

Each plane passes through the last clicked point. Blue/violet axes and the grid use that plane's orthonormal U/V basis. Snapping measures millimetres **along those local axes**, not independent world XYZ rounding. For example, a 1000 mm run along the NE diagonal has X/Y deltas of approximately 707.107 mm each. Ortho on chooses one local U/V axis; turn Ortho off to combine them while remaining on the plane. These are fixed 45° presets, not arbitrary-angle/custom planes.

**Tab then N/S/E/W/U/D** still uses the timed internal-axis compass locks (repeat to unlock; Tab then F releases the lock). N=+Y and E=+X, **not Project North or True North**. A compass lock intentionally selects a principal plane containing that world axis, rather than forcing that axis into an incompatible sloped plane. Selecting a plane from the dropdown clears the compass lock. Tab switches planes and releases the old lock; no plane/direction control adds a point by itself.

When starting or resuming on a flat ViewCube face (**Top / Bottom**, **Front / Back**, **Right / Left**), any edge-on working plane automatically switches to the face-on plane (**XY**, **XZ**, or **YZ** respectively), while isometric views preserve your currently selected plane. If a plane is manually forced edge-on to the current camera, projection refuses the pick until you switch planes (**Tab**) or hold **Space** to orbit. The native Revit work plane is never modified.

## Hold Space to pan while routing

1. Move/focus the model input area, **press Space first**, and keep holding it. The routing overlay hides immediately. The unaccepted cursor segment disappears on the next available external-event update; accepted points and plane remain drawn in world coordinates.
2. Use native Revit pan/orbit/zoom in the model area. No route points are placed during navigation.
3. Release Space and finish/release the mouse drag. The input layer returns when Revit can service its ExternalEvent, using the current UIView camera/zoom corners. Releasing Space before the mouse does **not** interrupt a drag.
4. Continue clicking route points. Points, active plane, snap, Ortho and compass direction are preserved; only the transient Tab-letter prefix is cleared.

Space starts this gesture **only in the focused model input surface**. **Tab+Space takes precedence** (either hold Tab and tap Space, or press Tab then Space within 1.2 seconds): the next Space press within the 1.2-second prefix selects a 45° plane, remains in routing and ignores held-key repeats; it never installs the navigation filter or hides the overlay. To pan immediately afterward, release that Space and hold Space again. An expired prefix makes Space navigation again. Clicks, unrelated keys, letters, control focus changes and hiding the overlay consume/cancel the prefix. Space/Tab in text fields, dropdowns and buttons retain their normal control behavior. Ctrl/Alt/Windows-modified Space is not captured. Navigation requires the native view to be available; finish unrelated Revit commands first.

If another application or a different native window/dialog becomes foreground, the gesture disarms rather than reclaiming focus. Ordinary overlay deactivation also releases capture. A small **routing suspended** palette offers **Resume routing / Cancel draft**; clicking 3D Routing again can resume too. Merely returning from Alt+Tab does not resume. If a view is minimized/has no drawable rectangle, the recovery palette is used. Esc while native Revit owns input is a native shortcut; cancel the draft using the recovery palette or resume and press Esc.

The old Free movement button is removed. The recovery palette is a safety mechanism, not a replacement manual mode switch during normal hold-Space navigation.

## Direct creation and rollback

After choosing a standalone start and at least one following point (or one point beyond the existing source), choose **Create real pipes** or press **Enter in the model input surface**. That is the explicit commit action: it immediately runs validation and the shared transaction builder, without another preview/review/confirmation screen. There is no post-success dialog either. Duplicate queued Create requests are cleared before creation.

Only accepted cyan points are normalized and committed. A gold cursor segment does not become a point merely because Create is clicked. Source type/system/level are inherited, size defaults to the source, and the open connector is revalidated. Actual fitting creation still depends on routing preferences, loaded families, angles, sizes and sufficient adjacent lengths. No clash check or clearance solver is performed. The transaction can trim the source to accommodate the fitting.

Failure rolls back all new route elements and source trimming; the draft stays available with the error in the HUD. Success removes temporary graphics/input windows. **Undo once** removes the committed route and restores the source changes. Original Create Route/Extend Pipe retain their previous confirmation and result dialogs via default builder options.

Cancel, switching view/document, closing the source document and shutdown end the session without saving draft points to the RVT.

## Architecture and input scope

- A nearly transparent modeless WPF overlay captures route clicks and keyboard input, aligned to the native UIView. It draws only controls/HUD, not an alternate model viewer. Nonzero alpha is required for layered-window hit testing.
- Mouse/key events enqueue plain requests. The 50 ms UI timer polls navigation input state and requests an ExternalEvent; it never reads/changes Revit documents/views. All model/view work and commits run in valid Revit callbacks. Actual preview/return latency depends on Revit availability.
- Navigation polls physical Space/mouse state with Win32 `GetAsyncKeyState` and checks the exact foreground main-window handle. It waits for all five supported mouse buttons to release. The foreground/input condition is checked again when an automatic-return request is finally executed, to avoid a delayed focus steal.
- While Space navigation is active, a **current-UI-thread-only WH_KEYBOARD filter** suppresses **only Space** messages when Revit's main window is foreground. This prevents held-Space autorepeat from invoking native Revit commands after the overlay hides. It is **not a global hook** and does not intercept mouse events, synthesize/forward input, or record other keys. Every other key/window is passed through. The filter is disarmed/unregistered on release, focus loss, suspension, cancel, document/view change and shutdown.
- If filter installation fails, Space navigation is not started and the HUD reports the failure. If unregistration fails, the callback is disarmed so every key passes through, its handle is retained for retry, and its managed delegate is kept alive on disposal to avoid a dangling unmanaged callback. Native filter behavior still requires explicit host testing.
- `HoldNavigationState.cs` is the pure release/focus-loss state machine; `NavigationInputLease.cs` owns the scoped native filter/polling. `ViewportPlanes.cs` owns the new basis presets. `ViewportGeometry.cs` handles projection/draft/wireframe math; these pure files are linked into the console tests.
- `ViewportRouteOverlay.cs` owns UI/input/recovery without Revit API imports. `ViewportRouteSession.cs` owns ExternalEvent/lifecycle/source validation. `RoutePreviewServer.cs` owns temporary DirectContext3D lines. `RouteBuilder.cs` owns the sole creation transaction.
- One session/document/orthographic 3D view at a time. DirectContext3D activation preserves other add-ins' server IDs. Buffers are guarded and rebuilt for changed/invalid resources, then disposed/unregistered on cleanup. Render callbacks never display dialogs or mutate the model.
- No model transaction, DirectShape, model curve, temporary pipe, fitting or SketchPlane is created for preview. Only explicit Create/Enter commits elements.

## Deliberate limits

This is closer to Plant 3D routing, not full parity. Scope is standalone native pipe/duct routing, straight pipe and round/rectangular duct **open-end extension** and explicit **mid-run branching — 90° tee, or 45° wye/lateral on pipe mains when the pipe type has that junction content**. Only pipe branches may differ in size from their main. Cross branches, reducing duct/conduit branches, reducing finish tees, branches from fitting bodies and existing oval/flex/fabrication/linked duct connections are not implemented. Explicit end-of-route snaps now support an open-end join, split tee, or true duct takeoff; mere proximity still does not connect anything. Duct wireframes are nominal round guides based on the diameter or larger of width and height, not true rectangular/oval profile or clearance envelopes; actual duct size/profile is set by the selected type and size fields on commit. Original commands remain available as fallbacks.

Pipe-sized octagonal wireframes/centerlines are schematic, without actual elbow-family previews. No general hover/object snaps during ordinary route capture (use the explicit finish-snap action), obstacle avoidance, collision/slope/fitting-clearance validation, or fabrication logic. Maximum 200 accepted points, offsets within 100 m of the source, Revit short-curve and model-coordinate limits apply. Camera navigation temporarily suspends point placement; the two are not simultaneous input actions.

Perspective views, plans, sections and templates are not supported. Graphics follow native view occlusion/clipping; display style, section boxes, DPI and graphics drivers affect visibility. Multi-monitor alignment and native input behavior must be checked in Revit, not inferred from browser tests.

## Required Windows/Revit smoke tests for this update (not yet executed)

1. Build with actual Revit 2026 DLLs and execute all core tests, including new frame/projection/grid/local-snap, compass and navigation-state tests. Reinstall/restart; verify three ribbon commands (**Create Route, Extend Pipe, 3D Routing**) and no Free movement or Review button in 3D Routing.
2. In a disposable MEP project, pick an elevated open pipe endpoint. Confirm initial XY grid/route alignment, source inheritance and rejection of occupied/invalid source pipes.
3. Accept several points, record the plane/compass/snap/XYZ values, then hold Space, middle-drag pan, release mouse then Space. Repeat releasing Space **before** mouse: routing must not reclaim the drag. Try wheel zoom and Shift+middle orbit. Confirm no accepted points or options change and the unclicked cursor segment is excluded. Check camera-adjusted projection before committing.
4. Repeat short taps, long held Space, rapid gestures and Space autorepeat. Check that native Space shortcuts are not invoked while held, all non-Space keys pass through in native navigation, and normal native Space behavior returns after cancel/completion. Space in controls and modified shortcuts must not trigger navigation.
5. Alt+Tab while holding Space and while dragging; release outside Revit; return. No automatic input recapture over another app/dialog should occur. Recovery must offer resume/cancel. Repeat with native dialogs, minimized Revit, delayed ExternalEvent handling and a long-running native command. A delayed automatic-return request must not steal focus.
6. Confirm Tab/Shift+Tab wraps only XY/XZ/YZ. Repeat Tab+Space through the four diagonal/sloped presets, including Shift+Tab+Space reverse order and dropdown selection. Hold the Space in Tab+Space: it must select exactly one plane and never enter navigation; release it and press Space again to navigate. Test prefix timeout/cancellation and delayed ExternalEvent processing. Confirm grids stay through the last accepted point, accept an NE/SE vertical diagonal and +X/+Y 45° slope, and check local-distance snapping and actual XYZ deltas. Toggle Ortho; compass locks must switch to a compatible principal plane and dropdown changes must clear the lock. Original pad Tab must still cycle only three planes.
7. Reject duplicate/short/reversing/out-of-extent/201st points atomically. Check edge-on rejection on every kind of plane; hold Space to orbit and recover. Undo point must protect the source anchor.
8. After one or more accepted segments, click Create with a different gold cursor segment visible. It must commit **only accepted points**, immediately, with no Review/second confirmation/success popup. Repeat using Enter in the input area. Double-click/rapid Enter must not create duplicate routes. Creation with only the source anchor must be disabled/no-op.
9. Verify straight/90° and 45° fitting connections where the project's routing families support them. Inspect inherited properties, source fitting, preserved far end and source trimming. Undo once must restore the original project state.
10. Cause a fitting/clearance/source error. Confirm transaction rollback and a retained usable draft with an error. Cancel afterward; there must be no residual model elements, preview graphics, keyboard filter or stuck capture.
11. Cancel/complete/restart sessions repeatedly, switch view/document, close source document, exit Revit, and change the source while navigation is released. Check cleanup of timer/events/windows/render server/native filter and no source work-plane change or saved draft. Confirm other DirectContext3D add-ins remain registered/visible.
12. Repeat navigation, resize and alignment at 100/125/150% DPI and across mixed-DPI monitors. Do not commit if the overlay/projected cursor is misaligned with the native model area.
13. Regression-test original Create Route pipe/duct and Extend Pipe pad/XYZ/horizontal workflows: their confirmation/result dialogs and single-transaction creation/rollback must remain intact. Browser controls are unchanged by this native-only update.

## In-draft sizing smoke tests (Windows/Revit 2026, not yet executed)

- In a disposable project, edit a standalone pipe, round duct, rectangular duct and supported oval duct before the first point and after turns. Check applied size, preview, label offset, retained points/plane/snap after navigation, actual dimensions on **every** created segment and one-step Undo.
- Tab between fields and pause while typing. Test blank, negative, non-finite, over-limit and comma values, including just one bad duct dimension. No partial update, point undo, accidental Create or cancellation. Esc in the editor restores the applied values; Enter applies them and returns focus to drawing.
- Start at a free pipe or duct end with its far end connected. Change size up/down. On a duct, try a turning first leg (reject), then go straight. On a pipe, create both a straight and a turning first leg. Inspect the transition or elbow and reducer, both physical openings, rectangular roll and unchanged source size/far end. Revert to the inherited size and verify ordinary extension. Force missing content and confirm rollback with a usable draft.
- Test a smaller/equal and oversized pipe tap, a size change after the first tap leg (the takeoff keeps the first leg's size, later legs use the new size behind a reducer, an oversized change still rejects), a [pipe tee branch of another size](revit-tee-branch.md#required-windowsrevit-smoke-tests-not-yet-executed), fixed-size starts, nearby guide invalidation, finish lock and Backspace → resize → re-snap. Cancel after successful edits and confirm no model residue.

## Additional standalone-route smoke tests (not yet executed)

- **ViewCube face mid-draft:** start a route on XY, accept two points, then click **Front**. The message must name the face, the working plane must become XZ, and the drawn leg must stay visible and keep its footprint. Repeat from Front → **Right** → YZ, then **Top** → XY. An isometric view must keep the current plane. Verify the anchor point itself never moves, the route still creates valid native geometry, and that Create/Undo behave exactly as before the switch.
- **Esc → New route:** click the main **3D Routing** button, press **Esc** instead of picking. The offer must appear **every time** by default; **Yes** opens the New Route properties window and starts a standalone draft, **No** cancels, and **Cancel**/X/Esc on the dialog leaves the next Esc asking again. Verify the follow-up "always do this" prompt: answering Yes silences the question for the session (always start, or always cancel respectively) and answering No keeps asking. Verify that choosing **New route** on the 3D Routing arrow retires the question too, and that restarting Revit brings it back.
- **Ineligible pick under the permissive filter:** at the same pick, click a wall, a fitting, a cable tray or a grid line. It must show the "Smart start needs a native straight pipe, duct or conduit …" message and change nothing — no exception, no session, no preview.
- Verify **3D Routing ▾ → New Route** opens properties, not an existing-pipe picker or old 2D pad. Cancel there: no preview/server/model elements should remain. No system/type/level must produce a useful settings validation error.
- Start from a nonzero level + offset without an active native work plane. Before the first click verify a grid/cursor cross only, zero accepted points, disabled Create/plane controls and no phantom seed-to-cursor pipe. Compare the actual clicked start Z to ProjectElevation + offset.
- Hold Space and Shift+middle-drag to orbit **before** placing the start and after several points. Confirm native Shift arrives unchanged and plain middle-drag still pans. Test Space release before/after mouse release and the suspension/recovery paths.
- Choose the first point far from the initial screen-centre seed, then route initially west/south/down. No artificial source-direction check should reject it; extent limits should use the clicked start. Plane changes activate only after it is chosen.
- Undo all standalone points including the start, repick a different start, then create. The old seed/start must never become a committed segment or count toward the 200-point maximum. Regression-test protected connector anchors in 3D Routing.
- Create standalone pipes, round ducts and rectangular/oval ducts where supported by loaded types/families. Inspect actual dimensions, system, level, start elevation, connectivity between new segments, rollback on unsupported fittings and one-step Undo. Confirm no unintended connection or edit to any existing model element.
- Click 3D Routing while a draft is active. It must resume the same session without any pick or dialog, overlapping overlays or lost points. Cancel before starting a different source/choice.

## Unified entry point regression checks (not yet executed)

- Ribbon must show **3D Routing**, not separate 3D Route and 3D Extend buttons. Original **Create Route** and **Extend Pipe** pad commands remain available.
- With no active draft, clicking the main **3D Routing** button must show **no start dialog at all** — it must go straight to the viewport pick. That single pick must behave as Smart start: a free end becomes an end source, an interior pick on a straight run becomes a 45°/90° pipe branch (90° for ducts/conduits), and an equipment family opens the connector list (auto-selected only when exactly one free port). The button's arrow must offer New Route, Open End and Branch 45/90°, and those must skip any mode dialog too. Cancel/Esc at any step must leave no session/preview/model changes.
- An equipment pick with Smart start must start drawing with **no properties window**, using the connector's category/system/size plus the last-used (or first matching) native type and the nearest level; only a project with no usable type/system may fall back to the properties window. Confirm Esc before Create leaves the family untouched.
- New Route must open standalone properties followed by viewport anchor placement, without a pipe picker or mode dialog. Open End must go straight to the existing endpoint picker; Branch 45/90° must go straight to the interior-position picker. Verify all three use the same Tab/Space/Create controls.
- Clicking 3D Routing during any active/suspended draft must resume it without a dialog or discarding its source/points. Cancel and invoke it again to choose a different start.
- Prior command classes are retained as aliases to the unified flow, and the old ViewportExtend ribbon ID is retained. A shortcut bound to the removed ViewportCreate button may need rebinding to 3D Routing.
- Repeat successful creation, one-step Undo, tee failure rollback and view/document-change cleanup in each applicable mode. No geometry, joining, navigation or transaction implementation was changed by entry-point unification.
