using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Snapshot only: source splitting and fitting creation happen exclusively in RouteBuilder's
// explicit-Create transaction. Both original outer endpoints and their physical peers survive.
internal sealed class MidPipeConnection : IRouteSource
{
    private sealed record Peer(ElementId OwnerId, int ConnectorId);
    private sealed record EndSnapshot(XYZ Origin, IReadOnlyList<Peer> Neighbors);
    private readonly EndSnapshot[] _outerEnds;
    private readonly XYZ _start;
    private readonly XYZ _end;
    private readonly XYZ _axis;
    private ElementId _splitId = ElementId.InvalidElementId;
    private int _requestedBranchAngle = 90;
    private double _branchDiameterMm;
    // cos 0.5°: the same leeway BranchGeometry gives the drawn 90°/45° angle.
    private const double AlignedCosine = 1 - 4e-5;
    public ElementId PipeId { get; }
    public bool Allows45Branch { get; }
    // Pre-flight 45° wye readiness for this pipe type (name heuristic plus anything a
    // previous Create in this session proved). Shown in the HUD before anything is split.
    public string WyeHint { get; }
    public WyeAvailability WyeSupport { get; }
    public XYZ Origin { get; }
    public ElementId TypeId { get; }
    public ElementId SystemTypeId { get; }
    public ElementId LevelId { get; }
    public double DiameterMm { get; }
    // The main never changes size. A branch of another size starts with a reducing tee or a reducer.
    public OpenEndSizing Sizing { get; }
    public double ElevationMm { get; }
    public ElementId SourceId => PipeId;
    public bool IsConduit => false;
    public bool IsPipe => true;
    public double WidthMm => 400;
    public double HeightMm => 200;
    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment) { }
    public void VerifySegment(MEPCurve segment) { }
    public XYZ? DraftOutward => null;
    public XYZ? PerpendicularAxis => _axis;
    public string Label => $"MID-PIPE {(Allows45Branch ? "WYE/TEE" : "TEE")} · pipe {PipeId} · {(Allows45Branch ? "45° or 90°" : "90°")} first segment";
    public string CommitDescription => $"Split pipe {PipeId} at the picked interior point and join both runs and the branch with {(Allows45Branch ? "a tee, or a 45° wye/lateral when the first segment leaves at 45° and this pipe type has matching junction content" : "a tee")}. Both original outer connections must be preserved.";

    private MidPipeConnection(Pipe pipe, XYZ origin, ElementId systemId, Level level, EndSnapshot[] ends, bool allow45,
        WyeAvailability wyeSupport, string wyeHint)
    {
        Allows45Branch = allow45; WyeSupport = wyeSupport; WyeHint = wyeHint;
        PipeId = pipe.Id; Origin = origin; TypeId = pipe.GetTypeId(); SystemTypeId = systemId; LevelId = level.Id;
        DiameterMm = pipe.Diameter * 304.8; ElevationMm = (origin.Z - level.ProjectElevation) * 304.8;
        Sizing = new OpenEndSizing(RouteSizeSpec.Round(DiameterMm));
        var line = (Line)((LocationCurve)pipe.Location).Curve;
        _start = line.GetEndPoint(0); _end = line.GetEndPoint(1); _axis = line.Direction; _outerEnds = ends;
    }

    public static MidPipeConnection Pick(UIDocument uiDocument, Reference? picked = null, bool allow45 = false)
    {
        var reference = picked ?? uiDocument.Selection.PickObject(ObjectType.Element, new StraightPipeFilter(),
            allow45
                ? "Pick the junction position ALONG a straight pipe. Route the first branch segment at 45° (wye/lateral, needs matching junction content) or 90° (tee). No split until Create. Esc cancels."
                : "Pick the tee position ALONG a straight pipe. First branch segment must be 90°. No split until Create. Esc cancels.");
        var document = uiDocument.Document;
        var pipe = document.GetElement(reference.ElementId) as Pipe
            ?? throw new ArgumentException("Choose a native straight pipe, not a link, fitting or flex pipe.");
        if (pipe.Pinned || pipe.GroupId != ElementId.InvalidElementId)
            throw new ArgumentException("Choose an editable, unpinned pipe outside a group.");
        var ends = PipeEnds(pipe);
        if (ends.Any(c => c.Domain != Domain.DomainPiping || c.Shape != ConnectorProfileType.Round))
            throw new ArgumentException("Only native round piping connectors are supported for tee branching.");
        var systemId = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()
            ?? ElementId.InvalidElementId;
        if (document.GetElement(systemId) is not PipingSystemType)
            throw new ArgumentException("Assign a piping system type to the selected pipe first.");
        var level = pipe.ReferenceLevel ?? throw new ArgumentException("The selected pipe needs a reference level.");
        var line = (Line)((LocationCurve)pipe.Location).Curve;
        var clearance = Math.Max(100, Math.Max(pipe.Diameter * 304.8 * 2, document.Application.ShortCurveTolerance * 304.8 * 1.01));
        var view = uiDocument.ActiveView;
        var point = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(reference.GlobalPoint),
            Vector(view.RightDirection), Vector(view.UpDirection), clearance);
        var origin = new XYZ(point.X / 304.8, point.Y / 304.8, point.Z / 304.8);
        if (!XYZ.IsWithinLengthLimits(origin)) throw new ArgumentException("The picked branch point exceeds Revit's coordinate limits.");
        var content = PipeJunctionPreference.ReadJunctionContent(pipe);
        var wyeSupport = JunctionContentAdvisor.SupportAt45(WyeContentMemory.Learned(pipe.GetTypeId().Value), content);
        return new MidPipeConnection(pipe, origin, systemId, level,
            ends.Select(c => new EndSnapshot(c.Origin, Neighbors(c))).ToArray(), allow45,
            wyeSupport, JunctionContentAdvisor.Describe(wyeSupport, content));
    }

    public void Validate(Document document)
    {
        var pipe = ResolvePipe(document, PipeId);
        CheckProperties(pipe);
        if (PipeJunctionPreference.UsesTap(pipe))
            throw new InvalidOperationException("The main Pipe Type's Tee/Tap preference changed to Tap. Cancel and repick the branch; this draft will not silently split a Tap main.");
        if (((LocationCurve)pipe.Location).Curve is not Line line ||
            !((Near(line.GetEndPoint(0), _start) && Near(line.GetEndPoint(1), _end)) ||
              (Near(line.GetEndPoint(0), _end) && Near(line.GetEndPoint(1), _start))))
            throw new InvalidOperationException("The source pipe geometry changed. Cancel and select the tee point again.");
        CheckOuterEnds(PipeEnds(pipe));
    }
    public void ValidateDirection(XYZ nextPoint) =>
        BranchGeometry.ValidateBranchAngle(Vector(_axis), Vector(nextPoint - Origin), Allows45Branch);

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        try
        {
            _splitId = ElementId.InvalidElementId; // A failed previous transaction may have invalidated its split ID.
            Validate(document); ValidateDirection(nextPoint);
            // Decide the junction angle from the drawn first segment before any split;
            // Revit still has to supply a matching tee/wye, checked after insertion.
            _requestedBranchAngle = BranchGeometry.RequestedBranchAngle(Vector(_axis), Vector(nextPoint - Origin), Allows45Branch);
            if (firstSegment is not Pipe branchPipe) throw new InvalidOperationException("A mid-pipe junction requires a pipe branch.");
            _branchDiameterMm = branchPipe.Diameter * 304.8;
            _splitId = PlumbingUtils.BreakCurve(document, PipeId, Origin);
            if (_splitId == ElementId.InvalidElementId || document.GetElement(_splitId) is not Pipe)
                throw new InvalidOperationException("Revit could not split the selected pipe at this point.");
            document.Regenerate();
            var firstRun = ResolvePipe(document, PipeId); var secondRun = ResolvePipe(document, _splitId);
            // Reacquire after regeneration, never keep live connectors across a break/fitting.
            var a = FreeAt(firstRun, Origin); var b = FreeAt(secondRun, Origin); var branch = FreeAt(firstSegment, Origin);
            var fitting = document.Create.NewTeeFitting(a, b, branch)
                ?? throw new InvalidOperationException("Revit did not create a junction fitting. Check this pipe type's junction routing preferences (a 45° branch needs a wye/lateral family).");
            document.Regenerate();
            VerifyConnection(document, firstSegment, fitting.Id);
            return fitting.Id;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not create the mid-pipe {(Allows45Branch ? "junction (90° tee or 45° wye/lateral)" : "tee")}. " +
                "Check this pipe type's junction routing preferences, the supported branch angle and fitting clearance. " +
                (Math.Abs(_branchDiameterMm - DiameterMm) > 0.001 ? FormattableString.Invariant($"A Ø{_branchDiameterMm:0.##} branch from a Ø{DiameterMm:0.##} main also needs a reducing tee, or a reducer covering both sizes. ") : "") +
                (_requestedBranchAngle == 45 ? "A 45° branch needs a wye/lateral family in this pipe type's junction preferences; otherwise route a 90° tee. " : "") +
                "The split, fitting, route and any existing-pipe edits will be rolled back. " + ex.Message, ex);
        }
    }

    public void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId)
    {
        var firstRun = ResolvePipe(document, PipeId); var secondRun = ResolvePipe(document, _splitId);
        CheckProperties(firstRun); CheckProperties(secondRun);
        if (firstSegment is not Pipe branchPipe) throw new InvalidOperationException("The tee branch is no longer a pipe.");
        CheckProperties(branchPipe, _branchDiameterMm);
        if (((LocationCurve)branchPipe.Location).Curve is not Line branchLine)
            throw new InvalidOperationException("The junction branch is no longer straight.");
        var actualAngle = BranchGeometry.RequestedBranchAngle(Vector(_axis), Vector(branchLine.Direction), allow45: true);
        if (actualAngle != _requestedBranchAngle)
        {
            if (_requestedBranchAngle == 45) WyeContentMemory.Record(TypeId.Value, false);
            throw new InvalidOperationException($"The created junction is {actualAngle}° but the drawn branch was {_requestedBranchAngle}°. Revit substituted a different junction family; add a {_requestedBranchAngle}° fitting to the pipe type's junction preferences or redraw the branch.");
        }
        var runs = PipeEnds(firstRun).Concat(PipeEnds(secondRun)).ToList();
        CheckOuterEnds(runs);
        var fitting = document.GetElement(fittingId) as FamilyInstance;
        var fittingEnds = fitting?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).ToList()
            ?? throw new InvalidOperationException("The created junction has no usable connectors.");
        // Find the branch's joined end by its connection: Revit has trimmed it back, away from Origin.
        var branchEnds = PipeEnds(branchPipe);
        var outlets = (from port in fittingEnds let joined = ConnectorProfiles.Joined(port, branchEnds)
                       where joined is not null select (Port: port, Joined: joined.Value)).ToList();
        if (outlets.Count != 1)
            throw new InvalidOperationException("The junction fitting is not physically joined to the branch pipe.");
        if (!BranchGeometry.RunsThrough(Mm(Origin), Mm(branchLine.GetEndPoint(0)), Vector(branchLine.Direction)))
            throw new InvalidOperationException("The junction moved the branch off its drawn centreline.");
        if (Math.Abs(_branchDiameterMm - DiameterMm) > 0.001 && !ConnectorProfiles.SameOpening(outlets[0].Joined.Port, outlets[0].Joined.End))
            throw new InvalidOperationException("Revit joined the branch to an outlet of a different size, without a reducer.");
        // The fitting's branch outlet must be collinear with the drawn branch, not
        // just connected; otherwise a 90° tee could leave a 45° pipe kinked.
        if (Math.Abs(outlets[0].Port.CoordinateSystem.BasisZ.DotProduct(branchLine.Direction)) < AlignedCosine)
            throw new InvalidOperationException($"The junction fitting's outlet is not aligned with the {_requestedBranchAngle}° branch. Add a {_requestedBranchAngle}° junction family to this pipe type's routing preferences, or route the branch at 90°.");
        if (_requestedBranchAngle == 45) WyeContentMemory.Record(TypeId.Value, true);
        var owners = new[] { PipeId, _splitId, firstSegment.Id };
        if (owners.Distinct().Count() != 3 || fittingEnds.Count != 3)
            throw new InvalidOperationException("A tee must have three distinct connected pipe owners.");
        foreach (var pipe in new[] { firstRun, secondRun })
        {
            // Both main runs must touch the tee itself; only the branch may have a reducer in between.
            var ends = PipeEnds(pipe);
            if (fittingEnds.Count(f => ends.Any(end => f.IsConnectedTo(end))) != 1)
                throw new InvalidOperationException("The tee is not physically joined to each of the two main runs.");
            // Ensure trimming did not move the runs off their original straight centreline.
            if (((LocationCurve)pipe.Location).Curve is not Line line ||
                Math.Abs(line.Direction.DotProduct(_axis)) < 1 - 1e-8 ||
                (line.GetEndPoint(0) - _start).CrossProduct(_axis).GetLength() > 1e-6)
                throw new InvalidOperationException("The tee moved an existing main run off its original centreline.");
        }
    }

    private void CheckProperties(Pipe pipe, double? diameterMm = null)
    {
        if (pipe.GetTypeId() != TypeId || pipe.ReferenceLevel?.Id != LevelId || Math.Abs(pipe.Diameter * 304.8 - (diameterMm ?? DiameterMm)) > 0.001 ||
            pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() != SystemTypeId)
            throw new InvalidOperationException("The source type, diameter, level or system changed. Cancel and select it again.");
    }
    private void CheckOuterEnds(IReadOnlyList<Connector> ends)
    {
        foreach (var saved in _outerEnds)
        {
            var matches = ends.Where(end => Near(end.Origin, saved.Origin)).ToList();
            if (matches.Count != 1 || !Neighbors(matches[0]).ToHashSet().SetEquals(saved.Neighbors))
                throw new InvalidOperationException("An original outer pipe endpoint or its physical neighbors changed. The operation cannot preserve the main run safely.");
        }
    }
    private static Pipe ResolvePipe(Document document, ElementId id) =>
        document.GetElement(id) is Pipe { Location: LocationCurve location } pipe && location.Curve is Line &&
        !pipe.Pinned && pipe.GroupId == ElementId.InvalidElementId ? pipe :
            throw new InvalidOperationException("A selected/split pipe is missing, pinned, grouped or no longer straight.");
    private static List<Connector> PipeEnds(Pipe pipe)
    {
        var connectors = pipe.ConnectorManager.Connectors.Cast<Connector>().ToList();
        if (connectors.Count != 2 || connectors.Any(c => c.ConnectorType != ConnectorType.End))
            throw new ArgumentException("Use a straight pipe with exactly two end connectors and no existing intermediate tap connectors.");
        return connectors;
    }
    private static Connector FreeAt(MEPCurve pipe, XYZ point) => pipe.ConnectorManager.Connectors.Cast<Connector>()
        .FirstOrDefault(c => c.ConnectorType == ConnectorType.End && !c.IsConnected && Near(c.Origin, point))
        ?? throw new InvalidOperationException("Could not find a free pipe end exactly at the tee position.");
    private static IReadOnlyList<Peer> Neighbors(Connector connector) => connector.AllRefs.Cast<Connector>()
        .Where(other => other.ConnectorType == ConnectorType.End && other.Owner.Id != connector.Owner.Id && connector.IsConnectedTo(other))
        .Select(other => new Peer(other.Owner.Id, other.Id)).Distinct().ToList();
    private static bool Near(XYZ a, XYZ b) => a.DistanceTo(b) <= 1e-6;
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint Vector(XYZ p) => new(p.X, p.Y, p.Z);
    private sealed class StraightPipeFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => element is Pipe { Location: LocationCurve location } && location.Curve is Line;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
