namespace SmoothRoute;

// Revit-free "suggestion routing" engine.
//
// Given two connection terminals (a point plus the direction the route must leave /
// approach along), enumerate a small, bounded family of routes, discard anything that
// is geometrically invalid for a real fitting, then rank what is left. The Revit side
// turns each terminal into a source/destination and every point below is committed by
// the existing verified pipeline — this file never touches the model.
//
// Scope of v1: axis-aligned terminals (a straight connector's direction). Rotated or
// sloped terminals are rejected with a clear message rather than being approximated.
public enum SuggestionStyle { Orthogonal, Allow45 }

// Which elbow families a proposal is allowed to use. Only45 is genuinely restrictive: a route
// whose every bend is 45° is impossible where the run has to turn a right angle, so that mode
// can honestly return nothing.
public enum SuggestionBends { Both, Only45, Only90 }
public enum SuggestionRanking { FewestElbows, Shortest }

// Point plus the unit direction pointing away from the element, along its connector.
// The route leaves Start.Point along Start.Outward and arrives at End.Point travelling
// against End.Outward (a new pipe in front of a connector faces back into it).
public readonly record struct RouteTerminal(RoutePoint Point, RoutePoint Outward);

public sealed record RouteSuggestion(IReadOnlyList<RoutePoint> Points, int Elbows, int Diagonals, double LengthMm,
    bool Detour = false, int FortyFives = 0, int Nineties = 0)
{
    public string Summary => (Diagonals == 0
        ? $"{Elbows} × 90° elbow, {LengthMm:0} mm"
        : $"{Elbows} elbow(s), {Diagonals} at 45°, {LengthMm:0} mm") + (Detour ? " · detour" : "");
}

public static class SuggestionRouting
{
    private const double Tol = 1e-6;
    // cos(45°): the only bend other than 90° that a real pipe/duct elbow can make.
    private const double DiagonalDot = 0.70710678118654752;

