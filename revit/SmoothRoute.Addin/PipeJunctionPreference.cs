using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal static class PipeJunctionPreference
{
    public static void VerifyTapFamily(Pipe main, FamilyInstance fitting)
    {
        var type = (PipeType)main.Document.GetElement(main.GetTypeId());
        var rules = type.RoutingPreferenceManager;
        var group = RoutingPreferenceRuleGroupType.Junctions;
        var allowed = Enumerable.Range(0, rules.GetNumberOfRules(group))
            .Select(i => rules.GetRule(group, i).MEPPartId).ToHashSet();
        if (!allowed.Contains(fitting.GetTypeId()))
            throw new InvalidOperationException("Revit selected a tap type that is not configured in the main Pipe Type's Junctions routing rules. Configure compatible main/branch tap rules; no unconfigured family or fallback tee is accepted.");
    }

    // Read only: names the junction families configured on the main pipe type so the
    // HUD can warn about a missing 45° wye *before* the main is split. Any API or
    // permission problem is reported as "no rules" (unknown), never as "has wye".
    public static JunctionContent ReadJunctionContent(Pipe pipe)
    {
        try
        {
            if (pipe.Document.GetElement(pipe.GetTypeId()) is not PipeType type)
                return new JunctionContent(false, Array.Empty<string>());
            var rules = type.RoutingPreferenceManager;
            var group = RoutingPreferenceRuleGroupType.Junctions;
            var count = rules.GetNumberOfRules(group);
            var names = new List<string>();
            for (var i = 0; i < count; i++)
            {
                if (pipe.Document.GetElement(rules.GetRule(group, i).MEPPartId) is not FamilySymbol symbol) continue;
                names.Add(symbol.Name ?? string.Empty);
                if (symbol.Family?.Name is { } family) names.Add(family);
            }
            return new JunctionContent(count > 0, names);
        }
        catch (Exception)
        {
            return new JunctionContent(false, Array.Empty<string>());
        }
    }

    // Read only. Never rewrite the user's type preferences or silently fall back from tap to tee.
    public static bool UsesTap(Pipe pipe)
    {
        var type = pipe.Document.GetElement(pipe.GetTypeId()) as PipeType
            ?? throw new ArgumentException("The main pipe type is unavailable.");
        return type.RoutingPreferenceManager.PreferredJunctionType switch
        {
            PreferredJunctionType.Tap => true,
            PreferredJunctionType.Tee => false,
            _ => throw new ArgumentException("Set the main Pipe Type's Preferred Junction Type to Tee or Tap before branching.")
        };
    }
}
