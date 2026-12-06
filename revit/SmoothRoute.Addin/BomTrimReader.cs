using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal static class BomTrimReader
{
    private const int MaximumElements = 100000;
    public static BomTrimSnapshot Read(Document document, BomCutViewScope scope)
    {
        var items = new List<BomTrimItem>(); var visited = 0;
        var categories = Enum.GetValues<BuiltInCategory>().Where(c => BomTrimScope.Includes(c.ToString())).Distinct().ToList();
        using var categoryFilter = new ElementMulticategoryFilter(categories);
        // Never fall back to a whole-document collector: the user's stroke is
        // finite and only candidates from this active elevation/section qualify.
        using var collector = new FilteredElementCollector(document, scope.View.Id);
        foreach (var element in collector.WhereElementIsNotElementType().WherePasses(categoryFilter))
        {
            if (++visited > MaximumElements) throw new InvalidOperationException("Visible straight-run scan exceeds 100,000 instances. No partial cut was applied.");
            if (Protected(element)) continue;
            if (Candidate(document, scope, element) is { } candidate) items.Add(candidate);
        }
        return new(items.OrderBy(i => i.Id).ToArray());
    }
    public static BomTrimItem? Candidate(Document document, BomCutViewScope scope, Element element)
    {
        if (Protected(element)) return null;
        var line = (Line)((LocationCurve)element.Location).Curve;
        if (!scope.Crosses(element, line)) return null;
        var plan = BomGapGeometry.Plan(scope.Stroke.Gap, line.GetEndPoint(0).Z, line.GetEndPoint(1).Z, line.Length, document.Application.ShortCurveTolerance * 1.01);
        if (plan.Decision == BomGapDecision.Unchanged) return null;
        var blocked = EditBlock(element);
        var action = blocked is null && plan.Decision == BomGapDecision.Split ? BomTrimAction.SplitWithGap : BomTrimAction.Skip;
        return new(element.Id.Value, element.Category!.Name, element.Name, action, blocked ?? plan.Reason);
    }
    public static bool Protected(Element element) => !IsStraightRun(element);
    public static bool IsStraightRun(Element element) => !element.ViewSpecific && element.Category is { CategoryType: CategoryType.Model } category &&
        BomTrimScope.IncludesNativeStraight(((BuiltInCategory)category.Id.Value).ToString(),
            element is (Pipe or Duct or Conduit), element.Location is LocationCurve { Curve: Line });
    public static string? EditBlock(Element element)
    {
        if (element.GroupId != ElementId.InvalidElementId || element.AssemblyInstanceId != ElementId.InvalidElementId)
            return "Group/assembly member: not edited or ungrouped automatically.";
        if (element.Pinned) return "Pinned element: never unpinned automatically.";
        if (element.DesignOption is not null) return "Design-option element: review manually.";
        if (element is MEPCurve curve)
        {
            var ports = curve.ConnectorManager.Connectors.Cast<Connector>().Take(3).ToArray();
            if (ports.Length != 2 || ports.Any(c => c.ConnectorType != ConnectorType.End))
                return "Run has taps/interior or non-end connectors; left unchanged.";
        }
        return null;
    }
}
