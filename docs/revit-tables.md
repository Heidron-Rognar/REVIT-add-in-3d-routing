# SmoothRoute tables — Revit 2026 (experimental)

The **Table** ribbon command is a draft saved-table workflow for orthographic 3D views, 2D views, and sheets. It is intended for plotted annotations and revisions, not for the temporary DirectContext3D labels used by 3D Routing.

**Validation status:** the pure model/layout/persistence code has Revit-free regression cases, but this Linux authoring environment has no .NET SDK or Revit host. Native compilation, WPF rendering, Revit geometry creation, dragging, save/reopen, Undo, and plotting have **not** been validated in Revit. Do not treat a successful C# parse or the Revit-free tests as proof that the feature works in the host.

## Create and edit

1. Open a writable project outside any Revit edit mode. Open an orthographic 3D view, a plan/section/elevation/drafting view, or a sheet.
2. Choose **Add-Ins → SmoothRoute → Table → Create table**.
3. Enter the initial row and column counts. The editor supports arbitrary cell text (including line breaks), adding/removing rows and columns, dragging the header-edge handles to resize adjacent rows or columns, a **Whole table scale** control (50–200%) that scales cell dimensions and text together, and independent font family, bold, italic, and text color controls (preset color swatches in the color picker, with manual RGB entry still available). Drag a row number or column letter header body to reorder that row or column with its contents and size. Header-edge resizing leaves font size unchanged; text may wrap or extend beyond a deliberately small cell. **Ctrl+drag** selects a rectangular range, a whole row, a whole column, or the entire table; **Select all table**, **Select row**, and **Select column** are also available. Horizontal Left/Center/Right/Justify and vertical Top/Center/Bottom alignment, font controls, color, and **Use project default** apply to the selection. **Copy to row** and **Copy to column** duplicate the focused cell's text, alignment, and formatting into every cell in that row or column, with independent style copies. Dragging the blue fill handle at the bottom-right corner of the focused cell or selection fills the dragged-over cells — the row below, the column to the right, a rectangle toward a corner (including the whole table), or backwards up/left — with tiled copies of the source cells' content and formatting (Esc cancels the drag). **Ctrl+C** copies the focused cell or selected range (content, alignment, and formatting; also as tab-separated text for other applications) and **Ctrl+V** pastes it at the focused cell, tiling into a selected range when one is selected; paste is clipped at the table edge, so add rows/columns first to fit more. Ctrl+C with text selected inside a cell, and Ctrl+V of plain (non-tabular) clipboard text, keep normal text-editing behaviour in that cell.
4. Choose **Create table**, then pick the table's top-left corner with snapping disabled. The new table is selected after creation so it can be moved with Revit's normal Modify/move tools.
5. To revise a saved table, choose **Table → Edit existing table**, then select the table or any member of its detail group. Open the table's original view if Revit asks for it. The editor loads the saved cells, sizes, scale, and alignment; **Save revisions** rebuilds the table in one transaction.
6. **Table → Delete table** removes the selected table with one Undo step.

The table data is stored in Revit extensible storage on the native controller: a `DirectShape` for an unstyled 3D model table, a model `Group` for a colored 3D table, or the detail `Group` for a 2D/sheet table. No sidecar JSON file is required. The payload contains the cell model, optional per-cell styles, the whole-table scale factor, manual fixed-row-height mode, placement, original view axes/view scale, and stable Revit `UniqueId` references for the owner view and grid anchor. Numeric element IDs are retained as a fallback. Current payloads use version 2; readable version-1 payloads are migrated with explicit Segoe UI, black, regular defaults for cells that had no style. Those migrated defaults are marked as legacy defaults so editing only text does not unexpectedly restyle the old native table; choosing a new font or color makes the override explicit.

## Representation by view

### Orthographic 3D

