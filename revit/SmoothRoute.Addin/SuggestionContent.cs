using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Pre-flight for suggestion routing: does the picked type have the elbow and junction content a
// proposal will need? Pipes and ducts store rules in `RoutingPreferenceManager`; conduits store
// their default Bend, Union and Tee families on `ConduitType` (`RBS_CURVETYPE_DEFAULT_*`).
internal static class SuggestionContent
{
    public static string Describe(Document document, ElementId typeId, string category, SuggestionBends bends)
    {
        if (ReadConduitCapabilities(document, typeId) is { } conduit)
        {
            if (!conduit.HasBend)
                return "no Bend (elbow) family set on this conduit type · set Bend in Type Properties before creating turns";
            var mode = bends == SuggestionBends.Only45 ? "45° only · " : string.Empty;
            if (!conduit.IsWithFitting)
                return mode + "Conduit without Fittings · routes land on open ends with sweep bends (no couplings or tees)";
            if (!conduit.HasUnion)
                return mode + "no Union/Coupling set on this conduit type · routes land on open ends with sweep bends";
            return bends == SuggestionBends.Only45
                ? "45° only · every bend is strictly 45° (90° elbows excluded)"
                : string.Empty;
        }

        var elbows = FittingContentReader.Read(document, typeId, RoutingPreferenceRuleGroupType.Elbows);
        if (!elbows.Known) return string.Empty;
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

    public static ConduitTypeCapabilities? ReadConduitCapabilities(Document document, ElementId typeId)
    {
        try
        {
            if (document.GetElement(typeId) is not ConduitType conduitType) return null;
            var isWithFitting = true;
            try { isWithFitting = conduitType.IsWithFitting; } catch (Exception) { }
            var hasBend = HasFittingParameter(document, conduitType,
                              BuiltInParameter.RBS_CURVETYPE_DEFAULT_BEND_PARAM,
                              BuiltInParameter.RBS_CURVETYPE_DEFAULT_ELBOW_PARAM) ||
                          FittingContentReader.Read(document, typeId, RoutingPreferenceRuleGroupType.Elbows).HasRules;
            var hasUnion = isWithFitting && (
                          HasFittingParameter(document, conduitType, BuiltInParameter.RBS_CURVETYPE_DEFAULT_UNION_PARAM) ||
                          FittingContentReader.Read(document, typeId, RoutingPreferenceRuleGroupType.Unions).HasRules);
            var hasTee = isWithFitting && (
                          HasFittingParameter(document, conduitType, BuiltInParameter.RBS_CURVETYPE_DEFAULT_TEE_PARAM) ||
                          FittingContentReader.Read(document, typeId, RoutingPreferenceRuleGroupType.Junctions).HasRules);
            return new ConduitTypeCapabilities(IsConduit: true, IsWithFitting: isWithFitting, HasBend: hasBend, HasUnion: hasUnion, HasTee: hasTee);
        }
        catch (Exception)
        {
            return new ConduitTypeCapabilities(IsConduit: true, IsWithFitting: true, HasBend: true, HasUnion: true, HasTee: true);
        }
    }

    public static string DescribeConduitTeeIssue(ConduitTypeCapabilities cap) =>
        !cap.IsWithFitting
            ? "'Conduit without Fittings' has no Tee fitting; switch the conduit type to 'Conduit with Fittings' (with a Tee family assigned) or connect at an open end."
            : "This 'Conduit with Fittings' type has no Tee family assigned in Type Properties; assign a Tee family or connect at an open end.";

    private static bool HasFittingParameter(Document document, ElementType type, params BuiltInParameter[] parameters)
    {
        foreach (var bip in parameters)
        {
            try
            {
                var param = type.get_Parameter(bip);
                if (param is null || param.StorageType != StorageType.ElementId) continue;
                var id = param.AsElementId();
                if (id is not null && id != ElementId.InvalidElementId && document.GetElement(id) is FamilySymbol)
                    return true;
            }
            catch (Exception) { }
        }
        return false;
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
