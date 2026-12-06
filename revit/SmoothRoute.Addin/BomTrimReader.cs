using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

internal static class BomTrimReader
{
    internal const double Tolerance = 1.0 / 304.8; // 1 mm conservative boundary band
    private const int MaximumElements = 100000;

    public static BomTrimSnapshot Read(Document document, BomTrimCut cut)
    {
        cut.Validate();
        var items = new List<BomTrimItem>(); var kept = 0; var protectedCount = 0; var visited = 0;
        var categories = Enum.GetValues<BuiltInCategory>().Where(c => BomTrimScope.Includes(c.ToString())).Distinct().ToList();
        if (categories.Count == 0) throw new InvalidOperationException("No supported straight-run categories could be resolved; nothing was applied.");
        using var categoryFilter = new ElementMulticategoryFilter(categories);
        using var collector = new FilteredElementCollector(document);
        foreach (var element in collector.WhereElementIsNotElementType().WherePasses(categoryFilter))
        {
            if (++visited > MaximumElements) throw new InvalidOperationException("Straight-run scan exceeds 100,000 instances. Nothing was applied; a partial BOM cut is not allowed.");
            // Temporary input graphics/work planes must not change scan identity.
            if (element.ViewSpecific || element is SketchPlane) continue;
            // Not a view collector: hidden/cropped/non-active-view geometry is included.
            // Only native Line-based pipes, ducts and conduits are targets.
            // Fittings/accessories/other objects are not edited or colored.
            if (Protected(element)) { protectedCount++; continue; }
            var box = element.get_BoundingBox(null);
            if (box is null)
            {
                items.Add(Item(element, BomTrimAction.Review, "No model bounding box; cannot classify safely.", 0, 0)); continue;
            }
            var corners = (from x in new[] { box.Min.X, box.Max.X }
                           from y in new[] { box.Min.Y, box.Max.Y }
                           from z in new[] { box.Min.Z, box.Max.Z }
                           select box.Transform.OfPoint(new XYZ(x, y, z))).ToArray();
            if (corners.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z)))
                throw new InvalidOperationException($"Invalid bounding box on element {element.Id}; scan aborted.");
            var minimum = corners.Min(p => p.Z); var maximum = corners.Max(p => p.Z);
            var region = cut.Classify(minimum, maximum, Tolerance);
            if (region == BomTrimRegion.Keep) { kept++; continue; }
            var reason = EditBlock(element);
            if (reason is not null) { items.Add(Item(element, BomTrimAction.Review, reason, minimum, maximum)); continue; }
            if (region == BomTrimRegion.Outside)
            {
                items.Add(Item(element, BomTrimAction.DeleteOutside, "Entire model bounding box is outside. Deletion dependencies are checked again at Apply.", minimum, maximum)); continue;
            }
            if (CanTrim(element, cut, document.Application.ShortCurveTolerance * 1.01, out reason))
                items.Add(Item(element, BomTrimAction.TrimRun, "Shorten this native straight pipe/duct/conduit to the cut; disconnect the discarded end without moving its fitting. No cap or replacement run.", minimum, maximum));
            else items.Add(Item(element, BomTrimAction.Review, reason!, minimum, maximum));
        }
        return new(items.OrderBy(i => i.Id).ToArray(), kept, protectedCount);
    }

    public static bool Protected(Element element) => !IsStraightRun(element);

    public static bool IsStraightRun(Element element) => !element.ViewSpecific && element.Category is { CategoryType: CategoryType.Model } category &&
        BomTrimScope.IncludesNativeStraight(((BuiltInCategory)category.Id.Value).ToString(),
            element is (Pipe or Duct or Conduit), element.Location is LocationCurve { Curve: Line });

    private static BomTrimItem Item(Element element, BomTrimAction action, string reason, double min, double max) =>
        new(element.Id.Value, element.Category?.Name ?? "", element.Name, action, reason, min, max);

    public static string? EditBlock(Element element)
    {
        if (element is RevitLinkInstance or ImportInstance) return "Link/import: contents are not edited or deleted. Review the source model.";
        if (element is Group or AssemblyInstance || element.GroupId != ElementId.InvalidElementId || element.AssemblyInstanceId != ElementId.InvalidElementId)
            return "Group/assembly or member: not edited or ungrouped automatically.";
        if (element.Pinned) return "Pinned element: never unpinned automatically.";
        if (element.DesignOption is not null) return "Design-option element: review manually; no option is edited automatically.";
        if (element is MEPCurve curve)
        {
            var ports = curve.ConnectorManager.Connectors.Cast<Connector>().Take(3).ToArray();
            if (ports.Length != 2 || ports.Any(c => c.ConnectorType != ConnectorType.End))
                return "Straight has taps/interior or non-end connectors; left unchanged.";
        }
        return null;
    }

    public static bool CanTrim(Element element, BomTrimCut cut, double minimum, out string? reason)
    {
        reason = "Not a supported straight native run. Left unchanged.";
        // No generic DirectShape replacement: preserve scheduling and native identity.
        if (!IsStraightRun(element) || element.Location is not LocationCurve { Curve: Line line }) return false;
        if (!cut.TrySplit(line.GetEndPoint(0).Z, line.GetEndPoint(1).Z, line.Length, minimum, out _, out _))
        { reason = "No safe centerline crossing, or cut would leave a too-short portion (including near-boundary thickness)."; return false; }
        var connectors = ((MEPCurve)element).ConnectorManager.Connectors.Cast<Connector>().ToArray();
        if (connectors.Length != 2 || connectors.Any(c => c.ConnectorType != ConnectorType.End))
        { reason = "Run has taps/interior or non-end connectors; cannot safely trim this run."; return false; }
        reason = null; return true;
    }
}
