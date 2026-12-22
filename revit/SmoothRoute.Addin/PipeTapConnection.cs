using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using System.Windows.Interop;

namespace SmoothRoute;

// Snapshot only. Source-first and destination pipe taps share the same no-split commit
// and verification path. Existing takeoffs and both outer neighbors must survive.
internal sealed class PipeTapConnection : IRouteSource
{
    private sealed record Peer(ElementId Owner, int Port);
    private sealed record PortState(XYZ Point, XYZ Outward, IReadOnlyList<Peer> Peers);
    private sealed record TapState(XYZ Point, IReadOnlyList<Peer> Peers);
    private readonly PortState[] _ends;
    private readonly TapState[] _taps;
    private readonly XYZ _start, _end, _axis;
    private readonly double _mainDiameterMm;
    private readonly bool _terminal;
    private readonly Dictionary<ElementId, (XYZ Start, XYZ Direction)> _routeLines = new();
    private XYZ? _requested;
    // The branch segment that seats the takeoff. Only that one must keep the
    // snapshotted branch diameter; later legs may change size behind a reducer.
    private ElementId? _firstSegmentId;
    public ElementId SourceId { get; }
    public bool IsPipe => true;
    public bool IsConduit => false;
    public XYZ Origin { get; }
    public ElementId TypeId { get; }
    public ElementId SystemTypeId { get; }
    public ElementId LevelId { get; }
    public double DiameterMm { get; }
    public double MainDiameterMm => _mainDiameterMm;
    public double WidthMm => 400;
    public double HeightMm => 200;
    public double ElevationMm { get; }
    public XYZ? DraftOutward => null;
    public XYZ? PerpendicularAxis => _axis;
    public bool Allows45Branch => false;
    public string Label => $"PIPE TAP · pipe {SourceId} · preference: Tap · branch Ø{DiameterMm:0.##} mm · main not split";
    public string CommitDescription => "Create a physical pipe tap/takeoff using the main Pipe Type's Tap preference. Preserve the unsplit main and existing connections. No fallback tee, reducer or main resizing.";

    private PipeTapConnection(Pipe main, XYZ point, double diameterMm, bool terminal)
    {
        SourceId = main.Id; Origin = point; _terminal = terminal; TypeId = main.GetTypeId();
        _mainDiameterMm = main.Diameter * 304.8; DiameterMm = diameterMm;
        PipeTapGeometry.ValidateBranchSize(_mainDiameterMm, DiameterMm);
        var level = main.ReferenceLevel ?? throw new ArgumentException("The main pipe needs a reference level.");
        LevelId = level.Id; ElevationMm = (point.Z - level.ProjectElevation) * 304.8;
        SystemTypeId = System(main);
        if (main.Document.GetElement(SystemTypeId) is not PipingSystemType) throw new ArgumentException("Assign a piping system type to the main first.");
        var line = (Line)((LocationCurve)main.Location).Curve;
        _start = line.GetEndPoint(0); _end = line.GetEndPoint(1); _axis = line.Direction;
        _ends = Ends(main).Select(c => new PortState(c.Origin, c.CoordinateSystem.BasisZ, Peers(c))).ToArray();
        _taps = Taps(main).Select(c => new TapState(c.Origin, Peers(c))).ToArray();
    }

    public static PipeTapConnection Capture(Document document, ElementId id, XYZ point, double? diameterMm = null, bool terminal = false)
    {
        var main = Resolve(document, id);
        if (!PipeJunctionPreference.UsesTap(main)) throw new ArgumentException("The main Pipe Type is no longer set to Tap. Repick the branch to use its current preference.");
        var result = new PipeTapConnection(main, point, diameterMm ?? main.Diameter * 304.8, terminal);
        var clearance = Math.Max(100 / 304.8, Math.Max(main.Diameter * 2, document.Application.ShortCurveTolerance * 1.01));
        var along = (point - result._start).DotProduct(result._axis);
        if (!XYZ.IsWithinLengthLimits(point) || (point - result._start).CrossProduct(result._axis).GetLength() > 1e-6 ||
            along < clearance || result._start.DistanceTo(result._end) - along < clearance)
            throw new ArgumentException("Pick a pipe tap on the centreline away from either end. The clearance guard is not a fitting-fit guarantee.");
        if (Taps(main).Any(c => c.Origin.DistanceTo(point) < clearance))
            throw new ArgumentException("This tap is too close to an existing takeoff. Pick farther along the main.");
        return result;
    }