    // `style` chooses which elbow families are generated (90° only, or 45° risers too);
    // `ranking` chooses the sort key. `minimumSegmentMm` is the shortest leg a candidate
    // may contain (fitting room). `startLeadMm`/`endLeadMm` are how much straight the route must
    // leave before its first bend and keep after its last one: a bend that sits right next to the
    // new tee/tap of the source has no room to be built, so the caller asks for more there.
    // Zero means "one minimum leg".
    public static IReadOnlyList<RouteSuggestion> Suggest(RouteTerminal start, RouteTerminal end, SuggestionStyle style,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 3,
        double detourMm = 300, RouteClearanceField? clearance = null, SuggestionBends bends = SuggestionBends.Both,
        double startLeadMm = 0, double endLeadMm = 0)
    {
        if (!double.IsFinite(minimumSegmentMm) || minimumSegmentMm <= 0)
            throw new ArgumentException("Suggestion routing needs a positive minimum segment length.");
        if (!double.IsFinite(detourMm) || detourMm < 0)
            throw new ArgumentException("The detour offset must be zero or positive.");
        if (!double.IsFinite(startLeadMm) || startLeadMm < 0 || !double.IsFinite(endLeadMm) || endLeadMm < 0)
            throw new ArgumentException("The lead lengths must be zero or positive.");
        if (maxResults is < 1 or > 9) throw new ArgumentException("Ask for between 1 and 9 suggestions.");
        if (!Finite(start.Point) || !Finite(end.Point))
            throw new ArgumentException("Suggestion routing needs finite connection points.");
        var u0 = Axis(start.Outward, "start");
        var u1 = Axis(end.Outward, "end");
        var separation = RouteGeometry.Distance(start.Point, end.Point);
        if (separation <= minimumSegmentMm)
            throw new ArgumentException($"The two connection points are only {separation:0} mm apart and this size needs {minimumSegmentMm:0} mm either side of a bend. Route this pair manually.");

        var lead0 = startLeadMm > 0 ? startLeadMm : minimumSegmentMm;
        var lead1 = endLeadMm > 0 ? endLeadMm : minimumSegmentMm;
        // 45°-only corners are cut with two 45° elbows, which needs the bend further from the
        // connection than a single 90° elbow does. Try the ordinary leads and the doubled set.
        (double Start, double End)[] leads = bends == SuggestionBends.Only45
            ? new[] { (Start: lead0, End: lead1), (Start: 2 * lead0, End: 2 * lead1) }
            : new[] { (Start: lead0, End: lead1) };
        var found = new List<RouteSuggestion>();
        foreach (var (leadStart, leadEnd) in leads)
        {
            var s0 = ViewportGeometry.Add(start.Point, ViewportGeometry.Scale(u0, leadStart));
            var e0 = ViewportGeometry.Add(end.Point, ViewportGeometry.Scale(u1, leadEnd));
            var delta = ViewportGeometry.Subtract(e0, s0);
            // Cutting a corner moves the bend back towards the connection, so only the doubled
            // lead set can afford it and still honour the lead the caller asked for.
            var canCut = leadStart > lead0 + 1e-9 || leadEnd > lead1 + 1e-9;
            void Consider(IReadOnlyList<RoutePoint> moves, bool detour)
            {
                var points = new List<RoutePoint>(moves.Count + 3) { start.Point, s0 };
                var cursor = s0;
                foreach (var move in moves) { cursor = ViewportGeometry.Add(cursor, move); points.Add(cursor); }
                points.Add(end.Point);
                if (Simplify(points) is not { } simplified) return;
                foreach (var candidate in Candidates(simplified, u0, u1, minimumSegmentMm, bends, canCut))
                {
                    if (clearance is not null && !clearance.IsClear(candidate)) continue;   // hits an existing run
                    var measured = Measure(candidate, detour);
                    if (bends == SuggestionBends.Only45 && measured.Nineties > 0) continue;
                    if (bends == SuggestionBends.Only90 && measured.FortyFives > 0) continue;
                    found.Add(measured);
                }
            }
            foreach (var moves in MoveFamilies(delta, style))
            {
                foreach (var order in Permutations(moves)) Consider(order, detour: false);
                // A perpendicular out-and-back leg inserted around the same moves lets the route
                // turn around when the two connectors face the same way (or the target is behind
                // the source). It also gives the "exactly N fittings" request something to aim at.
                if (detourMm <= 0) continue;
                // The sideways loop is a leg like any other, so it must be long enough for a fitting
                // on this size too — a 300 mm step is no use on a Ø300 run.
                var detour = Math.Max(detourMm, minimumSegmentMm);
                foreach (var axis in PerpendicularAxes(u0))
                    foreach (var order in Permutations(moves))
                    {
                        var loop = new List<RoutePoint>(order.Count + 2) { ViewportGeometry.Scale(axis, detour) };
                        loop.AddRange(order);
                        loop.Add(ViewportGeometry.Scale(axis, -detour));
                        Consider(loop, detour: true);
                    }
            }
        }
        var ranked = found
            .GroupBy(candidate => Key(candidate.Points))
            .Select(group => group.OrderBy(candidate => candidate.LengthMm).First());
        var ordered = ranking == SuggestionRanking.Shortest
            ? ranked.OrderBy(candidate => candidate.LengthMm).ThenBy(candidate => candidate.Elbows)
            : ranked.OrderBy(candidate => candidate.Elbows).ThenBy(candidate => candidate.LengthMm);
        return ordered.Take(maxResults).ToList();
    }

    // The route itself, plus — when only 45° elbows are allowed — the same route with every
    // right angle replaced by two 45° elbows. Both are re-validated, so a corner that cannot be
    // cut cleanly (no straight left for the elbows) is simply not offered.
    private static IEnumerable<IReadOnlyList<RoutePoint>> Candidates(IReadOnlyList<RoutePoint> points,
        RoutePoint u0, RoutePoint u1, double minimumSegmentMm, SuggestionBends bends, bool canCut)
    {
        if (!Valid(points, u0, u1, minimumSegmentMm)) yield break;
        if (bends != SuggestionBends.Only45 || CountNineties(points) == 0) { yield return points; yield break; }
        if (!canCut) yield break;    // a 90° route is not a 45°-only route
        if (Chamfer45(points, minimumSegmentMm) is not { } chamfered) yield break;
        if (CountNineties(chamfered) > 0) yield break;
        if (!Valid(chamfered, u0, u1, minimumSegmentMm)) yield break;
        yield return chamfered;
    }

    // Cut a corner with two 45° elbows: at each 90° corner, come back d along the incoming leg
    // and go d along the outgoing leg, joining the two with a short diagonal. That diagonal is
    // the "stub" between the two 45s, and it is the only way to turn a corner using 45° elbows.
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

    public static string StyleLabel(SuggestionStyle style) => style == SuggestionStyle.Allow45
        ? "45° risers allowed" : "90° elbows only";

    public static string BendsLabel(SuggestionBends bends) => bends switch
    {
        SuggestionBends.Only45 => "45° only",
        SuggestionBends.Only90 => "90° only",
        _ => "45° + 90°"
    };

