# Element-linked 3D labels — Revit 2026 (experimental)

This adds **both live routing measurements and optional saved element-linked labels**. They are custom SmoothRoute DirectContext3D graphics, **not native Revit Dimension/IndependentTag objects**. The simplified display is **one solid dimension line close to the element plus length-only text**, such as `1250 MM`. No leader, extension lines, ticks, IDs, elevation or size block. Text faces the current orthographic camera as you orbit; the baseline follows the element endpoints with a small outward offset, and the length stays beside its midpoint. No locked 3D view is needed. This implementation still needs a Windows/Revit 2026 build and the host checks below.

## While routing

1. Open an **orthographic 3D view**, then **Add-Ins → SmoothRoute → 3D Routing**. New routes, open-end extensions and interior branches share these controls.
2. **Live 3D dimensions** starts checked. After placing the start, accepted segments display only their length. A valid unaccepted cursor leg and its length are **gold**; gold still means not created (there is no extra cursor text block). The cursor label is suppressed while a nearby guide is highlighted, when the cursor is invalid, and after the finish is locked. Accepted legs remain measured. Turning live display off does not affect the route or the Keep setting.
3. To retain labels, check **Keep labels after Create** (off by default), then use the normal **Create / Enter** action. Only actual created straight segments get saved membership. The cursor leg, fittings and pre-existing source/destination mains are not automatically labeled. To label the mains, use the ribbon command afterward.
4. The labels and route belong to the **same single transaction and Undo**. Persistence failure rolls the route back, rather than committing an unlabeled/partially labeled result. There is still no extra Create confirmation. Canceling the draft saves no labels and writes no annotation data.
5. After Create, temporary measurements are replaced with measurements of actual fitted segments. Elbow/takeoff trimming can make these lengths differ from the draft centerline legs. Save your project to retain labels on reopen.

Saved-label display is suspended during a routing session (including hold-Space navigation); live route labels remain with the draft. It resumes on the next Revit Idling event after the session ends. Existing Tab/Tab+Space plane changes and Space+MMB pan / Space+Shift+MMB orbit are unchanged.

## Existing elements / management

Use **Add-Ins → SmoothRoute → 3D Labels**:

- **Add / refresh labels:** preselect supported straight pipes, ducts and conduits, then run the action; without supported preselection, Revit prompts for multiple native segments. Finish the selection. Membership is saved directly on each owner using Extensible Storage. Repeating Add is idempotent. Mixed preselection skips unsupported items.
- **Remove labels:** same selection flow, removes only SmoothRoute's membership data, never the MEP elements. One Undo reverses each add/remove action. Read-only/uneditable owners fail the transaction instead of silently skipping failed writes.
- **Hide / Show saved labels:** session-wide display preference, with no model transaction and no loss of saved membership. It resets to shown when Revit restarts. Add or Keep-after-Create turns saved display back on.

Adding/removing membership is allowed outside 3D, but **display is only in the active orthographic 3D view**. The command asks you to finish/cancel an active draft before editing existing membership. Perspective, plan and template views show none. Closing/switching documents/views unregisters the old display; opening an eligible view rebuilds from that document. No label list is stored in a global file or carried into another project.

## Values and association

The single line of text is **millimetres with invariant decimal points**, rounded to 0.1 mm, e.g. **`1250.5 MM`**. This is actual 3D endpoint-to-endpoint length of the straight centerline—not a horizontal projection, cut length, fabrication allowance, overall route length or fitting length. Sloped/vertical segments use their true 3D length as well. No elevation, profile size, category, element ID or prefix is displayed.

The continuous dimension baseline runs parallel to the segment, offset by its cross-section envelope radius plus **six screen pixels** so it sits near the element. A length-only, screen-horizontal caption sits four pixels beyond the baseline. There are **no leaders, extension lines or end ticks**, including on vertical/end-on legs. End-on baselines can project to a point while the length remains screen-facing. Text uses connected vector strokes rather than the previous dotted bitmap rows.

Coordinates and text are never persisted: only opt-in membership is stored. **Existing saved labels automatically use the new simplified style; no removal/relabeling or schema migration is needed.** Moving or editing the owner updates its snapshot after the Revit document-change event and next Idling. Undo/Redo is handled the same way. Deleted owners have no label; Undo deletion restores membership with the owner. Reopening a saved RVT reconstructs measurements with SmoothRoute loaded. Without the add-in the custom graphics do not display; membership remains in the project.

Copy/split operations may inherit owner Extensible Storage according to Revit's copy behavior; copied straight segments can consequently inherit labels. Inspect and remove unwanted membership. This is not a custom semantic association spanning replacement element IDs, linked documents, fittings or entire networks.

## Display and performance limits

