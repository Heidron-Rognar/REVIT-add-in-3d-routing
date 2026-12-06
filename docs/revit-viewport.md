# Experimental Revit 2026 in-view 3D routing

## What changes

**Add-Ins → SmoothRoute → 3D Extend** starts an open-end pipe extension directly over an **orthographic Revit 3D view**. It does not open the 2D routing pad.

- Revit's **DirectContext3D** renderer draws a cyan accepted draft, gold moving cursor segment, red invalid segment, and blue/violet working-plane grid in the actual model viewport.
- A nearly transparent, modeless **WPF input overlay** aligned to that viewport captures route clicks and scoped keyboard input. The overlay draws the controls/HUD only; it is not another 2D/3D model viewer. A nonzero alpha input background is necessary for reliable layered-window mouse hit testing.
- **Tab** changes XY → XZ → YZ through the **last accepted point**. The preview updates as the mouse moves. **Shift+Tab** reverses the cycle.
- **Tab then N/S/E/W/U/D** applies the existing internal-axis compass locks; repeat to release, or Tab then F for free. N=+Y and E=+X, **not Project North or True North**.
- **Enter** reviews the clicked route without creating anything. Only **Create real pipes…**, followed by Revit's confirmation, runs the shared transactional pipe/fitting creation.
- Side-by-side **Lock mode / Free movement** buttons select route input or native camera navigation. Both the drawing HUD and the free-movement palette show the same pair; the selected mode is disabled/bold. These modes are independent of Ortho and compass direction locks.
- The original **Create Route** and **Extend Pipe** commands remain as fallbacks, including the focused 2D pad.

**Status:** this new viewport mode has not been compiled or exercised against Revit in the Linux authoring environment. C# syntax, source structure and test-source paths can be checked here; actual rendering, WPF/UIView alignment, event delivery and Windows/Revit behavior require host testing. The previously reported working pad does not validate this new interaction path.

## Install/update

1. Save the project and close **all** Revit sessions.
2. Download/extract the updated source branch/commit, including the new `.cs` files. Editing only an old `App.cs` is not sufficient.
3. From the extracted repository root in PowerShell, run:

   ```powershell
   .\scripts\Install-Revit.ps1 -RevitInstallDir 'D:\Games\revit\Revit 2026'
   ```

   Use your actual Revit installation directory. If process-scoped script permission is needed, review/trust the scripts and follow your IT policy first; see the root README.
4. The installer first runs the .NET geometry tests and builds. A failure stops installation; do not use `-SkipBuild` to bypass a failed build. Before replacing an existing installation, it now backs up the known DLL/support files and manifest under:

   ```text
   %LOCALAPPDATA%\SmoothRoute\Backups\2026\<timestamp>\
   ```

5. Restart Revit 2026, choose Load Once for a trusted unsigned test build, and use a **disposable project copy**.

