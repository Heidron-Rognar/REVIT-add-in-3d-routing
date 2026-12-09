using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// Conduit has neither an HVAC/piping system type nor a BreakCurve API. A tee therefore
// clones/trims the main and transfers only the original far-end physical connections,
// exclusively inside RouteBuilder's transaction. Unsupported fitting content rolls back.
internal sealed class ConduitConnection : IRouteSource, IExtendableRun
{
    private sealed record Peer(ElementId Owner, int Port);
    private sealed record EndState(XYZ Point, XYZ Outward, IReadOnlyList<Peer> Peers);
    private readonly EndState[] _ends;
    private readonly XYZ _start, _end, _axis;
    private readonly XYZ? _outward;
    private readonly bool _terminal;
    private readonly double _portDiameterMm;
    private readonly double _routeDiameterMm;
    private ElementId _splitId = ElementId.InvalidElementId;
    private XYZ? _requested;
    public bool IsBranch { get; }
    public ElementId SourceId { get; }
    public bool IsPipe => false;
    public bool IsConduit => true;
    public XYZ Origin { get; }
    public ElementId TypeId { get; }
    public ElementId SystemTypeId => ElementId.InvalidElementId;
    public ElementId LevelId { get; }
    public double DiameterMm { get; }
    public double RouteDiameterMm => _routeDiameterMm;
    public double WidthMm => 0;
    public double HeightMm => 0;
    public double ElevationMm { get; }
    public XYZ? DraftOutward => _outward;
    public XYZ? PerpendicularAxis => IsBranch ? _axis : null;
    public bool Allows45Branch => false;
    public string Label => $"{(IsBranch ? "CONDUIT TEE" : "OPEN CONDUIT END")} · conduit {SourceId} · Ø{DiameterMm:0.##} mm" + (HasSizeTransition ? $" · reducer to Ø{_routeDiameterMm:0.##} mm" : string.Empty);
    public string CommitDescription => IsBranch
        ? "Attempt a same-size 90° conduit tee using loaded conduit fitting content. Split and both outer connections are restored if Revit rejects it. No junction-box substitution."
        : HasSizeTransition
            ? "A straight open-end finish can insert a conduit reducer/transition when sizes differ. Turns with size change are not supported automatically."
            : "A first segment that continues straight on lengthens this conduit itself (no coupling); a turn joins the open end with a matching elbow. Type, level and diameter are inherited; conduits have no system type.";
    private bool HasSizeTransition => Math.Abs(_routeDiameterMm - DiameterMm) > 0.001;

    private ConduitConnection(Conduit conduit, XYZ origin, bool branch, bool terminal, double? routeDiameterMm = null)
    {
        SourceId = conduit.Id; Origin = origin; IsBranch = branch; _terminal = terminal; TypeId = conduit.GetTypeId();
        var level = conduit.ReferenceLevel ?? throw new ArgumentException("The conduit needs a reference level.");
        LevelId = level.Id; DiameterMm = Diameter(conduit) * 304.8; ElevationMm = (origin.Z - level.ProjectElevation) * 304.8;
        _routeDiameterMm = routeDiameterMm ?? DiameterMm;
        var line = (Line)((LocationCurve)conduit.Location).Curve;
        _start = line.GetEndPoint(0); _end = line.GetEndPoint(1); _axis = line.Direction;
        var ends = Ends(conduit);
        _portDiameterMm = ends[0].Radius * 2 * 304.8;
        if (ends.Any(c => Math.Abs(c.Radius * 2 * 304.8 - _portDiameterMm) > 0.001))
            throw new ArgumentException("The source conduit has inconsistent physical connector sizes.");
        _ends = ends.Select(c => new EndState(c.Origin, c.CoordinateSystem.BasisZ, Peers(c))).ToArray();
        if (!branch)
        {
            var selected = ends.SingleOrDefault(c => Near(c.Origin, origin)) ?? throw new ArgumentException("Choose an actual conduit endpoint.");
            if (selected.IsConnected) throw new ArgumentException("This conduit end is occupied. No fitting replacement is supported.");
            _outward = selected.CoordinateSystem.BasisZ;
        }
        if (HasSizeTransition && (IsBranch || !double.IsFinite(_routeDiameterMm) || _routeDiameterMm <= 0))
            throw new ArgumentException("Conduit size transitions are supported only for straight open-end connections.");
    }

