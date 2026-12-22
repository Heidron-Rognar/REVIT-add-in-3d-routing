# Pipe taps — use the main Pipe Type's Tee/Tap preference

**Experimental Revit 2026 source update. Native compilation and fitting execution are not available in this workspace.** Test in a disposable project copy after a successful Windows install/build.

## Set it once in the main Pipe Type

Select the **main pipe → Edit Type → Routing Preferences**. Set **Preferred Junction Type** to **Tap** and configure suitable loaded tap/takeoff families and size rules under **Junctions**. Setting Tap alone does not load a missing family, make an unsupported size valid or guarantee fitting clearance.

The add-in reads the main's preference; it does not rewrite any type/rules. The resulting takeoff type must also be listed in that main Pipe Type's Junctions rules. If Revit chooses unconfigured branch-type content, the operation rejects it and rolls back: configure compatible main/branch rules rather than accepting an unexpected family. Size selection and actual fitting placement still go through Revit.

## Start a branch from the main

1. **3D Routing ▾ → Branch 45/90°** (or click the main **3D Routing** button and pick the pipe's interior). The Tee preference path accepts a 45° wye/lateral first segment; **taps stay 90°** (a tap is a perpendicular outlet, so it has no 45° form here).
2. Pick an interior point on a native straight main pipe.
3. If its Pipe Type prefers **Tap**, a branch diameter dialog opens. Choose a positive diameter **equal to or smaller than the main**. Branch type, piping system type and reference level remain inherited. Cancel exits without a draft or model changes.
4. Draw the 90° branch from above, below or either side. You can still change the branch diameter with [Pipe size → Apply size](revit-viewport.md#change-size-while-routing) up to the main diameter — before or after placing the first leg, like any new route. After the first leg the new size applies to later legs only: the takeoff keeps the first leg's size, Create inserts a reducer where the size changes, and every leg stays within the main. The HUD says **PIPE TAP · preference: Tap · main not split**.
5. **Create** requests a real pipe takeoff without breaking or resizing the main.

If the main's preference is **Tee**, the [tee workflow](revit-tee-branch.md) is used instead: no tap diameter dialog (set another branch size with **Pipe size**), and the main splits only at Create. Existing duct/conduit source branching is unchanged.

## Finish an already-running route on a main

1. Draw the route and stop one point short of the main. For a smaller tap branch, set the branch diameter before snapping, using **Pipe size** if available.
2. Click **Snap finish · pipe end / Tee–Tap**.
3. Pick near a free main endpoint for the existing union/elbow behavior, or inside the main to use its **Tee/Tap preference**.
4. Interior **Tap** snaps permit an equal or smaller pipe branch, with the same piping system type. The branch may have a different pipe type/reference level. No reducer or main resizing is added. Interior **Tee** and turning end snaps remain matching-size only. A straight open-end snap can use a reducer.
5. Inspect the highlighted target and **PIPE TAP (routing preference · main not split)** finish label. **Create** commits; **Backspace** removes the finish and restores the running draft. Esc during native target picking cancels only that pick.

This is explicit destination picking, not proximity/hover auto-connect. The exact perpendicular centreline foot from the last point is used, bypassing grid/plane snapping only for the final object snap. There is no hidden dogleg. See [destination snapping](revit-destination-snapping.md).

## Safety and limits

- No tap-to-tee fallback. A Tap request uses `NewTakeoffFitting`; **no main `BreakCurve` call** is made. The main's original ID, endpoints, centreline, type/system/level/diameter, outer physical neighbors and existing takeoffs must survive.
- Existing taps on the main are allowed if sufficiently separated. Their positions and physical peer identities are snapshotted. Conservative endpoint/existing-tap exclusion is not a clearance guarantee.
- The source tap, new route elbows and destination connection all share **one transaction**. Any failure rolls back the entire route and all source/destination edits. One Revit Undo restores a successful route's prior state.
- A draft remembers whether the main preferred Tee or Tap. Changing that choice before Create requires repicking (cancel/restart a source draft, or Backspace/repick a finish), not silently changing the fitting or splitting a Tap main. Family/size content is checked at creation against the current rules; those rules must remain compatible with the selected branch.
- Still only native straight, editable, unpinned, ungrouped round piping. No flex/linked/fabrication pipe, branches from fitting bodies, occupied fitting replacement, oversized branches, wyes, arbitrary tap angles, main resizing, inserted reducers, automatic doglegs, equipment connections or clash/fit calculation.
- Ducts keep their separate explicit duct takeoff action. Conduit taps are not introduced. Legacy **Extend Pipe** remains open-end only. Pipe/duct/conduit cross-category connections remain disallowed.

## Mandatory Windows/Revit tests

Run the installer/core tests/native build first. Browser tests and C# syntax checks do not prove this functionality.

1. **Preference dispatch:** on otherwise identical pipe types, set one to Tee and another to Tap. Source-first branching and finish-to-interior must respectively produce an actual split tee and an actual unsplit takeoff. Test from above/below/both sides, with horizontal, vertical, reversed and rotated mains.
2. **Sizes:** source Tap branches at equal and smaller diameter, and a size change after the first source leg applies only to later legs (the takeoff keeps the first leg's size; a reducer appears where the size changes). Finish Tap branches with equal/smaller sizes, differing branch pipe types and reference levels but the same piping system type. Inspect actual pipe/fitting port sizes and connectivity. Oversized/zero/non-finite source diameter input, oversized later legs and finish branches, mixed systems/categories and reducing tee/open-end snaps must reject without model changes. Source diameter-dialog Cancel must exit cleanly without a draft.
3. **Content:** remove/misconfigure the tap Junctions rules/family/size range, choose unsupported same-size takeoff content, and test a branch type with a different tap family. Reject failures/unconfigured returned fitting types; never insert a tee as fallback. Then load/configure compatible content and retry.
4. **Existing connections:** use a main with both outer ends connected and multiple existing takeoffs. A new tap must add one physical main takeoff connection, preserve original endpoints/main length/ID/metadata and all prior physical neighbors, and not create a residual split. Picks too close to ends/prior taps or nearly end-on must reject safely.
5. **Stale draft:** change the main's Tee/Tap preference, type/system/level/diameter/geometry, outer neighbors or prior taps before Create. Reject the stale request without source/destination edits. For a finish, Backspace/repick uses the new preference; a source draft can be cancelled/restarted safely.
6. **Rollback:** force tap failure, a later source-route elbow failure after the source tap was created, or a destination failure after source connection. Compare the full model: no residual tap, split/trimmed main, moved old neighbor, orphan fitting, resized pipe or partial route. Draft failure must not be reported as success.
7. **Undo/persistence:** after a successful source+destination tap route, Undo once restores both original mains and their prior takeoffs. Save/reopen a successful route and verify native physical connectivity remains.
8. **Regression:** existing pipe Tee preference, pipe open-end joins, original pad/XYZ/horizontal commands, duct tee/takeoff, conduit workflows, standalone routes without finish snaps, Tab/Space navigation, point undo/cancel and browser lab behavior must remain functional.

## Spud / main-body connector verification

A reported **BI pipe Spud** attempt reached post-creation verification and was rejected with “The takeoff is not physically joined to both expected pipe owners with matching mating connectors.” The former check used the same radius-equality test for both the branch-end pair and the main-body pair. That is not a valid general assumption for a spud: the attachment opening and the main's intermediate/body connector can describe different cross-sections.

The verifier now distinguishes these roles:

- **Branch endpoint:** must be a physical round piping endpoint, directly connected to its own fitting port, with matching radii (the existing tolerance is retained). No mismatched branch diameter/reducer is accepted.
- **Main attachment:** must be a physical round piping **intermediate** connector on the expected unsplit main, connected to a different fitting port. The attachment opening does not have to equal the full main-pipe diameter. It must not reuse a previously recorded takeoff connector.
- Both pairs require a direct, bidirectional `IsConnectedTo` relationship, exactly one pair per expected owner and two distinct fitting ports. Merely touching, being nearby or having `IsConnected` to some other owner is insufficient.

Main type/system/level/diameter, unchanged main endpoints/length, original outer neighbors, original takeoffs, branch size/direction/centerline and configured junction-family checks remain in place. All verification still runs within the same rollback boundary. This applies to both source-first Tap and finish-to-main Tap; Tee mode is unchanged. Remaining failures now report the specific role, pair counts, owner/port IDs, connector type and radii, instead of merging every failure into one generic message.

**Native validation is still required:** no BI spud family/RVT or Revit host is available here, so this is a correction to the verifier's size assumption, not a claim that every BI spud family/size is supported. Reproduce the reported family and sizes with a disposable project copy. Test equal and smaller branches, source and destination Tap, all four approach directions, preserved existing taps/connections, and one-step Undo. Force disconnected/wrong-owner or branch-size mismatch failures and ensure rollback still removes all temporary tap/route edits. If it still rejects, capture the new role-specific diagnostic before changing routing content.

## Branch port left disconnected after native takeoff creation

A later CHWP attempt created a two-port Ø150 tap with one main attachment, but the verifier found **zero direct physical connections to the new Ø150 branch**. Equal radii alone do not establish a connection. This differs from the earlier main-body radius comparison and the custom rectangular duct-frame issue.

After `NewTakeoffFitting`, this branch now attempts a narrowly bounded completion **only if** no tap-to-branch physical pair exists, the configured fitting has exactly two physical ports, exactly one port has a proven main-body connection, and exactly one remaining port is free. The new branch's near endpoint must also be free and of matching round-piping diameter. Its far endpoint and existing far neighbors are retained.

The fitting's free endpoint must lie on the original requested branch centerline between the chosen main anchor and the far end, face toward that far end, and leave a usable branch length. Only the **new route pipe's near endpoint** may be trimmed along that centerline to the port position. Neither the existing main nor fitting is moved, split, rotated or resized. The code reacquires connectors after regeneration, accepts a direct auto-connection if one occurred while seating, or calls `ConnectTo` on the two exact free ports. It then verifies a real **bidirectional direct link**, unchanged fitting port positions/directions/radii, preserved far endpoint/neighbors and all existing main/family/size/takeoff checks. No inserted union/reducer or proximity-only success is substituted. The same completion applies to source-first and terminal taps.

If the free port is ambiguous, occupied, offset sideways, wrong-facing, mismatched, leaves too little pipe, or any invariant fails, the whole route rolls back. Normal native auto-connected taps take the existing validation path without a seating edit. Diagnostics now include port positions, outward directions and physical peer IDs as well as sizes/types.

**Unverified in Revit:** the actual CHWP family/model is unavailable here. Test both source and terminal taps, all approach directions, custom spud takeoff lengths, existing far elbows/neighbors, already-connected native taps and forced wrong-facing/off-axis/occupied ports. Confirm only the new branch end is shortened, a real connection is present after save/reopen, the main and all existing taps/outer neighbors are unchanged, failure leaves no model remnants and one Undo restores a successful route.

## If Enter / Create appears stuck on a cyan draft

An accepted cyan route can be eligible for Create while Revit still rejects a junction, a later elbow, a connection verification or saved-label persistence. Successful Create closes routing immediately; failure must not be treated as success or leave partial model edits.

The viewport now shows an explicit **Create did not complete — draft retained** error dialog on rejected Create, with expandable exception details and source/destination IDs, sizes and accepted coordinates. After closing it, a persistent error appears at the top of the routing panel; cursor-validation messages, navigation and HUD refreshes cannot overwrite it. It clears on an accepted point/finish, Undo, or a new Create attempt. Enter with no accepted segment now explains why instead of silently doing nothing. Dialogs appear only for failed actions; there is still no extra success confirmation.

If a tee/tap still fails, expand the dialog and capture that exact message/details. This change fixes hidden failure feedback, **not an unverified fitting/content problem**. Keep the cyan draft to edit/retry or press Esc to cancel. Do not remove connectivity checks, force-close as if successful, silently change junction preference, or bypass rollback to make the preview disappear.

Required host regression: test both Enter and the Create button on a one-leg accepted 90° source branch for Tee and Tap, as well as a route snapped into a main. Compatible content must commit and close with one Undo. Missing/incompatible junction rules or a forced later elbow/verification failure must produce one diagnostic dialog, no residual model edits, and a retained editable draft. Move the pointer across short/invalid legs and pan/orbit afterward; the failure must remain visible. Test point/finish acceptance and Undo clear the banner; a retry shows fresh details; Esc cancels. The full native C# test suite/build and these Revit checks are still required; pure feedback-state tests do not prove fitting creation.

## Update

These latest compatibility changes are on the development branch, not main. Download/extract the [branch source ZIP](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/archive/refs/heads/arena/3976ee1c-revit-add-in-3d-routing.zip), close Revit and run the normal installer from that extracted root with the actual Revit 2026 path. The regular updater currently follows **main**, so it can replace the branch preview. See [updating](updating.md). Do not bypass a failing build with SkipBuild.
