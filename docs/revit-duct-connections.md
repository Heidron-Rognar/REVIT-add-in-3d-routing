# Existing duct connections — experimental Revit 2026 update

Use **Add-Ins → SmoothRoute → 3D Routing** in an orthographic 3D view. The existing open-end and tee choices now accept **native straight pipes or round/rectangular HVAC ducts**. Pipe routing and the original Create Route / Extend Pipe pad commands remain available; Extend Pipe remains pipe-only.

For the newer **finish-on-existing** workflow and real duct takeoffs without restarting a draft, see [destination snapping](revit-destination-snapping.md). The source-first modes described below remain union/elbow/tee modes, not source takeoffs.

## Duct workflow

- **Connect to an open pipe / duct end**: pick near the desired free duct endpoint. An occupied or ambiguous end is rejected. The first segment must continue straight (union) or turn 90° (elbow), not reverse or make an angled transition.
- **Branch along a pipe / duct — 90° tee**: pick inside a straight duct, away from either end. The anchor is projected onto the true centreline. The first segment must be perpendicular to the main. The split and tee happen only on Create.
- Source duct type, HVAC system type, reference level and diameter or width/height are inherited; rectangular width-axis orientation is transported through bends and checked against fitting ports. Source duct rotation is never used to make a fitting fit.
- Tab changes principal planes; Tab then Space selects diagonal planes. Hold Space for native navigation. Create/Enter commits only clicked points, without review. Cancel/preview/point undo do not change the source.
- Source connections, any split, route segments and fittings share one transaction. Validation/fitting failures roll everything back. One Revit Undo removes a successful route and restores the original source.

## Scope and prerequisites

Configure same-size union, 90° elbow and tee families/routing rules for the source duct type and dimensions. Unsupported families, fitting take-off lengths and rectangular branch orientations can still cause Revit to reject a route; the conservative endpoint exclusion of max(100 mm, twice the largest cross-section dimension, short-curve tolerance) is not a fitting-clearance guarantee. Start with long segments.

Existing sources must be editable, unpinned, ungrouped native straight two-end ducts, without intermediate taps. No existing oval/flex/fabrication/linked duct, fitting-body branch, reducer, transition, wye, cross, occupied fitting replacement or automatic proximity-based far-end connection is included. Standalone oval ducts remain available where the project's content supports them.

The wireframe is a **nominal circular guide**, using the largest rectangular dimension; it is not the actual rectangular envelope, fitting preview or clash/clearance check.

## Mandatory Windows/Revit checks

This workspace cannot run .NET or Revit. C# syntax/static checks and browser tests do **not** prove the native build or duct fitting behavior. Run the installer (which runs the core tests and build), then test in a disposable project copy before replacing production workflows:

1. Round duct: extend each free end straight and in both horizontal/vertical 90° directions. Inspect actual diameter, type, system, level and physical union/elbow connections. Confirm Create real ducts is the action label.
2. Rectangular **unequal W/H** duct: repeat for horizontal, vertical and rolled source ducts. Inspect width/height and roll at every fitting; add multiple bends/riser segments. A width/height swap or twisted source is a failure, not acceptable fitting adaptation.
3. Tee: use round and unequal W/H rectangular mains with **both original outer ends connected**. Branch to both sides and vertically. Confirm three physical tee connections, no reducer, main centreline unchanged, original outer endpoint positions and neighbors intact. Test reversed endpoint directions and rotated/rolled mains.
4. Inspect each successful route, Undo once and verify the original unsplit duct/outer connections are restored. Save/reopen a successful route to confirm native elements persist.
5. Before Create: Cancel, Esc and point undo must leave no split/fitting/route. Attempt occupied ends, oval/flex/fabrication/linked ducts, pinned/grouped ducts, taps, near-end picks, nearly end-on view picks, nonperpendicular tee starts and angled duct-end starts; reject safely.
6. Deliberately remove an applicable tee/elbow/union rule or use insufficient fitting space. Also fail a **later route elbow after the tee was placed**. Compare the entire model before/after: no residual split, moved/trimmed source, orphan fitting or partial route is allowed.
7. Change source geometry, dimensions, type, system, level, roll or outer neighbors while a draft is active, then Create. Reject the stale snapshot without changes. Check worksharing/editability failure rollback as applicable.
8. Regression-test pipe open ends and mid-run tees, standalone pipe/round/rectangular/oval ducts, original pad/XYZ/horizontal commands, navigation/Tab controls and the browser lab. No new source picker should appear for a standalone route.

If Revit rejects an unsupported rectangular tee orientation or its content cannot keep matching dimensions, report the error and keep the safe rollback; do not replace the tee with a reducer/tap or rotate the existing main.
