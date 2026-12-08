namespace SmoothRoute;

// Revit-free "suggestion routing" engine.
//
// Given two connection terminals (a point plus the direction the route leaves / approaches
// along), enumerate a bounded family of routes, discard anything that is geometrically invalid
// for a real 45° or 90° fitting, enforce the requested bend restriction strictly, and rank what
// remains. The Revit side turns each terminal into a source/destination and every point below is
// committed by the existing verified pipeline — this file never touches the model.
public enum SuggestionStyle { Orthogonal, Allow45 }

// Which elbow angles a proposal is allowed to use. Both Only45 and Only90 are strictly enforced
// across every bend in the route (including any elbow turn directly at an open-end connector).
public enum SuggestionBends { Both, Only45, Only90 }
public enum SuggestionRanking { FewestElbows, Shortest }

// Point plus the unit direction pointing away from the element, along its connector or branch.
// `AllowTurnAtTerminal` is true on open run ends that have enough length for Revit to place a
// 45° or 90° elbow directly at the connector instead of requiring a straight lead first.
// `Is45Branch` marks a 45° pipe wye/lateral middle branch so 90°-only mode strictly excludes it.
public readonly record struct RouteTerminal(RoutePoint Point, RoutePoint Outward,
    bool AllowTurnAtTerminal = false, bool Is45Branch = false);

public sealed record RouteSuggestion(IReadOnlyList<RoutePoint> Points, int Elbows, int Diagonals, double LengthMm,
    bool Detour = false, int FortyFives = 0, int Nineties = 0)
{
    public string Summary => (Elbows == 0
        ? $"0 elbows · straight, {LengthMm:0} mm"
        : FortyFives == Elbows
            ? $"{Elbows} × 45° elbow, {LengthMm:0} mm"
            : Nineties == Elbows
                ? $"{Elbows} × 90° elbow, {LengthMm:0} mm"
                : $"{Elbows} elbows ({FortyFives} × 45° + {Nineties} × 90°), {LengthMm:0} mm")
        + (Detour ? " · detour" : "");
}

public static class SuggestionRouting
{
    private const double Tol = 1e-6;
    // cos(45°): the only bend other than 90° that a real pipe/duct/conduit elbow can make.
    private const double DiagonalDot = 0.70710678118654752;

    // `style` chooses which elbow families are generated (90° only, or 45° offsets/risers too);
    // `ranking` chooses the sort key. `minimumSegmentMm` is the shortest leg a candidate may
    // contain (fitting room). `startLeadMm`/`endLeadMm` are how much straight the route must
    // leave before its first bend and keep after its last one when leaving/entering straight.
    // Zero means "one minimum leg".
    public static IReadOnlyList<RouteSuggestion> Suggest(RouteTerminal start, RouteTerminal end, SuggestionStyle style,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 3,
        double detourMm = 300, RouteClearanceField? clearance = null, SuggestionBends bends = SuggestionBends.Both,
        double startLeadMm = 0, double endLeadMm = 0)
    {
        if (maxResults is < 1 or > 9) throw new ArgumentException("Ask for between 1 and 9 suggestions.");
        return SuggestCore(start, end, style, ranking, minimumSegmentMm, detourMm, clearance, bends, startLeadMm, endLeadMm)
            .Take(maxResults)
            .ToList();
    }

    // Deeper per-elbow-count pool used by `SuggestionSet.Plan` so no reachable elbow count (0..12)
    // is truncated away before the UI marks which counts are possible vs greyed out.
    internal static IReadOnlyList<RouteSuggestion> SuggestPool(RouteTerminal start, RouteTerminal end, SuggestionStyle style,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100,
        double detourMm = 300, RouteClearanceField? clearance = null, SuggestionBends bends = SuggestionBends.Both,
        double startLeadMm = 0, double endLeadMm = 0, int perCountLimit = 8)
    {
        var all = SuggestCore(start, end, style, ranking, minimumSegmentMm, detourMm, clearance, bends, startLeadMm, endLeadMm);
        var kept = all
            .GroupBy(candidate => candidate.Elbows)
            .SelectMany(group => group.Take(Math.Max(1, perCountLimit)));
        return Order(kept, ranking).ToList();
    }

