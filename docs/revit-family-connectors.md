# Finish on a family connector + Tab → Q in-plane 45° lock

**Development-branch preview for Revit 2026. Not native-compiled or host-tested here.** Install the latest [branch source ZIP](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/arena/3976ee1c-revit-add-in-3d-routing.zip) with the normal Windows installer, Revit closed, and test on disposable projects. The normal updater follows main and does not fetch unmerged branch work.

## Connect a running route to a family's connector

1. Start **3D Routing** normally (new route or an existing run source). Set the route category, system and dimensions to match the desired family port.
2. Stop **one point short of the family**, with that last accepted point straight out from the desired connector along its outward axis. Add ordinary bends first if necessary; this action does not invent an elbow or dogleg at the family.
3. Click **Snap finish · FAMILY CONNECTOR** in the routing overlay (scroll if necessary).
4. Pick a native MEP family instance, such as a piece of mechanical equipment, fixture, accessory or fitting with free physical end connectors. Select the exact **connector ID** in the list and click **Use selected connector**. The list shows owner/port identity, domain, profile, dimensions and world axes; it is ordered by proximity to the picked position, but the selection is explicit, not an automatic nearest-port connection.
5. Inspect the highlighted connector cross/direction guide and **FINISH → FAMILY** label. This exact object snap overrides the grid, active plane and 45° mode for the final segment. No model edit has happened yet.
6. **Create / Enter** creates the route and a direct physical endpoint connection. **Backspace** removes the finish and restores the earlier draft. Esc in the family picker/list cancels only the finish pick; Esc in normal routing cancels the whole draft.

### Scope and guardrails

- This is **finish-to-family**, not a new start-from-equipment mode. Existing source pickers are unchanged.
- Pipe routes accept **round piping** end connectors; duct routes accept **round or rectangular HVAC** end connectors. Conduits accept only actual **round physical conduit** end connectors (`DomainCableTrayConduit`), not electrical circuit/logical connectors on panels or equipment. A family without a suitable free port is rejected.
- A family connector may be selected from a family body, but only its identified free end is connected. Occupied ports, linked models, nested subcomponents, grouped/assembly/design-option instances, fabrication/flex/oval ports and nonphysical/circuit connectors are excluded. Pinned equipment is not unpinned; it can connect only if all unchanged-state checks pass.
- Route diameter or rectangular dimensions must match. Rectangular fitting/family-local W/H swaps require physically matching exchanged world axes. A standalone rectangular route may be roll-aligned backwards from the finish using only its newly created segments. A source-connected route retains source-derived roll; incompatible frames fail rather than rotating an existing source/family.
- The family port's system domain/classification must match the selected piping/HVAC system type. An already assigned port must also have the same system type ID. Native `Global`/`Fitting` classification is allowed to resolve through Revit. Undefined or incompatible classifications are rejected; no routing preferences or family classifications are rewritten. Physical conduits have no piping/HVAC system check.
- The final leg must approach **straight along the family connector's outward arrow**, with sufficient length. No family move, resize, reversal, auto-elbow, adapter, reducer, hidden dogleg or replacement of an occupied connection is performed. Ordinary earlier route elbows remain governed by Revit routing content.
- Create uses the two exact endpoint connectors and requires a direct, bidirectional `IsConnectedTo` link. Merely touching, being `IsConnected` to another owner, or an automatic intermediate fitting is not a successful family finish.
- Before and after connection, family native type, geometry/placement, materials/paint, connector frames, writable instance metadata and all pre-existing physical links are snapshotted. Mixed equipment’s other physical electrical ports are recorded for preservation only, not exposed as routing targets. Only the selected port's exact new link to the new route may be added. Read-only network-calculated parameters and explicit piping/HVAC system-assignment parameters may update; they are not mistaken for a moved/resized family. Any other mismatch rejects the route.
- Family routes get post-commit/updater verification inside a rollback-capable group. A failed connection, later route elbow, label save or state check rolls back the complete route and restores the family/source. Success remains **one Undo** with no extra success popup.

