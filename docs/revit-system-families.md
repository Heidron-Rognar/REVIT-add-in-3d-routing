# Family + System Type + Size — count, highlight and isolate (Revit 2026)

**Experimental source implementation; Windows/Revit 2026 compilation and host checks are still required.** This tool counts instances; it does **not** assign numbers, edit Mark, change systems, delete elements or write family parameters.

## Default workflow: Family + System Type + Size filter

1. Open a project copy and an **orthographic 3D view**, e.g. `{3D}`. Finish/cancel any active SmoothRoute routing draft first; the tool does not discard it for you.
2. Run **Add-Ins → SmoothRoute → System Families**. The first window now offers a **System Type** dropdown from the project's native **Piping / HVAC System Types**. You do not need to pick an element or belong to one connected network.
3. Choose the desired type, e.g. a particular Domestic Cold Water or Supply Air type, then **Filter by System Type**. Type name, domain and actual type ID distinguish the choice. This is **System Type**, not System Name, System Classification or a custom text parameter.
4. In the count window, choose a **Family filter** (or **All families in this scope**), then a **Size filter**. Sizes are refreshed from the chosen family, with an All sizes option. Each row is an actual element type **and size signature**: **Category | Family | Type | Size | Count | Type ID**. A single pipe/fitting type used at several sizes now has separate rows/counts, rather than mixing all sizes together.
5. Optionally search category/family/type/size (case-insensitive; every word must match). Tick individual **Use** boxes or **Check filtered rows**. No rows are checked initially. Changing the explicit **Family or Size** filter **clears all checks**, so a new choice cannot unexpectedly act on a previously hidden family or size. Changing Family resets Size to All sizes. Changing text search preserves checks; **Clear ALL checks** also clears search-hidden rows.
6. The header shows the whole scope's typed-instance total. The summary shows the current Family/Size/search totals and all checked-instance totals. For a family quantity across several element types, select that family, clear the text search and read its filtered-instance total. **Count is instance quantity**, not length or the number of family definitions.
7. Choose an action; the window closes:
   - **Highlight checked** selects the matching IDs with Revit's normal selection highlight. It does not change permanent graphics/visibility, parameters, Undo history or the current camera. Clearing/changing Revit selection removes highlighting.
   - **Isolate checked in 3D** temporarily isolates the checked matches in the active 3D view in one explicit view transaction. If temporary hide/isolate is already active, you must confirm replacing it; Cancel preserves it.
   - **Reset temporary hide/isolate** clears the view's current temporary hide/isolate mode when available, even if another tool started it. Alternatively use Revit's **sunglasses → Reset Temporary Hide/Isolate** without rerunning SmoothRoute. Permanent filters, section boxes and other temporary modes are not reset.
8. **Close/Esc** without an action changes neither selection nor isolation. Count/filter/highlight remain available in read-only documents; view changes are disabled when the document/view cannot be modified.

### What project-wide System Type matching includes

The type filter scans native **MEPCurve / FamilyInstance** candidates in the current document. An instance matches when either of its native `RBS_PIPING_SYSTEM_TYPE_PARAM` / `RBS_DUCT_SYSTEM_TYPE_PARAM` ElementId assignments equals the chosen type ID, or an assigned native piping/HVAC connector system has that exact type ID. It does not require an actual connected-system ID in the direct-parameter case.

Consequently:

- Separate physical networks / system instances with the **same System Type** are intentionally included together. The previous connected-system restriction does not apply in this mode.
- A disconnected element with a valid matching native type assignment can match. A disconnected family with **no native assignment and no assigned connector system cannot be inferred** just from its name or former location.
- Multi-system equipment matches if any supported native assignment matches. It is counted once, even if several connectors/systems provide the same type.
- Equal names/classifications are not enough: a different actual System Type ID stays excluded. No `LookupParameter("System Type")` custom text, system-name substring or classification-only fallback is used.
- All matching typed/categorized instances in the current document are counted, not only visible ones. This is a quantity aid, not an expanded fabrication BOM. Untyped/uncategorized matches are omitted with an explicit count.
- Links, electrical circuits, conduits/cable trays without a supported native assignment, fabrication networks, arbitrary text-based system grouping and recursively inferred insulation/nested subcomponents are not supported by this filter. No neighboring systems are traversed from equipment.
- The scan is bounded to **200,000 MEPCurve/FamilyInstance candidates** and **50,000 matches**, with a per-element **1,024-connector** guard. Exceeding a budget or encountering an API read failure aborts explicitly; no partial count/selection is presented as complete. Large projects can use the connected-system alternative or a smaller project.

