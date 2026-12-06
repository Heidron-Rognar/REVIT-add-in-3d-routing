# Floor BOM Trim — straight pipes, ducts and conduits ONLY (Revit 2026)

**Experimental. This straight-only implementation has not been compiled against Revit 2026 or tested in a Revit host here.** Earlier broader versions reached native execution but the user reported audit rollbacks. This revision deliberately removes broad MEP deletion and all yellow-review coloring; it is not a promise that every connected straight can be edited safely. Use only a **separate disposable BOM project copy**, never a production/coordination model.

## Current scope

Only an editable **native Pipe, Duct or Conduit instance with a straight `Line` location** can be trimmed or deleted. The native collector admits only `OST_PipeCurves`, `OST_DuctCurves` and `OST_Conduit`; the reader and mutation path also check native runtime class and Line geometry. A curved run cannot be deleted just because it is wholly outside the floor.

**Excluded from trimming, deletion and recoloring:** fittings, accessories, equipment, terminals/fixtures, cable trays, curved/flex/fabrication runs, insulation/lining, generic-model families, walls/floors/structure, links/imports, groups/assemblies, datums, grids/levels/bubbles, annotations, views and element types. Group/assembly members, pinned and design-option straights are skipped. Model-editability/dependency failures can skip other straights.

The command does **not** set, clear or restore yellow overrides. Any yellow left from an older tool invocation remains as it was. In particular, it does not recolor excluded fittings/accessories as a substitute for trimming them.

**BOM limitation:** fittings/accessories/equipment remain in the model even above or below the kept floor. Their schedules still need the appropriate floor filters or manual handling. A successful straight-only operation is not an exhaustive floor BOM for every category.

## Drawing and snapping

Use a **straight vertical elevation or section**, not 3D/plan/detail/perspective/tilted-section input.

1. Save/open a separate BOM copy; finish active SmoothRoute route/label sessions. **Zoom/pan before starting.**
2. Run **Add-Ins → SmoothRoute → Floor BOM Trim**.
3. Choose **Snap to model edge / point** for native endpoint, midpoint, intersection, nearest and point snaps, or **Pick an exact reference Level** and select its native line/bubble. Referencing a level or architectural edge does not make it an edit target. Revit's point picker can accept free points when no snap is acquired; watch its snap indicator. The Level option uses `Level.ProjectElevation`, not displayed shared-coordinate text.
4. After the first point/Level, a **live red horizontal line** follows the mouse, with a cyan anchor and mm span. Moving the pointer vertically never changes the first elevation. Click to finish the span. In Level mode the anchor begins at the viewport center at the exact chosen elevation. The elevation must be onscreen.
5. The modal viewport overlay freezes native pan/zoom during this span-only step to keep its camera snapshot valid. Esc/right-click cancels; reposition the native view and restart if needed. Mouse/key/paint callbacks make no Revit API calls; no hooks or synthetic inputs are installed.
6. Choose **Keep ABOVE — remove below** for the bottom boundary, or **Keep BELOW — remove above** for the top boundary. Review the proposed straight-only actions, acknowledge the separate BOM copy, then **Apply straight-only cut**.
7. Inspect results: **Trimmed native run / Deleted outside / Skipped — unchanged**. Copy rows with **Ctrl+C** for IDs and reasons. No yellow/unmarked result states remain. A skipped straight has been left as it was, not partly trimmed. Independently verified straights can still complete.
8. Repeat for the other boundary, compare actual schedule lengths/counts, then save only after manual review. One **Undo** reverses all successful straights in that invocation; two cuts require two Undos.

**The line is an infinite horizontal plane across eligible straights in the whole active document**, including hidden/cropped straights in other views/phases. Its visible span, view crop/far clip and any 3D section box are not a fence/depth limit. The dashed guide represents this full plane. Input work plane and final red preview are temporary and rolled back before model edits. Cancel before Apply leaves no cut or saved preview/work plane.

## How straights are handled

- Entire transformed model bounding box on the kept side: leave alone.
- Entire box strictly on the discarded side: propose deleting **that straight alone**.
- Crossing centerline: propose shortening the **original native run**, keeping its ID/type/level/profile and inside end. Do not create a second run or call pipe/duct `BreakCurve`. This same `LocationCurve.Curve` shortening path supports straight native **conduits**, subject to native editability/validation.
- Bounds crossing only because of thickness, no safe centerline crossing, too-short fragments, missing bounds, taps/interior/non-end connectors or other blocked conditions: skip unchanged with a reason. Only runs with exactly two end connectors are edited/deleted. A **1 mm** retention band and Revit short-curve tolerance favor leaving geometry rather than overcutting it.

Native model bounds use all eight transformed box corners, not the active view's clipped geometry. They are conservative, not exact solid/plane clipping. The scan is bounded to **100,000 instances in the three candidate categories**; an over-budget scan aborts without a partial plan. Candidate IDs/actions/Z bounds are re-read after input cleanup and before Apply.

## Connected fittings and accessories

Deleting a connected straight or removing its outside end necessarily opens its former connection. Before changing a run, the tool explicitly disconnects the **discarded-end port** (both end ports for full deletion) so Revit is not asked to drag its fitting along with the new endpoint. The retained inside end must keep its original connections. No cap, fitting, accessory or new boundary connection is created.

