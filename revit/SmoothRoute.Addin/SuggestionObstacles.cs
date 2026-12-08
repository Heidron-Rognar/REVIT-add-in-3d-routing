using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace SmoothRoute;

// Reads what a proposal must get past into the Revit-free clearance field:
//
//   runs        pipe / duct / conduit centrelines, radius + insulation thickness
//   bodies      fittings and mechanical equipment, as bounding boxes
//
// Still not covered, and said so in the docs: cable tray, structural members, walls, generic
// model families and any insulation on the new run. The box test inflates by the route radius +
// clearance, so it is slightly conservative at a box corner but never optimistic.
internal static class SuggestionObstacles
{
    private const double PadMm = 5000;

    private static readonly BuiltInCategory[] BodyCategories =
    {
        BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_DuctFitting,
        BuiltInCategory.OST_ConduitFitting, BuiltInCategory.OST_CableTrayFitting,
        BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_ElectricalEquipment
    };

    public static RouteClearanceField Collect(Document document, IEnumerable<ElementId> skip,
        IReadOnlyList<RouteTerminal> starts, IReadOnlyList<RouteTerminal> ends, double routeRadiusMm)
    {
        var points = starts.Concat(ends).Select(terminal => terminal.Point).ToList();
        var skipIds = new HashSet<ElementId>(skip);
        if (points.Count == 0) return new RouteClearanceField(routeRadiusMm, Array.Empty<RouteObstacle>());
        var low = new RoutePoint(points.Min(p => p.X) - PadMm, points.Min(p => p.Y) - PadMm, points.Min(p => p.Z) - PadMm);
        var high = new RoutePoint(points.Max(p => p.X) + PadMm, points.Max(p => p.Y) + PadMm, points.Max(p => p.Z) + PadMm);
        var outline = new Outline(Feet(low), Feet(high));

        // Runs: straight native pipe, duct, conduit and cable tray centrelines, plus insulation.
        var runs = new FilteredElementCollector(document)
            .WherePasses(new BoundingBoxIntersectsFilter(outline))
            .WherePasses(new ElementMulticlassFilter(new[] { typeof(Pipe), typeof(Duct), typeof(Conduit), typeof(CableTray) }));
        var obstacles = new List<RouteObstacle>();
        foreach (var element in runs)
        {
            if (element is not MEPCurve run || skipIds.Contains(run.Id)) continue;
            if (run.Location is not LocationCurve { Curve: Line line }) continue;
            var radius = Radius(run);
            if (!(radius > 0)) continue;
            var insulated = radius + InsulationMm(document, run);
            obstacles.Add(new RouteObstacle(SuggestionPicks.Mm(line.GetEndPoint(0)), SuggestionPicks.Mm(line.GetEndPoint(1)), insulated));
        }

        // Bodies: fittings and mechanical equipment, as bounding boxes.
        var bodies = new FilteredElementCollector(document)
            .WherePasses(new BoundingBoxIntersectsFilter(outline))
            .WherePasses(new ElementMulticategoryFilter(BodyCategories));
        var boxes = new List<RouteObstacleBox>();
        foreach (var element in bodies)
        {
            if (element is not FamilyInstance || skipIds.Contains(element.Id)) continue;
            var box = element.get_BoundingBox(null);
            if (box is null) continue;
            var min = SuggestionPicks.Mm(box.Min);
            var max = SuggestionPicks.Mm(box.Max);
            var size = new RoutePoint(Math.Abs(max.X - min.X), Math.Abs(max.Y - min.Y), Math.Abs(max.Z - min.Z));
            if (size.X < 1 && size.Y < 1 && size.Z < 1) continue;   // no usable body geometry
            boxes.Add(new RouteObstacleBox(
                new RoutePoint(Math.Min(min.X, max.X), Math.Min(min.Y, max.Y), Math.Min(min.Z, max.Z)),
                new RoutePoint(Math.Max(min.X, max.X), Math.Max(min.Y, max.Y), Math.Max(min.Z, max.Z))));
        }

        // The fitting (or equipment body) the route is joining is not an obstacle to itself.
        var filtered = RouteClearanceField.ExcludingBoxesAt(boxes, points);
        return new RouteClearanceField(routeRadiusMm, obstacles, RouteClearanceField.DefaultClearanceMm, filtered);
    }

    // Half the space the run occupies, before insulation: the true radius for round
    // pipe/conduit, half the diagonal for rectangular duct (conservative).
    internal static double Radius(MEPCurve run)
    {
        var connectors = EndConnectors(run);
        var round = connectors.Where(c => c.Shape == ConnectorProfileType.Round).Select(c => c.Radius * 304.8).DefaultIfEmpty(0).Max();
        if (round > 0) return round;
        var width = connectors.Select(c => c.Width * 304.8).DefaultIfEmpty(0).Max();
        var height = connectors.Select(c => c.Height * 304.8).DefaultIfEmpty(0).Max();
        return Math.Sqrt(width * width + height * height) / 2;
    }

    // Insulation and lining wrapped around a run, in mm. Revit keeps these as separate hosted
    // elements, so a bare pipe reads 0. A failure to read them only loses clearance, so it is
    // swallowed rather than stopping Suggest route.
    private static double InsulationMm(Document document, MEPCurve run)
    {
        try
        {
            var ids = InsulationLiningBase.GetInsulationIds(document, run.Id);
            if (ids is null) return 0;
            var thickness = 0d;
            foreach (var id in ids)
            {
                thickness = Math.Max(thickness, document.GetElement(id) switch
                {
                    PipeInsulation pipe => pipe.Thickness * 304.8,
                    DuctInsulation duct => duct.Thickness * 304.8,
                    _ => 0
                });
            }
            return thickness;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static List<Connector> EndConnectors(MEPCurve run) =>
        run.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();

    private static XYZ Feet(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
}
