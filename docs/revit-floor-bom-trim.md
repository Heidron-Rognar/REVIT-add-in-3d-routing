# Simple line cutter — Split With Gap (Revit 2026)

**Branch-only experimental redo**, not merged into main. Native compilation and Revit-host testing are not available here. Test only on a disposable project copy. This replaces the previous whole-project/infinite-plane Floor BOM workflow on this branch.

## Use: two clicks, then back to the model

1. Open a **vertical elevation or section**. Zoom/pan before starting. Hide anything you do not want targeted, or temporarily isolate the desired runs.
2. Run **Add-Ins → SmoothRoute → Split With Gap**.
3. Click the **start** of the cutting line. Native endpoint/midpoint/intersection/nearest/point snaps are enabled. Watch Revit's snap indicator; a free point is still possible when no snap is acquired.
4. Move the mouse in **any direction** to extend the live red finite segment. The line is mapped in the view plane, and its actual segment is the target. **Click the endpoint to cut immediately.** A vertical stroke can cut horizontal projected runs; horizontal, vertical and diagonal centerline crossings all work. The first point's snapped depth is only used to place the cursor anchor, not to limit centerline direction.
5. On complete success, return directly to the model with both pieces of each cut selected. **One Undo** reverses the stroke. If a run was skipped, a report gives IDs/reasons, selectable **Full details**, and **Copy full report**. If there is no eligible crossing, a short message says nothing changed.

**Esc/right-click before the endpoint click cancels without cutting.** The temporary SketchPlane is rolled back before real edits. The viewport overlay freezes native navigation during the second-point step to keep screen/model mapping valid; cancel and reposition the view if necessary. No saved detail line, infinite dashed guide or permanent graphics override is created.

## Exactly what the stroke cuts

- Native **straight Pipe, Duct and Conduit** instances only (`OST_PipeCurves`, `OST_DuctCurves`, `OST_Conduit`, matching runtime class and straight `Line` location).
- Candidates come from the **active view**, never a whole-document collector. Explicit element/category hiding, invisible view filters and temporary hide/isolate are checked. Revit's view collector supplies phase/design-option/view display eligibility.
- A run qualifies only when its **projected centerline intersects the finite 2D stroke** at a unique point inside both segments. This is a real line/segment intersection, not bounding-box overlap: out-of-span centerline hits do not qualify. Horizontal, vertical and diagonal strokes can cut horizontal, vertical and sloped projected runs; reversed drawing and rotated elevations are supported. Parallel or overlapping projected lines have no unique cut point and are left unchanged.
- The crossing point must be inside the active crop polygon (including a nonrectangular crop) and the view's near/far depth bounds. A run partially visible elsewhere but crossing the line outside the crop/depth is excluded. Far depth is unrestricted only when the view's native far clipping is disabled.
- Multiple runs visible in projection at different allowed depths can all be cut. This is not a pixel-by-pixel occlusion or “frontmost object only” test. Use hide/isolate and section depth to control targets.
- **Moved/split crop regions are not supported**: use an unsplit elevation/section. 3D, plans, perspective, detail and tilted sections are not input views.

Runs with no unique projected segment intersection (including parallel/overlapping projections), out of span, hidden, cropped or beyond clipping remain untouched. Crossing only the physical thickness is not enough. The scope is rechecked before each native split.

## Result: two pieces, centered 1 mm gap

Both original outer pieces remain, with an empty **1 mm interval along the run's centerline**, centered on the stroke crossing. Each new inner endpoint is 0.5 mm from the crossing along the run. A sloped run therefore does **not** necessarily have a 1 mm vertical opening.

The original ID remains on one piece; the other receives a new native run ID. Both new inner ends stay open; original outer endpoints, connector frames, profiles and physical connections must remain. No cap, union, bridge or fitting is created. Each successful split adds one native straight instance and reduces combined centerline length by 1 mm. No unwanted side is automatically deleted, and this is not an automatic floor-filtered BOM.

Fittings, accessories, equipment, trays, curved/flex/fabrication parts, insulation/lining, architecture, links, datums/grids/levels/bubbles, annotations and types are **not** cutting targets. No yellow overrides are applied or cleared. Pinned/group/assembly/design-option/tapped runs, endpoint contacts, and gaps leaving pieces below 1.01 × Revit's short-curve tolerance are skipped. The tool never shifts the gap center or silently widens it.

