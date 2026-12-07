# Nearby connection guides — dashed snapping preview

**Experimental Revit 2026 source update.** Native compilation, display/input behavior and fitting placement cannot be tested in this workspace. Start with a disposable project copy after the installer/core tests/build succeed.

## Easier target selection

1. Start any **3D Routing** draft and accept its start point. **Nearby connection guides** is enabled by default.
2. Move the cursor near an existing **same-category** pipe, duct or conduit. You do not have to hit its surface precisely. Source elements are excluded to prevent snapping back onto the very same source.
3. Watch for:
   - A **green dashed line**, target main highlight and ring at a usable snap point.
   - An **amber dashed line/ring** with a **BLOCKED** reason if it is near but incompatible, occupied, too near an end, not aligned for a branch, stale, etc.
   - A target label containing **PIPE / DUCT / CONDUIT and element ID**, endpoint/interior branch mode, actual **3D cursor gap in mm**, final leg length and the intended fitting mode.
4. If several candidates are near/overlapping, click **Next target** to cycle them. It can cycle different endpoints/branch points on the same element too. Tab still switches working planes; it is not reassigned to target cycling.
5. Click **Use highlighted snap** to add that exact final point and lock the destination in the draft. This validates the displayed snapshot again, then reacquires that same element/point. Moving, deleting or changing the target cannot silently redirect the snap to a different element.
6. Inspect the locked route and click **Create / Enter** to make the real connection. **Backspace** removes the locked finish and lets you keep drawing.

Moving the mouse from the drawing area onto these buttons retains the last highlighted candidate, so you can click it. Cycling stays pinned until you move more than 12 screen pixels from the last hover position; point, plane, grid/Ortho changes, navigation or turning guides off clear the old guide.

**Ordinary route clicks still add ordinary grid/Ortho points. They do not make a physical connection.** Seeing a guide or pressing Create without first using it does not implicitly attach the route. Hovering, cycling and accepting a guide create no model elements or transactions. The existing **Snap finish** native element pickers remain available if the guide search cannot find your intended target.

## Near on screen versus near in 3D

A candidate must be close to the pointer **and** close to the actual constrained route cursor in model space. Mere projected overlap from another elevation/depth is not sufficient.

- The model-space guide reach is **max(500 mm, 2 × the selected grid Snap interval)**, measured from the current plane/grid/Ortho-constrained cursor, **not** from the last accepted route point. The HUD shows the reach and actual gap. For example, a 250 mm grid has a 500 mm reach; a 1000 mm grid has a 2000 mm reach.
- Pointer tolerance starts at 32 physical screen pixels and adds up to 48 pixels for the target's cross-section, making wider ducts easier to approach without an unlimited screen search.
- The final connection leg can be longer than the guide reach: it runs from your last accepted point to the target. Both its length and the small cursor-to-target gap are displayed separately.
- Endpoints snap to their exact connector locations. Interior connections target the **true perpendicular foot from the last accepted route point to the main centreline**. No hidden dogleg is added. If you hover near a main's body but its connectable perpendicular foot is elsewhere/out of reach, an amber alignment hint appears rather than claiming it is connectable there. Move/undo your last point or hover near that perpendicular foot.
- If the main is only apparently near because the active plane is at a different depth/elevation, move the plane/route cursor closer or use native finish picking deliberately. No forced depth jump or ever-growing automatic snap radius is applied.
- A usable object snap can override grid, Ortho, compass and active-plane point placement for the last leg, as in native finish picking. The guide shows the exact final leg for inspection before accepting it.

While a nearby guide is shown, its dashed final-leg preview replaces the ordinary unclicked gold tube; a small gold cross marks the ordinary constrained cursor position. Accepted route points are unchanged. World-space dashed guides are rendered by DirectContext3D; an additional screen-space ring/leader remains readable over solid geometry and is not hit-testable.

**Visibility warning:** candidates are view-eligible elements in a bounded model neighborhood, not raycast/occlusion-tested objects. A ring may be drawn over geometry that obscures the target. Check the target ID, gap and leg, orbit as needed, and cycle overlapping candidates. A green guide means geometry/category/system/size prechecks passed, **not** that fitting clearance, clashes or all routing content have been proved valid.

## Fitting modes and limits

