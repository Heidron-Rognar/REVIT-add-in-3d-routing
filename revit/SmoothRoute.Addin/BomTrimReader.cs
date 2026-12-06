using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal static class BomTrimReader
{
    private const int MaximumElements = 100000;
    public static BomTrimSnapshot Read(Document document, BomGapCut cut)
    {
        cut.Validate();
        var items = new List<BomTrimItem>(); var kept = 0; var protectedCount = 0; var visited = 0;
        var categories = Enum.GetValues<BuiltInCategory>().Where(c => BomTrimScope.Includes(c.ToString())).Distinct().ToList();
        if (categories.Count == 0) throw new InvalidOperationException("No supported straight-run categories could be resolved; nothing was applied.");
        using var categoryFilter = new ElementMulticategoryFilter(categories);
        using var collector = new FilteredElementCollector(document);
        foreach (var element in collector.WhereElementIsNotElementType().WherePasses(categoryFilter))
        {
            if (++visited > MaximumElements) throw new InvalidOperationException("Straight-run scan exceeds 100,000 instances. Nothing was applied; a partial plan is not allowed.");
            if (Protected(element)) { protectedCount++; continue; }
            var line = (Line)((LocationCurve)element.Location).Curve;
            var decision = BomGapGeometry.Plan(cut, line.GetEndPoint(0).Z, line.GetEndPoint(1).Z, line.Length, document.Application.ShortCurveTolerance * 1.01);
            // No outside deletion or keep-side classification: both sides remain.
            if (decision.Decision == BomGapDecision.Unchanged) { kept++; continue; }
            var blocked = EditBlock(element);
            var action = blocked is null && decision.Decision == BomGapDecision.Split ? BomTrimAction.SplitWithGap : BomTrimAction.Review;
            items.Add(new(element.Id.Value, element.Category!.Name, element.Name, action, blocked ?? decision.Reason,
                Math.Min(line.GetEndPoint(0).Z, line.GetEndPoint(1).Z), Math.Max(line.GetEndPoint(0).Z, line.GetEndPoint(1).Z)));
        }
        return new(items.OrderBy(i => i.Id).ToArray(), kept, protectedCount);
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
