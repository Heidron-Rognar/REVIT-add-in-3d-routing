using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;

namespace SmoothRoute;

// Shared by the original commands and the modeless 3D viewport workflow.
// No preview ever opens a transaction; only this explicit commit path changes the model.
internal static class RouteBuilder
{
    public static bool Commit(UIApplication application, Document document, RouteOptions options,
        IRouteSource? source, IReadOnlyList<XYZ> points, bool requireConfirmation = true, bool showSuccessDialog = true, RouteDestination? destination = null, bool keepAnnotations = false, RerouteRun? reroute = null, IReadOnlyList<RouteSizeSpec>? legSizes = null)
    {
        bool Attempt(bool separateStartReducer) => CommitOnce(application, document, options, source, points, requireConfirmation,
            showSuccessDialog, destination, keepAnnotations, reroute, legSizes, separateStartReducer);
        // A tee or elbow between two sizes is Revit's to choose first: a reducing fitting, or a reducer
        // of its own, whichever the pipe type's routing preferences list. That is also the shortest joint.
        try { return Attempt(separateStartReducer: false); }
        // It could not, and that attempt is rolled back. Join at the source size and place the reducer ourselves.
        catch (StartReducerNeededException) { return Attempt(separateStartReducer: true); }
    }

    private sealed class StartReducerNeededException(Exception inner) : Exception(inner.Message, inner);

    // The only starts that sit between two sizes: a tee, or an elbow out of an open pipe end.
    private static OpenEndSizing? ReducingJoint(IRouteSource source, XYZ next)
    {
        var sizing = source is MidPipeConnection tee ? tee.Sizing
            : source is ExistingPipeConnection end && !end.ContinuesStraight(next) ? end.Sizing : null;
        return sizing?.RequiresTransition == true ? sizing : null;
    }