    public static string RankingLabel(SuggestionRanking ranking) => ranking == SuggestionRanking.Shortest
        ? "shortest first" : "fewest elbows first";

    // One move list per elbow family: the plain orthogonal staircase, then one list per
    // horizontal axis that can ride with the elevation change at exactly 45°.
    private static IEnumerable<IReadOnlyList<RoutePoint>> MoveFamilies(RoutePoint delta, SuggestionStyle style)
    {
        var axes = new List<RoutePoint>(3);
        if (Math.Abs(delta.X) > Tol) axes.Add(new RoutePoint(delta.X, 0, 0));
        if (Math.Abs(delta.Y) > Tol) axes.Add(new RoutePoint(0, delta.Y, 0));
        if (Math.Abs(delta.Z) > Tol) axes.Add(new RoutePoint(0, 0, delta.Z));
        if (axes.Count > 0) yield return axes;
        if (style != SuggestionStyle.Allow45 || Math.Abs(delta.Z) <= Tol) yield break;
        foreach (var paired in new[] { new RoutePoint(delta.X, 0, 0), new RoutePoint(0, delta.Y, 0) })
        {
            var horizontal = paired.X != 0 ? paired.X : paired.Y;
            if (Math.Abs(horizontal) <= Tol) continue;
            var rise = Math.Min(Math.Abs(horizontal), Math.Abs(delta.Z));   // shared 45° offset
            var diagonal = new RoutePoint(
                paired.X == 0 ? 0 : Math.CopySign(rise, paired.X),
                paired.Y == 0 ? 0 : Math.CopySign(rise, paired.Y),
                Math.CopySign(rise, delta.Z));
            var remainder = new List<RoutePoint> { diagonal };
            var leftoverHorizontal = Math.Abs(horizontal) - rise;
            if (leftoverHorizontal > Tol)
                remainder.Add(paired.X != 0
                    ? new RoutePoint(Math.CopySign(leftoverHorizontal, paired.X), 0, 0)
                    : new RoutePoint(0, Math.CopySign(leftoverHorizontal, paired.Y), 0));
            var leftoverRise = Math.Abs(delta.Z) - rise;
            if (leftoverRise > Tol) remainder.Add(new RoutePoint(0, 0, Math.CopySign(leftoverRise, delta.Z)));
            foreach (var axis in axes)
            {
                if (axis.X != 0 && paired.X != 0) continue;   // paired horizontal axis
                if (axis.Y != 0 && paired.Y != 0) continue;
                if (axis.Z != 0) continue;                    // elevation is on the diagonal
                remainder.Add(axis);
            }
            if (remainder.Count > 1) yield return remainder;
        }
    }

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

    private static bool Valid(IReadOnlyList<RoutePoint> points, RoutePoint startOutward, RoutePoint endOutward, double minimumSegmentMm)
    {
        var directions = new List<RoutePoint>(points.Count);
        for (var i = 1; i < points.Count; i++)
        {
            var length = RouteGeometry.Distance(points[i - 1], points[i]);
            if (length < minimumSegmentMm * 0.5 - Tol) return false;    // too short for a fitting
            if (Direction(points[i - 1], points[i]) is not { } direction) return false;
            directions.Add(direction);
        }
        if (directions.Count == 0) return false;
        if (ViewportGeometry.Dot(directions[0], startOutward) < 1 - 1e-9) return false;
        if (ViewportGeometry.Dot(directions[^1], ViewportGeometry.Scale(endOutward, -1)) < 1 - 1e-9) return false;
        // Only two fittings exist: 90° and 45°. Anything sharper than 45° (the 135° "V" bend, a
        // 30° kink or a 180° hairpin) cannot be built and is never offered.
        for (var i = 1; i < directions.Count; i++)
        {
            var dot = ViewportGeometry.Dot(directions[i - 1], directions[i]);
            if (Math.Abs(dot) <= 1e-6) continue;                    // 90° elbow
            if (Math.Abs(dot - DiagonalDot) <= 1e-6) continue;      // 45° elbow
            return false;
        }
        return true;
    }

    // The two axes a route can step sideways on before it turns around.
    // A 45° diagonal start has no single perpendicular plane to step sideways in, so it gets no
    // detour family; the direct and cut-corner routes still cover it.
    private static IEnumerable<RoutePoint> PerpendicularAxes(RoutePoint outward)
    {
        var nonzero = (outward.X != 0 ? 1 : 0) + (outward.Y != 0 ? 1 : 0) + (outward.Z != 0 ? 1 : 0);
        if (nonzero != 1) return Array.Empty<RoutePoint>();
        return outward.X != 0
            ? new[] { new RoutePoint(0, 1, 0), new RoutePoint(0, 0, 1) }
            : outward.Y != 0
                ? new[] { new RoutePoint(1, 0, 0), new RoutePoint(0, 0, 1) }
                : new[] { new RoutePoint(1, 0, 0), new RoutePoint(0, 1, 0) };
    }

