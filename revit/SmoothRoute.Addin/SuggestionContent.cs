using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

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
        var has45 = names.Contains("45", StringComparison.Ordinal);
        if (bends == SuggestionBends.Only45)
            return has45
                ? "45° only · every corner is cut with two 45° elbows and a short diagonal"
                : "45° only · every corner is cut with two 45° elbows, but this type's elbow content does not name a 45° family, so Create may refuse";
        return has45
            ? string.Empty
            : "elbow content does not name a 45° family · if a 45° bend fails, set Bends to 90° only";
    }

    // A middle start on a pipe whose type prefers a Tap needs a junction/takeoff rule. Nothing
    // can be tapped without one, and the failure only shows up after Create, so say it first.
    public static string DescribeTapStart(Document document, ElementId runId)
    {
        try
        {
            if (document.GetElement(runId) is not Pipe main) return string.Empty;
            if (!PipeJunctionPreference.UsesTap(main)) return string.Empty;
            return PipeJunctionPreference.ReadJunctionContent(main).HasJunctionRules
                ? string.Empty
                : "no junction/takeoff rule on this pipe type · a tap cannot be created; set the type's Preferred Junction Type to Tee, add tap content, or connect to an end instead";
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