## Native implementation and safety

Pipe/duct runs use native `PlumbingUtils.BreakCurve` / `MechanicalUtils.BreakCurve`, followed by a half-gap adjustment of the two inner ends. Conduits use one native copy and a verified far-outer-port handoff because Revit has no conduit `BreakCurve`. No tiny 1 mm middle segment is modeled/deleted.

Each run has its own transaction and rollback-capable group inside one outer Undo group. Before and after commit, verify both pieces, native type/level/system type/profile, original outer connector frames/links, expected endpoint lengths, combined length minus 1 mm and two open inner ends. Connected fitting/neighbor snapshots preserve native type, geometry, material takeoffs, raw parameters and all links except the exact outer port's owner-ID handoff to the new piece.

The existing conservative native-change audit remains: simplifying the drawing workflow is **not** a bypass for unexpected physical changes. It permits one added native straight, MEP system bookkeeping and only evidence-verified nonphysical new-run dependents. An unnamed `Autodesk.Revit.DB.Element` alone is never enough: acceptance requires no geometry/bounds/materials/placement/view/type/category/name/own dependents, a matching nonphysical dependent parameter schema on the original run before edits, dependency on the new run, and no dependency on another retained run/neighbor. Incomplete evidence fails closed. Native warnings and ordinary failures roll back that run and report a skip; regeneration/cancellation/rollback failures abort the whole stroke. The earlier opaque-element duct issue is **not proven resolved** by this UI/scope redo.

Limits remain 100,000 active-view candidate instances, 2,048 neighbor states/dependent IDs per root, 50,000 neighbor/dependency steps, eight opaque candidate additions and bounded geometry/parameter snapshots. No partial scan is approved. Full details explain failed evidence; successful cuts with verified auxiliary dependents can be inspected via native IDs and Undo. `SmoothRoute.FloorBomTrim` remains the ribbon command ID for shortcut compatibility.

## Try this branch without updating main

Download [this branch's source ZIP](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/arena/3976ee1c-revit-add-in-3d-routing.zip), extract it, close Revit, open PowerShell at the extracted root and run:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\Install-Revit.ps1 -RevitInstallDir 'C:\Program Files\Autodesk\Revit 2026'
```

Use the actual Revit 2026 directory and the x64 .NET 8 SDK. Do not use `-SkipBuild` to bypass failures. The installed updater still follows **main**, so running it can replace this branch preview with main's published behavior. No new main merge is part of this redo.

## Mandatory Windows / Revit tests

Browser/icon/syntax checks do not substitute for `dotnet run --project tests/SmoothRoute.CoreTests`, a build against the actual Revit 2026 API and disposable-copy host testing:

- Two-click input in opposite/rotated elevations, native edge/level snaps, strokes in all directions, horizontal/vertical/diagonal projected run crossings, reverse strokes, imperial/mm projects, shared/project offsets, tiled windows, negative monitors and 100/150/200% DPI. The live segment and actual crossing centers must agree. Esc at every input stage must restore the original work plane without artifacts. No review or success dialog should interrupt a valid stroke.
- Straight pipe/duct/conduit vertical/sloped runs in both orientations; round/rectangular/oval duct profiles; free/connected outer ends; direct run-to-run and one fitting attached to both ends. Confirm two native pieces, exactly 1 mm along-run open gap, preserved type/level/system type/profile/metadata and outer connections, selection of both pieces and one Undo/Redo.
- Finite-span exclusion on both sides, thickness-only overlaps, coplanar/parallel runs, endpoint contacts, short remnants, hidden elements/categories/filters, temporary hide/isolate, phases, foreground/background view depth, far clip on/off, rectangular/nonrectangular crops and partially cropped runs whose crossing is off-crop. Reject moved/split crops and invalid views; never fall back to project-wide cutting. Multiple view-visible projected overlaps inside depth can all qualify; no pixel-occlusion guarantee is made.
- Excluded fittings/accessories/equipment, curves/flex/fabrication, trays, insulation, architecture, datums/grids/bubbles and annotations remain unchanged. Test native warnings, dependent copies, changed neighbors, unknown additions, read-only/worksharing failures and third-party updaters: skips must leave no partial split/copy. Test mixed success/skip and all-skipped reports, untruncated diagnostics, save/reopen and the unchanged production original. Verify the existing opaque-dependent audit separately rather than assuming drawing simplification fixes it.
