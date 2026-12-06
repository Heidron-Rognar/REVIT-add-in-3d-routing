# System Families — count, highlight and isolate (Revit 2026)

**Experimental source implementation; Windows/Revit 2026 compilation and host checks are still required.** This tool counts instances; it does **not** assign numbers, edit Mark, change systems, delete elements or write family parameters.

## Workflow

1. Open a project copy and an **orthographic 3D view**, e.g. `{3D}`. Finish/cancel an active SmoothRoute routing draft first; the tool will not discard it for you.
2. Run **Add-Ins → SmoothRoute → System Families**. If exactly one suitable native element is preselected, it is used; otherwise Revit prompts for a pipe, duct, fitting, terminal or equipment. Esc cancels.
3. The tool detects actual native **piping/HVAC system instances** from the picked curve and its connectors. It shows the picked category, family/type and element ID. If equipment has several assigned systems, choose one by **system name, system type and system ID**. The tool does not combine them or guess from a text parameter.
4. Inspect the system-only table: **Category | Family | Type | Count | Type ID**. Each row is one actual Revit type. Quantities are distinct element-instance counts, not lengths, sizes, connector counts or family-definition counts. Same-named types with different IDs remain distinct. For a family total across several types, search for the family, check its matching rows, and use the checked-instance total.
5. Search category/family/type (case-insensitive; every search word must match somewhere). Tick individual **Use** boxes or **Check filtered rows**. No rows are checked by default. Search hides rows in the table only; changing it preserves checked rows outside the search. **Clear ALL checks** also clears hidden rows. The summary explicitly shows filtered totals and checked totals across the entire list.
6. Choose one action; the window closes:
   - **Highlight checked**: selects only those matching system members using Revit's normal selection highlight. It does not change permanent graphics, visibility, parameters or Undo history, and does not zoom/change views. Selection highlight is temporary: clearing/changing Revit selection removes it.
   - **Isolate checked in 3D**: temporarily isolates the checked members in the active 3D view. It uses a single explicit view transaction, not per-element permanent Hide or color overrides. If an existing temporary hide/isolate mode is active, you must confirm replacing it; Cancel leaves it untouched.
   - **Reset temporary hide/isolate**: available when an editable view already has that mode active. This clears the view's current temporary hide/isolate mode, even if it was started outside SmoothRoute. Alternatively use Revit's **sunglasses / Temporary Hide-Isolate → Reset Temporary Hide/Isolate** without rerunning the tool. It does not reset unrelated permanent filters, section boxes or other temporary view modes.
7. **Close/Esc** without an action only closes the count window; it makes no new selection/isolation or model edits. A native seed pick may naturally change Revit's current selection.

Counts and highlight remain available in read-only documents; isolate/reset are disabled if the document or view cannot be modified. Pinned/worksharing-owned members can still be counted/highlighted because this tool never edits their parameters. Revit may reject the view transaction if the view itself is not editable.

## Exact scope of counts

- Counts cover the **whole chosen system's typed, categorized members**, not just those visible in the current view. The header and summary distinguish system totals, filtered table totals and checked-instance totals. A **type row** count does not imply there is only one family definition in the system.
- Membership is the union of that system's `Elements` (including terminals), `PipingNetwork` or `DuctNetwork` (including curves/fittings), and `BaseEquipment`, deduplicated by element ID. This avoids counting only terminals or double-counting equipment. It is not a document-wide search by system type/name or family name.
- Native Revit **PipingSystem / MechanicalSystem** only in this first version. Shared equipment can legitimately belong to more than one system; it counts once in whichever system was chosen. The tool does not traverse from equipment into its other systems.
- A System Type parameter is not a substitute for actual membership. Unassigned elements report **no assigned native piping/HVAC system** rather than falling back to similarly named systems. Electrical circuits, conduit/cable-tray networks, linked documents, fabrication networks and arbitrary user-defined system-text filters are outside this version's scope.
- Nested subcomponents, insulation/lining, disconnected elements or accessories absent from those native system sets are not separately inferred or recursively added. Untyped/uncategorized API members are omitted with an explicit omission count. This is not a fabrication BOM or a guarantee of completeness for custom/faulty system content.
- A seed with more than 1,024 connectors is rejected with guidance to pick a curve instead. Systems above **50,000 unique API members** fail explicitly; no partial count or selection is presented as complete. There is no persistent cache or arbitrary nearest-element cap.
- Membership is read again immediately before Highlight/Isolate. If the checked types' element set changed, the action is rejected and the user must rerun, rather than silently applying stale/broadened results.

