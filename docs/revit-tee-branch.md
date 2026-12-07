# Experimental 3D Routing — mid-pipe tee branch

**Current behavior:** this guide describes the **Tee** preference path. The shared interior branch command now reads the main Pipe Type’s **Tee/Tap** preference automatically; for **Tap**, see [pipe taps](revit-pipe-taps.md) (no split, equal/smaller branch). The tee path remains same-size. A preference change during a draft requires repicking.

**Status:** the user reported the previous tee workflow working in Revit. The dialog-free Smart start entry point still requires a host test. Continue testing in a disposable project copy with matching tee families/routing rules. The original open-end source remains a separate mode; neither mode silently substitutes for the other.

## Use

1. Open an editable project in an orthographic 3D view. Cancel any active viewport draft before selecting a different source.
2. Click **Add-Ins → SmoothRoute → 3D Routing**. There is no start dialog: clicking the pipe's interior is the branch (smart start). The button's arrow → **Branch 90°** forces branch mode; **New Route** and **Open End** cover the other starts.
3. In branch mode (main Pipe Type set to Tee) click the desired position **along a native straight pipe**, not on an elbow, valve, link, duct or other part. Clicks within the end clearance connect to the end instead, so pick the interior. Both main-pipe ends may already be connected. Existing intermediate taps/extra connectors are rejected.
4. The picked position is projected onto the source's true 3D centreline using the view-plane pick fraction. It inherits actual Z, type, system, level and diameter. It does not use a native work plane or flatten a sloped pipe to the view elevation. End-on/ambiguous projections are rejected: orbit first to see the pipe's length.
5. The HUD identifies **MID-PIPE TEE**. Route the **first segment perpendicular (90°)** to the selected pipe. Inline, reversing and non-perpendicular/wye starts show an invalid candidate and cannot be accepted. For an X-directed main, use a Y or Z branch. For a rotated/sloped main, choose an actually perpendicular direction/plane. Later route segments can turn as usual.
6. Tab still cycles XY/XZ/YZ, Tab+Space cycles 45° planes and Space alone temporarily releases navigation. The branch anchor cannot be removed/repositioned using Undo point; cancel and repick to change its location.
7. **Create** immediately creates the branch, splits the main and inserts a tee in one transaction. There is no second confirmation, matching the other viewport workflows. No split, pipe or fitting exists merely to preview.
8. Inspect physical connections, both original outer ends and system/size. **Undo once** restores the unsplit original main and removes the branch/tee. Cancel before Create leaves the main untouched.

A 45°-oriented branch can still be a 90° tee relative to a differently oriented main; validation uses the actual 3D vector dot product, not a world-axis name. Initial scope is a **same-type, same-system, same-diameter, 90° tee**, not a reducing/wye/tap/cross branch. For the separate finish-from-a-running-route workflow and true duct takeoffs, see [destination snapping](revit-destination-snapping.md).

## Guardrails and fitting requirements

- The source must be an editable, unpinned, ungrouped native `Pipe` with a straight `LocationCurve`, two round piping end connectors, a reference level and a piping system type. Pipes with existing intermediate tap connectors are rejected conservatively.
- The selected point must be interior, at least **max(100 mm, 2 × source diameter, Revit short-curve tolerance × 1.01)** from either end. Pipes too short for this guard are rejected. This is only a conservative initial pick guard, **not a clearance solver or a guarantee the family will fit**.
- The source type needs a compatible **tee/junction routing preference** and loaded same-size tee family. Short adjacent branches/runs, unsupported orientations, sizes or project rules can still fail.
- Source geometry, both outer endpoint positions and their physical peer owner/connector identities, type, system, level and diameter are snapshotted at selection. Navigation/preview revalidates the source. Changing it while the draft is released invalidates the session rather than applying a stale split.
- At Create, validation runs again before any transaction. The shared builder opens the only transaction; `MidPipeConnection.Join` uses `PlumbingUtils.BreakCurve`, reacquires free connectors after regeneration, then calls `NewTeeFitting(main1, main2, branch)`.
- Verification requires exactly three distinct pipe owners physically connected through the tee, both main pieces and the branch retaining the requested metadata/size, both original outer endpoints/neighbors preserved and the two main runs remaining on the original centreline. It runs immediately after tee creation **and again after subsequent route elbows**.
- Any split/fitting/verification/commit error rolls back **all** route elements, split pieces, tee and source edits. The draft can be retried if the restored source still matches its snapshot; stale source detection cancels it safely. The transient split ID is reset before a retry. No live connectors are stored across regeneration.
- Tee shape/clearance is not previewed; visible line/tube guides are schematic. No collision checking, automatic reducing, source resizing, changing existing fittings, equipment/duct branches, or automatic far-end connection is implemented.
- Existing **Extend Pipe** pad/XYZ/horizontal command remains **open-end only**. Mid-pipe tees are selected explicitly in **3D Routing**. The browser is unchanged and does not simulate/validate this Revit split operation.