    private static IReadOnlyList<RouteSuggestion> SuggestCore(RouteTerminal start, RouteTerminal end, SuggestionStyle style,
        SuggestionRanking ranking, double minimumSegmentMm, double detourMm, RouteClearanceField? clearance,
        SuggestionBends bends, double startLeadMm, double endLeadMm)
    {
        if (!double.IsFinite(minimumSegmentMm) || minimumSegmentMm <= 0)
            throw new ArgumentException("Suggestion routing needs a positive minimum segment length.");
        if (!double.IsFinite(detourMm) || detourMm < 0)
            throw new ArgumentException("The detour offset must be zero or positive.");
        if (!double.IsFinite(startLeadMm) || startLeadMm < 0 || !double.IsFinite(endLeadMm) || endLeadMm < 0)
            throw new ArgumentException("The lead lengths must be zero or positive.");
        if (!Finite(start.Point) || !Finite(end.Point))
            throw new ArgumentException("Suggestion routing needs finite connection points.");
        if (bends == SuggestionBends.Only90 && (start.Is45Branch || end.Is45Branch))
            throw new ArgumentException("A 45° wye branch cannot be used while Bends is 90° only.");
        if (bends == SuggestionBends.Only90 && style == SuggestionStyle.Allow45)
            style = SuggestionStyle.Orthogonal;

        var separation = RouteGeometry.Distance(start.Point, end.Point);
        if (separation <= minimumSegmentMm)
            throw new ArgumentException($"The two connection points are only {separation:0} mm apart and this size needs {minimumSegmentMm:0} mm either side of a bend. Route this pair manually.");

        var (frame, localStart, localEnd, u0, u1) = ResolveFrame(start, end, style, bends);
        var lead0 = startLeadMm > 0 ? startLeadMm : minimumSegmentMm;
        var lead1 = endLeadMm > 0 ? endLeadMm : minimumSegmentMm;
        // When an open-end source lengthens straight along its own axis, no fitting is placed at
        // `start.Point` itself, so one `minimumSegmentMm` is already clean straight pipe before
        // the first elbow when a wider lead would overshoot a tight offset.
        var requiredStart = localStart.AllowTurnAtTerminal ? minimumSegmentMm : lead0;
        var requiredEnd = lead1;

        var found = new List<(RouteSuggestion Suggestion, int TerminalTurns)>();
        void Accept(IReadOnlyList<RoutePoint> rawLocal, bool detour)
        {
            if (Simplify(rawLocal) is not { } simplifiedLocal) return;
            foreach (var localCandidate in Candidates(simplifiedLocal, localStart, localEnd, u0, u1, style, bends,
                         minimumSegmentMm, requiredStart, requiredEnd))
            {
                var worldCandidate = frame.IsIdentity
                    ? localCandidate
                    : localCandidate.Select(frame.ToWorldPoint).ToArray();
                if (clearance is not null && !clearance.IsClear(worldCandidate)) continue;
                var measured = Measure(worldCandidate, localCandidate, u0, u1, detour);
                if (!MatchesBends(measured, bends, start, end)) continue;
                found.Add((measured, CountTerminalTurns(localCandidate, u0, u1)));
            }
        }

        // 1) Exact 0-, 1- and 2-elbow direct/intersection solutions (collinear, 1-elbow 45° or 90°
        //    ray intersections, and open-end elbow turns).
        foreach (var direct in DirectCandidates(localStart, localEnd, u0, u1, style, bends, minimumSegmentMm))
            Accept(direct, detour: false);

        // 2) Multi-segment staircase and planar 45° families across lead sets.
        var leadPairs = new List<(double Start, double End)> { (lead0, lead1) };
        void AddLeadPair(double s, double e)
        {
            if (leadPairs.All(p => Math.Abs(p.Start - s) > Tol || Math.Abs(p.End - e) > Tol))
                leadPairs.Add((s, e));
        }
        // Chamfer45 backs off by at most one `minimumSegmentMm` per cut corner, so adding one
        // `minimumSegmentMm` preserves the requested lead without doubling a large duct lead to 4×.
        if (bends == SuggestionBends.Only45)
            AddLeadPair(lead0 + minimumSegmentMm, lead1 + minimumSegmentMm);
        if (localStart.AllowTurnAtTerminal && lead0 > minimumSegmentMm + Tol)
            AddLeadPair(minimumSegmentMm, lead1);
        // Open ends (`AllowTurnAtTerminal`) can also seat the first or last 45°/90° elbow right on
        // the connector itself (`lead = 0`). Essential for "Conduit without Fittings" (which has
        // sweep elbows but no couplings/unions) and saves a fitting on 3D offsets.
        if (localEnd.AllowTurnAtTerminal)
        {
            AddLeadPair(lead0, 0);
            if (bends == SuggestionBends.Only45) AddLeadPair(lead0 + minimumSegmentMm, 0);
            if (localStart.AllowTurnAtTerminal && lead0 > minimumSegmentMm + Tol) AddLeadPair(minimumSegmentMm, 0);
        }
        if (localStart.AllowTurnAtTerminal)
        {
            AddLeadPair(0, lead1);
            if (bends == SuggestionBends.Only45) AddLeadPair(0, lead1 + minimumSegmentMm);
            if (localEnd.AllowTurnAtTerminal) AddLeadPair(0, 0);
        }

        var detourWidths = new List<double>();
        if (detourMm > 0)
        {
            var baseDetour = Math.Max(detourMm, minimumSegmentMm);
            foreach (var step in new[] { baseDetour, 2 * baseDetour, 3 * baseDetour })
                if (detourWidths.All(existing => Math.Abs(existing - step) > Tol))
                    detourWidths.Add(step);
        }

        foreach (var (leadStart, leadEnd) in leadPairs)
        {
            var s0 = ViewportGeometry.Add(localStart.Point, ViewportGeometry.Scale(u0, leadStart));
            var e0 = ViewportGeometry.Add(localEnd.Point, ViewportGeometry.Scale(u1, leadEnd));
            var delta = ViewportGeometry.Subtract(e0, s0);
            void Consider(IReadOnlyList<RoutePoint> moves, bool detour)
            {
                var points = new List<RoutePoint>(moves.Count + 3) { localStart.Point, s0 };
                var cursor = s0;
                foreach (var move in moves) { cursor = ViewportGeometry.Add(cursor, move); points.Add(cursor); }
                points.Add(localEnd.Point);
                Accept(points, detour);
            }
            foreach (var moves in MoveFamilies(delta, style))
            {
                foreach (var order in Permutations(moves))
                {
                    Consider(order, detour: false);
                    foreach (var detour in detourWidths)
                    {
                        foreach (var axis in PerpendicularAxes(u0))
                            foreach (var sign in new[] { 1d, -1d })
                            {
                                var loop = new List<RoutePoint>(order.Count + 2) { ViewportGeometry.Scale(axis, sign * detour) };
                                loop.AddRange(order);
                                loop.Add(ViewportGeometry.Scale(axis, -sign * detour));
                                Consider(loop, detour: true);
                            }

                        if (style == SuggestionStyle.Allow45)
                        {
                            for (var k = 0; k < order.Count; k++)
                            {
                                var move = order[k];
                                var nonZeroAxes = (Math.Abs(move.X) > Tol ? 1 : 0) +
                                                  (Math.Abs(move.Y) > Tol ? 1 : 0) +
                                                  (Math.Abs(move.Z) > Tol ? 1 : 0);
                                if (nonZeroAxes != 1) continue;
                                var moveLen = RouteGeometry.Distance(new RoutePoint(0, 0, 0), move);
                                if (moveLen < 2 * detour + minimumSegmentMm * 0.5 + Tol) continue;
                                var dirM = ViewportGeometry.Scale(move, 1 / moveLen);
                                foreach (var perp in PerpendicularAxes(dirM))
                                    foreach (var sign in new[] { 1d, -1d })
                                    {
                                        var side = ViewportGeometry.Scale(perp, sign * detour);
                                        var ramp = ViewportGeometry.Scale(dirM, detour);
                                        var bridged = new List<RoutePoint>(order.Count + 2);
                                        for (var m = 0; m < k; m++) bridged.Add(order[m]);
                                        bridged.Add(ViewportGeometry.Add(ramp, side));
                                        bridged.Add(ViewportGeometry.Scale(dirM, moveLen - 2 * detour));
                                        bridged.Add(ViewportGeometry.Subtract(ramp, side));
                                        for (var m = k + 1; m < order.Count; m++) bridged.Add(order[m]);
                                        Consider(bridged, detour: true);
                                    }
                            }
                        }
                    }
                }
            }
        }

        var deduplicated = found
            .GroupBy(entry => Key(entry.Suggestion.Points))
            .Select(group => group
                .OrderBy(entry => entry.TerminalTurns)
                .ThenBy(entry => entry.Suggestion.LengthMm)
                .First());
        return OrderWithTieBreak(deduplicated, ranking).ToList();
    }

