# Conduit routing — experimental Revit 2026 source update

The shared native routing workflow now includes **Conduit** alongside Pipe and Duct. This is not yet compiled against or executed in Revit in this workspace. Use a disposable project copy for the mandatory host tests below.

## Workflow

- **3D Routing ▾ → New Route → Conduit**: choose conduit type, reference level, elevation offset and diameter. There is no HVAC/piping system type for conduits; that field is disabled/not applicable. First click places the standalone start.
- **3D Routing ▾ → Open End**: pick a straight conduit near the desired free end. Inherit type, reference level, diameter and starting elevation. A first segment that continues straight on **lengthens that conduit itself** (no coupling, no extra segment); a turn joins the open end with a matching elbow. It never replaces an occupied fitting.
- **3D Routing ▾ → Branch 45/90°**: pick inside a straight conduit and draw a perpendicular branch. Conduits stay **90° only**; a 45° first segment is rejected for them (only native pipe mains accept a 45° wye/lateral). (The main **3D Routing** button also branches when you pick the run's interior.) **Conduit tee creation is experimental, not a guarantee of API/content support.** If Revit or the conduit type's fitting content rejects the tee, the complete operation rolls back. No disconnected geometric tee, duct tap or junction box is substituted.
- **Snap finish to existing · end / tee**: finish a running conduit draft at another conduit's open end or inside a straight main, without restarting. Same-diameter connections only; unlike pipes/ducts there is no system-type comparison. A different destination conduit type/reference level does not silently change the route's settings. Interior finishes use the perpendicular centreline foot and share the experimental tee limitation above.
- **Create Route**, the original standalone pad/XYZ/horizontal command, also offers Conduit. **Extend Pipe** remains a pipe-only legacy fallback; use 3D Routing for conduit extensions.
- Preview, Tab principal planes, Tab+Space diagonals, hold-Space navigation, clicked-point-only Create, point undo and cancel follow the same controls as pipe/duct routes. The Create action says **Create real conduits**. Duct takeoff is not offered for conduit, and pipe/duct/conduit cross-category connections are rejected.

Native conduit segments are created with `Conduit.Create` and sized through the conduit diameter parameter. Fitting compatibility and bend clearance are controlled by Revit and the project's conduit fitting content, not a pipe/duct system or an invented routing preference.

## How an experimental conduit tee is handled

There is no pipe/duct `BreakCurve` operation for conduit. Only after **Create**, inside the shared transaction, the code copies the selected conduit (preserving its instance metadata), trims the original and copy at the junction, transfers the original far-end physical connections to the copy, and requests a three-port tee from Revit. Unexpected dependent copies, acquired connections, unsupported fittings or changed outer neighbors abort the operation.

Snapshots verify original outer endpoint positions/directions, physical peer identities, main type/level/diameter and centreline, plus branch size/direction and fitting-to-each-owner connectivity. A source and destination connection share the same transaction, including all trims and peer transfers. One successful Revit Undo restores the prior route/main state; exceptions roll back instead of leaving a partial split.

**Limits:** only native straight, editable, unpinned, ungrouped, round, two-end conduits without intermediate connections. No flexible/linked/fabrication conduit, cable trays, reducing/wye/cross branches, junction-box insertion, occupied fitting replacement, wire pulling/circuit creation, conduit-fill checks, bend-radius compliance calculation, clash avoidance or loop back to the same source element. Existing metadata on the main is copied for its split piece; new branch segments inherit the explicitly listed routing properties, not every custom source parameter.

## Mandatory Windows/Revit tests

Run the installer: core console tests and a native build must pass first. Syntax/static and browser checks do not validate these conduit operations.

1. Create standalone conduit using the 3D viewport and original pad/XYZ/horizontal commands. Inspect actual native category/type, diameter, reference level and elevation. Test horizontal, vertical and diagonal segments and multiple supported elbows. Verify no fictitious piping/HVAC system appears.
2. Extend both conduit ends straight and through supported horizontal/vertical elbows. Inspect real physical couplings/elbows, inherited route properties and untouched original outer connections. Reject occupied, ambiguous, pinned/grouped/linked/flex/invalid sources.
3. With suitable conduit junction content, attempt tees from above/below/either side on horizontal, vertical and reversed mains, with both main outer ends connected. Inspect a real physical 3-port conduit tee, two main pieces, preserved instance metadata on the copy, unchanged outer endpoints/peers and straight main centreline. If the API/content cannot create the tee, the supported result is **full rollback with a clear failure**, not a claimed successful tee.
4. Test finish snaps from standalone routes and each source-start choice to free endpoints and interior conduit mains, including a destination with a different type/reference level but the same diameter. Verify target label, locked finish, Backspace restoration, Esc during pick preserving the draft, same-category/diameter rejection and stale destination snapshot rejection.
5. Deliberately fail a coupling, tee, later elbow, outer-peer transfer or source/destination fit. Compare the full model before/after: original conduit IDs and geometry/parameters/connections restored, no residual copied/split conduit, orphan fitting or extra route. Test a main with dependent copies; it must reject safely rather than create unexpected objects.
6. After success, Undo once restores both original ends/mains, including a two-ended source+destination route. Save/reopen successful routes to inspect native connectivity.
7. Regress pipe/duct standalone, source extensions/tees, destination snapping/duct takeoffs and unchanged browser behavior. Confirm conduit never enables a duct takeoff or attempts to compare HVAC/piping system IDs.