    public static ConduitConnection Capture(Document document, ElementId id, XYZ origin, bool branch, bool terminal = false, double? routeDiameterMm = null)
    {
        var result = new ConduitConnection(Resolve(document, id), origin, branch, terminal, routeDiameterMm);
        if (!XYZ.IsWithinLengthLimits(origin)) throw new ArgumentException("The conduit connection exceeds Revit's coordinate limits.");
        if (branch)
        {
            var clearance = Math.Max(100, Math.Max(2 * result.DiameterMm, document.Application.ShortCurveTolerance * 304.8 * 1.01));
            _ = ConduitGeometry.PlanSplit(Mm(result._start), Mm(result._end), Mm(origin), clearance);
        }
        return result;
    }

    public static ConduitConnection Pick(UIDocument uiDocument, Reference reference, bool branch)
    {
        var conduit = Resolve(uiDocument.Document, reference.ElementId); var view = uiDocument.ActiveView;
        XYZ point;
        if (branch)
        {
            var line = (Line)((LocationCurve)conduit.Location).Curve;
            var clearance = Math.Max(100, Math.Max(Diameter(conduit) * 304.8 * 2, uiDocument.Document.Application.ShortCurveTolerance * 304.8 * 1.01));
            var p = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(reference.GlobalPoint), V(view.RightDirection), V(view.UpDirection), clearance);
            point = new XYZ(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
        }
        else
        {
            double Distance(Connector c)
            {
                var d = c.Origin - reference.GlobalPoint;
                return Math.Sqrt(Math.Pow(d.DotProduct(view.RightDirection), 2) + Math.Pow(d.DotProduct(view.UpDirection), 2));
            }
            var ends = Ends(conduit).OrderBy(Distance).ToList();
            if (Math.Abs(Distance(ends[0]) - Distance(ends[1])) < 1 / 304.8)
                throw new ArgumentException("The conduit-end pick is ambiguous. Orbit and click closer to the desired free end.");
            point = ends[0].Origin;
        }
        return Capture(uiDocument.Document, conduit.Id, point, branch);
    }

