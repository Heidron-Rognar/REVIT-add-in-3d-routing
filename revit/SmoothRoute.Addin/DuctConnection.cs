using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// Round/rectangular duct connection snapshot. Only Join/PrepareSegment mutate anything,
// and both are called inside the shared RouteBuilder transaction, never by preview.
internal sealed class DuctConnection : IRouteSource, IExtendableRun
{
    private sealed record Peer(ElementId OwnerId, int ConnectorId);
    private sealed record EndState(int Id, XYZ Origin, XYZ WidthAxis, IReadOnlyList<Peer> Peers);
    private readonly EndState[] _ends;
    private readonly Dictionary<ElementId, XYZ> _segmentWidths = new();
    private readonly XYZ _start, _end, _axis, _sourceWidth;
    private readonly XYZ? _outward;
    private readonly int _selectedId;
    private readonly ConnectorProfileType _shape;
    private ElementId _splitId = ElementId.InvalidElementId;
    private XYZ? _requestedDirection;
    public bool IsBranch { get; }
    public bool IsConduit => false;
    public bool IsPipe => false;
    public ElementId SourceId { get; }
    public XYZ Origin { get; }
    public ElementId TypeId { get; }
    public ElementId SystemTypeId { get; }
    public ElementId LevelId { get; }
    public double DiameterMm { get; }
    public double WidthMm { get; }
    public double HeightMm { get; }
    public double ElevationMm { get; }
    public XYZ? DraftOutward => _outward;
    public XYZ? PerpendicularAxis => IsBranch ? _axis : null;
    public bool Allows45Branch => false;
    public OpenEndSizing? Sizing { get; }
    private RouteSizeSpec OriginalSize => _shape == ConnectorProfileType.Round
        ? RouteSizeSpec.Round(DiameterMm) : RouteSizeSpec.Rectangular(WidthMm, HeightMm);
    public DuctTerminalFrame? TerminalFrame => _shape == ConnectorProfileType.Rectangular
        ? new DuctTerminalFrame(true, IsBranch, Sizing?.Route.WidthMm ?? WidthMm, Sizing?.Route.HeightMm ?? HeightMm,
            V(IsBranch ? _axis : _outward!), V(_sourceWidth))
        : null;
    public string Label => (IsBranch ? "MID-DUCT TEE" : "OPEN DUCT END") + $" · duct {SourceId} · " +
        (_shape == ConnectorProfileType.Round ? $"Ø{DiameterMm:0.##} mm" : $"{WidthMm:0.##} × {HeightMm:0.##} mm");
    public string CommitDescription => IsBranch
        ? $"Split duct {SourceId} and join both runs and the same-size 90° branch with a tee; preserve both original outer connections."
        : $"Connect to duct {SourceId}: a first segment that continues straight on lengthens this duct itself (no fitting), a turn uses a same-profile elbow. Preserve the opposite end and its connections.";

    private DuctConnection(Duct duct, XYZ origin, ElementId systemId, Level level, List<Connector> ends, Connector? selected)
    {
        SourceId = duct.Id; Origin = origin; TypeId = duct.GetTypeId(); SystemTypeId = systemId; LevelId = level.Id;
        IsBranch = selected is null; _selectedId = selected?.Id ?? -1; _outward = selected?.CoordinateSystem.BasisZ;
        var line = (Line)((LocationCurve)duct.Location).Curve;
        _start = line.GetEndPoint(0); _end = line.GetEndPoint(1); _axis = line.Direction;
        var profile = selected ?? ends.OrderBy(c => c.Origin.DistanceTo(_end)).First();
        _shape = profile.Shape; _sourceWidth = profile.CoordinateSystem.BasisX;
        WidthMm = _shape == ConnectorProfileType.Rectangular ? profile.Width * 304.8 : 0;
        HeightMm = _shape == ConnectorProfileType.Rectangular ? profile.Height * 304.8 : 0;
        // Existing wireframe previews are nominal circular guides, not rectangular envelopes.
        DiameterMm = _shape == ConnectorProfileType.Round ? profile.Radius * 2 * 304.8 : Math.Max(WidthMm, HeightMm);
        if (!IsBranch) Sizing = new OpenEndSizing(OriginalSize);
        ElevationMm = (origin.Z - level.ProjectElevation) * 304.8;
        _ends = ends.Select(c => new EndState(c.Id, c.Origin, c.CoordinateSystem.BasisX, Peers(c))).ToArray();
        foreach (var end in ends) CheckProfile(end);
    }

