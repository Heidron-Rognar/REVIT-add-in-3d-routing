# Headless pre-flight (GitHub Actions)

Every push and pull request runs `.github/workflows/ci.yml`. The point is to catch the
cheap mistakes **without opening Revit**: broken C#, regressed geometry, a draft that
accepts what validation rejects, a browser-lab type error.

## What runs

| Job | Runner | Command | Proves |
| --- | --- | --- | --- |
| **Core checks (Revit-free)** | ubuntu-latest + .NET 8 | `dotnet run -c Release --project tests/SmoothRoute.CoreTests` | Geometry/decision checks: in-draft pipe and duct size edits, transition constraints, route normalisation, plane + Ortho + diagonal snapping, compass locks, viewport draft accept/undo, branch pick projection, **45°/90° branch angles, wye snapping, wye + finish pre-flight advisors, and the suggestion-routing engine (elbow/45°/length scoring, terminal approach rules, 90°/45°-only bends, detour routes, requested fitting counts, clash clearance for runs, insulation and bodies, fitting-sized legs, the 45°/90°/both bend modes, 45°-only corner cutting, lead room for the source/target fittings, union/elbow source pre-flight, pipe lengthening)**, BOM state comparisons, table cell editing/cloning, independent text styles, row/column copy with independent formatting, row/column changes, wrapping/justification/alignment, Revit-safe line breaks, saved-table payload validation, and explicit legacy-style migration |
| **C# syntax** | ubuntu-latest + Python 3.12 | `python scripts/check-csharp-syntax.py` then `python scripts/check-revit-usings.py` | Every `revit/**` and `tests/**` `.cs` file still parses (tree-sitter), and files using `Pipe`/`Duct`/`Conduit` in type position import their Revit namespace (the CS0246/CS0122 class of error a host build would otherwise catch) |
| **Browser lab** | ubuntu-latest + Node 22 | `npm ci && npm run typecheck && npm test` | The Vite/React lab typechecks and its routing tests pass |

All three are dependency-free of Autodesk: no secrets, no activation, no Revit install.

## See the results without installing anything

Nothing here needs Revit — not the runner, not your PC.

1. **In GitHub (no local install at all):** open
   [Actions → CI](https://github.com/Heidron-Rognar/REVIT-add-in-3d-routing/actions/workflows/ci.yml).
   Each row is a commit. Click one, and the run page shows a **summary per job** — result, how
   many checks passed, and what each job does and does not prove — with the full log one click
   further down.
2. **On demand, without pushing a commit:** on that page press **Run workflow** (branch `main`,
   or your own branch). That is the `workflow_dispatch` trigger; it tests the branch as it stands
   right now.
3. **On your PC, no Revit needed:** the .NET 8 SDK is enough for the core checks, Node 22 for the
   browser lab. See *Reproduce locally* below. The browser lab also has an interactive mode
   (`npm ci` then `npm run dev`) where you can click through the routing geometry in a browser.
4. The README shows a **CI badge** for `main`; green means the headless half is happy.

CI still cannot compile the add-in itself (no Autodesk DLL on a hosted runner), so a green run is
a necessary but not sufficient signal — see the next section.

## What it can **not** prove

`RevitAPI.dll` / `RevitAPIUI.dll` are licensed and cannot be installed on a hosted
runner, so the add-in project itself is **not compiled in CI**. That means CI cannot
catch a wrong Revit API signature, a missing member, or anything about real fitting
content, connector behaviour, transactions or the ribbon. Those remain the in-host
smoke tests in [tee/wye branching](revit-tee-branch.md),
[viewport routing](revit-viewport.md), [destination snapping](revit-destination-snapping.md),
[pipe taps](revit-pipe-taps.md), [ducts](revit-duct-connections.md),
[conduits](revit-conduits.md) and [family connectors](revit-family-connectors.md).

Practical rule: **CI tells you whether the logic and the text of the code are still
sane; Revit tells you whether the API and the project content accept it.**

## Reproduce locally

```bash
# Revit-free behaviour checks (needs the .NET 8 SDK, no Revit)
dotnet run --project tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj

# C# syntax only (needs Python 3 + pip install tree_sitter tree_sitter_c_sharp)
python scripts/check-csharp-syntax.py

# Revit MEP namespace heuristic (no dependencies)
python scripts/check-revit-usings.py

# Browser lab
npm ci && npm run typecheck && npm test
```

On Windows the first command is also the first step of `scripts/Build-Revit.ps1`, so a
local add-in build already refuses to continue when the core checks fail.

## Keeping the headless layer useful

The checks work because geometry and *decisions* live in files with no Autodesk imports
(`RouteGeometry`, `ViewportGeometry`, `ViewportPlanes`, `BranchGeometry`,
`JunctionContent`, `DestinationGeometry`, `DuctGeometry`, `PipeTapGeometry`,
`ConduitGeometry`, `FamilyConnectorGeometry`, `BomTrimState`, …). When adding a feature:

1. Put the maths/choice in a Revit-free class and link it into
   `tests/SmoothRoute.CoreTests/SmoothRoute.CoreTests.csproj`.
2. Keep the Revit call (`PlumbingUtils.BreakCurve`, `NewTeeFitting`, `Transaction`, …) in
   the thin adapter, and give it a post-condition the headless layer can describe.
3. Add a `Check(...)` for the decision and, where it matters, the failure text — the
   message is what the user sees when Revit refuses.

Example from the 45° wye work: `JunctionContentAdvisor` (pure) decides whether a pipe
type probably has wye content, `MidPipeConnection` only reads the routing rules and
records what a real Create proved (`WyeContentMemory`, session-only). The advisor's
rules — never claim "confirmed" from a family name, learned results always win — are
covered by core checks, so the HUD wording cannot silently regress.

## Future option: stub-compiling the add-in

A compile-only facade of the Revit API surface used by the add-in would let CI catch
C# errors in the Revit-facing files too. It is deliberately not done yet: a hand-written
stub can drift from Revit 2026 and would give false confidence about API correctness,
and it does not test behaviour. If it is added, it must be a *compile* gate only, never
treated as proof that the API calls are right.
