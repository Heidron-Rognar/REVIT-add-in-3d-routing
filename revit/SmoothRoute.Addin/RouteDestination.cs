using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

internal enum DestinationKind { OpenEnd, Tee, DuctTakeoff, PipeTap, FamilyConnector }

// Identity/geometry snapshot only. Pick and preview never transact. All fitting work is
// performed by RouteBuilder inside its one rollback boundary, including a true duct takeoff.
internal sealed class RouteDestination
{
    private sealed record Peer(ElementId OwnerId, int PortId);
    private sealed record TapState(XYZ Point, IReadOnlyList<Peer> Peers);
    private sealed record Profile(ConnectorProfileType Shape, double A, double B);
    private sealed record EndState(int Id, XYZ Point, XYZ Width, XYZ Outward, IReadOnlyList<Peer> Peers);
    private readonly EndState[] _ends;
    private readonly TapState[] _taps;
    private readonly ElementId _typeId, _systemId, _levelId;
    private readonly bool _pipe, _conduit;
    private readonly ConduitConnection? _conduitConnection;
    private readonly PipeTapConnection? _pipeTapConnection;
    private readonly FamilyConnectorDestination? _familyConnection;
    public bool IsFamilyConnector => _familyConnection is not null;
    private readonly ConnectorProfileType _shape;
    private readonly double _width, _height, _diameter;
    private readonly int _endId;
    private readonly XYZ _widthAxis, _outward;
    private readonly Dictionary<ElementId, Profile> _routeProfiles = new();
    private readonly Dictionary<ElementId, XYZ> _routeWidths = new();
    private readonly Dictionary<ElementId, (XYZ Direction, XYZ Start)> _routeLines = new();
    private ElementId _splitId = ElementId.InvalidElementId;
    private SizeTransitionPlan _sizeTransition = SizeTransitionPlan.None(RouteSizeSpec.Round(1), RouteSizeSpec.Round(1));
    public ElementId TargetId { get; }
    public XYZ Point { get; }
    public XYZ MainStart { get; }
    public XYZ MainEnd { get; }
    public DestinationKind Kind { get; }
    public XYZ Outward => _outward;
    public bool HasElbowRule { get; }
    public bool HasUnionRule { get; }
    public bool HasJunctionRule { get; }
    public DuctTerminalFrame? TerminalFrame => _shape == ConnectorProfileType.Rectangular
        ? new DuctTerminalFrame(true, Kind is not (DestinationKind.OpenEnd or DestinationKind.FamilyConnector),
            // Frame checks compare the route-facing openings. The original
            // target dimensions are still verified on the far side of a transition.
            _sizeTransition.Required ? _sizeTransition.RouteSize.WidthMm : _width * 304.8,
            _sizeTransition.Required ? _sizeTransition.RouteSize.HeightMm : _height * 304.8,
            new RoutePoint(_outward.X, _outward.Y, _outward.Z),
            new RoutePoint(_widthAxis.X, _widthAxis.Y, _widthAxis.Z))
        : null;
    // Pre-flight line for the hovered finish: whether the destination type is configured
    // with the routing rule the join needs. Never blocks anything; empty means no claim.
    public string ContentHint { get; }
    public bool ContentMissing { get; }
    public string SizeTransitionMessage => _sizeTransition.Required ? _sizeTransition.Message : string.Empty;
    public string Label => _familyConnection?.Label ?? BaseLabel + TransitionHint + (ContentHint.Length == 0 ? string.Empty : "\n" + ContentHint);
    private string TransitionHint => _sizeTransition.Required ? "\n" + _sizeTransition.Message : string.Empty;
    private string BaseLabel => $"FINISH → {(_conduit ? "CONDUIT" : _pipe ? "PIPE" : "DUCT")} {TargetId} · " + (Kind switch
    {
        DestinationKind.OpenEnd => _sizeTransition.Required ? "OPEN END (transition/reducer)" : "OPEN END (union / elbow)",
        DestinationKind.PipeTap => "PIPE TAP (routing preference · main not split)",
        DestinationKind.Tee => _conduit ? (_sizeTransition.Required ? "SPLIT + TEE (reducer · experimental)" : "SPLIT + TEE (experimental conduit)") : (_sizeTransition.Required ? "SPLIT + TEE (reducer/transition)" : "SPLIT + TEE"),
        _ => "TAKEOFF (main not split)"
    });