## Files

`IRouteSource.cs` is the shared property/validation/join boundary. `ExistingPipeConnection` adapts the original open-end behavior unchanged. `MidPipeConnection` owns the interior snapshot, split/tee and verification. `BranchGeometry.cs` provides pure pick projection/perpendicular validation, linked into the console tests and viewport draft validation. The shared `RouteBuilder` retains the sole creation transaction.

## Required Windows/Revit smoke tests (not yet executed)

1. Build with Revit 2026 DLLs and run all core tests, including tee pick projection/guards, 90° validation and atomic draft acceptance. Confirm either 3D Routing mode is selectable, and closing/cancelling the mode dialog/picker changes nothing.
2. Test an elevated 10 m straight main with both ends open, then one/both ends connected to existing fittings. Pick an interior position, accept a long perpendicular branch and Create. Inspect two main segments, a real 3-way tee and connected branch; both original far-end positions and physical neighbor identities must remain unchanged.
3. Test X/Y, rotated horizontal, vertical and sloped mains where fitting rules support the chosen orientation. View-plane picking must preserve the correct centreline fraction/elevation rather than the surface click's arbitrary Z. Reject near-end, outside-segment, too-short and near-end-on picks before starting a draft.
4. Try first segments along either main direction, a 45° wye and a zero/short segment. They must be red/rejected without changing accepted points. A perpendicular start followed by later bends should remain allowed. Undo point must not remove the tee anchor.
4. Before Create, cancel via Esc/panel, close/switch source view/document, deactivate/resume, hold Space to pan/orbit, and save/reopen a project copy after cancellation. The main must remain unsplit, with no preview/model artifacts.
5. Remove/misconfigure tee routing rules or use an unsupported size/orientation/insufficient clearance. Creation must fail with a clear reason and restore the original main, metadata, both far-end connections and element counts. No extra split piece or unconnected new branch may remain.
6. Force a **later branch elbow** failure after the initial tee succeeds. The entire tee/split/source edit must roll back, not only the later segments. Retry a valid draft afterward; no stale split IDs or connectors may be reused.
7. After successful creation, **Undo once** must restore the original unsplit pipe and original external neighbors while removing all new main pieces/tee/branch elements. Redo and inspect actual connections again.
8. While input is released, move, resize, retype, repin, change system/level, delete, split or reconnect either outer end of the source. Resume/Create must reject the stale source without touching unrelated changes. Test an uneditable workshared source: failure must leave no partial transaction edits.
9. Reject links, fittings/valves/elbows, flex/curved pipes, groups, pinned pipes and existing intermediate taps. Never silently choose another pipe/end or replace a fitting.
10. Regression-test **3D Routing ▾ → Open End** straight/turning/negative-end extension, standalone **3D Routing ▾ → New Route** pipe/duct, and original Create Route/Extend Pipe pad/XYZ workflows. Endpoint metadata/connection verification, native navigation, Tab shortcuts and confirmation behavior must remain unchanged.