This permits only those **exact recorded physical link releases**. It does not permit moving, resizing, deleting, retyping or rewriting parameters on the fitting/accessory. Before/after snapshots verify connected native families and other MEP curves, even though they are outside this tool's edit scope. Every unrelated connection must remain unchanged; a different port or an unexpected reconnection is rejected. The new cut end must be open.

Because Revit can recalculate parameters, constraints, insulation, tags or geometry after a disconnection, **some connected straights can still be skipped**. Even a read-only neighbor parameter difference is currently conservative grounds for rejection. No “ignore unexpected IDs” switch or category-wide fitting exemption is used.

## Per-straight safety and rollback

Each proposed straight edit runs in its own transaction and rollback-capable nested group:

1. Capture directly connected neighbors before touching the run.
2. Disconnect only the intended discarded port(s), then shorten the existing line or delete the one outside straight.
3. For deletion, require `Document.Delete` to return **only the target straight ID**. A cascade into a tag, insulation, fitting, another outside straight or any other dependent object is rejected.
4. Check retained endpoints/length, type, level, cross-section and inside connections after regeneration.
5. Inspect committed added/deleted/modified IDs and compare tracked neighbors' runtime class/type, placement, fine tessellated geometry, material/paint takeoffs, instance parameters and physical links. Only the exact expected port releases can differ. Unknown additional elements or unexpected model/annotation changes are not waived.
6. If any normal edit/audit/warning check fails, **roll back that straight only** and list it as skipped. Then process other independent straights against the current verified document state. Failed edits never authorize a later deletion cascade.

There is **no yellow graphics transaction**. Successful straight transactions are assimilated into one outer Undo group. Regeneration failure, explicit cancellation or inability to verify an item/group rollback aborts and rolls back the entire invocation instead of continuing in an unsafe document. The result summary distinguishes actual committed trims/deletions from an all-skipped/no-model-change outcome.

Snapshots are bounded and intentionally conservative, not a native geometry certification: canonical fine face/mesh triangles and curve tessellations, placement and connector frames use **0.0000001 internal feet** precision (about 0.00003 mm); parameter values are raw. Per item, at most 2,048 neighbor states and 50,000 neighbor-iteration steps are tracked. A state has 120,000 geometry-token, 30,000 triangles-per-face/mesh, 16 nesting, 1,024 connector and 4,096 link/parameter budgets. Missing/unsupported/over-budget snapshots never create permission to edit an unverified neighbor. Native MEP system additions/modifications remain bookkeeping exceptions; unrelated physical/annotation changes do not.

## Required Windows/Revit verification

No .NET SDK, Autodesk assemblies or Revit host is available in the sandbox. C# syntax/static checks, artwork checks and browser regressions do **not** prove API compatibility, actual shortening/disconnection behavior or scheduling. Run `dotnet run --project tests/SmoothRoute.CoreTests`, build against the **actual Revit 2026 API**, and let the normal updater/installer stop on failures. Never bypass a failed test/build with SkipBuild.

On disposable project copies:

- Verify only native **straight pipes/ducts/conduits** enter action lists, including when wholly outside. Include curved pipes/conduits, flex/fabrication parts, trays, fittings/accessories/equipment, insulation and architectural objects; excluded items must never be targeted or recolored. Existing yellow overrides must not be cleared.
- Trim all three native run types, both endpoint orientations, sloped/vertical runs, round/rectangular/oval duct profiles, small fragments, exact-boundary/thickness-only contacts and hidden straights. Verify original element ID/type/level/profile, exact true scheduled remaining length, inside endpoint and open boundary. There must be no cloned second run, cap or automatic new fitting.
- Test connected end fittings/accessories and direct run-to-run connections. Only discarded-port links may open; retained-end and unrelated links, fitting positions/rotation/profiles/counts, material takeoffs and parameters must stay unchanged. Reproduce the prior fitting/elevation/opaque-added-element notifications: unsafe items should now be individually skipped with diagnostics, not blindly allowed or reported as successful cuts.
- Force a native warning, a read-only/worksharing failure, a moving/resizing neighbor, extra/reconnected ports, changed neighbor parameters, an insulation/annotation deletion cascade, an unreadable/over-budget snapshot and a third-party updater change. Verify rollback of that one straight and successful independent straights, honest result counts/reasons, no leftover partial pieces, and no leaked DocumentChanged handler. Regeneration failure or failed rollback must abort the whole invocation.
- Verify first-point snaps and exact Levels in opposite/rotated elevations, imperial/mm projects, project/shared offsets, tiled windows, negative monitor coordinates and 100/150/200% DPI. The live red line, final temporary preview and actual cut must coincide horizontally. Reject offscreen elevations and invalid/tilted views. Cancel every input/review stage and restore the original SketchPlane/graphics without artifacts.
- Undo/Redo once for a mixed success/skip invocation; repeat both floor boundaries, compare straight schedule counts/lengths and confirm fitting/accessory counts are **not** floor-filtered by this tool. Test no-op/all-skipped outcomes, large-model performance, save/reopen and retention of the unchanged production original.
