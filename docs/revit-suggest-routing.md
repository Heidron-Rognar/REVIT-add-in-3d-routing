# Suggestion routing (auto-route proposals)

**Idea:** in 3D Routing, click **two** things — a pipe and another pipe/duct/equipment port — and the add-in proposes a few complete routes between them. You pick one, it becomes a normal editable draft, and Create builds it with the existing verified pipeline.

Each proposal is scored on the things you actually care about:

| Criterion | How it is expressed |
| --- | --- |
| **Number of elbows** | counted after merging collinear segments; every bend is one fitting |
| **Elbow type** | `90° elbows only` vs `45° risers allowed` — the 45° variant changes elevation diagonally instead of up-then-across |
| **Where it connects** | both terminals carry a direction: an **open end** (leave/approach along the connector) or an **interior branch** (leave the main on its left/right/top/bottom perpendicular). Those are the "sides vs top vs bottom" choices |
| **Quickest** | total centreline length; ranking can be *fewest elbows first* or *shortest first* |

## Status

**Implemented and CI-verified (headless, no Revit needed)**

`revit/SmoothRoute.Addin/SuggestionRouting.cs` + core checks:

- `RouteTerminal(Point, Outward)` — the route leaves `Point` along `Outward` and arrives at the other terminal travelling against its `Outward`. That single rule encodes "connect to the end" vs "branch off the side/top/bottom": an interior branch is just a terminal at the perpendicular foot whose outward is the chosen side.
- Generates a bounded family of paths: every ordering of the axis moves (3 axes → ≤6), plus, when 45° is allowed, one family per horizontal axis that rides with the elevation change at exactly 45° (with the leftover run placed before or after).
- Rejects candidates that would be unbuildable: legs shorter than the minimum (default 100 mm, configurable fitting room), 180° reversals, or a first/last segment that does not leave/arrive along its connector.
- Deduplicates geometry, then ranks by elbows-then-length or length-then-elbows.
- Terminal directions must be **axis-aligned**; a rotated or sloped connector is refused with a message instead of being approximated.

Real output from the checks (start at origin leaving +X):

| Scenario | 90° only | 45° allowed |
| --- | --- | --- |
| Ends facing on one line, 5 m apart | 0 elbows, 5000 mm | 0 elbows, 5000 mm |
| Parallel, 5 m across + 2 m up | 2 elbows, 7000 mm | **2 elbows, 5828 mm** (one 45° riser) |
| Right-angle T, 3 m × 4 m | 1 elbow, 7000 mm | 1 elbow, 7000 mm |
| 2 m across + 3 m up, same facing | 2 elbows, 5200 mm | 3 elbows, **4028 mm** |
| 5 m + 2 m + 3 m, opposite facing | 3 elbows, 10 000 mm | 3 elbows, 8242 mm |

Note the fourth row: *fewest elbows* and *shortest* genuinely disagree — that is the trade-off the two ranking modes expose.

**Also done (still Revit-free):** `SuggestionSet.Build` combines every start terminal with every end terminal, generates both elbow styles, drops duplicate geometry, skips pairs that cannot be connected at all, and returns one ranked list — i.e. the exact list the viewport will cycle through. `ViewportRouteDraft.Replace` adopts a chosen route atomically: the anchor is kept, every point is re-validated as if clicked, and a rejected route leaves the previous draft untouched.

**Chosen UX (from the project owner):** *any* pair may be proposed — including a mid-pipe branch on either or both ends — and the viewport **cycles one suggestion at a time** (like the existing nearby-target chooser) instead of drawing three ghosts.

**Not implemented yet (next step): the in-Revit picker.**

The engine deliberately knows nothing about Revit. To ship the click-two-elements UX:

1. **Pick** two elements with a selection filter (straight MEP curve end or interior, or an equipment connector).
2. **Terminals:** for a free end, point = connector origin, outward = connector `BasisZ`. For an interior pick, point = the perpendicular foot from the other element, outward = the chosen perpendicular (left/right/top/bottom variants), which yields the side-selection choices.
3. **Generate** both styles (`Orthogonal`, `Allow45`) for the chosen ranking, take up to 3.
4. **Choose:** a small list window with the summary line (`3 elbow(s), 1 at 45°, 4028 mm`) and a ghost preview in the view.
5. **Adopt:** start the existing viewport session with the chosen points, source = the first element, destination = the second, so Create still does the split/fitting/verification with rollback. No new commit path is introduced.

Until that lands, the geometry is unit-tested but nothing in the ribbon calls it.

## Limits to keep honest

- **No obstacle avoidance yet.** Proposals are geometric; they do not dodge columns, beams or other services. A future pass can reject candidates that intersect nearby solids and fall back to the next ranked route.
- **No fitting-clearance solver.** The minimum leg is a floor, not a guarantee: Revit still has to seat the union/elbow/tee and the existing post-Create verification decides.
- **Interior branches on both ends** need the main pipe's Tee/Tap preference and matching content — the same rules as manual branching (see [tee/wye branching](revit-tee-branch.md)).
- **Rotated/sloped connectors** are refused for now; they need a local coordinate frame rather than world axes.
- Suggestions are **proposals**, never silent model changes: nothing is created until Create.