    public void Validate(Document document)
    {
        var conduit = Resolve(document, SourceId); CheckProperties(conduit, true);
        var line = (Line)((LocationCurve)conduit.Location).Curve;
        if (!Near(line.GetEndPoint(0), _start) || !Near(line.GetEndPoint(1), _end))
            throw new InvalidOperationException("The conduit geometry changed. Select the connection again.");
        CheckOuter(Ends(conduit), false);
        if (!IsBranch && Ends(conduit).Single(c => Near(c.Origin, Origin)).IsConnected)
            throw new InvalidOperationException("The selected conduit endpoint is no longer open.");
    }
    public void ValidateDirection(XYZ nextPoint)
    {
        if (IsBranch) BranchGeometry.ValidatePerpendicular(V(_axis), V(nextPoint - Origin));
        else
        {
            var kind = RouteGeometry.ClassifyStartConnection(V(_outward!), V(nextPoint - Origin));
            if (HasSizeTransition && kind != StartFittingKind.Union)
                throw new ArgumentException("A conduit size reducer/transition requires a straight approach. Align the last segment with the conduit end, or match sizes.");
        }
    }
    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment)
    {
        document.Regenerate(); VerifySegment(segment);
    }
    public void VerifySegment(MEPCurve segment)
    {
        if (segment is not Conduit conduit) throw new InvalidOperationException("A conduit route cannot contain pipe or duct segments.");
        if (conduit.GetTypeId() != TypeId || conduit.ReferenceLevel?.Id != LevelId)
            throw new InvalidOperationException("The conduit segment type or level changed.");
        var expectedMm = _routeDiameterMm;
        if (Math.Abs(Diameter(conduit) * 304.8 - expectedMm) > 0.001)
            throw new InvalidOperationException("The conduit segment diameter does not match the requested route size.");
        foreach (var end in Ends(conduit))
        {
            if (Math.Abs(end.Radius * 2 * 304.8 - expectedMm) > 0.001)
                throw new InvalidOperationException("The conduit connector diameter does not match the requested route size.");
            foreach (var peer in end.AllRefs.Cast<Connector>().Where(c => c.Owner.Id != conduit.Id && c.ConnectorType == ConnectorType.End && end.IsConnectedTo(c)))
                if (peer.Domain != end.Domain || peer.Shape != ConnectorProfileType.Round || Math.Abs(peer.Radius * 2 * 304.8 - expectedMm) > 0.001)
                    throw new InvalidOperationException("The conduit fitting is not a matching-size physical connection.");
        }
    }

    // A first segment that continues along the conduit is a lengthening, not a connection.
    public bool ContinuesStraight(XYZ nextPoint) =>
        !IsBranch && RouteGeometry.ClassifyStartConnection(V(_outward!), V(nextPoint - Origin)) == StartFittingKind.Union;

    // Lengthen this conduit to `newEnd` along its own axis: no coupling, elbow, extra segment or
    // new connection. The opposite end, its neighbours and the size are verified.
    public void ExtendTo(Document document, XYZ newEnd, double minimumMm)
    {
        if (IsBranch) throw new InvalidOperationException("A mid-run conduit tee is a junction, not a run to lengthen.");
        Validate(document);
        var conduit = Resolve(document, SourceId);
        var line = (Line)((LocationCurve)conduit.Location).Curve;
        var farEnd = Near(line.GetEndPoint(0), Origin) ? line.GetEndPoint(1) : line.GetEndPoint(0);
        RunExtension.Validate(Mm(farEnd), Mm(Origin), Mm(newEnd), minimumMm);
        var p0 = line.GetEndPoint(0);
        var p1 = line.GetEndPoint(1);
        var openIsP0 = Near(p0, Origin);
        if (openIsP0 == Near(p1, Origin))
            throw new InvalidOperationException("The picked conduit end moved. Cancel and select it again.");
        ((LocationCurve)conduit.Location).Curve = Line.CreateBound(openIsP0 ? newEnd : p0, openIsP0 ? p1 : newEnd);
        document.Regenerate();
        VerifyExtended(document, newEnd);
    }

    private void VerifyExtended(Document document, XYZ newEnd)
    {
        var conduit = Resolve(document, SourceId);
        CheckProperties(conduit, true);
        var line = (Line)((LocationCurve)conduit.Location).Curve;
        if (Math.Abs(line.Direction.DotProduct(_axis)) < 1 - 1e-8)
            throw new InvalidOperationException("The conduit axis changed, so this is no longer the same run. The lengthening was rolled back.");
        var ends = Ends(conduit);
        CheckOuter(ends, true);   // the end at Origin is the one that moved; the far end must be untouched
        var moved = ends.SingleOrDefault(c => Near(c.Origin, newEnd))
            ?? throw new InvalidOperationException("The conduit did not end where the route asked. The lengthening was rolled back.");
        if (moved.IsConnected)
            throw new InvalidOperationException("The new conduit end landed on another connector and was joined. The lengthening was rolled back.");
        if (Math.Abs(moved.Radius * 2 * 304.8 - _portDiameterMm) > 0.001)
            throw new InvalidOperationException("The lengthened conduit's diameter changed. The lengthening was rolled back.");
    }

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        // Same pre-flight as pipes and ducts: the empty rule group is the reason, so say it.
        if (!IsBranch && FinishContentAdvisor.MissingSourceFitting(
                RouteGeometry.ClassifyStartConnection(V(_outward!), V(nextPoint - Origin)), "conduit",
                FittingContentReader.Read(document, TypeId, RoutingPreferenceRuleGroupType.Unions),
                FittingContentReader.Read(document, TypeId, RoutingPreferenceRuleGroupType.Elbows)) is { } missing)
            throw new InvalidOperationException(missing);
        try
        {
            Validate(document); ValidateDirection(nextPoint); VerifySegment(firstSegment);
            _requested = (nextPoint - Origin).Normalize(); _splitId = ElementId.InvalidElementId;
            var main = Resolve(document, SourceId);
            FamilyInstance fitting;
            if (IsBranch)
            {
                // Copy the curve to retain its instance metadata. Reject any dependent copies
                // rather than leave unexpected elements or guess how to split them.
                var ids = ElementTransformUtils.CopyElement(document, SourceId, XYZ.Zero);
                if (ids.Count != 1 || document.GetElement(ids.Single()) is not Conduit copy)
                    throw new InvalidOperationException("This conduit cannot be safely split without dependent copies.");
                _splitId = copy.Id; document.Regenerate();
                if (Ends(copy).Any(c => c.IsConnected)) throw new InvalidOperationException("The copied conduit unexpectedly acquired physical connections.");
                var far = Ends(main).Single(c => Near(c.Origin, _end));
                foreach (var saved in _ends.Single(e => Near(e.Point, _end)).Peers)
                    far.DisconnectFrom(FindPeer(document, saved));
                ((LocationCurve)main.Location).Curve = Line.CreateBound(_start, Origin);
                ((LocationCurve)copy.Location).Curve = Line.CreateBound(Origin, _end);
                document.Regenerate();
                foreach (var saved in _ends.Single(e => Near(e.Point, _end)).Peers)
                {
                    var outer = Ends(copy).Single(c => Near(c.Origin, _end));
                    outer.ConnectTo(FindPeer(document, saved)); document.Regenerate();
                }
                CheckOuter(Ends(main).Concat(Ends(copy)).ToList(), false);
                fitting = document.Create.NewTeeFitting(FreeAt(main), FreeAt(copy), FreeAt(firstSegment));
            }
            else
            {
                var source = FreeAt(main); var branch = FreeAt(firstSegment);
                var kind = RouteGeometry.ClassifyStartConnection(V(_outward!), V(nextPoint - Origin));
                if (HasSizeTransition)
                {
                    if (kind != StartFittingKind.Union)
                        throw new InvalidOperationException("A conduit size reducer/transition requires a straight approach.");
                    fitting = document.Create.NewTransitionFitting(source, branch);
                }
                else
                    fitting = kind == StartFittingKind.Union
                        ? document.Create.NewUnionFitting(source, branch) : document.Create.NewElbowFitting(source, branch);
            }
            if (fitting is null) throw new InvalidOperationException("Revit did not return a conduit fitting.");
            document.Regenerate(); VerifyConnection(document, firstSegment, fitting.Id);
            return fitting.Id;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Conduit connection failed. Check the conduit type's loaded coupling/elbow/tee content and fitting clearance. " +
                "Conduit tee creation is experimental and may be rejected by Revit/content; no duct takeoff or junction box is substituted. " +
                "All route, split and neighbor changes will be rolled back. " + ex.Message, ex);
        }
    }

    public void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId)
    {
        var main = Resolve(document, SourceId); CheckProperties(main, true); VerifySegment(firstSegment);
        var owners = new List<Conduit> { main, (Conduit)firstSegment };
        if (IsBranch) { var copy = Resolve(document, _splitId); CheckProperties(copy, true); owners.Add(copy); }
        var line = (Line)((LocationCurve)firstSegment.Location).Curve;
        if (_requested is null || line.Direction.DotProduct(_requested) * (_terminal ? -1 : 1) < 1 - 1e-8 ||
            (line.GetEndPoint(0) - Origin).CrossProduct(_requested).GetLength() > 1e-6)
            throw new InvalidOperationException("The fitting changed the conduit branch centreline/direction.");
        var runs = owners.Where(c => c.Id != firstSegment.Id).ToList();
        CheckOuter(runs.SelectMany(Ends).ToList(), !IsBranch);
        foreach (var run in runs)
        {
            var axis = (Line)((LocationCurve)run.Location).Curve;
            if (Math.Abs(axis.Direction.DotProduct(_axis)) < 1 - 1e-8 || (axis.GetEndPoint(0) - _start).CrossProduct(_axis).GetLength() > 1e-6)
                throw new InvalidOperationException("An original conduit main moved off its centreline.");
        }
        var fitting = document.GetElement(fittingId) as FamilyInstance;
        var ports = fitting?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList()
            ?? throw new InvalidOperationException("The conduit fitting's ports were lost.");
        if (ports.Count != owners.Count || owners.Select(c => c.Id).Distinct().Count() != owners.Count)
            throw new InvalidOperationException("The conduit fitting has unexpected ports or owners.");
        foreach (var owner in owners)
        {
            var expected = owner.Id == SourceId || owner.Id == _splitId ? _portDiameterMm : _routeDiameterMm;
            var pairs = (from p in ports from end in Ends(owner) where p.IsConnectedTo(end) select (Port: p, End: end)).ToList();
            if (pairs.Count != 1 || pairs[0].Port.Domain != pairs[0].End.Domain || pairs[0].Port.Shape != ConnectorProfileType.Round ||
                Math.Abs(pairs[0].Port.Radius * 2 * 304.8 - expected) > 0.001)
                throw new InvalidOperationException("The conduit fitting is not physically joined to every expected owner at matching size.");
        }
    }
    private void CheckProperties(Conduit conduit, bool main)
    {
        if ((main && (conduit.GetTypeId() != TypeId || conduit.ReferenceLevel?.Id != LevelId)) || Math.Abs(Diameter(conduit) * 304.8 - DiameterMm) > 0.001 ||
            Ends(conduit).Any(c => Math.Abs(c.Radius * 2 * 304.8 - _portDiameterMm) > 0.001))
            throw new InvalidOperationException(HasSizeTransition
                ? "The conduit type, level or diameter changed."
                : "The conduit type, level or diameter changed; no reducer is supported.");
    }
    private void CheckOuter(IReadOnlyList<Connector> ends, bool joined)
    {
        foreach (var saved in _ends.Where(e => !joined || !Near(e.Point, Origin)))
        {
            var matches = ends.Where(c => Near(c.Origin, saved.Point)).ToList();
            if (matches.Count != 1 || !Peers(matches[0]).ToHashSet().SetEquals(saved.Peers) ||
                matches[0].CoordinateSystem.BasisZ.DotProduct(saved.Outward) < 1 - 1e-8)
                throw new InvalidOperationException("An original conduit outer endpoint or its physical neighbors changed.");
        }
    }
    private Connector FreeAt(MEPCurve curve) => Ends(curve).SingleOrDefault(c => !c.IsConnected && Near(c.Origin, Origin))
        ?? throw new InvalidOperationException("No free conduit connector exists exactly at the requested connection point.");
    private static Connector FindPeer(Document document, Peer peer)
    {
        var owner = document.GetElement(peer.Owner);
        var manager = owner is MEPCurve curve ? curve.ConnectorManager : (owner as FamilyInstance)?.MEPModel?.ConnectorManager;
        return manager?.Lookup(peer.Port) ?? throw new InvalidOperationException("An original conduit neighbor's connector was lost.");
    }
    private static IReadOnlyList<Peer> Peers(Connector c) => c.AllRefs.Cast<Connector>().Where(p => p.Owner.Id != c.Owner.Id && p.ConnectorType == ConnectorType.End && c.IsConnectedTo(p))
        .Select(p => new Peer(p.Owner.Id, p.Id)).Distinct().ToList();
    private static List<Connector> Ends(MEPCurve curve)
    {
        var ports = curve.ConnectorManager.Connectors.Cast<Connector>().ToList();
        if (ports.Count != 2 || ports.Any(c => c.ConnectorType != ConnectorType.End || c.Shape != ConnectorProfileType.Round || c.Domain != Domain.DomainCableTrayConduit))
            throw new ArgumentException("Choose a native straight round conduit with exactly two physical end connectors.");
        return ports;
    }
    private static Conduit Resolve(Document document, ElementId id) => document.GetElement(id) is Conduit conduit &&
        conduit.Location is LocationCurve { Curve: Line } && !conduit.Pinned && conduit.GroupId == ElementId.InvalidElementId ? conduit :
        throw new InvalidOperationException("Choose an editable, unpinned, ungrouped native straight conduit.");
    private static double Diameter(Conduit conduit) => conduit.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.AsDouble()
        ?? throw new ArgumentException("The conduit has no diameter parameter.");
    private static bool Near(XYZ a, XYZ b) => a.DistanceTo(b) <= 1e-6;
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
