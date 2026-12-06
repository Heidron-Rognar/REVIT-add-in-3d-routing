# SmoothRoute browser lab

A local sample-geometry simulator for the native Revit add-in's open-end pipe extension workflow. **It does not access Revit, load RVT models, create actual fittings, or prove physical connectivity.**

## Run

Use Node.js 22.18+ or Node.js 24 LTS and npm:

```bash
npm ci
npm run dev
```

Open the address printed in the terminal. Vite binds to `0.0.0.0` for Arena live previews and permits `.e2b.app` preview hosts. No backend or localhost API calls are used. A dev server may be reachable by other computers on your local network; use it only on a trusted network.

## Workflow

- **Sample pipes:** P-001 is DN100 hydronic supply with a connected A end and open B end. P-002 is DN150 hydronic return with two open ends. These are fixtures, not imported project data.
- **Select a source:** use the model panel's endpoint buttons or click a connector sphere in the viewport. Clicking an occupied endpoint displays a validation error, never silently switches ends. Selecting a different source replaces the draft with a 3 m outward preset.
- **Inherited properties:** source type, system, diameter, reference level and anchor are locked, matching the native extension mode. Choose the other sample pipe to try a different size/system.
- **Draw route (Tab planes):** click Draw route above the viewport. This saves the previous draft and starts at the source connector. Left-click places a snapped point; the next plane always passes through the **last accepted point**, not the original source. The colored grid shows the active XY, XZ or YZ plane. While the viewport has focus, **Tab** cycles forward, **Shift+Tab** cycles backward, **Enter** finishes the clicked draft, **Esc** restores the previous draft/visibility, and **Backspace** removes the last point. Finishing does not create a route: review it and click Create simulated route. A live cursor segment is only a preview; it is not accepted by Enter. The source anchor cannot be removed. The snap dropdown is relative to the last point; Ortho locks to the dominant axis in the active plane. Hold Alt while left-dragging to orbit during routing; right-drag pans. If the plane is edge-on to the camera, the app refuses the unstable pick and asks you to orbit or use Isometric. Touch users can use the visible Cycle plane, Point, Finish and Cancel controls. Start drawing is unavailable without WebGL.
- **Keyboard focus:** only the focused drawing viewport consumes these shortcuts while drawing. Tab in text fields/buttons retains ordinary focus navigation. Click the drawing area to regain focus (the click also places a point); use Enter/Esc or the visible buttons to leave routing mode. Selecting another source, choosing a preset or editing the XYZ form abandons the interactive session in favor of that action. No global keyboard hook is installed.
- **XYZ editor:** coordinates are relative to the selected connector, in millimetres, following internal-style XYZ axes with Z up. Every row is relative to the same anchor, not the previous point. Start with `0, 0, 0`. Use decimal points.
- **Presets:** Straight follows the source's outward direction. 90° turn and 3D rise use fixed internal-axis examples; validation can reject an example if it reverses into a differently oriented generated pipe.
- **Step builder:** adds a positive or negative axis step from the last draft point. The first row stays at the anchor. “Start again at anchor” clears the path so you can build from scratch.
- **Review:** short/duplicate segments, exact reversals, invalid coordinates, occupied sources and point limits are checked. Straight runs are merged for preview/creation. These are geometric checks only.
- **Create:** adds a simulated route and consumes the source endpoint. The new route's final straight segment provides a selectable open B end for further extensions. The last end is automatically selected; draft visibility is switched off to distinguish the committed route from the next potential extension.
- **Undo:** reverses the latest simulated transaction, reopens its source endpoint and restores the removed route as a draft. Use the Undo button or Ctrl/Cmd+Z outside text inputs. Inside inputs, normal text undo is preserved.
- **Reset:** asks for confirmation, then restores the fixtures and initial draft. It does not affect native Revit projects.
- **Export:** downloads JSON with `simulationOnly: true`, millimetre geometry, source identities and inherited properties. **There is no importer in the native add-in and no browser import/persistence feature.** Reloading clears the session. Export is for inspecting/sharing geometry, not automatically opening it in Revit.

Viewport navigation: left-drag or one finger to orbit; right-drag or two fingers to pan; wheel or pinch to zoom. Use the camera preset buttons, Fit model and Toggle grid. Without WebGL, a clear fallback message is displayed and the form-based simulation still works.

The selected route is teal while drafting, created routes are blue, and existing pipes are gray. Fitting collars/spheres are deliberately **schematic markers**, not accurately sized union/elbow geometry. The sample's occupied endpoint is marked as a fixture state; upstream equipment is not modeled.

## Validation scope

The TypeScript route helpers mirror the basic C# parsing/normalization and initial union-versus-elbow classification. Unlike Revit, the browser has no Autodesk short-curve tolerance or fitting solver: it uses a fixed 3 mm minimum. The demo limits input to 200 points, offsets to ±100,000 mm, and absolute coordinates to ±150,000 mm for a navigable scene. It does not check self-intersections, obstacles, real systems, valid family angles/sizes, orientation, trimming, sloped-pipe requirements, or fitting clearances. A passing browser route can fail in Revit.

## Build and test

```bash
npm test                    # Node geometry/model tests; no browser or Revit required
npm run typecheck           # App and test TypeScript checks
npm run build               # Type checking + self-contained Vite production build
npm run preview -- --port 4173
```

Integration tests use Playwright/Chromium:

```bash
npx playwright install chromium
# On a fresh Linux machine, Playwright may also need OS browser dependencies:
# npx playwright install --with-deps chromium
npm run test:e2e
```

Tests start a Vite server on port 5173 or reuse an existing local one. `PLAYWRIGHT_CHROMIUM_EXECUTABLE` optionally selects an already-installed Chromium. Headless software rendering flags are set in `playwright.config.ts`. Test output/screenshots are ignored under `.cache/`.

Automated coverage includes click-to-route with horizontal and vertical plane changes, last-point anchoring, cursor preview, scoped Tab/Shift+Tab handling, cancellation restoration, WebGL rendering, 3D endpoint selection, camera/grid/preview controls, occupied/invalid/reversing routes, chained extension and undo, negative-direction and vertical step building, simulation-only export, reset confirmation, help keyboard dismissal/focus, mobile overflow/layout, and the no-WebGL fallback. Native Revit compilation/integration testing remains separate; see `revit/README.md`.

## Architecture

- `src/routing.ts`: pure millimetre geometry, source occupancy, generated endpoints and route validation.
- `src/planes.ts`: routing planes, cycle order and anchor-relative Ortho/snapping.
- `src/App.tsx`: local session state, transaction-like undo, form validation and JSON download.
- `src/Viewport.tsx`: Three.js rendering, OrbitControls, camera fitting and endpoint raycasting, with resource disposal.
- `tests/browser/routing.test.ts`: Node unit tests.
- `tests/browser/workflow.spec.ts`: browser workflow tests.

No connector, credential, backend, cloud model service or Revit bridge is used. Fonts are served from installed npm packages and embedded in the production build. Dependencies are fetched during installation only; a built page does not depend on external font/CDN services.
