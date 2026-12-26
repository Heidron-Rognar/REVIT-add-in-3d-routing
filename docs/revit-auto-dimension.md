# Auto Dimension — MEP centerlines to grids

**Status: experimental source implementation. A full 115-source compile-only check against .NET 8.0.31 WindowsDesktop and Revit 2026.4.10 reference assemblies passes, and the Revit-free tests pass. A normal MSBuild deployment build and Revit host test remain unverified in this environment.** Test on a disposable project copy before using it on a working model.

## Use

1. Open a floor or ceiling plan view containing the project's grids and the MEP elements to dimension.
2. Choose **Add-Ins → SmoothRoute → Auto Dimension**.
3. In the window, set:
   - **Style name** — the name of the project dimension type to create or reuse.
   - **Font** — an installed font family.
   - **Font size (mm)** — from 0.5 to 50 mm.
   - The six element groups: ducts, duct fittings, duct accessories, pipes, pipe fittings and pipe accessories.
   - **X**, **Y**, or both dimension directions.
   - **Active plan view** or **All plan views**.
4. Choose **Create dimensions**. Revit creates native, view-specific dimensions in one transaction.

X dimensions target vertical grids (grids running along Y); Y dimensions target horizontal grids (grids running along X). The nearest grid in the requested direction is used. For a slanted grid, the dimension line meets the grid at the element's other plan coordinate, so the result remains an X or Y dimension rather than a diagonal nearest-point measurement. Plan-view projection uses the associated level's elevation when available instead of relying on `View.Origin`, which Revit documents as not meaningful for plan views.

## Geometry and reference behavior

- A straight pipe/duct centerline is measured at its midpoint. A fitting/accessory with a point location uses that point. Curved runs and elements without a readable straight centerline or point are skipped with a reason.
- The builder reads view-specific geometry with references enabled. For straight runs it accepts only a curve that is both collinear with and centered on the location centerline; parallel outer edges are not accepted. For fittings and accessories it uses explicit `Center (Left/Right)` / `Center (Front/Back)` family references or a point at the readable center. Grid element references and grid curve references are tried as fallbacks.
- Arbitrary strong/weak family references and generic element references are not used for MEP elements because they can resolve to an origin or an outer face. An element without an explicit usable center reference is skipped rather than silently dimensioned to the wrong geometry.
- Revit must accept the reference pair and dimension direction. If it does not, that dimension is skipped and the first few reasons are shown in the result dialog; the rest of the batch continues. No outer-face dimension is intentionally substituted for a centerline dimension.
- Only straight grid lines are considered; arc grids are skipped. Zero-length dimensions (an element already on the selected grid) are skipped.
- The command reads the current document, not linked models. “All plan views” can be slow on a large project.

## Dimension style

The add-in duplicates a usable project **linear** dimension type (preferring the default), sets `Text Font` and `Text Size`, and verifies the stored values. It never edits the default type or an existing user type:

- An existing linear type with the requested name is reused only when its font and size already match.
- If the name is already used with different settings, or by another dimension style, a unique numeric suffixed name is created.
- A later run with identical settings reuses the exact requested type or its matching numeric suffix (for example, `Axes 2`) instead of creating another suffix.
- If Revit substitutes the font or does not retain the requested size, creation stops with an error instead of claiming the requested style was applied.

One Undo removes the dimensions created by the command and any new dimension type created by that run.

## Validation performed here

- **203 Revit-free geometry/settings tests passed**, including numeric style-name reuse.
- The full **115-source add-in compile-only check** passed against .NET 8.0.31 WindowsDesktop and Revit 2026.4.10 references with **209 references, 0 warnings and 0 errors**. This includes the Auto Dimension WPF window and command.
- C# syntax (116 files), Revit MEP imports (115 files), both project XML files, all 30 ribbon assets, and `git diff --check` passed.

The .NET reference set came from a GitHub-hosted NuGet cache rather than a normal authenticated restore, so this is not a validated restore or deployment build. These checks do not validate WPF rendering, native add-in loading/deployment, reference behavior inside Revit, font substitution, or transaction/Undo behavior.

## Required Revit 2026 host checks

1. Build `revit/SmoothRoute.Addin/SmoothRoute.Addin.csproj` against the installed Revit 2026 API with **0 errors**, run the Revit-free core tests, and install through the normal installer.
2. Restart Revit and verify the **Auto Dimension** ribbon button, 16/32 px artwork and illustrated tooltip.
3. In a disposable project, run each enabled category separately: duct, duct fitting, duct accessory, pipe, pipe fitting and pipe accessory. Confirm that created dimensions reference the element center/centerline and the intended grid, not an outer face.
4. Test horizontal and vertical runs, a slanted grid, both X and Y directions, and active-view versus all-plan-views scope. Confirm the displayed values and view-specific placement.
5. Create a style with a custom name, installed font and size. Run again with identical settings and confirm reuse; include a conflicting existing type to exercise numeric-suffix reuse. Change the font/size and confirm a unique type is created without modifying the first type or the project default.
6. Test curved ducts/pipes, vertical runs in plan, arc grids, an element already on a grid, missing grids, and missing enabled elements. Confirm clear skip/error messages and no unintended model changes.
7. Undo once and confirm all dimensions from the run (and any new type) are removed. Test a read-only/workshared project and confirm the command rejects it safely.

The Revit-free tests cover settings validation, mm-to-feet conversion, grid classification, nearest-grid selection and axis-specific intersections. The compile-only check verifies source/API signatures against the downloaded references, but it does **not** prove geometry-reference validity, dimension placement, font substitution or transaction behavior; those require the normal build and host checks above.