    private static IEnumerable<RouteSuggestion> Order(IEnumerable<RouteSuggestion> items, SuggestionRanking ranking) =>
        ranking == SuggestionRanking.Shortest
            ? items.OrderBy(candidate => Math.Round(candidate.LengthMm, 3)).ThenBy(candidate => candidate.Elbows)
            : items.OrderBy(candidate => candidate.Elbows).ThenBy(candidate => Math.Round(candidate.LengthMm, 3));

    private static IEnumerable<RouteSuggestion> OrderWithTieBreak(
        IEnumerable<(RouteSuggestion Suggestion, int TerminalTurns)> items, SuggestionRanking ranking) =>
        (ranking == SuggestionRanking.Shortest
            ? items.OrderBy(entry => Math.Round(entry.Suggestion.LengthMm, 3))
                   .ThenBy(entry => entry.Suggestion.Elbows)
                   .ThenBy(entry => entry.TerminalTurns)
            : items.OrderBy(entry => entry.Suggestion.Elbows)
                   .ThenBy(entry => Math.Round(entry.Suggestion.LengthMm, 1))
                   .ThenBy(entry => entry.TerminalTurns)
                   .ThenBy(entry => entry.Suggestion.LengthMm))
        .Select(entry => entry.Suggestion);

    // Exact 1-segment `[start, end]` and 2-segment `[start, corner, end]` routes. Solves
    // `t0 * d0 + t1 * d1 = end.Point - start.Point` in 3D so any coplanar 1-elbow 45° or 90°
    // intersection is found with exact geometry instead of fixed-lead approximation.
    private static IEnumerable<IReadOnlyList<RoutePoint>> DirectCandidates(RouteTerminal start, RouteTerminal end,
        RoutePoint u0, RoutePoint u1, SuggestionStyle style, SuggestionBends bends, double minimumSegmentMm)
    {
        yield return new[] { start.Point, end.Point };

        var inwardEnd = ViewportGeometry.Scale(u1, -1);
        var pairs = new List<(RoutePoint D0, RoutePoint D1)> { (u0, inwardEnd) };
        if (end.AllowTurnAtTerminal)
            foreach (var d1 in TurnDirections(inwardEnd, style, bends))
                pairs.Add((u0, d1));
        if (start.AllowTurnAtTerminal)
            foreach (var d0 in TurnDirections(u0, style, bends))
                pairs.Add((d0, inwardEnd));

        var delta = ViewportGeometry.Subtract(end.Point, start.Point);
        foreach (var (d0, d1) in pairs)
        {
            var c = ViewportGeometry.Dot(d0, d1);
            if (Math.Abs(c) >= 1 - 1e-6) continue;
            var det = 1 - c * c;
            if (det <= 1e-9) continue;
            var dot0 = ViewportGeometry.Dot(delta, d0);
            var dot1 = ViewportGeometry.Dot(delta, d1);
            var t0 = (dot0 - c * dot1) / det;
            var t1 = (dot1 - c * dot0) / det;
            if (t0 < minimumSegmentMm * 0.5 - Tol || t1 < minimumSegmentMm * 0.5 - Tol) continue;
            var cornerFromStart = ViewportGeometry.Add(start.Point, ViewportGeometry.Scale(d0, t0));
            var cornerFromEnd = ViewportGeometry.Subtract(end.Point, ViewportGeometry.Scale(d1, t1));
            if (RouteGeometry.Distance(cornerFromStart, cornerFromEnd) > 1e-3) continue; // skew rays in 3D

            // When turning right at a terminal, keep the opposite leg clear of the existing run
            // behind that connector (the source/target runs themselves are skipped in `clearance`).
            if (ViewportGeometry.Dot(d0, u0) < 1 - 1e-6)
            {
                var backStart = ViewportGeometry.Subtract(start.Point, ViewportGeometry.Scale(u0, minimumSegmentMm * 0.25));
                var backFar = ViewportGeometry.Subtract(start.Point, ViewportGeometry.Scale(u0, 100000));
                if (RouteClearanceField.SegmentDistance(cornerFromStart, end.Point, backStart, backFar) < minimumSegmentMm * 0.5 - Tol)
                    continue;
            }
            if (ViewportGeometry.Dot(d1, inwardEnd) < 1 - 1e-6)
            {
                var backEnd = ViewportGeometry.Subtract(end.Point, ViewportGeometry.Scale(u1, minimumSegmentMm * 0.25));
                var backFar = ViewportGeometry.Subtract(end.Point, ViewportGeometry.Scale(u1, 100000));
                if (RouteClearanceField.SegmentDistance(start.Point, cornerFromStart, backEnd, backFar) < minimumSegmentMm * 0.5 - Tol)
                    continue;
            }
            yield return new[] { start.Point, cornerFromStart, end.Point };
        }
    }

