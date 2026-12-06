# Floor BOM Trim — MEP-only project-copy tool (Revit 2026)

**Experimental source implementation. The previous whole-model version reached native execution but the user reported a safety-audit rollback. This revised MEP-only scope and live-line/snapping input have NOT yet been compiled or host-tested here.** Use a disposable BOM copy, never the production/coordination model. Yellow objects remain untrimmed and still contribute their original quantities to schedules.

## Changes from the whole-model version

- **MEP-only allow-list**, not whole-model cutting. Architectural/structural elements, generic models, links, grids, levels, bubbles and annotations are excluded from proposed edits **and yellow coloring**.
- **Native first-point snaps** are enabled: endpoint, midpoint, intersection, nearest and point snaps in Revit's work plane. No `ObjectSnapTypes.None` first pick. Native point picking can still accept free points when no snap is acquired; watch Revit’s snap indicator or use the exact-Level option for a guaranteed datum elevation.
- A separate **Pick an exact reference Level** option lets you select a native level line/bubble and uses `Level.ProjectElevation`, not the visible/shared elevation-label text. This avoids depending on whether Revit's generic point picker recognizes a particular datum graphic. The anchor starts at the viewport center horizontally at that exact height.
- After the first snapped point/Level, a viewport-aligned **live red horizontal line** follows the mouse with a span readout. Click to finish its length; moving the pointer vertically does not change Z. A dashed full-width guide distinguishes the infinite plane from the chosen line span. The second point sets **span only**, not another elevation or a second native snap.
- Dependency protection remains enabled. The earlier unexpected-ID error is not evidence that those IDs are safe to ignore. New errors include category/name and added/deleted/modified status where available so any remaining issue can be diagnosed without removing the guard.

## Scope and supported operations

The command runs in a **straight vertical elevation or section**. It does not draw in 3D, plan, detail, perspective or tilted-section views. **The line is an infinite horizontal plane across eligible MEP in the whole active document**, including hidden/cropped elements in other views/phases. The line span, view crop/far clip and 3D section box do not limit the affected depth/width.

Exact native built-in category identities in `BomTrimScope` include:

- Pipe/duct runs and flex runs, their fittings/accessories, duct terminals, sprinklers, plumbing fixtures and mechanical equipment.
- Conduits/cable trays and their fittings; electrical equipment/fixtures, lighting fixtures/devices, data/communication/fire-alarm/nurse-call/security/telephone devices.
- Native pipe/duct insulation, duct linings, and fabrication pipework/ductwork/containment/hangers.

This is **not** a family-name, localized category-name or “has connectors” heuristic. Generic-model families with MEP-looking geometry remain excluded. Categories outside the explicit list are not edited or colored. Family definitions/types, room/space/area data, system definitions, links/imports, datums and annotations are not spatial deletion targets. Revit naturally recalculates schedules and native network bookkeeping after real model changes.

For eligible MEP:

- Entire transformed model bounding box on the kept side: leave unchanged.
- Entire box strictly on the discarded side: propose deletion, subject to editability and dependency guards.
- Crossing **straight native pipe/duct** with two native end connectors and a safe centerline intersection: propose native `PlumbingUtils.BreakCurve` / `MechanicalUtils.BreakCurve`, discard the outside piece, preserve native type and verify retained length/endpoints/retained-end neighbor IDs. Leave an open cut end; do not create caps, fittings or replacement DirectShapes.
- Other crossing/unsupported/blocked MEP: **leave intact and apply yellow element overrides in the active elevation/section where possible**, with IDs/reasons for manual review. In particular, crossing conduits, trays, flex/fabrication parts, fittings/equipment, insulation/lining, tapped/interior-connected runs, curved or too-short runs are not split in this revision. The allow-list does not promise a split implementation for every included MEP category.

## Workflow

1. **Save a separate BOM project copy.** Prefer a non-central disposable copy and keep the original closed. The acknowledgement cannot prove the file is a safe copy; worksharing/borrowing follows normal Revit rules.
2. Finish/cancel active SmoothRoute routing or label-selection sessions. Open the elevation/section and **zoom/pan before starting**.
3. Run **Add-Ins → SmoothRoute → Floor BOM Trim**. Choose **Snap to model edge / point** and click the desired native snap, or choose **Pick an exact reference Level** and select its line/bubble. Levels can be referenced but are never cut. The chosen elevation must be onscreen.
4. Move the mouse to extend the **live red line**, then click its endpoint. The cyan anchor and dashed horizontal plane stay at the first height. Span is displayed in mm. This focused modal drawing step blocks native pan/zoom to keep its fixed camera mapping valid; Esc/right-click cancels so you can reposition the view and restart. It uses a UI-only overlay with no Revit calls in mouse/key/paint callbacks, input hooks or synthetic clicks.
5. Choose **Keep ABOVE — remove below** for a bottom boundary, or **Keep BELOW — remove above** for a top boundary. Review every **MEP-only** Delete/Split/Leave-yellow candidate. The summary uses world/internal Z in mm, not a shared-coordinate label. Candidate actions are proposals: Apply can downgrade additional items to review or abort if checks fail.
6. Acknowledge the separate BOM copy, then **Apply cut + yellow review**. Results show actual outcomes. Select rows and **Ctrl+C** to copy IDs/actions/reasons; use Revit Select by ID and an appropriate view for offscreen elements. `UNMARKED` means the element stayed intact but could not receive an override.
7. Repeat at the other boundary. Resolve all yellow/unmarked MEP manually before trusting the floor BOM. Architecture/structure remain untouched and must be excluded through the appropriate schedule category/filter setup; this tool no longer prepares architectural quantities.
8. Inspect native counts/lengths/material quantities before saving. Each successful invocation is one **Undo**, including yellow overrides. Two cuts need two Undos. Cancel before Apply leaves no cut, saved work plane, override or persistent preview line.

