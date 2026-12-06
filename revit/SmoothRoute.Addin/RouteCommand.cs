using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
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
            var minimumMm = Math.Max(3, UnitUtils.ConvertFromInternalUnits(
                commandData.Application.Application.ShortCurveTolerance * 1.01, UnitTypeId.Millimeters));
            var normalized = RouteGeometry.Normalize(points.Select(ToRoutePoint).ToList(), minimumMm)
                .Select(ToXyz).ToList();
            if (normalized.Any(point => !XYZ.IsWithinLengthLimits(point)))
                throw new ArgumentException("The route is outside Revit's model coordinate limits. Move it closer to the internal origin.");

            // Preserve the exact connector anchor rather than its mm round-trip coordinates.
            if (source is not null)
            {
                normalized[0] = source.Origin;
                source.ResolveFreeEnd(document);
                source.FittingFor(normalized[1]); // Reject a reversal before opening a transaction.
            }

            var confirmation = new TaskDialog("Create SmoothRoute?")
            {
                MainInstruction = $"Create {normalized.Count - 1} {(options.IsPipe ? "pipe" : "duct")} segment(s)?",
                MainContent = "Elbows will be created at turns using this project's routing preferences. " +
                    (source is null ? "The route will not be connected to existing elements. " :
                        $"The route will connect to pipe {source.PipeId} using a union or elbow. " +
                        "Revit may trim the source pipe to accommodate the fitting. Its type, system and diameter are inherited. ") +
                    "No clash checking is performed. If any segment or fitting fails, all route and source-pipe changes are rolled back.",
                CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                DefaultButton = TaskDialogResult.Cancel
            };
            if (confirmation.Show() != TaskDialogResult.Ok) return Result.Cancelled;

            var failures = new RouteFailures();
            using var transaction = new Transaction(document, source is null ? "SmoothRoute — Create route" : "SmoothRoute — Extend pipe");
            if (transaction.Start() != TransactionStatus.Started)
                throw new InvalidOperationException("Revit could not start a transaction. Finish any active edit mode and retry.");
            transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true));

            var segments = new List<MEPCurve>();
            for (var i = 0; i < normalized.Count - 1; i++)
            {
                MEPCurve curve = options.IsPipe
                    ? Pipe.Create(document, options.SystemTypeId, options.TypeId, options.LevelId, normalized[i], normalized[i + 1])
                    : Duct.Create(document, options.SystemTypeId, options.TypeId, options.LevelId, normalized[i], normalized[i + 1]);
                document.Regenerate(); // Ensure newly created duct connectors have a valid profile.
                SetSize(curve, options);
                segments.Add(curve);
            }
            document.Regenerate();
            // Connect the source first; subsequent bends must leave this connection intact.
            var sourceFittingId = source?.Join(document, segments[0], normalized[1]);
            for (var i = 0; i < segments.Count - 1; i++)
            {
                try
                {
                    var junction = normalized[i + 1];
                    var first = ClosestFreeEnd(segments[i], junction);
                    var second = ClosestFreeEnd(segments[i + 1], junction);
                    document.Create.NewElbowFitting(first, second);
                    document.Regenerate();
                    if (!first.IsConnected || !second.IsConnected)
                        throw new InvalidOperationException("The elbow did not connect both segments.");
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Could not place the elbow at route point {i + 2}. " +
                        "Check the selected type's routing preferences, loaded elbow families, supported angles/sizes, " +
                        "and that adjacent segments leave enough space for the fitting. " + ex.Message, ex);
                }
            }
            if (source is not null && sourceFittingId is not null)
                source.VerifyConnection(document, segments[0], sourceFittingId);
            if (transaction.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException("Revit did not commit the route. " + string.Join("; ", failures.Errors));

            TaskDialog.Show("SmoothRoute", $"Created {segments.Count} segment(s) and {segments.Count - 1} route elbow(s)." +
                (source is null ? "\n\n" : " Connected to the existing pipe with one additional fitting.\n\n") +
                "Use Undo once to remove this route. Review it in 3D and check for clashes before using it in production.");
            return Result.Succeeded;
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

    private static void SetSize(MEPCurve curve, RouteOptions options)
    {
        if (options.IsPipe)
        {
            SetDimension(curve, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM, options.DiameterMm);
            return;
        }
        var shape = curve.ConnectorManager.Connectors.Cast<Connector>().First(c => c.ConnectorType == ConnectorType.End).Shape;
        if (shape == ConnectorProfileType.Round)
            SetDimension(curve, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, options.DiameterMm);
        else if (shape is ConnectorProfileType.Rectangular or ConnectorProfileType.Oval)
        {
            SetDimension(curve, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, options.WidthMm);
            SetDimension(curve, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, options.HeightMm);
        }
        else
            throw new InvalidOperationException("This duct profile is not supported. Use a round, rectangular or oval duct type.");
    }

    private static void SetDimension(Element element, BuiltInParameter name, double mm)
    {
        var parameter = element.get_Parameter(name);
        var value = ToInternal(mm);
        if (parameter is null || parameter.IsReadOnly || !parameter.Set(value) || Math.Abs(parameter.AsDouble() - value) > 1e-6)
            throw new InvalidOperationException($"The selected type does not allow the requested size ({mm} mm). Check its size table.");
    }

    private static Connector ClosestFreeEnd(MEPCurve curve, XYZ junction) => curve.ConnectorManager.Connectors
        .Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End && !c.IsConnected)
        .OrderBy(c => c.Origin.DistanceTo(junction)).FirstOrDefault()
        ?? throw new InvalidOperationException("No free end connector was found.");

    private static double ToInternal(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
    private static XYZ ToXyz(RoutePoint p) => new(ToInternal(p.X), ToInternal(p.Y), ToInternal(p.Z));
    private static RoutePoint ToRoutePoint(XYZ p) => new(
        UnitUtils.ConvertFromInternalUnits(p.X, UnitTypeId.Millimeters),
        UnitUtils.ConvertFromInternalUnits(p.Y, UnitTypeId.Millimeters),
        UnitUtils.ConvertFromInternalUnits(p.Z, UnitTypeId.Millimeters));

    private sealed class RouteFailures : IFailuresPreprocessor
    {
        public List<string> Errors { get; } = new();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            foreach (var failure in failuresAccessor.GetFailureMessages())
                if (failure.GetSeverity() == FailureSeverity.Error)
                    Errors.Add(failure.GetDescriptionText());
            // Never silently delete Revit warnings or commit a route with an error.
            return Errors.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }
    }
}
