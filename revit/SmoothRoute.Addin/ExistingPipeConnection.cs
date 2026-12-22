using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Store identity and geometry, not live connectors, across picking/regeneration.
internal sealed record ExistingPipeConnection(ElementId PipeId, int ConnectorId, XYZ Origin,
    XYZ OutwardDirection, ElementId TypeId, ElementId SystemTypeId, ElementId LevelId,
    double DiameterMm, double ElevationMm, int OtherEndId, XYZ OtherEndOrigin,
    IReadOnlyList<ElementId> OtherEndNeighborIds, FittingGroupContent Unions, FittingGroupContent Elbows) : IRouteSource, IExtendableRun
{
    public ElementId SourceId => PipeId;
    public bool IsConduit => false;
    public bool IsPipe => true;
    public double WidthMm => 400;
    public double HeightMm => 200;
    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment) { }
    public OpenEndSizing Sizing { get; } = new(RouteSizeSpec.Round(DiameterMm));
    // Captured by Join: how the first segment leaves this end and its size there. A turn that needs a
    // separate reducer (RouteBuilder) starts with a segment of this pipe's own size.
    private StartFittingKind _joinKind;
    private double _joinDiameterMm;
    private bool JoinChangesSize => Math.Abs(_joinDiameterMm - DiameterMm) > 0.001;
    public void VerifySegment(MEPCurve segment)
    {
        if (!Sizing.RequiresTransition) return;
        if (segment is not Pipe pipe) throw new InvalidOperationException("A pipe route segment was lost.");
        VerifyPipeSize(pipe, _joinDiameterMm);
    }
    public XYZ? DraftOutward => OutwardDirection;
    public XYZ? PerpendicularAxis => null;
    public bool Allows45Branch => false;
    public string Label => $"Open end of pipe {PipeId}";
    public string CommitDescription => $"Connect to pipe {PipeId}: a first segment that continues straight on lengthens this pipe itself (no fitting), " +
        "a first segment that turns uses an elbow. The source may be trimmed.";
    // Shown in the HUD before the first click: says which fitting this type cannot supply, so
    // the user knows before drawing instead of losing the transaction to "failed to insert union".
    public string ContentHint => FinishContentAdvisor.DescribePipeSource(Elbows);
    public void Validate(Document document) => ResolveFreeEnd(document);
    // Straight or turned, any size: only a reversal into the pipe is refused.
    public void ValidateDirection(XYZ nextPoint) => _ = FittingFor(nextPoint);
    public static ExistingPipeConnection Pick(UIDocument uiDocument, Reference? picked = null)
    {
        if (uiDocument.ActiveView is View3D { IsPerspective: true })
            throw new ArgumentException("Use a floor plan, section or orthographic 3D view to select the pipe end.");
        var reference = picked ?? uiDocument.Selection.PickObject(ObjectType.Element, new PipeFilter(),
            "Select an existing straight pipe near the OPEN end to extend. Esc cancels. No tees or linked pipes.");
        var document = uiDocument.Document;
        var pipe = (Pipe)document.GetElement(reference.ElementId);
        if (pipe.Pinned || pipe.GroupId != ElementId.InvalidElementId)
            throw new ArgumentException("The source pipe is pinned or in a group. Choose an editable, ungrouped pipe.");

        // Compare in the view plane: plan-view pick Z is not a reliable model elevation.
        double PickDistance(Connector connector)
        {
            var delta = connector.Origin - reference.GlobalPoint;
            var x = delta.DotProduct(uiDocument.ActiveView.RightDirection);
            var y = delta.DotProduct(uiDocument.ActiveView.UpDirection);
            return Math.Sqrt(x * x + y * y);
        }
        var ends = pipe.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).OrderBy(PickDistance).ToList();
        if (ends.Count != 2)
            throw new ArgumentException("Choose a straight pipe with exactly two end connectors.");
        if (Math.Abs(PickDistance(ends[0]) - PickDistance(ends[1])) < 1.0 / 304.8)
            throw new ArgumentException("The pick is ambiguous. Click closer to the open end, not the midpoint. For a vertical pipe, use a section or orthographic 3D view.");
        var end = ends[0];
        // Never silently switch to the other end if the user selected an occupied end.
        if (end.IsConnected)
            throw new ArgumentException("The selected pipe end is already connected. Pick near a free end. Mid-pipe tees are not supported.");
        if (end.Domain != Domain.DomainPiping || end.Shape != ConnectorProfileType.Round)
            throw new ArgumentException("Only round piping connectors are supported for this connection mode.");

        var systemId = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()
            ?? ElementId.InvalidElementId;
        if (document.GetElement(systemId) is not PipingSystemType)
            throw new ArgumentException("Assign a piping system type to the source pipe before extending it.");
        var level = pipe.ReferenceLevel;
        if (level is null)
            throw new ArgumentException("The source pipe needs a valid reference level.");
        return new ExistingPipeConnection(pipe.Id, end.Id, end.Origin, end.CoordinateSystem.BasisZ,
            pipe.GetTypeId(), systemId, level.Id,
            UnitUtils.ConvertFromInternalUnits(pipe.Diameter, UnitTypeId.Millimeters),
            UnitUtils.ConvertFromInternalUnits(end.Origin.Z - level.ProjectElevation, UnitTypeId.Millimeters),
            ends[1].Id, ends[1].Origin, PhysicalNeighbors(ends[1]),
            FittingContentReader.Read(document, pipe.GetTypeId(), RoutingPreferenceRuleGroupType.Unions),
            FittingContentReader.Read(document, pipe.GetTypeId(), RoutingPreferenceRuleGroupType.Elbows));
    }

    public Connector ResolveFreeEnd(Document document)
    {
        if (document.GetElement(PipeId) is not Pipe pipe || pipe.Pinned || pipe.GroupId != ElementId.InvalidElementId)
            throw new InvalidOperationException("The selected source pipe is no longer editable.");
        if (pipe.GetTypeId() != TypeId ||
            Math.Abs(UnitUtils.ConvertFromInternalUnits(pipe.Diameter, UnitTypeId.Millimeters) - DiameterMm) > 0.001 ||
            pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() != SystemTypeId)
            throw new InvalidOperationException("The source pipe type, system or size changed. Select it again.");
        var connector = pipe.ConnectorManager.Lookup(ConnectorId);
        if (connector is null || connector.ConnectorType != ConnectorType.End || connector.IsConnected ||
            connector.Origin.DistanceTo(Origin) > 1e-6 ||
            connector.CoordinateSystem.BasisZ.DotProduct(OutwardDirection) < 1 - 1e-8)
            throw new InvalidOperationException("The source connector moved or is no longer open. Cancel and select it again.");
        return connector;
    }

    // A first segment that continues along the pipe is a lengthening, not a connection.
    public bool ContinuesStraight(XYZ nextPoint) => FittingFor(nextPoint) == StartFittingKind.Union;

    public StartFittingKind FittingFor(XYZ nextPoint) => RouteGeometry.ClassifyStartConnection(
        new RoutePoint(OutwardDirection.X, OutwardDirection.Y, OutwardDirection.Z),
        new RoutePoint(nextPoint.X - Origin.X, nextPoint.Y - Origin.Y, nextPoint.Z - Origin.Z));

    // Lengthen this pipe to `newEnd` along its own axis. No union, elbow, coupling, extra segment
    // or new connection is created: the element itself simply becomes longer, which is what a
    // straight route out of an open end actually means. `minimumMm` is Revit's short-curve floor.
    public void ExtendTo(Document document, XYZ newEnd, double minimumMm)
    {
        Validate(document);
        var pipe = ResolvePipe(document);
        var line = (Line)((LocationCurve)pipe.Location).Curve;
        var staysPut = line.GetEndPoint(0).DistanceTo(OtherEndOrigin) <= 1e-6 ? line.GetEndPoint(0) : line.GetEndPoint(1);
        RunExtension.Validate(Mm(staysPut), Mm(Origin), Mm(newEnd), minimumMm);
        // Keep the curve's own endpoint order: some pipe content derives flow direction from it,
        // and reversing the ends would flip the element for no reason.
        var p0 = line.GetEndPoint(0);
        var p1 = line.GetEndPoint(1);
        var openIsP0 = p0.DistanceTo(Origin) <= 1e-6;
        if (openIsP0 == (p1.DistanceTo(Origin) <= 1e-6))
            throw new InvalidOperationException("The picked pipe end moved. Cancel and select it again.");
        ((LocationCurve)pipe.Location).Curve = Line.CreateBound(openIsP0 ? newEnd : p0, openIsP0 ? p1 : newEnd);
        document.Regenerate();
        VerifyExtended(document, newEnd);
    }

    // The opposite end, its neighbours and the run's properties must survive the lengthening.
    private void VerifyExtended(Document document, XYZ newEnd)
    {
        var pipe = ResolvePipe(document);
        if (((LocationCurve)pipe.Location).Curve is not Line line)
            throw new InvalidOperationException("The pipe is no longer straight after being lengthened.");
        var p0 = line.GetEndPoint(0);
        var p1 = line.GetEndPoint(1);
        var p0Stays = p0.DistanceTo(OtherEndOrigin) <= 1e-6;
        var staysPut = p0Stays ? p0 : p1;
        var moved = p0Stays ? p1 : p0;
        if (staysPut.DistanceTo(OtherEndOrigin) > 1e-6)
            throw new InvalidOperationException("The opposite end of the pipe moved. The lengthening was rolled back.");
        if (moved.DistanceTo(newEnd) > 1e-6)
            throw new InvalidOperationException("The pipe did not end where the route asked. The lengthening was rolled back.");
        if (!RunExtension.SameAxis(Mm(OtherEndOrigin), Mm(Origin), Mm(staysPut), Mm(moved)))
            throw new InvalidOperationException("The pipe axis changed, so this is no longer the same run. The lengthening was rolled back.");
        var far = pipe.ConnectorManager.Lookup(OtherEndId)
            ?? throw new InvalidOperationException("The opposite end connector was lost. The lengthening was rolled back.");
        var peers = far.AllRefs.Cast<Connector>()
            .Where(other => other.ConnectorType == ConnectorType.End && other.Owner.Id != far.Owner.Id && far.IsConnectedTo(other))
            .Select(other => other.Owner.Id).Distinct().ToHashSet();
        if (!peers.SetEquals(OtherEndNeighborIds))
            throw new InvalidOperationException("Something connected to the opposite end changed. The lengthening was rolled back.");
        var movedConnector = pipe.ConnectorManager.Connectors.Cast<Connector>()
            .FirstOrDefault(c => c.ConnectorType == ConnectorType.End && c.Origin.DistanceTo(moved) <= 1e-6);
        if (movedConnector is not null && movedConnector.IsConnected)
            throw new InvalidOperationException("The new pipe end landed on another connector and was joined. The lengthening was rolled back.");
    }

    private Pipe ResolvePipe(Document document)
    {
        if (document.GetElement(PipeId) is not Pipe pipe || pipe.Location is not LocationCurve { Curve: Line })
            throw new InvalidOperationException("The selected source pipe is missing or no longer straight.");
        if (pipe.Pinned || pipe.GroupId != ElementId.InvalidElementId)
            throw new InvalidOperationException("The source pipe is pinned or grouped. Unpin it and try again.");
        return pipe;
    }

    private static RoutePoint Mm(XYZ point) => new(point.X * 304.8, point.Y * 304.8, point.Z * 304.8);

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        var kind = _joinKind = FittingFor(nextPoint);
        _joinDiameterMm = firstSegment.Diameter * 304.8;
        var straightReducer = kind == StartFittingKind.Union && JoinChangesSize;
        if (!straightReducer && FinishContentAdvisor.MissingSourceFitting(kind, "pipe", Unions, Elbows) is { } missing)
            throw new InvalidOperationException(missing);
        try
        {
            var source = ResolveFreeEnd(document);
            var target = firstSegment.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End && !c.IsConnected)
                .OrderBy(c => c.Origin.DistanceTo(Origin)).FirstOrDefault()
                ?? throw new InvalidOperationException("The new route has no free start connector.");
            if (target.Origin.DistanceTo(Origin) > 1e-6)
                throw new InvalidOperationException("The new route no longer starts at the selected connector.");
            var fitting = straightReducer
                ? document.Create.NewTransitionFitting(source, target)
                : kind == StartFittingKind.Union
                    ? document.Create.NewUnionFitting(source, target)
                    : document.Create.NewElbowFitting(source, target);
            document.Regenerate();
            if (fitting is null)
                throw new InvalidOperationException("Revit did not return a connection fitting.");
            VerifyConnection(document, firstSegment, fitting.Id);
            return fitting.Id;
        }
        catch (Exception ex)
        {
            if (straightReducer)
                throw new InvalidOperationException("Could not connect the pipe reducer. Check the transition family, sizes and straight clearance. " + ex.Message, ex);
            // The rule group is present (the pre-flight above would have stopped otherwise), so
            // name what else is left: size coverage, alignment or room. Revit only says
            // "failed to insert union", which sent everyone to the same dead end.
            var need = kind == StartFittingKind.Union ? "union" : "elbow";
            var group = kind == StartFittingKind.Union ? Unions : Elbows;
            var names = group.Names.Count > 0 ? $" ({string.Join(", ", group.Names.Distinct().Take(4))})" : "";
            var detail = group.HasRules
                ? FormattableString.Invariant($"This type does have {group.Rules} {need} rule(s){names}, so the rule is not the problem: the {need} family most likely has no {DiameterMm:0.##} mm size, the two connectors are not exactly aligned, or there is no room for the fitting. ")
                : string.Empty;
            if (JoinChangesSize)
                detail += FormattableString.Invariant($"Turning from Ø{DiameterMm:0.##} to Ø{_joinDiameterMm:0.##} also needs a reducing elbow, or a reducer covering both sizes. ");
            throw new InvalidOperationException("Could not connect to the existing pipe. " + detail +
                "The complete route and any source-pipe changes will be rolled back. " + ex.Message, ex);
        }
    }

    public void VerifyConnection(Document document, MEPCurve firstSegment, ElementId fittingId)
    {
        // IsConnected alone is insufficient: verify this fitting physically joins both owners.
        var fitting = document.GetElement(fittingId) as FamilyInstance;
        var fittingEnds = fitting?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).ToList()
            ?? throw new InvalidOperationException("Revit did not retain a usable connection fitting.");
        var sourcePipe = (Pipe)document.GetElement(PipeId);
        var untouchedEnd = sourcePipe.ConnectorManager.Lookup(OtherEndId);
        if (untouchedEnd is null || untouchedEnd.Origin.DistanceTo(OtherEndOrigin) > 1e-6 ||
            !PhysicalNeighbors(untouchedEnd).ToHashSet().SetEquals(OtherEndNeighborIds))
            throw new InvalidOperationException("The source pipe's opposite end moved or its existing connections changed. All changes will be rolled back.");
        var sourceEnds = sourcePipe.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();
        var routeEnds = firstSegment.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (JoinChangesSize && _joinKind == StartFittingKind.Elbow)
        {
            // A reducing elbow, or an elbow plus the reducer Revit added on either side of it.
            VerifyPipeSize(sourcePipe, DiameterMm);
            VerifySegment(firstSegment);
            var main = (Line)((LocationCurve)sourcePipe.Location).Curve;
            var route = (Line)((LocationCurve)firstSegment.Location).Curve;
            if (Math.Abs(main.Direction.DotProduct(OutwardDirection)) < 1 - 1e-8 ||
                (main.GetEndPoint(0) - Origin).CrossProduct(OutwardDirection).GetLength() > 1e-6 ||
                !BranchGeometry.RunsThrough(Mm(Origin), Mm(route.GetEndPoint(0)), new RoutePoint(route.Direction.X, route.Direction.Y, route.Direction.Z)))
                throw new InvalidOperationException("The elbow or its reducer moved a pipe off its centreline.");
            foreach (var ends in new[] { sourceEnds, routeEnds })
            {
                var joints = fittingEnds.Select(port => ConnectorProfiles.Joined(port, ends)).Where(joint => joint is not null).ToList();
                if (fittingEnds.Count != 2 || joints.Count != 1 || !ConnectorProfiles.SameOpening(joints[0]!.Value.Port, joints[0]!.Value.End))
                    throw new InvalidOperationException("The elbow must join both pipes at their own sizes, directly or through one reducer.");
            }
            return;
        }
        if (JoinChangesSize)
        {
            VerifyPipeSize(sourcePipe, DiameterMm);
            VerifySegment(firstSegment);
            var main = (Line)((LocationCurve)sourcePipe.Location).Curve;
            var route = (Line)((LocationCurve)firstSegment.Location).Curve;
            if (Math.Abs(main.Direction.DotProduct(OutwardDirection)) < 1 - 1e-8 ||
                route.Direction.DotProduct(OutwardDirection) < 1 - 1e-8 ||
                (route.GetEndPoint(0) - Origin).CrossProduct(OutwardDirection).GetLength() > 1e-6)
                throw new InvalidOperationException("The reducer moved a pipe off the selected centreline.");
            var pairs = (from port in fittingEnds from end in sourceEnds.Concat(routeEnds)
                         where port.IsConnectedTo(end) select (Port: port, End: end)).ToList();
            if (fittingEnds.Count != 2 || pairs.Count != 2 || pairs[0].Port.Id == pairs[1].Port.Id ||
                pairs.Any(pair => !ConnectorProfiles.SameOpening(pair.Port, pair.End)))
                throw new InvalidOperationException("The reducer must physically match both pipe openings.");
        }
        if (!fittingEnds.Any(f => sourceEnds.Any(s => f.IsConnectedTo(s))) ||
            !fittingEnds.Any(f => routeEnds.Any(r => f.IsConnectedTo(r))))
            throw new InvalidOperationException("The fitting is not physically connected to both the source pipe and the new route. All changes will be rolled back.");
    }

    private void VerifyPipeSize(Pipe pipe, double expectedMm)
    {
        if (pipe.GetTypeId() != TypeId || pipe.ReferenceLevel?.Id != LevelId ||
            pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() != SystemTypeId ||
            Math.Abs(pipe.Diameter * 304.8 - expectedMm) > 0.001)
            throw new InvalidOperationException("The reducer changed a pipe's type, system, level or diameter.");
    }

    private static IReadOnlyList<ElementId> PhysicalNeighbors(Connector connector) => connector.AllRefs.Cast<Connector>()
        .Where(other => other.ConnectorType == ConnectorType.End && other.Owner.Id != connector.Owner.Id && connector.IsConnectedTo(other))
        .Select(other => other.Owner.Id).Distinct().ToList();

    private sealed class PipeFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => element is Pipe { Location: LocationCurve location } && location.Curve is Line;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
