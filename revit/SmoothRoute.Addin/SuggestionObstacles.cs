using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Reads the existing pipe/duct/conduit runs around the two picks into the Revit-free clearance
// field. Only centre-lines and sizes are read; SuggestionRouting rejects any candidate whose
// centre-line comes closer than (new radius + their radius + clearance) to one of these.
//
// Not covered yet, and deliberately said so in the docs: fittings, equipment bodies, cable
// trays, structural members and insulation. This is not a Revit solid-clash calculation.
internal static class SuggestionObstacles
{
    private const double PadMm = 5000;

    public static RouteClearanceField Collect(Document document, IEnumerable<ElementId> skip,
        IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends, double routeRadiusMm)
    {
        var skipIds = new HashSet<ElementId>(skip);
        var points = starts.Concat(ends).Select(terminal => terminal.Point).ToList();
        if (points.Count == 0) return new RouteClearanceField(routeRadiusMm, Array.Empty<RouteObstacle>());
        var low = new RoutePoint(points.Min(p => p.X) - PadMm, points.Min(p => p.Y) - PadMm, points.Min(p => p.Z) - PadMm);
        var high = new RoutePoint(points.Max(p => p.X) + PadMm, points.Max(p => p.Y) + PadMm, points.Max(p => p.Z) + PadMm);
        var outline = new Outline(Feet(low), Feet(high));

        // Only the three native run classes: a Line location is what the clearance test needs,
        // and flex/fabrication parts are refused elsewhere anyway.
        var collector = new FilteredElementCollector(document)
            .WherePasses(new BoundingBoxIntersectsFilter(outline))
            .WherePasses(new ElementMulticlassFilter(new[] { typeof(Pipe), typeof(Duct), typeof(Conduit) }));

        var obstacles = new List<RouteObstacle>();
        foreach (var element in collector)
        {
            if (element is not MEPCurve run || skipIds.Contains(run.Id)) continue;
            if (run.Location is not LocationCurve { Curve: Line line }) continue;
            var radius = Radius(run);
            if (!(radius > 0)) continue;
            obstacles.Add(new RouteObstacle(SuggestionPicks.Mm(line.GetEndPoint(0)), SuggestionPicks.Mm(line.GetEndPoint(1)), radius));
        }
        return new RouteClearanceField(routeRadiusMm, obstacles);
    }

    // Half the space the run occupies: the true radius for round pipe/conduit, and half the
    // diagonal for rectangular duct (conservative, so a near miss is still a miss).
    internal static double Radius(MEPCurve run)
    {
        var connectors = run.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).ToList();
        var round = connectors.Where(c => c.Shape == ConnectorProfileType.Round).Select(c => c.Radius * 304.8).DefaultIfEmpty(0).Max();
        if (round > 0) return round;
        var width = connectors.Select(c => c.Width * 304.8).DefaultIfEmpty(0).Max();
        var height = connectors.Select(c => c.Height * 304.8).DefaultIfEmpty(0).Max();
        return Math.Sqrt(width * width + height * height) / 2;
    }

    private static XYZ Feet(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
}
