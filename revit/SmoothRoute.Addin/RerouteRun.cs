using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Captures a single straight run for reroute/replace. The old run is deleted inside the
// same transaction that creates the replacement route, so Undo removes the replacement and
// restores the original.
internal sealed class RerouteRun
{
    private sealed record Peer(ElementId OwnerId, int ConnectorId);
    private sealed record EndSnapshot(XYZ Point, XYZ TangentOutward, IReadOnlyList<Peer> Peers);

    private readonly EndSnapshot _start;
    private readonly EndSnapshot _end;
    public ElementId ElementId { get; }
    public ElementId TypeId { get; }
    public ElementId LevelId { get; }
    public ElementId SystemTypeId { get; }
    public bool IsPipe { get; }
    public bool IsConduit { get; }
    public string CategoryName => IsConduit ? "conduit" : IsPipe ? "pipe" : "duct";
    public double DiameterMm { get; }
    public double WidthMm { get; }
    public double HeightMm { get; }
    public XYZ StartPoint { get; }
    public XYZ EndPoint { get; }

    private RerouteRun(MEPCurve curve)
    {
        ElementId = curve.Id;
        TypeId = curve.GetTypeId();
        LevelId = curve.ReferenceLevel?.Id ?? ElementId.InvalidElementId;
        IsPipe = curve is Pipe;
        IsConduit = curve is Conduit;
        SystemTypeId = curve is Conduit ? ElementId.InvalidElementId
            : curve.get_Parameter(curve is Pipe ? BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
        var ends = Ends(curve);
        var line = (Line)((LocationCurve)curve.Location).Curve;
        StartPoint = line.GetEndPoint(0);
        EndPoint = line.GetEndPoint(1);
        var startConn = ends.Single(c => Near(c.Origin, StartPoint));
        var endConn = ends.Single(c => Near(c.Origin, EndPoint));
        _start = Snapshot(startConn, StartPoint - EndPoint);
        _end = Snapshot(endConn, EndPoint - StartPoint);
        var shape = startConn.Shape;
        if (shape is not (ConnectorProfileType.Round or ConnectorProfileType.Rectangular))
            throw new ArgumentException("Reroute currently supports round or rectangular runs only.");
        DiameterMm = shape == ConnectorProfileType.Round ? startConn.Radius * 2 * 304.8 : 0;
        WidthMm = shape == ConnectorProfileType.Rectangular ? startConn.Width * 304.8 : 0;
        HeightMm = shape == ConnectorProfileType.Rectangular ? startConn.Height * 304.8 : 0;
    }

    public static RerouteRun Pick(UIDocument ui)
    {
        var reference = ui.Selection.PickObject(ObjectType.Element, new Filter(),
            "Pick one straight pipe, duct, or conduit run to reroute. Its endpoints stay fixed; you will redraw the middle path.");
        var curve = Resolve(ui.Document, reference.ElementId);
        return new RerouteRun(curve);
    }

    public RouteOptions ToOptions()
    {
        return new RouteOptions(IsPipe, TypeId, SystemTypeId, LevelId,
            ElevationMm: 0, DiameterMm: DiameterMm, WidthMm: WidthMm, HeightMm: HeightMm,
            Offsets: null, UsePlaneRouting: false, IsConduit: IsConduit);
    }

    public (XYZ start, XYZ end) Endpoints() => (StartPoint, EndPoint);

    public void DeleteOriginal(Document document)
    {
        var curve = Resolve(document, ElementId);
        // Disconnect endpoints so deletion does not take neighbors with it.
        foreach (var end in Ends(curve))
        {
            var peers = end.AllRefs.Cast<Connector>()
                .Where(peer => peer.Owner.Id != curve.Id && peer.ConnectorType != ConnectorType.Logical && end.IsConnectedTo(peer))
                .ToList();
            foreach (var peer in peers)
                end.DisconnectFrom(peer);
        }
        document.Delete(ElementId);
        document.Regenerate();
    }

    public void Reconnect(Document document, IReadOnlyList<MEPCurve> newSegments)
    {
        if (newSegments.Count == 0) throw new InvalidOperationException("No reroute segments were created.");
        var first = newSegments[0];
        var last = newSegments[^1];
        ReconnectEnd(document, _start, first);
        ReconnectEnd(document, _end, last);
    }

    private static void ReconnectEnd(Document document, EndSnapshot snap, MEPCurve segment)
    {
        if (snap.Peers.Count == 0) return;
        var end = Ends(segment).OrderBy(c => c.Origin.DistanceTo(snap.Point)).First();
        if (end.Origin.DistanceTo(snap.Point) > 1e-4)
            throw new InvalidOperationException("The rerouted segment does not land on the original endpoint.");
        foreach (var peerRef in snap.Peers)
        {
            var peer = FindPeer(document, peerRef);
            if (!end.IsConnectedTo(peer))
            {
                end.ConnectTo(peer);
                document.Regenerate();
            }
        }
    }

    private static EndSnapshot Snapshot(Connector end, XYZ tangentOutward)
    {
        var peers = end.AllRefs.Cast<Connector>()
            .Where(p => p.Owner.Id != end.Owner.Id && p.ConnectorType != ConnectorType.Logical && end.IsConnectedTo(p))
            .Select(p => new Peer(p.Owner.Id, p.Id)).Distinct().ToList();
        return new EndSnapshot(end.Origin, tangentOutward, peers);
    }

    private static Connector FindPeer(Document document, Peer peer)
    {
        var owner = document.GetElement(peer.OwnerId);
        var manager = owner is MEPCurve curve ? curve.ConnectorManager : (owner as FamilyInstance)?.MEPModel?.ConnectorManager;
        return manager?.Lookup(peer.ConnectorId) ?? throw new InvalidOperationException("An original reroute neighbor connector was lost.");
    }

    private static List<Connector> Ends(MEPCurve curve)
    {
        var ends = curve.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2) throw new ArgumentException("Reroute supports straight runs with exactly two end connectors.");
        return ends;
    }

    private static MEPCurve Resolve(Document document, ElementId id) => document.GetElement(id) is MEPCurve curve && curve is Pipe or Duct or Conduit &&
        curve.Location is LocationCurve { Curve: Line } && !curve.Pinned && curve.GroupId == ElementId.InvalidElementId
            ? curve : throw new InvalidOperationException("Choose an editable, unpinned, ungrouped native straight pipe/duct/conduit.");

    private static bool Near(XYZ a, XYZ b) => a.DistanceTo(b) <= 1e-6;

    private sealed class Filter : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is Pipe or Duct or Conduit && e.Location is LocationCurve { Curve: Line };
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