    public static DuctConnection Pick(UIDocument uiDocument, Reference reference, bool branch)
    {
        var document = uiDocument.Document;
        var duct = Resolve(document, reference.ElementId);
        var ends = Ends(duct);
        if (ends.Any(c => c.Domain != Domain.DomainHvac || c.Shape is not (ConnectorProfileType.Round or ConnectorProfileType.Rectangular)))
            throw new ArgumentException("Existing duct connections currently support round or rectangular HVAC ducts, not oval/flex/fabrication parts.");
        var system = duct.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
        if (document.GetElement(system) is not MechanicalSystemType) throw new ArgumentException("Assign an HVAC system type to the source duct first.");
        var level = duct.ReferenceLevel ?? throw new ArgumentException("The source duct needs a reference level.");
        Connector? selected = null; XYZ origin;
        if (branch)
        {
            var profile = ends[0];
            var size = profile.Shape == ConnectorProfileType.Round ? 2 * profile.Radius * 304.8 : Math.Max(profile.Width, profile.Height) * 304.8;
            var clearance = Math.Max(100, Math.Max(2 * size, document.Application.ShortCurveTolerance * 304.8 * 1.01));
            var line = (Line)((LocationCurve)duct.Location).Curve;
            var p = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(reference.GlobalPoint),
                V(uiDocument.ActiveView.RightDirection), V(uiDocument.ActiveView.UpDirection), clearance);
            origin = XyzMm(p);
        }
        else
        {
            double Distance(Connector c)
            {
                var d = c.Origin - reference.GlobalPoint;
                return Math.Sqrt(Math.Pow(d.DotProduct(uiDocument.ActiveView.RightDirection), 2) + Math.Pow(d.DotProduct(uiDocument.ActiveView.UpDirection), 2));
            }
            ends = ends.OrderBy(Distance).ToList();
            if (Math.Abs(Distance(ends[0]) - Distance(ends[1])) < 1 / 304.8)
                throw new ArgumentException("The duct-end pick is ambiguous. Click closer to a free end, or choose Mid-run tee to branch along the duct.");
            selected = ends[0];
            if (selected.IsConnected) throw new ArgumentException("The selected duct end is already connected. No occupied fitting replacement is supported.");
            origin = selected.Origin;
        }
        if (!XYZ.IsWithinLengthLimits(origin)) throw new ArgumentException("The duct connection point exceeds Revit's model limits.");
        return new DuctConnection(duct, origin, system, level, ends, selected);
    }

    public void Validate(Document document)
    {
        var duct = Resolve(document, SourceId); CheckProperties(duct);
        var line = (Line)((LocationCurve)duct.Location).Curve;
        if (!((Near(line.GetEndPoint(0), _start) && Near(line.GetEndPoint(1), _end)) ||
              (Near(line.GetEndPoint(0), _end) && Near(line.GetEndPoint(1), _start))))
            throw new InvalidOperationException("The source duct geometry changed. Cancel and select it again.");
        var ends = Ends(duct);
        foreach (var saved in _ends) CheckSavedEnd(ends, saved);
        if (!IsBranch)
        {
            var selected = duct.ConnectorManager.Lookup(_selectedId);
            if (selected is null || selected.IsConnected || !Near(selected.Origin, Origin) ||
                selected.CoordinateSystem.BasisZ.DotProduct(_outward!) < 1 - 1e-8)
                throw new InvalidOperationException("The selected duct end moved, rotated or became occupied. Select it again.");
        }
    }
    public void ValidateDirection(XYZ nextPoint)
    {
        if (IsBranch) BranchGeometry.ValidatePerpendicular(V(_axis), V(nextPoint - Origin));
        else Sizing!.ValidateDirection(DuctGeometry.ValidateEndDirection(V(_outward!), V(nextPoint - Origin)));
    }

    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment)
    {
        if (segment is not Duct duct) throw new InvalidOperationException("A duct source requires duct route segments.");
        document.Regenerate();
        var profile = Ends(duct)[0];
        _requestedSizes[duct.Id] = profile.Shape == ConnectorProfileType.Round
            ? RouteSizeSpec.Round(profile.Radius * 2 * 304.8)
            : RouteSizeSpec.Rectangular(profile.Width * 304.8, profile.Height * 304.8);
        CheckProperties(duct);
        if (_shape == ConnectorProfileType.Round) return;
        var line = (Line)((LocationCurve)duct.Location).Curve;
        var fromTangent = _outward ?? _axis; var width = _sourceWidth;
        if (previousSegment is Duct previous)
        {
            var oldLine = (Line)((LocationCurve)previous.Location).Curve;
            fromTangent = oldLine.Direction;
            width = Ends(previous).OrderBy(c => c.Origin.DistanceTo(oldLine.GetEndPoint(1))).First().CoordinateSystem.BasisX;
        }
        var desired = DuctGeometry.TransportWidth(V(width), V(fromTangent), V(line.Direction));
        var actual = Ends(duct).OrderBy(c => c.Origin.DistanceTo(line.GetEndPoint(0))).First().CoordinateSystem.BasisX;
        var angle = DuctGeometry.RollAngle(V(actual), desired, V(line.Direction));
        if (Math.Abs(angle) > 1e-8)
        {
            // Rotate only this newly-created, not-yet-connected segment, never the source/main.
            ElementTransformUtils.RotateElement(document, duct.Id, line, angle);
            document.Regenerate();
            line = (Line)((LocationCurve)duct.Location).Curve;
        }
        var aligned = Ends(duct).OrderBy(c => c.Origin.DistanceTo(line.GetEndPoint(0))).First().CoordinateSystem.BasisX;
        if (Math.Abs(ViewportGeometry.Dot(V(aligned), desired)) < 1 - 1e-6)
            throw new InvalidOperationException("Could not preserve the rectangular duct's width-axis orientation.");
        CheckProperties(duct);
        _segmentWidths[duct.Id] = new XYZ(desired.X, desired.Y, desired.Z);
    }

    public void VerifySegment(MEPCurve segment)
    {
        if (segment is not Duct duct) throw new InvalidOperationException("A duct route segment was replaced with another category.");
        CheckProperties(duct);
        if (_shape == ConnectorProfileType.Rectangular &&
            (!_segmentWidths.TryGetValue(duct.Id, out var width) ||
             Ends(duct).Any(c => Math.Abs(c.CoordinateSystem.BasisX.DotProduct(width)) < 1 - 1e-6)))
            throw new InvalidOperationException("A fitting rotated a rectangular route segment away from its inherited width-axis orientation.");
        foreach (var end in Ends(duct))
        foreach (var peer in end.AllRefs.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End && c.Owner.Id != duct.Id && end.IsConnectedTo(c)))
        {
            CheckConnectedProfile(end, peer);
        }
    }

    // A first segment that continues along the duct is a lengthening, not a connection.
    public bool ContinuesStraight(XYZ nextPoint) =>
        !IsBranch && DuctGeometry.ValidateEndDirection(V(_outward!), V(nextPoint - Origin)) == StartFittingKind.Union;

    // Lengthen this duct to `newEnd` along its own axis: no union, elbow, extra segment or new
    // connection. Rectangular width-axis roll and the opposite end's neighbours are verified.
    public void ExtendTo(Document document, XYZ newEnd, double minimumMm)
    {
        if (IsBranch) throw new InvalidOperationException("A mid-run duct tee is a junction, not a run to lengthen.");
        Validate(document);
        var duct = Resolve(document, SourceId);
        var line = (Line)((LocationCurve)duct.Location).Curve;
        var farEnd = Near(line.GetEndPoint(0), Origin) ? line.GetEndPoint(1) : line.GetEndPoint(0);
        RunExtension.Validate(Mm(farEnd), Mm(Origin), Mm(newEnd), minimumMm);
        var p0 = line.GetEndPoint(0);
        var p1 = line.GetEndPoint(1);
        var openIsP0 = Near(p0, Origin);
        if (openIsP0 == Near(p1, Origin))
            throw new InvalidOperationException("The picked duct end moved. Cancel and select it again.");
        ((LocationCurve)duct.Location).Curve = Line.CreateBound(openIsP0 ? newEnd : p0, openIsP0 ? p1 : newEnd);
        document.Regenerate();
        VerifyExtended(document, newEnd);
    }

    private void VerifyExtended(Document document, XYZ newEnd)
    {
        var duct = Resolve(document, SourceId);
        CheckProperties(duct);
        var line = (Line)((LocationCurve)duct.Location).Curve;
        if (Math.Abs(line.Direction.DotProduct(_axis)) < 1 - 1e-8)
            throw new InvalidOperationException("The duct axis changed, so this is no longer the same run. The lengthening was rolled back.");
        var ends = Ends(duct);
        CheckSavedEnd(ends, _ends.Single(e => e.Id != _selectedId));   // far end: position, neighbours, roll
        var moved = ends.SingleOrDefault(c => Near(c.Origin, newEnd))
            ?? throw new InvalidOperationException("The duct did not end where the route asked. The lengthening was rolled back.");
        if (moved.IsConnected)
            throw new InvalidOperationException("The new duct end landed on another connector and was joined. The lengthening was rolled back.");
        if (_shape == ConnectorProfileType.Rectangular &&
            Math.Abs(moved.CoordinateSystem.BasisX.DotProduct(_ends.Single(e => e.Id == _selectedId).WidthAxis)) < 1 - 1e-8)
            throw new InvalidOperationException("The rectangular duct's width axis rotated while it was lengthened. The lengthening was rolled back.");
        CheckProfile(moved);
    }

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        // Name the empty routing-preference group before Revit fails with a bare
        // "failed to insert union/elbow".
        var transition = Sizing?.RequiresTransition == true;
        if (!IsBranch && !transition && FinishContentAdvisor.MissingSourceFitting(
                DuctGeometry.ValidateEndDirection(V(_outward!), V(nextPoint - Origin)), "duct",
                FittingContentReader.Read(document, TypeId, RoutingPreferenceRuleGroupType.Unions),
                FittingContentReader.Read(document, TypeId, RoutingPreferenceRuleGroupType.Elbows)) is { } missing)
            throw new InvalidOperationException(missing);
        try
        {
            Validate(document); ValidateDirection(nextPoint);
            _requestedDirection = (nextPoint - Origin).Normalize(); _splitId = ElementId.InvalidElementId;
            if (firstSegment is not Duct branch) throw new InvalidOperationException("The new connection must be a duct.");
            CheckProperties(branch);
            FamilyInstance fitting;
            if (IsBranch)
            {
                _splitId = MechanicalUtils.BreakCurve(document, SourceId, Origin);
                if (_splitId == ElementId.InvalidElementId) throw new InvalidOperationException("Revit could not split the source duct.");
                document.Regenerate();
                fitting = document.Create.NewTeeFitting(FreeAt(Resolve(document, SourceId)), FreeAt(Resolve(document, _splitId)), FreeAt(branch));
            }
            else
            {
                var source = Resolve(document, SourceId).ConnectorManager.Lookup(_selectedId)
                    ?? throw new InvalidOperationException("The source duct connector was lost.");
                fitting = transition
                    ? document.Create.NewTransitionFitting(source, FreeAt(branch))
                    : DuctGeometry.ValidateEndDirection(V(_outward!), V(nextPoint - Origin)) == StartFittingKind.Union
                        ? document.Create.NewUnionFitting(source, FreeAt(branch))
                        : document.Create.NewElbowFitting(source, FreeAt(branch));
            }
            if (fitting is null) throw new InvalidOperationException("Revit did not return a duct connection fitting.");
            document.Regenerate(); VerifyConnection(document, firstSegment, fitting.Id);
            return fitting.Id;
        }
        catch (Exception ex)
        {
            if (transition)
                throw new InvalidOperationException("Could not connect the duct transition. Check the family, dimensions, orientation and straight clearance. " + ex.Message, ex);
            throw new InvalidOperationException("Duct connection failed. Check same-profile union/elbow/tee routing rules, dimensions, rectangular connector orientation and fitting clearance. " +
                "The complete route, any split and source edits will be rolled back. " + ex.Message, ex);
        }
    }

    public void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId)
    {
        var source = Resolve(document, SourceId); CheckProperties(source);
        if (firstSegment is not Duct branch) throw new InvalidOperationException("The connected branch duct was lost.");
        CheckProperties(branch);
        var branchLine = (Line)((LocationCurve)branch.Location).Curve;
        if (_requestedDirection is null || branchLine.Direction.DotProduct(_requestedDirection) < 1 - 1e-8)
            throw new InvalidOperationException("The fitting changed the requested branch direction.");
        if (Sizing?.RequiresTransition == true && (branchLine.GetEndPoint(0) - Origin).CrossProduct(_axis).GetLength() > 1e-6)
            throw new InvalidOperationException("The transition moved the new duct off the source centreline.");
        var owners = new List<Duct> { source, branch };
        if (IsBranch)
        {
            var split = Resolve(document, _splitId); CheckProperties(split); owners.Add(split);
            BranchGeometry.ValidatePerpendicular(V(_axis), V(branchLine.Direction));
            var runs = Ends(source).Concat(Ends(split)).ToList();
            foreach (var saved in _ends) CheckSavedEnd(runs, saved);
            foreach (var run in new[] { source, split })
            {
                var line = (Line)((LocationCurve)run.Location).Curve;
                if (Math.Abs(line.Direction.DotProduct(_axis)) < 1 - 1e-8 ||
                    (line.GetEndPoint(0) - _start).CrossProduct(_axis).GetLength() > 1e-6)
                    throw new InvalidOperationException("A main duct run moved off its original centreline.");
            }
        }
        else
        {
            CheckSavedEnd(Ends(source), _ends.Single(e => e.Id != _selectedId));
            var mainLine = (Line)((LocationCurve)source.Location).Curve;
            if (Math.Abs(mainLine.Direction.DotProduct(_axis)) < 1 - 1e-8 ||
                (mainLine.GetEndPoint(0) - _start).CrossProduct(_axis).GetLength() > 1e-6)
                throw new InvalidOperationException("The source duct moved off its original centreline.");
        }
        var fitting = document.GetElement(fittingId) as FamilyInstance;
        var fittingEnds = fitting?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).ToList() ?? throw new InvalidOperationException("Duct fitting connectors were lost.");
        if (owners.Select(d => d.Id).Distinct().Count() != owners.Count || fittingEnds.Count != owners.Count)
            throw new InvalidOperationException("The duct fitting does not have the expected distinct owners/ports.");
        foreach (var owner in owners)
        {
            var ends = Ends(owner);
            var pairs = (from f in fittingEnds from e in ends where f.IsConnectedTo(e) select (Fitting: f, Duct: e)).ToList();
            if (pairs.Count != 1) throw new InvalidOperationException("The fitting is not physically joined to every expected duct.");
            CheckConnectedProfile(pairs[0].Duct, pairs[0].Fitting);
        }
    }

    private readonly Dictionary<ElementId, RouteSizeSpec> _requestedSizes = new();

    private void CheckProperties(Duct duct)
    {
        if (duct.GetTypeId() != TypeId || duct.ReferenceLevel?.Id != LevelId ||
            duct.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() != SystemTypeId)
            throw new InvalidOperationException("Duct type, system or level changed. Select the source again.");
        foreach (var end in Ends(duct)) CheckProfile(end);
    }
    private void CheckProfile(Connector connector)
    {
        // Never compare the existing duct to a newly requested route size.
        var expected = _requestedSizes.TryGetValue(connector.Owner.Id, out var requested) ? requested : OriginalSize;
        if (connector.Domain != Domain.DomainHvac || connector.Shape != _shape ||
            (expected.IsRound
                ? Math.Abs(connector.Radius * 2 * 304.8 - expected.DiameterMm) > 0.001
                : Math.Abs(connector.Width * 304.8 - expected.WidthMm) > 0.001 || Math.Abs(connector.Height * 304.8 - expected.HeightMm) > 0.001))
            throw new InvalidOperationException($"Native duct profile changed. Expected {_shape} {SizeTransition.Describe(expected)} mm. Actual: " + ConnectorProfiles.Describe(connector));
    }
    private void CheckConnectedProfile(Connector duct, Connector fitting)
    {
        CheckProfile(duct); // canonical W/H on each side of a transition stays strict
        if (!ConnectorProfiles.SameOpening(duct, fitting))
            throw new InvalidOperationException("Duct/fitting openings differ in size, shape or physical orientation. " +
                "A W/H swap is accepted only with matching exchanged world axes; no mismatched opening or twisted duct is allowed. " +
                "Duct: " + ConnectorProfiles.Describe(duct) + ". Fitting: " + ConnectorProfiles.Describe(fitting));
    }
    private void CheckSavedEnd(IReadOnlyList<Connector> ends, EndState saved)
    {
        var found = ends.Where(c => Near(c.Origin, saved.Origin)).ToList();
        if (found.Count != 1 || !Peers(found[0]).ToHashSet().SetEquals(saved.Peers) ||
            (_shape == ConnectorProfileType.Rectangular && Math.Abs(found[0].CoordinateSystem.BasisX.DotProduct(saved.WidthAxis)) < 1 - 1e-8))
            throw new InvalidOperationException("An original outer duct end, its roll orientation or its physical neighbors changed.");
    }
    private Connector FreeAt(MEPCurve curve) => curve.ConnectorManager.Connectors.Cast<Connector>()
        .FirstOrDefault(c => c.ConnectorType == ConnectorType.End && !c.IsConnected && Near(c.Origin, Origin))
        ?? throw new InvalidOperationException("No free duct connector exists exactly at the selected source point.");
    private static Duct Resolve(Document document, ElementId id) =>
        document.GetElement(id) is Duct { Location: LocationCurve location } duct && location.Curve is Line &&
        !duct.Pinned && duct.GroupId == ElementId.InvalidElementId ? duct :
            throw new InvalidOperationException("Choose an editable, unpinned, ungrouped native straight duct (not flex/fabrication/link/fitting).");
    private static List<Connector> Ends(Duct duct)
    {
        var ends = duct.ConnectorManager.Connectors.Cast<Connector>().ToList();
        if (ends.Count != 2 || ends.Any(c => c.ConnectorType != ConnectorType.End))
            throw new ArgumentException("Use a straight duct with exactly two end connectors and no existing intermediate taps.");
        return ends;
    }
    private static IReadOnlyList<Peer> Peers(Connector c) => c.AllRefs.Cast<Connector>()
        .Where(other => other.ConnectorType == ConnectorType.End && other.Owner.Id != c.Owner.Id && c.IsConnectedTo(other))
        .Select(other => new Peer(other.Owner.Id, other.Id)).Distinct().ToList();
    private static bool Near(XYZ a, XYZ b) => a.DistanceTo(b) <= 1e-6;
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
    private static XYZ XyzMm(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
}