    private RouteDestination(MEPCurve main, List<Connector> ends, XYZ point, DestinationKind kind, Connector? selected, double branchDiameterMm)
    {
        TargetId = main.Id; Point = point; Kind = kind; _pipe = main is Pipe; _conduit = main is Conduit;
        if (_conduit) _conduitConnection = ConduitConnection.Capture(main.Document, main.Id, point, kind == DestinationKind.Tee, terminal: true, routeDiameterMm: branchDiameterMm);
        if (kind == DestinationKind.PipeTap)
            _pipeTapConnection = PipeTapConnection.Capture(main.Document, main.Id, point, branchDiameterMm, terminal: true);
        var line = (Line)((LocationCurve)main.Location).Curve;
        MainStart = line.GetEndPoint(0); MainEnd = line.GetEndPoint(1);
        _typeId = main.GetTypeId(); _systemId = SystemId(main); _levelId = main.ReferenceLevel.Id;
        // Only native pipe rule groups are certain enough to warn about; ducts/conduits
        // may resolve a finish through content we cannot name, so they stay silent.
        var need = Kind == DestinationKind.OpenEnd ? FinishNeed.EndJoin : FinishNeed.InteriorBranch;
        var unions = FittingContentReader.Read(main.Document, _typeId, RoutingPreferenceRuleGroupType.Unions);
        var elbows = FittingContentReader.Read(main.Document, _typeId, RoutingPreferenceRuleGroupType.Elbows);
        var junctions = FittingContentReader.Read(main.Document, _typeId, RoutingPreferenceRuleGroupType.Junctions);
        if (_conduit && SuggestionContent.ReadConduitCapabilities(main.Document, _typeId) is { } conduitCap)
        {
            HasElbowRule = conduitCap.HasBend;
            HasUnionRule = conduitCap.HasUnion;
            HasJunctionRule = conduitCap.HasTee;
        }
        else
        {
            HasElbowRule = !elbows.Known || elbows.HasRules;
            HasUnionRule = !unions.Known || unions.HasRules;
            HasJunctionRule = (!junctions.Known || junctions.HasRules) &&
                (Kind != DestinationKind.PipeTap || SuggestionContent.DescribeTapStart(main.Document, main.Id).Length == 0);
        }
        ContentHint = FinishContentAdvisor.Describe(need, unions, elbows, junctions, strict: _pipe);
        ContentMissing = FinishContentAdvisor.KnownMissing(need, unions, elbows, junctions, strict: _pipe);
        var profile = selected ?? ends[0]; _shape = profile.Shape;
        _diameter = _shape == ConnectorProfileType.Round ? profile.Radius * 2 : 0;
        _width = _shape == ConnectorProfileType.Rectangular ? profile.Width : 0;
        _height = _shape == ConnectorProfileType.Rectangular ? profile.Height : 0;
        _widthAxis = profile.CoordinateSystem.BasisX;
        _outward = selected?.CoordinateSystem.BasisZ ?? line.Direction;
        _endId = selected?.Id ?? -1;
        _taps = Taps(main).Select(c => new TapState(c.Origin, Peers(c))).ToArray();
        _ends = ends.Select(c => new EndState(c.Id, c.Origin, c.CoordinateSystem.BasisX, c.CoordinateSystem.BasisZ, Peers(c))).ToArray();
    }

    private RouteDestination(FamilyConnectorDestination family, RouteOptions options)
    {
        _familyConnection = family; Kind = DestinationKind.FamilyConnector;
        TargetId = family.OwnerId; Point = MainStart = family.Point; MainEnd = Point + family.Outward * 0.5;
        _pipe = options.IsPipe; _conduit = options.IsConduit;
        _shape = family.Shape; _diameter = family.Diameter; _width = family.Width; _height = family.Height;
        _widthAxis = family.RouteWidthAxis; _outward = family.Outward;
        _typeId = _levelId = ElementId.InvalidElementId; _systemId = options.SystemTypeId;
        HasElbowRule = HasUnionRule = HasJunctionRule = true;
        ContentHint = string.Empty; ContentMissing = false;
        _ends = Array.Empty<EndState>(); _taps = Array.Empty<TapState>(); _endId = -1;
    }
    public static RouteDestination PickFamily(UIDocument ui, RouteOptions options, XYZ previous, ElementId? sourceId) =>
        new(FamilyConnectorDestination.Pick(ui, options, previous, sourceId), options);