    private static RouteSuggestion Measure(IReadOnlyList<RoutePoint> points, bool detour)
    {
        var length = 0d; var diagonals = 0; var fortyFives = 0; var nineties = 0;
        for (var i = 1; i < points.Count; i++)
        {
            length += RouteGeometry.Distance(points[i - 1], points[i]);
            if (Direction(points[i - 1], points[i]) is { } direction &&
                ((Math.Abs(direction.X) > 1e-9 ? 1 : 0) + (Math.Abs(direction.Y) > 1e-9 ? 1 : 0) + (Math.Abs(direction.Z) > 1e-9 ? 1 : 0)) > 1)
                diagonals++;
        }
        // Count the bends by angle, so "45° only" can be enforced exactly.
        for (var i = 2; i < points.Count; i++)
        {
            var incoming = Direction(points[i - 2], points[i - 1]);
            var outgoing = Direction(points[i - 1], points[i]);
            if (incoming is not { } before || outgoing is not { } after) continue;
            var dot = ViewportGeometry.Dot(before, after);
            if (Math.Abs(dot) <= 1e-6) nineties++;
            else if (dot > 0) fortyFives++;
        }
        return new RouteSuggestion(points.ToArray(), points.Count - 2, diagonals, length, detour, fortyFives, nineties);
    }

    private static RoutePoint? Direction(RoutePoint from, RoutePoint to)
    {
        var length = RouteGeometry.Distance(from, to);
        return length <= Tol ? null : ViewportGeometry.Scale(ViewportGeometry.Subtract(to, from), 1 / length);
    }

    // A terminal direction is either one world axis (every connector, every branch) or an exact
    // 45° diagonal in one world plane (a 45° wye/lateral branch, or a 45° bend off a draft's last
    // leg). Anything else is refused. Returned as a unit vector.
    private static RoutePoint Axis(RoutePoint direction, string name)
    {
        if (!Finite(direction)) throw new ArgumentException($"The {name} connection direction must be finite.");
        var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (!double.IsFinite(length) || length <= Tol)
            throw new ArgumentException($"The {name} connection direction must be nonzero.");
        var unit = ViewportGeometry.Scale(direction, 1 / length);
        var components = (Math.Abs(unit.X) > 1e-6 ? 1 : 0) + (Math.Abs(unit.Y) > 1e-6 ? 1 : 0) + (Math.Abs(unit.Z) > 1e-6 ? 1 : 0);
        if (components == 1)
            return new RoutePoint(
                Math.Abs(unit.X) > 1e-6 ? Math.Sign(unit.X) : 0,
                Math.Abs(unit.Y) > 1e-6 ? Math.Sign(unit.Y) : 0,
                Math.Abs(unit.Z) > 1e-6 ? Math.Sign(unit.Z) : 0);
        if (components == 2 && IsFortyFive(unit))
            return new RoutePoint(
                Math.Abs(unit.X) > 1e-6 ? Math.Sign(unit.X) * DiagonalDot : 0,
                Math.Abs(unit.Y) > 1e-6 ? Math.Sign(unit.Y) * DiagonalDot : 0,
                Math.Abs(unit.Z) > 1e-6 ? Math.Sign(unit.Z) * DiagonalDot : 0);
        throw new ArgumentException($"The {name} connector is not axis-aligned or 45°. Suggestion routing handles straight connectors on the three axes and 45° branch directions only; route this pair manually.");
    }

    // Two nonzero components, both of magnitude cos(45°): a 45° diagonal in a world plane.
    private static bool IsFortyFive(RoutePoint unit)
    {
        foreach (var component in new[] { unit.X, unit.Y, unit.Z })
            if (Math.Abs(component) > 1e-6 && Math.Abs(Math.Abs(component) - DiagonalDot) > 1e-6) return false;
        return true;
    }

    private static bool Finite(RoutePoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y) && double.IsFinite(point.Z);

    private static string Key(IReadOnlyList<RoutePoint> points) =>
        string.Join(";", points.Select(p => $"{Math.Round(p.X, 1)},{Math.Round(p.Y, 1)},{Math.Round(p.Z, 1)}"));
}