    private static IEnumerable<RoutePoint> TurnDirections(RoutePoint straight, SuggestionStyle style, SuggestionBends bends)
    {
        foreach (var perp in PerpendicularAxes(straight))
            foreach (var sign in new[] { 1d, -1d })
            {
                var p = ViewportGeometry.Scale(perp, sign);
                if (bends != SuggestionBends.Only45 && IsStandardDirection(p, style))
                    yield return p;
                if (style == SuggestionStyle.Allow45 && bends != SuggestionBends.Only90)
                {
                    var diag = ViewportGeometry.Scale(ViewportGeometry.Add(straight, p), DiagonalDot);
                    if (IsStandardDirection(diag, style))
                        yield return diag;
                }
            }
    }

    // Strict bend-mode predicate shared by SuggestionRouting and SuggestionSet:
    //   Only45 -> zero 90° bends anywhere (every elbow is 45°; 0-elbow straight remains valid if not a 90° wye mismatch)
    //   Only90 -> zero 45° bends or 45° wyes anywhere (every elbow is 90°; 0-elbow straight remains valid)
    public static bool MatchesBends(RouteSuggestion route, SuggestionBends bends, RouteTerminal start = default, RouteTerminal end = default)
    {
        if (route.FortyFives + route.Nineties != route.Elbows) return false;
        return bends switch
        {
            SuggestionBends.Only45 => route.Nineties == 0 && route.FortyFives == route.Elbows,
            SuggestionBends.Only90 => !start.Is45Branch && !end.Is45Branch &&
                                      route.FortyFives == 0 && route.Nineties == route.Elbows,
            _ => true
        };
    }

    // The route itself, plus — when only 45° elbows are allowed — the same route with every
    // right angle replaced by two 45° elbows. Both are validated against the required leads so a
    // corner cut that eats too much of the first or last leg is rejected cleanly.
    private static IEnumerable<IReadOnlyList<RoutePoint>> Candidates(IReadOnlyList<RoutePoint> points,
        RouteTerminal start, RouteTerminal end, RoutePoint u0, RoutePoint u1,
        SuggestionStyle style, SuggestionBends bends,
        double minimumSegmentMm, double requiredStartMm, double requiredEndMm)
    {
        if (Valid(points, start, end, u0, u1, style, minimumSegmentMm, requiredStartMm, requiredEndMm))
        {
            if (bends != SuggestionBends.Only45 || CountAllNineties(points, u0, u1) == 0)
                yield return points;
        }
        if (bends != SuggestionBends.Only45) yield break;
        if (CountNineties(points) == 0) yield break;
        if (Chamfer45(points, minimumSegmentMm) is not { } chamfered) yield break;
        if (CountAllNineties(chamfered, u0, u1) > 0) yield break;
        if (!Valid(chamfered, start, end, u0, u1, style, minimumSegmentMm, requiredStartMm, requiredEndMm)) yield break;
        yield return chamfered;
    }

    // Cut a corner with two 45° elbows: at each 90° corner, come back d along the incoming leg
    // and go d along the outgoing leg, joining the two with a short diagonal. That diagonal is
    // the "stub" between the two 45s, and it is the only way to turn a 90° corner using 45s.
    private static IReadOnlyList<RoutePoint>? Chamfer45(IReadOnlyList<RoutePoint> points, double minimumSegmentMm)
    {
        var output = new List<RoutePoint>(points.Count * 2) { points[0] };
        for (var i = 1; i < points.Count - 1; i++)
        {
            if (Direction(points[i - 1], points[i]) is not { } before) return null;
            if (Direction(points[i], points[i + 1]) is not { } after) return null;
            var dot = ViewportGeometry.Dot(before, after);
            if (Math.Abs(dot - DiagonalDot) <= 1e-6) { output.Add(points[i]); continue; }   // already a 45° bend
            if (Math.Abs(dot) > 1e-6) return null;      // only a right angle can be cut this way
            var legIn = RouteGeometry.Distance(points[i - 1], points[i]);
            var legOut = RouteGeometry.Distance(points[i], points[i + 1]);
            var d = Math.Min(minimumSegmentMm, 0.45 * Math.Min(legIn, legOut));
            if (d < 0.25 * minimumSegmentMm) return null;   // no straight left for two 45° elbows
            output.Add(ViewportGeometry.Subtract(points[i], ViewportGeometry.Scale(before, d)));
            output.Add(ViewportGeometry.Add(points[i], ViewportGeometry.Scale(after, d)));
        }
        output.Add(points[^1]);
        return Simplify(output);
    }

