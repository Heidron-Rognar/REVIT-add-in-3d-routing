using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Smart-start result: exactly one of Source/Family is set. A family pick has
// already resolved its exact free connector (and is waiting for route options);
// a curve pick is a ready IRouteSource with inherited type/system/size.
internal sealed record AutoPick(IRouteSource? Source, FamilyConnectorPick? Family);

internal static class MepSourcePicker
{
    public static IRouteSource? Pick(UIDocument uiDocument, bool branch, bool allow45 = false)
    {
        var reference = uiDocument.Selection.PickObject(ObjectType.Element, new StraightSourceFilter(), branch
            ? "Pick an interior branch position on a straight PIPE, DUCT or CONDUIT. Pipes accept a 45° wye/lateral or 90° tee first segment (Tee/Tap follows the main type preference); ducts and conduits stay 90°. No edits until Create."
            : "Pick a straight PIPE, DUCT or CONDUIT near the OPEN end to extend. No occupied fitting replacement.");
        return Pick(uiDocument, reference, branch, allow45);
    }

    // Smart start's pick, with Esc also meaning "start a standalone route". A filter that
    // allows *everything* is what makes this possible: with no eligible element under the cursor
    // the native pick refuses to cancel (Esc only clears a preselection), so the user gets stuck
    // in a pick they cannot leave. With a phantom reference Esc always cancels, and the caller
    // turns that cancel into the New route offer. Element handling is unchanged: whatever is
    // picked goes through MapAuto exactly as PickAuto does, so an ineligible element is reported
    // and cancelled rather than thrown.
    public static AutoPick? PickAutoAllowingEsc(UIDocument uiDocument)
    {
        Reference reference;
        try
        {
            reference = uiDocument.Selection.PickObject(ObjectType.Element, new AnyElementFilter(),
                "Pick near a free PIPE / DUCT / CONDUIT end to extend it, an interior point on a straight run for a 45°/90° pipe branch (90° duct/conduit), or an equipment FAMILY to start from its free connector. Esc starts a standalone New route (asked once).");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            EscRequested = true;
            return null;
        }
        return MapAuto(uiDocument, reference);
    }

    // True when the most recent PickAutoAllowingEsc ended with Esc rather than a pick. The
    // in-draft Snap finish picker never sets it.
    public static bool EscRequested { get; private set; }

    public static void ResetEscRequested() => EscRequested = false;

    // Smart start: one pick, no mode switch. The picked element decides:
    //   near a free end  -> open-end connection (union/elbow or coupling)
    //   interior of run  -> 45° wye or 90° tee branch (pipe mains; tee/tap rules unchanged)
    //   equipment family -> start from its exact free connector
    // Explicit start links remain for deterministic overrides.
    public static AutoPick? PickAuto(UIDocument uiDocument)
    {
        var reference = uiDocument.Selection.PickObject(ObjectType.Element, new AutoSourceFilter(),
            "Pick near a free PIPE / DUCT / CONDUIT end to extend it, an interior point on a straight run for a 45°/90° pipe branch (90° duct/conduit), or an equipment FAMILY to start from its free connector. Esc cancels.");
        return MapAuto(uiDocument, reference);
    }

    // Shared by both smart-start pickers so the two can never disagree about what a pick means.
    // The Esc-enabled pick lets anything through the filter (including walls and grid lines), so
    // an ineligible pick is reported and cancelled here instead of reaching Pick() and throwing.
    private static AutoPick? MapAuto(UIDocument uiDocument, Reference reference)
    {
        var element = uiDocument.Document.GetElement(reference.ElementId);
        if (!IsSmartStartEligible(element))
        {
            TaskDialog.Show("SmoothRoute 3D Routing",
                "Smart start needs a native straight pipe, duct or conduit (an open end or an interior "
                + "branch point), or an equipment/accessory family with a free connector.\n\n"
                + "Nothing was changed. Press Esc to start a standalone New route, or pick an eligible element.");
            return null;
        }
        if (element is FamilyInstance family && family.MEPModel?.ConnectorManager is not null)
            return FamilyConnectorSource.Pick(uiDocument, reference) is { } pick ? new AutoPick(null, pick) : null;
        // Smart start also allows the 45° pipe wye; the drawn first segment decides.
        return Pick(uiDocument, reference, IsInteriorPick(uiDocument, reference), allow45: true) is { } source
            ? new AutoPick(source, null) : null;
    }

    // Suggestion routing picks both runs up front and then needs a source from an existing
    // reference without a second PickObject prompt.
    public static IRouteSource? PickFrom(UIDocument uiDocument, Reference reference, bool branch, bool allow45 = false) =>
        Pick(uiDocument, reference, branch, allow45);

    private static IRouteSource? Pick(UIDocument uiDocument, Reference reference, bool branch, bool allow45 = false) =>
        uiDocument.Document.GetElement(reference.ElementId) switch
        {
            Pipe pipe => !branch ? ExistingPipeConnection.Pick(uiDocument, reference)
                : PipeJunctionPreference.UsesTap(pipe) ? PipeTapConnection.Pick(uiDocument, reference) : MidPipeConnection.Pick(uiDocument, reference, allow45),
            Duct => DuctConnection.Pick(uiDocument, reference, branch),
            Conduit => ConduitConnection.Pick(uiDocument, reference, branch),
            _ => throw new ArgumentException("Choose a native straight pipe, conduit or round/rectangular duct, not a link/fitting/flex/fabrication part.")
        };

    // Same view-plane projection and clearance values the branch pickers use, so
    // smart start can never call a pick "interior" that the tee would reject.
    private static bool IsInteriorPick(UIDocument uiDocument, Reference reference)
    {
        if (uiDocument.Document.GetElement(reference.ElementId) is not MEPCurve { Location: LocationCurve { Curve: Line line } } curve)
            return false;
        var view = uiDocument.ActiveView;
        var size = SizeMm(curve);
        var clearance = Math.Max(100, Math.Max(2 * size, uiDocument.Document.Application.ShortCurveTolerance * 304.8 * 1.01));
        return BranchGeometry.IsInteriorPick(Mm(line.GetEndPoint(0)), Mm(line.GetEndPoint(1)), Mm(reference.GlobalPoint),
            V(view.RightDirection), V(view.UpDirection), clearance);
    }

    private static double SizeMm(MEPCurve curve) =>
        curve.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End)
            .Select(c => c.Shape == ConnectorProfileType.Round ? c.Radius * 2 * 304.8 : Math.Max(c.Width, c.Height) * 304.8)
            .DefaultIfEmpty(0).Max();

    private sealed class StraightSourceFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => (element is Pipe or Duct or Conduit) &&
            element.Location is LocationCurve { Curve: Line };
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    private sealed class AutoSourceFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => IsSmartStartEligible(element);
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    // Deliberately permissive: it exists so Esc always has a cancel target. Nothing is edited or
    // selected on the pick, and MapAuto still validates the element afterwards.
    private sealed class AnyElementFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) => element.IsValidObject;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    // Identical to AutoSourceFilter.AllowElement, kept as a method so a pick that slipped past the
    // permissive filter is rejected with a message rather than an exception.
    private static bool IsSmartStartEligible(Element element) =>
        ((element is Pipe or Duct or Conduit) && element.Location is LocationCurve { Curve: Line }) ||
        (element is FamilyInstance family && family.MEPModel?.ConnectorManager is not null);

    private static RoutePoint Mm(XYZ p) => new(p.X * 304.8, p.Y * 304.8, p.Z * 304.8);
    private static RoutePoint V(XYZ p) => new(p.X, p.Y, p.Z);
}