- Native **straight** Pipe, Duct and Conduit only; no flex, fabrication parts, linked models, fittings or arbitrary picked faces/edges. Existing oval ducts can display labels, but this does not expand the routing connection support for oval ducts.
- Saved snapshot reads are bounded to **512 schema-bearing view-collector owners**, then nearest-to-screen-center eligible labels are considered. Draws are bounded to **24 labels and 8,000 line strokes**, retaining only whole labels. The stroke budget can reduce the visible count for unusually long captions. All opted-in owners retain their membership even when their labels are omitted. Hide/isolate/select a smaller region or use a less crowded view; no claim that every saved owner is displayed at once.
- A locally authored continuous vector-stroke font renders at roughly 14 screen pixels high. Labels face the camera and scale with zoom to remain screen-sized; placement is automatic, not draggable. There is no overlap-avoidance, occlusion-aware labeling or guaranteed always-on-top display. Text/lines can be obscured by geometry or overlap neighboring labels. Screen-edge labels can clip. Light strokes suit dark backgrounds best.
- Rendering uses camera snapshots in the render callback; element reads are restricted to valid Revit API events. There are no model-text families, DirectShapes, model curves, persistent screen-coordinate anchors or per-orbit document transactions. Camera changes rebuild only bounded temporary graphics.
- Treat this as an **interactive design aid**, not a native dimension/tag scheduling, sheet, print, export or construction-documentation solution. Those outputs are not validated. No clashes or fitting clearances are checked.
- Display failures are traced, the display is released and retried no more often than every five seconds. Reopen **3D Labels** to see the last saved-display error. Live renderer failures use the existing route recovery/error path. Hide the display and use the original commands if necessary.

## Validation status / mandatory host checks

No Windows, .NET SDK or Revit host is available in the development environment. C# syntax/static checks and browser regression checks do **not** prove API compatibility, persistence or rendering. The pure annotation geometry tests are in `tests/SmoothRoute.CoreTests`; run them on Windows with `dotnet run --project tests/SmoothRoute.CoreTests`, then build against the **actual Revit 2026 API**. The installer/updater runs these tests before installing and must stop on any failure. Never use `-SkipBuild` after a failed build.

Before trusting this update, use a **disposable project copy**:

1. **Build/install:** close Revit; run the updater, or `scripts/Install-Revit.ps1 -RevitInstallDir 'D:\Games\revit\Revit 2026'`. Verify there are no API/type errors and both 3D Routing and 3D Labels are present. Existing MSB3277 warnings alone are not proof of failure/success; require a successful build.
2. **Live/orbit:** draw horizontal, vertical, sloped and diagonal-plane routes; verify known true 3D lengths for pipes, round/rectangular ducts and conduits. Confirm one solid nearby baseline and only the length; no leader/extension/ticks or elevation/size/ID block. Orbit through end-on/isometric/top views while holding Space; check that text remains upright and anchors follow the segment. Pan/zoom, test Tab vs Tab+Space, and verify no extra accepted points/transactions appear. Invalid/gold cursor legs must never be saved.
3. **Keep / cancel / rollback:** create with Keep off then on, and with Live off + Keep on. Verify only actual new segments are labeled. A single Undo must remove route + membership; Redo restores them. Cancel must write nothing. Force a fitting failure and confirm no partial route/membership remains.
4. **Existing owners:** add to preselected pipes, round/rectangular/oval ducts and conduits, and repeat with native multi-pick. Test mixed/unsupported selection, Esc, remove and Undo/Redo. Worksharing-owned, read-only or grouped uneditable elements must not cause partial commits or unhandled exceptions.
5. **Fresh values:** move, resize, change reference level and slope a labeled owner; compare length labels to actual Revit centerline lengths. Confirm size changes still keep the baseline close but outside the cross-section envelope. Confirm actual fitting-trimmed lengths after route creation. Delete/Undo/Redo and split/copy owners; inspect inherited membership rather than assuming a particular split/copy behavior.
6. **Persistence:** save/close/reopen the RVT and restart Revit; labels should reappear when an orthographic 3D view is activated. Verify hiding is session-only, removal survives save/reopen, and no labels appear in another project.
7. **Lifecycle:** switch among 3D views, plans, perspective and two projects; test hide/isolate/section box/filter changes, undo visibility changes, closing the active document, starting/canceling routing, and shutdown. No stale view, ghost labels, leftover servers, focus theft or crashes. Confirm hidden/cropped owners do not leave misleading display; view-collector eligibility is not a pixel-visibility guarantee.
8. **Budget/performance:** label hundreds of owners; confirm display budgets, readable whole labels and responsive orbit/zoom on the user's graphics hardware. Verify crowded labels are safely omitted, not presented as exhaustive. Check light backgrounds, section boxes and graphics styles. Print/export behavior is out of scope; do not rely on these graphics for published drawings.
