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
            var source = MepSourcePicker.PickFrom(uiDocument, first, branch: !start.IsEnd, allow45: true)
                ?? throw new ArgumentException("The first run could not be used as a route source.");
            var options = SuggestionSet.Build(start.Terminals, target.Terminals, SuggestionRanking.FewestElbows, maxResults: 8);
            if (options.Count == 0)
                throw new ArgumentException("No route fits these two connections with the current minimum leg. Route it manually.");
            ViewportRouteSession.StartSuggestions(application, source, target, options);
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

    private sealed class StraightRunFilter : ISelectionFilter
    {
        public bool AllowElement(Element element) =>
            element is MEPCurve { Location: LocationCurve { Curve: Line } } run &&
            !run.Pinned && run.GroupId == ElementId.InvalidElementId;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