    public static PipeTapConnection? Pick(UIDocument uiDocument, Reference reference)
    {
        var main = Resolve(uiDocument.Document, reference.ElementId);
        var line = (Line)((LocationCurve)main.Location).Curve; var view = uiDocument.ActiveView;
        var clearance = Math.Max(100, Math.Max(main.Diameter * 304.8 * 2, uiDocument.Document.Application.ShortCurveTolerance * 304.8 * 1.01));
        var p = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(reference.GlobalPoint), V(view.RightDirection), V(view.UpDirection), clearance);
        var point = new XYZ(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
        var snapshot = Capture(uiDocument.Document, main.Id, point);
        var window = new PipeTapBranchWindow(snapshot.MainDiameterMm);
        _ = new WindowInteropHelper(window) { Owner = uiDocument.Application.MainWindowHandle };
        return window.ShowDialog() == true ? Capture(uiDocument.Document, main.Id, point, window.DiameterMm) : null;
    }

    public void Validate(Document document)
    {
        var main = Resolve(document, SourceId); CheckMain(main);
        if (!PipeJunctionPreference.UsesTap(main)) throw new InvalidOperationException("The main Pipe Type's Tee/Tap preference changed. Repick the branch; no automatic switch is made for an existing draft.");
        CheckUnchangedMain(main); CheckOriginalTaps(main, false);
    }
    public void ValidateDirection(XYZ nextPoint) => BranchGeometry.ValidatePerpendicular(V(_axis), V(nextPoint - Origin));
    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment)
    {
        document.Regenerate();
        if (previousSegment is null) { _routeLines.Clear(); _firstSegmentId = segment.Id; }
        var line = (Line)((LocationCurve)segment.Location).Curve;
        _routeLines[segment.Id] = (line.GetEndPoint(0), line.Direction);
        VerifySegment(segment);
    }
    public void VerifySegment(MEPCurve segment)
    {
        // The takeoff is built from the first branch segment, so only that one is
        // checked against the snapshot diameter. Later legs may carry a different
        // size behind a reducer; RouteBuilder verifies each leg against its own
        // requested size, and the type/system/level/connector checks below still
        // apply to every segment. With no tracked first segment (destination taps)
        // the diameter check stays on, as their last leg must match the snapshot.
        var branchSegment = _firstSegmentId is null || segment.Id == _firstSegmentId;
        if (segment is not Pipe pipe || (branchSegment && Math.Abs(pipe.Diameter * 304.8 - DiameterMm) > 0.001) || System(pipe) != SystemTypeId ||
            (!_terminal && (pipe.GetTypeId() != TypeId || pipe.ReferenceLevel?.Id != LevelId)))
            throw new InvalidOperationException("The tap branch's category, type, system, level or diameter changed.");
        if (pipe.ConnectorManager.Connectors.Cast<Connector>().Count(c => c.ConnectorType != ConnectorType.Logical) != 2)
            throw new InvalidOperationException("An unexpected intermediate connector was added to the new tap branch route.");
        var line = (Line)((LocationCurve)pipe.Location).Curve;
        if (_routeLines.TryGetValue(pipe.Id, out var expected) && (line.Direction.DotProduct(expected.Direction) < 1 - 1e-8 ||
            (line.GetEndPoint(0) - expected.Start).CrossProduct(expected.Direction).GetLength() > 1e-6))
            throw new InvalidOperationException("A fitting moved a tap route segment off its requested centreline/direction.");
        foreach (var end in Ends(pipe))
        foreach (var peer in end.AllRefs.Cast<Connector>().Where(c => c.Owner.Id != pipe.Id && c.ConnectorType != ConnectorType.Logical && end.IsConnectedTo(c)))
            if (!MatchingPorts(end, peer)) throw new InvalidOperationException("A tap branch fitting has a mismatched physical connector size/profile.");
    }

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        try
        {
            Validate(document); ValidateDirection(nextPoint);
            _firstSegmentId = firstSegment.Id; // destination taps never run PrepareSegment; refresh on retries
            VerifySegment(firstSegment);
            _requested = (nextPoint - Origin).Normalize();
            var branch = Ends(firstSegment).SingleOrDefault(c => !c.IsConnected && Near(c.Origin, Origin))
                ?? throw new InvalidOperationException("The branch has no free pipe endpoint at the selected tap position.");
            var farPoint = ((Line)((LocationCurve)firstSegment.Location).Curve).GetEndPoint(_terminal ? 0 : 1);
            var fitting = document.Create.NewTakeoffFitting(branch, Resolve(document, SourceId))
                ?? throw new InvalidOperationException("Revit did not return a pipe takeoff fitting.");
            document.Regenerate();
            CompleteBranchConnection(document, firstSegment, fitting.Id, farPoint);
            VerifyConnection(document, firstSegment, fitting.Id);
            return fitting.Id;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Pipe tap creation failed. Check the main Pipe Type's Tap preference, junction/takeoff routing rules, loaded tap family, branch size, 90° orientation and fitting clearance. " +
                "No fallback tee or reducer is inserted. All route, tap and existing-main edits will be rolled back. " + ex.Message, ex);
        }
    }

    private void CompleteBranchConnection(Document document, MEPCurve segment, ElementId fittingId, XYZ farPoint)
    {
        // Some takeoff content creates the main attachment but leaves the branch
        // disconnected. Do not waive verification: seat only the NEW route end
        // onto one proven free matching port, then demand the real direct link.
        var main = Resolve(document, SourceId);
        CheckMain(main); CheckUnchangedMain(main); CheckOriginalTaps(main, true);
        var fitting = document.GetElement(fittingId) as FamilyInstance ?? throw new InvalidOperationException("The new tap fitting is unavailable.");
        PipeJunctionPreference.VerifyTapFamily(main, fitting);
        var ports = fitting.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(c => c.ConnectorType != ConnectorType.Logical).ToArray()
            ?? throw new InvalidOperationException("The new tap has no physical connectors.");
        var ends = Ends(segment);
        var existing = (from p in ports from e in ends where p.IsConnectedTo(e) && e.IsConnectedTo(p) select p).ToArray();
        if (existing.Length == 1) return; // ordinary Revit auto-connect; final verifier still runs
        if (existing.Length != 0 || ports.Length != 2) throw new InvalidOperationException("The tap does not have a unique two-port branch connection to complete.");
        var mainPairs = (from p in ports from c in Taps(main) where p.IsConnectedTo(c) && c.IsConnectedTo(p) select (Port: p, Main: c)).ToArray();
        if (mainPairs.Length != 1) throw new InvalidOperationException("Cannot complete the branch: the tap needs exactly one proven main-body attachment first.");
        PipeTapGeometry.ValidatePortPair(Snapshot(mainPairs[0].Port), Snapshot(mainPairs[0].Main), true, true);
        var free = ports.Where(p => p.Id != mainPairs[0].Port.Id && !p.IsConnected).ToArray();
        if (free.Length != 1) throw new InvalidOperationException("The tap has no unique free branch port; no occupied port is disconnected.");
        var port = free[0]; var portId = port.Id;
        var line = (Line)((LocationCurve)segment.Location).Curve;
        if (!Near(line.GetEndPoint(_terminal ? 0 : 1), farPoint)) throw new InvalidOperationException("The tap moved the branch's far endpoint.");
        var nearEnd = ends.Single(e => Near(e.Origin, line.GetEndPoint(_terminal ? 1 : 0)));
        if (nearEnd.IsConnected) throw new InvalidOperationException("The new branch's tap end is occupied; no existing connection is released.");
        var farPeers = Peers(ends.Single(e => Near(e.Origin, farPoint))).ToHashSet();
        // Size/profile check independent of connectivity; no link is claimed yet.
        var a = Snapshot(port); var b = Snapshot(nearEnd);
        if (!a.RoundPiping || !b.RoundPiping || !a.IsEnd || !b.IsEnd || !double.IsFinite(a.RadiusMm) || !double.IsFinite(b.RadiusMm) ||
            a.RadiusMm <= 0 || b.RadiusMm <= 0 || Math.Abs(a.RadiusMm - b.RadiusMm) > 0.0003048)
            throw new InvalidOperationException("The tap's free branch port does not match the branch diameter. Tap: " + DescribePort(port) + ". Branch: " + DescribePort(nearEnd));
        var seat = port.Origin;
        PipeTapGeometry.ValidateBranchSeat(Mm(Origin), Mm(farPoint), Mm(seat), V(port.CoordinateSystem.BasisZ), document.Application.ShortCurveTolerance * 304.8 * 1.01);
        var savedPorts = ports.Select(p => (p.Id, p.Origin, Axis: p.CoordinateSystem.BasisZ, Radius: p.Radius)).ToArray();
        if (!Near(nearEnd.Origin, seat))
        {
            ((LocationCurve)segment.Location).Curve = _terminal ? Line.CreateBound(farPoint, seat) : Line.CreateBound(seat, farPoint);
            document.Regenerate();
        }
        // Reacquire connectors after regeneration. ConnectTo must join these exact
        // ports directly; an inserted union/reducer cannot satisfy final checks.
        var target = fitting.MEPModel!.ConnectorManager.Lookup(portId) ?? throw new InvalidOperationException("Tap branch connector disappeared.");
        var end = Ends(segment).Single(e => Near(e.Origin, seat));
        if (!(end.IsConnectedTo(target) && target.IsConnectedTo(end)))
        {
            if (target.IsConnected || end.IsConnected) throw new InvalidOperationException("A port acquired an unexpected connection while seating the new branch.");
            end.ConnectTo(target); document.Regenerate();
        }
        foreach (var saved in savedPorts)
        {
            var actual = fitting.MEPModel.ConnectorManager.Lookup(saved.Id) ?? throw new InvalidOperationException("A tap fitting port disappeared after connection.");
            if (!Near(actual.Origin, saved.Origin) || actual.CoordinateSystem.BasisZ.DotProduct(saved.Axis) < 1 - 1e-8 || Math.Abs(actual.Radius - saved.Radius) > 1e-6)
                throw new InvalidOperationException("Completing the branch moved, rotated or resized a tap fitting port.");
        }
        var after = (Line)((LocationCurve)segment.Location).Curve;
        if (!Near(after.GetEndPoint(_terminal ? 0 : 1), farPoint) || !Peers(Ends(segment).Single(e => Near(e.Origin, farPoint))).ToHashSet().SetEquals(farPeers))
            throw new InvalidOperationException("Completing the tap changed the branch's far endpoint or existing neighbors.");
        var connectedPort = fitting.MEPModel.ConnectorManager.Lookup(portId);
        var connectedEnd = Ends(segment).Single(e => Near(e.Origin, seat));
        if (connectedPort is null || !connectedEnd.IsConnectedTo(connectedPort) || !connectedPort.IsConnectedTo(connectedEnd))
            throw new InvalidOperationException("The branch still has no direct physical link to the intended tap port after explicit ConnectTo.");
    }

    public void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId)
    {
        var main = Resolve(document, SourceId); CheckMain(main); CheckUnchangedMain(main); CheckOriginalTaps(main, true); VerifySegment(firstSegment);
        var line = (Line)((LocationCurve)firstSegment.Location).Curve;
        if (_requested is null || line.Direction.DotProduct(_requested) * (_terminal ? -1 : 1) < 1 - 1e-8 ||
            (line.GetEndPoint(0) - Origin).CrossProduct(_requested).GetLength() > 1e-6)
            throw new InvalidOperationException("The tap changed the requested branch direction or centreline.");
        var fitting = document.GetElement(fittingId) as FamilyInstance;
        if (fitting is null) throw new InvalidOperationException("The pipe takeoff fitting was lost.");
        PipeJunctionPreference.VerifyTapFamily(main, fitting);
        var ports = fitting.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(c => c.ConnectorType != ConnectorType.Logical).ToList()
            ?? throw new InvalidOperationException("The pipe takeoff fitting's connectors were lost.");
        if (ports.Count != 2 || main.Id == firstSegment.Id) throw new InvalidOperationException("A pipe takeoff must physically connect the branch and the unsplit main through two fitting ports.");
        var usedPorts = new HashSet<int>();
        foreach (var curve in new MEPCurve[] { main, firstSegment })
        {
            var mainAttachment = curve.Id == main.Id;
            var role = mainAttachment ? "main-body attachment" : "branch endpoint";
            var physical = curve.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType != ConnectorType.Logical).ToList();
            var pairs = (from p in ports from c in physical where p.IsConnectedTo(c) && c.IsConnectedTo(p) select (Fitting: p, Pipe: c)).ToList();
            if (pairs.Count != 1)
                throw new InvalidOperationException($"Tap verification: expected one physical {role} connection to pipe {curve.Id}, found {pairs.Count}. " +
                    $"Fitting {fitting.Id}, type {fitting.GetTypeId()}. " +
                    "Fitting ports: " + string.Join("; ", ports.Select(DescribePort)) +
                    ". Owner ports: " + string.Join("; ", physical.Select(DescribePort)));
            var pair = pairs[0];
            if (!usedPorts.Add(pair.Fitting.Id))
                throw new InvalidOperationException("A tap fitting must use distinct ports for the main and branch, not one port referencing both owners.");
            try
            {
                PipeTapGeometry.ValidatePortPair(Snapshot(pair.Fitting), Snapshot(pair.Pipe), physicallyConnected: true, mainAttachment: mainAttachment);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException($"Tap {role} verification failed on pipe {curve.Id}: {ex.Message} " +
                    $"Fitting port: {DescribePort(pair.Fitting)}; owner port: {DescribePort(pair.Pipe)}", ex);
            }
            if (mainAttachment && _taps.Any(saved => Near(saved.Point, pair.Pipe.Origin)))
                throw new InvalidOperationException("The new tap reused an existing main takeoff connector instead of adding its own attachment.");
        }
    }
    private void CheckMain(Pipe main)
    {
        if (main.GetTypeId() != TypeId || main.ReferenceLevel?.Id != LevelId || System(main) != SystemTypeId || Math.Abs(main.Diameter * 304.8 - _mainDiameterMm) > 0.001)
            throw new InvalidOperationException("The main pipe's type, level, system or diameter changed. Repick the tap.");
    }
    private void CheckUnchangedMain(Pipe main)
    {
        var line = (Line)((LocationCurve)main.Location).Curve;
        if (!Near(line.GetEndPoint(0), _start) || !Near(line.GetEndPoint(1), _end)) throw new InvalidOperationException("The pipe tap moved, trimmed or split the original main.");
        var ends = Ends(main);
        foreach (var saved in _ends)
        {
            var matches = ends.Where(c => Near(c.Origin, saved.Point)).ToList();
            if (matches.Count != 1 || matches[0].CoordinateSystem.BasisZ.DotProduct(saved.Outward) < 1 - 1e-8 || !Peers(matches[0]).ToHashSet().SetEquals(saved.Peers))
                throw new InvalidOperationException("An original pipe main outer endpoint or its physical neighbors changed.");
        }
    }
    private void CheckOriginalTaps(Pipe main, bool joined)
    {
        var taps = Taps(main);
        if (taps.Count != _taps.Length + (joined ? 1 : 0)) throw new InvalidOperationException("Unexpected pipe takeoff connectors were added or removed.");
        foreach (var saved in _taps)
        {
            var matches = taps.Where(c => Near(c.Origin, saved.Point)).ToList();
            if (matches.Count != 1 || !Peers(matches[0]).ToHashSet().SetEquals(saved.Peers)) throw new InvalidOperationException("An existing pipe tap moved or its physical neighbors changed.");
        }
    }
    private static PipeTapPortSnapshot Snapshot(Connector connector)
    {
        var roundPiping = connector.Domain == Domain.DomainPiping && connector.Shape == ConnectorProfileType.Round;
        return new(roundPiping, connector.ConnectorType == ConnectorType.End, roundPiping ? connector.Radius * 304.8 : double.NaN);
    }
    private static string DescribePort(Connector connector)
    {
        var port = Snapshot(connector);
        return FormattableString.Invariant($"owner {connector.Owner.Id}/port {connector.Id}, {connector.ConnectorType}, round-piping {port.RoundPiping}, radius {port.RadiusMm:0.######} mm, position ({connector.Origin.X * 304.8:0.######},{connector.Origin.Y * 304.8:0.######},{connector.Origin.Z * 304.8:0.######}) mm, outward {connector.CoordinateSystem.BasisZ}, peers [{string.Join(",", Peers(connector).Select(p => $"{p.Owner.Value}/{p.Port}"))}]");
    }
    private static bool MatchingPorts(Connector a, Connector b) => a.Domain == Domain.DomainPiping && b.Domain == a.Domain &&
        a.Shape == ConnectorProfileType.Round && b.Shape == a.Shape && Math.Abs(a.Radius - b.Radius) < 1e-6;
    private static List<Connector> Ends(MEPCurve pipe)
    {
        var ends = pipe.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2 || ends.Any(c => c.Domain != Domain.DomainPiping || c.Shape != ConnectorProfileType.Round))
            throw new ArgumentException("Use a native straight round pipe with two end connectors.");
        return ends;
    }
    private static List<Connector> Taps(Pipe pipe) => pipe.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType is not (ConnectorType.End or ConnectorType.Logical)).ToList();
    private static IReadOnlyList<Peer> Peers(Connector c) => c.AllRefs.Cast<Connector>().Where(p => p.Owner.Id != c.Owner.Id && p.ConnectorType != ConnectorType.Logical && c.IsConnectedTo(p))
        .Select(p => new Peer(p.Owner.Id, p.Id)).Distinct().ToList();
    private static ElementId System(Pipe pipe) => pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
    private static Pipe Resolve(Document document, ElementId id) => document.GetElement(id) is Pipe pipe && pipe.Location is LocationCurve { Curve: Line } &&
        !pipe.Pinned && pipe.GroupId == ElementId.InvalidElementId ? pipe : throw new InvalidOperationException("Choose an editable, unpinned, ungrouped native straight pipe, not flex/link/fabrication/fitting.");
    private static bool Near(XYZ a, XYZ b) => a.DistanceTo(b) <= 1e-6;
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