## Size meaning / limitations

- Sizes are numeric native dimensions converted to **millimetres**, rounded to **0.001 mm** to stabilize floating-point noise. Pipe curves use routing diameter; this is nominal diameter, **not insulation or guaranteed outside diameter**. Duct/family sizes use physical piping/HVAC **end connector** profiles, not words parsed from type names or localized formatted text.
- Uniform round profiles show e.g. **Ø 50 mm**; rectangular and oval profiles show **RECT 400 × 200 mm** / **OVAL 400 × 200 mm**. Width/height order is retained. Equal profiles on several ends collapse to one signature.
- Reducers, transitions and multi-port equipment show the sorted distinct **combined profile set**, e.g. **Ø 25 mm / Ø 50 mm**. That row is deliberately not equal to the single-size Ø 50 mm choice. The full instance counts once; selecting Size does not duplicate it per connector. For equipment, the signature describes all readable physical piping/HVAC end connectors, not only one chosen system's port and not casing dimensions.
- Missing managers/end connectors, unsupported profiles or invalid/nonpositive dimensions are explicitly **Not available**, which is a selectable group; no size is guessed from a family name, parameter label, catalog DN text or unrelated connector. API read failures abort rather than silently producing a partial count. The existing 1,024-connector budget also applies to size reads.
- **System Type AND Family AND Size AND text search** restrict the table. Check the desired rows before Highlight/Isolate; a Size change clears prior checks. Text search can hide checked rows within the current Family/Size, and the summary still reports all checked items. Isolation stays temporary; no size/system/family parameter is changed.

## Optional alternative: connected system only

Choose **Connected system only (pick)** in the first window to retain the earlier behavior:

- A single suitable preselected native element is used, otherwise Revit prompts for a pipe, duct, fitting, terminal or equipment. Esc cancels.
- If the picked equipment has several native piping/HVAC systems, choose **one actual system** by name, type and **system ID**. This mode intentionally does not broaden to all systems of that type.
- Membership is the union of that actual system's `Elements`, `PipingNetwork` / `DuctNetwork`, and `BaseEquipment`, deduplicated by element ID. Shared equipment counts once in the chosen system; no traversal into its other systems.
- Unassigned seeds produce no guessed system. Use the **System Type** path instead if the needed native type assignment exists without connected membership.
- The same Family/Size dropdowns, counts, checkboxes and actions apply. The **50,000-member** limit still applies. PipingSystem/MechanicalSystem only.

The header clearly labels whether the current scope is a **System Type [type ID]** or a **Connected system [system ID]**. To choose a different scope/type, close and rerun the command. No scope/result cache is persisted.

## Action safety and view limitations

Membership is read again immediately before Highlight/Isolate using the **same chosen scope and type/system ID**. A changed checked element set requires rerunning, rather than silently acting on stale/broadened results. Counts deduplicate by element ID; same-named element types with different type IDs remain independently selectable. Checked rows and pre-action revalidation are keyed by **element type ID + size signature**, never type ID alone; resizing a checked instance cannot silently broaden an action to other sizes.

Highlighting selects IDs, but **hidden, cropped, occluded, phase/design-option-filtered or out-of-view elements may not visibly glow**. Revit may also impose selection restrictions. Counts do not imply all counted instances are visible. Isolate does not force-show categories/phase options, change permanent view filters, remove section boxes, expand nested content or zoom to hidden elements. Use normal view controls if the isolated result looks empty.

