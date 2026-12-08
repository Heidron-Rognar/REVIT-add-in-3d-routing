namespace SmoothRoute;

// Revit-free pre-flight for *finish* snaps (route → existing pipe/duct/conduit).
// A finish needs a routing rule in the destination type: a union for a straight end
// join, an elbow for a turning end join, a junction for an interior tee/tap. When the
// type has none, Create fails and the transaction rolls back, which is the most
// common "it just errors" case. This layer only writes the sentence; the Revit side
// reads the rules and the post-Create verification still decides.
internal enum FinishNeed { EndJoin, InteriorBranch }

// Configuration read from one routing-preference group of the destination type.
// `Known` is false when the read itself failed: "no rules" and "could not read" are then
// not the same claim, so nothing is blocked on a read that never happened.
internal readonly record struct FittingGroupContent(int Rules, IReadOnlyList<string> Names, bool Known = true)
{
    public bool HasRules => Rules > 0;
}

internal static class FinishContentAdvisor
{
    // `strict` = we are confident which rule group Revit must use (native pipe finishes).
    // Ducts and conduits can resolve a finish through content we cannot name in this
    // build, so there an empty group makes no claim at all instead of a false warning.
    public static string Describe(FinishNeed need, FittingGroupContent unions, FittingGroupContent elbows,
        FittingGroupContent junctions, bool strict)
    {
        if (need == FinishNeed.InteriorBranch)
        {
            if (junctions.HasRules) return $"content: {junctions.Rules} junction rule(s) — still verified at Create.";
            return strict
                ? "content: NO JUNCTION RULE on this type — Create will fail; add a tee/tap family to the pipe type's routing preferences."
                : string.Empty;
        }
        if (!unions.HasRules || !elbows.HasRules)
        {
            var missing = (!unions.HasRules, !elbows.HasRules) switch
            {
                (true, true) => "no union or elbow rule",
                (true, false) => "no union rule",
                _ => "no elbow rule"
            };
            if (strict)
                return $"content: {missing} on this type — a straight join or turn will fail; add the fitting family to its routing preferences.";
            return (!unions.HasRules && !elbows.HasRules) ? string.Empty :
                $"content: {missing} on this type — that finish will likely fail.";
        }
        return $"content: union + elbow rules present ({unions.Rules}/{elbows.Rules}) — still verified at Create.";
    }

    // The same question for the *source* of a route: joining to an open pipe end needs a union
    // when the route carries straight on and an elbow when it turns. Naming the missing one is
    // what turns Revit's bare "failed to insert union" into an instruction.
    public static string DescribeSource(FittingGroupContent unions, FittingGroupContent elbows)
    {
        if (!unions.Known && !elbows.Known) return string.Empty;
        return (unions.Known && !unions.HasRules, elbows.Known && !elbows.HasRules) switch
        {
            (true, true) => "no union or elbow rule on this type · Create cannot join to this open end until a fitting is added to its routing preferences",
            (true, false) => "no union rule on this type · extending straight on will fail at Create; turn with a bend, or add a union to its routing preferences",
            (false, true) => "no elbow rule on this type · a turning connection will fail at Create; extend straight on, or add an elbow to its routing preferences",
            _ => string.Empty
        };
    }

    // Pipes no longer use a union here at all: a straight first segment lengthens the run itself,
    // so only a turning first segment needs content. Keeps the HUD honest for pipe picks.
    public static string DescribePipeSource(FittingGroupContent elbows) =>
        !elbows.Known || elbows.HasRules
            ? string.Empty
            : "no elbow rule on this type · a turning first segment will fail at Create; a straight first segment lengthens this pipe itself, which needs no fitting";

    // Returns the sentence that stops a doomed connection before Revit is asked, or null when
    // the rule group the join needs is actually present.
    public static string? MissingSourceFitting(StartFittingKind kind, string category,
        FittingGroupContent unions, FittingGroupContent elbows)
    {
        var group = kind == StartFittingKind.Union ? unions : elbows;
        if (!group.Known || group.HasRules) return null;
        return kind == StartFittingKind.Union
            ? $"This {category} type has no union in its routing preferences, so two {category} ends cannot be joined in a straight line. " +
              "Add a union fitting to the type (Routing Preferences → Unions), or make the first segment turn so an elbow is used."
            : $"This {category} type has no elbow in its routing preferences, so the route cannot turn at the connection. " +
              "Add an elbow fitting to the type (Routing Preferences → Elbows), or extend straight on so a union is used.";
    }

    // True when the hovered finish is known to be doomed, so the HUD can shout instead
    // of letting the user press Create and lose the transaction to a rollback.
    public static bool KnownMissing(FinishNeed need, FittingGroupContent unions, FittingGroupContent elbows,
        FittingGroupContent junctions, bool strict) => strict &&
        (need == FinishNeed.InteriorBranch ? !junctions.HasRules : !unions.HasRules || !elbows.HasRules);
}
