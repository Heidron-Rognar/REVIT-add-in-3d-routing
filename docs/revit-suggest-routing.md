# Suggestion routing (auto-route proposals)

**Idea:** in 3D Routing, click **two** things — a pipe and another pipe/duct/equipment port — and the add-in proposes a few complete routes between them. You pick one, it becomes a normal editable draft, and Create builds it with the existing verified pipeline.

Each proposal is scored on the things you actually care about:

| Criterion | How it is expressed |
| --- | --- |
| **Number of elbows** | counted after merging collinear segments; every bend is one fitting |
| **Elbow type** | `90° elbows only` vs `45° risers allowed` — the 45° variant changes elevation diagonally instead of up-then-across |
| **Where it connects** | you choose it per side: **END** (the free connector) or **MIDDLE** (branch off the run). So end → end, end → middle, middle → end and middle → middle are all available. Each terminal carries a direction, and a middle connection carries four (both sides, up, down) so the engine can try each |
| **Quickest** | total centreline length; ranking can be *fewest elbows first* or *shortest first* |
| **Clash avoidance** | every candidate is tested against the pipe/duct/conduit centre-lines around the two picks — **with their insulation thickness added** — and against the bodies of **fittings and mechanical equipment**. A route closer than *(new radius + their radius + 50 mm)*, or one that passes through a fitting/equipment box, is thrown away before ranking. If nothing survives, you are told that instead of being shown the hit |
| **Room for the fitting** | every leg is at least **two run sizes long** (floor 100 mm) — a Ø300 run gets 600 mm legs — because a socket elbow takes roughly its own diameter out of each side. The sideways leg of a detour scales the same way |
| **Bends allowed** | panel control: `45° and 90°`, `45° only` or `90° only`. `45° only` never emits a 90° elbow: a right-angle turn is **cut** with two 45° elbows and a short diagonal, so the geometry really changes (two fittings where one 90° would do). `90° only` never emits a 45° |
| **Fitting count you want** | the panel's **Fittings the auto route must use** list filters the proposals to routes using exactly that many elbows (0 = straight run). If nothing needs that many, the closest counts are shown and the status line says so instead of silently ignoring you |

## How to use it

