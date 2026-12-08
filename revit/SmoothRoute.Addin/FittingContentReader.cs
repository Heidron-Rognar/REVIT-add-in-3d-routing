using Autodesk.Revit.DB;

namespace SmoothRoute;

// Read-only: reports how a MEP curve type is configured for one routing-preference
// group. Never rewrites the user's type preferences and never blocks a finish on its
// own; it only feeds the advisory line shown while hovering. Any API/permission
// problem degrades to "no rules", which the advisor treats as "unknown" for ducts and
// conduits and as a warning only where the rule group is certain (native pipes).
internal static class FittingContentReader
{
    public static FittingGroupContent Read(Document document, ElementId typeId, RoutingPreferenceRuleGroupType group)
    {
        try
        {
            if (document.GetElement(typeId) is not MEPCurveType type) return new FittingGroupContent(0, Array.Empty<string>(), Known: false);
            var rules = type.RoutingPreferenceManager;
            var count = rules.GetNumberOfRules(group);
            var names = new List<string>(count * 2);
            for (var i = 0; i < count; i++)
            {
                if (document.GetElement(rules.GetRule(group, i).MEPPartId) is not FamilySymbol symbol) continue;
                names.Add(symbol.Name ?? string.Empty);
                if (symbol.Family?.Name is { } family) names.Add(family);
            }
            return new FittingGroupContent(count, names);
        }
        catch (Exception)
        {
            // A failed read is not an empty type: callers must not block a connection on it.
            return new FittingGroupContent(0, Array.Empty<string>(), Known: false);
        }
    }
}
