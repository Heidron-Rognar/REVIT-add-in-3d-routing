# Split With Gap — 1 mm, keep BOTH sides (Revit 2026)

**Experimental: not compiled against Revit 2026 or tested in a Revit host here.** This replaces the former Floor BOM Trim shorten/delete workflow. Use only a **separate disposable BOM project copy**, never a production/coordination model. Native builds and in-host checks below are still mandatory.

## Exact result

For each supported straight native **Pipe, Duct or Conduit** whose centerline crosses the drawn elevation, retain **two pieces**, with an empty **1 mm interval along the centerline**, centered on the crossing. On a vertical run, the gap is 0.5 mm above and below the line. On a sloped run, it is 0.5 mm each way **along the run**, not a 1 mm vertical opening.

- **Keep BOTH outer pieces.** The original ID remains on one piece; the other gets a new native run ID. Results report both IDs.
- Original outer endpoints, connector profiles/frames and existing physical connections must stay. The two new inner ends are **open**. No cap, bridge or fitting is added.
- No above/below keep-side prompt, no deletion of wholly above/below runs and no automatic floor-only BOM. Delete/filter unwanted sides separately afterward.
- Each successful split increases native straight instance count by one and reduces the combined centerline length by **1 mm**. Do not assume the total scheduled count/length stays unchanged.
- If the exact gap cannot be safely retained, **skip/report that run**, never silently widen it.

## Scope and exclusions

Only editable native Pipe/Duct/Conduit instances with a straight `Line` location can be split. The collector admits only `OST_PipeCurves`, `OST_DuctCurves` and `OST_Conduit`; the reader and mutation path also verify runtime class and line geometry. Only runs with exactly two end connectors are eligible. Pinned, group/assembly, design-option or tapped/interior-connector runs are skipped.

**Excluded from edits, deletion and recoloring:** fittings, accessories, equipment, terminals/fixtures, cable trays, curved/flex/fabrication runs, insulation/lining, generic models, walls/floors/structure, links/imports, groups/assemblies, datums, grids/levels/bubbles, annotations, views and element types. A reference Level/edge used as input does not become an edit target. There is **no yellow graphics pass**; existing overrides are neither applied nor cleared.

A crossing of the solid's thickness alone does not cause a split: the **centerline** must cross. Runs wholly on either side stay unchanged, regardless of bounds. Horizontal runs away from the plane stay unchanged; a run lying in the plane is listed as skipped because there is no unique crossing. Endpoint contacts and gaps that would consume an outer endpoint or leave a piece shorter than 1.01 × Revit's short-curve tolerance are skipped, without shifting the gap center.

The 1 mm gap is **empty space**, not a modeled 1 mm middle segment. No tiny middle curve is created. Native Revit constraints may still reject a 1 mm opening; an unsafe split is rolled back, not increased to a larger width.

## Drawing and snapping

Use a **straight vertical elevation or section**, not 3D/plan/detail/perspective/tilted-section input.

1. Save/open a separate BOM copy; finish active SmoothRoute routing/label sessions. **Zoom/pan before starting.**
2. Run **Add-Ins → SmoothRoute → Split With Gap**. The existing `SmoothRoute.FloorBomTrim` command ID is retained for shortcut compatibility.
3. Choose **Snap to model edge / point** (native endpoint, midpoint, intersection, nearest and point snaps) or **Pick an exact reference Level** and select its native line/bubble. Revit's point picker can accept free points when no snap is acquired; watch the snap indicator. Level input uses `Level.ProjectElevation`, not displayed shared-coordinate text.
4. After the first point/Level, a **live red horizontal line** follows the mouse, with a cyan anchor and mm span. Vertical pointer motion cannot change the first elevation. Click to finish the span. In Level mode, the anchor starts at the viewport center at the chosen exact elevation, which must be onscreen.
5. The viewport overlay freezes native pan/zoom during this span-only step to preserve its camera snapshot. Esc/right-click cancels; reposition the native view and restart if needed. Mouse/key/paint callbacks make no Revit API calls; no hooks or synthetic inputs are installed.
6. Review **Split with 1 mm gap · keep both / Skip — leave unchanged**, acknowledge the separate BOM copy, then **Split with 1 mm gap · keep both**. There is **no keep-side choice**.
7. Inspect **Split with 1 mm gap / Skipped — unchanged** results. Use **Copy full report** to copy complete IDs/reasons without clipped columns, or select a row to read/copy its wrapped **Full details** text. Grid **Ctrl+C** is also supported. A skipped straight remains unchanged, not partly split.
8. Verify both pieces, centerline gap, original outer connections and schedules before saving. One **Undo** reverses all successful splits in this invocation. Repeat at another elevation if needed; manually delete/filter unwanted pieces only after review.

