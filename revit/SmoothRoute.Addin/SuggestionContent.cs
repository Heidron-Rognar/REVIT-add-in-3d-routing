using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Pre-flight for suggestion routing: does the picked type have the elbow and junction content a
// proposal will need? Reads the type's own routing preferences for pipe, duct and conduit.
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
                ? "45° only · every bend is strictly 45° (90° elbows excluded)"
                : "45° only · every bend is strictly 45°, but this type's elbow content does not name a 45° family, so Create may refuse";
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

    // A middle connection on a duct splits the main and inserts a 3-port Tee. Warn when the duct
    // type has no Junctions rule or is set to Tap without naming a Tee family.
    public static string DescribeDuctMiddle(Document document, ElementId runId)
    {
        try
        {
            if (document.GetElement(runId) is not Duct duct) return string.Empty;
            if (document.GetElement(duct.GetTypeId()) is not DuctType ductType) return string.Empty;
            var junctions = FittingContentReader.Read(document, duct.GetTypeId(), RoutingPreferenceRuleGroupType.Junctions);
            if (!junctions.HasRules)
                return "no junction rule on this duct type · Middle splits with a Tee, so add a Tee rule or connect at End";
            if (ductType.RoutingPreferenceManager.PreferredJunctionType == PreferredJunctionType.Tap &&
                !junctions.Names.Any(n => n.Contains("tee", StringComparison.OrdinalIgnoreCase)))
                return "duct type Preferred Junction Type is Tap with no Tee family named in Junctions · Middle uses a split Tee, so set the duct type to Tee or connect at End";
            return string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