The native snapshot reader is intentionally conservative and bounded (including supported fine geometry, port and parameter budgets). Some custom/hosted families may be rejected as unverifiable; there is no “ignore safety” option. Connector-list WPF callbacks use captured strings/IDs, not Revit API calls. Existing nearby hover guides remain straight-run targets; family connections use their explicit picker.

## Tab → Q: 45° without changing planes

With the routing input area focused and a start point already accepted:

- Press **Tab, then Q within 1.2 seconds**. The current plane is restored to the one active **before Tab**, and **45° IN-PLANE LOCK** toggles on. This also works with Shift+Tab then Q.
- The cursor is constrained to one of the **four U/V diagonals** in that plane: equal-magnitude U and V displacements, signed by the cursor quadrant, snapped to the current interval. It is a diagonal lock, not a change to a diagonal/sloped plane and not a direction measured relative to the preceding segment.
- Works in XY, XZ, YZ and all existing diagonal/sloped presets, anchored at the last accepted point. All accepted segments remain in that plane.
- Press **Tab → Q again** to turn it off without changing planes. The old Ortho setting is retained. A **45° in this plane · Tab + Q** button performs the same toggle without a Tab cycle. The HUD shows whether the mode is active.
- Tab alone still cycles XY/XZ/YZ. **Tab → Space** still selects a diagonal/sloped plane. Space alone still temporarily releases input for navigation. Compass locks remain available; choosing one or explicit Tab → F (Free) exits 45° lock. The Ortho button exits 45° mode before toggling Ortho.
- The prefix is one-shot: a second letter, other action, focus loss or timeout consumes/cancels it. Q alone does nothing. If Q arrives after timeout, Tab's normal plane cycle remains in effect. Modifier shortcuts with Ctrl/Alt/Windows and text-field typing do not invoke it.
- Explicit object finish snaps keep their exact connector point and required approach, rather than bending the final segment to the diagonal grid. Tee/tap first branches still require 90° to their main. An incompatible source or family approach must still be rejected.

45° geometry does **not** supply a missing 45° elbow family. The loaded pipe/duct/conduit routing content must support the requested angle, size and clearance. Existing duct open-end validation now allows straight, 45° or 90° starts; arbitrary-angle starts/reversals remain restricted. Interior duct tees remain 90°.

## Required Windows/Revit checks

There is no .NET SDK, Autodesk API assembly set or Revit host in this workspace. Run the C# core tests through the normal installer, compile against the actual Revit 2026 API and test in disposable copies:

1. Pipe fixture/equipment supply and return ports, multiport equipment and free fitting/accessory ports: correct domain, exact ID selection, same-size direct link, correct system classification/type, unchanged family position/type/geometry/metadata and untouched other connections. Verify source and standalone drafts, Backspace, picker cancellation, Create/Enter, one Undo/Redo, saved labels and save/reopen.
2. Round and unequal-W/H rectangular HVAC ports, vertical/rolled equipment, exchanged local axes, standalone backward roll alignment and incompatible source roll. Actual dimensions/frame must match without rotating existing content or inserting a reducer. Test real physical conduit family ports separately from electrical circuit ports, which must be excluded.
3. Force occupied/wrong-domain/wrong-size/undefined-or-incompatible-system ports, stale port movement/deletion, duplicate projected ports, linked/nested/grouped/assembly/design-option targets, unsupported geometry/budgets, read-only/worksharing failures, a late elbow failure and a third-party updater moving the family. All failures must leave no partial route, family move or extra connection. Confirm post-commit rollback as well as pre-commit rejection.
4. Tab → Q on every plane, positive/negative quadrants, arbitrary anchors and snap intervals, repeated toggles, reverse Tab, delayed external events, key repeat, timeout, focus loss, navigation, text-field input and modifier shortcuts. Plane normal/offset must be unchanged by the chord; all diagonal displacements have |U|=|V|. Test Q alone, old compass shortcuts and Tab → Space to avoid regressions.
5. Test actual 45° pipe/duct/conduit bends and 45° duct open-end starts with supported content; missing/unsupported elbow content must fail and roll back. First tee/tap directions, family approach constraints, near-short segments and exact object snaps must retain their existing safety rules. Confirm browser, original pad, ordinary end/tee/tap and label workflows are unchanged.