    private static int CountNineties(IReadOnlyList<RoutePoint> points)
    {
        var count = 0;
        for (var i = 2; i < points.Count; i++)
        {
            if (Direction(points[i - 2], points[i - 1]) is not { } incoming) continue;
            if (Direction(points[i - 1], points[i]) is not { } outgoing) continue;
            if (Math.Abs(ViewportGeometry.Dot(incoming, outgoing)) <= 1e-6) count++;
        }
        return count;
    }

    private static int CountAllNineties(IReadOnlyList<RoutePoint> points, RoutePoint u0, RoutePoint u1)
    {
        var count = CountNineties(points);
        if (Direction(points[0], points[1]) is { } first && Math.Abs(ViewportGeometry.Dot(u0, first)) <= 1e-6)
            count++;
        if (Direction(points[^2], points[^1]) is { } last && Math.Abs(ViewportGeometry.Dot(last, ViewportGeometry.Scale(u1, -1))) <= 1e-6)
            count++;
        return count;
    }

    private static int CountTerminalTurns(IReadOnlyList<RoutePoint> points, RoutePoint u0, RoutePoint u1)
    {
        var turns = 0;
        if (Direction(points[0], points[1]) is { } first && ViewportGeometry.Dot(u0, first) < 1 - 1e-6)
            turns++;
        if (Direction(points[^2], points[^1]) is { } last && ViewportGeometry.Dot(last, ViewportGeometry.Scale(u1, -1)) < 1 - 1e-6)
            turns++;
        return turns;
    }

    public static string StyleLabel(SuggestionStyle style) => style == SuggestionStyle.Allow45
        ? "45° + 90° elbows" : "90° elbows only";

    public static string BendsLabel(SuggestionBends bends) => bends switch
    {
        SuggestionBends.Only45 => "45° only",
        SuggestionBends.Only90 => "90° only",
        _ => "45° + 90°"
    };

    public static string RankingLabel(SuggestionRanking ranking) => ranking == SuggestionRanking.Shortest
        ? "shortest first" : "fewest elbows first";

    // One move list for the plain orthogonal staircase, plus — when 45° is allowed — one list
    // for EVERY coordinate plane (XZ, YZ and XY) whose two axes both have nonzero travel.
    private static IEnumerable<IReadOnlyList<RoutePoint>> MoveFamilies(RoutePoint delta, SuggestionStyle style)
    {
        var axes = new List<RoutePoint>(3);
        if (Math.Abs(delta.X) > Tol) axes.Add(new RoutePoint(delta.X, 0, 0));
        if (Math.Abs(delta.Y) > Tol) axes.Add(new RoutePoint(0, delta.Y, 0));
        if (Math.Abs(delta.Z) > Tol) axes.Add(new RoutePoint(0, 0, delta.Z));
        if (axes.Count > 0) yield return axes;
        if (style != SuggestionStyle.Allow45) yield break;

        var components = new[] { delta.X, delta.Y, delta.Z };
        // XZ, YZ, and XY planar 45° offsets.
        foreach (var (a, b, c) in new[] { (0, 2, 1), (1, 2, 0), (0, 1, 2) })
        {
            if (Math.Abs(components[a]) <= Tol || Math.Abs(components[b]) <= Tol) continue;
            var shared = Math.Min(Math.Abs(components[a]), Math.Abs(components[b]));
            var diag = new double[3];
            diag[a] = Math.CopySign(shared, components[a]);
            diag[b] = Math.CopySign(shared, components[b]);
            var remainder = new List<RoutePoint> { new(diag[0], diag[1], diag[2]) };

            var leftoverA = Math.Abs(components[a]) - shared;
            if (leftoverA > Tol) remainder.Add(AxisVector(a, Math.CopySign(leftoverA, components[a])));
            var leftoverB = Math.Abs(components[b]) - shared;
            if (leftoverB > Tol) remainder.Add(AxisVector(b, Math.CopySign(leftoverB, components[b])));
            if (Math.Abs(components[c]) > Tol) remainder.Add(AxisVector(c, components[c]));

            if (remainder.Count >= 1) yield return remainder;
        }

        // True 3D double-diagonal 45° family (`diag(a, b)` -> `axis(a)` -> `diag(a, c)`): when
        // primary axis `a` has enough travel to carry both lateral offsets `b` and `c` at 45°,
        // every bend stays strictly 45° without needing a 90° corner or chamfer.
        for (var a = 0; a < 3; a++)
        {
            var b = (a + 1) % 3;
            var c = (a + 2) % 3;
            var absA = Math.Abs(components[a]);
            var absB = Math.Abs(components[b]);
            var absC = Math.Abs(components[c]);
            if (absB <= Tol || absC <= Tol || absA < absB + absC - Tol) continue;
            var d1 = new double[3]; d1[a] = Math.CopySign(absB, components[a]); d1[b] = components[b];
            var d2 = new double[3]; d2[a] = Math.CopySign(absC, components[a]); d2[c] = components[c];
            var mid = absA - absB - absC;
            var seq = new List<RoutePoint>(3) { new(d1[0], d1[1], d1[2]) };
            if (mid > Tol) seq.Add(AxisVector(a, Math.CopySign(mid, components[a])));
            seq.Add(new RoutePoint(d2[0], d2[1], d2[2]));
            yield return seq;
        }
    }