## Conservative safety behavior

- Groups/assemblies and their members, pinned MEP, design-option elements and other uneditable MEP are not unpinned/ungrouped or forced editable; affected eligible instances go to review. Links/imports and their contents are excluded, not recolored as a proxy for modifying the source.
- Classification uses all eight transformed **model** bounding-box corners, not view-clipped geometry. Irregular/symbolic extents can cause extra yellow rows. A **1 mm** boundary band favors retention. This is not exact solid/material-volume clipping.
- Splits require two end connectors, a true centerline crossing and both fragments above Revit's short-curve tolerance. Thickness-only contact, taps/interior connectors, placeholders, insulation, lining and tags may prevent safe handling. Dependencies are never silently stripped to make a cut succeed.
- Each split/deletion has a subtransaction. `Document.Delete` may consume only independently approved outside MEP IDs plus the one explicitly discarded split segment. Cascades into any excluded, retained, crossing, unknown, datum or annotation ID roll that item back and route it to yellow. Failed outside deletions are removed from the allowed cascade set.
- A transaction-group audit still rejects unexpected added/deleted/modified IDs, including changes to unrelated MEP or non-MEP geometry/annotations. Expected native MEP system additions/modifications are bookkeeping exceptions. Joins, constraints, automatic neighbor changes or other add-ins can still cause **full rollback**, with no cut or yellow saved. MEP-only scope is not permission to modify everything in a connected network.
- Any Revit transaction warning/error rolls back the entire operation; warnings are not deleted. Regeneration failure aborts immediately. Candidate identity/Z bounds/actions are re-read after the temporary work plane/preview are restored and before Apply; changed results abort instead of applying a stale plan.
- A native multicategory collector excludes non-MEP before scanning. Scan is limited to **100,000 MEP-category non-type instances**, including protected MEP instances. Over-budget scans abort without a partial BOM. Work is synchronous in valid Revit API contexts, not background API calls.

## Yellow overrides

Only affected **eligible MEP** receives yellow projection/cut lines and, where a drafting solid fill is available, yellow surface/cut foreground patterns. Existing per-element settings are otherwise retained except halftone is disabled. These are persistent overrides **in the active view only**, not materials, global colors or temporary isolation. Hidden categories, filters, phases, crop, transparency and occlusion can still prevent visible yellow. A successful API call is not a visibility guarantee.

Undo restores prior graphics together with geometry. There is no separate stored-color reset database; a second cut does not automatically clear yellow from the first. An uncolored object is not proof of a corrected BOM, and an excluded architectural object should not be treated as reviewed MEP.

## Required Windows/Revit validation

The sandbox has no .NET SDK, Autodesk assemblies or Revit host. Syntax parsing, ribbon verification and browser regression checks do **not** prove API compatibility, projection, snapping or transaction safety. Run `dotnet run --project tests/SmoothRoute.CoreTests` and the normal installer/native build against the actual Revit 2026 API. Do not bypass a failed test/build with SkipBuild.

On disposable copies, verify:

1. **Scope:** walls, floors, roofs, structural framing/columns, generic-model families (even ones containing connectors), links, grids/levels/bubbles and annotations never enter delete/split/yellow lists. Include eligible MEP beside them at the same elevation; confirm both plan and Apply respect the allow-list. Test deleted dependencies into architecture/tags and modified retained neighbors; the audit must still roll back unsafe results. Inspect newly detailed audit diagnostics rather than ignoring IDs.
2. **Snaps/levels:** visible host-model edge endpoints/midpoints/intersections/nearest snaps, close neighboring edges and native Tab snap cycling as supported by Revit. Pick levels by line/bubble in north/east/rotated elevations and sections, with imperial/mm units and nonzero project/shared offsets. Compare the exact cut to known Level.ProjectElevation. A picked level outside the viewport must be rejected, not silently clamped. Linked/obscured/unsupported edges are not guaranteed native snap targets.
3. **Live guide:** move left/right/up/down before the second click; red line and cyan anchor must stay exactly horizontal at the first height with a changing span. Check opposite view directions, rotated elevations, negative monitor coordinates, multiple DPI monitors, 100/150/200% scaling, window tiling and offscreen anchors. The native final red preview must coincide with the live guide and actual world-Z cut. Mouse wheel/middle-pan must not silently invalidate the modal projection. Esc/right-click must close it cleanly and restore native navigation.
4. **Lifecycle:** cancel at input-mode choice, native point/Level pick, live-span window, side selection and review. Restore original SketchPlane, Undo state and graphics with no artifacts. Test with/without an existing work plane, view templates, worksharing restrictions, Alt+Tab and error paths. Reject 3D/plan/detail/perspective/tilted views. No global mouse/keyboard hook or API read may occur from UI callbacks.
5. **Geometry/schedules:** both endpoint directions of vertical/sloped straight pipes and round/rectangular/oval ducts; open/connected ends, systems, custom parameters, retained true length, open boundary, Undo/Redo, bottom+top cuts and schedule totals. Test taps, short/horizontal/curved runs, placeholders, insulation/lining, equipment, conduits/trays and fabrication; unsupported crossings stay intact/yellow, not split by proxy.
6. **Failures/reporting:** tags/hosts/constraints, pinned/group/assembly/option/workshared MEP, native failures/warnings/regeneration errors and unexpected network changes. Verify per-item rollback versus full audited rollback, no Pending/partial success, honest UNMARKED rows and no leaked audit handlers. Copy results for hidden IDs. Test large scans and scan-budget refusal. Save/reopen only after manual BOM comparison on the disposable copy.