- With no non-black cell color, the grid and text are saved as curves in one Generic Model `DirectShape` using `WireframeBuilder`, preserving the original representation.
- Each distinct non-black RGB value gets a separate vector-text `DirectShape`; projection/cut line color overrides are applied to those members in the original 3D view, and the members are grouped so the table can be dragged as one table. Black/default text stays in the original-shape path.
- WPF `FormattedText.BuildGeometry` supplies glyph outlines using each cell's font family, bold, and italic settings. WPF flattens those outlines to line segments for Revit; the brush does not by itself prove Revit color persistence.
- The table keeps its original view-plane axes and 3D scale when revised, even if the current camera was orbited. It is model geometry, not a native `TextNote`, and it does not automatically become a sheet annotation.
- Moving the `DirectShape` or colored model group with Revit is the intended dragging mechanism. Revision follows a normal translation using the saved bounds or grid anchor and rejects apparent rotation/resizing rather than silently changing orientation.
- Long text can create many curves. The builder has a 100,000-geometry-object guard and rolls back if Revit cannot create the shape. Font rasterization, Unicode fallback, curve tolerance, display style, occlusion, override survival after grouping, and performance need host testing.

### 2D views and sheets

- Cells use native view-specific `TextNote` elements and the grid uses native `DetailCurve` elements. They are grouped as a detail group so Revit can drag the whole table.
- Layout and `TextNote` sizes are paper units, but detail-curve points and `TextNote.Coord` are model coordinates. In a scaled plan/section/elevation the paper offsets are therefore multiplied by the view scale (model feet per paper foot, e.g. ×100 at 1:100) before placement; sheets and 1:1 drafting views use scale 1. This keeps the grid and the text at the same plotted size in scaled views instead of collapsing the grid to 1:1 model size with overlapping text around the picked point. Changing a view's scale after creation does not rescale the detail-curve grid (Revit rescales annotations such as text automatically, but not detail lines), so use **Edit existing table** to rebuild the grid at the new scale.
- A cell with an explicit style gets a duplicated `TextNoteType` for its distinct font family/color/bold/italic combination and table scale. The project's default `TextNoteType` is never mutated; default-style text is duplicated only when whole-table scale differs from 100%. The builder reads the duplicated type back and rejects a rejected parameter or font substitution instead of silently laying out with a different style.
- Revit text notes do not expose a native Justify enum. Justified cells are laid out as measured word notes using the actual duplicated type; intermediate wrapped lines are stretched between the usable edges, and each paragraph's final line uses natural spacing. Overlong words are rejected with a request to widen the column.
- Revising an annotation table ungroups the old instance, deletes its old members, creates the revised table, and writes new storage in the same rollback-protected transaction. `UngroupMembers` invalidates the old group reference; the implementation uses the returned member IDs.
- Editor line breaks are converted to Revit's vertical-tab soft line break (`\v`), because a literal LF (`\n`) is not accepted by Revit text notes. Explicit vertical tabs are preserved. Justified word layout collapses runs of whitespace between words; use non-justified alignment when exact whitespace layout matters.
- A copied detail group is rejected for revision when its saved anchor does not belong to that group. This prevents an edit from finding and rebuilding around the original group's anchor. A copied/multi-instance group, worksharing ownership, a missing view, or a view that cannot accept the annotation geometry can make the operation fail. The transaction is intended to roll back rather than leave a partial table; this must be tested in a disposable workshared project.
- Sheet placement uses sheet/view coordinates and paper-space text widths. Print scale, title-block overlap, viewport overlap, and actual PDF/plot output need host validation.

## Limits and deliberately unsupported behavior

- Perspective 3D, view templates, schedules, family documents, read-only projects, and active Revit edit modes are rejected.
- There is no custom drag jig. Dragging relies on Revit's native move behavior for a `DirectShape`, model group, or detail group; it is not implemented by moving individual cells.
- The 3D representation is not editable as native Revit text after creation. Use **Edit existing table** to regenerate it from the saved cell model. Per-cell color is view-specific and requires the original 3D view; it is not a guarantee for every other view or plot style.
- Duplicated `TextNoteType` elements are reusable by style and table scale but are not garbage-collected when a table is deleted. Do not rename or edit a SmoothRoute-generated type while its table is in use; the native checks should confirm the intended type lifecycle.
- The 2D/sheet representation is view-specific. Moving a table does not copy it to another view or sheet.
- No external file, cloud service, or add-in session state is needed to retain the saved cell data. Copy/paste and group associativity can duplicate or detach tables and require explicit testing.
- Rows auto-fit wrapped content until the user manually resizes a row. Manual row resizing is saved as a fixed height; text keeps its font size and can wrap or extend outside the grid rather than forcing the row back open. Revit text notes have a native minimum width, so extremely narrow annotation cells can show text beyond their cell boundary.

