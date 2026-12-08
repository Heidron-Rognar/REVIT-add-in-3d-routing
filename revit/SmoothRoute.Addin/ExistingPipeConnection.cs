using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Store identity and geometry, not live connectors, across picking/regeneration.
internal sealed record ExistingPipeConnection(ElementId PipeId, int ConnectorId, XYZ Origin,
    XYZ OutwardDirection, ElementId TypeId, ElementId SystemTypeId, ElementId LevelId,
    double DiameterMm, double ElevationMm, int OtherEndId, XYZ OtherEndOrigin,
    IReadOnlyList<ElementId> OtherEndNeighborIds, FittingGroupContent Unions, FittingGroupContent Elbows) : IRouteSource
{
    public ElementId SourceId => PipeId;
    public bool IsConduit => false;
    public bool IsPipe => true;
    public double WidthMm => 400;
    public double HeightMm => 200;
    public void PrepareSegment(Document document, MEPCurve segment, MEPCurve? previousSegment) { }
    public void VerifySegment(MEPCurve segment) { }
    public XYZ? DraftOutward => OutwardDirection;
    public XYZ? PerpendicularAxis => null;
    public bool Allows45Branch => false;
    public string Label => $"Open end of pipe {PipeId}";
    public string CommitDescription => $"Connect to pipe {PipeId} using a union or elbow. The source may be trimmed.";
    // Shown in the HUD before the first click: says which fitting this type cannot supply, so
    // the user knows before drawing instead of losing the transaction to "failed to insert union".
    public string ContentHint => FinishContentAdvisor.DescribeSource(Unions, Elbows);
    public void Validate(Document document) => ResolveFreeEnd(document);
    public void ValidateDirection(XYZ nextPoint) => FittingFor(nextPoint);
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

    public StartFittingKind FittingFor(XYZ nextPoint) => RouteGeometry.ClassifyStartConnection(
        new RoutePoint(OutwardDirection.X, OutwardDirection.Y, OutwardDirection.Z),
        new RoutePoint(nextPoint.X - Origin.X, nextPoint.Y - Origin.Y, nextPoint.Z - Origin.Z));

    public ElementId Join(Document document, MEPCurve firstSegment, XYZ nextPoint)
    {
        // Ask the type first: Revit reports a missing union as "failed to insert union" with no
        // mention of which setting is empty, so name the group before anything is created.
        var kind = FittingFor(nextPoint);
        if (FinishContentAdvisor.MissingSourceFitting(kind, "pipe", Unions, Elbows) is { } missing)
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
            var fitting = FittingFor(nextPoint) == StartFittingKind.Union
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
            // The rule group is present (the pre-flight above would have stopped otherwise), so
            // name what else is left: size coverage, alignment or room. Revit only says
            // "failed to insert union", which sent everyone to the same dead end.
            var need = kind == StartFittingKind.Union ? "union" : "elbow";
            var group = kind == StartFittingKind.Union ? Unions : Elbows;
            var names = group.Names.Count > 0 ? $" ({string.Join(", ", group.Names.Distinct().Take(4))})" : "";
            var detail = group.HasRules
                ? FormattableString.Invariant($"This type does have {group.Rules} {need} rule(s){names}, so the rule is not the problem: the {need} family most likely has no {DiameterMm:0.##} mm size, the two connectors are not exactly aligned, or there is no room for the fitting. ")
                : string.Empty;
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
        if (!fittingEnds.Any(f => sourceEnds.Any(s => f.IsConnectedTo(s))) ||
            !fittingEnds.Any(f => routeEnds.Any(r => f.IsConnectedTo(r))))
            throw new InvalidOperationException("The fitting is not physically connected to both the source pipe and the new route. All changes will be rolled back.");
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
