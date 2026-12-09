using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SmoothRoute;

[Transaction(TransactionMode.Manual)]
public sealed class RerouteRunCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        const string title = "SmoothRoute Reroute";
        try
        {
            if (ViewportRouteSession.Current is { } existing)
            {
                existing.ResumeInApi(commandData.Application);
                TaskDialog.Show(title, "Finish or cancel the active 3D draft before starting reroute.");
                return Result.Cancelled;
            }

            var ui = commandData.Application.ActiveUIDocument;
            if (ui is null || ui.Document.IsFamilyDocument || ui.Document.IsReadOnly)
            {
                TaskDialog.Show(title, "Open an editable Revit project first.");
                return Result.Cancelled;
            }
            if (ui.ActiveView is not View3D { IsPerspective: false, IsTemplate: false })
            {
                TaskDialog.Show(title, "Open an ORTHOGRAPHIC 3D view, then run Reroute.");
                return Result.Cancelled;
            }

            var reroute = RerouteRun.Pick(ui);
            var info = new TaskDialog(title)
            {
                MainInstruction = $"Reroute {reroute.CategoryName} {reroute.ElementId}?",
                MainContent = "The selected run's endpoints stay fixed. You will draw intermediate points in the 3D viewport. " +
                    "On Create, the original run is deleted and replaced by the new routed segments in one transaction (Undo restores it). " +
                    "Connected endpoint neighbors are reconnected when possible; if reconnection is not safe, the command rolls back with no model change. " +
                    "Works best for a single straight run. Experimental — test in a disposable copy.",
                CommonButtons = TaskDialogCommonButtons.Ok | TaskDialogCommonButtons.Cancel,
                DefaultButton = TaskDialogResult.Cancel
            };
            if (info.Show() != TaskDialogResult.Ok) return Result.Cancelled;

            ViewportRouteSession.StartReroute(commandData.Application, reroute);
            return Result.Succeeded;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            message = "Could not start reroute. No model changes were made.\n\n" + ex.Message;
            return Result.Failed;
        }
    }
}