## View/selection limitations

Highlighting selects the chosen IDs, but **hidden, cropped, occluded, phase/design-option-filtered or out-of-view elements may not visibly glow**. Revit may also impose selection restrictions. The system counts do not claim all those elements are currently visible. Isolating also does not force-show categories/phase options, change permanent view filters, remove a section box, expand nested content or zoom to hidden elements. Use normal view controls if the isolated result looks empty. No permanent filter or parameter is rewritten to force visibility.

The tool uses snapshot-only modal WPF windows; checkbox/search callbacks do not read or modify Revit. All picking, membership reads, selection and temporary-view transactions occur in the external command's API context. Highlight is transaction-free; only explicit isolate/reset opens a transaction. Failed view transactions roll back both reset and replacement isolation together. No automatic connection, geometry creation, numbering or family loading occurs.

## Required validation

The development sandbox has no .NET SDK, Windows/Revit host or test RVT. Added pure inventory tests cover union deduplication, exact type identity, filtering, checked sets, shared types in separate system snapshots and empty selections. **They cannot prove Revit membership, API compilation, highlight behavior or temporary visibility.** Run `dotnet run --project tests/SmoothRoute.CoreTests` and build against the installed Revit 2026 API before installation. The regular installer/updater runs those tests first; never bypass failure with `-SkipBuild`.

In a disposable project:

1. **Build and launch:** verify System Families is present, and an active routing draft is preserved/rejected rather than discarded. Test project vs family document, plan/perspective/template views, valid orthographic views and Esc during both picks/dialogs.
2. **System identity:** create two distinct piping systems of the same type/name pattern with the same valve/elbow families. Pick each in turn; compare system IDs and counts to native Revit system selection/schedules. Never include the neighboring system just because type/family names match. Repeat for supply/return/exhaust HVAC systems.
3. **Equipment membership:** inspect equipment connected to several systems. Confirm explicit choice, correct base equipment/terminal/network union, and no traversal into the equipment's other systems. Unconnected content/conduits/electrical-only equipment must not invent a piping/HVAC system.
4. **Counts:** verify known quantities for pipes/ducts, fittings, accessories, terminals and equipment; duplicate network/terminal/base-equipment references must count once. Verify same-named types with different IDs stay independently selectable. Inspect omitted/untyped/nested/insulation cases against the documented scope rather than assuming they are included.
5. **Filtering/checks:** test partial/mixed-case/multi-word searches; check filtered rows then change/clear search. Checked totals must include hidden checked rows; clear-all must remove them. With zero checks, Highlight/Isolate stay disabled. Check large lists for virtualization and responsive batching.
6. **Highlight:** compare Revit selected IDs to exactly the checked rows in exactly the chosen system. Confirm other systems are not selected. Test read-only projects and hidden/cropped members; report system counts without claiming invisible members glow. Clear selection to remove highlighting. No parameter/override/Undo changes.
7. **Isolate/reset:** confirm temporary-mode indication, expected checked-only contents, one-step Undo of view changes and native reset. With pre-existing temporary hide/isolate, Cancel the replacement confirmation and verify it is unchanged; accept and verify the new set. Force a view transaction failure and verify the prior mode is restored, not partially cleared. Reset must not remove permanent filters/section boxes or other temporary modes.
8. **Limits/lifecycle:** test multiple documents, copied/changed systems, deleted/retyped members, view edits/worksharing restrictions, no-system seeds and systems near/above the explicit budget. No partial totals, stale cached IDs, document leakage or crashes. Close without action must not isolate or renumber anything. Existing routing, label toggles and tee/tap workflows must remain unchanged.

## Update

Close Revit and run **Update SmoothRoute**, or download the current branch ZIP and run the existing `scripts/Install-Revit.ps1` from the extracted repository root with the correct Revit installation path. The update adds source, not a precompiled DLL; require a successful test/build/install before opening Revit.