1. Update to a build that contains this feature, open an **orthographic 3D view**, and close any active draft.
2. **Add-Ins → SmoothRoute → 3D Routing ▾ → Suggest route**.
3. Pick the **first run**, then the **second run** (a click near a free end, or inside the run).
4. If both runs offer more than one option, a dialog asks **how to connect**: `END → END`, `END → MIDDLE`, `MIDDLE → END`, `MIDDLE → MIDDLE`. Only the combinations the two picks support are listed; when there is only one, the dialog is skipped. Every route is clash-checked against the nearby runs before it is offered.
5. The draft opens pre-filled with the best proposal. The HUD shows `Suggestion 1/N · …`; **◀ Previous suggestion** and **Next suggestion ▶** cycle both ways, and a proposal that cannot be adopted is skipped with its reason.
6. Optional controls, all of which re-plan from the same two picks:
   - **Fittings the auto route must use** — exactly that many elbows (0 = straight); the closest counts come back when the number is impossible.
   - **Bends the auto route may use** — `45° and 90°`, `45° only` or `90° only`.
   - **First run / Second run: connect at** — `End` or `Middle`, whichever the pick supports. Both first-run connections are built **up front, when Suggest route starts** (so a tap's branch-size dialog appears there, and cancelling it just hides the Middle option). Changing the second run only re-plans; changing the first run swaps to the connection that was already built — nothing is created or prompted at switch time.
   All of these keep the clash field. If a choice leaves nothing buildable, the panel says so in red **and clears the previous proposal**, so a route that contradicts the settings can never be created by accident.
7. Inspect the preview and **Create real pipes** (Enter). Backspace removes the finish, Cancel discards everything.

Every change re-plans from the same two picks and keeps the clash field. The HUD prints the
current settings (`fittings 2, 90° only`) and the number of matching proposals
(`Suggestion 1/1`), so a control that filters the list down without changing the first proposal
is still visibly doing something.

No model change happens before Create, and the chosen proposal still goes through the normal source/destination verification.

## Ducts and conduits

The proposal maths, the bend rules, the detour, the fitting count and the clearance field are
category agnostic — they only see points, radii and angles. What differs is **content and size**,
which lives in Revit:

| Step | Pipe | Duct | Conduit |
| --- | --- | --- | --- |
| Size used for legs and clash | round diameter | widest side of the rectangular section, or the diameter | round diameter (trade size) |
| Elbow content | from the type's routing preferences | same | same |
| 45° availability | usually present | usually present | often 90° only |
| Insulation | read from the pipe insulation | read from the duct insulation | none normally |

**Verified in CI (no Revit):** the geometry, the 45/90-only rules, the detour family, the
fitting-count filter and the clearance maths for both round and rectangular obstacles. Every
category runs through exactly the same code there.

**Only a host run can prove:** that *your* type's elbow rules resolve for the picked size, and
that Revit accepts the route at Create. So Suggest route now pre-flights the content and says it
in the HUD:

- `no elbow rule on this duct type · Create will fail on any bend until one is added`
- `no junction/takeoff rule on this pipe type · a tap cannot be created` — shown when the first run is connected at its **middle** on a pipe type whose Preferred Junction Type is Tap; switch that side to **End**, set the type to Tee, or add tap content
- `elbow content does not name a 45° family · if a 45° bend fails, set Bends to 90° only`

### Five-minute host check, once per category

1. Draw two short runs of the category (a duct, then a conduit) with free ends ~6 m apart, one about 2 m higher.
2. **3D Routing ▾ → Suggest route**, pick both ends, choose `END → END`.
3. Read the HUD: it must say `Suggestion 1/N · fittings any, 45° + 90°` and must *not* carry a content warning.
4. **Next suggestion** a couple of times, then set **Bends** to `90° only` — the HUD setting must change and the list must shrink or stay.
5. Set **Fittings** to `2` — the HUD must print `fittings 2`; if nothing needs exactly two elbows it says `closest counts shown`.
6. **Create real pipes** on one route. A rollback here means content or size, and the message now names the angle and both leg lengths.
7. Repeat for the other category. Conduits are the most likely to have 90°-only content.

## Status

**Implemented and CI-verified (headless, no Revit needed)**

`revit/SmoothRoute.Addin/SuggestionRouting.cs` + core checks:

- `RouteTerminal(Point, Outward)` — the route leaves `Point` along `Outward` and arrives at the other terminal travelling against its `Outward`. That single rule encodes "connect to the end" vs "branch off the side/top/bottom": an interior branch is just a terminal at the perpendicular foot whose outward is the chosen side.
- Generates a bounded family of paths: every ordering of the axis moves (3 axes → ≤6), plus, when 45° is allowed, one family per horizontal axis that rides with the elevation change at exactly 45° (with the leftover run placed before or after).
- `45° only` also tries the same paths with **every right angle cut**: the route backs off `d` along the incoming leg, takes a 45° diagonal of `d√2`, and returns at 45° onto the outgoing leg (with the leads doubled so the cut still leaves a full leg at each connection). Each cut corner costs two 45° elbows, which is the only way to turn with 45s alone.
- The **leads** are the straight the route must leave before its first bend and keep after its last one. They default to one minimum leg, but the panel asks for two: the fitting that joins the route to its source (a new tee/tap) and to its target also needs straight, which is what made Create fail with a 200 mm first leg next to a fresh tee.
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

- `RouteClearanceField` holds the nearby runs as centre-line segments with a radius and the bodies as axis-aligned boxes. A candidate is refused when one of its segments comes within `route radius + obstacle radius + clearance` (default 50 mm) of a run centre-line, or passes through a box inflated by `route radius + clearance` (a slab test, exact for boxes). Both tests are plain geometry, so they are covered by the core checks without Revit.
- `SuggestionObstacles.Collect` (Revit) reads `Pipe`/`Duct`/`Conduit` centrelines within 5 m of the picks, adds the **insulation** thickness from `InsulationLiningBase.GetInsulationIds` (`PipeInsulation`/`DuctInsulation`), skips the two runs being connected, and adds **bounding boxes** for `OST_PipeFitting`, `OST_DuctFitting`, `OST_ConduitFitting` and `OST_MechanicalEquipment`. Bodies that contain one of the connection points are dropped — the fitting the route is joining is not an obstacle to itself.

**Also done (still Revit-free):** `SuggestionSet.Build` combines every start terminal with every end terminal, generates both elbow styles, drops duplicate geometry, skips pairs that cannot be connected at all, and returns one ranked list — i.e. the exact list the viewport will cycle through. `ViewportRouteDraft.Replace` adopts a chosen route atomically: the anchor is kept, every point is re-validated as if clicked, and a rejected route leaves the previous draft untouched.

**Chosen UX (from the project owner):** *any* pair may be proposed — including a mid-pipe branch on either or both ends — and the viewport **cycles one suggestion at a time** (like the existing nearby-target chooser) instead of drawing three ghosts.

**Ribbon wiring (in the code; needs a host build to be proven):**

1. `SmoothRoute.ViewportSuggest` on the 3D Routing arrow → `ViewportSuggestCommand`.
2. Picks two straight runs with a selection filter; the same pick is read once.
3. `SuggestionPicks` turns each pick into terminals: a free end gives the connector origin + `BasisZ`; an interior pick gives the projected centreline point + four perpendicular directions (both sides, up, down). Interior picks reuse the branch clearance guard, so a suggestion never starts where the tee/tap would refuse.
4. `SuggestionPicks` now returns *both* terminal sets per pick (every free connector, and the four middle directions), and `ViewportSuggestCommand` asks which connection type to use. `SuggestionSet.Plan` ranks up to 8 clash-free proposals across both elbow styles, honouring the requested fitting count when one is set.
5. `ViewportRouteSession.StartSuggestions` opens the normal draft with the first proposal already validated (`ViewportRouteDraft.Replace`), captures the real destination for that proposal, and the panel's **Next suggestion** cycles the rest. A proposal rejected by validation or destination capture is skipped with its reason. The panel keeps both terminal sets and the clearance field, so changing the fitting count re-plans without another pick and without losing the clash check. **◀ Previous suggestion** cycles backwards (wrapping).

**When Create refuses a tap** (`Pipe tap creation failed …`), the route's first connection is a
takeoff on the main. That needs the main pipe type's Preferred Junction Type set to Tap *and* a
tap family for the branch size; the add-in never substitutes a tee or a reducer. The HUD warns
about the missing junction rule before you draw, and the **First run: connect at** control lets
you switch that side to `End` and retry without re-picking.

**When Create refuses an elbow**, the message names the route point, the bend angle and the two leg lengths around it, and says whether the leg is too short or the type is missing that angle. It measures "long enough" with the same fit-room rule the suggestion engine used (two outer sizes), and doubles it for the first bend after a new tee/tap, because that fitting takes straight of its own — the earlier message blamed the elbow family while the real problem was a 200 mm stub beside a fresh tee. If the legs look long enough, the type has no elbow for that angle: switch **Bends** to `90° only` or add the 45° elbow family to the type's routing preferences.

**45° only, end to end (what is guaranteed now):**
- Suggestions never show a 90° route in `45° only`, from any start. A first run's 45° wye directions (8, from a pipe middle that has wye content) replace the 90° tee feet in this mode; a pipe with no wye content, or a duct/tap middle, is refused with the reason instead of falling back to a tee.
- A MIDDLE destination (the second run's branch) is refused in `45° only`, because it would be a 90° tee. The message says to pick that run's END or switch Bends.
- An END→END join is offered only for ends whose free opening matches the route's size exactly (`PortSize`, 0.001 mm). The first run's START is the connector the source actually joins, so the route begins where Create connects.
- Settings that leave no legal route clear the draft and say why. Previously the old proposal silently stayed on screen.
- 45° diagonal terminals (a connector at 45° in a world plane) are accepted as starts. Other rotated connectors are still refused.

**Snap auto-connect (drag onto a connector).** When the preview is snapped to a connector end, the last leg is re-planned with the same rules as suggestions (`SuggestionRules.BestRoute`: the Bends setting, fitted leg minimums, the size-matched clash field) instead of a straight leg. The planned route replaces the draft's final leg, previews, and becomes the finish. Create still runs the normal verification. If no route fits, the snap is refused and the draft is unchanged. Taps, duct takeoffs and the interior/alignment snaps keep the straight finish. Once auto-connected, the suggestion panel's settings do not re-plan that finish, and the HUD says so; Backspace removes it.

**Known gaps in this first pass:** equipment/family connectors are not suggestion endpoints yet (use `Snap finish · FAMILY CONNECTOR`), rotated/sloped connectors are refused, and the detour offset is a fixed 300 mm.

## Limits to keep honest

- **Clash checking is geometric, not a Revit solid clash.** Runs use centre-line distance with circular cross-sections plus their insulation thickness (rectangular duct uses half its diagonal, conservative). Fittings and mechanical equipment use their **axis-aligned bounding boxes**, inflated by the route radius + 50 mm; a box corner is therefore slightly pessimistic, never optimistic. Still not covered: **cable tray, structural members, walls, generic-model families, pipe accessories and insulation on the new run itself**. Runs and bodies more than 5 m from the picks are not collected. A "clear" proposal is a strong hint, not a guarantee — Revit still decides at Create.
- **No fitting-clearance solver.** The minimum leg is a floor, not a guarantee: Revit still has to seat the union/elbow/tee and the existing post-Create verification decides.
- **Interior branches on both ends** need the main pipe's Tee/Tap preference and matching content — the same rules as manual branching (see [tee/wye branching](revit-tee-branch.md)).
- **Rotated/sloped connectors** are refused for now; they need a local coordinate frame rather than world axes.
- Suggestions are **proposals**, never silent model changes: nothing is created until Create.