**The line represents an infinite horizontal gap-center plane across the whole active document**, including hidden/cropped eligible straights in other views/phases. Visible span, view crop/far clip and 3D section boxes are not fences/depth limits. The dashed guide represents this full plane. The temporary input work plane and preview line are rolled back before model edits. Cancel before Apply leaves no split or saved preview/work plane.

## Native splitting and fitting protection

- **Pipe / Duct:** use native `PlumbingUtils.BreakCurve` / `MechanicalUtils.BreakCurve` at the crossing, identify the two pieces by their original outer endpoints, release only any direct connection between the new inner ports, then move these inner ends by 0.5 mm each along the original run. No middle segment is created/deleted.
- **Conduit:** Revit has no corresponding conduit `BreakCurve`. Copy exactly one native conduit to retain instance metadata, reject dependent copies or unexpected copied connections, disconnect only the original far outer port, shorten the original and copied centerlines to the gap endpoints, and reconnect the same far neighbor ports to the copied outer end. Any auto-created fitting or extra object fails the audit.
- Before/after commit checks require both native pieces, unchanged type/level/system type/profile, original outer connector position/frame, correct endpoint lengths, exact combined length minus 1 mm, and two open inner ends 1 mm apart.
- Connected fitting/accessory/neighbor snapshots must preserve their native class/type, geometry, placement, material/paint takeoffs, raw parameters and all physical links. The **only** accepted connection change is a specific geometric outer-port pair now referencing the new piece's owner ID. It is not a whole-run ID remap: when one fitting meets both ends of the old run, only the correct far port can change owner. No original outer link may simply disappear.

Network calculations, read-only neighbor parameters, insulation/lining, tags, constraints or third-party updaters can make a split fail. Conservative skip results are intentional: no category-wide fitting exemption or blanket “ignore unexpected IDs” switch is used. Fittings/accessories remain even outside the floor; their quantities still require separate filtering/manual handling.

## Per-run rollback and one Undo

Each proposed split runs in a native transaction inside its own rollback-capable transaction group:

1. Capture directly connected neighbors and both original outer connections.
2. Create exactly one additional native run and the two retained line segments using the appropriate path above.
3. Check both pieces, profiles, endpoints, gap and original outer links before **and after** commit/regeneration.
4. Audit committed model changes. Only the original run may be directly modified and exactly the returned second native run may be added. **No deletion is allowed.** Unexpected physical/dependent copies, unknown additions, model/annotation changes and changed neighbors fail the check. MEP system additions/modifications are bookkeeping exceptions; system deletions are not waived. A narrowly verified nonphysical new-run dependent can also pass the evidence check below.
5. Normal edit, audit or native-warning failures roll back **that run only** and report a skip, then process other independent runs against the current verified document state. The next run never inherits permissions from an earlier one.

### Unnamed / uncategorized native additions

A reported Revit 2026 duct split reached the final audit but added an unnamed, uncategorized object with runtime class `Autodesk.Revit.DB.Element` and no owner view. That identity **alone does not prove it is harmless**. The audit now captures the original run's dependent evidence **before** editing, then checks opaque additions after commit without writing to or deleting them.

An exception requires **all** of these facts:

- Added by this split, exactly the bare `Element` class, no category/name/native type, no view owner or view-specific presentation.
- No location, pin, group, assembly or design option; no model bounds, fine geometry (including non-visible geometry), materials or own dependents.
- Revit reports it as a dependent of the **one newly added supported native straight**, and not a dependent of the original run or any tracked retained neighbor.
- The original run already had a nonphysical dependent with the same parameter schema before splitting. This compares parameter IDs/storage kinds/read-only flags, not owner-ID-valued contents. It does not waive any raw-parameter check on a retained fitting or neighbor.
- Every read succeeds within budget. No fallback permits a bare/uncategorized object merely because the dependency check failed.

