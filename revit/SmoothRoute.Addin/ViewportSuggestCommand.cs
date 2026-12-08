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
            // The parentheses matter: without them `??` only guards the false branch, so a first
            // run that can be connected neither way carried a null source into the rest of the
            // command (the compiler's CS8602 on this file).
            var source = (startIsEnd ? endSource : middleSource)
                ?? throw new ArgumentException("The first run cannot be connected at its end or its middle. Use 3D Routing → New route instead.");
            var startEndTerminals = endSource is null
                ? Array.Empty<RouteTerminal>()
                : (IReadOnlyList<RouteTerminal>)start.EndTerminals
                    .Where(t => RouteGeometry.Distance(t.Point, SuggestionPicks.Mm(endSource.Origin)) < 1.0)
                    .ToList();
            var includeWye = middleSource is MidPipeConnection { Allows45Branch: true, WyeSupport: not WyeAvailability.Unavailable };
            var startMiddleTerminals = middleSource is null
                ? Array.Empty<RouteTerminal>()
                : start.ReanchorMiddle(SuggestionPicks.Mm(middleSource.Origin), includeWye);
            var starts = startIsEnd ? startEndTerminals : startMiddleTerminals;
            var allStarts = startEndTerminals.Concat(startMiddleTerminals).ToList();
            var ends = targetIsEnd ? target.EndTerminals : target.MiddleTerminalsWithAligned(starts);
            var radius = source.IsPipe || source.IsConduit
                ? source.DiameterMm / 2
                : Math.Sqrt(source.WidthMm * source.WidthMm + source.HeightMm * source.HeightMm) / 2;
            var clearance = SuggestionObstacles.Collect(uiDocument.Document,
                new[] { first.ElementId, second.ElementId },
                allStarts,
                target.EndTerminals.Concat(target.MiddleTerminalsWithAligned(allStarts)).ToList(), radius);
            var routeOptions = new RouteOptions(source.IsPipe, source.TypeId, source.SystemTypeId, source.LevelId, source.ElevationMm,
                source.DiameterMm, source.WidthMm, source.HeightMm, null, IsConduit: source.IsConduit);
            bool CanConnect(SuggestionOption option)
            {
                try
                {
                    if (RouteGeometry.Distance(option.Route.Points[0], SuggestionPicks.Mm(source.Origin)) > 1e-3) return false;
                    if (!DuctRouteFrame.IsCompatible(
                            start.ResolveDuctFrame(option.Route.Points[0], startIsEnd),
                            target.ResolveDuctFrame(option.Route.Points[^1], targetIsEnd),
                            option.Route.Points))
                        return false;
                    source.ValidateDirection(Feet(option.Route.Points[1]));
                    _ = RouteDestination.Capture(uiDocument, routeOptions, Feet(option.Route.Points[^2]),
                        target.RunId, Feet(option.Route.Points[^1]), target.Takeoff, source.SourceId, endpoint: targetIsEnd);
                    return true;
                }
                catch { return false; }
            }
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
                maxResults: 8, clearance: clearance, startLeadMm: startLead, endLeadMm: 2 * minimumLeg, accept: CanConnect);
            if (plan.Options.Count == 0)
            {
                var unfiltered = SuggestionSet.Plan(starts, ends, SuggestionRanking.FewestElbows, minimumLeg,
                    maxResults: 8, startLeadMm: startLead, endLeadMm: 2 * minimumLeg, accept: CanConnect);
                var isRectDuct = !source.IsPipe && !source.IsConduit && (start.HasRectangularDuct || target.HasRectangularDuct);
                throw new ArgumentException(unfiltered.Options.Count > 0
                    ? $"Every candidate route hits one of the {clearance.Count} nearby runs, fittings or equipment bodies. Choose another end or side, or route it manually."
                    : isRectDuct
                        ? "No twist-free rectangular duct route: these two ducts cannot be joined with 45° or 90° elbows without rolling the width×height cross-section or skewing a bend plane. Match cross-section orientation, try End ↔ Middle, or route manually."
                        : "No buildable route: these two connectors cannot be joined with 45° or 90° fittings. Try the other end of each run, or route it manually.");
            }
            var startMiddleNote = startIsEnd ? "" : string.Join(" · ", new[]
            {
                SuggestionContent.DescribeTapStart(uiDocument.Document, first.ElementId),
                SuggestionContent.DescribeDuctMiddle(uiDocument.Document, first.ElementId)
            }.Where(note => note.Length > 0));
            var endMiddleNote = targetIsEnd ? "" : SuggestionContent.DescribeDuctMiddle(uiDocument.Document, second.ElementId);
            ViewportRouteSession.StartSuggestions(application, source, target,
                new ViewportSuggestionSetup(plan.Options,
                    startEndTerminals, startMiddleTerminals, target.EndTerminals, target.MiddleTerminals,
                    endSource, middleSource, startIsEnd, targetIsEnd, plan.TargetElbows, SuggestionBends.Both, minimumLeg,
                    string.Join(" · ", new[] { plan.Note, startMiddleNote, endMiddleNote }.Where(note => note.Length > 0)),
                    clearance, plan.ReachableElbows, start, target));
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

    private static XYZ Feet(RoutePoint p) => new(p.X / 304.8, p.Y / 304.8, p.Z / 304.8);
}
