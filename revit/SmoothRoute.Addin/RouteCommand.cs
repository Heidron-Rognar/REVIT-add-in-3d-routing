using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class RouteCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) =>
        ExecuteRoute(commandData, ref message, extendExistingPipe: false);

    internal static Result ExecuteRoute(ExternalCommandData commandData, ref string message, bool extendExistingPipe)
    {
        var uiDocument = commandData.Application.ActiveUIDocument;
        if (uiDocument is null || uiDocument.Document.IsFamilyDocument || uiDocument.Document.IsReadOnly)
        {
            TaskDialog.Show("SmoothRoute", "Open an editable Revit project (not the family editor) first.");
            return Result.Cancelled;
        }

        try
        {
            var document = uiDocument.Document;
            var source = extendExistingPipe ? ExistingPipeConnection.Pick(uiDocument) : null;
            var window = new RouteOptionsWindow(document, source);
            _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
            if (window.ShowDialog() != true || window.Options is not { } options)
                return Result.Cancelled;

            var level = (Level)document.GetElement(options.LevelId);
            // ProjectElevation is in the same internal coordinate system as XYZ and does not
            // change when a level's Elevation Base is switched to Shared.
            var startZ = source?.Origin.Z ?? (level.ProjectElevation + ToInternal(options.ElevationMm));
            var points = PickRoute(uiDocument, options, startZ, source?.Origin, source?.OutwardDirection, commandData.Application.MainWindowHandle);
            if (points.Count < 2) return Result.Cancelled;
            return RouteBuilder.Commit(commandData.Application, document, options, source, points)
                ? Result.Succeeded : Result.Cancelled;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return Result.Cancelled;
        }
        catch (Exception ex)
        {
            message = "SmoothRoute could not create the route. Any open route transaction was rolled back.\n\n" + ex.Message +
                "\n\nFor picking errors, set an active work plane (a floor plan is easiest). " +
                "For fitting errors, check routing preferences and try longer, right-angle segments in a copy of the project.";
            return Result.Failed;
        }
    }

    private static List<XYZ> PickRoute(UIDocument uiDocument, RouteOptions options, double startZ, XYZ? sourceAnchor, XYZ? outward, IntPtr owner)
    {
        var points = new List<XYZ>();
        if (options.UsePlaneRouting)
        {
            var anchor = sourceAnchor;
            if (anchor is null)
            {
                var pick = uiDocument.Selection.PickPoint(ObjectSnapTypes.Endpoints | ObjectSnapTypes.Intersections,
                    "Pick an anchor for the Tab routing pad. Its Z uses the selected level plus offset.");
                anchor = new XYZ(pick.X, pick.Y, startZ);
            }
            var pad = new RoutePlaneWindow(outward is null ? null : new RoutePoint(outward.X, outward.Y, outward.Z));
            _ = new WindowInteropHelper(pad) { Owner = owner };
            if (pad.ShowDialog() != true || pad.Offsets is null) return points;
            points.AddRange(pad.Offsets.Select(p => anchor + ToXyz(p)));
            return points;
        }
        if (options.Offsets is { } offsets)
        {
            var anchor = sourceAnchor;
            if (anchor is null)
            {
                var pick = uiDocument.Selection.PickPoint(ObjectSnapTypes.Endpoints | ObjectSnapTypes.Intersections,
                    "Pick the route anchor on the active work plane. Its Z will use the selected level plus start elevation.");
                anchor = new XYZ(pick.X, pick.Y, startZ);
            }
            points.AddRange(offsets.Select(p => anchor + new XYZ(ToInternal(p.X), ToInternal(p.Y), ToInternal(p.Z))));
            return points;
        }

        if (sourceAnchor is not null) points.Add(sourceAnchor);
        while (points.Count < RouteGeometry.MaxPoints)
        {
            try
            {
                var pick = uiDocument.Selection.PickPoint(ObjectSnapTypes.Endpoints | ObjectSnapTypes.Intersections,
                    $"Pick route point {points.Count + 1}. Esc after at least two points finishes; earlier Esc cancels.");
                points.Add(new XYZ(pick.X, pick.Y, startZ));
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                if (points.Count < 2) throw;
                break;
            }
        }
        return points;
    }

    private static double ToInternal(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
    private static XYZ ToXyz(RoutePoint p) => new(ToInternal(p.X), ToInternal(p.Y), ToInternal(p.Z));
}
