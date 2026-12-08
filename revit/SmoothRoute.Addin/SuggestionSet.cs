namespace SmoothRoute;

// Turns "every terminal this element offers" × "every terminal the other element offers"
// into one ranked, deduplicated list the viewport can cycle through. Terminal extraction
// needs Revit (a connector/centreline pick), so it stays outside; everything that decides
// which proposals survive and in what order lives here and is covered by the core checks.
public sealed record SuggestionOption(RouteSuggestion Route, SuggestionStyle Style, int StartIndex, int EndIndex)
{
    public string Label =>
        (Route.Elbows > 0 && Route.FortyFives == Route.Elbows
            ? "45° elbows only"
            : Route.Elbows > 0 && Route.Nineties == Route.Elbows
                ? "90° elbows only"
                : SuggestionRouting.StyleLabel(Style)) +
        $" · {Route.Summary}";
}

// The outcome of asking for a set, including which elbow counts are geometrically reachable
// under the active bend mode and whether the requested elbow count was satisfied strictly.
// `TargetElbows` null means "any number"; when a specific count cannot be met, `Exact` is
// false, `Options` is empty (never a silent fallback to a different elbow count), and
// `ReachableElbows` tells the UI which counts to enable vs grey out.
public sealed record SuggestionPlan(IReadOnlyList<SuggestionOption> Options, int? TargetElbows, bool Exact,
    IReadOnlyList<int>? AvailableElbows = null)
{
    public IReadOnlyList<int> ReachableElbows => AvailableElbows ?? Array.Empty<int>();

    public string Note => TargetElbows is not { } target
        ? ""
        : Exact
            ? $"exactly {target} elbow(s) as asked"
            : ReachableElbows.Count > 0
                ? $"no route can use exactly {target} elbow(s) here · possible: {string.Join(", ", ReachableElbows)}"
                : $"no route can use exactly {target} elbow(s) here";
}

public static class SuggestionSet
{
    // Both styles are generated for every terminal pair so the user can compare a 90°-only
    // route with a 45° variant of the same connection; identical geometry collapses to one.
    public static IReadOnlyList<SuggestionOption> Build(IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 6) =>
        Plan(starts, ends, ranking, minimumSegmentMm, maxResults).Options;

    // `targetElbows` is strictly enforced: when the user names an elbow count, only routes with
    // that exact number of elbows are returned; if none exist `Options` is empty (`Exact = false`)
    // and `ReachableElbows` lists the counts that ARE possible for the UI to enable.
    // `Only45` and `Only90` are likewise strictly enforced across every bend in every option.
    public static SuggestionPlan Plan(IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 6,
        int? targetElbows = null, double detourMm = 300, RouteClearanceField? clearance = null,
        SuggestionBends bends = SuggestionBends.Both, double startLeadMm = 0, double endLeadMm = 0,
        Func<SuggestionOption, bool>? accept = null)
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
                        routes = SuggestionRouting.SuggestPool(starts[start], ends[end], style, ranking, minimumSegmentMm,
                            detourMm: detourMm, clearance: clearance, bends: bends,
                            startLeadMm: startLeadMm, endLeadMm: endLeadMm);
                    }
                    catch (ArgumentException)
                    {
                        continue;   // this pair cannot be connected in this style; other pairs may still work
                    }
                    foreach (var route in routes)
                    {
                        if (!SuggestionRouting.MatchesBends(route, bends, starts[start], ends[end])) continue;
                        var option = new SuggestionOption(route, style, start, end);
                        if (accept is not null && !accept(option)) continue;
                        options.Add(option);
                    }
                }
        var unique = options
            .GroupBy(option => Key(option.Route.Points))
            .Select(group => group
                .OrderBy(option => starts[option.StartIndex].Is45Branch ? 1 : 0)
                .ThenBy(option => option.Route.Elbows)
                .ThenBy(option => option.Route.LengthMm)
                .First());
        var ranked = (ranking == SuggestionRanking.Shortest
            ? unique.OrderBy(option => Math.Round(option.Route.LengthMm, 3))
                    .ThenBy(option => option.Route.Elbows)
                    .ThenBy(option => VerticalTerminals(starts[option.StartIndex], ends[option.EndIndex]))
                    .ThenBy(option => starts[option.StartIndex].Is45Branch ? 1 : 0)
            : unique.OrderBy(option => option.Route.Elbows)
                    .ThenBy(option => VerticalTerminals(starts[option.StartIndex], ends[option.EndIndex]))
                    .ThenBy(option => Math.Round(option.Route.LengthMm, 1))
                    .ThenBy(option => starts[option.StartIndex].Is45Branch ? 1 : 0)
                    .ThenBy(option => option.Route.LengthMm))
            .ToList();
        var availableElbows = ranked.Select(option => option.Route.Elbows).Distinct().OrderBy(count => count).ToArray();
        if (target is not { } wanted) return new SuggestionPlan(ranked.Take(maxResults).ToList(), null, true, availableElbows);
        var exact = ranked.Where(option => option.Route.Elbows == wanted).ToList();
        if (exact.Count > 0) return new SuggestionPlan(exact.Take(maxResults).ToList(), wanted, true, availableElbows);
        return new SuggestionPlan(Array.Empty<SuggestionOption>(), wanted, false, availableElbows);
    }

    public static string Describe(IReadOnlyList<SuggestionOption> options, int index) => options.Count == 0
        ? "No suggestion fits these two connections. Draw the route manually."
        : $"Suggestion {Math.Clamp(index, 1, options.Count)}/{options.Count} · {options[Math.Clamp(index - 1, 0, options.Count - 1)].Label}";

    private static int VerticalTerminals(RouteTerminal start, RouteTerminal end) =>
        (IsVertical(start.Outward) ? 1 : 0) + (IsVertical(end.Outward) ? 1 : 0);

    private static bool IsVertical(RoutePoint v)
    {
        var len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return len > 1e-9 && Math.Abs(v.Z) / len >= 0.99;
    }

    private static string Key(IReadOnlyList<RoutePoint> points) =>
        string.Join(";", points.Select(p => $"{Math.Round(p.X, 1)},{Math.Round(p.Y, 1)},{Math.Round(p.Z, 1)}"));
}