    private static RoutePoint AxisVector(int index, double value) => index switch
    {
        0 => new RoutePoint(value, 0, 0),
        1 => new RoutePoint(0, value, 0),
        _ => new RoutePoint(0, 0, value)
    };

    private static IEnumerable<IReadOnlyList<RoutePoint>> Permutations(IReadOnlyList<RoutePoint> moves)
    {
        if (moves.Count == 0) { yield return Array.Empty<RoutePoint>(); yield break; }
        if (moves.Count == 1) { yield return moves; yield break; }
        for (var i = 0; i < moves.Count; i++)
        {
            var rest = moves.Where((_, index) => index != i).ToArray();
            foreach (var tail in Permutations(rest))
            {
                var order = new List<RoutePoint>(moves.Count) { moves[i] };
                order.AddRange(tail);
                yield return order;
            }
        }
    }

    // Drops duplicate points and merges collinear neighbours. Two points (one straight
    // segment) is a legitimate "no elbow needed" suggestion; anything shorter is not.
    private static List<RoutePoint>? Simplify(IReadOnlyList<RoutePoint> points)
    {
        var unique = new List<RoutePoint>(points.Count) { points[0] };
        foreach (var point in points.Skip(1))
            if (RouteGeometry.Distance(unique[^1], point) > Tol) unique.Add(point);
        if (unique.Count < 2) return null;
        var merged = new List<RoutePoint>(unique.Count) { unique[0] };
        for (var i = 1; i < unique.Count - 1; i++)
        {
            var incoming = Direction(merged[^1], unique[i]);
            var outgoing = Direction(unique[i], unique[i + 1]);
            // Drop a collinear corner; never extend the previous point, which would lose
            // the segment's start when the corner follows the first point.
            if (incoming is { } a && outgoing is { } b && ViewportGeometry.Dot(a, b) > 1 - 1e-9) continue;
            merged.Add(unique[i]);
        }
        merged.Add(unique[^1]);
        return merged.Count >= 2 ? merged : null;
    }

    private static bool Valid(IReadOnlyList<RoutePoint> points, RouteTerminal start, RouteTerminal end,
        RoutePoint startOutward, RoutePoint endOutward, SuggestionStyle style,
        double minimumSegmentMm, double requiredStartMm, double requiredEndMm)
    {
        var directions = new List<RoutePoint>(points.Count);
        for (var i = 1; i < points.Count; i++)
        {
            var length = RouteGeometry.Distance(points[i - 1], points[i]);
            if (length < minimumSegmentMm * 0.5 - Tol) return false;    // too short for a fitting
            if (Direction(points[i - 1], points[i]) is not { } direction) return false;
            if (!IsStandardDirection(direction, style)) return false;
            directions.Add(direction);
        }
        if (directions.Count == 0) return false;

        var inwardEnd = ViewportGeometry.Scale(endOutward, -1);
        var startDot = ViewportGeometry.Dot(directions[0], startOutward);
        var endDot = ViewportGeometry.Dot(directions[^1], inwardEnd);
        if (!ValidTerminalAngle(startDot, start.AllowTurnAtTerminal, style)) return false;
        if (!ValidTerminalAngle(endDot, end.AllowTurnAtTerminal, style)) return false;

        var firstLength = RouteGeometry.Distance(points[0], points[1]);
        var lastLength = RouteGeometry.Distance(points[^2], points[^1]);
        var hasBend = directions.Count > 1 || startDot < 1 - 1e-6 || endDot < 1 - 1e-6;
        var minFirst = hasBend && startDot >= 1 - 1e-6 ? requiredStartMm : minimumSegmentMm;
        var minLast = hasBend && endDot >= 1 - 1e-6 ? requiredEndMm : minimumSegmentMm;
        if (firstLength < minFirst - Tol || lastLength < minLast - Tol) return false;

        // When turning right at an open end, protect the existing run stub behind that open end
        // (`-startOutward` / `-endOutward`) from being crossed by later/earlier segments.
        if (start.AllowTurnAtTerminal && directions.Count > 1)
        {
            var stub0 = ViewportGeometry.Subtract(start.Point, ViewportGeometry.Scale(startOutward, minimumSegmentMm * 0.25));
            var stub1 = ViewportGeometry.Subtract(start.Point, ViewportGeometry.Scale(startOutward, 2 * minimumSegmentMm));
            for (var i = 1; i < directions.Count; i++)
                if (RouteClearanceField.SegmentDistance(points[i], points[i + 1], stub0, stub1) < minimumSegmentMm * 0.45 - Tol)
                    return false;
        }
        if (end.AllowTurnAtTerminal && directions.Count > 1)
        {
            var stub0 = ViewportGeometry.Subtract(end.Point, ViewportGeometry.Scale(endOutward, minimumSegmentMm * 0.25));
            var stub1 = ViewportGeometry.Subtract(end.Point, ViewportGeometry.Scale(endOutward, 2 * minimumSegmentMm));
            for (var i = 0; i < directions.Count - 1; i++)
                if (RouteClearanceField.SegmentDistance(points[i], points[i + 1], stub0, stub1) < minimumSegmentMm * 0.45 - Tol)
                    return false;
        }

        // Only two fittings exist: 90° and 45°. Anything sharper than 45° (the 135° "V" bend, a
        // 30° kink or a 180° hairpin) cannot be built and is never offered.
        for (var i = 1; i < directions.Count; i++)
        {
            var dot = ViewportGeometry.Dot(directions[i - 1], directions[i]);
            if (Math.Abs(dot) <= 1e-6) continue;                                                // 90° elbow
            if (style == SuggestionStyle.Allow45 && Math.Abs(dot - DiagonalDot) <= 1e-6) continue; // 45° elbow
            return false;
        }
        return true;
    }

