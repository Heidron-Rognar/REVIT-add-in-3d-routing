using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// Turns one pick into the connection terminals that pick offers. The proposal maths is
// Revit-free (SuggestionRouting/SuggestionSet); this file only reads the model.
//
//   near a free end -> one terminal at the connector, outward along the run
//   inside the run  -> four terminals on the centreline foot, one per perpendicular
//                      direction (both sides, up, down) so the engine can try each
internal sealed record SuggestedRun(ElementId RunId, bool IsEnd, RoutePoint Point, bool Takeoff,
    IReadOnlyList<RouteTerminal> Terminals, string Label);

internal static class SuggestionPicks
{
    // A pick this close to a free end is read as "connect to the end", matching the
    // finish/start pickers. Interior picks still need the real branch clearance guard.
    private const double EndPickMm = 300;

    public static SuggestedRun Read(UIDocument uiDocument, Reference reference, bool takeoff)
    {
        var document = uiDocument.Document;
        var run = document.GetElement(reference.ElementId) as MEPCurve
            ?? throw new ArgumentException("Pick a straight pipe, duct or conduit. Suggestion routing does not connect equipment yet; use Snap finish · FAMILY CONNECTOR for that.");
        if (run.Pinned || run.GroupId != ElementId.InvalidElementId)
            throw new ArgumentException("Choose an editable, unpinned, ungrouped run.");
        if (run.Location is not LocationCurve { Curve: Line line })
            throw new ArgumentException("Choose a straight native run, not a flex, curved or fabrication element.");
        var ends = run.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2) throw new ArgumentException("Use a straight run with exactly two end connectors and no existing taps.");
        var category = run is Pipe ? "PIPE" : run is Conduit ? "CONDUIT" : "DUCT";
        var view = uiDocument.ActiveView;
        var pick = reference.GlobalPoint;

        // Same view-plane projection and clearance the branch pickers use, so a suggestion
        // never starts where the real tee/tap would be refused.
        RoutePoint interior;
        try
        {
            interior = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(pick),
                Direction(view.RightDirection), Direction(view.UpDirection), Clearance(document, run));
        }
        catch (ArgumentException interiorRefusal)
        {
            var nearest = ends.OrderBy(end => RouteGeometry.Distance(Mm(end.Origin), Mm(pick))).First();
            if (nearest.IsConnected)
                throw new ArgumentException($"That end of {category} {run.Id} is already connected, so it cannot be a suggestion end. Pick inside the run for a branch with the side/up/down choice. ({interiorRefusal.Message})");
            if (RouteGeometry.Distance(Mm(nearest.Origin), Mm(pick)) > EndPickMm)
                throw new ArgumentException(interiorRefusal.Message);
            var point = Mm(nearest.Origin);
            return new SuggestedRun(run.Id, IsEnd: true, point, takeoff,
                new[] { new RouteTerminal(point, Direction(nearest.CoordinateSystem.BasisZ)) },
                $"{category} {run.Id} · OPEN END");
        }

        var perpendiculars = Perpendiculars(line.Direction);
        return new SuggestedRun(run.Id, IsEnd: false, interior, takeoff,
            perpendiculars.Select(direction => new RouteTerminal(interior, direction)).ToArray(),
            $"{category} {run.Id} · BRANCH ({perpendiculars.Count} side/up/down options)");
    }

    // Both sides plus up/down for a horizontal main; four world directions for a vertical
    // one, where "up" is along the run and therefore not a valid branch direction.
    private static List<RoutePoint> Perpendiculars(XYZ axis)
    {
        var z = XYZ.BasisZ;
        var perpendiculars = new List<RoutePoint>(4);
        if (Math.Abs(axis.DotProduct(z)) > 0.99)
        {
            perpendiculars.Add(new RoutePoint(1, 0, 0)); perpendiculars.Add(new RoutePoint(-1, 0, 0));
            perpendiculars.Add(new RoutePoint(0, 1, 0)); perpendiculars.Add(new RoutePoint(0, -1, 0));
            return perpendiculars;
        }
        var side = axis.CrossProduct(z).Normalize();
        var sidePoint = Direction(side);
        perpendiculars.Add(sidePoint);
        perpendiculars.Add(new RoutePoint(-sidePoint.X, -sidePoint.Y, -sidePoint.Z));
        perpendiculars.Add(new RoutePoint(0, 0, 1));
        perpendiculars.Add(new RoutePoint(0, 0, -1));
        return perpendiculars;
    }

    private static double Clearance(Document document, MEPCurve run)
    {
        var size = run.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End)
            .Select(c => c.Shape == ConnectorProfileType.Round ? c.Radius * 2 * 304.8 : Math.Max(c.Width, c.Height) * 304.8)
            .DefaultIfEmpty(0).Max();
        return Math.Max(100, Math.Max(2 * size, document.Application.ShortCurveTolerance * 304.8 * 1.01));
    }

    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint Direction(XYZ p) => new(p.X, p.Y, p.Z);
}