    private static bool CommitOnce(UIApplication application, Document document, RouteOptions options,
        IRouteSource? source, IReadOnlyList<XYZ> points, bool requireConfirmation, bool showSuccessDialog, RouteDestination? destination,
        bool keepAnnotations, RerouteRun? reroute, IReadOnlyList<RouteSizeSpec>? legSizes, bool separateStartReducer)
    {
        var minimumMm = Math.Max(3, UnitUtils.ConvertFromInternalUnits(
            application.Application.ShortCurveTolerance * 1.01, UnitTypeId.Millimeters));
        var rawPoints = points.Select(ToRoutePoint).ToList();
        var route = legSizes is null ? null : SizedRouteGeometry.Normalize(rawPoints, legSizes, minimumMm);
        var normalized = (route?.Points ?? RouteGeometry.Normalize(rawPoints, minimumMm)).Select(ToXyz).ToList();
        var sizes = route?.Sizes.ToList();
        var firstOptions = sizes is null ? options : options.WithSize(sizes[0]);
        var lastOptions = sizes is null ? options : options.WithSize(sizes[^1]);
        if (normalized.Any(point => !XYZ.IsWithinLengthLimits(point)))
            throw new ArgumentException("The route is outside Revit's model coordinate limits. Move it closer to the internal origin.");

        // First-leg length beyond what a separate start reducer needs. Null unless Revit is joining two sizes.
        double? spareLegMm = null;
        // Preserve the exact connector anchor rather than its mm round-trip coordinates.
        if (source is not null)
        {
            if (options.IsPipe != source.IsPipe || options.IsConduit != source.IsConduit) throw new ArgumentException("The route category does not match its source.");
            if (((source as IExtendableRun)?.Sizing ?? (source as MidPipeConnection)?.Sizing) is { } sizing &&
                !SizeTransition.Same(firstOptions.SizeFor(sizing.Route.IsRound), sizing.Route))
                throw new ArgumentException("The draft size no longer matches the planned source connection. Reapply the size before creating.");
            normalized[0] = source.Origin;
            source.Validate(document);
            source.ValidateDirection(normalized[1]); // Reject a reversal/non-perpendicular tee before a transaction.
            if (source is FamilyConnectorSource familySource && familySource.Sizing.RequiresTransition)
            {
                if (sizes is null || !SizeTransition.Same(sizes[0], familySource.Sizing.Route))
                    throw new ArgumentException("The family-start route size no longer matches its planned reducer. Reapply the size before creating.");
                var familySize = familySource.Sizing.Original;
                var routeSize = sizes[0];
                var lead = Math.Max(minimumMm * 2, 2 * Math.Max(MaxDimension(familySize), MaxDimension(routeSize)));
                var firstLegMm = RouteGeometry.Distance(ToRoutePoint(normalized[0]), ToRoutePoint(normalized[1]));
                if (firstLegMm < lead * 2 + minimumMm)
                    throw new ArgumentException($"The family-start reducer needs a straight first leg of at least {lead * 2 + minimumMm:0.###} mm. Extend the first leg or match the family connector size.");
                InsertStarter(normalized, sizes, lead, familySize); // Never ask Revit to transition directly from a family connector.
            }
            else if (sizes is not null && ReducingJoint(source, normalized[1]) is { } joint)
            {
                if (separateStartReducer)
                    InsertStarter(normalized, sizes, SizedRouteGeometry.StartLeadMm(joint.Original, joint.Route), joint.Original);
                else
                    spareLegMm = RouteGeometry.Distance(ToRoutePoint(normalized[0]), ToRoutePoint(normalized[1])) -
                        SizedRouteGeometry.SeparateStartLegMm(joint.Original, joint.Route);
            }
        }

        if (destination is not null)
        {
            if (source?.SourceId == destination.TargetId)
                throw new ArgumentException("Connecting back to the same source run is not supported. Choose a different destination.");
            destination.ValidateRouteOptions(document, lastOptions);
            normalized[^1] = destination.Point;
            destination.Validate(document, normalized[^2]);
        }

        if (reroute is not null)
        {
            if (source is not null || destination is not null)
                throw new ArgumentException("Reroute cannot be combined with source or destination connections.");
            if (options.IsPipe != reroute.IsPipe || options.IsConduit != reroute.IsConduit)
                throw new ArgumentException("The reroute category does not match the selected run.");
            if (normalized.Count < 2)
                throw new ArgumentException("A reroute needs at least two points.");
            normalized[0] = reroute.StartPoint;
            normalized[^1] = reroute.EndPoint;
            if (RouteGeometry.Distance(ToRoutePoint(normalized[0]), ToRoutePoint(normalized[^1])) < minimumMm && normalized.Count == 2)
                throw new ArgumentException("Reroute endpoints are too close together.");
        }

        // Original pad commands retain their confirmation. The viewport Create button is itself
        // the explicit commit action, as requested; no review screen or second confirmation there.
        if (requireConfirmation)
        {
            var confirmation = new TaskDialog("Create SmoothRoute?")
            {
                MainInstruction = $"Create {normalized.Count - 1} {options.CategoryName} segment(s)?",
                MainContent = "Elbows will be created at turns using this project's routing preferences. " +
                    (source is null ? (destination is null ? "The route will not be connected to existing elements. " : destination.Label + ". ") :
                        source.CommitDescription + " " +
                        "Revit may trim the source to accommodate the fitting. Its type, system, profile and dimensions are inherited. ") +
                    "No clash checking is performed. If any segment or fitting fails, all route and source changes are rolled back.",
                CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                DefaultButton = TaskDialogResult.Cancel
            };
            if (confirmation.Show() != TaskDialogResult.Ok) return false;
        }

        // A route that starts from, or finishes on, a family connector is re-verified
        // after commit/updaters. Keep a rollback boundary until that passes; one Undo.
        using var familySafety = destination?.IsFamilyConnector == true || source is FamilyConnectorSource
            ? new TransactionGroup(document, "SmoothRoute — Family connector route") : null;
        if (familySafety is not null && familySafety.Start() != TransactionStatus.Started)
            throw new InvalidOperationException("Could not start the family-connection safety group.");
        var failures = new RouteFailures();
        using var transaction = new Transaction(document, reroute is not null ? "SmoothRoute — Reroute run" : source is null ? "SmoothRoute — Create route" : "SmoothRoute — Connect route");
        if (transaction.Start() != TransactionStatus.Started)
            throw new InvalidOperationException("Revit could not start a transaction. Finish any active edit mode and retry.");
        transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
            .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(true));

