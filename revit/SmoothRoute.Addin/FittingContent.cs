namespace SmoothRoute;

// Revit-free pre-flight for *finish* snaps (route → existing pipe/duct/conduit).
// A finish needs a routing rule in the destination type: a union for a straight end
// join, an elbow for a turning end join, a junction for an interior tee/tap. When the
// type has none, Create fails and the transaction rolls back, which is the most
// common "it just errors" case. This layer only writes the sentence; the Revit side
// reads the rules and the post-Create verification still decides.
internal enum FinishNeed { EndJoin, InteriorBranch }

// Configuration read from one routing-preference group of the destination type.
internal readonly record struct FittingGroupContent(int Rules, IReadOnlyList<string> Names)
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

    // True when the hovered finish is known to be doomed, so the HUD can shout instead
    // of letting the user press Create and lose the transaction to a rollback.
    public static bool KnownMissing(FinishNeed need, FittingGroupContent unions, FittingGroupContent elbows,
        FittingGroupContent junctions, bool strict) => strict &&
        (need == FinishNeed.InteriorBranch ? !junctions.HasRules : !unions.HasRules || !elbows.HasRules);
}
