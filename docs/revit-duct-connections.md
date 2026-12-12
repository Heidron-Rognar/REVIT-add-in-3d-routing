# Existing duct connections — experimental Revit 2026 update

Use **Add-Ins → SmoothRoute → 3D Routing** in an orthographic 3D view. The existing open-end and tee choices now accept **native straight pipes or round/rectangular HVAC ducts**. Pipe routing and the original Create Route / Extend Pipe pad commands remain available; Extend Pipe remains pipe-only.

For the newer **finish-on-existing** workflow and real duct takeoffs without restarting a draft, see [destination snapping](revit-destination-snapping.md). Interior duct starts are tees, not takeoffs.

## Duct workflow

- **Connect to an open pipe / duct end**: pick near the desired free duct endpoint. An occupied or ambiguous end is rejected. Continue straight or turn 45°/90° (elbow). Use [Duct size → Apply size](revit-viewport.md#change-size-while-routing) for a different diameter or W/H on the new route; that requires a straight first segment and a compatible same-profile transition family.
- **Branch along a duct — 90° tee**: pick inside a straight duct, away from either end. (Native pipe mains also accept a 45° wye/lateral; ducts do not.) The anchor is projected onto the true centreline. The first segment must be perpendicular to the main. The split and tee happen only on Create.
- Source duct type, HVAC system type, reference level and initial diameter or width/height are inherited; rectangular width-axis orientation is transported through bends and checked against fitting ports. Source duct rotation is never used to make a fitting fit.
- Tab changes principal planes; Tab then Space selects diagonal planes. Hold Space for native navigation. Create/Enter commits only clicked points, without review. Cancel/preview/point undo do not change the source.
- Source connections, any split, route segments and fittings share one transaction. Validation/fitting failures roll everything back. One Revit Undo removes a successful route and restores the original source.

## Scope and prerequisites

Configure same-size union, 45°/90° elbow and tee families/routing rules for the source duct type and dimensions. Unsupported families, fitting take-off lengths and rectangular branch orientations can still cause Revit to reject a route; the conservative endpoint exclusion of max(100 mm, twice the largest cross-section dimension, short-curve tolerance) is not a fitting-clearance guarantee. Start with long segments.

Existing sources must be editable, unpinned, ungrouped native straight two-end ducts, without intermediate taps. No existing oval/flex/fabrication/linked duct, fitting-body branch, reducing tee, profile-changing transition, wye, cross, occupied fitting replacement or automatic proximity-based far-end connection is included. Standalone oval ducts remain available where the project's content supports them.

The wireframe is a **nominal circular guide**, using the largest rectangular dimension; it is not the actual rectangular envelope, fitting preview or clash/clearance check.

## Custom rectangular elbows and connector frames

The source-first 600 × 500 mm duct workflow was reported rolling back in `DuctConnection.CheckProfile` after Revit returned a fitting. The old check compared a fitting's local W/H labels directly with the source duct and required fitting X to align with duct X. This can reject a physically equivalent custom elbow port reporting 500 × 600 mm with its local X/Y axes exchanged. The screenshot alone does not establish that this is the actual family's convention.

This branch now compares each connected fitting port with the actual duct port in world coordinates. It accepts either matching W/H and corresponding parallel axes, or exchanged W/H and exchanged parallel axes (axis signs may reverse). It does **not** accept exchanged dimensions alone, an opening in another plane, a 45° twist, an unintended reducer or a changed native duct size/roll. Native duct type/system/level, canonical W/H and transported width-axis guards remain strict. Source joins, later route fittings and finish joins/takeoffs use the physical-opening comparison. Round-duct comparisons and pipe/conduit workflows remain size based.

On a mismatch, the full report now includes expected native dimensions and/or both actual ports' owner IDs/names, shapes, domains, W/H in mm and world X/Y axes instead of only a generic profile error. Use those values to distinguish a label/frame convention from a genuine custom-family size/connector problem. This does not modify the custom family or its routing preferences and does not guarantee arbitrary custom content works.

Native compilation and verification with the reported family are still required. In addition to the tests below, test a standard elbow, a custom unequal-W/H elbow with exchanged local axes, a falsely swapped opening, a reducer and vertical/rolled bends; only physically matching openings may commit. The complete route must roll back for every rejected fitting.

## Mandatory Windows/Revit checks

This workspace cannot run .NET or Revit. C# syntax/static checks and browser tests do **not** prove the native build or duct fitting behavior. Run the installer (which runs the core tests and build), then test in a disposable project copy before replacing production workflows:

1. Round duct: extend each free end straight and in both horizontal/vertical 90° directions. Inspect actual diameter, type, system, level and physical union/elbow connections. Confirm Create real ducts is the action label.
2. Rectangular **unequal W/H** duct: repeat for horizontal, vertical and rolled source ducts. Inspect width/height and roll at every fitting; add multiple bends/riser segments. Native duct W/H swaps or twisted sources are failures. A custom fitting may report exchanged local W/H only when its exchanged world X/Y axes prove the exact same physical opening.
3. Tee: use round and unequal W/H rectangular mains with **both original outer ends connected**. Branch to both sides and vertically. Confirm three physical tee connections, no reducer, main centreline unchanged, original outer endpoint positions and neighbors intact. Test reversed endpoint directions and rotated/rolled mains.
4. Inspect each successful route, Undo once and verify the original unsplit duct/outer connections are restored. Save/reopen a successful route to confirm native elements persist.
5. Before Create: Cancel, Esc and point undo must leave no split/fitting/route. Attempt occupied ends, oval/flex/fabrication/linked ducts, pinned/grouped ducts, taps, near-end picks, nearly end-on view picks, nonperpendicular tee starts and angled duct-end starts; reject safely.
6. Deliberately remove an applicable tee/elbow/union rule or use insufficient fitting space. Also fail a **later route elbow after the tee was placed**. Compare the entire model before/after: no residual split, moved/trimmed source, orphan fitting or partial route is allowed.
7. Change source geometry, dimensions, type, system, level, roll or outer neighbors while a draft is active, then Create. Reject the stale snapshot without changes. Check worksharing/editability failure rollback as applicable.
8. Regression-test pipe open ends and mid-run tees, standalone pipe/round/rectangular/oval ducts, original pad/XYZ/horizontal commands, navigation/Tab controls and the browser lab. No new source picker should appear for a standalone route.

If Revit rejects an unsupported rectangular tee orientation or its content cannot keep matching dimensions, report the error and keep the safe rollback; do not replace the tee with a reducer/tap or rotate the existing main.
