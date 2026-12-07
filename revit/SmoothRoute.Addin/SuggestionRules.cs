namespace SmoothRoute;

// Revit-free rules shared by suggestion routing and the nearby-snap auto-connect. Everything
// here decides WHICH directions a connection may use and which sizes may join; the Revit side
// only reads the model and hands these lists in. Covered by the core checks.

// The size of one connection port: a round opening (pipe, conduit, round duct) or a
// rectangular duct opening. Matching is exact to 0.001 mm, the same tolerance the finish
// snap uses, so a planned end never disagrees with the destination check at Create.
public readonly record struct PortSize(bool Round, double DiameterMm, double WidthMm, double HeightMm)
{
    public bool Matches(PortSize other)
    {
        if (Round != other.Round) return false;
        return Round
            ? Math.Abs(DiameterMm - other.DiameterMm) <= 0.001
            : Math.Abs(WidthMm - other.WidthMm) <= 0.001 && Math.Abs(HeightMm - other.HeightMm) <= 0.001;
    }

    public string Describe() => Round ? $"Ø{DiameterMm:0.##} mm" : $"{WidthMm:0.##} × {HeightMm:0.##} mm";
}

public static class SuggestionRules
{
    // cos(45°). Every bend other than 90° is one of these, measured between unit directions.
    private static readonly double Half = Math.Sqrt(0.5);
    private static readonly RoutePoint[] Axes =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1)
    };
    // The twelve 45° directions in a world plane (three planes, four sign pairs each).
    private static readonly RoutePoint[] Diagonals = BuildDiagonals();

    public const string MiddleTargetRefusal =
        "45° only: a branch into the second run would be a 90° tee, so its MIDDLE is not offered. " +
        "Choose that run's END, or set Bends to 45° + 90°.";

    public const string NoWyeRefusal =
        "45° only: a 45° branch needs a 45° wye on a pipe type that has wye content. This branch has none " +
        "(a duct, a tap, or a pipe type without wye rules), so it would be a 90° tee. Choose the first run's END, " +
        "or set Bends to 45° + 90°.";

    // A 90° branch into the second run is the only junction a destination can make, so 45°-only
    // never offers a middle target.
    public static bool MiddleTargetAllowed(SuggestionBends bends) => bends != SuggestionBends.Only45;

    // The route size a candidate must leave on: the source's profile, which every end-to-end
    // and tee join has to match. Pipes and conduits are round; ducts are rectangular only when
    // both sides are known.
    public static PortSize RouteSize(bool pipeOrConduit, double diameterMm, double widthMm, double heightMm) =>
        pipeOrConduit || widthMm <= 0 || heightMm <= 0
            ? new PortSize(true, diameterMm, 0, 0)
            : new PortSize(false, 0, widthMm, heightMm);

    // Keeps only the end terminals whose free opening is the same size as the route. Terminals and
    // sizes are parallel lists; a mismatch is dropped here, not discovered after Create.
    public static IReadOnlyList<RouteTerminal> MatchingEnds(IReadOnlyList<RouteTerminal> ends,
        IReadOnlyList<PortSize> sizes, PortSize route)
    {
        var matching = new List<RouteTerminal>(ends.Count);
        for (var i = 0; i < ends.Count && i < sizes.Count; i++)
            if (sizes[i].Matches(route)) matching.Add(ends[i]);
        return matching;
    }

    // Directions a free start (no fixed connector) may leave along, from the anchor. When the draft
    // already travels along `incoming`, a direction is kept only if the bend between the two is one
    // the mode can build: straight, 45°, and 90° in Both/Only90 only. A reversal is never kept.
    public static IReadOnlyList<RouteTerminal> FreeStarts(RoutePoint anchor, RoutePoint? incoming, SuggestionBends bends)
    {
        var candidates = new List<RoutePoint>(Axes.Length + Diagonals.Length);
        candidates.AddRange(Axes);
        if (bends != SuggestionBends.Only90) candidates.AddRange(Diagonals);
        var result = new List<RouteTerminal>(candidates.Count);
        var incomingUnit = incoming is { } direction ? Unit(direction) : (RoutePoint?)null;
        foreach (var outward in candidates)
        {
            if (incomingUnit is { } before && !AllowedBend(before, outward, bends)) continue;
            result.Add(new RouteTerminal(anchor, outward));
        }
        return result;
    }

    // First segment out of a branch point on a run (its foot). Both: the four perpendiculars, which is
    // the 90° tee. 45° only: the eight 45° wye/lateral directions, in both along-run directions and
    // every perpendicular, and only for a horizontal pipe whose wye content may exist.
    public static IReadOnlyList<RouteTerminal> BranchStarts(RoutePoint foot, RoutePoint runAxis, bool allow45Wye, SuggestionBends bends)
    {
        var axis = Unit(runAxis);
        if (bends != SuggestionBends.Only45)
            return Perpendiculars(axis).Select(perpendicular => new RouteTerminal(foot, perpendicular)).ToList();
        if (!allow45Wye || IsVertical(axis)) return Array.Empty<RouteTerminal>();
        var wyes = new List<RouteTerminal>(8);
        foreach (var perpendicular in Perpendiculars(axis))
            foreach (var along in new[] { 1d, -1d })
                wyes.Add(new RouteTerminal(foot, Scale(Add(Scale(axis, along), perpendicular), Half)));
        return wyes;
    }

    // The approach to a branch destination (a tee/tap): always perpendicular to the run.
    public static IReadOnlyList<RouteTerminal> BranchEnds(RoutePoint foot, RoutePoint runAxis) =>
        Perpendiculars(Unit(runAxis)).Select(perpendicular => new RouteTerminal(foot, perpendicular)).ToList();

    // The nearest route the engine can build from one of `starts` to one of `ends`: fewest
    // elbows, then shortest, the same ranking the suggestion panel uses by default. Null when no
    // clash-free route exists in these bends.
    public static RouteSuggestion? BestRoute(IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends,
        SuggestionBends bends, double minimumLegMm, RouteClearanceField? clearance, double startLeadMm, double endLeadMm)
    {
        if (starts.Count == 0 || ends.Count == 0) return null;
        var plan = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumLegMm, maxResults: 1,
            clearance: clearance, bends: bends, startLeadMm: startLeadMm, endLeadMm: endLeadMm);
        return plan.Options.Count == 0 ? null : plan.Options[0].Route;
    }

    private static bool AllowedBend(RoutePoint before, RoutePoint after, SuggestionBends bends)
    {
        var dot = before.X * after.X + before.Y * after.Y + before.Z * after.Z;
        if (Math.Abs(dot - 1) <= 1e-6) return true;                                  // straight on
        if (Math.Abs(dot - Half) <= 1e-6) return bends != SuggestionBends.Only90;    // 45°
        if (Math.Abs(dot) <= 1e-6) return bends != SuggestionBends.Only45;           // 90°
        return false;                                                                 // sharper bends are never built
    }

    // Both perpendiculars of a horizontal run (side and the other side), then up and down.
    // A vertical run has no side: the four world horizontals are the perpendiculars.
    private static List<RoutePoint> Perpendiculars(RoutePoint axis)
    {
        if (IsVertical(axis))
            return new List<RoutePoint> { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0) };
        // axis × Z, normalised: the horizontal side of the run.
        var side = Unit(new RoutePoint(axis.Y, -axis.X, 0));
        return new List<RoutePoint> { side, Scale(side, -1), new(0, 0, 1), new(0, 0, -1) };
    }

    private static bool IsVertical(RoutePoint unit) => Math.Abs(unit.Z) > 0.99;

    private static RoutePoint[] BuildDiagonals()
    {
        var list = new List<RoutePoint>(12);
        foreach (var sx in new[] { -1d, 1d })
            foreach (var sy in new[] { -1d, 1d })
            {
                list.Add(new RoutePoint(sx * Half, sy * Half, 0));
                list.Add(new RoutePoint(sx * Half, 0, sy * Half));
                list.Add(new RoutePoint(0, sx * Half, sy * Half));
            }
        return list.ToArray();
    }

    private static RoutePoint Unit(RoutePoint v)
    {
        var length = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        if (!double.IsFinite(length) || length <= 1e-12)
            throw new ArgumentException("Connection directions must be finite and nonzero.");
        return new RoutePoint(v.X / length, v.Y / length, v.Z / length);
    }

    private static RoutePoint Scale(RoutePoint v, double k) => new(v.X * k, v.Y * k, v.Z * k);
    private static RoutePoint Add(RoutePoint a, RoutePoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
}