- Pipes: endpoint union/elbow; interior **Tee or Tap from the main Pipe Type's preference**. Taps may have an equal/smaller branch with the same system type. Tees/end joins stay matching-size. See [pipe taps](revit-pipe-taps.md).
- Pipes: a branch start may be a 45° wye/lateral or a 90° tee (the drawn first segment decides; needs matching junction content). Ducts and conduits stay 90°.
- Ducts: endpoint union/90° elbow; interior tee by default. Check **Guide duct takeoff (not tee)** to guide a true no-split duct takeoff instead. This does not change the Pipe Type preference or conduit behavior.
- Conduits: endpoint coupling/elbow or experimental same-size tee, with the existing conduit API/content limitations. No pipe/duct system comparison or duct takeoff is applied. See [conduits](revit-conduits.md).
- Native straight elements only; existing editability, group/pin, profile, dimensions, source/target snapshot, original-neighbor preservation and single-transaction rollback guards remain in the shared commit path.
- Search is throttled (at most roughly once per 180 ms while pointer input is active), uses the current view and a bounded 3D bounding-box neighborhood, inspects at most **256 elements**, and preflights up to **12 nearby candidate points** ordered by screen distance then true gap. A HUD notice appears when capped; **Next target** cycles only returned candidates. Use native picking for other objects in a dense area. These bounds are not a Revit performance guarantee.
- No new general-purpose object snapping, automatic routing, obstacle avoidance, equipment/fitting-body connection, fabrication/flex/linked-element support or change to browser/original pad workflows.

## Mandatory Windows/Revit checks

1. **Guide appearance:** for pipes, round/unequal-W/H rectangular ducts and conduits, move near each free end and an interior branch point from above/below/both sides. Check target IDs, exact ring positions, real broken-line gaps, 3D gap/leg units, green versus amber reasons, readable leader over solids and normal point input (guide shapes must not intercept clicks).
2. **World versus screen:** stack identical-looking mains at different elevations/depths, rotate/zoom/pan the view, and vary grid/Ortho/planes. Only candidates within both tolerances qualify; a screen-overlapping far target must not become a valid guide. Verify projections at Windows 100%, 150% and 200% DPI, across monitors and after viewport resizing.
3. **Ambiguity:** overlap multiple valid/invalid candidates and short/end-on elements. Cycle with Next target, move onto the panel without losing the selected target, then accept it. Verify it uses the displayed element/endpoint/branch, never a different nearest one. Move beyond 12 pixels to reset cycling. Tab/Shift+Tab and Tab+Space must retain their original plane behavior.
4. **Blocked cases:** occupied ends, wrong system/size/profile, pinned/grouped mains, near-end or near-existing-tap picks and impossible source-first approaches should show a blocked reason and disable Use highlighted snap. Wrong categories/linked/flex elements should not be offered. Amber body hints must never be accepted as a physical connection point.
5. **State safety:** hover and cycle without accepting, then Cancel/Create/ordinary-click. None must implicitly connect to the guide. Turn guides off, enter Space navigation, change plane/snap/Ortho, Undo or switch/close views: no stale ring/leader or target may leak into another route/view. Failed native finish picks must not leave the old guide selected.
6. **Stale target:** between hover and Use, move/delete/resize/retype/reconnect the target or change Tee/Tap preference. Reject or require re-hover, keeping the existing route intact. Between Use and Create, run the existing stale-destination tests; the shared snapshot guard must still reject unsafe changes.
7. **Successful connections:** accept guides for pipe endpoints, Tee/Tap preferences, duct tees/takeoffs (including the guide checkbox) and conduit connections with valid content. Inspect native fitting/owner connections, original outer endpoints/taps, and one-step Undo of both ends. Force fitting/content/later-elbow failures and verify full rollback rather than partial changes.
8. **Dense model/fallback:** test capped neighborhoods, inspect the cap notice and native finish picker fallback, and measure responsiveness on realistic project sizes. Turning guides off should restore the original workflow. Regress all previous source-first/finish-snap routes, navigation, cancellation and browser behavior.

## Update

Close Revit and run **Update SmoothRoute** from Windows Start, review the commit and enter **Y**. See [updating](updating.md). Never bypass a failed native test/build with SkipBuild.
