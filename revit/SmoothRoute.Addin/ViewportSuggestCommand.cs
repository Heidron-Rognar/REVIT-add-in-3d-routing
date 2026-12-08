using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace SmoothRoute;

// Suggestion routing entry point: pick two runs, generate proposals, then open the normal
// viewport session pre-filled with the best one. The panel's "Next suggestion" control
// cycles the alternatives. Nothing is created until Create, and Create still runs the
// existing source/destination verification and rollback.
[Transaction(TransactionMode.Manual)]
public sealed class ViewportSuggestCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var application = commandData.Application;
        var uiDocument = application.ActiveUIDocument;
        if (uiDocument is null) { message = "Open a project first."; return Result.Cancelled; }
        try
        {
            if (ViewportRouteSession.Current is not null)
                throw new ArgumentException("A 3D routing session is already active. Create or cancel it first.");
            if (uiDocument.ActiveView is not View3D { IsPerspective: false })
                throw new ArgumentException("Open an orthographic 3D view first. Suggestion routing uses the same viewport session as 3D Routing.");
            var filter = new StraightRunFilter();
            var first = uiDocument.Selection.PickObject(ObjectType.Element, filter,
                "Pick the FIRST run: near an open end to connect it, or inside it to branch off it. Esc cancels.");
            var second = uiDocument.Selection.PickObject(ObjectType.Element, filter,
                "Pick the SECOND run the route should reach: near an open end, or inside it for a branch.");
            if (first.ElementId == second.ElementId)
                throw new ArgumentException("Pick two different runs. To tap the same run twice, use Branch 45/90°.");
            var start = SuggestionPicks.Read(uiDocument, first, takeoff: false);
            var target = SuggestionPicks.Read(uiDocument, second, takeoff: false);
            var (startIsEnd, targetIsEnd) = ChooseConnection(start, target);
            // Build both possible first-run connections here, in the command's own UI context:
            // a tap needs its branch-size dialog, and switching later from inside the viewport
            // event must not have to construct a source (or open a dialog) again.
            var endSource = start.CanEnd ? TrySource(uiDocument, first, branch: false) : null;
            var middleSource = start.CanMiddle ? TrySource(uiDocument, first, branch: true) : null;
            if (startIsEnd && endSource is null) startIsEnd = false;      // fall back to what exists
            if (!startIsEnd && middleSource is null) startIsEnd = true;
            var source = (startIsEnd ? endSource : middleSource)
                ?? throw new ArgumentException("The first run cannot be connected at its end or its middle. Use 3D Routing → New route instead.");
            // Each first-run mode starts from the connector its OWN source object will join.
            // ExistingPipeConnection takes the free end nearest the pick, so offering the other
            // free end made the route begin somewhere else and Create refused it.
            var endStarts = SourceEnds(start, endSource);
            var middleStarts = SourceMiddles(start, middleSource);
            var wyeStarts = middleSource is MidPipeConnection { WyeSupport: not WyeAvailability.Unavailable } mid && middleStarts.Count > 0
                ? SuggestionRules.BranchStarts(SuggestionPicks.Mm(mid.Origin), start.RunAxis, allow45Wye: true, SuggestionBends.Only45)
                : Array.Empty<RouteTerminal>();
            var starts = startIsEnd ? endStarts : middleStarts;
            if (starts.Count == 0)
                throw new ArgumentException("The first run's connection point could not be matched to the source Revit will join. Pick nearer its open end, or use Middle.");
            var radius = source.IsPipe || source.IsConduit
                ? source.DiameterMm / 2
                : Math.Sqrt(source.WidthMm * source.WidthMm + source.HeightMm * source.HeightMm) / 2;
            var routeSize = SuggestionRules.RouteSize(source.IsPipe || source.IsConduit, source.DiameterMm, source.WidthMm, source.HeightMm);
            // The second run's END joins only at a free opening of the route's size. A mismatched
            // end is dropped here, with its reason, instead of failing every proposal at Create.
            var endEnds = SuggestionRules.MatchingEnds(target.EndTerminals, target.EndSizes, routeSize);
            var ends = targetIsEnd ? endEnds : target.MiddleTerminals;
            if (ends.Count == 0)
                throw new ArgumentException($"The second run's free end is {(target.EndSizes.Count > 0 ? target.EndSizes[0].Describe() : "unknown size")} but this route is {routeSize.Describe()}. An end-to-end join needs the same size. Pick its MIDDLE for a tee or tap, or pick a run of this size.");
            var clearance = SuggestionObstacles.Collect(uiDocument.Document,
                new[] { first.ElementId, second.ElementId }, starts, ends, radius);
            // A bend needs straight either side of it, so the legs scale with the size: a Ø300
            // run cannot seat an elbow in 100 mm, which is what made Create fail on a tight leg.
            var minimumLeg = SuggestionFitRoom.MinimumLegMm(!source.IsPipe && !source.IsConduit,
                source.DiameterMm, source.WidthMm, source.HeightMm);
            // The first bend has to clear the fitting that joins the route to its source (a union
            // or elbow at an end, a tee at a branch), and the last one has to clear the fitting
            // that joins the target. One minimum leg is the room a bend needs by itself, so both
            // leads get two — a bend 200 mm from a fresh tee has nothing left to be built in.
            var startLead = 2 * minimumLeg;
            var plan = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumLeg,
                maxResults: 8, clearance: clearance, startLeadMm: startLead, endLeadMm: 2 * minimumLeg);
            if (plan.Options.Count == 0)
            {
                var unfiltered = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumLeg,
                    maxResults: 8, startLeadMm: startLead, endLeadMm: 2 * minimumLeg);
                throw new ArgumentException(unfiltered.Options.Count > 0
                    ? $"Every candidate route hits one of the {clearance.Count} nearby runs, fittings or equipment bodies. Choose another end or side, or route it manually."
                    : "No buildable route: these two connectors cannot be joined with 45° or 90° fittings. Try the other end of each run, or route it manually.");
            }
            var tapNote = startIsEnd ? "" : SuggestionContent.DescribeTapStart(uiDocument.Document, first.ElementId);
            ViewportRouteSession.StartSuggestions(application, source, target,
                new ViewportSuggestionSetup(plan.Options,
                    endStarts, middleStarts, target.EndTerminals, target.MiddleTerminals,
                    endSource, middleSource, startIsEnd, targetIsEnd, plan.TargetElbows, SuggestionBends.Both, minimumLeg,
                    string.Join(" · ", new[] { plan.Note, tapNote }.Where(note => note.Length > 0)), clearance,
                    target.EndSizes, wyeStarts));
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (System.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = ex.Message;
            TaskDialog.Show("SmoothRoute — suggest route", ex.Message);
            return Result.Cancelled;
        }
    }

    // Free ends of the first run that are the SAME connector as the source that will be joined.
    // Rebuilt from the source's own origin so the planned route starts exactly where Revit will.
    private static IReadOnlyList<RouteTerminal> SourceEnds(SuggestedRun run, IRouteSource? source)
    {
        if (source is null) return Array.Empty<RouteTerminal>();
        var origin = SuggestionPicks.Mm(source.Origin);
        return run.EndTerminals
            .Where(terminal => RouteGeometry.Distance(terminal.Point, origin) <= 0.001)
            .Select(terminal => new RouteTerminal(origin, terminal.Outward))
            .ToList();
    }

    // The branch directions of the first run, at the point its branch source will be built from.
    private static IReadOnlyList<RouteTerminal> SourceMiddles(SuggestedRun run, IRouteSource? source)
    {
        if (source is null || run.Interior is null) return Array.Empty<RouteTerminal>();
        var origin = SuggestionPicks.Mm(source.Origin);
        return run.MiddleTerminals.Select(terminal => new RouteTerminal(origin, terminal.Outward)).ToList();
    }

    // A source that cannot be built is simply not offered; cancelling the tap branch-size
    // dialog removes the Middle option instead of failing the whole command.
    private static IRouteSource? TrySource(UIDocument uiDocument, Reference reference, bool branch)
    {
        try { return MepSourcePicker.PickFrom(uiDocument, reference, branch, allow45: true); }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return null; }
        catch (System.OperationCanceledException) { return null; }
        catch (Exception) { return null; }
    }

    // "End → end", "end → middle", "middle → end" or "middle → middle". Only the combinations
    // the two picks actually support are offered; a single possibility skips the dialog.
    private static (bool StartIsEnd, bool TargetIsEnd) ChooseConnection(SuggestedRun start, SuggestedRun target)
    {
        var startModes = new List<bool>(2);
        if (start.CanEnd) startModes.Add(true);
        if (start.CanMiddle) startModes.Add(false);
        if (startModes.Count == 2 && !start.PreferEnd) startModes.Reverse();
        var targetModes = new List<bool>(2);
        if (target.CanEnd) targetModes.Add(true);
        if (target.CanMiddle) targetModes.Add(false);
        if (targetModes.Count == 2 && !target.PreferEnd) targetModes.Reverse();
        var pairs = (from startMode in startModes
                     from targetMode in targetModes
                     select (StartIsEnd: startMode, TargetIsEnd: targetMode)).ToList();
        if (pairs.Count == 0) throw new ArgumentException($"Neither run offers a connection: {start.Label} / {target.Label}.");
        if (pairs.Count == 1) return pairs[0];

        var dialog = new TaskDialog("SmoothRoute — suggest route")
        {
            MainInstruction = "How should the route connect?",
            MainContent = $"{start.Label}\n{target.Label}\n\n" +
                "END uses the free connector at the end of the run. MIDDLE branches off the run; the proposal decides the side / top / bottom. " +
                "Every proposal is clash-checked against nearby runs before it is offered.",
            CommonButtons = TaskDialogCommonButtons.Cancel
        };
        var ids = new[]
        {
            TaskDialogCommandLinkId.CommandLink1, TaskDialogCommandLinkId.CommandLink2,
            TaskDialogCommandLinkId.CommandLink3, TaskDialogCommandLinkId.CommandLink4
        };
        for (var i = 0; i < pairs.Count; i++)
            dialog.AddCommandLink(ids[i], $"{(pairs[i].StartIsEnd ? "END" : "MIDDLE")} → {(pairs[i].TargetIsEnd ? "END" : "MIDDLE")}",
                $"{start.Label}  →  {target.Label}");
        var result = dialog.Show();
        for (var i = 0; i < pairs.Count; i++)
            if (result == TaskDialogResult.CommandLink1 + i) return pairs[i];
        throw new System.OperationCanceledException();
    }

    private sealed class StraightRunFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) =>
            element is MEPCurve { Location: LocationCurve { Curve: Line } } run &&
            !run.Pinned && run.GroupId == ElementId.InvalidElementId;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