    private static bool ValidTerminalAngle(double dot, bool allowTurn, SuggestionStyle style)
    {
        if (dot >= 1 - 1e-6) return true; // straight continuation (0°)
        if (!allowTurn) return false;
        if (Math.Abs(dot) <= 1e-6) return true; // 90° elbow right at the open end
        return style == SuggestionStyle.Allow45 && Math.Abs(dot - DiagonalDot) <= 1e-6; // 45° elbow at the open end
    }

    // Axis-aligned (1 component) or planar 45° diagonal (2 equal-magnitude components). Rejects
    // 3-component compound-angle skew segments that twist rectangular ducts.
    private static bool IsStandardDirection(RoutePoint unit, SuggestionStyle style)
    {
        var ax = Math.Abs(unit.X); var ay = Math.Abs(unit.Y); var az = Math.Abs(unit.Z);
        var count = (ax > 1e-5 ? 1 : 0) + (ay > 1e-5 ? 1 : 0) + (az > 1e-5 ? 1 : 0);
        if (count == 1) return true;
        if (count != 2 || style != SuggestionStyle.Allow45) return false;
        var pair = new[] { ax, ay, az }.Where(v => v > 1e-5).ToArray();
        return pair.Length == 2 && Math.Abs(pair[0] - pair[1]) <= 1e-5;
    }

