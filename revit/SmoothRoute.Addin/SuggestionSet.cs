namespace SmoothRoute;

// Turns "every terminal this element offers" × "every terminal the other element offers"
// into one ranked, deduplicated list the viewport can cycle through. Terminal extraction
// needs Revit (a connector/centreline pick), so it stays outside; everything that decides
// which proposals survive and in what order lives here and is covered by the core checks.
public sealed record SuggestionOption(RouteSuggestion Route, SuggestionStyle Style, int StartIndex, int EndIndex)
{
    public string Label => $"{SuggestionRouting.StyleLabel(Style)} · {Route.Summary}";
}

public static class SuggestionSet
{
    // Both styles are generated for every terminal pair so the user can compare a 90°-only
    // route with a 45° variant of the same connection; identical geometry collapses to one.
    public static IReadOnlyList<SuggestionOption> Build(IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends,
        SuggestionRanking ranking = SuggestionRanking.FewestElbows, double minimumSegmentMm = 100, int maxResults = 6)
    {
        if (starts is null || ends is null || starts.Count == 0 || ends.Count == 0)
            throw new ArgumentException("Suggestion routing needs at least one connection terminal on each side.");
        if (maxResults is < 1 or > 24) throw new ArgumentException("Ask for between 1 and 24 suggestions.");
        var options = new List<SuggestionOption>();
        foreach (var style in new[] { SuggestionStyle.Orthogonal, SuggestionStyle.Allow45 })
            for (var start = 0; start < starts.Count; start++)
                for (var end = 0; end < ends.Count; end++)
                {
                    IReadOnlyList<RouteSuggestion> routes;
                    try
                    {
                        routes = SuggestionRouting.Suggest(starts[start], ends[end], style, ranking, minimumSegmentMm, maxResults: 3);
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
        var ordered = ranking == SuggestionRanking.Shortest
            ? unique.OrderBy(option => option.Route.LengthMm).ThenBy(option => option.Route.Elbows)
            : unique.OrderBy(option => option.Route.Elbows).ThenBy(option => option.Route.LengthMm);
        return ordered.Take(maxResults).ToList();
    }

    public static string Describe(IReadOnlyList<SuggestionOption> options, int index) => options.Count == 0
        ? "No suggestion fits these two connections. Draw the route manually."
        : $"Suggestion {Math.Clamp(index, 1, options.Count)}/{options.Count} · {options[Math.Clamp(index - 1, 0, options.Count - 1)].Label}";

    private static string Key(IReadOnlyList<RoutePoint> points) =>
        string.Join(";", points.Select(p => $"{Math.Round(p.X, 1)},{Math.Round(p.Y, 1)},{Math.Round(p.Z, 1)}"));
}
