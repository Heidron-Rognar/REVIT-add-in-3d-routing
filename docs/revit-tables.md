# SmoothRoute tables — Revit 2026 (experimental)

The **Table** ribbon command is a draft saved-table workflow for orthographic 3D views, 2D views, and sheets. It is intended for plotted annotations and revisions, not for the temporary DirectContext3D labels used by 3D Routing.

**Validation status:** the pure model/layout/persistence code has Revit-free regression cases, but this Linux authoring environment has no .NET SDK or Revit host. Native compilation, WPF rendering, Revit geometry creation, dragging, save/reopen, Undo, and plotting have **not** been validated in Revit. Do not treat a successful C# parse or the Revit-free tests as proof that the feature works in the host.

## Create and edit

1. Open a writable project outside any Revit edit mode. Open an orthographic 3D view, a plan/section/elevation/drafting view, or a sheet.
2. Choose **Add-Ins → SmoothRoute → Table → Create table**.
3. Enter the initial row and column counts. The editor supports arbitrary cell text (including line breaks), adding/removing rows and columns, dragging the narrow column splitters, and per-cell horizontal Left/Center/Right/Justify and vertical Top/Center/Bottom alignment.
4. Choose **Create table**, then pick the table's top-left corner with snapping disabled. The new table is selected after creation so it can be moved with Revit's normal Modify/move tools.
5. To revise a saved table, choose **Table → Edit existing table**, then select the table or any member of its detail group. Open the table's original view if Revit asks for it. The editor loads the saved cells, sizes, and alignment; **Save revisions** rebuilds the table in one transaction.
6. **Table → Delete table** removes the selected table with one Undo step.

The table data is stored in Revit extensible storage on the native controller: a `DirectShape` for a 3D model table, or the detail `Group` for a 2D/sheet table. No sidecar JSON file is required. The payload contains the cell model, placement, original view axes/scale, and stable Revit `UniqueId` references for the owner view and (for annotation tables) the grid anchor. Numeric element IDs are retained as a fallback.

## Representation by view

### Orthographic 3D

- The grid and text are saved as curves in a Generic Model `DirectShape` using `WireframeBuilder`.
- WPF `FormattedText.BuildGeometry` supplies glyph outlines, including font fallback and text shaping. WPF flattens those outlines to line segments for Revit.
- The table keeps its original view-plane axes and 3D scale when revised, even if the current camera was orbited. It is model geometry, not a native `TextNote`, and it does not automatically become a sheet annotation.
- Moving the `DirectShape` with Revit is the intended dragging mechanism. Revision uses its saved bounds to follow a normal translation and rejects apparent rotation/resizing rather than silently changing orientation.
- Long text can create many curves. The builder has a 100,000-geometry-object guard and rolls back if Revit cannot create the shape. Font rasterization, Unicode fallback, curve tolerance, display style, occlusion, and performance need host testing.

### 2D views and sheets

- Cells use native view-specific `TextNote` elements and the grid uses native `DetailCurve` elements. They are grouped as a detail group so Revit can drag the whole table.
- Revit text notes do not expose a native Justify enum. Justified cells are laid out as measured word notes; intermediate wrapped lines are stretched between the usable edges, and each paragraph's final line uses natural spacing. Overlong words are rejected with a request to widen the column.
- Revising an annotation table ungroups the old instance, deletes its old members, creates the revised table, and writes new storage in the same rollback-protected transaction. `UngroupMembers` invalidates the old group reference; the implementation uses the returned member IDs.
- Editor line breaks are converted to Revit's vertical-tab soft line break (`\v`), because a literal LF (`\n`) is not accepted by Revit text notes. Explicit vertical tabs are preserved. Justified word layout collapses runs of whitespace between words; use non-justified alignment when exact whitespace layout matters.
- A copied detail group is rejected for revision when its saved anchor does not belong to that group. This prevents an edit from finding and rebuilding around the original group's anchor. A copied/multi-instance group, worksharing ownership, a missing view, or a view that cannot accept the annotation geometry can make the operation fail. The transaction is intended to roll back rather than leave a partial table; this must be tested in a disposable workshared project.
- Sheet placement uses sheet/view coordinates and paper-space text widths. Print scale, title-block overlap, viewport overlap, and actual PDF/plot output need host validation.

## Limits and deliberately unsupported behavior

- Perspective 3D, view templates, schedules, family documents, read-only projects, and active Revit edit modes are rejected.
- There is no custom drag jig. Dragging relies on Revit's native move behavior for a `DirectShape` or detail group; it is not implemented by moving individual cells.
- The 3D representation is not editable as native Revit text after creation. Use **Edit existing table** to regenerate it from the saved cell model.
- The 2D/sheet representation is view-specific. Moving a table does not copy it to another view or sheet.
- No external file, cloud service, or add-in session state is needed to retain the saved cell data. Copy/paste and group associativity can duplicate or detach tables and require explicit testing.
- The editor's row heights are minimums. Wrapped text can make a native row taller; this is intentional so text is not clipped.

## Required native checks

Run the normal Windows build and Revit-free tests first:

```powershell
dotnet run --project tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj
.\scripts\Build-Revit.ps1 -RevitInstallDir 'C:\Program Files\Autodesk\Revit 2026'
```

Then use a disposable Revit 2026 project and verify all of the following; none of these host checks has been performed in the authoring environment:

1. Build/load the add-in and confirm the Table button and icon appear without startup errors.
2. Create tables in an orthographic 3D view, a floor plan, a section/elevation, a drafting view, and a sheet. Check initial dimensions, arbitrary Unicode/multiline text, every alignment, splitter resizing, and added/removed rows and columns.
3. Move each table with Revit's normal Modify tools. Confirm the whole table moves, not just one cell or one grid line. Orbit a 3D view and change zoom/scale; confirm the saved table's orientation and revision behavior are understandable.
4. Save, close, and reopen the RVT (and restart Revit). Use **Edit existing table** on both a `DirectShape` and a detail-group member. Confirm text, alignment, dimensions, and position survive.
5. Revise each representation, including adding a row/column and changing Justify. Confirm one Undo restores the previous complete table and Redo restores the revision. Force a failure and confirm rollback leaves no partial elements or storage.
6. Delete and Undo/Redo; test copying/pasting a table and a multi-instance detail group. Check for duplicate IDs, orphaned group types, or unintended associativity.
7. Plot/export the 3D view, 2D views, and sheet to PDF. Check text glyph shapes, wrapping, alignment, line weights, scale, clipping, and overlap. Confirm the 3D vector table appears in the intended plotted view and that sheet annotations appear at the intended paper size.
8. Test worksharing/read-only ownership, a missing original view, a deleted anchor, and active group/sketch edit modes. Confirm safe errors and no partial writes.
9. Test long and unusual text (Unicode fallback, tabs, explicit line breaks, very long words, and large tables) for performance and geometry limits.

The existing `docs/revit-3d-annotations.md` limitations for temporary routing labels are separate and do not describe this saved-table implementation.
