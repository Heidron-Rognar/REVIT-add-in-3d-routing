using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// "Make this pipe longer" without connecting anything: the existing element gets a longer
// centreline along its own axis. No union, elbow, coupling or extra segment is created, so
// this works on pipe types whose routing preferences have no union content at all.
// Only the picked (open) end moves; the opposite end and its connections are verified unchanged.
[Transaction(TransactionMode.Manual)]
public sealed class LengthenPipeCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uiDocument = commandData.Application.ActiveUIDocument;
        if (uiDocument is null) { message = "Open a project first."; return Result.Cancelled; }
        var document = uiDocument.Document;
        if (document.IsFamilyDocument || document.IsReadOnly)
        {
            message = "Open an editable Revit project (not the family editor, not read-only).";
            return Result.Cancelled;
        }
        try
        {
            // Reuses the exact source rules of "Extend Pipe": straight, unpinned, ungrouped,
            // near a FREE end. An occupied end is refused rather than dragged.
            var source = ExistingPipeConnection.Pick(uiDocument);
            var minimumMm = Math.Max(3, UnitUtils.ConvertFromInternalUnits(
                commandData.Application.Application.ShortCurveTolerance * 1.01, UnitTypeId.Millimeters));
            var currentLengthMm = RouteGeometry.Distance(Mm(source.OtherEndOrigin), Mm(source.Origin));
            var window = new LengthenPipeWindow(source.Label, currentLengthMm);
            _ = new System.Windows.Interop.WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
            if (window.ShowDialog() != true) return Result.Cancelled;

            var plan = PipeExtension.Plan(Mm(source.OtherEndOrigin), Mm(source.Origin), window.DeltaMm, minimumMm);
            var newEnd = ToXyz(plan.NewEnd);
            if (!XYZ.IsWithinLengthLimits(newEnd))
                throw new ArgumentException("The new end would be outside Revit's model coordinate limits.");

            var pipe = document.GetElement(source.PipeId) as Pipe
                ?? throw new InvalidOperationException("The selected pipe is no longer available.");
            if (pipe.Pinned || pipe.GroupId != ElementId.InvalidElementId)
                throw new InvalidOperationException("The pipe became pinned or grouped. Unpin it and try again.");
            if (((LocationCurve)pipe.Location).Curve is not Line line)
                throw new InvalidOperationException("The pipe is no longer a straight line, so it cannot be lengthened along its axis.");

            // Keep the curve's own endpoint order: some pipe content derives flow direction from
            // it, and reversing the ends would flip the element for no reason.
            var p0 = line.GetEndPoint(0);
            var p1 = line.GetEndPoint(1);
            var openIsP0 = p0.DistanceTo(source.Origin) < 1e-6;
            if (openIsP0 == (p1.DistanceTo(source.Origin) < 1e-6))
                throw new InvalidOperationException("The picked end of the pipe moved. Nothing was changed; run the command again.");

            using var transaction = new Transaction(document, "SmoothRoute — Lengthen pipe");
            if (transaction.Start() != TransactionStatus.Started)
                throw new InvalidOperationException("Revit could not start a transaction. Finish any active edit mode and retry.");
            ((LocationCurve)pipe.Location).Curve = Line.CreateBound(openIsP0 ? newEnd : p0, openIsP0 ? p1 : newEnd);
            document.Regenerate();

            Verify(document, source, plan, openIsP0);
            if (transaction.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException("Revit did not commit the longer pipe. Nothing was changed.");
            TaskDialog.Show("SmoothRoute",
                $"Pipe {source.PipeId} is now {plan.NewLengthMm:0.#} mm long ({(plan.DeltaMm >= 0 ? "+" : "")}{plan.DeltaMm:0.#} mm). " +
                "No fitting or extra segment was created. Use Undo once to restore the original length.");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (System.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "SmoothRoute could not lengthen the pipe. Nothing was kept.\n\n" + ex.Message;
            TaskDialog.Show("SmoothRoute — lengthen pipe", message);
            return Result.Failed;
        }

        return Result.Succeeded;   // the single curve edit is committed and verified
    }

    // Everything that must still hold after the single curve edit: same element, same properties,
    // untouched far end with the same neighbours, free moved end, same axis, requested length.
    private static void Verify(Document document, ExistingPipeConnection source, PipeExtensionPlan plan, bool openIsP0)
    {
        if (document.GetElement(source.PipeId) is not Pipe pipe)
            throw new InvalidOperationException("The pipe disappeared while it was being lengthened.");
        if (pipe.GetTypeId() != source.TypeId ||
            pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() != source.SystemTypeId ||
            Math.Abs(pipe.Diameter * 304.8 - source.DiameterMm) > 0.001)
            throw new InvalidOperationException("The pipe type, system or diameter changed. Nothing was kept.");
        if (((LocationCurve)pipe.Location).Curve is not Line line)
            throw new InvalidOperationException("The pipe is no longer straight after the edit. Nothing was kept.");
        var staysPut = line.GetEndPoint(openIsP0 ? 1 : 0);
        var moved = line.GetEndPoint(openIsP0 ? 0 : 1);
        if (staysPut.DistanceTo(source.OtherEndOrigin) > 1e-6)
            throw new InvalidOperationException("The opposite end of the pipe moved. Nothing was kept.");
        var expected = ToXyz(plan.NewEnd);
        if (moved.DistanceTo(expected) > 1e-6)
            throw new InvalidOperationException("The pipe did not end where it was asked to. Nothing was kept.");
        if (!PipeExtension.SameAxis(Mm(source.OtherEndOrigin), Mm(source.Origin), Mm(staysPut), Mm(moved)))
            throw new InvalidOperationException("The pipe axis changed, so this is no longer the same run. Nothing was kept.");
        var far = pipe.ConnectorManager.Lookup(source.OtherEndId)
            ?? throw new InvalidOperationException("The opposite end connector was lost. Nothing was kept.");
        var peers = far.AllRefs.Cast<Connector>()
            .Where(other => other.ConnectorType == ConnectorType.End && other.Owner.Id != far.Owner.Id && far.IsConnectedTo(other))
            .Select(other => other.Owner.Id).Distinct().ToHashSet();
        if (!peers.SetEquals(source.OtherEndNeighborIds))
            throw new InvalidOperationException("Something connected to the opposite end changed. Nothing was kept.");
        var movedConnector = pipe.ConnectorManager.Connectors.Cast<Connector>()
            .FirstOrDefault(c => c.ConnectorType == ConnectorType.End && c.Origin.DistanceTo(moved) <= 1e-6);
        if (movedConnector is not null && movedConnector.IsConnected)
            throw new InvalidOperationException("The new pipe end landed on another connector and was joined. Nothing was kept.");
    }

    private static double ToMm(double feet) => UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters);
    private static RoutePoint Mm(XYZ point) => new(ToMm(point.X), ToMm(point.Y), ToMm(point.Z));
    private static XYZ ToXyz(RoutePoint point) => new(
        UnitUtils.ConvertToInternalUnits(point.X, UnitTypeId.Millimeters),
        UnitUtils.ConvertToInternalUnits(point.Y, UnitTypeId.Millimeters),
        UnitUtils.ConvertToInternalUnits(point.Z, UnitTypeId.Millimeters));
}