## Required native checks

Run the normal Windows build and Revit-free tests first:

```powershell
dotnet run --project tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj
.\scripts\Build-Revit.ps1 -RevitInstallDir 'C:\Program Files\Autodesk\Revit 2026'
```

Then use a disposable Revit 2026 project and verify all of the following; none of these host checks has been performed in the authoring environment:

1. Build/load the add-in and confirm the Table button and icon appear without startup errors.
2. Create tables in an orthographic 3D view, a floor plan, a section/elevation, a drafting view, and a sheet. Include a scaled plan/section (e.g. 1:100 or 1/4" = 1'-0", not only 1:1 drafting/sheet views) and confirm the grid and text have the same plotted size with no overlapping cell text, then change that view's scale, revise the table with **Edit existing table**, and confirm the rebuilt grid again matches the text. Check initial dimensions, arbitrary Unicode/multiline text, every alignment, header-edge resizing of both rows and columns (including fixed-height overflow), whole-table scaling (including text size), header-body row/column reordering, and added/removed rows and columns.
3. Move each table with Revit's normal Modify tools. Confirm the whole table moves, not just one cell or one grid line. For a colored 3D table, move the model group and then revise it; confirm the grid anchor follows the move. Orbit a 3D view and change zoom/scale; confirm orientation and revision behavior are understandable.
4. Save, close, and reopen the RVT (and restart Revit). Use **Edit existing table** on an unstyled `DirectShape`, a colored model-group member, and a detail-group member. Confirm text, styles, alignment, dimensions, whole-table scale, and position survive.
5. In a disposable project, create adjacent cells with different installed fonts, bold/italic combinations, and RGB colors in both 3D and a sheet/2D view. Read each duplicated `TextNoteType` and confirm the project default type is unchanged. Deliberately choose an unavailable font and confirm the add-in reports substitution rather than silently accepting it.
6. Revise each representation, including adding a row/column, changing font/color, and changing Justify. Test fill-handle dragging in each direction (row below, column right, rectangle to a table corner, and backwards up/left, plus Esc-cancel) and Ctrl+C/Ctrl+V cell copy/paste (single cell, range onto a differently sized selection, paste clipped at the table edge, and paste of tab-separated text copied from a spreadsheet), confirming text, alignment, and formatting travel together and pasted cells stay independent when edited afterwards. For justified cells with different fonts, confirm actual word widths, wrapping, line heights, and intermediate-line spacing. Confirm one Undo restores the previous complete table and Redo restores the revision. Force a failure and confirm rollback leaves no partial elements or storage.
7. Delete and Undo/Redo both model-group and detail-group tables; test copying/pasting a table and a multi-instance detail group. Check for duplicate IDs, orphaned group types, lost color overrides, or unintended associativity.
8. Plot/export the 3D view, 2D views, and sheet to PDF. Check text glyph shapes, font substitution, wrapping, alignment, colors, line weights, scale, clipping, and overlap. Confirm the 3D vector table appears in the intended plotted view and that sheet annotations appear at the intended paper size.
9. Test worksharing/read-only ownership, a missing original view, a deleted anchor, and active group/sketch edit modes. Confirm safe errors and no partial writes.
10. Test long and unusual text (Unicode fallback, tabs, explicit line breaks, very long words, and large tables) for performance and geometry limits.
11. Open a version-1 saved table payload and confirm migration supplies explicit Segoe UI/black/regular styles without losing existing text, placement, or the earlier `SmoothRouteTables` schema/GUID behavior. Save/reopen it again as version 2 and revise it.

The existing `docs/revit-3d-annotations.md` limitations for temporary routing labels are separate and do not describe this saved-table implementation.
