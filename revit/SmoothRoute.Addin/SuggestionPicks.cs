using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// Turns one pick into every connection terminal that pick could offer, so the user can choose
// "end → end", "end → middle", "middle → end" or "middle → middle" instead of letting the click
// position decide. The proposal maths is Revit-free (SuggestionRouting/SuggestionSet); this file
// only reads the model.
//
//   end terminals   -> one per free connector, outward along that connector
//   middle terminals-> four on the centreline foot, one per perpendicular direction
//                      (both sides, up, down) so the engine can try each
// EndSizes runs parallel to EndTerminals (each free opening's size). Interior and RunAxis are the
// branch foot and the run direction; they are null/zero when the middle cannot be branched here.
internal sealed record SuggestedRun(ElementId RunId, IReadOnlyList<RouteTerminal> EndTerminals,
    IReadOnlyList<RouteTerminal> MiddleTerminals, bool PreferEnd, bool Takeoff, string Label,
    IReadOnlyList<PortSize> EndSizes, RoutePoint? Interior, RoutePoint RunAxis)
{
    public bool CanEnd => EndTerminals.Count > 0;
    public bool CanMiddle => MiddleTerminals.Count > 0;
}

internal static class SuggestionPicks
{
    // A pick this close to a free end is taken as "you meant the end" when the dialog needs a
    // default. The user can still choose the middle afterwards.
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

        // Every free connector is a candidate end. A connected connector cannot be one.
        var endTerminals = new List<RouteTerminal>(2);
        var endSizes = new List<PortSize>(2);
        var nearestFreeEndMm = double.MaxValue;
        foreach (var end in ends.Where(c => !c.IsConnected))
        {
            var origin = Mm(end.Origin);
            endTerminals.Add(new RouteTerminal(origin, Direction(end.CoordinateSystem.BasisZ)));
            endSizes.Add(SizeOf(end));
            nearestFreeEndMm = Math.Min(nearestFreeEndMm, RouteGeometry.Distance(origin, Mm(pick)));
        }

        // The middle needs the same view-plane projection and clearance the branch pickers use,
        // so a suggestion never starts where the real tee/tap would be refused.
        var middleTerminals = new List<RouteTerminal>(4);
        var middleIssue = "";
        RoutePoint? interiorPoint = null;
        try
        {
            var interior = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(pick),
                Direction(view.RightDirection), Direction(view.UpDirection), Clearance(document, run));
            interiorPoint = interior;
            middleTerminals.AddRange(Perpendiculars(line.Direction).Select(direction => new RouteTerminal(interior, direction)));
        }
        catch (ArgumentException ex) { middleIssue = ex.Message; }

        if (endTerminals.Count == 0 && middleTerminals.Count == 0)
            throw new ArgumentException($"Neither end of {category} {run.Id} is free and its middle cannot be branched here. {middleIssue}");
        var modes = endTerminals.Count == 0 ? "BRANCH ONLY"
            : middleTerminals.Count == 0 ? "FREE END ONLY"
            : $"END or BRANCH ({middleTerminals.Count} sides)";
        var label = $"{category} {run.Id} · {modes}";
        return new SuggestedRun(run.Id, endTerminals, middleTerminals,
            PreferEnd: endTerminals.Count > 0 && nearestFreeEndMm <= EndPickMm, takeoff, label,
            endSizes, interiorPoint, Direction(line.Direction));
    }

    // Round openings carry a diameter; rectangular ones a width and height (both in mm).
    private static PortSize SizeOf(Connector end) => end.Shape == ConnectorProfileType.Round
        ? new PortSize(true, end.Radius * 2 * 304.8, 0, 0)
        : new PortSize(false, 0, end.Width * 304.8, end.Height * 304.8);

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

    internal static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    internal static RoutePoint Direction(XYZ p) => new(p.X, p.Y, p.Z);
}