    // Two orthogonal unit axes perpendicular to `outward` (works for both axis-aligned and
    // planar 45° directions).
    private static IEnumerable<RoutePoint> PerpendicularAxes(RoutePoint outward)
    {
        if (Math.Abs(outward.X) > 1e-5 && Math.Abs(outward.Y) <= 1e-5 && Math.Abs(outward.Z) <= 1e-5)
            return new[] { new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1) };
        if (Math.Abs(outward.Y) > 1e-5 && Math.Abs(outward.X) <= 1e-5 && Math.Abs(outward.Z) <= 1e-5)
            return new[] { new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 1) };
        if (Math.Abs(outward.Z) > 1e-5 && Math.Abs(outward.X) <= 1e-5 && Math.Abs(outward.Y) <= 1e-5)
            return new[] { new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0) };
        // Planar 45° direction: one in-plane 90° diagonal and one normal world axis.
        if (Math.Abs(outward.Z) <= 1e-5)
            return new[] { new RoutePoint(-outward.Y, outward.X, 0), new RoutePoint(0, 0, 1) };
        if (Math.Abs(outward.Y) <= 1e-5)
            return new[] { new RoutePoint(-outward.Z, 0, outward.X), new RoutePoint(0, 1, 0) };
        return new[] { new RoutePoint(0, -outward.Z, outward.Y), new RoutePoint(1, 0, 0) };
    }

    private readonly record struct PlanarFrame(RoutePoint Origin, RoutePoint H1, RoutePoint H2, bool IsIdentity)
    {
        public static PlanarFrame Identity => new(new RoutePoint(0, 0, 0), new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0), true);

        public RoutePoint ToLocalPoint(RoutePoint world)
        {
            if (IsIdentity) return world;
            var dx = world.X - Origin.X; var dy = world.Y - Origin.Y;
            return new RoutePoint(dx * H1.X + dy * H1.Y, dx * H2.X + dy * H2.Y, world.Z - Origin.Z);
        }

        public RoutePoint ToLocalVector(RoutePoint world) => IsIdentity
            ? world
            : new RoutePoint(world.X * H1.X + world.Y * H1.Y, world.X * H2.X + world.Y * H2.Y, world.Z);

        public RoutePoint ToWorldPoint(RoutePoint local) => IsIdentity
            ? local
            : new RoutePoint(
                Origin.X + local.X * H1.X + local.Y * H2.X,
                Origin.Y + local.X * H1.Y + local.Y * H2.Y,
                Origin.Z + local.Z);
    }

    private static (PlanarFrame Frame, RouteTerminal LocalStart, RouteTerminal LocalEnd, RoutePoint U0, RoutePoint U1)
        ResolveFrame(RouteTerminal start, RouteTerminal end, SuggestionStyle style, SuggestionBends bends)
    {
        if (!Finite(start.Outward)) throw new ArgumentException("The start connection direction must be finite.");
        if (!Finite(end.Outward)) throw new ArgumentException("The end connection direction must be finite.");

        var candidates = new List<PlanarFrame> { PlanarFrame.Identity };
        foreach (var dir in new[] { start.Outward, end.Outward })
        {
            var hLen = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
            if (hLen <= Tol) continue;
            var h1 = new RoutePoint(dir.X / hLen, dir.Y / hLen, 0);
            var h2 = new RoutePoint(-h1.Y, h1.X, 0);
            candidates.Add(new PlanarFrame(start.Point, h1, h2, false));
        }

        Exception? firstError = null;
        foreach (var frame in candidates)
        {
            try
            {
                var localStart = new RouteTerminal(frame.ToLocalPoint(start.Point), frame.ToLocalVector(start.Outward),
                    start.AllowTurnAtTerminal, start.Is45Branch);
                var localEnd = new RouteTerminal(frame.ToLocalPoint(end.Point), frame.ToLocalVector(end.Outward),
                    end.AllowTurnAtTerminal, end.Is45Branch);
                var u0 = TerminalDirection(localStart.Outward, "start", style, bends);
                var u1 = TerminalDirection(localEnd.Outward, "end", style, bends);
                return (frame, localStart, localEnd, u0, u1);
            }
            catch (ArgumentException ex)
            {
                firstError ??= ex;
            }
        }

        throw firstError ?? new ArgumentException("These two connectors cannot be joined with 45° or 90° fittings.");
    }

    private static RouteSuggestion Measure(IReadOnlyList<RoutePoint> worldPoints, IReadOnlyList<RoutePoint> localPoints,
        RoutePoint startOutward, RoutePoint endOutward, bool detour)
    {
        var length = 0d; var diagonals = 0; var fortyFives = 0; var nineties = 0;
        var directions = new List<RoutePoint>(localPoints.Count - 1);
        for (var i = 1; i < localPoints.Count; i++)
        {
            length += RouteGeometry.Distance(worldPoints[i - 1], worldPoints[i]);
            if (Direction(localPoints[i - 1], localPoints[i]) is { } direction)
            {
                directions.Add(direction);
                if (((Math.Abs(direction.X) > 1e-9 ? 1 : 0) +
                     (Math.Abs(direction.Y) > 1e-9 ? 1 : 0) +
                     (Math.Abs(direction.Z) > 1e-9 ? 1 : 0)) > 1)
                    diagonals++;
            }
        }
        void CountBend(RoutePoint before, RoutePoint after)
        {
            var dot = ViewportGeometry.Dot(before, after);
            if (dot >= 1 - 1e-6) return;
            if (Math.Abs(dot) <= 1e-6) nineties++;
            else if (Math.Abs(dot - DiagonalDot) <= 1e-6) fortyFives++;
        }
        if (directions.Count > 0)
        {
            CountBend(startOutward, directions[0]);
            for (var i = 1; i < directions.Count; i++) CountBend(directions[i - 1], directions[i]);
            CountBend(directions[^1], ViewportGeometry.Scale(endOutward, -1));
        }
        var elbows = fortyFives + nineties;
        return new RouteSuggestion(worldPoints.ToArray(), elbows, diagonals, length, detour, fortyFives, nineties);
    }

    private static RoutePoint? Direction(RoutePoint from, RoutePoint to)
    {
        var length = RouteGeometry.Distance(from, to);
        return length <= Tol ? null : ViewportGeometry.Scale(ViewportGeometry.Subtract(to, from), 1 / length);
    }

    private static RoutePoint TerminalDirection(RoutePoint direction, string name, SuggestionStyle style, SuggestionBends bends)
    {
        if (!Finite(direction)) throw new ArgumentException($"The {name} connection direction must be finite.");
        var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (!double.IsFinite(length) || length <= Tol)
            throw new ArgumentException($"The {name} connection direction must be nonzero.");
        var unit = ViewportGeometry.Scale(direction, 1 / length);
        var ax = Math.Abs(unit.X); var ay = Math.Abs(unit.Y); var az = Math.Abs(unit.Z);
        var components = (ax > 1e-6 ? 1 : 0) + (ay > 1e-6 ? 1 : 0) + (az > 1e-6 ? 1 : 0);
        if (components == 1)
        {
            return new RoutePoint(
                ax > 1e-6 ? Math.Sign(unit.X) : 0,
                ay > 1e-6 ? Math.Sign(unit.Y) : 0,
                az > 1e-6 ? Math.Sign(unit.Z) : 0);
        }
        if (components == 2)
        {
            var nonZero = new[] { ax, ay, az }.Where(v => v > 1e-6).ToArray();
            if (nonZero.Length == 2 && Math.Abs(nonZero[0] - nonZero[1]) <= 1e-5)
            {
                if (style != SuggestionStyle.Allow45 || bends == SuggestionBends.Only90)
                    throw new ArgumentException($"The {name} connector is at 45°, which cannot be routed when using 90° elbows only.");
                return new RoutePoint(
                    ax > 1e-6 ? Math.CopySign(DiagonalDot, unit.X) : 0,
                    ay > 1e-6 ? Math.CopySign(DiagonalDot, unit.Y) : 0,
                    az > 1e-6 ? Math.CopySign(DiagonalDot, unit.Z) : 0);
            }
        }
        throw new ArgumentException($"The {name} connector is not axis-aligned or at 45°. Suggestion routing currently handles straight 0°/45°/90° connectors only; route this pair manually.");
    }

    private static bool Finite(RoutePoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);

    private static string Key(IReadOnlyList<RoutePoint> points) =>
        string.Join(";", points.Select(p => $"{Math.Round(p.X, 1)},{Math.Round(p.Y, 1)},{Math.Round(p.Z, 1)}"));
}