    public static RouteDestination Pick(UIDocument uiDocument, RouteOptions options, XYZ anchor, bool takeoff, ElementId? sourceId)
    {
        var reference = uiDocument.Selection.PickObject(ObjectType.Element, new TargetFilter(options.IsPipe, options.IsConduit, sourceId),
            takeoff ? "Pick a straight DUCT near the perpendicular finish. True takeoff, not a split tee. Esc keeps the draft."
                : "Pick near an OPEN pipe/duct/conduit end, or inside a straight run for a 90° branch. Pipes use their main type's Tee/Tap preference. Esc keeps the draft.");
        return Capture(uiDocument, options, anchor, reference.ElementId, reference.GlobalPoint, takeoff, sourceId);
    }

    // Shared by native picking and nearby guides. Explicit endpoint hints use exact world
    // identity, not a pixel heuristic; all the original profile/system/snapshot guards remain.
    public static RouteDestination Capture(UIDocument uiDocument, RouteOptions options, XYZ anchor,
        ElementId targetId, XYZ pickedPoint, bool takeoff, ElementId? sourceId, bool? endpoint = null)
    {
        if (sourceId is not null && targetId == sourceId) throw new ArgumentException("Choose a destination other than the route's source element.");
        var main = Resolve(uiDocument.Document, targetId);
        var ends = Ends(main, takeoff || main is Pipe);
        if (main.ReferenceLevel is null || (main is not Conduit && SystemId(main) != options.SystemTypeId))
            throw new ArgumentException("The destination must have a reference level and the same system type as your route. Route settings are not changed automatically.");
        if (ends.Any(c => c.Shape is not (ConnectorProfileType.Round or ConnectorProfileType.Rectangular)))
            throw new ArgumentException("Only round pipe and round/rectangular duct destinations are supported.");
        var view = uiDocument.ActiveView;
        var uiView = uiDocument.GetOpenUIViews().First(v => v.ViewId == view.Id);
        var rect = uiView.GetWindowRectangle(); var corners = uiView.GetZoomCorners();
        // Pixel tolerance is converted on both screen axes; no hidden depth/nearest-element search.
        var span = corners[1] - corners[0];
        var unitsPerPixel = Math.Max(Math.Abs(span.DotProduct(view.RightDirection)) / Math.Max(1, rect.Right - rect.Left),
            Math.Abs(span.DotProduct(view.UpDirection)) / Math.Max(1, rect.Bottom - rect.Top));
        double ViewDistance(XYZ a, XYZ b)
        {
            var d = a - b; return Math.Sqrt(Math.Pow(d.DotProduct(view.RightDirection), 2) + Math.Pow(d.DotProduct(view.UpDirection), 2));
        }
        var ordered = ends.OrderBy(c => ViewDistance(c.Origin, pickedPoint)).ToList();
        Connector? selected = null;
        if (!takeoff && endpoint == true)
        {
            selected = ends.SingleOrDefault(c => Near(c.Origin, pickedPoint))
                ?? throw new ArgumentException("The highlighted endpoint moved. Hover again before accepting its snap.");
            if (selected.IsConnected) throw new ArgumentException("This endpoint is occupied. No fitting replacement is supported.");
        }
        else if (!takeoff && endpoint is null && ViewDistance(ordered[0].Origin, pickedPoint) <= unitsPerPixel * 18)
        {
            if (Math.Abs(ViewDistance(ordered[0].Origin, pickedPoint) - ViewDistance(ordered[1].Origin, pickedPoint)) < unitsPerPixel * 2)
                throw new ArgumentException("Destination ends overlap in this view. Orbit and pick again.");
            selected = ordered[0];
            if (selected.IsConnected) throw new ArgumentException("The picked destination end is occupied. No fitting replacement is performed.");
        }
        XYZ point;
        var kind = selected is not null ? DestinationKind.OpenEnd : takeoff ? DestinationKind.DuctTakeoff
            : main is Pipe pipe && PipeJunctionPreference.UsesTap(pipe) ? DestinationKind.PipeTap : DestinationKind.Tee;
        if (selected is not null) point = selected.Origin;
        else
        {
            if (takeoff && main is not Duct) throw new ArgumentException("Takeoff requires a duct destination.");
            var profile = ends[0];
            var size = profile.Shape == ConnectorProfileType.Round ? profile.Radius * 2 : Math.Max(profile.Width, profile.Height);
            var clearance = Math.Max(100, Math.Max(size * 304.8 * 2, uiDocument.Document.Application.ShortCurveTolerance * 304.8 * 1.01));
            var line = (Line)((LocationCurve)main.Location).Curve;
            var picked = BranchGeometry.ProjectPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(pickedPoint),
                V(view.RightDirection), V(view.UpDirection), clearance);
            var axis = line.Direction;
            var visibleFraction = Math.Sqrt(Math.Pow(axis.DotProduct(view.RightDirection), 2) + Math.Pow(axis.DotProduct(view.UpDirection), 2));
            var foot = DestinationGeometry.PerpendicularFoot(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(anchor), picked,
                clearance, Math.Max(1, unitsPerPixel * 24 * 304.8 / visibleFraction));
            point = new XYZ(foot.X / 304.8, foot.Y / 304.8, foot.Z / 304.8);
        }
        if (takeoff)
        {
            var profile = ends[0];
            var clearance = Math.Max(100 / 304.8, 2 * (profile.Shape == ConnectorProfileType.Round ? profile.Radius * 2 : Math.Max(profile.Width, profile.Height)));
            if (Taps(main).Any(c => c.Origin.DistanceTo(point) < clearance))
                throw new ArgumentException("The finish is too close to an existing takeoff. Move the last route point along the main and pick again.");
        }
        var result = new RouteDestination(main, ends, point, kind, selected, options.DiameterMm);
        result.ValidateRouteOptions(uiDocument.Document, options);
        result.Validate(uiDocument.Document, anchor);
        return result;
    }

    public void ValidateRouteOptions(Document document, RouteOptions options)
    {
        if (_familyConnection is { } family) { family.ValidateRouteOptions(document, options); return; }
        if (_pipe != options.IsPipe || _conduit != options.IsConduit)
            throw new ArgumentException("The route and destination must be the same category (pipe, duct or conduit).");
        _sizeTransition = SizeTransitionPlan.None(RouteSize(), RouteSize());
        if (_conduit)
        {
            if (Kind == DestinationKind.DuctTakeoff || document.GetElement(options.TypeId) is not ConduitType || _conduitConnection is null)
                throw new ArgumentException("Conduit finish snaps require a conduit type; duct takeoffs do not apply.");
            var route = RouteSizeSpec.Round(options.DiameterMm);
            var target = RouteSizeSpec.Round(_conduitConnection.DiameterMm);
            _sizeTransition = SizeTransition.Plan(false, true, route, target);
            if (_sizeTransition.Required && !_sizeTransition.Supported)
                throw new ArgumentException(_sizeTransition.Message);
            if (_sizeTransition.Required && Kind == DestinationKind.Tee)
                throw new ArgumentException("A reducing conduit tee is not supported. Use a same-size tee or finish at an open end with a straight reducer.");
            return;
        }
        if (Kind == DestinationKind.PipeTap)
        {
            if (document.GetElement(options.TypeId) is not PipeType || _pipeTapConnection is null)
                throw new ArgumentException("A pipe tap requires a pipe branch type.");
            PipeTapGeometry.ValidateBranchSize(_pipeTapConnection.MainDiameterMm, options.DiameterMm);
            if (Math.Abs(options.DiameterMm - _pipeTapConnection.DiameterMm) > 0.001)
                throw new ArgumentException("The snapshotted pipe tap branch diameter changed. Undo the finish snap and repick it.");
            return;
        }
        // A real takeoff may have a smaller/different-profile duct branch. End/tee joins
        // support reducer/transition fittings when sizes differ (straight end joins are required).
        var type = document.GetElement(options.TypeId) as MEPCurveType;
        if (!_pipe && (type is not DuctType ductType || ductType.Shape is not (ConnectorProfileType.Round or ConnectorProfileType.Rectangular)))
            throw new ArgumentException("Destination connections require a round or rectangular duct route.");
        if (Kind == DestinationKind.DuctTakeoff) return;

        // Never compare an inactive size field (e.g. a rectangular duct's
        // placeholder diameter) to a destination with a different profile.
        if (!_pipe && ((DuctType)type!).Shape != _shape)
            throw new ArgumentException("Duct end/tee connections require matching duct profiles (round-to-round or rectangular-to-rectangular). Use a takeoff or a profile-changing transition as a separate design step.");
        var routeSize = options.SizeFor(_shape == ConnectorProfileType.Round);
        var targetSize = RouteSize();
        _sizeTransition = SizeTransition.Plan(_pipe, false, routeSize, targetSize);
        if (!_sizeTransition.Required) return;
        if (!_sizeTransition.Supported)
            throw new ArgumentException(_sizeTransition.Message);
        if (Kind == DestinationKind.Tee)
            throw new ArgumentException("A reducing tee is not supported by this automatic finish. Use a same-size tee, or use a pipe tap / duct takeoff / straight open-end reducer where applicable.");
    }

    public void Validate(Document document, XYZ previous)
    {
        if (_familyConnection is { } family) { family.Validate(document, previous); return; }
        if (_conduitConnection is { } conduit) { conduit.Validate(document); conduit.ValidateDirection(previous); return; }
        if (_pipeTapConnection is { } tap) { tap.Validate(document); tap.ValidateDirection(previous); return; }
        if (Kind == DestinationKind.Tee && document.GetElement(TargetId) is Pipe pipe && PipeJunctionPreference.UsesTap(pipe))
            throw new InvalidOperationException("The destination Pipe Type's Tee/Tap preference changed to Tap. Undo the finish and repick it; no silent tee fallback.");
        var main = Resolve(document, TargetId); CheckMainProperties(main);
        var line = (Line)((LocationCurve)main.Location).Curve;
        if (!Near(line.GetEndPoint(0), MainStart) || !Near(line.GetEndPoint(1), MainEnd))
            throw new InvalidOperationException("The destination moved. Undo the finish snap and pick it again.");
        CheckOuter(Ends(main, Kind == DestinationKind.DuctTakeoff), false);
        CheckTaps(main, false);
        if (Kind == DestinationKind.OpenEnd)
        {
            var end = main.ConnectorManager.Lookup(_endId);
            if (end is null || end.IsConnected || !Near(end.Origin, Point))
                throw new InvalidOperationException("The snapped destination end is no longer open.");
            // The fitting's outward branch direction is opposite the route's final direction.
            var kind = _pipe ? RouteGeometry.ClassifyStartConnection(V(_outward), V(previous - Point))
                : DuctGeometry.ValidateEndDirection(V(_outward), V(previous - Point));
            if (_sizeTransition.Required && kind != StartFittingKind.Union)
                throw new ArgumentException("A size reducer/transition at an open end requires a straight approach. Align the last segment with the destination end, or match sizes.");
        }
        else BranchGeometry.ValidatePerpendicular(V(MainEnd - MainStart), V(previous - Point));
    }

    public void PrepareSegments(Document document, IReadOnlyList<MEPCurve> segments, bool hasSource)
    {
        _routeWidths.Clear(); _routeLines.Clear(); _routeProfiles.Clear();
        // A standalone rectangular route can be roll-aligned backwards from its finish.
        // A source-connected route keeps its source frame; incompatible targets fail safely.
        var tangent = _outward; var width = _widthAxis;
        for (var i = segments.Count - 1; i >= 0; i--)
        {
            var segment = segments[i]; var line = (Line)((LocationCurve)segment.Location).Curve;
            if (segment is Duct && !hasSource && _shape == ConnectorProfileType.Rectangular && Kind != DestinationKind.DuctTakeoff)
            {
                var backwards = line.Direction.Negate();
                var desired = DuctGeometry.TransportWidth(V(width), V(tangent), V(backwards));
                var end = Ends(segment, false)[0];
                var angle = DuctGeometry.RollAngle(V(end.CoordinateSystem.BasisX), desired, V(line.Direction));
                if (Math.Abs(angle) > 1e-8) ElementTransformUtils.RotateElement(document, segment.Id, line, angle);
                document.Regenerate();
                line = (Line)((LocationCurve)segment.Location).Curve;
                tangent = backwards; width = new XYZ(desired.X, desired.Y, desired.Z);
            }
            var profile = Ends(segment, false)[0];
            _routeProfiles[segment.Id] = ReadProfile(profile);
            if (profile.Shape == ConnectorProfileType.Rectangular) _routeWidths[segment.Id] = profile.CoordinateSystem.BasisX;
            _routeLines[segment.Id] = (line.Direction, line.GetEndPoint(0));
        }
    }

    public ElementId Join(Document document, MEPCurve lastSegment, XYZ previous)
    {
        if (_familyConnection is { } family) return family.Join(document, lastSegment, previous);
        if (_conduitConnection is { } conduit) return conduit.Join(document, lastSegment, previous);
        if (_pipeTapConnection is { } tap) return tap.Join(document, lastSegment, previous);
        Validate(document, previous); _splitId = ElementId.InvalidElementId;
        var main = Resolve(document, TargetId);
        var branchEnd = Ends(lastSegment, false).SingleOrDefault(c => !c.IsConnected && Near(c.Origin, Point))
            ?? throw new InvalidOperationException("The route has no free endpoint at the snapped finish.");
        FamilyInstance fitting;
        if (Kind == DestinationKind.DuctTakeoff)
            fitting = document.Create.NewTakeoffFitting(branchEnd, main);
        else if (Kind == DestinationKind.Tee)
        {
            _splitId = _pipe ? PlumbingUtils.BreakCurve(document, TargetId, Point) : MechanicalUtils.BreakCurve(document, TargetId, Point);
            if (_splitId == ElementId.InvalidElementId) throw new InvalidOperationException("Could not split the destination for a tee.");
            document.Regenerate();
            Connector Free(MEPCurve curve) => Ends(curve, false).Single(c => !c.IsConnected && Near(c.Origin, Point));
            fitting = document.Create.NewTeeFitting(Free(Resolve(document, TargetId)), Free(Resolve(document, _splitId)), Free(lastSegment));
        }
        else
        {
            var end = main.ConnectorManager.Lookup(_endId) ?? throw new InvalidOperationException("Destination port was lost.");
            var kind = _pipe ? RouteGeometry.ClassifyStartConnection(V(_outward), V(previous - Point))
                : DuctGeometry.ValidateEndDirection(V(_outward), V(previous - Point));
            if (_sizeTransition.Required)
            {
                if (kind != StartFittingKind.Union)
                    throw new InvalidOperationException("A size reducer/transition at an open end requires a straight approach.");
                fitting = document.Create.NewTransitionFitting(end, branchEnd);
            }
            else
                fitting = kind == StartFittingKind.Union
                    ? document.Create.NewUnionFitting(end, branchEnd) : document.Create.NewElbowFitting(end, branchEnd);
        }
        if (fitting is null) throw new InvalidOperationException("Revit did not return the destination fitting. Check routing preferences and loaded content.");
        document.Regenerate(); Verify(document, lastSegment, fitting.Id);
        return fitting.Id;
    }

    public void Verify(Document document, MEPCurve lastSegment, ElementId fittingId)
    {
        if (_familyConnection is { } family) { family.Verify(document, lastSegment); return; }
        if (_conduitConnection is { } conduit) { conduit.VerifyConnection(document, lastSegment, fittingId); return; }
        if (_pipeTapConnection is { } tap) { tap.VerifyConnection(document, lastSegment, fittingId); return; }
        var main = Resolve(document, TargetId); CheckMainProperties(main);
        var runs = new List<MEPCurve> { main };
        if (Kind == DestinationKind.Tee)
        {
            var split = Resolve(document, _splitId); CheckMainProperties(split); runs.Add(split);
        }
        foreach (var run in runs)
        {
            var line = (Line)((LocationCurve)run.Location).Curve;
            if (Math.Abs(line.Direction.DotProduct((MainEnd - MainStart).Normalize())) < 1 - 1e-8 ||
                (line.GetEndPoint(0) - MainStart).CrossProduct((MainEnd - MainStart).Normalize()).GetLength() > 1e-6)
                throw new InvalidOperationException("The destination main moved off its centreline.");
        }
        CheckOuter(runs.SelectMany(r => Ends(r, Kind == DestinationKind.DuctTakeoff)).ToList(), Kind == DestinationKind.OpenEnd);
        var fitting = document.GetElement(fittingId) as FamilyInstance;
        var ports = fitting?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(c => c.ConnectorType != ConnectorType.Logical).ToList()
            ?? throw new InvalidOperationException("The destination fitting was lost.");
        var owners = runs.Select(r => r.Id).Append(lastSegment.Id).ToHashSet();
        if (owners.Count != (Kind == DestinationKind.Tee ? 3 : 2) || ports.Count != owners.Count)
            throw new InvalidOperationException("The destination fitting has unexpected ports or owners.");
        foreach (var id in owners)
        {
            var curve = (MEPCurve)document.GetElement(id);
            var physical = curve.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType != ConnectorType.Logical).ToList();
            var pairs = (from p in ports from c in physical where p.IsConnectedTo(c) select (Port: p, Curve: c)).ToList();
            if (pairs.Count != 1) throw new InvalidOperationException("The finish fitting is not physically connected to every required owner.");
            var pair = pairs[0];
            if (!SameProfile(pair.Port, pair.Curve))
                throw new InvalidOperationException("A finish fitting has mismatched physical openings. Duct/run: " + ConnectorProfiles.Describe(pair.Curve) + ". Fitting: " + ConnectorProfiles.Describe(pair.Port));
            if (Kind != DestinationKind.DuctTakeoff && !_sizeTransition.Required && !MatchesMain(pair.Curve))
                throw new InvalidOperationException("A reducing finish fitting was created instead of a same-size join/tee.");
            if (_sizeTransition.Required && id == main.Id && !MatchesMain(pair.Curve))
                throw new InvalidOperationException("The destination main size changed during reducer/transition connection.");
        }
        if (Kind == DestinationKind.DuctTakeoff)
        {
            CheckTaps(main, true);
            var line = (Line)((LocationCurve)main.Location).Curve;
            if (!Near(line.GetEndPoint(0), MainStart) || !Near(line.GetEndPoint(1), MainEnd))
                throw new InvalidOperationException("The takeoff trimmed or split the destination main.");
        }
    }

    public void VerifySegments(IReadOnlyList<MEPCurve> segments)
    {
        foreach (var segment in segments)
        {
            var line = (Line)((LocationCurve)segment.Location).Curve; var expected = _routeLines[segment.Id];
            if (line.Direction.DotProduct(expected.Direction) < 1 - 1e-8 || (line.GetEndPoint(0) - expected.Start).CrossProduct(expected.Direction).GetLength() > 1e-6)
                throw new InvalidOperationException("A finish fitting changed a route segment's direction or centreline.");
            foreach (var end in Ends(segment, false))
            {
                var profile = ReadProfile(end); var saved = _routeProfiles[segment.Id];
                if (profile.Shape != saved.Shape || Math.Abs(profile.A - saved.A) > 1e-6 || Math.Abs(profile.B - saved.B) > 1e-6)
                    throw new InvalidOperationException("A finish fitting resized or changed the profile of a route segment.");
                if (_routeWidths.TryGetValue(segment.Id, out var width) && Math.Abs(end.CoordinateSystem.BasisX.DotProduct(width)) < 1 - 1e-6)
                    throw new InvalidOperationException("A finish fitting changed the rectangular route roll.");
                foreach (var peer in end.AllRefs.Cast<Connector>().Where(c => c.Owner.Id != segment.Id && c.ConnectorType != ConnectorType.Logical && end.IsConnectedTo(c)))
                    if (!SameProfile(end, peer)) throw new InvalidOperationException("A route fitting changed the physical branch opening. Run: " + ConnectorProfiles.Describe(end) + ". Peer: " + ConnectorProfiles.Describe(peer));
            }
        }
    }

    private static List<Connector> Taps(MEPCurve main) => main.ConnectorManager.Connectors.Cast<Connector>()
        .Where(c => c.ConnectorType is not (ConnectorType.End or ConnectorType.Logical)).ToList();
    private void CheckTaps(MEPCurve main, bool joined)
    {
        var taps = Taps(main);
        if (taps.Count != _taps.Length + (joined ? 1 : 0))
            throw new InvalidOperationException("Unexpected intermediate destination connectors were added or removed.");
        foreach (var saved in _taps)
        {
            var matches = taps.Where(c => Near(c.Origin, saved.Point)).ToList();
            if (matches.Count != 1 || !Peers(matches[0]).ToHashSet().SetEquals(saved.Peers))
                throw new InvalidOperationException("An existing takeoff moved or its physical neighbors changed.");
        }
    }

    private void CheckMainProperties(MEPCurve main)
    {
        if (main.GetTypeId() != _typeId || SystemId(main) != _systemId || main.ReferenceLevel?.Id != _levelId ||
            Ends(main, true).Any(c => !MatchesMain(c)))
            throw new InvalidOperationException("Destination type, system, level or dimensions changed. Undo the finish snap and repick.");
    }
    private void CheckOuter(IReadOnlyList<Connector> ends, bool joined)
    {
        foreach (var saved in _ends.Where(e => !joined || e.Id != _endId))
        {
            var found = ends.Where(c => c.ConnectorType == ConnectorType.End && Near(c.Origin, saved.Point)).ToList();
            if (found.Count != 1 || !Peers(found[0]).ToHashSet().SetEquals(saved.Peers) ||
                found[0].CoordinateSystem.BasisZ.DotProduct(saved.Outward) < 1 - 1e-8 ||
                (_shape == ConnectorProfileType.Rectangular && Math.Abs(found[0].CoordinateSystem.BasisX.DotProduct(saved.Width)) < 1 - 1e-8))
                throw new InvalidOperationException("An original destination outer end, roll or physical neighbor changed.");
        }
    }
    private RouteSizeSpec RouteSize() => _shape == ConnectorProfileType.Round
        ? RouteSizeSpec.Round(_diameter * 304.8)
        : RouteSizeSpec.Rectangular(_width * 304.8, _height * 304.8);
    private bool MatchesMain(Connector c) => c.Shape == _shape && (_shape == ConnectorProfileType.Round
        ? Math.Abs(c.Radius * 2 - _diameter) < 1e-6 : Math.Abs(c.Width - _width) < 1e-6 && Math.Abs(c.Height - _height) < 1e-6);
    private static Profile ReadProfile(Connector c) => c.Shape == ConnectorProfileType.Round
        ? new(c.Shape, c.Radius, 0) : new(c.Shape, c.Width, c.Height);
    private static bool SameProfile(Connector a, Connector b) => a.Shape == ConnectorProfileType.Rectangular
        ? ConnectorProfiles.SameOpening(a, b)
        : a.Domain == b.Domain && a.Shape == b.Shape && a.Shape == ConnectorProfileType.Round && Math.Abs(a.Radius - b.Radius) < 1e-6;
    private static ElementId SystemId(MEPCurve main) => main is Conduit ? ElementId.InvalidElementId : main.get_Parameter(main is Pipe ? BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId;
    private static List<Connector> Ends(MEPCurve curve, bool allowTakeoff)
    {
        var all = curve.ConnectorManager.Connectors.Cast<Connector>().ToList();
        var ends = all.Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2 || (!allowTakeoff && all.Count != 2)) throw new ArgumentException("Use a straight two-end run without existing intermediate taps.");
        return ends;
    }
    private static MEPCurve Resolve(Document document, ElementId id) => document.GetElement(id) is MEPCurve main && main is Pipe or Duct or Conduit &&
        main.Location is LocationCurve { Curve: Line } && !main.Pinned && main.GroupId == ElementId.InvalidElementId ? main :
        throw new InvalidOperationException("Choose an editable, unpinned, ungrouped native straight pipe/duct/conduit.");
    private static IReadOnlyList<Peer> Peers(Connector c) => c.AllRefs.Cast<Connector>().Where(p => p.ConnectorType != ConnectorType.Logical && p.Owner.Id != c.Owner.Id && c.IsConnectedTo(p))
        .Select(p => new Peer(p.Owner.Id, p.Id)).Distinct().ToList();
    private static bool Near(XYZ a, XYZ b) => a.DistanceTo(b) <= 1e-6;
    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
    private sealed class TargetFilter(bool pipe, bool conduit, ElementId? excluded) : ISelectionFilter
    {
        public bool AllowElement(Element e) => (excluded is null || e.Id != excluded) && (conduit ? e is Conduit : pipe ? e is Pipe : e is Duct) && e.Location is LocationCurve { Curve: Line };
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