        if (reroute is not null)
            reroute.DeleteOriginal(document);

        // Only a same-size straight leg can be absorbed by the existing run.
        // A size change needs a new first segment and a real transition at the picked end.
        var extendable = source as IExtendableRun;
        var extendSource = extendable is not null && extendable.Sizing?.RequiresTransition != true &&
            extendable.ContinuesStraight(normalized[1]) &&
            (destination is null || normalized.Count >= 3);
        var segments = new List<MEPCurve>();
        for (var i = extendSource ? 1 : 0; i < normalized.Count - 1; i++)
        {
            try
            {
                MEPCurve curve = options.IsConduit
                    ? Conduit.Create(document, options.TypeId, normalized[i], normalized[i + 1], options.LevelId)
                    : options.IsPipe
                    ? Pipe.Create(document, options.SystemTypeId, options.TypeId, options.LevelId, normalized[i], normalized[i + 1])
                    : Duct.Create(document, options.SystemTypeId, options.TypeId, options.LevelId, normalized[i], normalized[i + 1]);
                document.Regenerate(); // Ensure newly created duct connectors have a valid profile.
                SetSize(curve, sizes is null ? options : options.WithSize(sizes[i]));
                source?.PrepareSegment(document, curve, segments.LastOrDefault());
                segments.Add(curve);
            }
            catch (Exception ex) when (ex is not RouteBuildException)
            {
                throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[i + 1]), ex);
            }
        }
        document.Regenerate();
        try
        {
            destination?.PrepareSegments(document, segments, source is not null);
        }
        catch (Exception ex) when (ex is not RouteBuildException)
        {
            throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[^1]), ex);
        }
        // Connect the source first; subsequent bends must leave this connection intact. A straight
        // first leg lengthens the existing pipe instead of adding a segment and a union fitting.
        ElementId? sourceFittingId = null;
        try
        {
            if (extendSource && extendable is not null)
            {
                extendable.ExtendTo(document, normalized[1], minimumMm);
                document.Regenerate();
            }
            else
            {
                sourceFittingId = source?.Join(document, segments[0], normalized[1]);
            }
        }
        catch (Exception ex) when (ex is not RouteBuildException)
        {
            if (spareLegMm >= 0) throw new StartReducerNeededException(ex);
            throw new RouteBuildException(ex.Message + (spareLegMm < 0
                ? $" Making the first leg about {Math.Ceiling(-spareLegMm.Value):0} mm longer lets Create place a separate reducer on it instead." : ""),
                ToRoutePoint(normalized[0]), ex);
        }
        // The chain the bends run along: the lengthened pipe takes the place of the first segment,
        // so junction i+1 stays the same point in both cases.
        var chain = new List<MEPCurve>(segments.Count + 1);
        if (extendSource && extendable is not null)
        {
            // Never continue with a chain that silently lost its first element: the bends would be
            // created at the wrong junctions.
            chain.Add(document.GetElement(extendable.SourceId) as MEPCurve
                ?? throw new RouteBuildException("The lengthened run is no longer available. The route was rolled back.", ToRoutePoint(normalized[0])));
        }
        chain.AddRange(segments);
        for (var i = 0; i < chain.Count - 1; i++)
        {
            try
            {
                var junction = normalized[i + 1];
                var first = ClosestFreeEnd(chain[i], junction);
                var second = ClosestFreeEnd(chain[i + 1], junction);
                if (sizes is not null && !SizeTransition.Same(sizes[i], sizes[i + 1]))
                {
                    var fitting = document.Create.NewTransitionFitting(first, second);
                    document.Regenerate();
                    if (fitting is null) throw new InvalidOperationException("Revit did not create the reducer/transition.");
                    var ports = fitting.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>()
                        .Where(c => c.ConnectorType == ConnectorType.End).ToList()
                        ?? throw new InvalidOperationException("The reducer connectors were lost.");
                    foreach (var curve in new[] { chain[i], chain[i + 1] })
                    {
                        var matches = (from port in ports from end in curve.ConnectorManager.Connectors.Cast<Connector>()
                                       where end.ConnectorType == ConnectorType.End && port.IsConnectedTo(end)
                                       select (port, end)).ToList();
                        if (matches.Count != 1 || !ConnectorProfiles.SameOpening(matches[0].port, matches[0].end))
                            throw new InvalidOperationException("The reducer is not connected to both matching openings.");
                    }
                }
                else document.Create.NewElbowFitting(first, second);
                document.Regenerate();
                if (!first.IsConnected || !second.IsConnected)
                    throw new InvalidOperationException("The elbow did not connect both segments.");
            }
            catch (Exception ex)
            {
                if (sizes is not null && !SizeTransition.Same(sizes[i], sizes[i + 1]))
                    throw new RouteBuildException("Could not place the size transition. Check the loaded reducer family, supported sizes and straight clearance. " + ex.Message, ToRoutePoint(normalized[i + 1]), ex);
                // Say what Revit was asked to build: the bend angle and the two legs it had to
                // fit into. "Check your routing preferences" alone never told anyone anything.
                var before = normalized[i].DistanceTo(normalized[i + 1]) * 304.8;
                var after = normalized[i + 1].DistanceTo(normalized[i + 2]) * 304.8;
                var incoming = normalized[i + 1] - normalized[i];
                var outgoing = normalized[i + 2] - normalized[i + 1];
                var cosine = incoming.DotProduct(outgoing) / (incoming.GetLength() * outgoing.GetLength());
                var angle = Math.Acos(Math.Clamp(cosine, -1, 1)) * 180 / Math.PI;
                var bend = RouteFeasibility.FormatBendAngle(angle);
                // Pipes and conduits carry placeholder width/height values, so the size that
                // matters has to come from the same fit-room rule the suggestion engine used.
                var wanted = SuggestionFitRoom.MinimumLegMm(!options.IsPipe && !options.IsConduit,
                    options.DiameterMm, options.WidthMm, options.HeightMm, options.IsConduit);
                var sourceFitting = i == 0 && source is not null && !extendSource;
                if (sourceFitting && !options.IsConduit) wanted *= 2;   // what joins the source takes straight of its own
                var joinDescription = extendSource
                    ? "the pipe end this route was lengthened out of"
                    : "the union, elbow or tee that joins the route";
                throw new RouteBuildException(
                    $"Could not place the elbow at route point {i + 2}: a {bend} bend with {before:0} mm before it and {after:0} mm after it. " +
                    $"Revit needs an elbow family that supports that angle, and roughly {wanted:0} mm of straight on each side of it for this size. " +
                    (Math.Min(before, after) < wanted
                        ? (sourceFitting
                            ? $"This is the first bend after {joinDescription}, and it sits too close to it to seat an elbow — take a suggestion with a wider first leg, or move the connection further out. "
                            : "This bend is too tight for the fitting — take a suggestion with wider legs, or move the connection further from the corner. ")
                        : "The legs are long enough, so the type most likely has no elbow for that angle — add the matching 45°/90° elbow to the type's routing preferences, or switch the panel's Bends control to 90° only. ") +
                    ex.Message, ToRoutePoint(normalized[i + 1]), ex);
            }
        }
        ElementId? destinationFittingId = null;
        try
        {
            destinationFittingId = destination?.Join(document, segments[^1], normalized[^2]);
        }
        catch (Exception ex) when (ex is not RouteBuildException)
        {
            throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[^1]), ex);
        }
        for (var idx = 0; idx < segments.Count; idx++)
        {
            try
            {
                if (source is not ExistingPipeConnection || (!extendSource && idx == 0)) source?.VerifySegment(segments[idx]);
                if (sizes is not null) VerifySize(segments[idx], sizes[(extendSource ? 1 : 0) + idx]);
            }
            catch (Exception ex) when (ex is not RouteBuildException)
            {
                throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[(extendSource ? 1 : 0) + idx + 1]), ex);
            }
        }
        try
        {
            destination?.VerifySegments(segments);
            if (destination is not null && destinationFittingId is not null)
                destination.Verify(document, segments[^1], destinationFittingId);
        }
        catch (Exception ex) when (ex is not RouteBuildException)
        {
            throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[^1]), ex);
        }

        if (source is not null && sourceFittingId is not null)
        {
            try { source.VerifyConnection(document, segments[0], sourceFittingId); }
            catch (Exception ex) when (ex is not RouteBuildException)
            {
                throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[0]), ex);
            }
        }

        if (reroute is not null)
        {
            try { reroute.Reconnect(document, segments); }
            catch (Exception ex) when (ex is not RouteBuildException)
            {
                throw new RouteBuildException(ex.Message, ToRoutePoint(normalized[0]), ex);
            }
        }
        // Membership belongs to the actual fitted segments, in the route's one transaction.
        // A label persistence failure rolls everything back, never a half-saved route.
        if (keepAnnotations)
            foreach (var segment in segments) RouteAnnotationStore.Set(segment, true);
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not commit the route. " + string.Join("; ", failures.Errors));

        if (familySafety is not null)
        {
            for (var i = 0; i < segments.Count; i++)
            {
                if (source is not ExistingPipeConnection || (!extendSource && i == 0)) source?.VerifySegment(segments[i]);
                if (sizes is not null) VerifySize(segments[i], sizes[(extendSource ? 1 : 0) + i]);
            }
            if (destination is not null)
            {
                destination.VerifySegments(segments);
                destination.Verify(document, segments[^1], destinationFittingId!);
            }
            if (source is not null && sourceFittingId is not null) source.VerifyConnection(document, segments[0], sourceFittingId);
            if (familySafety.Assimilate() != TransactionStatus.Committed) throw new InvalidOperationException("Could not finalize the verified family route.");
        }

        if (showSuccessDialog) TaskDialog.Show("SmoothRoute", extendSource
            ? $"Lengthened {source?.Label} to {(chain.Count == 0 ? "its new end" : "the first route point")} and created {segments.Count} new segment(s) and {Math.Max(0, chain.Count - 1)} elbow(s)." +
              (segments.Count == 0 ? " No fitting and no extra segment: the run itself is simply longer." : " The run was lengthened instead of being joined with a union or coupling.") +
              (destination is null ? "\n\n" : " " + destination.Label + ".\n\n") +
              "Use Undo once to remove this route. Review it in 3D and check for clashes before using it in production."
            : $"Created {segments.Count} segment(s) and {chain.Count - 1} route elbow(s)." +
              (source is null ? "" : source is FamilyConnectorSource ? " Connected to the selected family connector." : " Connected to the existing source with one additional fitting.") +
              (destination is null ? "\n\n" : " " + destination.Label + ".\n\n") +
              "Use Undo once to remove this route. Review it in 3D and check for clashes before using it in production.");
        return true;
    }

    // Split the first leg into a starter at the source's own size and the drawn size on the same axis.
    // The source joins the starter, and the chain places a real transition between the two MEPCurves.
    private static void InsertStarter(List<XYZ> points, List<RouteSizeSpec> sizes, double leadMm, RouteSizeSpec sourceSize)
    {
        points.Insert(1, points[0] + (points[1] - points[0]).Normalize() * ToInternal(leadMm));
        sizes.Insert(0, sourceSize);
    }

    private static void VerifySize(MEPCurve curve, RouteSizeSpec size)
    {
        var ends = curve.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End).ToList();
        if (ends.Count != 2 || ends.Any(c => size.IsRound
            ? c.Shape != ConnectorProfileType.Round || Math.Abs(c.Radius * 2 * 304.8 - size.DiameterMm) > 0.001
            : c.Shape is not (ConnectorProfileType.Rectangular or ConnectorProfileType.Oval) || Math.Abs(c.Width * 304.8 - size.WidthMm) > 0.001 || Math.Abs(c.Height * 304.8 - size.HeightMm) > 0.001))
            throw new InvalidOperationException("A fitting changed a route segment's requested size.");
    }

    private static void SetSize(MEPCurve curve, RouteOptions options)
    {
        if (options.IsConduit)
        {
            SetDimension(curve, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, options.DiameterMm);
            return;
        }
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

    private static double MaxDimension(RouteSizeSpec size) => size.IsRound
        ? size.DiameterMm
        : Math.Max(size.WidthMm, size.HeightMm);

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
