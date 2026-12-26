# SmoothRoute ribbon icons and illustrated tooltips

Every current button in **Add-Ins → SmoothRoute** now has distinct **16×16 / 32×32 PNG artwork**, plus a **256×144 illustration in its expanded tooltip**. Hover and pause over a button to see its description/preview (Revit tooltip settings and timing apply). These are explanatory illustrations, not live model screenshots.

| Icon | Ribbon command / current state | Meaning |
| --- | --- | --- |
| ![New route](../revit/SmoothRoute.Addin/Resources/Ribbon/create-route-32.png) | **Create Route** | A bent run with a plus: start a new pipe, duct or conduit using the original pad/offset workflow. |
| ![Extend pipe](../revit/SmoothRoute.Addin/Resources/Ribbon/extend-pipe-32.png) | **Extend Pipe** | Existing gray pipe continuing toward an arrow: extend an open pipe endpoint. |
| ![3D routing](../revit/SmoothRoute.Addin/Resources/Ribbon/routing-3d-32.png) | **3D Routing** | A route inside an isometric cube: new routes, open-end connections and mid-run branches in the actual 3D viewport. |
| ![Length labels](../revit/SmoothRoute.Addin/Resources/Ribbon/labels-32.png) | **3D Labels** | Dimension/length marks: add/remove element-linked length labels. |
| ![Labels on](../revit/SmoothRoute.Addin/Resources/Ribbon/labels-on-32.png) | **Labels ON** | Eye with a check: labels are currently enabled; click to hide them. |
| ![Labels off](../revit/SmoothRoute.Addin/Resources/Ribbon/labels-off-32.png) | **Labels OFF** | Slashed eye: labels are currently hidden; click to show them. |
| ![System family filter](../revit/SmoothRoute.Addin/Resources/Ribbon/system-families-32.png) | **System Families** | Funnel with a list: filter Family + System Type + Size, count, highlight or temporarily isolate matches. |
| ![Editable table](../revit/SmoothRoute.Addin/Resources/Ribbon/table-32.png) | **Table** | Editable grid with a draggable column boundary: saved tables in 3D, 2D or sheets. |
| ![Auto Dimension](../revit/SmoothRoute.Addin/Resources/Ribbon/auto-dimension-32.png) | **Auto Dimension** | Two grids, a pipe centerline and an X dimension: native MEP-center-to-grid dimensions with editable style, font and size. |

| ![Split With Gap](../revit/SmoothRoute.Addin/Resources/Ribbon/bom-trim-32.png) | **Split With Gap** | Red finite cutting stroke and two separated blue pieces with a gray fitting: 1 mm along-run gap, keep BOTH sides of crossing straight native pipe/duct/conduit runs. Two-click native-snap input and a live any-direction finite segment; visible projected centerline intersections qualify, including horizontal runs crossed by a vertical stroke; fittings/accessories stay, no yellow overrides. |

The **Labels ON/OFF** button changes its small/large icon, tooltip illustration, text and explanatory tooltip together. The image represents the **current state**; tooltip text explains what clicking will do. The routing-panel visibility checkbox and the alternate 3D Labels menu update the same artwork. Shapes and retained button text distinguish states, not just color.

## Packaging / maintenance

- Original artwork is authored as reproducible vector drawing commands in `scripts/Generate-RibbonIcons.py`; there are no downloaded icon packs or model screenshots.
- Thirty RGBA PNG assets are committed under `revit/SmoothRoute.Addin/Resources/Ribbon/`: ten command/state designs, each with small, large and tooltip images. Ribbon icons have transparent backgrounds and contrasting outlines; tooltip cards have their own dark background.
- `SmoothRoute.Addin.csproj` embeds them with manifest names `SmoothRoute.Ribbon.<filename>.png`. `RibbonImages` reads the assembly stream, decodes with `BitmapCacheOption.OnLoad`, freezes and caches each bitmap before disposing the stream. Image paths do not depend on the current directory or extracted ZIP location.
- Existing Windows build/install/update scripts need **no new dependency or file-copy rule**. The same DLL carries the artwork. Users do not need Python, Pillow, SVG support, internet image downloads or a separate asset folder.
- Cosmetic image-loading failure is traced but does not prevent the add-in from starting or change button actions. Text/descriptions remain the fallback. Existing command IDs, shortcut bindings, routing and counting/filtering behavior are unchanged; Split With Gap retains the former Floor BOM Trim command ID and has its own explicit transaction/confirmation workflow.

To regenerate or verify artwork (developer-only, not part of installation):

```text
python -m pip install Pillow==11.3.0
python scripts/Generate-RibbonIcons.py
python scripts/Generate-RibbonIcons.py --check
```

The check validates the exact asset set, PNG sizes/RGBA pixels, deterministic artwork and distinct ON/OFF states. The script uses Pillow's bundled font for tooltip captions, not a machine-specific font path.

## Validation status and required Revit checks

Asset generation/checks, image review on light/dark backgrounds, C# syntax/static resource checks and browser regressions can run in the development sandbox. **No Windows/.NET SDK/Revit host is available here**: none of those checks prove native API compilation, manifest embedding or the final ribbon/tooltip appearance. Build against the user's actual Revit 2026 API and test on a disposable project copy.

1. Install through the normal build/installer/updater. Restart Revit and verify every ribbon button has the correct large image, including **Auto Dimension**. Test small/collapsed ribbon layouts as well. Confirm command names/shortcuts and availability are unchanged.
2. Hover over each command and wait for the expanded tooltip. Verify its explanatory image matches the command and its text is readable/not clipped. Check both ON/OFF tooltip previews and normal Revit tooltip settings.
3. Test light/dark Revit themes and 100% / 150% / 200% display scaling; inspect transparent edges, clarity, contrast and image scaling. Native ribbon DPI behavior is not guaranteed by source image sizes alone.
4. Toggle labels via the ribbon, the routing-panel checkbox and the alternate menu. Text, current-state icon and hover image must remain synchronized without changing the existing session-wide visibility semantics or saved membership. Test toggles during a suspended draft, view/document changes and restart (default ON).
5. Run each ribbon command, including Auto Dimension, and verify artwork has not changed behavior, focus, model writes or Undo. Test an installation after deleting/moving the extracted source folder: artwork must still work from the installed DLL.
6. If debugging a missing image, inspect assembly manifest resources and trace output. A deliberately missing/corrupt image should leave the command usable with text/tooltips instead of failing add-in startup. Restore all resources before release.