Both scope/filter windows contain only value snapshots. WPF search/checkbox/dropdown callbacks do not read/modify Revit. All scope reads, picking, selection and view transactions occur in the external command API context. Highlight is transaction-free; only explicit isolate/reset opens a transaction. A failed replacement rolls back both the reset and new temporary isolation together. No permanent overrides, numbering, family loading, connections or model-geometry changes occur.

## Required validation

The development environment has no .NET SDK, Windows/Revit host or test RVT. Pure inventory tests cover deduplication, exact type identity, System Type evidence (including disconnected assignments and multiple networks), exact Family filtering, multi-system deduplication, search/check sets and empty selections. They do **not** prove native API type assignments, compilation or display. Run `dotnet run --project tests/SmoothRoute.CoreTests` and build against the installed Revit 2026 API before installation. Never bypass failure with `-SkipBuild`.

Test in a disposable project:

1. **Project-wide type scope:** place the same valve/elbow family in two separate systems of the same native System Type, and in another type. With the desired System Type selected, both matching networks must count/highlight/isolate; the other type must not. Compare selected IDs and quantities to native Revit filters/schedules. Test piping and HVAC independently.
2. **Disconnected assignments:** disconnect a pipe/fitting/terminal while verifying whether Revit retains a native type assignment. A retained matching assignment must match even without a connected system instance; content with neither native evidence nor an assigned connector system must not. Custom text with the same type/name/classification must not match. Two distinct native type IDs with similar names/classifications must remain distinct.
3. **Family filter:** verify exact category/family choice across element types, similar family names, and same names in different categories. Family changes must clear old checks. Text-search changes must preserve checks and report checked totals across search-hidden rows. Clearing checks/zero results must disable Highlight/Isolate. Check filtered rows must respect **Family AND search AND the chosen System Type**.
4. **Multi-system equipment / old mode:** equipment on several systems of the same type counts once in type scope; a supported connector on a second type should also allow matching that type. In connected-system-only mode, show explicit instance choice and count only that chosen API network/terminals/base equipment. Never silently switch the two scope meanings.
5. **Highlight/isolate/reset:** verify exact checked ID sets, normal native highlight, temporary-only isolation, one-step view Undo and reset. With an existing temporary set, cancel replacement and ensure it is unchanged; accept and verify the new set. Force a transaction failure and verify restoration. Hidden/cropped/filtered members must not be misreported as visibly highlighted.
6. **Counts/content:** compare curves, accessories, fittings, terminals and equipment to known quantities; deduplicate overlapping API membership/evidence. Verify omission counts, untyped/nested/insulation scope and same-named type IDs. No Mark/numbering/parameter, permanent override or geometry edits.
7. **Lifecycle/limits:** test readonly/worksharing view restrictions, plans/perspective/family documents, active drafts, empty type lists, zero matches, very large projects and connector budgets. Explicit failure must not leave truncated results. Test scope/member deletion/retyping, multiple documents, closing/canceling dialogs, and rerunning to change scope/type.
8. **Regressions:** ensure routing, labels and their master switch, tee/tap creation, explicit finish snaps and existing connected-system isolation remain functional. Native compilation/host behavior remains unverified until these tests pass.

## Update

Close Revit and run **Update SmoothRoute**, or download the current source ZIP and run `scripts/Install-Revit.ps1` from its extracted root with the correct Revit 2026 installation path. Require successful core tests/build/install before reopening Revit.

### Required Size-filter regression

Use one pipe/valve/fitting type instantiated at several sizes across two networks of the same System Type and a third network of another type. Pick System Type + Family + Ø 50 mm; verify only matching 50 mm instance IDs count/highlight/isolate, not 25 mm instances sharing the exact type ID. Test All sizes, Family/Size changes clearing checks, current-family size choices, no results and Not available. Repeat round/rectangular/oval ducts, reducers/transitions and multi-port equipment; verify combined signatures stay distinct from single profiles and do not double-count. Test imperial-source nominal dimensions, comma-decimal locales, numeric rounding, a size change between snapshot/action, missing/invalid connectors and over-budget instances. Pre-action size revalidation must reject stale results. Native API compilation and these checks remain required; new pure grouping/formatting tests alone do not prove Revit size semantics.