At most eight candidate opaque additions and 2,048 dependent IDs per root are considered; retained-root dependency iteration has a 50,000-step budget. The result records accepted auxiliary IDs and their new-run IDs. Failed checks include source-schema and new/retained-root dependency evidence in the full report. This is a compatibility path for **verified nonphysical dependents**, not identification or whitelisting of all generic Revit elements. Whether the reported objects meet it still requires another in-host run.

Successful checks are assimilated into **one outer Undo group**. Regeneration failure, explicit cancellation or inability to verify rollback aborts/rolls back the whole invocation. All-skipped outcomes are reported as no splits, not successful model cuts.

Snapshots are bounded, conservative checks, not native geometry certification. Canonical fine face/mesh triangles, tessellated curves, placement and connector frames use **0.0000001 internal feet** precision (about 0.00003 mm); parameter values are raw. At most 2,048 neighbor states and 50,000 neighbor-iteration steps are tracked per run. Each state has 120,000 geometry-token, 30,000 triangles-per-face/mesh, 16 nesting, 1,024 connector and 4,096 link/parameter budgets. Missing/unsupported/over-budget snapshots never grant permission to change an unverified neighbor. The collector stops at **100,000 instances** in the three categories rather than approving a partial plan. Reviewed IDs/actions/Z bounds are re-read after temporary-input cleanup before Apply.

## Required Windows / Revit verification

There is no .NET SDK, Autodesk API assemblies or Revit host in this sandbox. C# syntax/static checks, browser regressions and icon checks do **not** prove native API compatibility, actual splitting/connection behavior or schedules. Run `dotnet run --project tests/SmoothRoute.CoreTests`, build against the **actual Revit 2026 API**, and let the normal updater/installer stop on failures. Never bypass a test/build failure with SkipBuild.

On disposable project copies:

- Split vertical/sloped straight pipes, ducts and conduits in both endpoint orientations, including round/rectangular/oval duct profiles and hidden runs. Confirm both native pieces exist, one retains the original ID, the other is new, type/level/system type/profile/instance metadata remain correct, and total true centerline length is old length minus 1 mm. Measure along the sloped run, not vertically. Confirm no third segment, union, cap or bridge.
- Verify both original outer endpoints/frames and their exact neighbor connector IDs remain. Test free ends, fittings/accessories, direct run-to-run connections, and one fitting connected to both old ends. Neither inner end may connect to anything. Fitting geometry, rotation, profiles, counts, material takeoffs and raw parameters must remain unchanged.
- Test the 1 mm opening specifically with Revit's connection tolerances and regeneration, save/reopen, Undo/Redo. If Revit rejoins, alters, refuses or widens it, the run must skip/roll back instead of reporting success. Near-endpoint and too-short cases must skip, never erase a side or shift the gap.
- Wholly above/below straights, thickness-only intersections, coplanar runs, curved/flex/fabrication runs, trays, all fittings/accessories/equipment, insulation, architecture, datums/grids/bubbles and annotations must never be deleted or recolored. Existing yellow overrides must stay. Pinned/grouped/design-option/tapped runs skip.
- Reproduce the unnamed/uncategorized bare-Element duct addition. Confirm an auxiliary passes only when every original-schema/nonphysical/new-run-dependency fact is true, and is listed with its owning run ID. Reject an unrelated opaque addition, one also dependent on an existing neighbor, geometry-bearing elements, missing source-schema matches and incomplete/over-budget evidence. Confirm both the full-details box and Copy full report expose untruncated reasons.
- Force warnings, worksharing/read-only failures, dependent insulation/tag copies, changed neighbor geometry/parameters, unexpected extra/missing links, unreadable/over-budget snapshots and third-party updater additions. Verify per-run rollback leaves no partial copy/gap, independent safe runs can complete, both IDs/skip reasons are truthful and no DocumentChanged handler leaks. Regeneration/rollback failure must abort everything.
- Verify native snaps and exact Levels in opposite/rotated elevations, imperial/mm projects, project/shared offsets, tiled windows, negative monitor coordinates and 100/150/200% DPI. Live line, temporary preview and gap center must coincide horizontally. Reject offscreen elevations/invalid tilted views. Cancel every stage and restore original SketchPlane/graphics without artifacts.
- Test repeated elevations, mixed success/skip and all-skipped runs, large models, one Undo per invocation and the unchanged production original. Compare schedules: both outer pieces remain, count increases per split and centerline length decreases by 1 mm. No automatic floor-side deletion/filtering is implied.
