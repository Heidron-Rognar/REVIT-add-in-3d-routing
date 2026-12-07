using Autodesk.Revit.DB;

namespace SmoothRoute;

// Pre-flight for suggestion routing: does the picked type have the elbow content a proposal will
// need? It reads the type's own routing preferences, so it answers exactly the same way for
// pipe, duct and conduit instead of assuming one category's content.
internal static class SuggestionContent
{
    public static string Describe(Document document, ElementId typeId, string category, SuggestionBends bends)
    {
        var elbows = FittingContentReader.Read(document, typeId, RoutingPreferenceRuleGroupType.Elbows);
        if (!elbows.HasRules)
            return $"no elbow rule on this {category} type · Create will fail on any bend until one is added";
        if (bends == SuggestionBends.Only90) return string.Empty;
        var names = string.Join(" ", elbows.Names);
        // A name is only a hint: Revit can serve 45° from a generic elbow family that never says
        // "45" in its name, which is why this is worded as a warning and never blocks anything.
        return names.Contains("45", StringComparison.Ordinal)
            ? string.Empty
            : "elbow content does not name a 45° family · if a 45° bend fails, set Bends to 90° only";
    }
}
