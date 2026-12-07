# Suggestion routing (auto-route proposals)

**Idea:** in 3D Routing, click **two** things — a pipe and another pipe/duct/equipment port — and the add-in proposes a few complete routes between them. You pick one, it becomes a normal editable draft, and Create builds it with the existing verified pipeline.

Each proposal is scored on the things you actually care about:

| Criterion | How it is expressed |
| --- | --- |
| **Number of elbows** | counted after merging collinear segments; every bend is one fitting |
| **Elbow type** | `90° elbows only` vs `45° risers allowed` — the 45° variant changes elevation diagonally instead of up-then-across |
| **Where it connects** | both terminals carry a direction: an **open end** (leave/approach along the connector) or an **interior branch** (leave the main on its left/right/top/bottom perpendicular). Those are the "sides vs top vs bottom" choices |
| **Quickest** | total centreline length; ranking can be *fewest elbows first* or *shortest first* |
| **Fitting count you want** | the panel's **Fittings the auto route must use** list filters the proposals to routes using exactly that many elbows (0 = straight run). If nothing needs that many, the closest counts are shown and the status line says so instead of silently ignoring you |

## How to use it

1. Update to a build that contains this feature, open an **orthographic 3D view**, and close any active draft.
2. **Add-Ins → SmoothRoute → 3D Routing ▾ → Suggest route**.
3. Pick the **first run**: near a free end to connect it, or inside it to branch off it.
4. Pick the **second run** the same way. Both may be interior branches.
5. The draft opens pre-filled with the best proposal. The HUD shows `Suggestion 1/N · …`; press **Next suggestion** in the panel to cycle. A proposal that cannot be adopted is skipped with its reason.
6. Optional: choose a number in **Fittings the auto route must use**. The proposals are re-planned from the same two picks (no re-picking) and filtered to routes with exactly that many elbows; if the count is impossible the nearest counts come back and the HUD says "no route needs exactly N fitting(s) · closest counts shown".
7. Inspect the preview and **Create real pipes** (Enter). Backspace removes the finish, Cancel discards everything.

No model change happens before Create, and the chosen proposal still goes through the normal source/destination verification.

## Status

**Implemented and CI-verified (headless, no Revit needed)**

`revit/SmoothRoute.Addin/SuggestionRouting.cs` + core checks:

- `RouteTerminal(Point, Outward)` — the route leaves `Point` along `Outward` and arrives at the other terminal travelling against its `Outward`. That single rule encodes "connect to the end" vs "branch off the side/top/bottom": an interior branch is just a terminal at the perpendicular foot whose outward is the chosen side.
- Generates a bounded family of paths: every ordering of the axis moves (3 axes → ≤6), plus, when 45° is allowed, one family per horizontal axis that rides with the elevation change at exactly 45° (with the leftover run placed before or after).
- Rejects candidates that would be unbuildable: legs shorter than the minimum (default 100 mm, configurable fitting room), a first/last segment that does not leave/arrive along its connector, and **any bend that is not exactly 90° or 45°**. That last rule removes the "V" bends: a 135° fold-back is not a fitting, so it is never offered even though the maths can produce it.
- Adds a **detour family**: the same moves wrapped in a perpendicular 300 mm out-and-back leg. That is how the route turns around when both connectors face the same way, or when the target sits behind the source — cases that previously produced a sharp V or nothing at all. Detour proposals are labelled `· detour` and rank after the direct ones.
- Deduplicates geometry, then ranks by elbows-then-length or length-then-elbows.
- Terminal directions must be **axis-aligned**; a rotated or sloped connector is refused with a message instead of being approximated.

Real output from the checks (start at origin leaving +X):

| Scenario | 90° only | 45° allowed |
| --- | --- | --- |
| Ends facing on one line, 5 m apart | 0 elbows, 5000 mm | 0 elbows, 5000 mm |
| Parallel, 5 m across + 2 m up | 2 elbows, 7000 mm | **2 elbows, 5828 mm** (one 45° riser) |
| Right-angle T, 3 m × 4 m | 1 elbow, 7000 mm | 1 elbow, 7000 mm |
| 2 m across + 3 m up, same facing | 2 elbows, 5200 mm | 3 elbows, **4028 mm** |
| Ends facing the **same** way, 5 m apart (must turn around) | 4 elbows, 5800 mm (detour) | 4 elbows, 5800 mm (detour) |
| Target 1 m behind + 3 m up, facing back | 4 elbows, 5000 mm (detour) | 4 elbows, 5000 mm (detour) |

Note the fourth row: *fewest elbows* and *shortest* genuinely disagree — that is the trade-off the two ranking modes expose. The detour rows are the repair for the old sharp-V proposals: today those pairs get a buildable 4-elbow route (or an honest "cannot be joined" message) instead of a bend no fitting can make.

**Also done (still Revit-free):** `SuggestionSet.Build` combines every start terminal with every end terminal, generates both elbow styles, drops duplicate geometry, skips pairs that cannot be connected at all, and returns one ranked list — i.e. the exact list the viewport will cycle through. `ViewportRouteDraft.Replace` adopts a chosen route atomically: the anchor is kept, every point is re-validated as if clicked, and a rejected route leaves the previous draft untouched.

**Chosen UX (from the project owner):** *any* pair may be proposed — including a mid-pipe branch on either or both ends — and the viewport **cycles one suggestion at a time** (like the existing nearby-target chooser) instead of drawing three ghosts.

**Ribbon wiring (in the code; needs a host build to be proven):**

1. `SmoothRoute.ViewportSuggest` on the 3D Routing arrow → `ViewportSuggestCommand`.
2. Picks two straight runs with a selection filter; the same pick is read once.
3. `SuggestionPicks` turns each pick into terminals: a free end gives the connector origin + `BasisZ`; an interior pick gives the projected centreline point + four perpendicular directions (both sides, up, down). Interior picks reuse the branch clearance guard, so a suggestion never starts where the tee/tap would refuse.
4. `SuggestionSet.Plan` ranks up to 8 proposals across both elbow styles, honouring the requested fitting count when one is set.
5. `ViewportRouteSession.StartSuggestions` opens the normal draft with the first proposal already validated (`ViewportRouteDraft.Replace`), captures the real destination for that proposal, and the panel's **Next suggestion** cycles the rest. A proposal rejected by validation or destination capture is skipped with its reason. The panel keeps the two terminal lists, so changing the fitting count re-plans without another pick.

**Known gaps in this first pass:** equipment/family connectors are not suggestion endpoints yet (use `Snap finish · FAMILY CONNECTOR`), rotated/sloped connectors are refused, the detour offset is a fixed 300 mm (it is not measured against the model), and there is no obstacle avoidance.

## Limits to keep honest

- **No obstacle avoidance yet.** Proposals are geometric; they do not dodge columns, beams or other services. A future pass can reject candidates that intersect nearby solids and fall back to the next ranked route.
- **No fitting-clearance solver.** The minimum leg is a floor, not a guarantee: Revit still has to seat the union/elbow/tee and the existing post-Create verification decides.
- **Interior branches on both ends** need the main pipe's Tee/Tap preference and matching content — the same rules as manual branching (see [tee/wye branching](revit-tee-branch.md)).
- **Rotated/sloped connectors** are refused for now; they need a local coordinate frame rather than world axes.
- Suggestions are **proposals**, never silent model changes: nothing is created until Create.