To roll back an installation, close Revit and copy the backed-up `SmoothRoute.Addin.*` files into `%LOCALAPPDATA%\SmoothRoute\2026\` and its `SmoothRoute.addin` into `%APPDATA%\Autodesk\Revit\Addins\2026\`. The old assembly's commands will be restored. The uninstaller intentionally leaves backups alone.

## First routing attempt

1. Open a normal **orthographic 3D view**, such as `{3D}`. Set a useful isometric angle and zoom before starting. Perspective views, plans, sections and templates are rejected by this mode.
2. Click **3D Extend** and select a straight editable pipe **near its open end**. Existing selection rules still reject occupied, ambiguous, pinned/grouped, linked or invalid source pipes. Type, diameter, level and system are inherited from that pipe.
3. The input overlay/HUD appears over the view, and the source-centered XY grid should be visible in the model. First verify the overlay fits the drawing area and leaves the Revit ribbon accessible. Do not commit if pointer/plane alignment looks wrong.
4. Move in the model area. The gold wireframe is the next unaccepted segment. Left-click to accept it; invalid candidates show red and a reason, and are not added. Use long right-angle segments for initial tests.
5. Press **Tab** while the model input area is focused to switch to XZ, then move vertically to preview a rise. Click to accept, switch again if needed, and continue.
6. **Backspace / Undo point** removes the last clicked point; the source anchor cannot be removed. Snap is relative to the last point. Ortho defaults on. Compass buttons provide the same locks without a timed key sequence.
7. Press **Enter / Review clicked route**. Only the cyan, clicked route remains; the unclicked gold cursor segment is excluded. Click **Continue drawing** if you need more points.
8. Inspect the model context, then choose **Create real pipes…** and confirm. The existing shared builder normalizes geometry, revalidates the source and creates pipes/fittings in a single transaction. Errors roll back the route and any source trimming; the draft stays available for adjustment/retry.
9. On success, preview graphics/windows are removed. Inspect actual connections and use **Undo once** to restore the original model state.

**Esc / Cancel entire draft** abandons all preview points without a transaction. Closing the Free movement palette also cancels. In Free movement, Esc is passed to Revit normally; use the palette's Cancel draft button to abandon the route. Changing the active view/document or closing the source document ends the session. Drafts are not persisted in the RVT file.

## Orbit, pan, zoom and other Revit tools

This iteration uses a dedicated input layer to avoid native selection interpreting routing clicks/Tab. Consequently, free orbit/pan/zoom is **not available while that layer is capturing input**.

Choose **Free movement**, beside **Lock mode** at the top of the HUD. The layer hides immediately, the unaccepted cursor segment is removed on the next API update, and the accepted route/plane remain drawn in their real model positions. A small Free movement palette shows the same side-by-side mode buttons. Use Revit's normal model-area navigation (typically middle-drag to pan, Shift + middle-drag to orbit, wheel to zoom), then choose **Lock mode** to place more points or return to review. Clicking **3D Extend** again also returns to Lock mode. Projection is recalculated from the current UIView corners on every external-event update, so a resumed draft is not tied to the old camera.

**Free movement is camera navigation, not freehand pipe routing.** It never places points, changes the active plane, disables Ortho, clears a compass direction lock, or creates model elements. Switching modes preserves the clicked draft and whether it was in drawing or review. Lock mode returns keyboard focus to the route input surface; the free-movement palette does not automatically activate itself when shown. Native input is not synthesized or forwarded, and no global hook is installed.

Deactivating the input overlay automatically hides it and requests Free movement, so it does not intentionally trap interaction over another application or native Revit dialog. Editing the source pipe during Free movement cancels the session on revalidation. Native work planes are never changed.

## Input, rendering and safety boundaries

- One session, source document and source 3D view at a time. No Win32 window subclass, `SetWindowsHookEx`, synthetic key/mouse input or process-wide Tab interception is used.
- WPF callbacks only record plain requests/screen positions. A 50 ms dispatcher timer **requests** `ExternalEvent` processing; no document/view API runs in mouse/key/timer callbacks. Actual update rate depends on Revit becoming available and may be lower/lag while busy.
- Revit API access, current-view/source checks, screen-to-world projection, redraw, registration and commits happen in an external command/event or native close/activation callback.
- Projection uses physical screen coordinates, the actual UIView rectangle/zoom corners and its right/up/view directions. It is limited to orthographic views. Near edge-on planes are refused; choose Free movement and orbit to see the plane.
- All accepted points are projected into the selected plane and snapped/axis-constrained. The active plane is reconstructed at the last clicked point. Clicking a direction button or switching planes does not place a point.
- DirectContext3D buffers are rebuilt for changed preview geometry, bounded below the short-index vertex limit, guarded for rendering/device validity, and disposed when the server is unregistered. Other plugins' server IDs are preserved. No dialog or document operation is performed in a render callback.
- The render server accepts only the captured document and view. Cancel, successful commit, view/document change, document close and add-in shutdown stop the timer, detach handlers, close input windows, unregister this server and release buffers. A preview-render failure cancels this mode rather than leaving a persistent drawing.
- No model transaction is opened for a preview, and no DirectShape, model curve, temporary pipe, fitting or SketchPlane is inserted. Only the existing `RouteBuilder.Commit` path creates elements after confirmation.

## Deliberate limits

This is closer to Plant 3D interaction but **not full Plant 3D parity**. In addition to switching to Free movement for navigation (route placement is suspended in that mode):

- Initial scope is **existing straight pipe open-end extension only**. Standalone routes/ducts still use the original commands.
- Pipe-sized octagonal wireframes and centerlines are schematic. There is no actual elbow-family preview or fitting-clearance solver. Corners can visually overlap until real fitting creation trims the segments.
- No native object snapping during overlay routing, obstacle avoidance, clash detection, slope validation, fabrication logic, tees/reducers, or automatic far-end connection to another pipe.
- 200 accepted points maximum, accepted offsets within 100 m of the source, inherited source properties, Revit short-curve and model coordinate limits.
- Graphics follow model/view clipping and occlusion. Section boxes, graphics drivers, display style and DPI settings can affect visibility. They are not an X-ray guarantee of clash-free placement.
- Multi-monitor mixed-DPI, docking/resizing and graphics-driver behavior require the manual tests below. Do not infer native preview correctness from browser tests.

## Required Windows/Revit smoke tests (not yet executed)

1. Build with actual Revit 2026 DLLs. Confirm all core tests pass and no API signature/type ambiguity errors occur. Reinstall/restart and verify the three ribbon commands.
2. In a disposable orthographic 3D MEP project, start 3D Extend at a source endpoint with nonzero elevation. Check route and grid are drawn **in the real view**, aligned to the source and model; no separate 2D pad should open.
3. Move/accept a 2 m outward run, Tab to XZ and accept a 2 m rise, then another plane/turn. Verify clicked XYZ deltas, locked coordinates, source elevation, internal axes, grid at each last point and separation of cyan clicked/gold unclicked geometry.
4. Test Tab wrap, Shift+Tab, compass sequence timing/toggle, compass buttons, snap and Ortho. Verify ordinary Tab navigation in controls and normal Revit shortcuts after cancellation. Held keys must not append/cycle repeatedly.
5. Reject duplicate/short, reversing, out-of-extent and 201st points atomically. Red preview/HUD must explain the issue and leave accepted points unchanged. Undo point must protect the source anchor.
6. In Top/Front orientations, select an edge-on plane; verify a useful warning and no unstable points. Choose Free movement, orbit to isometric and choose Lock mode; picks should recover and use the new camera.
7. Test the Lock mode / Free movement pair after orbit, pan, zoom and resize. Repeat at 100%, 125%, 150% scaling and on mixed-DPI monitors. Confirm the transparent input surface follows the exact drawing rectangle, not the ribbon or side panels. If misaligned, cancel without committing.
8. Test Enter review without accepting the current gold segment. Create must require a clicked route and review state. Cancel the model confirmation and verify the draft stays visible for further review. Continue drawing should resume without losing points.
9. Commit known valid straight/90-degree/riser routes with loaded union/elbow families. Inspect source connection, system/type/diameter, actual fittings and the preserved opposite source end. Undo once must remove the full route and restore the source.
10. Cause source/union/elbow/fitting-clearance failure. Verify rollback, no partial elements/source edits, and a usable retained draft. Cancel afterward and verify no residual graphics.
11. Cancel by Esc, panel Cancel, Free movement palette close, switch view/document, close source document, minimize/deactivate Revit and exit Revit. Check there is no stuck overlay, timer, active render server, source work-plane change or saved draft element.
12. During Free movement, occupy/move/pin/change the source pipe, then choose Lock mode. Source revalidation must end/reject the stale draft without creating anything or altering unrelated work.
13. Test multiple successive sessions and attempted second-session starts. Observe memory/GPU resource use for leaks. If another add-in uses DirectContext3D, its graphics/server registration must survive start/cancel/shutdown.
14. Regression-test original Create Route (pipe + duct) and Extend Pipe pad/XYZ/horizontal input. They share the extracted `RouteBuilder`; behavior and single-transaction rollback must remain unchanged.

## Code map

`ViewportGeometry.cs` contains Revit-independent projection/draft/preview math (linked into the console tests). `RoutePreviewServer.cs` draws only temporary DirectContext3D line buffers. `ViewportRouteOverlay.cs` owns scoped input/HUD, the shared mode-button row and Free movement UI without Revit API imports. `ViewportRouteSession.cs` owns the ExternalEvent boundary, single-session lifecycle, context validation and explicit commit. `RouteBuilder.cs` contains the prior transaction/fitting implementation shared with the old commands.

## Mode-button regression checklist (Windows/Revit, not yet executed)

- Confirm Lock mode and Free movement appear **beside each other**, at the top of the drawing HUD and in the compact Free movement palette; the current mode is disabled/bold and the other is available. No former Pause/Resume label should remain in the viewport UI.
- Set a nondefault snap and compass direction, accept several points, and record the plane and clicked XYZ list. Switch Free movement → Lock mode repeatedly. Points, plane, snap, Ortho, compass direction and drawing/review state must be unchanged. The transient Tab-letter prefix must clear.
- In Free movement, pan/orbit/zoom with native gestures and left-click the model without placing route points. Tab and Esc must remain native Revit input. No overlay should cover the model area except the compact palette. No geometry transaction should run. Accepted draft and plane must move with the camera as real model-position graphics.
- Switch to Lock mode and verify camera-adjusted cursor projection before accepting a point. Confirm Tab cycles planes and Enter reviews. Switch modes during review; Create must still require review and explicit confirmation, and the unaccepted gold segment must never become part of the route.
- Rapidly switch, deactivate/activate Revit, cancel from either mode, and close/switch the source view/document. Check for stuck capture, duplicate palettes, lost draft state or residual graphics. Changing modes must never create an Undo entry.
