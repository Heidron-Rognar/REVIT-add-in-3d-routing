namespace SmoothRoute;

// Turns "every terminal this element offers" × "every terminal the other element offers"
// into one ranked, deduplicated list the viewport can cycle through. Terminal extraction
// needs Revit (a connector/centreline pick), so it stays outside; everything that decides
// which proposals survive and in what order lives here and is covered by the core checks.
public sealed record SuggestionOption(RouteSuggestion Route, SuggestionStyle Style, int StartIndex, int EndIndex)
{
    public string Label => $"{SuggestionRouting.StyleLabel(Style)} · {Route.Summary}";
}

// The outcome of asking for a set, including whether the requested fitting count was honoured.
// `TargetElbows` null means "any number"; `Exact` false means the request could not be met and
// the closest counts are shown instead (the panel says so rather than pretending).
public sealed record SuggestionPlan(IReadOnlyList<SuggestionOption> Options, int? TargetElbows, bool Exact)
{
    public string Note => TargetElbows is not { } target
        ? ""
        : Exact
            ? $"exactly {target} fitting(s) as asked"
            : $"no route needs exactly {target} fitting(s) · closest counts shown";
}

public static class SuggestionSet
{
    // Both styles are generated for every terminal pair so the user can compare a 90°-only
    // route with a 45° variant of the same connection; identical geometry collapses to one.
    public static IReadOnlyList<SuggestionOption> Build(IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 6) =>
        Plan(starts, ends, ranking, minimumSegmentMm, maxResults).Options;

    // `targetElbows` guides the search: when the user names a fitting count, only routes with
    // exactly that many elbows are offered. If none exist the nearest counts are shown and
    // `Exact` is false, so the panel can say that instead of silently ignoring the request.
    public static SuggestionPlan Plan(IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 6,
        int? targetElbows = null, double detourMm = 300, RouteClearanceField? clearance = null,
        SuggestionBends bends = SuggestionBends.Both, double startLeadMm = 0, double endLeadMm = 0)
    {
        if (starts is null || ends is null || starts.Count == 0 || ends.Count == 0)
            throw new ArgumentException("Suggestion routing needs at least one connection terminal on each side.");
        if (maxResults is < 1 or > 24) throw new ArgumentException("Ask for between 1 and 24 suggestions.");
        int? target = null;
        if (targetElbows is { } requested)
        {
            if (requested < 0 || requested > 12) throw new ArgumentException("Ask for between 0 and 12 fittings.");
            target = requested;
        }
        var options = new List<SuggestionOption>();
        var styles = bends switch
        {
            SuggestionBends.Only90 => new[] { SuggestionStyle.Orthogonal },
            SuggestionBends.Only45 => new[] { SuggestionStyle.Allow45 },
            _ => new[] { SuggestionStyle.Orthogonal, SuggestionStyle.Allow45 }
        };
        foreach (var style in styles)
            for (var start = 0; start < starts.Count; start++)
                for (var end = 0; end < ends.Count; end++)
                {
                    IReadOnlyList<RouteSuggestion> routes;
                    try
                    {
                        // A deeper per-pair pool: filtering by a fitting count needs the routes
                        // that a "first three" cut would throw away.
                        routes = SuggestionRouting.Suggest(starts[start], ends[end], style, ranking, minimumSegmentMm,
                            maxResults: 9, detourMm: detourMm, clearance: clearance, bends: bends,
                            startLeadMm: startLeadMm, endLeadMm: endLeadMm);
                    }
                    catch (ArgumentException)
                    {
                        continue;   // this pair cannot be connected in this style; other pairs may still work
                    }
                    foreach (var route in routes) options.Add(new SuggestionOption(route, style, start, end));
                }
        var unique = options
            .GroupBy(option => Key(option.Route.Points))
            .Select(group => group.OrderBy(option => option.Route.Elbows).ThenBy(option => option.Route.LengthMm).First());
        var ranked = ranking == SuggestionRanking.Shortest
            ? unique.OrderBy(option => option.Route.LengthMm).ThenBy(option => option.Route.Elbows)
            : unique.OrderBy(option => option.Route.Elbows).ThenBy(option => option.Route.LengthMm);
        if (target is not { } wanted) return new SuggestionPlan(ranked.Take(maxResults).ToList(), null, true);
        var exact = ranked.Where(option => option.Route.Elbows == wanted).ToList();
        if (exact.Count > 0) return new SuggestionPlan(exact.Take(maxResults).ToList(), wanted, true);
        var nearest = ranked
            .OrderBy(option => Math.Abs(option.Route.Elbows - wanted))
            .ThenBy(option => option.Route.Elbows)
            .ThenBy(option => option.Route.LengthMm)
            .ToList();
        return new SuggestionPlan(nearest.Take(maxResults).ToList(), wanted, false);
    }

    public static string Describe(IReadOnlyList<SuggestionOption> options, int index) => options.Count == 0
        ? "No suggestion fits these two connections. Draw the route manually."
        : $"Suggestion {Math.Clamp(index, 1, options.Count)}/{options.Count} · {options[Math.Clamp(index - 1, 0, options.Count - 1)].Label}";

    private static string Key(IReadOnlyList<RoutePoint> points) =>
        string.Join(";", points.Select(p => $"{Math.Round(p.X, 1)},{Math.Round(p.Y, 1)},{Math.Round(p.Z, 1)}"));
}
